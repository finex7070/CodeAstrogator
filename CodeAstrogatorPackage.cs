using System;
using System.ComponentModel.Design;
using System.Runtime.InteropServices;
using System.Threading;
using CodeAstrogator.Bridge;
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
    /// registers the chat tool window and its menu command, and owns the
    /// <see cref="VsChatHost"/> the chat talks to (settings, solution, editor, updates).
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

        /// <summary>The chat's view of Visual Studio (workspace, editor, settings, updates).</summary>
        internal ChatHost Host { get; }

        public CodeAstrogatorPackage() => Host = new VsChatHost(this);

        protected override async Task InitializeAsync(CancellationToken cancellationToken, IProgress<ServiceProgressData> progress)
        {
            await JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);

            // FIRST: the persisted settings must be in the options before anything that can create a
            // WebViewBridge runs. VS restores an open tool window during package load, and the bridge
            // seeds its per-session settings (permission mode, "Review edits at end of turn", model,
            // effort) from GetOptions() in its constructor — loading them later left the session on the
            // DEFAULTS while the UI rendered the persisted values (a silently dead toggle).
            // WebViewBridge re-syncs per turn as a second line of defence.
            Host.LoadSettings(() =>
            {
                var shared = new JsonSettingsBackend(JsonSettingsBackend.DefaultFile);
                SettingsImport.Run(new VsSettingsBackend(this), shared); // once, from versions up to 2.0.2
                return shared;
            });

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

            Host.RunRetentionCleanup(); // prune old history / pasted files per the retention settings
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
                var options = Host.GetOptions();
                if (!options.AutoUpdateEnabled || !options.AutoUpdateDecided)
                    return; // on by default, but only once the user has seen the choice
                var installed = Host.InstalledVersion;
                if (!string.IsNullOrEmpty(installed))
                    Core.ExtensionUpdater.StartInstallHelper(installed!);
            }
            catch
            {
                // never block VS from closing
            }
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
    }
}
