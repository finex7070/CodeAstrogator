using System;
using System.IO;
using System.Linq;
using CodeAstrogator.Core;
using CodeAstrogator.Services;

namespace CodeAstrogator.Standalone
{
    /// <summary>
    /// Version 2.0.2 of the app had a data folder of its own. On the first start of a newer one its chats, checkpoints and
    /// settings are copied to the folder shared with the extension — what is there already stays. The old folder is kept as a
    /// backup for 30 days (messages also refer to pasted images in it).
    /// </summary>
    internal static class FormerDataFolder
    {
        private const string Marker = "moved.txt";
        private static readonly TimeSpan KeepFor = TimeSpan.FromDays(30);

        public static void MoveIn()
        {
            if (AppInfo.DataFolderName != "CodeAstrogator")
                return; // a test run
            try
            {
                MoveIn(AppInfo.DataDir + ".Standalone", AppInfo.DataDir, DateTime.UtcNow);
            }
            catch
            {
                // tried again on the next start; the old folder is untouched
            }
        }

        internal static void MoveIn(string from, string to, DateTime nowUtc)
        {
            if (!Directory.Exists(from))
                return;
            using var _ = DataLock.Take(); // two windows starting at once
            var marker = Path.Combine(from, Marker);
            if (File.Exists(marker))
            {
                if (nowUtc - File.GetLastWriteTimeUtc(marker) > KeepFor)
                    Directory.Delete(from, recursive: true);
                return;
            }

            MoveChats(Path.Combine(from, "history"), Path.Combine(to, "history"));
            var checkpoints = Path.Combine(from, "Checkpoints");
            if (Directory.Exists(checkpoints))
            {
                foreach (var repo in Directory.GetDirectories(checkpoints))
                {
                    // two repos of one folder cannot be combined: those chats keep their text, but not their rewind buttons
                    var target = Path.Combine(to, "Checkpoints", Path.GetFileName(repo));
                    if (!Directory.Exists(target))
                        CopyFolder(repo, target);
                }
            }
            CopyFolder(Path.Combine(from, "fonts"), Path.Combine(to, "fonts"));
            CopyFile(Path.Combine(from, "settings.json"), Path.Combine(to, "settings.json"));
            CopyFile(Path.Combine(from, "app-state.json"), Path.Combine(to, "app-state.json"));
            File.WriteAllText(marker, "Code Astrogator now keeps its data in " + to + ", together with the Visual Studio extension.\r\n"
                + "This folder is a backup and will be deleted after 30 days.\r\n");
        }

        private static void MoveChats(string from, string to)
        {
            if (!Directory.Exists(from))
                return;
            foreach (var file in Directory.GetFiles(from, "*.json"))
            {
                var target = Path.Combine(to, Path.GetFileName(file));
                if (!File.Exists(target))
                {
                    CopyFile(file, target);
                    continue;
                }
                var shared = SessionHistoryStore.LoadFrom(target);
                foreach (var chat in SessionHistoryStore.LoadFrom(file).Enumerate().Where(chat => !shared.Contains(chat.Id)).ToList())
                    shared.Import(chat);
                if (!shared.Save())
                    throw new IOException("The chats could not be saved: " + target);
            }
            foreach (var archive in Directory.GetDirectories(from, "*.archive"))
                CopyFolder(archive, Path.Combine(to, Path.GetFileName(archive)), except: "index.json"); // rebuilt from the files
        }

        private static void CopyFolder(string from, string to, string? except = null)
        {
            if (!Directory.Exists(from))
                return;
            Directory.CreateDirectory(to);
            foreach (var file in Directory.GetFiles(from).Where(file => Path.GetFileName(file) != except))
                CopyFile(file, Path.Combine(to, Path.GetFileName(file)));
            foreach (var folder in Directory.GetDirectories(from))
                CopyFolder(folder, Path.Combine(to, Path.GetFileName(folder)));
        }

        private static void CopyFile(string from, string to)
        {
            if (!File.Exists(from) || File.Exists(to))
                return;
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(from, to);
        }
    }
}
