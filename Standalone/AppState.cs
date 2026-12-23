using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace CodeAstrogator.Standalone
{
    /// <summary>What the app remembers besides the settings: recent folders, window position, last version and update
    /// check. Best effort — a lost value costs nothing.</summary>
    internal sealed class AppState
    {
        private const int MaxRecent = 12;

        public List<string> RecentFolders { get; set; } = new List<string>();
        public double Left { get; set; }
        public double Top { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public bool Maximized { get; set; }
        /// <summary>The version that ran last — a newer one now means an update was installed.</summary>
        public string LastVersion { get; set; } = "";
        public DateTime LastUpdateCheckUtc { get; set; }

        private static string File => Path.Combine(Core.AppInfo.DataDir, "app-state.json");

        public static AppState Load()
        {
            try
            {
                var state = JsonConvert.DeserializeObject<AppState>(System.IO.File.ReadAllText(File)) ?? new AppState();
                state.RecentFolders ??= new List<string>();
                state.LastVersion ??= "";
                return state;
            }
            catch
            {
                return new AppState();
            }
        }

        /// <summary>Reads the current file, changes it and saves it (other windows write it as well).</summary>
        public static AppState Change(Action<AppState> change)
        {
            var state = Load();
            change(state);
            try
            {
                Directory.CreateDirectory(Core.AppInfo.DataDir);
                var temp = File + "." + Environment.ProcessId + ".new";
                System.IO.File.WriteAllText(temp, JsonConvert.SerializeObject(state, Formatting.Indented));
                System.IO.File.Move(temp, File, overwrite: true);
            }
            catch
            {
                // best effort
            }
            return state;
        }

        public void AddRecent(string folder)
        {
            RemoveRecent(folder);
            RecentFolders.Insert(0, folder);
            RecentFolders = RecentFolders.Take(MaxRecent).ToList();
        }

        public void RemoveRecent(string folder) =>
            RecentFolders.RemoveAll(f => string.Equals(f, folder, StringComparison.OrdinalIgnoreCase));
    }
}
