using System;
using System.Collections.Generic;
using System.ComponentModel.Design;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using CodeAstrogator.Bridge;
using CodeAstrogator.Options;
using CodeAstrogator.Services;
using CodeAstrogator.ToolWindows;
using EnvDTE80;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Threading;
using Task = System.Threading.Tasks.Task;

namespace CodeAstrogator
{
    /// <summary>
    /// AsyncPackage of the Code Astrogator extension (Teil A §A2/§A6):
    /// registers the chat tool window and its menu command, and mirrors the persisted
    /// settings (WritableSettingsStore) into a AstrogatorOptions snapshot. The settings UI is
    /// the host-side <see cref="AstrogatorSettingsWindow"/> (opened via the gear popover).
    /// </summary>
    [PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
    [Guid(CodeAstrogatorPackage.PackageGuidString)]
    [ProvideMenuResource("Menus.ctmenu", 3)] // 3: button in the Standard toolbar + Alt+C — a bump makes VS re-read the command table
    [ProvideToolWindow(typeof(ClaudeChatWindow),
        Style = VsDockStyle.Tabbed,
        Orientation = ToolWindowOrientation.Right,
        Window = EnvDTE.Constants.vsWindowKindSolutionExplorer)]
    public sealed class CodeAstrogatorPackage : AsyncPackage
    {
        public const string PackageGuidString = "35791cdf-0a50-4728-8e97-8e29c521696b";
        public static readonly Guid CommandSetGuid = new Guid("8b8ce5a8-7f6a-4b21-9f0e-2d3c1a9e44d1");
        public const int CmdIdShowChatWindow = 0x0100;
        public const int CmdIdAddFileToPrompt = 0x0101;
        public const int CmdIdAddSelectionToPrompt = 0x0102;

        private readonly AstrogatorOptions _options = new AstrogatorOptions();
        private AstrogatorSettingsStore? _store;

        /// <summary>Raised on the UI thread whenever a persisted setting changes.</summary>
        internal event Action? OptionsChanged;

        // ── manual "Check now" (settings window → chat bridge → result back to the window) ──────
        // Kinds: "notice" (announcement banner), "update" (new release), "models" (model catalog).
        // The bridge does the work — the banners are fetched by the WebUI, the catalog by the host.

        /// <summary>Raised when the settings window asks for a check. Handled by the chat bridge.</summary>
        internal event Action<string>? ManualCheckRequested;

        /// <summary>Raised (any thread) with (kind, ok, message) when a requested check finished.</summary>
        internal event Action<string, bool, string>? ManualCheckCompleted;

        /// <summary>Asks the chat window to run a check; false when no chat window is open to do it.</summary>
        internal bool RequestManualCheck(string kind)
        {
            var handler = ManualCheckRequested;
            if (handler == null)
                return false;
            handler(kind);
            return true;
        }

        internal void ReportManualCheck(string kind, bool ok, string message) =>
            ManualCheckCompleted?.Invoke(kind, ok, message);

        /// <summary>Non-null when loading/saving settings failed (shown in the chat for diagnosis).</summary>
        internal string? SettingsLoadError { get; private set; }

        protected override async Task InitializeAsync(CancellationToken cancellationToken, IProgress<ServiceProgressData> progress)
        {
            await JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);

            // FIRST: the persisted settings must be in _options before anything that can create a
            // WebViewBridge runs. VS restores an open tool window during package load, and the bridge
            // seeds its per-session settings (permission mode, "Review edits at end of turn", model,
            // effort) from GetOptions() in its constructor — loading them later left the session on the
            // DEFAULTS while the UI rendered the persisted values (a silently dead toggle).
            // WebViewBridge re-syncs per turn as a second line of defence.
            LoadSettings();

            if (await GetServiceAsync(typeof(IMenuCommandService)) is OleMenuCommandService commandService)
            {
                commandService.AddCommand(new MenuCommand(
                    ShowChatWindow, new CommandID(CommandSetGuid, CmdIdShowChatWindow)));

                // Editor right-click → add the current file / the selection to the chat prompt.
                var addFile = new OleMenuCommand(
                    AddFileToPrompt, new CommandID(CommandSetGuid, CmdIdAddFileToPrompt));
                addFile.BeforeQueryStatus += (s, _) =>
                {
                    if (s is OleMenuCommand c) c.Visible = c.Enabled = HasActiveDocument();
                };
                commandService.AddCommand(addFile);

                var addSelection = new OleMenuCommand(
                    AddSelectionToPrompt, new CommandID(CommandSetGuid, CmdIdAddSelectionToPrompt));
                addSelection.BeforeQueryStatus += (s, _) =>
                {
                    if (s is OleMenuCommand c) c.Visible = c.Enabled = HasNonEmptySelection();
                };
                commandService.AddCommand(addSelection);
            }

            RunRetentionCleanup(); // prune old history / pasted files per the retention settings
            // session files our /usage and /model probes left in ~\.claude\projects (before --no-session-persistence)
            _ = Task.Run(() => Core.ProbeSessionCleaner.Clean(ct: DisposalToken));

            // Auto-update: a downloaded, verified update is installed when Visual Studio closes
            // (a loaded extension cannot be replaced while VS runs). Keep the events object alive —
            // DTE drops the handler when its COM wrapper is collected.
            if (await GetServiceAsync(typeof(EnvDTE.DTE)) is DTE2 dte)
            {
                _dteEvents = dte.Events.DTEEvents;
                _dteEvents.OnBeginShutdown += OnBeginShutdown;
            }
        }

        private EnvDTE.DTEEvents? _dteEvents;

        /// <summary>
        /// Visual Studio is shutting down: if auto-update is on and an update is staged, start the
        /// hidden helper that waits for this devenv to exit and then installs it (see ExtensionUpdater).
        /// Cheap and never throws — shutdown must not be held up.
        /// </summary>
        private void OnBeginShutdown()
        {
            try
            {
                if (!_options.AutoUpdateEnabled || !_options.AutoUpdateDecided)
                    return; // on by default, but only once the user has seen the choice
                var installed = InstalledVersion();
                if (!string.IsNullOrEmpty(installed))
                    Core.ExtensionUpdater.StartInstallHelper(installed!);
            }
            catch
            {
                // never block VS from closing
            }
        }

        /// <summary>Version of the deployed extension (its extension.vsixmanifest next to the assembly).</summary>
        internal static string? InstalledVersion() => InstalledIdentity().Version;

        /// <summary>Identity (id + version) of the deployed extension.</summary>
        internal static (string? Id, string? Version) InstalledIdentity()
        {
            var dir = System.IO.Path.GetDirectoryName(typeof(CodeAstrogatorPackage).Assembly.Location) ?? "";
            return Core.ExtensionUpdater.ReadManifestIdentity(System.IO.Path.Combine(dir, "extension.vsixmanifest"));
        }

        /// <summary>Kicks off the best-effort on-disk cleanup (old chat history, pasted images and file
        /// checkpoints) on a background thread, using the current retention settings.</summary>
        private void RunRetentionCleanup()
        {
            var pastedDays = _options.PastedRetentionDays;
            var checkpointDays = _options.CheckpointRetentionDays;
            _ = Task.Run(() => RetentionService.Cleanup(pastedDays, checkpointDays));
        }

        private void ShowChatWindow(object sender, EventArgs e)
        {
            JoinableTaskFactory.RunAsync(async () =>
            {
                var window = await ShowToolWindowAsync(typeof(ClaudeChatWindow), 0, create: true, DisposalToken);
                if (window?.Frame == null)
                    throw new NotSupportedException("Cannot create Code Astrogator tool window.");
                // View menu / toolbar button / Alt+C: open or activate, then let the user type
                // right away. Waits for the WebView2 on a first open; the bridge queues until the page is ready.
                if (window is ClaudeChatWindow chat)
                {
                    try { await chat.GetBridgeAsync(); }
                    catch { return; } // WebView2 failed to initialize — the window shows the error
                    await JoinableTaskFactory.SwitchToMainThreadAsync();
                    chat.FocusComposer();
                }
            }).Task.Forget();
        }

        // ── Editor context-menu commands ───────────────────────────────────────

        private bool HasActiveDocument()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            return GetDte()?.ActiveDocument != null;
        }

        private bool HasNonEmptySelection()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            return GetDte()?.ActiveDocument?.Selection is EnvDTE.TextSelection sel && !sel.IsEmpty;
        }

        /// <summary>"Add file to Claude prompt" — attaches the active document as an @-reference chip.</summary>
        private void AddFileToPrompt(object sender, EventArgs e)
        {
            JoinableTaskFactory.RunAsync(async () =>
            {
                await JoinableTaskFactory.SwitchToMainThreadAsync();
                var path = GetDte()?.ActiveDocument?.FullName;
                if (string.IsNullOrEmpty(path))
                    return;
                var bridge = await ShowAndGetBridgeAsync();
                bridge?.AddFileAttachments(new[] { path! });
            }).Task.Forget();
        }

        /// <summary>"Add selection to Claude prompt" — appends the selected code to the composer.</summary>
        private void AddSelectionToPrompt(object sender, EventArgs e)
        {
            JoinableTaskFactory.RunAsync(async () =>
            {
                await JoinableTaskFactory.SwitchToMainThreadAsync();
                if (!(GetDte()?.ActiveDocument is EnvDTE.Document doc)
                    || !(doc.Selection is EnvDTE.TextSelection sel) || sel.IsEmpty)
                    return;
                var text = sel.Text ?? "";
                if (string.IsNullOrEmpty(text))
                    return;
                int top = sel.TopPoint.Line, bottom = sel.BottomPoint.Line;
                if (bottom > top && sel.BottomPoint.LineCharOffset == 1) // ends at col 1 → last line not covered
                    bottom--;
                var path = doc.FullName;
                var bridge = await ShowAndGetBridgeAsync();
                bridge?.AddSelectionToPrompt(path, top, bottom < top ? top : bottom);
            }).Task.Forget();
        }

        /// <summary>Opens (or focuses) the chat tool window and returns its bridge once ready.</summary>
        private async System.Threading.Tasks.Task<WebViewBridge?> ShowAndGetBridgeAsync()
        {
            var pane = await ShowToolWindowAsync(typeof(ClaudeChatWindow), 0, create: true, DisposalToken);
            if (pane is ClaudeChatWindow window)
            {
                try { return await window.GetBridgeAsync(); }
                catch { return null; } // WebView2 failed to initialize
            }
            return null;
        }

        /// <summary>A click on one of our Windows notifications: brings Visual Studio to the front (restoring it
        /// if minimized) and shows the chat. Any thread.</summary>
        internal void ActivateChatWindow()
        {
            JoinableTaskFactory.RunAsync(async () =>
            {
                await JoinableTaskFactory.SwitchToMainThreadAsync(DisposalToken);
                var main = System.Windows.Application.Current?.MainWindow;
                if (main != null)
                {
                    WindowsToastNotifier.BringToFront(new System.Windows.Interop.WindowInteropHelper(main).Handle);
                    main.Activate();
                }
                await ShowToolWindowAsync(typeof(ClaudeChatWindow), 0, create: true, DisposalToken);
            }).Task.Forget();
        }

        /// <summary>Current settings snapshot (kept fresh by settings writes).</summary>
        internal AstrogatorOptions GetOptions() => _options;

        // ── Settings (classic WritableSettingsStore) ───────────────────────────

        /// <summary>Creates the settings store and reads the persisted values. UI thread.</summary>
        private void LoadSettings()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                _store = AstrogatorSettingsStore.Create(this);
                Copy(from: _store.Read(), to: _options);
            }
            catch (Exception ex)
            {
                RecordSettingsError("Reading settings failed: " + ex);
                // _options keeps its defaults
            }
        }

        /// <summary>
        /// Applies edited values (from the settings window), persists them, and notifies
        /// listeners so the chat updates live. UI thread.
        /// </summary>
        internal void UpdateOptions(AstrogatorOptions updated, bool preview = false)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            Copy(from: updated, to: _options);
            SaveOptions();
            OptionsPreview = preview;
            try
            {
                OptionsChanged?.Invoke();
            }
            finally
            {
                OptionsPreview = false;
            }
            // a shortened retention window takes effect right away — but not while the settings window
            // applies live: a dropdown passing "1 day" on the way must not delete anything (runs on close)
            if (!preview)
                RunRetentionCleanup();
        }

        /// <summary>True while <see cref="OptionsChanged"/> runs for a live change in the settings window
        /// (<see cref="UpdateOptions"/> with <c>preview</c>): handlers skip what cannot be undone (deleting
        /// removed fonts) — the window may still be cancelled. The final apply on close does it.</summary>
        internal bool OptionsPreview { get; private set; }

        /// <summary>An independent copy of the current options (the settings window's state to revert to).</summary>
        internal AstrogatorOptions SnapshotOptions()
        {
            var copy = new AstrogatorOptions();
            Copy(from: _options, to: copy);
            return copy;
        }

        /// <summary>Takes over what other VS windows have saved since this one read the settings. UI thread.</summary>
        private void ReloadOptions()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (_store == null)
                return;
            try
            {
                var before = AstrogatorSettingsStore.ToValues(_options);
                Copy(from: _store.Read(), to: _options);
                var none = new List<string>();
                if (AstrogatorSettingsStore.Changes(before, AstrogatorSettingsStore.ToValues(_options), _ => none, _ => true).Count == 0)
                    return;
            }
            catch (Exception ex)
            {
                RecordSettingsError("Reading settings failed: " + ex);
                return;
            }
            OptionsChanged?.Invoke();
        }

        /// <summary>Before a turn: an auto-approve pattern removed in another VS window must stop working here as
        /// well (and a new one works here, too). UI thread.</summary>
        internal void ReloadAutoApprovePatterns()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                if (_store != null)
                    _options.AutoApprovePatterns = _store.RefreshAutoApprovePatterns();
            }
            catch (Exception ex)
            {
                RecordSettingsError("Reading settings failed: " + ex);
            }
        }

        /// <summary>The user's fonts this window or any other one has in its list (their files must be kept).
        /// Null = can't tell. UI thread.</summary>
        internal List<string>? FontsInUse()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                return _store?.StoredCustomFonts().Concat(_options.CustomFonts ?? new List<string>()).ToList();
            }
            catch (Exception ex)
            {
                RecordSettingsError("Reading settings failed: " + ex);
                return null;
            }
        }

        /// <summary>Persists what changed in the current snapshot. UI thread. Used by the gear popover writes.</summary>
        internal void SaveOptions()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                _store?.Write(_options);
            }
            catch (Exception ex)
            {
                RecordSettingsError("Saving settings failed: " + ex);
            }
        }

        private static void Copy(AstrogatorOptions from, AstrogatorOptions to)
        {
            to.ClaudeExecutablePath = from.ClaudeExecutablePath ?? "";
            to.DefaultModel = from.DefaultModel ?? "";
            to.DefaultEffortString = from.DefaultEffortString ?? "high";
            to.UltracodeEnabled = from.UltracodeEnabled;
            to.PermissionModeString = from.PermissionModeString ?? "ask";
            to.AutoAcceptCommands = from.AutoAcceptCommands;
            to.AutoApprovePatterns = from.AutoApprovePatterns != null
                ? new System.Collections.Generic.List<string>(from.AutoApprovePatterns)
                : new System.Collections.Generic.List<string>();
            to.AccentColor = from.AccentColor ?? "";
            to.SyntaxTheme = AstrogatorOptions.NormalizeSyntaxTheme(from.SyntaxTheme);
            to.UserMessageColor = from.UserMessageColor ?? "";
            to.ColorBlindDiffs = from.ColorBlindDiffs;
            to.ShowMessageTimestamps = from.ShowMessageTimestamps;
            to.ShowRocketStage = from.ShowRocketStage;
            to.SeasonalEvents = from.SeasonalEvents;
            to.BubbleIntensity = AstrogatorOptions.NormalizeBubbleIntensity(from.BubbleIntensity);
            to.CustomFonts = (from.CustomFonts ?? new List<string>()).Where(f => !string.IsNullOrWhiteSpace(f))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            to.ChatFont = AstrogatorOptions.NormalizeFont(from.ChatFont, to.CustomFonts);
            to.ChatFontScale = AstrogatorOptions.ClampFontScale(from.ChatFontScale);
            to.CodeFont = AstrogatorOptions.NormalizeFont(from.CodeFont, to.CustomFonts);
            to.CodeFontScale = AstrogatorOptions.ClampFontScale(from.CodeFontScale);
            to.NoticeFetchEnabled = from.NoticeFetchEnabled;
            to.NoticeFetchDecided = from.NoticeFetchDecided;
            to.UpdateCheckEnabled = from.UpdateCheckEnabled;
            to.UpdateCheckDecided = from.UpdateCheckDecided;
            to.ModelCatalogFetchEnabled = from.ModelCatalogFetchEnabled;
            to.ModelCatalogFetchDecided = from.ModelCatalogFetchDecided;
            to.AutoUpdateEnabled = from.AutoUpdateEnabled;
            to.AutoUpdateDecided = from.AutoUpdateDecided;
            to.PromptTimeoutMinutes = AstrogatorOptions.ClampPromptTimeoutMinutes(from.PromptTimeoutMinutes);
            to.LastSeenVersion = from.LastSeenVersion ?? "";
            to.RestoreLastSession = from.RestoreLastSession;
            to.PromptSuggestions = from.PromptSuggestions;
            to.ToastNotifications = from.ToastNotifications;
            to.ToastOnlyWhenInactive = from.ToastOnlyWhenInactive;
            to.AutoAddActiveFile = from.AutoAddActiveFile;
            to.ActiveFileOnByDefault = from.ActiveFileOnByDefault;
            to.IncludeSelectedLines = from.IncludeSelectedLines;
            to.ThemeModeString = from.ThemeModeString ?? "auto";
            to.VerbosityString = from.VerbosityString ?? "normal";
            to.ReviewEditsInEditor = from.ReviewEditsInEditor;
            to.ReviewEditsAtTurnEnd = from.ReviewEditsAtTurnEnd;
            to.ArchiveAfterDays = AstrogatorOptions.ClampRetentionDays(from.ArchiveAfterDays);
            to.PastedRetentionDays = AstrogatorOptions.ClampRetentionDays(from.PastedRetentionDays);
            to.CheckpointsEnabled = from.CheckpointsEnabled;
            to.CheckpointsDecided = from.CheckpointsDecided;
            to.CheckpointRetentionDays = AstrogatorOptions.ClampRetentionDays(from.CheckpointRetentionDays);
            to.CheckpointMaxFileMb = AstrogatorOptions.ClampCheckpointMaxFileMb(from.CheckpointMaxFileMb);
            to.CheckpointExtensionsAreWhitelist = from.CheckpointExtensionsAreWhitelist;
            to.CheckpointExtensions = AstrogatorOptions.NormalizeExtensions(from.CheckpointExtensions);
        }

        private void RecordSettingsError(string message)
        {
            SettingsLoadError = message;
            try
            {
                var dir = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "CodeAstrogator");
                System.IO.Directory.CreateDirectory(dir);
                System.IO.File.AppendAllText(
                    System.IO.Path.Combine(dir, "settings-error.log"),
                    DateTime.Now.ToString("o") + "  " + message + Environment.NewLine + Environment.NewLine);
            }
            catch
            {
                // logging is best-effort
            }
        }

        /// <summary>Opens the settings window ("Advanced options…" in the gear popover). UI thread.</summary>
        internal void OpenOptions()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            ReloadOptions(); // show what is saved, not what this window last knew
            var window = new AstrogatorSettingsWindow(this, _options);
            window.ShowModal(); // changes apply live; Cancel/Esc reverts, Done/X keeps (AstrogatorSettingsWindow)
        }

        internal DTE2? GetDte()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            return GetService(typeof(SDTE)) as DTE2;
        }

        /// <summary>MEF composition container — used to resolve editor services
        /// (e.g. <c>IVsEditorAdaptersFactoryService</c> to turn an <c>IVsTextView</c> into an
        /// <c>IWpfTextView</c> for the inline edit-review adornments). UI thread.</summary>
        internal Microsoft.VisualStudio.ComponentModelHost.IComponentModel? GetComponentModel()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            return GetService(typeof(Microsoft.VisualStudio.ComponentModelHost.SComponentModel))
                as Microsoft.VisualStudio.ComponentModelHost.IComponentModel;
        }

        /// <summary>Working directory for the CLI child process = open solution/folder (Teil A §A3).</summary>
        internal string? GetSolutionDirectory()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!(GetService(typeof(SVsSolution)) is IVsSolution solution))
                return null;
            if (ErrorHandler.Succeeded(solution.GetSolutionInfo(out var dir, out _, out _)) && !string.IsNullOrEmpty(dir))
                return dir;
            // "Open a folder" (no .sln): GetSolutionInfo can come back empty while the solution directory property
            // holds the folder — without this fallback such a workspace used the "global" chat history.
            if (ErrorHandler.Succeeded(solution.GetProperty((int)__VSPROPID.VSPROPID_SolutionDirectory, out var prop))
                && prop is string folder && !string.IsNullOrEmpty(folder))
                return folder;
            return null;
        }
    }
}
