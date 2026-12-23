using System;
using System.IO;

namespace CodeAstrogator.Core
{
    /// <summary>
    /// Which program the shared code runs in: the Visual Studio extension (the defaults) or the standalone app, which
    /// changes the values before anything else runs. Never change them later — paths are derived from them.
    /// </summary>
    internal static class AppInfo
    {
        /// <summary>How texts name the surrounding program ("… installs when you close Visual Studio").</summary>
        public static string HostName { get; set; } = "Visual Studio";

        /// <summary>For what the two programs must not share: Windows' notification settings and the browser's folder (its
        /// processes belong to the program that started them).</summary>
        public static bool IsApp { get; set; }

        /// <summary>Folder under <c>%LocalAppData%</c>, the same for both: chats, archive, checkpoints and settings are shared
        /// (see docs/NOTES.md, "One data folder"). Only tests change it.</summary>
        public static string DataFolderName { get; set; } = "CodeAstrogator";

        /// <summary><c>%LocalAppData%\CodeAstrogator</c> (may not exist yet).</summary>
        public static string DataDir => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), DataFolderName);

        public static string BrowserDir => Path.Combine(DataDir, IsApp ? "WebView2.App" : "WebView2");
    }
}
