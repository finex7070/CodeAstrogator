using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using CodeAstrogator.Core;
using Newtonsoft.Json.Linq;

namespace CodeAstrogator.Services
{
    /// <summary>
    /// One chat session as shown in the history panel. Messages follow the
    /// transcript.load Message schema of Teil B §3.1.
    /// </summary>
    internal sealed class SessionRecord
    {
        /// <summary>Local id; replaced by the CLI session_id once known (used for --resume).</summary>
        public string Id { get; set; } = Guid.NewGuid().ToString("n");

        public string Title { get; set; } = "Untitled";
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        public List<JObject> Messages { get; } = new List<JObject>();

        /// <summary>True once the id is a real CLI session id (resumable).</summary>
        public bool HasCliSession { get; set; }

        /// <summary>Context size after the last turn (input incl. cache + output) — the "Context n%"
        /// statusbar meter falls back to it (with <see cref="ContextWindow"/>) without a breakdown.</summary>
        public long ContextTokens { get; set; }

        /// <summary>The model's context-window size as last reported by the CLI; 0 = unknown.</summary>
        public long ContextWindow { get; set; }

        /// <summary>The CLI's context breakdown after the last turn (the <c>context.usage</c> payload,
        /// see <c>WebViewBridge.BuildContextUsage</c>); null until the first turn reported one.</summary>
        public JObject? ContextUsage { get; set; }

        /// <summary>The CLI's session cost total (<c>result.total_cost_usd</c>) after the last turn. That
        /// value is cumulative over the whole session — even across <c>--resume</c> — so a turn's own cost
        /// is the difference to this. Null = not known yet (record older than this field, imported).</summary>
        public double? CostTotalUsd { get; set; }

        /// <summary>The CLI's prediction of the next prompt (ghost text in the empty composer), kept so it survives a
        /// VS restart / solution reload; cleared when a prompt is sent or the suggestion is dismissed.</summary>
        public string? PromptSuggestion { get; set; }

        /// <summary>What the next prompt has to tell Claude about a rewind (files rolled back, turns discarded). Belongs
        /// to the chat, not to its tab, and survives a restart: the CLI session still contains the discarded turns.</summary>
        public string? RestoreNote { get; set; }

        /// <summary>The model and permission mode of the tab showing this chat (<see cref="ChatModeSettings"/>). Saved for
        /// open chats only, so the tabs come back with them and a chat from the history does not.</summary>
        public JObject? Mode { get; set; }

        public string Preview =>
            Messages.LastOrDefault(m => m.Value<string>("text") is { Length: > 0 })
                ?.Value<string>("text") is string t
                ? (t.Length > 80 ? t.Substring(0, 80) + "…" : t)
                : "";

        private const int MaxPersistedMessages = 400;

        /// <summary>The chat as it is saved (history file and archive). <paramref name="withMode"/>: see <see cref="Mode"/>.</summary>
        public JObject ToJson(bool withMode)
        {
            var messages = new JArray();
            foreach (var m in Messages.Skip(Math.Max(0, Messages.Count - MaxPersistedMessages)))
                messages.Add(m.DeepClone());
            var saved = new JObject
            {
                ["id"] = Id,
                ["title"] = Title,
                ["updatedAt"] = UpdatedAtUtc.ToString("o"),
                ["hasCliSession"] = HasCliSession,
                ["contextTokens"] = ContextTokens,
                ["contextWindow"] = ContextWindow,
                ["contextUsage"] = ContextUsage?.DeepClone(),
                ["costTotalUsd"] = CostTotalUsd,
                ["promptSuggestion"] = PromptSuggestion,
                ["restoreNote"] = RestoreNote,
                ["messages"] = messages,
            };
            if (withMode && Mode != null)
                saved["mode"] = Mode.DeepClone();
            return saved;
        }

        public static SessionRecord FromJson(JObject s)
        {
            var record = new SessionRecord
            {
                Id = s.Value<string>("id") ?? Guid.NewGuid().ToString("n"),
                Title = s.Value<string>("title") ?? "Untitled",
                UpdatedAtUtc = ParseTimestamp(s["updatedAt"]),
                HasCliSession = s.Value<bool?>("hasCliSession") ?? false,
                ContextTokens = s.Value<long?>("contextTokens") ?? 0,
                ContextWindow = s.Value<long?>("contextWindow") ?? 0,
                ContextUsage = s["contextUsage"] as JObject,
                CostTotalUsd = s.Value<double?>("costTotalUsd"),
                PromptSuggestion = s.Value<string>("promptSuggestion"),
                RestoreNote = s.Value<string>("restoreNote"),
                Mode = s["mode"] as JObject,
            };
            foreach (var m in s["messages"] as JArray ?? new JArray())
            {
                if (m is JObject message)
                    record.Messages.Add(message);
            }
            return record;
        }

        /// <summary>Everything from another copy of this chat. The object stays the same — a tab shows it.</summary>
        internal void TakeFrom(SessionRecord other, bool withMode)
        {
            Id = other.Id;
            Title = other.Title;
            UpdatedAtUtc = other.UpdatedAtUtc;
            HasCliSession = other.HasCliSession;
            ContextTokens = other.ContextTokens;
            ContextWindow = other.ContextWindow;
            ContextUsage = other.ContextUsage;
            CostTotalUsd = other.CostTotalUsd;
            PromptSuggestion = other.PromptSuggestion;
            RestoreNote = other.RestoreNote;
            if (withMode)
                Mode = other.Mode;
            Messages.Clear();
            Messages.AddRange(other.Messages);
        }

        /// <summary>A missing or unreadable time counts as "now": never delete on ambiguity.</summary>
        internal static DateTime ParseTimestamp(JToken? token)
        {
            switch (token?.Type)
            {
                case JTokenType.Date:
                    return token.Value<DateTime>().ToUniversalTime();
                case JTokenType.String when DateTime.TryParse(
                    token.Value<string>(), null, System.Globalization.DateTimeStyles.AdjustToUniversal, out var d):
                    return d;
                default:
                    return DateTime.UtcNow;
            }
        }
    }

    /// <summary>
    /// Session store with JSON persistence: one file per workspace under
    /// %LocalAppData%\CodeAstrogator\history. The CLI keeps the actual
    /// conversations, so persisted ids stay resumable across VS restarts.
    /// <para>Several chats are <b>open</b> at once (the ones in the header strip): an open record is held by its tab
    /// and lives in the same list as every other record. Records without messages are never listed or
    /// persisted, so an empty "new chat" leaves no trace. Old chats move to the <see cref="Archive"/>. Not thread-safe —
    /// callers lock on the store.</para>
    /// </summary>
    internal sealed class SessionHistoryStore
    {
        /// <summary>Version of the history file: 2 = the header strip and the archive (2.0.0). An older file is kept once as
        /// <c>.bak</c> and its strip is filled with the latest chats. 3 = written by a version that merges with what other
        /// windows have saved (2.0.3); the content is the same, older versions read it.</summary>
        internal const int Format = 3;
        private const int FormatWithStrip = 2;

        private readonly List<SessionRecord> _sessions = new List<SessionRecord>();
        private readonly List<SessionRecord> _open = new List<SessionRecord>(); // in the strip, left to right
        private string? _path;

        /// <summary>The chats in the strip, left to right.</summary>
        public IReadOnlyList<SessionRecord> OpenRecords => _open;

        /// <summary>This workspace's archive; null for a store without a file (tests).</summary>
        public ArchiveStore? Archive { get; private set; }

        /// <summary>The strip shows this store's chats (set by the panel). Until then a save keeps the strip as it was read:
        /// the housekeeping saves before the panel is up, and for workspaces that are not open.</summary>
        public bool StripRestored { get; set; }

        /// <summary>The file was written before the strip and the archive existed.</summary>
        public bool IsFromOlderVersion { get; private set; }

        /// <summary>The strip was filled and the old chats were archived: from now on this is a file like any other.</summary>
        public void UpgradeDone() => IsFromOlderVersion = false;

        /// <summary>The chat of the active tab (set by the panel) — persisted so a restart selects that tab again.</summary>
        public string? ActiveOpenId { get; set; }

        /// <summary>The chats that were open in tabs when the file was written (tab order), and the active one —
        /// what the next start restores. Empty for files from before tabs existed.</summary>
        public IReadOnlyList<string> SavedOpenIds { get; private set; } = Array.Empty<string>();
        public string? SavedActiveId { get; private set; }

        // The file exists but could not be read (locked). Saving now would replace all its chats with what this
        // store holds — Save reads it first (see TryRecoverUnreadFile).
        private bool _unread;

        /// <summary>What went wrong while loading, for a banner; null when all is well. Reading it clears it.</summary>
        public string? TakeLoadProblem()
        {
            var problem = _loadProblem;
            _loadProblem = null;
            return problem;
        }
        private string? _loadProblem;

        // ── persistence ───────────────────────────────────────────────────────

        /// <summary>History file for a workspace (solution dir) — stable hash key.</summary>
        public static string GetHistoryPath(string? solutionDir)
        {
            var baseDir = Path.Combine(AppInfo.DataDir, "history");
            var key = string.IsNullOrEmpty(solutionDir)
                ? "global"
                : HashKey(solutionDir!.TrimEnd('\\', '/').ToLowerInvariant());
            return Path.Combine(baseDir, key + ".json");
        }

        /// <summary>Loads the store; a missing file yields an empty store. A corrupt one does too, but is set aside as
        /// <c>&lt;file&gt;.corrupt-…</c> first, and one that is locked is read again before the first save — a failed load
        /// must never end with an empty store overwriting the chats. What is old is not dropped here: see
        /// <see cref="ChatHousekeeping"/>.</summary>
        public static SessionHistoryStore LoadFrom(string path)
        {
            var store = new SessionHistoryStore { _path = path, Archive = ArchiveStore.For(path) };
            string text;
            string? stamp;
            try
            {
                using (DataLock.Take())
                {
                    if (!File.Exists(path))
                        return store;
                    stamp = StampOf(path);
                    text = AtomicFile.ReadAllText(path);
                }
            }
            catch (Exception ex)
            {
                store._unread = !(ex is FileNotFoundException || ex is DirectoryNotFoundException);
                if (store._unread)
                    store._loadProblem = "The chat history could not be read (" + ex.Message + "). It is read again before anything is saved.";
                return store;
            }

            try
            {
                var root = NdjsonParser.ParseJson(text);
                store.SavedOpenIds = (root["openTabs"] as JArray ?? new JArray())
                    .Select(x => x.Type == JTokenType.String ? x.Value<string>() : null)
                    .Where(x => !string.IsNullOrEmpty(x)).Select(x => x!).ToList();
                store.SavedActiveId = root.Value<string>("activeTab");
                foreach (var token in root["sessions"] as JArray ?? new JArray())
                {
                    if (token is JObject s)
                        store._sessions.Add(SessionRecord.FromJson(s));
                }
                store.IsFromOlderVersion = store._sessions.Count > 0 && (root.Value<int?>("format") ?? 1) < FormatWithStrip;
                store.RememberSaved(stamp);
            }
            catch
            {
                // corrupt history file — start fresh rather than break the panel, but keep the file: the next save
                // writes to its place
                store._sessions.Clear();
                store.SavedOpenIds = Array.Empty<string>();
                store.SavedActiveId = null;
                store.SetCorruptFileAside();
            }
            if (store.IsFromOlderVersion)
                KeepBackup(path);
            store.ResolveDuplicates();
            return store;
        }

        /// <summary>The backup of a file from before 2.0.0 (removed after 30 days, <see cref="RetentionService"/>).</summary>
        internal static string BackupPath(string path) => path + ".bak";

        private static void KeepBackup(string path)
        {
            try
            {
                var backup = BackupPath(path);
                using (DataLock.Take())
                {
                    if (File.Exists(backup))
                        return;
                    File.Copy(path, backup);
                }
                File.SetLastWriteTimeUtc(backup, DateTime.UtcNow); // its age counts from now
            }
            catch
            {
                // best-effort
            }
        }

        /// <summary>A chat in the history and in the archive (moving it was interrupted, or another VS window had it): the one
        /// last worked on wins, and one of the strip always does.</summary>
        private void ResolveDuplicates()
        {
            try
            {
                foreach (var archived in Archive?.List() ?? Array.Empty<ArchivedChat>())
                {
                    var record = Find(archived.Id);
                    if (record == null || _goneElsewhere.Contains(record))
                        continue;
                    if (record.UpdatedAtUtc > archived.UpdatedAtUtc || SavedOpenIds.Contains(record.Id, StringComparer.OrdinalIgnoreCase) || _open.Contains(record))
                        Archive!.Remove(record.Id);
                    else
                        _sessions.Remove(record);
                }
            }
            catch
            {
                // the archive cannot be read now: both stay
            }
        }

        private void SetCorruptFileAside()
        {
            var aside = _path + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            try
            {
                using (DataLock.Take())
                    File.Copy(_path!, aside, overwrite: true);
                _loadProblem = "The chat history of this workspace was damaged and starts fresh. The old file was kept: " + aside;
            }
            catch (Exception ex)
            {
                _loadProblem = "The chat history of this workspace is damaged (" + ex.Message + ").";
            }
        }

        /// <summary>The load found the file locked: read it now and add its chats to the ones made since. False while it
        /// is still unreadable — then nothing may be written.</summary>
        private bool TryRecoverUnreadFile()
        {
            var other = LoadFrom(_path!);
            if (other._unread)
                return false;
            _unread = false;
            _loadProblem = other._loadProblem;
            foreach (var record in other._sessions)
            {
                if (Find(record.Id) == null)
                    _sessions.Add(record);
            }
            TakeSavedStateOf(other);
            return true;
        }

        /// <summary>The history file this store reads/writes (one per workspace, see <see cref="GetHistoryPath"/>).</summary>
        public string? FilePath => _path;

        /// <summary>Switches this store to another workspace's history file (the panel followed a solution/folder
        /// being opened or closed): drops the in-memory sessions and loads that file's, with nothing open — the
        /// caller opens the chats its tabs show next. The instance stays the same, so everything that locks on it
        /// keeps working. Save first.</summary>
        public void ReloadFrom(string path)
        {
            var other = LoadFrom(path);
            _sessions.Clear();
            _sessions.AddRange(other._sessions);
            _open.Clear();
            _path = other._path;
            _unread = other._unread;
            Archive = other.Archive;
            IsFromOlderVersion = other.IsFromOlderVersion;
            StripRestored = false;
            _loadProblem = other._loadProblem;
            SavedOpenIds = other.SavedOpenIds;
            SavedActiveId = other.SavedActiveId;
            ActiveOpenId = null;
            _goneElsewhere.Clear();
            _outside = new OutsideChanges();
            TakeSavedStateOf(other);
        }

        // ── several windows ───────────────────────────────────────────────────
        // The extension and the app share these files, and each window holds all chats of its workspace. So nobody may write
        // just what it holds: a save first takes over what others have saved, chat by chat. What changed here and there is
        // found by comparing with what the file held when this store last read or wrote it.

        private Dictionary<string, string> _saved = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // id → fingerprint
        private string? _savedStamp;
        private string? _savedStrip;

        /// <summary>Chats of this window's strip that another window has archived or deleted: they stay on screen, but are not
        /// written again unless something new happens in them here.</summary>
        private readonly HashSet<SessionRecord> _goneElsewhere = new HashSet<SessionRecord>();
        private OutsideChanges _outside = new OutsideChanges();

        /// <summary>What <see cref="TakeOver"/> found.</summary>
        internal sealed class OutsideChanges
        {
            public List<SessionRecord> Updated { get; } = new List<SessionRecord>();
            /// <summary>In this window's strip, but archived or deleted in another one.</summary>
            public List<SessionRecord> Gone { get; } = new List<SessionRecord>();
            /// <summary>The list of chats is a different one.</summary>
            public bool List { get; set; }
            /// <summary>The other window runs a version up to 2.0.2, which overwrites what others save.</summary>
            public bool ByOldVersion { get; set; }
            public bool Any => List || ByOldVersion || Updated.Count + Gone.Count > 0;
        }

        /// <summary>A turn or a remote session runs in this chat here: nothing from outside touches it.</summary>
        public Func<SessionRecord, bool> IsWorking { get; set; } = _ => false;

        /// <summary>What other windows have changed since the last call (found by <see cref="TakeOver"/> or a save).</summary>
        public OutsideChanges TakeOutsideChanges()
        {
            var changes = _outside;
            _outside = new OutsideChanges();
            return changes;
        }

        /// <summary>Another window has written the file since. Cheap; no lock needed.</summary>
        public bool ChangedElsewhere
        {
            get
            {
                var path = _path;
                return path != null && !_unread && StampOf(path) is { } stamp && stamp != _savedStamp;
            }
        }

        /// <summary>Takes over what other windows have saved. Call under the store lock.</summary>
        public void TakeOver()
        {
            if (_path == null || _unread)
                return;
            using (DataLock.Take())
            {
                var stamp = StampOf(_path);
                if (stamp == null || stamp == _savedStamp)
                    return; // no file: nothing to learn from that, the next save writes everything
                JObject root;
                try
                {
                    root = NdjsonParser.ParseJson(AtomicFile.ReadAllText(_path));
                }
                catch
                {
                    return; // the next save replaces a damaged file — with everything this window knows
                }
                Merge(root);
                _savedStamp = stamp;
                _savedStrip = null;
            }
        }

        private void Merge(JObject root)
        {
            var byOldVersion = (root.Value<int?>("format") ?? 1) < Format;
            var now = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var added = false;
            foreach (var theirs in (root["sessions"] as JArray ?? new JArray()).OfType<JObject>().Select(SessionRecord.FromJson))
            {
                var print = Fingerprint(theirs);
                now[theirs.Id] = print;
                _goneElsewhere.RemoveWhere(x => string.Equals(x.Id, theirs.Id, StringComparison.OrdinalIgnoreCase)); // back again
                _saved.TryGetValue(theirs.Id, out var before);
                if (print == before)
                    continue; // as it was: what this window did with it since counts
                var ours = Find(theirs.Id) ?? RenamedTo(theirs);
                if (ours == null)
                {
                    _sessions.Add(theirs);
                    added = true;
                }
                else if (!IsWorking(ours))
                {
                    var own = Fingerprint(ours);
                    var isNewer = theirs.UpdatedAtUtc > ours.UpdatedAtUtc;
                    // an old version also puts back what it read long ago; else the side that did something wins
                    if (own != print && (isNewer || (!byOldVersion && (own == before || !_saved.ContainsKey(ours.Id)))))
                    {
                        ours.TakeFrom(theirs, withMode: !_open.Contains(ours));
                        _goneElsewhere.Remove(ours);
                        _outside.Updated.Add(ours);
                        _outside.List = true;
                    }
                }
            }

            foreach (var ours in _sessions.ToList())
            {
                if (now.ContainsKey(ours.Id) || !_saved.TryGetValue(ours.Id, out var before)
                    || byOldVersion // it did not delete the chat, it just does not know it
                    || IsWorking(ours) || Fingerprint(ours) != before)
                    continue;
                if (_open.Contains(ours))
                {
                    now[ours.Id] = before;
                    if (_goneElsewhere.Add(ours))
                        _outside.Gone.Add(ours);
                }
                else
                {
                    _sessions.Remove(ours);
                }
                _outside.List = true;
            }

            _saved = now;
            _outside.List |= added;
            _outside.ByOldVersion |= byOldVersion;
            if (added)
                ResolveDuplicates(); // archived here, continued there
        }

        /// <summary>A new chat has its own id until Claude Code has given it one. The other window's version of a chat that is
        /// here under the old one: recognized by its first message.</summary>
        private SessionRecord? RenamedTo(SessionRecord theirs)
        {
            var first = theirs.Messages.FirstOrDefault()?.Value<string>("id");
            if (string.IsNullOrEmpty(first))
                return null;
            return _sessions.FirstOrDefault(x => !x.HasCliSession && x.Messages.FirstOrDefault()?.Value<string>("id") == first);
        }

        private static string? StampOf(string path)
        {
            var file = new FileInfo(path);
            return file.Exists ? file.LastWriteTimeUtc.Ticks + ":" + file.Length : null;
        }

        /// <summary>The chat as a short text that changes with everything that is saved of it (except its mode: that belongs to
        /// the strip).</summary>
        private static string Fingerprint(SessionRecord record)
        {
            using var sha = SHA1.Create();
            return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(
                record.ToJson(withMode: false).ToString(Newtonsoft.Json.Formatting.None))));
        }

        /// <summary>The chats are what the file holds now.</summary>
        private void RememberSaved(string? stamp)
        {
            _saved.Clear();
            foreach (var record in _sessions.Where(s => s.Messages.Count > 0))
                _saved[record.Id] = Fingerprint(record);
            _savedStamp = stamp;
        }

        private void TakeSavedStateOf(SessionHistoryStore other)
        {
            _saved = other._saved;
            _savedStamp = other._savedStamp;
            _savedStrip = null;
        }

        /// <summary>Writes all chats with messages, together with what other windows have saved meanwhile. Call under the store
        /// lock. False when nothing was written — a chat that is about to be removed elsewhere (archive) must stay there
        /// then.</summary>
        public bool Save()
        {
            if (_path == null)
                return false;
            try
            {
                using (DataLock.Take())
                    return SaveMerged(_path);
            }
            catch
            {
                return false; // persistence is best-effort
            }
        }

        private bool SaveMerged(string path)
        {
            if (_unread && !TryRecoverUnreadFile())
                return false;
            TakeOver();

            // the strip (only chats with messages — an empty one has nothing to restore)
            var open = _open.Where(s => s.Messages.Count > 0 && !IsGone(s)).Select(s => s.Id).ToList();
            var active = ActiveOpenId;
            var asRead = !StripRestored && open.Count == 0;
            if (asRead)
            {
                open = SavedOpenIds.Where(id => Find(id) != null).ToList();
                active = SavedActiveId;
            }
            if (active != null && !open.Contains(active))
                active = null;

            var chats = Enumerate().Where(s => !IsGone(s)).ToList();
            var prints = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var chat in chats)
                prints[chat.Id] = Fingerprint(chat);
            foreach (var gone in _goneElsewhere) // still "was in the file", so that it is not taken for a new chat
                prints[gone.Id] = _saved.TryGetValue(gone.Id, out var before) ? before : "";
            var format = asRead && IsFromOlderVersion ? 1 : Format;
            var strip = format + "|" + active + "|" + string.Join("|", _open.Where(s => open.Contains(s.Id))
                .Select(s => s.Id + s.Mode?.ToString(Newtonsoft.Json.Formatting.None)));
            if (strip == _savedStrip && File.Exists(path) && prints.Count == _saved.Count
                && prints.All(x => _saved.TryGetValue(x.Key, out var saved) && saved == x.Value))
                return true; // nothing new: don't make the other windows read it again

            var root = new JObject
            {
                ["format"] = format,
                ["sessions"] = new JArray(chats.Select(s => s.ToJson(withMode: open.Contains(s.Id, StringComparer.OrdinalIgnoreCase)))),
                ["openTabs"] = new JArray(open),
            };
            if (active != null)
                root["activeTab"] = active;
            AtomicFile.WriteAllText(path, root.ToString());
            _saved = prints;
            _savedStamp = StampOf(path);
            _savedStrip = strip;
            return true;
        }

        /// <summary>Gone in another window, and nothing new happened here since (then it is a chat like any other again).</summary>
        private bool IsGone(SessionRecord record)
        {
            if (!_goneElsewhere.Contains(record))
                return false;
            if (_saved.TryGetValue(record.Id, out var before) && Fingerprint(record) == before)
                return true;
            _goneElsewhere.Remove(record);
            return false;
        }

        private static string HashKey(string value)
        {
            using var sha = SHA1.Create();
            var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(value));
            var sb = new StringBuilder(hash.Length * 2);
            foreach (var b in hash)
                sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        // ── session management ───────────────────────────────────────────────

        /// <summary>Opens a fresh, empty chat (a new one in the strip, or /clear after <see cref="Close"/> of the old one).
        /// It shows up in the list once it has a message.</summary>
        public SessionRecord StartNew()
        {
            var record = new SessionRecord();
            _sessions.Add(record);
            _open.Add(record);
            return record;
        }

        /// <summary>The record with this id (open or not), or null.</summary>
        public SessionRecord? Find(string id) =>
            string.IsNullOrEmpty(id) ? null : _sessions.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));

        /// <summary>Marks the chat with this id as open (shown in a tab) and returns it; null when unknown. Opening
        /// an already open chat returns it unchanged — keeping one chat in one tab is the caller's job.</summary>
        public SessionRecord? Open(string id)
        {
            var found = Find(id);
            if (found != null && !_open.Contains(found))
                _open.Add(found);
            return found;
        }

        /// <summary>The tab stops showing this chat. An empty one (never got a message) is dropped entirely.</summary>
        public void Close(SessionRecord record)
        {
            _open.Remove(record);
            if (record.Messages.Count == 0 || IsGone(record)) // not shown any more: gone here, too
            {
                _sessions.Remove(record);
                _goneElsewhere.Remove(record);
            }
        }

        /// <summary>The strip's order changed (new chat at the far left, drag &amp; drop).</summary>
        public void SetOpenOrder(IEnumerable<SessionRecord> leftToRight)
        {
            var order = leftToRight.ToList();
            _open.Sort((a, b) => order.IndexOf(a).CompareTo(order.IndexOf(b)));
        }

        /// <summary>True when this chat is in the strip.</summary>
        public bool IsOpen(string id) =>
            _open.Any(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));

        /// <summary>True when the history or the archive holds a chat with this id.</summary>
        public bool Contains(string id) => Find(id) != null || Archive?.Find(id) != null;

        /// <summary>Moves a chat into the archive. Written there first, then removed here: an interruption leaves it twice
        /// (<see cref="ResolveDuplicates"/>), never not at all. False when it could not be written.</summary>
        public bool MoveToArchive(string id)
        {
            var record = Find(id);
            if (record == null || Archive == null || record.Messages.Count == 0)
                return false;
            try
            {
                Archive.Put(record);
            }
            catch
            {
                return false;
            }
            _open.Remove(record);
            _sessions.Remove(record);
            return true;
        }

        /// <summary>Takes a chat out of the archive, into the history. Null when it cannot be read there.</summary>
        public SessionRecord? TakeFromArchive(string id)
        {
            var record = Find(id);
            if (record == null)
            {
                record = Archive?.Read(id);
                if (record == null)
                    return null;
                _sessions.Add(record);
            }
            using (DataLock.Take()) // at once: another window must not find it in both places, or in none
            {
                if (Save())
                    Archive?.Remove(id);
            }
            return record;
        }

        /// <summary>Adds a whole chat from another history file.</summary>
        public void Import(SessionRecord record) => _sessions.Add(record);

        /// <summary>
        /// Inserts or replaces a session imported from the CLI's own store (remote
        /// control). The transcript is authoritative — existing messages are replaced.
        /// An existing session keeps its title (it may have been renamed). Does not open it.
        /// </summary>
        public SessionRecord Import(string id, string title, IEnumerable<JObject> messages, DateTime updatedAtUtc, long contextTokens = 0)
        {
            var record = Find(id) ?? TakeFromArchive(id);
            if (record == null)
            {
                record = new SessionRecord { Id = id, Title = title };
                _sessions.Add(record);
            }
            else if (string.IsNullOrWhiteSpace(record.Title) || record.Title == "Untitled")
            {
                record.Title = title;
            }
            record.HasCliSession = true;
            record.UpdatedAtUtc = updatedAtUtc;
            record.ContextTokens = contextTokens;
            record.Messages.Clear();
            record.Messages.AddRange(messages);
            return record;
        }

        /// <summary>
        /// Removes a chat (open or not) from the history. Returns whether anything was removed and whether it was open.
        /// The CLI's own transcript is not touched — see <see cref="ChatHousekeeping.DeleteArchived"/>.
        /// </summary>
        public (bool deleted, bool wasOpen) Delete(string id)
        {
            var found = Find(id);
            if (found == null)
                return (false, false);
            _sessions.Remove(found);
            return (true, _open.Remove(found));
        }

        /// <summary>Renames a session (open or not) without touching its recency.</summary>
        public bool Rename(string id, string title)
        {
            if (string.IsNullOrWhiteSpace(title))
                return false;
            var record = Find(id);
            if (record == null)
                return false;
            record.Title = title.Trim();
            return true;
        }

        /// <summary>Chats with a prompt or an answer that contains <paramref name="query"/>, newest chat first, each with
        /// the text around its last occurrence.</summary>
        public IReadOnlyList<(string Id, string Snippet)> Search(string? query, int max = 100)
        {
            var q = (query ?? "").Trim();
            var hits = new List<(string, string)>();
            if (q.Length < 2)
                return hits;
            foreach (var session in Enumerate())
            {
                if (FindText(session, q) is { } snippet)
                    hits.Add((session.Id, snippet));
                if (hits.Count >= max)
                    break;
            }
            return hits;
        }

        /// <summary>The text around the last prompt or answer that contains <paramref name="q"/>; null = none does.</summary>
        internal static string? FindText(SessionRecord session, string q)
        {
            const int Around = 45;
            for (var i = session.Messages.Count - 1; i >= 0; i--)
            {
                var message = session.Messages[i];
                if (!(message.Value<string>("role") is "user" or "assistant"))
                    continue;
                var text = message.Value<string>("text") ?? "";
                var at = text.IndexOf(q, StringComparison.OrdinalIgnoreCase);
                if (at < 0)
                    continue;
                var from = Math.Max(0, at - Around);
                var to = Math.Min(text.Length, at + q.Length + Around);
                return (from > 0 ? "…" : "")
                    + System.Text.RegularExpressions.Regex.Replace(text.Substring(from, to - from), @"\s+", " ").Trim()
                    + (to < text.Length ? "…" : "");
            }
            return null;
        }

        /// <summary>Payload for session.list, latest first (the strip's chats included — the page knows which of them it shows).</summary>
        public JArray ToSessionList()
        {
            var arr = new JArray();
            foreach (var s in Enumerate())
            {
                arr.Add(new JObject
                {
                    ["id"] = s.Id,
                    ["title"] = s.Title,
                    ["updatedAt"] = s.UpdatedAtUtc.ToString("o"),
                    ["preview"] = s.Preview,
                });
            }
            return arr;
        }

        /// <summary>Every chat with messages, latest first.</summary>
        internal IEnumerable<SessionRecord> Enumerate() =>
            _sessions.Where(s => s.Messages.Count > 0).OrderByDescending(s => s.UpdatedAtUtc);
    }
}
