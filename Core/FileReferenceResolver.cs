using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace CodeAstrogator.Core
{
    /// <summary>An existing file or folder a piece of chat text refers to.</summary>
    public sealed class FileReference
    {
        public string Path { get; set; } = "";   // absolute
        public int Line { get; set; }            // 1-based, 0 = none
        public int Column { get; set; }          // 1-based, 0 = none
        public bool IsDir { get; set; }
    }

    /// <summary>
    /// Turns text like <c>Core/Foo.cs:42</c>, <c>Foo.cs#L12-L20</c> or <c>C:\repo\Foo.cs(12,5)</c> into the file it
    /// means — only if that file exists, so the chat never shows a dead link.
    /// <para>The text comes from the model and is looked up without a click. A network path must therefore never be
    /// touched here (<c>\\host\share</c> would make Windows send the user's credentials to that host): UNC and device
    /// paths and mapped network drives are refused unless the workspace itself lives there.</para>
    /// </summary>
    public sealed class FileReferenceResolver
    {
        private const int MaxLength = 400;

        // :12  :12:5  :12-20  |  #L12  #L12-L20  #L12C3  |  (12)  (12,5)
        private static readonly Regex Suffix = new Regex(
            @"(?::(?<line>\d{1,7})(?::(?<col>\d{1,5})|-\d{1,7})?"
            + @"|\#L(?<line>\d{1,7})(?:C(?<col>\d{1,5}))?(?:-L?\d{1,7}(?:C\d{1,5})?)?"
            + @"|\((?<line>\d{1,7})(?:,\s?(?<col>\d{1,5}))?\))$",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        private readonly string _root;
        private readonly Func<IReadOnlyList<WorkspaceEntry>> _listFiles;
        private Dictionary<string, List<string>>? _byName;

        /// <param name="root">The workspace folder relative paths start from.</param>
        /// <param name="listFiles">The workspace's files, asked only when a path does not exist as written (Claude
        /// often names just the file, or a path from a subfolder).</param>
        public FileReferenceResolver(string root, Func<IReadOnlyList<WorkspaceEntry>> listFiles)
        {
            _root = System.IO.Path.GetFullPath(root).TrimEnd('\\', '/');
            _listFiles = listFiles;
        }

        public FileReference? Resolve(string? reference)
        {
            var text = (reference ?? "").Trim();
            if (text.Length == 0 || text.Length > MaxLength)
                return null;

            var result = new FileReference();
            var suffix = Suffix.Match(text);
            if (suffix.Success && suffix.Index > 0)
            {
                result.Line = int.Parse(suffix.Groups["line"].Value);
                if (suffix.Groups["col"].Success)
                    result.Column = int.Parse(suffix.Groups["col"].Value);
                text = text.Substring(0, suffix.Index);
            }

            try
            {
                var path = Normalize(text);
                return path != null && Find(path, result) ? result : null;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is IOException
                || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
            {
                return null; // not a path after all
            }
        }

        /// <summary>Backslashes, no <c>file:</c> scheme, Git Bash's <c>/c/…</c> as <c>C:\…</c>; null = not a path.</summary>
        private static string? Normalize(string text)
        {
            if (text.StartsWith("file:///", StringComparison.OrdinalIgnoreCase))
                text = text.Substring(8);
            text = text.Replace('/', '\\');
            if (text.IndexOfAny(new[] { '<', '>', '|', '"', '*', '?', '\n', '\r', '\t', '\0' }) >= 0)
                return null;
            if (text.Length > 3 && text[0] == '\\' && IsLetter(text[1]) && text[2] == '\\')
                text = text[1] + ":" + text.Substring(2);
            // a colon only after the drive letter (else a URL scheme or an alternate data stream)
            var colon = text.LastIndexOf(':');
            if (colon >= 0 && (colon != 1 || !IsLetter(text[0]) || text.Length < 4 || text[2] != '\\'))
                return null;
            return text;
        }

        private bool Find(string path, FileReference result)
        {
            if (NetworkPaths.IsUncOrDevice(path))
                return IsUnderRoot(path) && Exists(path, true, result);
            if (path.Length > 1 && path[1] == ':')
                return MayTouchDrive(path) && Exists(path, true, result);

            var relative = path.TrimStart('\\');          // "/src/Foo.cs" is meant from the workspace, too
            if (relative.StartsWith(@".\", StringComparison.Ordinal))
                relative = relative.Substring(2);
            if (relative.Length == 0)
                return false;
            // a folder only when it is written like one: "bin" or "docs" in a sentence is no link
            if (Exists(System.IO.Path.Combine(_root, relative), relative.IndexOf('\\') >= 0, result))
                return true;
            return FindBySuffix(relative, result);
        }

        private static bool Exists(string path, bool allowDir, FileReference result)
        {
            var full = System.IO.Path.GetFullPath(path);
            if (File.Exists(full))
            {
                result.Path = full;
                return true;
            }
            if (!allowDir || !Directory.Exists(full))
                return false;
            result.Path = full;
            result.IsDir = true;
            result.Line = result.Column = 0;
            return true;
        }

        /// <summary>"Foo.cs" or "Sub\Foo.cs" somewhere in the workspace — only when exactly one file fits.</summary>
        private bool FindBySuffix(string relative, FileReference result)
        {
            var name = System.IO.Path.GetFileName(relative);
            if (name.IndexOf('.') < 0 || relative.IndexOf("..", StringComparison.Ordinal) >= 0)
                return false;
            if (!Index().TryGetValue(name, out var candidates))
                return false;
            var tail = "/" + relative.Replace('\\', '/');
            string? match = null;
            foreach (var candidate in candidates)
            {
                if (!("/" + candidate).EndsWith(tail, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (match != null)
                    return false; // ambiguous
                match = candidate;
            }
            return match != null && Exists(System.IO.Path.Combine(_root, match.Replace('/', '\\')), false, result);
        }

        private Dictionary<string, List<string>> Index()
        {
            if (_byName != null)
                return _byName;
            var index = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in _listFiles())
            {
                if (entry.IsDir)
                    continue;
                var name = entry.Path.Substring(entry.Path.LastIndexOf('/') + 1);
                if (!index.TryGetValue(name, out var paths))
                    index[name] = paths = new List<string>();
                paths.Add(entry.Path);
            }
            return _byName = index;
        }

        private bool IsUnderRoot(string path)
        {
            // compared as text first: GetFullPath on a UNC path is harmless, but nothing else may touch it
            var full = System.IO.Path.GetFullPath(path);
            return _root.StartsWith(@"\\", StringComparison.Ordinal)
                && full.StartsWith(_root + "\\", StringComparison.OrdinalIgnoreCase);
        }

        private bool MayTouchDrive(string path)
        {
            if (_root.Length > 1 && char.ToUpperInvariant(_root[0]) == char.ToUpperInvariant(path[0]) && _root[1] == ':')
                return true;
            var type = new DriveInfo(path.Substring(0, 1)).DriveType;
            return type == DriveType.Fixed || type == DriveType.Ram || type == DriveType.Removable;
        }

        private static bool IsLetter(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
    }
}
