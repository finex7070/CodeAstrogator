using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using CodeAstrogator.Bridge;
using CodeAstrogator.Core;
using CodeAstrogator.Core.EditReview;
using CodeAstrogator.Options;
using CodeAstrogator.Services;
using CodeAstrogator.ToolWindows;
using Microsoft.VisualStudio.Threading;
using Microsoft.Win32;
using Newtonsoft.Json.Linq;

namespace CodeAstrogator.Standalone
{
    /// <summary>The chat in its own window: a folder instead of a solution, no code editor around it, updates through
    /// <see cref="AppUpdater"/>.</summary>
    internal sealed class StandaloneHost : ChatHost, IDisposable
    {
        private readonly CancellationTokenSource _closing = new CancellationTokenSource();
        private readonly AppUpdater _updater;
        private MainWindow? _window;
        private bool _watching;

        /// <summary>Needs the main thread's synchronization context to be in place.</summary>
        public StandaloneHost()
        {
            JoinableTaskFactory = new JoinableTaskContext().Factory;
            DisposalToken = _closing.Token;
            _updater = new AppUpdater(ClaudeModelCatalog.ReadRepoConfig(AppContext.BaseDirectory).Repo);
        }

        public override JoinableTaskFactory JoinableTaskFactory { get; }
        public override CancellationToken DisposalToken { get; }

        public void SetWindow(MainWindow window) => _window = window;

        // ── workspace, theme ─────────────────────────────────────────────────

        private string? _folder;

        /// <summary>The open folder. Changing it switches the chats (after a running turn).</summary>
        public string? Folder
        {
            get => _folder;
            set
            {
                _folder = value;
                RaiseWorkspaceChanged();
            }
        }

        public override string? GetSolutionDirectory() => _folder;

        public override JObject BuildFolderState() => new JObject
        {
            ["type"] = "folder.state",
            ["folder"] = _folder,
            ["recent"] = new JArray(AppState.Load().RecentFolders
                .Where(f => !string.Equals(f, _folder, StringComparison.OrdinalIgnoreCase))),
        };

        public override bool HandleFolderMessage(JObject msg)
        {
            Action<MainWindow> action;
            switch (msg.Value<string>("type"))
            {
                case "folder.open":
                    var path = msg.Value<string>("path");
                    if (string.IsNullOrEmpty(path))
                        return true;
                    action = window => window.OpenFolder(path!);
                    break;
                case "folder.change":
                    action = window => window.ShowStartPage();
                    break;
                case "folder.reveal":
                    action = window => window.ShowInExplorer();
                    break;
                case "folder.newWindow":
                    action = _ => MainWindow.StartNewWindow();
                    break;
                default:
                    return false;
            }
            JoinableTaskFactory.RunAsync(async () =>
            {
                // may show a message box: outside of the page's message handler (see options.open)
                await JoinableTaskFactory.SwitchToMainThreadAsync(alwaysYield: true);
                if (_window != null)
                    action(_window);
            }).Task.Forget();
            return true;
        }

        public override JObject BuildThemeMessage(string mode)
        {
            var dark = AppTheme.IsDark(mode);
            AppTheme.Apply(dark); // the window follows the page
            return new JObject
            {
                ["type"] = "theme",
                ["mode"] = mode,
                ["resolved"] = dark ? "dark" : "light",
                ["vars"] = new JObject(), // the page's own palettes
            };
        }

        public override void StartWatching()
        {
            if (_watching)
                return;
            _watching = true;
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        }

        public override void StopWatching()
        {
            _watching = false;
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged; // static event: it would keep us alive
        }

        private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category == UserPreferenceCategory.General) // incl. dark/light; may arrive on another thread
                OnUi(RaiseThemeChanged);
        }

        // ── editor: there is none ────────────────────────────────────────────

        public override bool HasEditor => false;
        public override string? ActiveDocumentPath => null;
        public override (int top, int bottom)? GetActiveSelection() => null;
        public override void InsertIntoEditor(string text) { }

        /// <summary>Opens the file in the editor from the settings (see <see cref="EditorCommand"/>).</summary>
        public override void OpenDocument(string path, int line, int column)
        {
            var (exe, arguments) = EditorCommand.Build(GetOptions().EditorCommand, path, line, column);
            var start = new ProcessStartInfo(exe) { UseShellExecute = false };
            foreach (var argument in arguments)
                start.ArgumentList.Add(argument);
            Process.Start(start)?.Dispose();
        }

        public override IEditReviewEditor CreateEditReview(Action<string> onReviewCompleted) => new NoEditReview();

        /// <summary>The options that would open a review are off without an editor (<see cref="ChatHost.ReviewEditsInEditor"/>).</summary>
        private sealed class NoEditReview : IEditReviewEditor
        {
            private static Exception NoEditor() => new NotSupportedException("there is no code editor in this window");
            public void Open(string requestId, EditReviewSession review) => throw NoEditor();
            public void OpenForPath(string path, EditReviewSession review, string reviewedText, Action onDecided, Action onStateChanged) =>
                throw NoEditor();
            public void Close(string requestId) { }
            public bool IsReviewing(string path) => false;
            public void AttachIfOpen(string path, EditReviewSession review, string reviewedText, Action onDecided, Action onStateChanged) { }
            public bool CommitPath(string path, string? finalText, TurnFileContent baseline, out string? error)
            {
                error = NoEditor().Message;
                return false;
            }
            public void CloseTurnReviews(IEnumerable<string> paths) { }
            public void Dispose() { }
        }

        // ── window ───────────────────────────────────────────────────────────

        public override void ActivateChatWindow() => OnUi(() =>
        {
            if (_window == null)
                return;
            WindowsToastNotifier.BringToFront(new WindowInteropHelper(_window).Handle);
            _window.Activate();
            _window.ShowChat();
        });

        private void OnUi(Action action) => JoinableTaskFactory.RunAsync(async () =>
        {
            await JoinableTaskFactory.SwitchToMainThreadAsync(DisposalToken);
            action();
        }).Task.Forget();

        protected override void ShowSettingsWindow(AstrogatorOptions current) =>
            new AstrogatorSettingsWindow(this, current).ShowModal();

        // ── version and updates ──────────────────────────────────────────────

        /// <summary>The project's version = the one in the extension's manifest.</summary>
        public override string? InstalledVersion
        {
            get
            {
                var version = typeof(StandaloneHost).Assembly.GetName().Version;
                return version == null ? null : $"{version.Major}.{version.Minor}.{version.Build}";
            }
        }

        public override string? TakeAppliedUpdate()
        {
            var installed = InstalledVersion ?? "";
            string? before = null;
            AppState.Change(s =>
            {
                before = s.LastVersion;
                s.LastVersion = installed;
            });
            return !string.IsNullOrEmpty(before) && ExtensionUpdater.IsNewer(installed, before!) ? installed : null;
        }

        public override ReadyUpdate? GetReadyUpdate() => _updater.Ready();

        public override Task<UpdateCheckResult?> CheckForUpdateAsync(string gitHubRepo, bool force) => _updater.CheckAsync(force);

        public override void RestartForUpdate()
        {
            var window = _window ?? throw new InvalidOperationException("no window");
            _updater.EnsureOnlyWindow();
            JoinableTaskFactory.RunAsync(async () =>
            {
                // not from inside the page's message handler: closing disposes the WebView2 that is calling us
                await JoinableTaskFactory.SwitchToMainThreadAsync(alwaysYield: true);
                var closed = false;
                window.Closed += (_, _) => closed = true;
                _restartRequested = true;
                window.Close(); // asks about a running turn
                _restartRequested = closed;
            }).Task.Forget();
        }

        private bool _restartRequested;

        /// <summary>The window has closed: install a downloaded update if the user allows it.</summary>
        public void InstallUpdateOnExit()
        {
            var options = GetOptions();
            if (!_restartRequested && !(options.AutoUpdateEnabled && options.AutoUpdateDecided))
                return;
            try
            {
                if (_updater.Ready() != null)
                    _updater.InstallAfterExit(_restartRequested, _folder == null ? Array.Empty<string>() : new[] { _folder });
            }
            catch
            {
                // another window is open: the last one to close installs it
            }
        }

        public void Dispose()
        {
            _closing.Cancel();
            StopWatching();
        }
    }
}
