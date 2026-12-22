using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace CodeAstrogator.Core
{
    /// <summary>
    /// The workspace's file list, kept for a while: the @-mention search asks on every keystroke and the file links of an
    /// answer now and then. Enumerating a big repository takes seconds, so callers must be on a background thread.
    /// </summary>
    public sealed class WorkspaceFileIndex
    {
        private const int MaxEntries = 50000;

        private readonly object _gate = new object();
        private readonly object _refreshGate = new object();
        private readonly Func<string, IReadOnlyList<WorkspaceEntry>> _list;
        private string? _root;
        private IReadOnlyList<WorkspaceEntry>? _entries;
        private DateTime _takenUtc;
        private bool _refreshing;

        public WorkspaceFileIndex(Func<string, IReadOnlyList<WorkspaceEntry>>? list = null) =>
            _list = list ?? (root => WorkspaceFileLister.List(root, MaxEntries));

        /// <param name="allowStale">true = an older list of the same workspace is good enough: it is returned at once and
        /// renewed in the background.</param>
        public IReadOnlyList<WorkspaceEntry> Get(string root, TimeSpan maxAge, bool allowStale)
        {
            lock (_gate)
            {
                if (_entries != null && _root == root)
                {
                    if (DateTime.UtcNow - _takenUtc <= maxAge)
                        return _entries;
                    if (allowStale)
                    {
                        if (!_refreshing)
                        {
                            _refreshing = true;
                            _ = Task.Run(() => Refresh(root, maxAge));
                        }
                        return _entries;
                    }
                }
            }
            return Refresh(root, maxAge);
        }

        private IReadOnlyList<WorkspaceEntry> Refresh(string root, TimeSpan maxAge)
        {
            lock (_refreshGate) // one enumeration at a time; whoever waited takes its result
            {
                lock (_gate)
                {
                    if (_entries != null && _root == root && DateTime.UtcNow - _takenUtc <= maxAge)
                    {
                        _refreshing = false;
                        return _entries;
                    }
                }
                IReadOnlyList<WorkspaceEntry> entries = Array.Empty<WorkspaceEntry>();
                try
                {
                    entries = _list(root);
                }
                finally
                {
                    lock (_gate)
                    {
                        _entries = entries;
                        _root = root;
                        _takenUtc = DateTime.UtcNow;
                        _refreshing = false;
                    }
                }
                return entries;
            }
        }
    }

    /// <summary>Ranks the workspace's files for what was typed after "@".</summary>
    public static class WorkspaceFileSearch
    {
        public static IReadOnlyList<WorkspaceEntry> Find(IReadOnlyList<WorkspaceEntry> entries, string? query, int max)
        {
            var q = (query ?? "").Trim().Replace('\\', '/');
            if (q.StartsWith("./", StringComparison.Ordinal))
                q = q.Substring(2);
            if (q.Length == 0) // the list itself is shallow-first
                return entries.Where(e => !IsMeta(e.Path)).Take(max).ToList();

            var found = new List<(int Score, WorkspaceEntry Entry)>();
            foreach (var entry in entries)
            {
                var score = q.IndexOf('/') >= 0 ? ScorePath(entry.Path, q) : ScoreName(entry.Path, q);
                if (score < 0)
                    continue;
                if (IsMeta(entry.Path) && !IsMeta(q))
                    score += 100; // Unity keeps one next to every asset
                found.Add((score, entry));
            }
            return found.OrderBy(f => f.Score).ThenBy(f => f.Entry.Path.Length)
                .ThenBy(f => f.Entry.Path, StringComparer.OrdinalIgnoreCase).Take(max).Select(f => f.Entry).ToList();
        }

        private static bool IsMeta(string path) => path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase);

        private static int ScoreName(string path, string q)
        {
            var name = path.Substring(path.LastIndexOf('/') + 1);
            var at = name.IndexOf(q, StringComparison.OrdinalIgnoreCase);
            if (at == 0)
            {
                var rest = name.Length - q.Length;
                return rest == 0 || name[q.Length] == '.' ? 0 : 10; // the whole name, with or without extension
            }
            if (at > 0 && IsWordStart(name, at))
                return 20;
            if (q.Length > 1 && Initials(name).StartsWith(q, StringComparison.OrdinalIgnoreCase))
                return 25; // "gcs" → GitCheckpointService.cs
            if (at > 0)
                return 30;
            if (path.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                return 40; // only in a folder name
            return q.Length >= 3 && IsSubsequence(name, q) ? 50 : -1;
        }

        /// <summary>Something with a slash: the start of a path, or folder and file abbreviated ("co/git").</summary>
        private static int ScorePath(string path, string q)
        {
            if (path.StartsWith(q, StringComparison.OrdinalIgnoreCase))
            {
                var deeper = 0;
                for (var i = q.Length; i < path.Length; i++)
                    if (path[i] == '/') deeper++;
                return Math.Min(deeper, 9); // a folder's own entries before those of its subfolders
            }
            var at = path.IndexOf(q, StringComparison.OrdinalIgnoreCase);
            if (at >= 0)
                return at > 0 && path[at - 1] == '/' ? 10 : 20;

            var segments = path.Split('/');
            var parts = q.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            var s = 0;
            for (var p = 0; p < parts.Length; p++)
            {
                var last = p == parts.Length - 1 && !q.EndsWith("/", StringComparison.Ordinal);
                if (last)
                    return s < segments.Length && Contains(segments[segments.Length - 1], parts[p]) ? 30 : -1;
                while (s < segments.Length && !segments[s].StartsWith(parts[p], StringComparison.OrdinalIgnoreCase))
                    s++;
                if (s++ >= segments.Length)
                    return -1;
            }
            return s <= segments.Length ? 30 : -1;
        }

        private static bool Contains(string text, string part) => text.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;

        private static bool IsWordStart(string name, int i) =>
            !char.IsLetterOrDigit(name[i - 1]) || (char.IsUpper(name[i]) && !char.IsUpper(name[i - 1]))
            || (char.IsDigit(name[i]) != char.IsDigit(name[i - 1]));

        private static string Initials(string name)
        {
            var sb = new StringBuilder();
            for (var i = 0; i < name.Length && name[i] != '.'; i++)
                if (char.IsLetterOrDigit(name[i]) && (i == 0 || IsWordStart(name, i)))
                    sb.Append(name[i]);
            return sb.ToString();
        }

        private static bool IsSubsequence(string name, string q)
        {
            var n = 0;
            foreach (var c in name)
                if (n < q.Length && char.ToUpperInvariant(c) == char.ToUpperInvariant(q[n])) n++;
            return n == q.Length;
        }
    }
}
