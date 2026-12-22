using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace CodeAstrogator.Core
{
    /// <summary>
    /// What the CLI itself still has: every session transcript under <c>~/.claude/projects</c>
    /// (<c>&lt;project&gt;/&lt;session id&gt;.jsonl</c>), looked up once. A session can move to another project folder, so all of
    /// them count. Also reads and writes the CLI's archive mark, <c>&lt;project&gt;/&lt;session id&gt;/archived.json</c>
    /// (<c>{"archived":true,"at":"…"}</c>): undocumented on the website, but what <c>archiveSession</c> of the official Agent SDK
    /// 0.3.355 writes and <c>/resume</c> of CLI 2.1.355 honors — see docs/NOTES.md ("Chat strip, history and archive").
    /// </summary>
    internal sealed class CliTranscripts
    {
        /// <summary>One transcript file.</summary>
        internal sealed class Entry
        {
            public Entry(string path, DateTime lastWriteUtc)
            {
                Path = path;
                LastWriteUtc = lastWriteUtc;
            }
            public string Path { get; }
            public DateTime LastWriteUtc { get; }
            public string ProjectDirectory => System.IO.Path.GetDirectoryName(Path)!;
            /// <summary>The session's own folder beside the transcript (subagents, tool results, archive mark); may not exist.</summary>
            public string SessionDirectory =>
                System.IO.Path.Combine(ProjectDirectory, System.IO.Path.GetFileNameWithoutExtension(Path));
            internal string MarkPath => System.IO.Path.Combine(SessionDirectory, "archived.json");
        }

        private readonly Dictionary<string, List<Entry>> _byId = new Dictionary<string, List<Entry>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>False when a folder could not be read: then "not found" proves nothing.</summary>
        public bool IsComplete { get; private set; } = true;

        /// <summary>The CLI's projects folder (<c>CLAUDE_CONFIG_DIR</c> moves it).</summary>
        public static string DefaultRoot => Path.Combine(ClaudeSettingsFiles.ConfigDir(), "projects");

        /// <summary>Lists all transcripts. Null when the projects folder is missing. Background thread.</summary>
        public static CliTranscripts? Scan(string? projectsRoot = null)
        {
            var root = projectsRoot ?? DefaultRoot;
            if (!Directory.Exists(root))
                return null;
            var result = new CliTranscripts();
            try
            {
                foreach (var project in new DirectoryInfo(root).EnumerateDirectories())
                {
                    try
                    {
                        foreach (var file in project.EnumerateFiles("*.jsonl"))
                        {
                            var id = Path.GetFileNameWithoutExtension(file.Name);
                            if (!IsSessionId(id))
                                continue; // agent-….jsonl and the like
                            if (!result._byId.TryGetValue(id, out var entries))
                                result._byId[id] = entries = new List<Entry>();
                            entries.Add(new Entry(file.FullName, file.LastWriteTimeUtc));
                        }
                    }
                    catch
                    {
                        result.IsComplete = false;
                    }
                }
            }
            catch
            {
                result.IsComplete = false;
            }
            return result;
        }

        /// <summary>CLI session ids are GUIDs. Everything that builds a path from one checks it here first.</summary>
        public static bool IsSessionId(string? id) => Guid.TryParseExact(id ?? "", "D", out _);

        public bool Has(string id) => _byId.ContainsKey(id ?? "");

        /// <summary>The session's transcript (the latest, should there be several); null = the CLI does not have it.</summary>
        public Entry? Find(string id) =>
            _byId.TryGetValue(id ?? "", out var entries) ? entries.OrderByDescending(e => e.LastWriteUtc).First() : null;

        /// <summary>True when this project folder holds at least one transcript.</summary>
        public bool HasAnyIn(string? projectDirectory) =>
            !string.IsNullOrEmpty(projectDirectory) && _byId.Values.Any(entries => entries.Any(e =>
                string.Equals(e.ProjectDirectory, projectDirectory!.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)));

        /// <summary>The CLI's archive mark: true/false, null = never archived (or not readable).</summary>
        public static bool? ReadArchiveMark(Entry entry)
        {
            try
            {
                if (!File.Exists(entry.MarkPath))
                    return null;
                var mark = JObject.Parse(File.ReadAllText(entry.MarkPath))["archived"];
                return mark?.Type == JTokenType.Boolean ? mark.Value<bool>() : (bool?)null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Marks the session as (not) archived, the way the Agent SDK does it. Best-effort: our own archive works
        /// without it. A session that never was archived gets no "false" file.</summary>
        public static void WriteArchiveMark(Entry entry, bool archived)
        {
            try
            {
                if ((ReadArchiveMark(entry) ?? false) == archived)
                    return;
                Directory.CreateDirectory(entry.SessionDirectory);
                AtomicFile.WriteAllText(entry.MarkPath, new JObject
                {
                    ["archived"] = archived,
                    ["at"] = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture),
                }.ToString(Newtonsoft.Json.Formatting.None));
            }
            catch
            {
                // best-effort
            }
        }

        /// <summary>Deletes the session for the CLI, too: <c>&lt;id&gt;.jsonl</c> and the folder <c>&lt;id&gt;</c> (what the SDK's
        /// <c>deleteSession</c> removes). Throws when a file is in use; a session the CLI does not have is fine.</summary>
        public void Delete(string id)
        {
            if (!IsSessionId(id) || !_byId.TryGetValue(id, out var entries))
                return;
            foreach (var entry in entries)
            {
                File.Delete(entry.Path);
                if (Directory.Exists(entry.SessionDirectory))
                    Directory.Delete(entry.SessionDirectory, recursive: true);
            }
            _byId.Remove(id);
        }
    }
}
