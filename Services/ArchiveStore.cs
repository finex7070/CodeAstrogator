using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using CodeAstrogator.Core;
using Newtonsoft.Json.Linq;

namespace CodeAstrogator.Services
{
    /// <summary>An archived chat as listed in the archive panel (without its messages).</summary>
    internal sealed class ArchivedChat
    {
        public string Id { get; set; } = "";
        public string Title { get; set; } = "Untitled";
        public string Preview { get; set; } = "";
        public DateTime UpdatedAtUtc { get; set; }
        public bool HasCliSession { get; set; }

        /// <summary>The chat's file and when it was written — an entry that does not match its file is read again.</summary>
        internal string FileName = "";
        internal long Stamp;
    }

    /// <summary>
    /// The archived chats of one workspace: a file per chat in <c>history\&lt;key&gt;.archive\</c>, so that old chats cost the
    /// history file nothing. <c>index.json</c> only saves reading all of them for the list; the chat files are what counts,
    /// and a missing or outdated index repairs itself. Safe to use from any thread.
    /// </summary>
    internal sealed class ArchiveStore
    {
        private const string IndexName = "index.json";
        private readonly string _dir;
        private List<ArchivedChat>? _index;

        public ArchiveStore(string directory) => _dir = directory;

        /// <summary>The archive belonging to a history file.</summary>
        public static ArchiveStore For(string historyPath) => new ArchiveStore(DirectoryFor(historyPath));

        internal static string DirectoryFor(string historyPath) => Path.Combine(
            Path.GetDirectoryName(historyPath) ?? "", Path.GetFileNameWithoutExtension(historyPath) + ".archive");

        /// <summary>The archived chats, latest first.</summary>
        public IReadOnlyList<ArchivedChat> List()
        {
            lock (SessionHistoryStore.FileLock)
                return Refresh().OrderByDescending(chat => chat.UpdatedAtUtc).ToList();
        }

        public ArchivedChat? Find(string id)
        {
            lock (SessionHistoryStore.FileLock)
                return Refresh().FirstOrDefault(chat => string.Equals(chat.Id, id, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Writes the chat into the archive (replacing an older copy). Throws when that fails — the caller must not
        /// drop its own copy then.</summary>
        public void Put(SessionRecord record)
        {
            lock (SessionHistoryStore.FileLock)
            {
                var index = Refresh();
                var path = Path.Combine(_dir, FileNameFor(record.Id));
                Directory.CreateDirectory(_dir);
                AtomicFile.WriteAllText(path, record.ToJson(withMode: false).ToString());
                index.RemoveAll(chat => string.Equals(chat.FileName, Path.GetFileName(path), StringComparison.OrdinalIgnoreCase));
                index.Add(Describe(record, path));
                SaveIndex(index);
            }
        }

        /// <summary>The whole chat; null when it is not here or its file cannot be read.</summary>
        public SessionRecord? Read(string id)
        {
            lock (SessionHistoryStore.FileLock)
            {
                var chat = Find(id);
                return chat == null ? null : ReadFile(Path.Combine(_dir, chat.FileName));
            }
        }

        /// <summary>Drops the chat's file. False when it could not be deleted.</summary>
        public bool Remove(string id)
        {
            lock (SessionHistoryStore.FileLock)
            {
                var index = Refresh();
                var chat = index.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
                if (chat == null)
                    return true;
                try
                {
                    File.Delete(Path.Combine(_dir, chat.FileName));
                }
                catch
                {
                    return false;
                }
                index.Remove(chat);
                if (index.Count > 0)
                    SaveIndex(index);
                else
                    DeleteIfEmpty();
                return true;
            }
        }

        /// <summary>Chats with a prompt or an answer containing <paramref name="query"/>, latest first (see
        /// <see cref="SessionHistoryStore.FindText"/>). Reads every file — off the UI thread.</summary>
        public IReadOnlyList<(string Id, string Snippet)> Search(string? query, CancellationToken ct = default, int max = 100)
        {
            var hits = new List<(string, string)>();
            var q = (query ?? "").Trim();
            if (q.Length < 2)
                return hits;
            // most files don't contain it at all; quotes, backslashes and tabs look different in JSON
            var plain = q.IndexOfAny(new[] { '"', '\\', '\t' }) < 0;
            foreach (var chat in List())
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var text = AtomicFile.ReadAllText(Path.Combine(_dir, chat.FileName));
                    if (plain && text.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    var snippet = SessionHistoryStore.FindText(SessionRecord.FromJson(NdjsonParser.ParseJson(text)), q);
                    if (snippet != null)
                        hits.Add((chat.Id, snippet));
                }
                catch (Exception ex) when (!(ex is OperationCanceledException))
                {
                    // gone meanwhile, or damaged
                }
                if (hits.Count >= max)
                    break;
            }
            return hits;
        }

        /// <summary>The index, corrected by what is really in the folder. Call under the lock.</summary>
        private List<ArchivedChat> Refresh()
        {
            var known = (_index ?? LoadIndex()).ToDictionary(chat => chat.FileName, StringComparer.OrdinalIgnoreCase);
            var result = new List<ArchivedChat>();
            if (Directory.Exists(_dir))
            {
                foreach (var file in new DirectoryInfo(_dir).GetFiles("*.json"))
                {
                    if (string.Equals(file.Name, IndexName, StringComparison.OrdinalIgnoreCase)
                        || !string.Equals(file.Extension, ".json", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (known.TryGetValue(file.Name, out var chat) && chat.Stamp == file.LastWriteTimeUtc.Ticks)
                        result.Add(chat);
                    else if (ReadFile(file.FullName) is { } record)
                        result.Add(Describe(record, file.FullName));
                }
            }
            return _index = result;
        }

        private List<ArchivedChat> LoadIndex()
        {
            var result = new List<ArchivedChat>();
            try
            {
                var path = Path.Combine(_dir, IndexName);
                if (!File.Exists(path))
                    return result;
                foreach (var entry in NdjsonParser.ParseJson(AtomicFile.ReadAllText(path))["chats"] as JArray ?? new JArray())
                {
                    var file = entry.Value<string>("file");
                    if (string.IsNullOrEmpty(file) || result.Any(x => string.Equals(x.FileName, file, StringComparison.OrdinalIgnoreCase)))
                        continue;
                    result.Add(new ArchivedChat
                    {
                        FileName = file!,
                        Stamp = entry.Value<long?>("stamp") ?? 0,
                        Id = entry.Value<string>("id") ?? "",
                        Title = entry.Value<string>("title") ?? "Untitled",
                        Preview = entry.Value<string>("preview") ?? "",
                        UpdatedAtUtc = SessionRecord.ParseTimestamp(entry["updatedAt"]),
                        HasCliSession = entry.Value<bool?>("hasCliSession") ?? false,
                    });
                }
            }
            catch
            {
                result.Clear(); // rebuilt from the files
            }
            return result;
        }

        private void SaveIndex(List<ArchivedChat> index)
        {
            try
            {
                AtomicFile.WriteAllText(Path.Combine(_dir, IndexName), new JObject
                {
                    ["chats"] = new JArray(index.Select(chat => new JObject
                    {
                        ["file"] = chat.FileName,
                        ["stamp"] = chat.Stamp,
                        ["id"] = chat.Id,
                        ["title"] = chat.Title,
                        ["preview"] = chat.Preview,
                        ["updatedAt"] = chat.UpdatedAtUtc.ToString("o"),
                        ["hasCliSession"] = chat.HasCliSession,
                    })),
                }.ToString());
            }
            catch
            {
                // only a cache
            }
        }

        private void DeleteIfEmpty()
        {
            try
            {
                File.Delete(Path.Combine(_dir, IndexName));
                Directory.Delete(_dir); // not recursive: a file we could not read stays
            }
            catch
            {
                // best-effort
            }
        }

        private static SessionRecord? ReadFile(string path)
        {
            try
            {
                return SessionRecord.FromJson(NdjsonParser.ParseJson(AtomicFile.ReadAllText(path)));
            }
            catch
            {
                return null;
            }
        }

        private static ArchivedChat Describe(SessionRecord record, string path) => new ArchivedChat
        {
            FileName = Path.GetFileName(path),
            Stamp = File.GetLastWriteTimeUtc(path).Ticks,
            Id = record.Id,
            Title = record.Title,
            Preview = record.Preview,
            UpdatedAtUtc = record.UpdatedAtUtc,
            HasCliSession = record.HasCliSession,
        };

        /// <summary>Ids are GUIDs; anything else (a damaged file) must not become a path.</summary>
        internal static string FileNameFor(string id)
        {
            if (Guid.TryParse(id, out _) && id.All(c => c == '-' || Uri.IsHexDigit(c)))
                return id.ToLowerInvariant() + ".json";
            using var sha = SHA1.Create();
            return "x" + string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(id)).Select(b => b.ToString("x2"))) + ".json";
        }
    }
}
