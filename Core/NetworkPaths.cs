using System;
using System.IO;

namespace CodeAstrogator.Core
{
    /// <summary>
    /// Merely asking whether <c>\\host\share\x</c> exists makes Windows sign in to that host with the user's account
    /// — a path chosen by the model (or by text it has read) must not decide which host that is.
    /// </summary>
    public static class NetworkPaths
    {
        /// <summary>UNC (<c>\\host\share</c>) and device paths (<c>\\?\…</c>, <c>\\.\…</c>), with either slash.</summary>
        public static bool IsUncOrDevice(string path) =>
            path.Length > 1 && (path[0] == '\\' || path[0] == '/') && (path[1] == '\\' || path[1] == '/');

        /// <summary>True when <paramref name="path"/> lies on the share the workspace is on — that host is trusted
        /// already.</summary>
        public static bool IsOnShareOf(string path, string? workspace)
        {
            var share = Share(workspace);
            return share != null && string.Equals(share, Share(path), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary><c>\\host\share</c>; null for anything else.</summary>
        private static string? Share(string? path)
        {
            if (string.IsNullOrEmpty(path) || !IsUncOrDevice(path!))
                return null;
            string full;
            try { full = Path.GetFullPath(path!); } // text only, resolves ".."
            catch (Exception) { return null; }
            var parts = full.TrimStart('\\').Split('\\');
            return !full.StartsWith(@"\\", StringComparison.Ordinal) || parts.Length < 2 || parts[1].Length == 0
                || parts[0].Length == 0 || parts[0] == "?" || parts[0] == "."
                ? null : parts[0] + "\\" + parts[1];
        }
    }
}
