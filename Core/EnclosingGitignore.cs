using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CodeAstrogator.Core
{
    /// <summary>
    /// The <c>.gitignore</c> files above a solution folder that lies inside a bigger git repo
    /// (<c>repo/.gitignore</c>, solution in <c>repo/src/App</c>). The shadow repo's work-tree starts at the solution
    /// folder, so git never sees them there — their rules are rewritten relative to it.
    /// </summary>
    internal static class EnclosingGitignore
    {
        /// <summary>The rules for <paramref name="solutionDir"/>, outermost file first (a later rule wins, as in git).
        /// Null = there is no such file, or the outer repo ignores the solution folder as a whole (then its rules
        /// say nothing about what is source in there — e.g. a dotfiles repo with <c>*</c> in the user's profile).</summary>
        public static List<string>? Read(string solutionDir)
        {
            try
            {
                var solution = Path.GetFullPath(solutionDir).TrimEnd('\\', '/');
                if (IsRepoRoot(solution))
                    return null;
                var folders = new List<string>(); // outermost first
                var isInRepo = false;
                for (var dir = Path.GetDirectoryName(solution); !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
                {
                    folders.Insert(0, dir!);
                    if (IsRepoRoot(dir!))
                    {
                        isInRepo = true;
                        break;
                    }
                }
                if (!isInRepo)
                    return null;

                var found = false;
                var ignored = false;
                var rules = new List<string>();
                foreach (var folder in folders)
                {
                    var file = Path.Combine(folder, ".gitignore");
                    if (!File.Exists(file))
                        continue;
                    found = true;
                    var below = solution.Substring(folder.TrimEnd('\\', '/').Length + 1).Split('\\', '/');
                    rules.AddRange(Translate(File.ReadAllLines(file, Encoding.UTF8), below, ref ignored));
                }
                return found && !ignored ? rules : null;
            }
            catch
            {
                return null; // best-effort, like the rest of the ignore rules
            }
        }

        private static bool IsRepoRoot(string dir)
        {
            var git = Path.Combine(dir, ".git");
            return Directory.Exists(git) || File.Exists(git); // a file in worktrees and submodules
        }

        /// <summary>Rewrites the lines of a <c>.gitignore</c> for the folder <paramref name="below"/> (its path from
        /// that file, one entry per level).</summary>
        /// <param name="ignored">Set when a rule ignores that folder itself or one on the way to it, cleared when a
        /// later one takes it back in.</param>
        internal static List<string> Translate(IEnumerable<string> lines, IReadOnlyList<string> below, ref bool ignored)
        {
            var result = new List<string>();
            foreach (var raw in lines)
            {
                var line = raw.TrimEnd('\r', '\n');
                if (!line.EndsWith("\\ ", StringComparison.Ordinal))
                    line = line.TrimEnd(' ', '\t');
                if (line.Length == 0 || line[0] == '#')
                    continue;
                var negated = line[0] == '!';
                var pattern = negated ? line.Substring(1) : line;
                var dirOnly = pattern.EndsWith("/", StringComparison.Ordinal);
                var body = dirOnly ? pattern.TrimEnd('/') : pattern;
                if (body.Length == 0)
                    continue;

                if (body.IndexOf('/') < 0) // without a slash it applies at every level
                {
                    if (below.Any(folder => Matches(folder, body)))
                        ignored = !negated;
                    result.Add(line);
                    continue;
                }

                var parts = body.TrimStart('/').Split('/');
                var level = 0;
                var fits = true;
                while (fits && level < below.Count && level < parts.Length && parts[level] != "**")
                {
                    fits = Matches(below[level], parts[level]);
                    level++;
                }
                if (!fits)
                    continue; // about another folder
                if (level == parts.Length)
                {
                    ignored = !negated; // about the solution folder, or one above it
                    continue;
                }
                // What is left applies from the solution folder on; "**" may also skip levels in between.
                var rest = string.Join("/", parts.Skip(level));
                if (parts[level] == "**" && parts.Length == level + 2
                    && below.Skip(level).Any(folder => Matches(folder, parts[level + 1])))
                    ignored = !negated;
                result.Add((negated ? "!" : "") + "/" + rest + (dirOnly ? "/" : ""));
            }
            return result;
        }

        /// <summary>One path level against one pattern level (<c>*</c>, <c>?</c>, <c>[a-z]</c>, <c>\x</c>), ignoring case
        /// like git does on Windows.</summary>
        private static bool Matches(string name, string glob)
        {
            var rx = new StringBuilder("^");
            for (var i = 0; i < glob.Length; i++)
            {
                var c = glob[i];
                var close = c == '[' ? glob.IndexOf(']', Math.Min(i + 2, glob.Length)) : -1;
                if (c == '*')
                    rx.Append(".*");
                else if (c == '?')
                    rx.Append('.');
                else if (close > 0)
                {
                    var set = glob.Substring(i + 1, close - i - 1).Replace("\\", "\\\\").Replace("[", "\\[");
                    rx.Append('[').Append(set[0] == '!' ? "^" + set.Substring(1) : set).Append(']');
                    i = close;
                }
                else
                {
                    if (c == '\\' && i + 1 < glob.Length)
                        c = glob[++i];
                    rx.Append(Regex.Escape(c.ToString()));
                }
            }
            try { return Regex.IsMatch(name, rx.Append('$').ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant); }
            catch (ArgumentException) { return false; }
        }
    }
}
