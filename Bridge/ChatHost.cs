using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CodeAstrogator.Core;
using CodeAstrogator.Core.EditReview;
using CodeAstrogator.Options;
using CodeAstrogator.Services;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Threading;
using Newtonsoft.Json.Linq;
using Task = System.Threading.Tasks.Task;

namespace CodeAstrogator.Bridge
{
    /// <summary>The editor side of the inline edit review: one permission prompt's edit, plus the end-of-turn reviews.</summary>
    internal interface IEditReviewEditor : ITurnReviewEditor, IDisposable
    {
        /// <summary>Opens the file of a permission prompt with its hunks. UI thread; throws when there is no editor.</summary>
        void Open(string requestId, EditReviewSession review);

        /// <summary>Ends the review of a permission prompt (a no-op for unknown ids). Any thread.</summary>
        void Close(string requestId);
    }

    /// <summary>An update that is downloaded and waits for a restart.</summary>
    internal sealed class ReadyUpdate
    {
        public ReadyUpdate(string version, string? url)
        {
            Version = version;
            Url = url;
        }

        public string Version { get; }
        public string? Url { get; }
    }

    /// <summary>What <see cref="ChatHost.CheckForUpdateAsync"/> found.</summary>
    internal sealed class UpdateCheckResult
    {
        public ReadyUpdate? Ready { get; set; }
        /// <summary>A release that was downloaded before is gone again.</summary>
        public bool Withdrawn { get; set; }
        public string? Error { get; set; }
    }

    /// <summary>
    /// The program the chat runs in, as the bridge sees it. Two exist: <c>VsChatHost</c> (the extension) and
    /// <c>StandaloneHost</c> (the app). The settings are handled here, the same for both; workspace, editor, window and
    /// updates are the program's own. All members are UI-thread only unless noted.
    /// </summary>
    internal abstract class ChatHost
    {
        private readonly AstrogatorOptions _options = new AstrogatorOptions();
        private AstrogatorSettingsStore? _store;

        public abstract JoinableTaskFactory JoinableTaskFactory { get; }

        /// <summary>Cancelled when the program closes. Any thread.</summary>
        public abstract CancellationToken DisposalToken { get; }

        // ── workspace ────────────────────────────────────────────────────────

        /// <summary>Working directory for the CLI child process = the open solution/folder (Teil A §A3), or null.</summary>
        public abstract string? GetSolutionDirectory();

        /// <summary>A solution/folder was opened or closed.</summary>
        public event Action? WorkspaceChanged;
        protected void RaiseWorkspaceChanged() => WorkspaceChanged?.Invoke();

        /// <summary>For the "Workspace" section of the gear menu: the host→web <c>folder.state</c> { folder, recent[] }. Null
        /// where the program has its own way to open a folder (Visual Studio) — the page then shows no such section.</summary>
        public virtual JObject? BuildFolderState() => null;

        /// <summary>web→host <c>folder.*</c>: open { path? } (none = ask), reveal, newWindow. True when handled.</summary>
        public virtual bool HandleFolderMessage(JObject msg) => false;

        // ── theme ────────────────────────────────────────────────────────────

        /// <summary>The host→web "theme" message for a mode (dark|light|auto).</summary>
        public abstract JObject BuildThemeMessage(string mode);

        /// <summary>The program's own theme changed (matters for "auto").</summary>
        public event Action? ThemeChanged;
        protected void RaiseThemeChanged() => ThemeChanged?.Invoke();

        // ── editor ───────────────────────────────────────────────────────────

        /// <summary>False when there is no code editor around the chat: the page hides what needs one (inline edit
        /// review, inserting code, the active-file reference).</summary>
        public abstract bool HasEditor { get; }

        /// <summary>Full path of the file in the active editor tab, or null.</summary>
        public abstract string? ActiveDocumentPath { get; }

        public event Action<string?>? ActiveDocumentChanged;
        protected void RaiseActiveDocumentChanged(string? path) => ActiveDocumentChanged?.Invoke(path);

        /// <summary>Selected line range (1-based) in <see cref="ActiveDocumentPath"/>, or null.</summary>
        public abstract (int top, int bottom)? GetActiveSelection();

        /// <summary>Inserts text at the caret of the active editor.</summary>
        public abstract void InsertIntoEditor(string text);

        /// <summary>Opens a file for editing, at a line when <paramref name="line"/> is positive. Throws when that is not
        /// possible.</summary>
        public abstract void OpenDocument(string path, int line, int column);

        public abstract IEditReviewEditor CreateEditReview(Action<string> onReviewCompleted);

        /// <summary>The bridge starts / stops listening to the events above.</summary>
        public abstract void StartWatching();
        public abstract void StopWatching();

        // ── window ───────────────────────────────────────────────────────────

        /// <summary>Brings the program and the chat to the front (a notification was clicked). Any thread.</summary>
        public abstract void ActivateChatWindow();

        /// <summary>Shows the modal settings window for the current options.</summary>
        protected abstract void ShowSettingsWindow(AstrogatorOptions current);

        /// <summary>Opens the settings window ("Advanced options…" in the gear popover).</summary>
        public void OpenOptions()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            ReloadOptions(); // show what is saved, not what this window last knew
            _settingsWindowOpen = true;
            try
            {
                ShowSettingsWindow(_options);
            }
            finally
            {
                _settingsWindowOpen = false;
            }
        }

        // ── version and updates ──────────────────────────────────────────────

        /// <summary>Installed version, or null when unknown. Any thread.</summary>
        public abstract string? InstalledVersion { get; }

        /// <summary>The version an update brought since the last start — returned once.</summary>
        public abstract string? TakeAppliedUpdate();

        /// <summary>A downloaded update that waits for a restart, or null.</summary>
        public abstract ReadyUpdate? GetReadyUpdate();

        /// <summary>Looks for a newer release and downloads it (throttled unless <paramref name="force"/>). Null = this
        /// installation cannot update itself. Any thread.</summary>
        public abstract Task<UpdateCheckResult?> CheckForUpdateAsync(string gitHubRepo, bool force);

        /// <summary>Closes the program, installs the downloaded update and starts it again. Throws when it cannot close.</summary>
        public abstract void RestartForUpdate();

        // ── settings ─────────────────────────────────────────────────────────

        /// <summary>Raised on the UI thread whenever a persisted setting changes.</summary>
        public event Action? OptionsChanged;

        /// <summary>Non-null when loading/saving settings failed (shown in the chat for diagnosis).</summary>
        public string? SettingsLoadError { get; private set; }

        /// <summary>Current settings snapshot (kept fresh by settings writes).</summary>
        public AstrogatorOptions GetOptions() => _options;

        /// <summary>The edit-review options as they apply here: without an editor there is nothing to review in.</summary>
        public bool ReviewEditsInEditor => HasEditor && _options.ReviewEditsInEditor;
        public bool ReviewEditsAtTurnEnd => HasEditor && _options.ReviewEditsAtTurnEnd;

        /// <summary>Opens the settings store and reads the persisted values. Has to run before a bridge exists: it seeds
        /// its per-session settings from <see cref="GetOptions"/>.</summary>
        public void LoadSettings(Func<ISettingsBackend> openBackend)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                _store = new AstrogatorSettingsStore(openBackend());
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
        /// listeners so the chat updates live.
        /// </summary>
        public void UpdateOptions(AstrogatorOptions updated, bool preview = false)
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
        public bool OptionsPreview { get; private set; }

        /// <summary>An independent copy of the current options (the settings window's state to revert to).</summary>
        public AstrogatorOptions SnapshotOptions()
        {
            var copy = new AstrogatorOptions();
            Copy(from: _options, to: copy);
            return copy;
        }

        /// <summary>Called every few seconds: a setting changed in another window applies here, too — not while the settings
        /// window is open, it works on its own copy.</summary>
        public void ReloadOptionsIfChanged()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!_settingsWindowOpen && _store?.ChangedElsewhere == true)
                ReloadOptions();
        }
        private bool _settingsWindowOpen;

        /// <summary>Takes over what other windows have saved since this one read the settings.</summary>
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

        /// <summary>Before a turn: an auto-approve pattern removed in another window must stop working here as
        /// well (and a new one works here, too).</summary>
        public void ReloadAutoApprovePatterns()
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
        /// Null = can't tell.</summary>
        public List<string>? FontsInUse()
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

        /// <summary>Persists what changed in the current snapshot. Used by the gear popover writes.</summary>
        public void SaveOptions()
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

        /// <summary>Kicks off the best-effort on-disk cleanup (old chat history, pasted images and file
        /// checkpoints) on a background thread, using the current retention settings.</summary>
        public void RunRetentionCleanup()
        {
            var pastedDays = _options.PastedRetentionDays;
            var checkpointDays = _options.CheckpointRetentionDays;
            _ = Task.Run(() => RetentionService.Cleanup(pastedDays, checkpointDays));
        }

        private static void Copy(AstrogatorOptions from, AstrogatorOptions to)
        {
            to.ClaudeExecutablePath = from.ClaudeExecutablePath ?? "";
            to.EditorCommand = from.EditorCommand ?? "";
            to.DefaultModel = from.DefaultModel ?? "";
            to.DefaultEffortString = from.DefaultEffortString ?? "high";
            to.UltracodeEnabled = from.UltracodeEnabled;
            to.PermissionModeString = from.PermissionModeString ?? "ask";
            to.AutoAcceptCommands = from.AutoAcceptCommands;
            to.AutoApprovePatterns = from.AutoApprovePatterns != null
                ? new List<string>(from.AutoApprovePatterns)
                : new List<string>();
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
                System.IO.Directory.CreateDirectory(AppInfo.DataDir);
                System.IO.File.AppendAllText(
                    System.IO.Path.Combine(AppInfo.DataDir, "settings-error.log"),
                    DateTime.Now.ToString("o") + "  " + message + Environment.NewLine + Environment.NewLine);
            }
            catch
            {
                // logging is best-effort
            }
        }

        // ── manual "Check now" (settings window → chat bridge → result back to the window) ──────
        // Kinds: "notice" (announcement banner), "update" (new release), "models" (model catalog).
        // The bridge does the work — the banners are fetched by the WebUI, the catalog by the host.

        /// <summary>Raised when the settings window asks for a check. Handled by the chat bridge.</summary>
        public event Action<string>? ManualCheckRequested;

        /// <summary>Raised (any thread) with (kind, ok, message) when a requested check finished.</summary>
        public event Action<string, bool, string>? ManualCheckCompleted;

        /// <summary>Asks the chat window to run a check; false when no chat window is open to do it.</summary>
        public bool RequestManualCheck(string kind)
        {
            var handler = ManualCheckRequested;
            if (handler == null)
                return false;
            handler(kind);
            return true;
        }

        public void ReportManualCheck(string kind, bool ok, string message) =>
            ManualCheckCompleted?.Invoke(kind, ok, message);
    }
}
