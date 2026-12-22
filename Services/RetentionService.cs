using System;
using System.IO;

namespace CodeAstrogator.Services
{
    /// <summary>
    /// Best-effort housekeeping for the extension's on-disk data under
    /// <c>%LocalAppData%\CodeAstrogator</c>: deletes chats the CLI has deleted (<see cref="ChatHousekeeping"/>, by Claude
    /// Code's own <c>cleanupPeriodDays</c>), pasted images and checkpoints older than their retention window (<c>0</c> = keep
    /// forever). Runs off the UI thread on VS startup and whenever the settings are saved. All I/O is wrapped in
    /// try/catch — cleanup never breaks the app. The open workspace's in-memory history follows the same rules by itself.
    /// </summary>
    internal static class RetentionService
    {
        /// <summary>The last sweep found at least one of our chats among the CLI's: its folder is the right one, and what is
        /// missing there is gone (<see cref="Core.ChatLifetime.CliIsReliable"/>).</summary>
        internal static volatile bool CliKnowsOurChats;

        private static string BaseDir => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CodeAstrogator");

        /// <summary>Runs all sweeps. Safe to call from a background thread; each part is independent
        /// and best-effort. A non-positive day count skips that sweep entirely.</summary>
        public static void Cleanup(int pastedRetentionDays, int checkpointRetentionDays)
        {
            try { PrunePastedFiles(pastedRetentionDays); } catch { /* best-effort */ }
            try
            {
                var history = Path.Combine(BaseDir, "history");
                CliKnowsOurChats |= ChatHousekeeping.SweepAll(history, Core.CliTranscripts.Scan(),
                    Core.ChatCleanupSettings.Read(workspace: null).EffectiveDays, DateTime.UtcNow);
                PruneHistoryBackups(history);
            }
            catch { /* best-effort */ }
            try { PruneCheckpoints(checkpointRetentionDays); } catch { /* best-effort */ }
        }

        /// <summary>Deletes file-checkpoint snapshots older than the cutoff across every workspace and
        /// reclaims their git objects (see <c>Core.GitCheckpointService.PruneAllAsync</c>). Runs
        /// synchronously here — the whole sweep is already off the UI thread.</summary>
        private static void PruneCheckpoints(int days)
        {
            if (days <= 0)
                return;
            // The sweep is already a background Task with no UI affinity, so blocking here is safe.
#pragma warning disable VSTHRD002
            Core.GitCheckpointService.PruneAllAsync(days).GetAwaiter().GetResult();
#pragma warning restore VSTHRD002
        }

        /// <summary>Deletes pasted-image files whose last write time is older than the cutoff.</summary>
        private static void PrunePastedFiles(int days)
        {
            if (days <= 0)
                return;
            var dir = Path.Combine(BaseDir, "pasted");
            if (!Directory.Exists(dir))
                return;
            var cutoff = DateTime.UtcNow.AddDays(-days);
            foreach (var file in Directory.EnumerateFiles(dir))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(file) < cutoff)
                        File.Delete(file);
                }
                catch { /* file locked / already gone — skip it */ }
            }
        }

        /// <summary>The backups of history files from before 2.0.0 go after 30 days.</summary>
        private static void PruneHistoryBackups(string dir)
        {
            if (!Directory.Exists(dir))
                return;
            foreach (var file in Directory.GetFiles(dir, "*.json.bak"))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-30))
                        File.Delete(file);
                }
                catch { /* next time */ }
            }
        }
    }
}
