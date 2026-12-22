using System;
using System.IO;
using System.Text;
using System.Threading;

namespace CodeAstrogator.Core
{
    /// <summary>
    /// Reads and writes the extension's own data files so that a crash, a kill or a second reader never leaves
    /// or sees half a file: a write goes to a temp file next to the target and is swapped in.
    /// </summary>
    public static class AtomicFile
    {
        private const int Attempts = 5;
        private const int RetryDelayMs = 40;

        /// <summary>Writes <paramref name="content"/> (UTF-8, no BOM) and swaps it in for the old file. Throws when the
        /// target stays locked — the old content is intact then.</summary>
        public static void WriteAllText(string path, string content)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            var tmp = path + ".tmp-" + Guid.NewGuid().ToString("n").Substring(0, 8);
            try
            {
                using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    var bytes = new UTF8Encoding(false).GetBytes(content);
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(flushToDisk: true); // else a power loss can leave the swapped-in file empty
                }
                Retry(() =>
                {
                    if (File.Exists(path))
                        File.Replace(tmp, path, null, ignoreMetadataErrors: true);
                    else
                        File.Move(tmp, path);
                    return true;
                });
            }
            catch
            {
                try { File.Delete(tmp); } catch { /* leftover temp file — harmless */ }
                throw;
            }
        }

        /// <summary>Reads the whole file, waiting out a short lock by another process. Throws like
        /// <see cref="File.ReadAllText(string)"/> when it stays unreadable.</summary>
        public static string ReadAllText(string path) => Retry(() =>
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd();
        });

        private static T Retry<T>(Func<T> action)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return action();
                }
                catch (Exception ex) when (attempt < Attempts
                    && (ex is IOException || ex is UnauthorizedAccessException)
                    && !(ex is FileNotFoundException) && !(ex is DirectoryNotFoundException))
                {
                    Thread.Sleep(RetryDelayMs);
                }
            }
        }
    }
}
