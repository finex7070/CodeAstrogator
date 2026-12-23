using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CodeAstrogator.Bridge;
using CodeAstrogator.Core;
using CodeAstrogator.Options;
using CodeAstrogator.ToolWindows;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.PlatformUI;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Threading;
using Newtonsoft.Json.Linq;
using SolutionEvents = Microsoft.VisualStudio.Shell.Events.SolutionEvents;

namespace CodeAstrogator.Services
{
    /// <summary>The chat inside Visual Studio: solution, editor, theme and the VSIX auto-update.</summary>
    internal sealed class VsChatHost : ChatHost
    {
        private readonly CodeAstrogatorPackage _package;
        private ActiveDocumentTracker? _activeDocs; // while a bridge listens

        public VsChatHost(CodeAstrogatorPackage package) => _package = package;

        public override JoinableTaskFactory JoinableTaskFactory => _package.JoinableTaskFactory;
        public override CancellationToken DisposalToken => _package.DisposalToken;

        // ── events ───────────────────────────────────────────────────────────

        public override void StartWatching()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            StopWatching();
            _activeDocs = new ActiveDocumentTracker(_package);
            _activeDocs.ActiveDocumentChanged += RaiseActiveDocumentChanged;
            SolutionEvents.OnAfterOpenSolution += OnWorkspaceOpenedOrClosed;
            SolutionEvents.OnAfterCloseSolution += OnWorkspaceOpenedOrClosed;
            SolutionEvents.OnAfterOpenFolder += OnWorkspaceOpenedOrClosed;
            SolutionEvents.OnAfterCloseFolder += OnWorkspaceOpenedOrClosed;
            VSColorTheme.ThemeChanged += OnThemeChanged;
        }

        public override void StopWatching()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (_activeDocs == null)
                return;
            _activeDocs.ActiveDocumentChanged -= RaiseActiveDocumentChanged;
            _activeDocs.Dispose();
            _activeDocs = null;
            SolutionEvents.OnAfterOpenSolution -= OnWorkspaceOpenedOrClosed;
            SolutionEvents.OnAfterCloseSolution -= OnWorkspaceOpenedOrClosed;
            SolutionEvents.OnAfterOpenFolder -= OnWorkspaceOpenedOrClosed;
            SolutionEvents.OnAfterCloseFolder -= OnWorkspaceOpenedOrClosed;
            VSColorTheme.ThemeChanged -= OnThemeChanged;
        }

        private void OnWorkspaceOpenedOrClosed(object sender, EventArgs e) => RaiseWorkspaceChanged(); // UI thread
        private void OnThemeChanged(ThemeChangedEventArgs e) => RaiseThemeChanged();

        // ── workspace, theme ─────────────────────────────────────────────────

        public override string? GetSolutionDirectory()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!(((IServiceProvider)_package).GetService(typeof(SVsSolution)) is IVsSolution solution))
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

        public override JObject BuildThemeMessage(string mode)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            return ThemeService.BuildThemeMessage(mode);
        }

        // ── editor ───────────────────────────────────────────────────────────

        public override bool HasEditor => true;

        public override string? ActiveDocumentPath => _activeDocs?.CurrentPath;

        public override (int top, int bottom)? GetActiveSelection()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                var doc = _package.GetDte()?.ActiveDocument;
                if (doc == null
                    || !string.Equals(doc.FullName, ActiveDocumentPath, StringComparison.OrdinalIgnoreCase)
                    || doc.Selection is not EnvDTE.TextSelection sel || sel.IsEmpty)
                {
                    return null;
                }
                int top = sel.TopPoint.Line;
                int bottom = sel.BottomPoint.Line;
                // a selection ending at column 1 doesn't actually cover that last line
                if (bottom > top && sel.BottomPoint.LineCharOffset == 1)
                    bottom--;
                return (top, bottom < top ? top : bottom);
            }
            catch
            {
                return null;
            }
        }

        public override void InsertIntoEditor(string text)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (_package.GetDte()?.ActiveDocument?.Selection is EnvDTE.TextSelection selection)
                selection.Insert(text);
        }

        public override void OpenDocument(string path, int line, int column)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (line > 0 && OpenAtLine(path, line, column))
                return;
            // LOGVIEWID_Primary lets VS pick the appropriate editor for the file type
            // (text editor for code, notebook editor for .ipynb, …) instead of forcing
            // the text view onto a file it has a real editor for.
            VsShellUtilities.OpenDocument(_package, path, VSConstants.LOGVIEWID_Primary,
                out _, out _, out IVsWindowFrame frame);
            frame?.Show();
        }

        /// <summary>Opens a file in the text editor with the caret on a line (a "Foo.cs:42" link). False when VS has
        /// no text view for it, so the caller opens it the normal way.</summary>
        private bool OpenAtLine(string path, int line, int column)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                VsShellUtilities.OpenDocument(_package, path, VSConstants.LOGVIEWID_TextView,
                    out _, out _, out IVsWindowFrame frame);
                var view = frame == null ? null : VsShellUtilities.GetTextView(frame);
                if (view == null || view.GetBuffer(out var buffer) != VSConstants.S_OK || buffer == null)
                    return false;
                frame!.Show();
                // the file may have changed since the answer was written
                buffer.GetLineCount(out var lines);
                var row = Math.Max(0, Math.Min(line, lines) - 1);
                buffer.GetLengthOfLine(row, out var length);
                view.SetCaretPos(row, Math.Max(0, Math.Min(column - 1, length)));
                view.CenterLines(row, 1);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public override IEditReviewEditor CreateEditReview(Action<string> onReviewCompleted) =>
            new EditReviewController(_package, onReviewCompleted);

        // ── window ───────────────────────────────────────────────────────────

        public override void ActivateChatWindow() => _package.ActivateChatWindow();

        protected override void ShowSettingsWindow(AstrogatorOptions current)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            // changes apply live; Cancel/Esc reverts, Done/X keeps (AstrogatorSettingsWindow)
            new AstrogatorSettingsWindow(this, current).ShowModal();
        }

        // ── version and updates (ExtensionUpdater) ───────────────────────────

        public override string? InstalledVersion => InstalledIdentity().Version;

        /// <summary>Identity (id + version) of the deployed extension (its extension.vsixmanifest next to the assembly).</summary>
        private static (string? Id, string? Version) InstalledIdentity()
        {
            var dir = Path.GetDirectoryName(typeof(CodeAstrogatorPackage).Assembly.Location) ?? "";
            return ExtensionUpdater.ReadManifestIdentity(Path.Combine(dir, "extension.vsixmanifest"));
        }

        public override string? TakeAppliedUpdate()
        {
            var installed = InstalledVersion;
            return string.IsNullOrEmpty(installed) ? null : ExtensionUpdater.TakeAppliedUpdate(installed!);
        }

        public override ReadyUpdate? GetReadyUpdate() => ToReady(PendingUpdate());

        /// <summary>The staged update, if it is newer than what runs.</summary>
        private PendingUpdate? PendingUpdate()
        {
            var installed = InstalledVersion;
            var pending = string.IsNullOrEmpty(installed) ? null : ExtensionUpdater.ReadPending();
            return pending != null && ExtensionUpdater.IsNewer(pending.Version, installed!) ? pending : null;
        }

        private static ReadyUpdate? ToReady(PendingUpdate? pending) =>
            pending == null ? null : new ReadyUpdate(pending.Version, pending.HtmlUrl);

        public override async Task<UpdateCheckResult?> CheckForUpdateAsync(string gitHubRepo, bool force)
        {
            var (id, installed) = InstalledIdentity();
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(installed))
                return null;
            var result = await ExtensionUpdater.CheckAndStageAsync(gitHubRepo, id!, installed!, force).ConfigureAwait(false);
            return new UpdateCheckResult
            {
                Ready = result.Staged != null && ExtensionUpdater.IsNewer(result.Staged.Version, installed!)
                    ? ToReady(result.Staged)
                    : null,
                Withdrawn = result.Withdrawn && result.Staged == null,
                Error = result.Staged == null ? result.Error : null,
            };
        }

        /// <summary>Marks the staged update for relaunch and closes Visual Studio the normal way (unsaved files are still
        /// prompted for). The shutdown hook starts the installer, which restarts VS when it is done.</summary>
        public override void RestartForUpdate()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var pending = PendingUpdate() ?? throw new InvalidOperationException("there is no downloaded update");
            pending.Relaunch = true;
            ExtensionUpdater.WritePending(ExtensionUpdater.DefaultUpdatesDir, pending);
            _package.GetDte()?.ExecuteCommand("File.Exit");
        }
    }
}
