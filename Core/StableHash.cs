using System;
using System.Security.Cryptography;
using System.Text;

namespace CodeAstrogator.Core
{
    /// <summary>A short name for a path or an id that is the same in every process (upper/lower case and a trailing slash
    /// don't matter).</summary>
    internal static class StableHash
    {
        public static string Of(string path)
        {
            using var sha = SHA256.Create();
            var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(path.TrimEnd('\\', '/').ToLowerInvariant()));
            return BitConverter.ToString(hash, 0, 8).Replace("-", "").ToLowerInvariant();
        }
    }
}
