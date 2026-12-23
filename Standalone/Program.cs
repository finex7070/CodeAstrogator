using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using CodeAstrogator.Core;
using Microsoft.VisualStudio.Shell;
using Velopack;

namespace CodeAstrogator.Standalone
{
    /// <summary>Entry point: <c>CodeAstrogator.exe [folder]</c>. Every window is its own process, like Visual Studio.</summary>
    internal static class Program
    {
        /// <summary>Opens the start page instead of the last folder ("New window").</summary>
        internal const string NewWindowArgument = "--new-window";

        [STAThread]
        private static void Main(string[] args)
        {
            // First: the installer starts the program with its own arguments and may exit here. Updates are applied by
            // us (AppUpdater), never on a start — another window could be running a turn.
            VelopackApp.Build().SetAutoApplyOnStartup(false).Run();

            AppInfo.HostName = "Code Astrogator";
            AppInfo.DataFolderName = "CodeAstrogator.Standalone";
#if DEBUG
            // try things out without touching the real chats and settings
            if (Environment.GetEnvironmentVariable("CODEASTROGATOR_DATA") is { Length: > 0 } dataFolder)
                AppInfo.DataFolderName = dataFolder;
#endif
            ThreadHelper.MainThread = Thread.CurrentThread;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));

            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            app.DispatcherUnhandledException += (_, e) =>
            {
                Log(e.Exception);
                MessageBox.Show("Something went wrong:\n\n" + e.Exception.Message, "Code Astrogator", MessageBoxButton.OK, MessageBoxImage.Error);
                e.Handled = true; // the chats and a running turn are worth more than a clean crash
            };
            AppDomain.CurrentDomain.UnhandledException += (_, e) => Log(e.ExceptionObject as Exception);

            using var host = new StandaloneHost();
            host.LoadSettings(() => new JsonSettingsBackend(Path.Combine(AppInfo.DataDir, "settings.json")));
            AppTheme.Apply(AppTheme.IsDark(host.GetOptions().ThemeModeString));
            host.RunRetentionCleanup();

            var window = new MainWindow(host);
            host.SetWindow(window);
            var folder = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal))
                ?.TrimEnd('"'); // "C:\Repo\" arrives as C:\Repo" — the backslash escapes the closing quote
            var opened = folder != null
                ? window.OpenFolder(folder)
                : args.Contains(NewWindowArgument) || window.OpenLastFolder();
            if (!opened && folder != null && Directory.Exists(folder))
                return; // that folder has a window already, which is in front now
            app.Run(window);
            host.InstallUpdateOnExit();
        }

        private static void Log(Exception? ex)
        {
            try
            {
                Directory.CreateDirectory(AppInfo.DataDir);
                File.AppendAllText(Path.Combine(AppInfo.DataDir, "error.log"), DateTime.Now.ToString("o") + "  " + ex + "\n\n");
            }
            catch
            {
                // best effort
            }
        }
    }
}
