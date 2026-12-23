using System;
using System.IO;

namespace CodeAstrogator.Core
{
    /// <summary>
    /// Which program the shared code runs in: the Visual Studio extension (the defaults) or the standalone app, which
    /// changes both values before anything else runs. Never change them later — paths are derived from them.
    /// </summary>
    internal static class AppInfo
    {
        /// <summary>How texts name the surrounding program ("… installs when you close Visual Studio").</summary>
        public static string HostName { get; set; } = "Visual Studio";

        /// <summary>Folder under <c>%LocalAppData%</c>. The standalone app has its own, so that its settings, history and
        /// checkpoints never collide with those of an open Visual Studio.</summary>
        public static string DataFolderName { get; set; } = "CodeAstrogator";

        /// <summary><c>%LocalAppData%\CodeAstrogator</c> (may not exist yet).</summary>
        public static string DataDir => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), DataFolderName);
    }
}
