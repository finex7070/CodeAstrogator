using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using CodeAstrogator.Bridge;
using CodeAstrogator.Core;
using Velopack;
using Velopack.Sources;

namespace CodeAstrogator.Standalone
{
    /// <summary>
    /// Updates of the installed app through Velopack: the newest GitHub release is downloaded in the background and
    /// installed when the last window closes, or right away by "Restart now". Installing replaces the program files,
    /// which ends every running window — so it never happens while another one is open.
    /// </summary>
    internal sealed class AppUpdater
    {
        private readonly string _repoUrl;
        private readonly UpdateManager? _manager; // null: not installed (started from a build folder)

        public AppUpdater(string gitHubRepo)
        {
            _repoUrl = "https://github.com/" + gitHubRepo.Trim('/');
            try
            {
                var manager = new UpdateManager(new GithubSource(_repoUrl, null, prerelease: false));
                _manager = manager.IsInstalled ? manager : null;
            }
            catch
            {
                _manager = null;
            }
        }

        public ReadyUpdate? Ready() => ToReady(_manager?.UpdatePendingRestart);

        private ReadyUpdate? ToReady(VelopackAsset? asset)
        {
            var version = asset?.Version?.ToString();
            return version == null ? null : new ReadyUpdate(version, _repoUrl + "/releases/tag/v" + version);
        }

        public async Task<UpdateCheckResult?> CheckAsync(bool force)
        {
            if (_manager == null)
                return null;
            var sinceLast = DateTime.UtcNow - AppState.Load().LastUpdateCheckUtc;
            if (!force && sinceLast >= TimeSpan.Zero && sinceLast < ExtensionUpdater.CheckInterval)
                return new UpdateCheckResult { Ready = Ready() };
            try
            {
                var update = await _manager.CheckForUpdatesAsync().ConfigureAwait(false);
                if (update != null)
                    await _manager.DownloadUpdatesAsync(update).ConfigureAwait(false);
                AppState.Change(s => s.LastUpdateCheckUtc = DateTime.UtcNow);
                return new UpdateCheckResult { Ready = update == null ? Ready() : ToReady(update.TargetFullRelease) };
            }
            catch (Exception ex)
            {
                return new UpdateCheckResult { Error = ex.Message };
            }
        }

        /// <summary>Hands over to the updater, which waits for this process to end. Throws while other windows are open.</summary>
        public void InstallAfterExit(bool restart, string[] restartArguments)
        {
            var asset = _manager?.UpdatePendingRestart ?? throw new InvalidOperationException("there is no downloaded update");
            EnsureOnlyWindow();
            _manager.WaitExitThenApplyUpdates(asset, silent: !restart, restart: restart, restartArgs: restartArguments);
        }

        /// <summary>Throws while another window is open — installing would end it.</summary>
        public void EnsureOnlyWindow()
        {
            if (OtherWindowsOpen())
                throw new InvalidOperationException("other Code Astrogator windows are open");
        }

        /// <summary>Another process of this program. When in doubt: yes.</summary>
        private static bool OtherWindowsOpen()
        {
            using var self = Process.GetCurrentProcess();
            var others = Process.GetProcessesByName(self.ProcessName);
            try
            {
                return others.Any(p =>
                {
                    if (p.Id == self.Id)
                        return false;
                    try { return string.Equals(p.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase); }
                    catch { return true; }
                });
            }
            finally
            {
                foreach (var p in others)
                    p.Dispose();
            }
        }
    }
}
