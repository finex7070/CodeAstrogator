using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using CodeAstrogator.Core;
using CodeAstrogator.Core.EditReview;
using CodeAstrogator.Options;
using CodeAstrogator.Services;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Threading;
using Microsoft.Web.WebView2.Core;
using Newtonsoft.Json.Linq;
using Task = System.Threading.Tasks.Task;

namespace CodeAstrogator.Bridge
{
    internal sealed partial class WebViewBridge
    {
        /// <summary>
        /// One chat tab: its CLI session (<see cref="ClaudeSessionService"/> + process host), its own MCP
        /// permission server, the chat record it shows, and all turn state — permissions and questions,
        /// checkpoints, end-of-turn review, shell calls, background tasks, Remote Control. Everything shared by
        /// the tabs (WebView, history store, checkpoint service, edit-review controller, toasts, options, usage,
        /// theme, …) lives in the enclosing <see cref="WebViewBridge"/> (the "chat host"). Every host→web message
        /// this class posts carries <c>tab</c> = <see cref="Id"/> (see docs/multi-session-tabs-plan.md).
        /// </summary>
        internal sealed partial class ChatSession : IDisposable, ITurnReviewHost, IRemoteControlHost
        {
            private readonly WebViewBridge _host;

            /// <summary>Stable tab id ("t1", "t2", …) — never the chat's id, which changes after the first turn.</summary>
            public string Id { get; }

            private readonly ClaudeSessionService _session;
            private readonly IClaudeProcessHost _processHost; // one CLI process per turn
            // The chat this tab shows (open in the store). Replaced only on the UI thread; read and mutated under
            // the _history lock like every other record.
            private SessionRecord _record;
            private JObject? _streamingAssistant; // transcript accumulator for the active assistant block
            private bool _turnHadAssistantOutput; // gates the result-text fallback (decision #8)
            private bool _inFollowUpTurn;         // the running turn was started by the CLI (background task), not a prompt
            private bool _sessionStartAnnounced;  // "Session started" note, once per session (decision #9)
            private readonly RemoteControl _remote; // Remote Control of this tab's chat
            private bool _activeFileSessionEnabled = true; // per-session override (seeded from ActiveFileOnByDefault; AutoAddActiveFile has priority)
            private readonly McpPermissionBridge _permission; // in-process MCP permission server (§A5), one per tab
            // "Notify me" (opt-in): Windows notifications at turn end and for prompts that wait for the user.
            // Prompt toasts are tagged with their request id (removed once answered), the turn-end toast with TurnToastTag.
            private const string TurnToastTag = "turn";
            private string? _turnResultText; // the main result's text, for the turn-end toast (stream thread)
            private string? _toastWorkspace; // the running turn's cwd (set in RunPrompt — GetSolutionDirectory is UI-thread only)

            // ── live console output of running shell commands ───────────────────
            // Tails the CLI's per-task .output file (announced by system/task_started) and streams it into
            // the Bash/PowerShell card as tool.output. Session id + cwd come from the turn's system/init.
            private readonly TaskOutputWatcher _taskOutput;
            private string? _turnSessionId;
            private string? _turnCwd;
            // Running foreground shell commands by tool_use_id, for the card's stop button (tool.stop):
            // tool name + command from tool_use, task id from system/task_started. Per turn.
            private readonly System.Collections.Concurrent.ConcurrentDictionary<string, ShellCall> _shellCalls =
                new System.Collections.Concurrent.ConcurrentDictionary<string, ShellCall>(StringComparer.Ordinal);
            // Running background shells by task id (outlive their turn — see ClaudeSessionService), for the
            // stop buttons of the background-task bar (background.stop).
            private readonly System.Collections.Concurrent.ConcurrentDictionary<string, ShellCall> _backgroundShells =
                new System.Collections.Concurrent.ConcurrentDictionary<string, ShellCall>(StringComparer.Ordinal);

            // ── file checkpoints (rewind) ────────────────────────────────────────────
            // A snapshot of the work-tree is taken before each prompt and at the end of each turn, so
            // "what changed during Claude's turn" is a tree-to-tree diff (covers bash/scripts, not just
            // the edit tools). The shas ride along on the user message in the history.
            private JObject? _checkpointTurnMessage;    // user message of the turn about to start (UI thread)
            private CheckpointTurnState? _checkpointTurn; // in-flight turn: where to put the "after" snapshot
            private string? _launchedRestoreNote;         // the SessionRecord.RestoreNote the current turn's prompt carries

            private readonly System.Collections.Concurrent.ConcurrentDictionary<string, PendingPermission> _pendingPermissions
                = new System.Collections.Concurrent.ConcurrentDictionary<string, PendingPermission>();
            // recorded (approved) permission messages by tool_use_id, so a later tool.result can
            // upgrade their persisted status to applied/failed. Cleared at turn end.
            private readonly System.Collections.Generic.Dictionary<string, JObject> _recordedPermissions
                = new System.Collections.Generic.Dictionary<string, JObject>();
            // tool.results (tool_use_id → isError) that arrived BEFORE their approved card was recorded: the
            // CLI runs the tool as soon as the hook answers, which can beat the recording on another thread.
            // RecordPermissionMessage applies them; otherwise the card would sit on "Approved" + spinner
            // forever. Guarded by _history, cleared at turn end like _recordedPermissions.
            private readonly System.Collections.Generic.Dictionary<string, (bool IsError, string? Output)> _earlyToolResults
                = new System.Collections.Generic.Dictionary<string, (bool IsError, string? Output)>();
            private readonly TurnReviews _reviews; // "Review edits at end of turn" (opt-in, acceptEdits)

            /// <summary>This tab's end-of-turn review.</summary>
            internal TurnReviews Reviews => _reviews;

            bool IChatTab.IsTurnRunning => _session.IsBusy;
            bool ITurnReviewHost.IsReviewedElsewhere(string path) => _host.IsInOtherTabsTurnReview(this, path);
            void IChatTab.Post(JObject message) => Post(message);
            void IChatTab.Note(string text) => PostSystemNote(text);
            void IChatTab.Error(string text) => PostNotify(text);

            private bool _closed; // this tab was disposed (the window may live on)
            // A prompt.send (or slash.run) that arrived while the session was still busy — the previous turn's "ready" reaches the
            // page before the busy flag drops (see ClaudeSessionService.TurnReleased), and a queued prompt is sent
            // at once. Dropping it lost the prompt (the page had already shown it). Runs on TurnReleased. UI thread.
            private JObject? _deferredPrompt;
            // The page has this chat's messages. A chat in the strip gets them (and its MCP listener) when it is first shown.
            private volatile bool _transcriptShown;

            // ── what the tabs share (owned by the host) ─────────────────────────────
            private ChatHost _package => _host._package;
            private SessionHistoryStore _history => _host._history;
            private GitCheckpointService _checkpoints => _host._checkpoints;
            private IEditReviewEditor _editReview => _host._editReview;
            private WindowsToastNotifier _toasts => _host._toasts;
            private string? ActiveDocumentPath => _package.ActiveDocumentPath;
            private bool _disposed => _closed || _host._disposed;
            private string? _planLabel => _host._planLabel;
            private void PostNotify(string message, string level = "error", int autoCloseMs = 0) =>
                _host.PostNotify(message, level, autoCloseMs);
            private void SaveHistory() => _host.SaveHistory();
            private void RefreshUsage() => _host.RefreshUsage();
            private string BuildHelpText() => _host.BuildHelpText();
            private JObject BuildLimits() => _host.BuildLimits();
            private JObject BuildCheckpointsState() => _host.BuildCheckpointsState();
            private void CheckWorkspaceSwitch()
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                _host.CheckWorkspaceSwitch();
            }
            private (int top, int bottom)? GetActiveSelection()
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                return _host.GetActiveSelection();
            }
            // thread-agnostic (the turn end calls it on the stream thread; the switch itself marshals)
#pragma warning disable VSTHRD010
            private void RetryPendingWorkspaceSwitch() => _host.RetryPendingWorkspaceSwitch();
#pragma warning restore VSTHRD010

            public ChatSession(WebViewBridge host, string id)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                _host = host;
                Id = id;
                _processHost = new ClaudeCliProcessHost();
                _session = new ClaudeSessionService(_processHost);
                _taskOutput = new TaskOutputWatcher(PostToolOutput);
                _reviews = new TurnReviews(this, _editReview);
                _remote = new RemoteControl(this, _host._remoteCli);
                var opt = _package.GetOptions();
                // seed the session from the mode chosen last (the popover writes it to the options on each change)
                _mode.Model = opt.DefaultModel ?? "";
                _mode.Effort = opt.DefaultEffortString;
                _mode.Ultracode = opt.UltracodeEnabled;
                _mode.PermissionMode = opt.PermissionModeString;
                SyncSessionSettingsFromOptions();
                _activeFileSessionEnabled = opt.ActiveFileOnByDefault; // initial per-session toggle = option default

                // In-process MCP permission server (Teil A §A5), one per tab (own port + config file, so no
                // routing inside the server); started when the chat is first shown. Best-effort: if it fails to start, IsAvailable stays false and
                // edits fall back to the CLI default (no prompt flags).
                _permission = new McpPermissionBridge
                {
                    OnPermissionRequested = HandlePermissionRequestedAsync,
                    ToolTimeoutMs = PromptTimeoutMs(opt), // config `timeout` wins over the env var (CLI 2.1.178)
                };
                _session.PermissionBridge = _permission;

                lock (_history)
                    _record = _history.StartNew();

                _session.EventReceived += OnSessionEvent;
                _session.TurnCompleted += OnTurnCompleted;
                _session.TurnReleased += OnTurnReleased;
            }

            /// <summary>Ends this tab: the running turn and a process kept for background tasks stop, open prompts
            /// are denied, the MCP listener goes. A running Remote Control session keeps running (re-adopted on
            /// the next start). UI thread.</summary>
            public void Dispose()
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (_closed)
                    return;
                _session.EventReceived -= OnSessionEvent;
                _session.TurnCompleted -= OnTurnCompleted;
                _session.TurnReleased -= OnTurnReleased;
                _deferredPrompt = null;
                _session.StopTurn();
                _session.Shutdown(); // a process kept alive for background tasks goes too
                DenyAllPendingPermissions("Tool window closed");
                _closed = true;
                _permission.Dispose(); // stops the MCP listener + deletes the config file
                _taskOutput.Dispose(); // stop tailing any still-running command output
                _remote.Dispose(); // the remote session itself keeps running (re-adopted next start)
                ReleaseClaim();
            }

            /// <summary>This tab's Remote Control.</summary>
            internal RemoteControl Remote => _remote;

            /// <summary>True while a turn of this tab runs (working or waiting for a permission/answer).</summary>
            internal bool IsBusy => _session.IsBusy;

            /// <summary>The chat this tab shows. Read under the history lock.</summary>
            internal SessionRecord Record => _record;

            /// <summary>The CLI session ids that belong to this tab (the shown chat and the one its last turn ran in —
            /// a new chat's record only takes over the CLI's id at the turn's end; same for a remote session).</summary>
            internal IEnumerable<string> SessionIds
            {
                get
                {
                    yield return _record.Id;
                    if (_session.SessionId is { Length: > 0 } attached)
                        yield return attached;
                    if (_turnSessionId is { Length: > 0 } running)
                        yield return running;
                    if (_remote.SessionId is { Length: > 0 } remote)
                        yield return remote;
                }
            }

            /// <summary>Tokens this tab's CLI session reported so far (statusbar).</summary>
            internal long TotalTokens => _session.TotalTokens;

            /// <summary>The prompt timeout changed in the settings → rewrite this tab's MCP config.</summary>
            internal void UpdateToolTimeout(int timeoutMs) => _permission.UpdateToolTimeout(timeoutMs);

            /// <summary>Posts a host→web message of this tab (tagged with <c>tab</c>).</summary>
            private void Post(JObject msg)
            {
                if (_closed)
                    return; // the page dropped this tab
                if (msg.Value<string>("type") == "transcript.load")
                    _transcriptShown = true; // also Remote Control's live copy
                msg["tab"] = Id;
                _host.Post(msg);
            }

            /// <summary>The user typed or attached something that was not sent yet (reported by the page).</summary>
            internal bool HasDraft { get; set; }

            /// <summary>A new chat nobody has used yet.</summary>
            internal bool IsUnused
            {
                get
                {
                    lock (_history)
                        return _record.Messages.Count == 0 && !HasDraft && !IsInUse;
                }
            }

            /// <summary>Something would be lost or cut short if this chat left the strip.</summary>
            internal bool IsInUse => HasDraft || _session.IsBusy || _backgroundTaskList.Count > 0 || _reviews.HasPending
                || _deferredPrompt != null || _remote.IsActiveOrPending;
            // Model, effort, Ultracode and permission mode of THIS tab. New tabs start with what was chosen last (the
            // options); open tabs get theirs back after a restart (SessionRecord.Mode).
            private readonly ChatModeSettings _mode = new ChatModeSettings();

            /// <summary>Notes the tab's mode on the chat it shows, so it is saved with it.</summary>
            private void StampMode()
            {
                lock (_history)
                    _record.Mode = _mode.ToJson();
            }

            /// <summary>web→host model.set / effort.set / ultracode.set / permission.set. False = not one of them.</summary>
            private bool HandleModeChange(JObject msg)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                var options = _package.GetOptions();
                switch (msg.Value<string>("type"))
                {
                    case "model.set":
                        options.DefaultModel = _mode.Model = msg.Value<string>("model") ?? "";
                        break;
                    case "effort.set":
                        if (ChatModeSettings.IsEffort(msg.Value<string>("effort")))
                            options.DefaultEffortString = _mode.Effort = msg.Value<string>("effort")!;
                        break;
                    case "ultracode.set":
                        options.UltracodeEnabled = _mode.Ultracode = msg.Value<bool?>("enabled") ?? false;
                        break;
                    case "permission.set":
                        if (ChatModeSettings.IsPermissionMode(msg.Value<string>("mode")))
                            options.PermissionModeString = _mode.PermissionMode = msg.Value<string>("mode")!;
                        break;
                    default:
                        return false;
                }
                _package.SaveOptions(); // the start value of the next new tab
                SyncSessionSettingsFromOptions();
                StampMode();
                SaveHistory();
                return true;
            }

            /// <summary>Mirrors the tab's mode and every shared Model·Mode popover option onto the live session settings.
            /// The WebUI renders the toggles from the OPTIONS, so any drift between the two shows a control that
            /// lies (most sharply "Review all edits at end of turn": the toggle read on while the turn ran
            /// with it off, so no baseline was captured and no end-of-turn review ever appeared). Called
            /// from the constructor, on every options change, and before each turn.
            /// <see cref="SessionSettings.PlanMode"/> is deliberately NOT synced — it is per-session state
            /// with no option behind it.</summary>
            internal void SyncSessionSettingsFromOptions()
            {
                var opt = _package.GetOptions();
                _session.Settings.Model = string.IsNullOrEmpty(_mode.Model) ? null : _mode.Model;
                _session.Settings.Effort = _mode.Effort;
                _session.Settings.Ultracode = _mode.Ultracode;
                _session.Settings.PermissionMode = _mode.PermissionMode;
                _session.Settings.ReviewEditsAtTurnEnd = _package.ReviewEditsAtTurnEnd;
                _session.Settings.McpToolTimeoutMs = PromptTimeoutMs(opt);
                _session.Settings.PromptSuggestions = opt.PromptSuggestions;
            }

            // ── web → host ────────────────────────────────────────────────────────

            private void HandlePromptSend(JObject msg)
            {
                ThreadHelper.ThrowIfNotOnUIThread();

                var text = msg.Value<string>("text") ?? "";
                // text OR at least one explicit attachment — a screenshot alone is a valid prompt
                var hasAttachments = msg["attachments"] is JArray { Count: > 0 };
                if (string.IsNullOrWhiteSpace(text) && !hasAttachments)
                    return;
                if (_session.IsBusy || _remote.IsStarting)
                {
                    // The page only sends while it shows "ready" — so this is the previous turn winding down (or a
                    // follow-up turn the CLI just started). Hold it and run it once the session lets go.
                    _deferredPrompt = msg;
                    return;
                }
                var reloads = _reloads;
                if (!ClaimChat())
                {
                    ReturnPrompt(text, msg["attachments"] as JArray);
                    return;
                }
                // A pending post-turn edit review no longer gates the next prompt: its changes keep being
                // collected (see TurnReviews.BeginTurn).

                var typedText = text; // what the user actually typed — shown in the bubble + title

                // Collect file references: explicit attachments + (if enabled) the active
                // editor file. The CLI reads the files itself from the @<path> references.
                // `display` keeps {name, path} so the persisted user message can show chips
                // (matching the live bubble) instead of burying @paths in the text.
                var references = new System.Collections.Generic.List<(string path, string suffix)>();
                var display = new JArray();
                if (msg["attachments"] is JArray attachments)
                {
                    foreach (var a in attachments)
                    {
                        var path = a is JObject o ? o.Value<string>("path") ?? o.Value<string>("name") : a.Value<string>();
                        if (string.IsNullOrEmpty(path))
                            continue;
                        // A selection chip carries its line range as a `#L<start>[-<end>]` suffix on the
                        // path; split it back out so it stays outside the quotes of a spaced path.
                        var (refPath, refSuffix) = SplitLineSuffix(path!);
                        references.Add((refPath, refSuffix));
                        var name = (a as JObject)?.Value<string>("name");
                        display.Add(new JObject
                        {
                            ["name"] = string.IsNullOrEmpty(name) ? System.IO.Path.GetFileName(path) : name,
                            ["path"] = path,
                        });
                    }
                }
                if (ActiveFileEffective
                    && !string.IsNullOrEmpty(ActiveDocumentPath)
                    && !references.Any(r => string.Equals(r.path, ActiveDocumentPath, StringComparison.OrdinalIgnoreCase)))
                {
                    var sel = GetActiveSelection();
                    var lineSuffix = "";
                    if (sel != null)
                        lineSuffix = sel.Value.top == sel.Value.bottom
                            ? "#L" + sel.Value.top
                            : "#L" + sel.Value.top + "-" + sel.Value.bottom;
                    references.Add((ActiveDocumentPath!, lineSuffix));
                    var afName = System.IO.Path.GetFileName(ActiveDocumentPath!);
                    if (sel != null)
                        afName += sel.Value.top == sel.Value.bottom
                            ? ":" + sel.Value.top
                            : ":" + sel.Value.top + "-" + sel.Value.bottom;
                    display.Add(new JObject { ["name"] = afName, ["path"] = ActiveDocumentPath! + lineSuffix });
                }
                if (_remote.IsActive)
                {
                    // Remote Control owns the conversation: the prompt goes into the running remote session (typed into
                    // its input box, see RemotePromptSender); the live mirror then shows it. Files as @-references only.
                    _remote.SubmitPrompt(BuildReferenceText(text, references), held: msg.Value<bool?>("held") == true);
                    return;
                }
                // Images go along as base64 image blocks in the stream-json message — the CLI downscales them
                // itself (an @-referenced image is only expanded up to 256 KiB). Their path stays in the list
                // as plain text, so the model still knows where the file lives.
                var inlineImages = Core.CliImageAttachments.SelectInline(
                    references.Where(r => string.IsNullOrEmpty(r.suffix)).Select(r => r.path));
                if (references.Count > 0)
                {
                    var sb = new System.Text.StringBuilder(text.Trim().Length > 0 ? text + "\n\n" : "");
                    sb.Append("Attached files:");
                    foreach (var r in references)
                    {
                        sb.Append('\n');
                        if (string.IsNullOrEmpty(r.suffix) && inlineImages.Contains(r.path, StringComparer.OrdinalIgnoreCase))
                            sb.Append(r.path).Append(" (image, included in this message)");
                        else
                            sb.Append(Core.CliReferenceFormatter.FormatFileReference(r.path, r.suffix));
                    }
                    // Whatever image could not go inline (beyond the size caps, or a format like TIFF) is an
                    // @-reference again, which the CLI drops silently above 256 KiB. The model can still see
                    // the file via Read - say so.
                    var hint = Core.CliAttachmentHint.BuildReadHint(
                        references.Select(r => r.path)
                            .Where(p => !inlineImages.Contains(p, StringComparer.OrdinalIgnoreCase))
                            .Where(Core.CliAttachmentHint.IsOversizedImage));
                    if (hint != null)
                        sb.Append("\n\n").Append(hint);
                    text = sb.ToString();
                }

                var userMsg = new JObject
                {
                    ["role"] = "user",
                    ["id"] = Guid.NewGuid().ToString("n"),
                    ["text"] = typedText, // clean text; attachments rendered as chips
                    ["ts"] = DateTime.UtcNow.ToString("o"),
                };
                if (display.Count > 0)
                    userMsg["attachments"] = display;
                RecordMessage(userMsg);
                if (_record.Title == "Untitled")
                {
                    // an attachment-only prompt titles the session after its first file
                    var titleText = string.IsNullOrWhiteSpace(typedText)
                        ? display.FirstOrDefault()?.Value<string>("name") ?? "Untitled"
                        : typedText;
                    _record.Title = titleText.Length > 48 ? titleText.Substring(0, 48) + "…" : titleText;
                    Post(new JObject { ["type"] = "session.title", ["title"] = _record.Title }); // the tab strip shows it
                }
                // This message owns the turn's checkpoints (RunPrompt takes the "before" snapshot and
                // stores its sha here; OnTurnCompleted adds the "after" one).
                _checkpointTurnMessage = userMsg;
                if (_reloads != reloads)
                    SendWholeSession(); // the chat had moved on elsewhere: its new messages, then this prompt

                PostStatus("working");
                RunPrompt(text, inlineImages);
            }

            private void RunPrompt(string text, System.Collections.Generic.IReadOnlyList<string>? images = null)
            {
                ThreadHelper.ThrowIfNotOnUIThread();

                var options = _package.GetOptions();
                var cwd = _package.GetSolutionDirectory();
                // The options are the source of truth for everything the popover shows; re-mirror them here
                // so a turn can never run with settings the UI does not display (see
                // SyncSessionSettingsFromOptions). RunTurnAsync pins the mode right after this.
                SyncSessionSettingsFromOptions();
                StampMode();

                _turnHadAssistantOutput = false;
                _inFollowUpTurn = false;       // a turn the user started (its footer starts a new sum)
                _turnResultText = null;
                _toastWorkspace = cwd;
                _toasts.Remove(ToastTag(TurnToastTag));  // the user is back — the last "finished" notification is done
                lock (_history)
                    _record.PromptSuggestion = null; // it predicted this prompt — used up either way
                _reviews.BeginTurn(); // a pending review keeps collecting this turn's changes

                // Checkpoint bookkeeping for this turn (UI-thread reads; the snapshot itself runs below,
                // off-thread, before the CLI starts). A slash-command turn has no user message, so it
                // gets a snapshot but no rewind button.
                var checkpointMessage = _checkpointTurnMessage;
                _checkpointTurnMessage = null;
                var checkpointsOn = options.CheckpointsEnabled
                    && !string.IsNullOrEmpty(cwd)
                    && GitCheckpointService.IsGitAvailable();
                var turnKey = checkpointMessage?.Value<string>("id") ?? Guid.NewGuid().ToString("n");
                var sessionKey = _record.Id;
                _checkpointTurn = checkpointsOn
                    ? new CheckpointTurnState
                    {
                        Cwd = cwd!,
                        PostRef = GitCheckpointService.BuildRefName(sessionKey, turnKey + "-post"),
                        Message = checkpointMessage,
                    }
                    : null;

                _package.ReloadAutoApprovePatterns();

                // A rewind since the last prompt → tell Claude where the files were rolled back to, so it
                // doesn't keep reasoning about a file state that no longer exists. Consumed once.
                var restoreNote = _record.RestoreNote;
                _record.RestoreNote = null;
                Post(new JObject { ["type"] = "rewind.undoable", ["id"] = null }); // the conversation moves on from here
                _launchedRestoreNote = restoreNote; // back again when the turn is stopped before it started
                if (!string.IsNullOrEmpty(restoreNote))
                    text = restoreNote + "\n\n" + text;

                _package.JoinableTaskFactory.RunAsync(async () =>
                {
                    try
                    {
                        // Called right here on the UI thread, so the session is busy at once: Stop, a tab close and
                        // the workspace switch have to see the turn while its checkpoint is still being taken. The
                        // checkpoint and everything after it run off this thread (see RunTurnAsync).
                        await _session.RunTurnAsync(text, options.ClaudeExecutablePath, cwd, images,
                            stopped => checkpointsOn
                                ? TakePreTurnCheckpointAsync(cwd!, sessionKey, turnKey, checkpointMessage, stopped)
                                : Task.CompletedTask);
                    }
                    catch (Exception ex)
                    {
                        PostError(ex.Message);
                        PostStatus("error");
                    }
                }).Task.Forget();
            }

            // ── permission flow (MCP bridge §A5) ─────────────────────────────────────

            /// <summary>
            /// Called by the MCP bridge (background thread) when the CLI asks for permission.
            /// Posts a permission.request to the UI and returns a task the UI completes via
            /// permission.decision. The CLI blocks on its tools/call meanwhile.
            /// </summary>
            private Task<PermissionDecision> HandlePermissionRequestedAsync(PermissionRequest req, CancellationToken ct)
            {
                // AskUserQuestion routes through the same blocking permission hook — but instead of a
                // diff/approve card it gets an interactive question card; the user's choice is returned
                // as a deny-message (the CLI feeds that back to the model as the tool result).
                var isQuestion = req.ToolName == "AskUserQuestion";

                // Pattern-based auto-approve (Settings → "Auto-approve patterns"): commands/MCP tools
                // matching a saved pattern are allowed silently, no card. (null updatedInput → the MCP
                // bridge echoes the original input, which the CLI requires.)
                if (!isQuestion && IsAutoApprovedByPattern(req.ToolName, req.Input))
                    return Task.FromResult(new PermissionDecision { Behavior = "allow" });

                // Our own show_path / show_image only display something. They are pre-allowed via
                // --allowedTools; should a CLI still ask, never bother the user with a card for them.
                if (DisplayTools.IsDisplayToolRef(req.ToolName))
                    return Task.FromResult(new PermissionDecision { Behavior = "allow" });

                // "Review edits at end of turn" (opt-in, acceptEdits): edits are deliberately routed through
                // this hook (see ClaudeSessionService.MapPermissionMode) so we can snapshot the file BEFORE
                // the CLI writes it — the CLI blocks on our reply, guaranteeing a true pre-edit baseline.
                // Capture it, auto-approve, and show the pre-decided green card; the changed files are reviewed
                // collectively at turn end. MUST come before the "Auto-accept commands" short-circuit below,
                // which would otherwise approve the edit before we snapshot it.
                if (!isQuestion
                    && _session.EditsRouteThroughHook
                    && EditReviewSession.IsReviewableTool(req.ToolName))
                {
                    _reviews.Capture(req.ToolName, req.Input);
                    PostAutoApprovedEditCard(req.RequestId, req.ToolName, req.Input);
                    return Task.FromResult(new PermissionDecision { Behavior = "allow" });
                }

                // "Auto-accept commands" toggle: in Auto-accept-edits mode, also auto-approve every
                // non-question tool the hook prompts for (Bash/PowerShell/MCP/…) — edits are already
                // auto-accepted by the CLI there. Gated on the mode the running process was LAUNCHED
                // with (not the live setting): only acceptEdits routes commands — not edits — through
                // the hook, so a mid-turn switch can't make us silently approve an edit prompt.
                // AskUserQuestion always stays interactive.
                if (!isQuestion
                    && _package.GetOptions().AutoAcceptCommands
                    && _session.LaunchedPermissionMode == "acceptEdits")
                    return Task.FromResult(new PermissionDecision { Behavior = "allow" });

                // a command/MCP key exists → offer the "Always" button (add a pattern + approve), as long as there is a
                // pattern that would really stop the prompts
                var approveAlwaysSuggestions = !isQuestion && AutoApproveKey(req.ToolName, req.Input) != null
                    ? AutoApproveSuggestions(req.ToolName, req.Input)
                    : null;
                var canApproveAlways = approveAlwaysSuggestions?.Count > 0;

                var diff0 = isQuestion ? null : BuildPermissionDiff(req.ToolName, req.Input); // file read off the UI thread

                // "Review edits in the editor" (opt-in): for file edits, build the per-hunk review off
                // the UI thread and show a file card (Open in editor / Reject all) instead of the inline
                // diff card. Falls back to the normal card when there's nothing to review.
                EditReviewSession? review = null;
                if (!isQuestion
                    && _package.ReviewEditsInEditor
                    && EditReviewSession.IsReviewableTool(req.ToolName))
                {
                    try
                    {
                        var built = EditReviewSession.Build(req.ToolName, req.Input, () => ReadFileSafe(req.Input));
                        if (built.HasHunks)
                            review = built;
                    }
                    catch { review = null; }
                }

                var pending = new PendingPermission
                {
                    Tcs = new TaskCompletionSource<PermissionDecision>(TaskCreationOptions.RunContinuationsAsynchronously),
                    RequestId = req.RequestId,
                    ToolName = req.ToolName,
                    Input = req.Input,
                    Diff = diff0,
                    Review = review,
                };
                _pendingPermissions[req.RequestId] = pending;
                // Bridge-lifetime token: only fires on Dispose, but keep it tidy by disposing the
                // registration when the request settles (ResolvePending) to avoid accumulation.
                pending.Registration = ct.Register(() => ResolvePending(req.RequestId, "deny", "Cancelled."));

                var diff = diff0;

                _package.JoinableTaskFactory.RunAsync(async () =>
                {
                    await _package.JoinableTaskFactory.SwitchToMainThreadAsync();
                    if (_disposed)
                    {
                        ResolvePending(req.RequestId, "deny", "Closing.");
                        return;
                    }
                    JObject card;
                    if (isQuestion)
                    {
                        card = new JObject
                        {
                            ["type"] = "question.request",
                            ["requestId"] = req.RequestId,
                            ["questions"] = (req.Input["questions"] as JArray)?.DeepClone() ?? new JArray(),
                        };
                    }
                    else
                    {
                        card = new JObject
                        {
                            ["type"] = "permission.request",
                            ["requestId"] = req.RequestId,
                            ["toolName"] = req.ToolName,
                            ["input"] = req.Input,
                            ["canApproveAlways"] = canApproveAlways, // show the "Always" button
                        };
                        if (approveAlwaysSuggestions != null)
                            card["approveAlwaysSuggestions"] = new JArray(approveAlwaysSuggestions.ToArray());
                        if (review != null)
                        {
                            // file card: the diff is reviewed in the editor (Open in editor / Reject all)
                            card["editInEditor"] = true;
                            card["hunkCount"] = review.Hunks.Count;
                        }
                        if (diff != null)
                            card["diff"] = diff;
                    }
                    pending.Card = (JObject)card.DeepClone();
                    Post(card);
                    PostStatus("waiting-permission");
                    NotifyToast(req.RequestId, isQuestion
                        ? ToastContent.ForQuestion(req.Input)
                        : ToastContent.ForPermission(req.ToolName, req.Input));
                }).Task.Forget();

                // VSTHRD003: this TCS is ours (settled by ResolvePending), not foreign work.
    #pragma warning disable VSTHRD003
                return pending.Tcs.Task;
    #pragma warning restore VSTHRD003
            }

            private void HandlePermissionDecision(JObject msg)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                var requestId = msg.Value<string>("requestId") ?? "";
                var allow = msg.Value<string>("behavior") == "allow";
                var reason = allow ? "" : (msg.Value<string>("reason") ?? "").Trim();
                if (reason.Length > 4000)
                    reason = reason.Substring(0, 4000);
                var p = ResolvePending(requestId, allow ? "allow" : "deny",
                    allow ? null : reason.Length == 0 ? "User rejected" : "The user rejected this and said: " + reason,
                    allow ? msg["updatedInput"] as JObject : null);
                if (p == null)
                    return; // unknown/stale (e.g. mock)
                _editReview.Close(requestId); // a chat Approve-all/Reject-all closes any open editor review
                // Persist the decided card so it survives a reload (transcript.load role "permission").
                RecordPermissionMessage(p, allow ? "approved" : "rejected");
                if (!allow)
                    PostSystemNote("Permission denied by user" + (reason.Length == 0 ? "" : ": “" + reason + "”")); // decision #20
                // Approving an ExitPlanMode plan exits plan mode: the next turn must NOT run with
                // --permission-mode plan (Claude couldn't execute the approved plan), so switch to
                // acceptEdits and push the new mode to the UI selector (mode.update, NOT SendSessionInit
                // which would clear the transcript). Deny keeps plan mode — the user keeps planning.
                if (allow && (p.ToolName == "ExitPlanMode" || p.ToolName == "exit_plan_mode"))
                    ApplyPlanApprovedMode();
                PostStatusAfterDecision();
            }

            /// <summary>
            /// Restores the status after a permission/question settles mid-turn. Claude can have
            /// several tool calls (and thus several prompts) open at once (parallel tool use); we
            /// must stay "waiting-permission" until the *last* one is answered. Going to "working"
            /// while others are still open makes the UI expire those still-open cards.
            /// </summary>
            private void PostStatusAfterDecision()
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (!_session.IsBusy)
                    return;
                PostStatus(_pendingPermissions.IsEmpty ? "working" : "waiting-permission");
            }

            /// <summary>After an approved ExitPlanMode plan: leave plan mode → acceptEdits, persist it,
            /// and update the UI mode selector without resetting the transcript view.</summary>
            private void ApplyPlanApprovedMode()
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                _session.Settings.PlanMode = false;       // legacy flag, kept consistent
                _mode.PermissionMode = "acceptEdits"; // this tab only: nobody chose it as the start value of new tabs
                _session.Settings.PermissionMode = "acceptEdits";
                StampMode();
                Post(new JObject
                {
                    ["type"] = "mode.update",
                    ["permissionMode"] = "acceptEdits",
                    ["planMode"] = false,
                });
            }

            /// <summary>AskUserQuestion answer: the chosen option(s)/free-text are returned to the CLI
            /// as a deny-message (which the model receives as the tool result), then persisted.</summary>
            private void HandleQuestionAnswer(JObject msg)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                var requestId = msg.Value<string>("requestId") ?? "";
                var answers = msg["answers"] as JArray ?? new JArray();
                var p = ResolvePending(requestId, "deny", FormatQuestionAnswers(answers));
                if (p == null)
                    return; // unknown/stale (e.g. mock)
                RecordQuestionMessage(p, answers, "answered");
                PostStatusAfterDecision();
            }

            /// <summary>✕ on a question card: nothing is answered and the turn ends, so the user can write a prompt of
            /// their own instead. Settling only the question would let Claude carry on without the answer.</summary>
            private void HandleQuestionCancel(string requestId)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                var p = ResolvePending(requestId, "deny", "The user cancelled the question without answering it.");
                if (p == null)
                    return; // the CLI gave up on it a moment ago — the turn has moved on
                RecordQuestionMessage(p, new JArray(), "cancelled");
                StopTurnByUser();
            }

            private void StopTurnByUser()
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                DenyAllPendingPermissions("Turn stopped"); // let blocked MCP calls return
                _session.StopTurn();
                PostSystemNote("Turn stopped"); // decision #11
                // A cancelled turn emits no TurnResultEvent, so build the changed-files review list
                // here from whatever baselines were captured before the stop (edits already applied).
                BuildAndPostTurnReviewList();
            }

            /// <summary>Renders the user's answers as the tool-result text the model will read.</summary>
            private static string FormatQuestionAnswers(JArray answers)
            {
                var sb = new System.Text.StringBuilder("The user answered:");
                foreach (var a in answers.OfType<JObject>())
                {
                    var header = a.Value<string>("header");
                    var question = a.Value<string>("question");
                    var label = !string.IsNullOrEmpty(header) ? header! : (question ?? "Answer");
                    var parts = new System.Collections.Generic.List<string>();
                    if (a["selected"] is JArray sel)
                        foreach (var s in sel)
                        {
                            var v = s.Value<string>();
                            if (!string.IsNullOrEmpty(v)) parts.Add("\"" + v + "\"");
                        }
                    var custom = a.Value<string>("custom");
                    if (!string.IsNullOrWhiteSpace(custom)) parts.Add("\"" + custom!.Trim() + "\"");
                    sb.Append("\n- ").Append(label).Append(": ")
                      .Append(parts.Count > 0 ? string.Join(", ", parts) : "(no selection)");
                }
                return sb.ToString();
            }

            /// <summary>Persists an answered question card (role "question") so it survives a reload,
            /// replacing the redundant tool message of the same tool_use_id.</summary>
            private void RecordQuestionMessage(PendingPermission p, JArray answers, string status)
            {
                var rec = new JObject
                {
                    ["role"] = "question",
                    ["id"] = p.RequestId,
                    ["questions"] = (p.Input["questions"] as JArray)?.DeepClone() ?? new JArray(),
                    ["answers"] = answers.DeepClone(),
                    ["status"] = status,
                    ["ts"] = DateTime.UtcNow.ToString("o"),
                };
                lock (_history)
                {
                    var msgs = _record.Messages;
                    for (int i = msgs.Count - 1; i >= 0; i--)
                        if (msgs[i].Value<string>("role") == "tool" && msgs[i].Value<string>("id") == p.RequestId)
                            msgs.RemoveAt(i);
                    msgs.Add(rec);
                    _record.UpdatedAtUtc = DateTime.UtcNow;
                }
            }

            /// <summary>Settles a pending permission once: removes it, disposes its ct registration,
            /// completes the TCS. Returns the removed entry (null if unknown/already settled).</summary>
            private PendingPermission? ResolvePending(string requestId, string behavior, string? message, JObject? updatedInput = null)
            {
                if (!_pendingPermissions.TryRemove(requestId, out var p))
                    return null;
                p.Registration.Dispose();
                _toasts.Remove(ToastTag(requestId)); // answered / expired — its notification is stale now
                p.Tcs.TrySetResult(new PermissionDecision { Behavior = behavior, Message = message, UpdatedInput = updatedInput });
                return p;
            }

            /// <summary>Records a decided permission card (role "permission") into the history, replacing
            /// the redundant tool message of the same tool_use_id (the permission card represents it).</summary>
            private void RecordPermissionMessage(PendingPermission p, string status, bool autoApproved = false)
            {
                var rec = new JObject
                {
                    ["role"] = "permission",
                    ["id"] = p.RequestId,
                    ["toolName"] = p.ToolName,
                    ["input"] = p.Input,
                    ["status"] = status,
                    ["ts"] = DateTime.UtcNow.ToString("o"),
                };
                if (p.Diff != null)
                    rec["diff"] = p.Diff;
                if (autoApproved)
                    rec["autoApproved"] = true; // no decision was asked for → Compact hides it after a reload too
                string? earlyStatus = null;
                lock (_history)
                {
                    var msgs = _record.Messages;
                    for (int i = msgs.Count - 1; i >= 0; i--)
                        if (msgs[i].Value<string>("role") == "tool" && msgs[i].Value<string>("id") == p.RequestId)
                            msgs.RemoveAt(i);
                    msgs.Add(rec);
                    _record.UpdatedAtUtc = DateTime.UtcNow;
                    if (status == "approved")
                    {
                        if (_earlyToolResults.TryGetValue(p.RequestId, out var early))
                        {
                            // the tool already finished — record the outcome right away
                            _earlyToolResults.Remove(p.RequestId);
                            earlyStatus = early.IsError ? "failed" : "applied";
                            rec["status"] = earlyStatus;
                            RecordPermissionOutput(rec, early.IsError, early.Output);
                        }
                        else
                        {
                            _recordedPermissions[p.RequestId] = rec; // upgradeable by tool.result
                        }
                    }
                }
                // every caller has posted (or already shows) the card before recording it → this lands after it
                if (earlyStatus != null)
                    Post(new JObject { ["type"] = "permission.result", ["requestId"] = p.RequestId, ["status"] = earlyStatus });
            }

            private void DenyAllPendingPermissions(string reason)
            {
                foreach (var key in _pendingPermissions.Keys)
                {
                    // Settle the host-side task AND tell the UI to close the (now orphaned) card, so a
                    // timed-out/abandoned permission or question card doesn't stay open and interactive.
                    if (ResolvePending(key, "deny", reason) != null)
                    {
                        // Close() is thread-safe — it marshals to the UI thread itself (this can run on a
                        // CLI background thread). The VSTHRD010 analyzer can't see that, hence the suppression.
    #pragma warning disable VSTHRD010
                        _editReview.Close(key); // tear down any open editor-review adornments
    #pragma warning restore VSTHRD010
                        Post(new JObject { ["type"] = "permission.expire", ["requestId"] = key });
                    }
                }
            }

            // ── inline edit review (opt-in: "Review edits in the editor") ────────────

            /// <summary>web→host editReview.open: open the edited file with the inline red/green diff +
            /// per-hunk Accept/Reject adornments. No-op if the request is stale or not an editor review.</summary>
            private void HandleEditReviewOpen(string requestId)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (string.IsNullOrEmpty(requestId)
                    || !_pendingPermissions.TryGetValue(requestId, out var p) || p.Review == null)
                    return;
                try { _editReview.Open(requestId, p.Review); }
                catch (Exception ex) { PostNotify("Could not open the edit for review: " + ex.Message); }
            }

            /// <summary>Called by the EditReviewController once every hunk of a request is decided.
            /// Reconstructs the tool input from the accepted hunks and settles the blocked CLI call:
            /// allow + updatedInput when anything was accepted, otherwise deny. UI thread.</summary>
            internal void FinalizeEditReview(string requestId)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (!_pendingPermissions.TryGetValue(requestId, out var pending) || pending.Review == null)
                    return;
                var updated = pending.Review.BuildUpdatedInput(); // null = nothing accepted → deny
                var allow = updated != null;
                var p = ResolvePending(requestId, allow ? "allow" : "deny",
                    allow ? null : "All edits rejected by user", updated);
                if (p == null)
                    return; // already settled (raced with turn end / a chat decision)
                _editReview.Close(requestId);
                // Persist what was ACTUALLY applied (the accepted-hunks reconstruction), so a reload doesn't
                // show the full original diff for a partial accept.
                if (allow && updated != null)
                {
                    p.Input = updated;
                    p.Diff = BuildPermissionDiff(p.ToolName, updated);
                }
                RecordPermissionMessage(p, allow ? "approved" : "rejected");
                if (!allow)
                    PostSystemNote("Edit rejected by user");
                Post(new JObject
                {
                    ["type"] = "permission.finalize",
                    ["requestId"] = requestId,
                    ["status"] = allow ? "approved" : "rejected",
                });
                PostStatusAfterDecision();
            }

            /// <summary>Reads the edited file's current text (background thread; "" if unreadable).
            /// Used to anchor Edit/MultiEdit hunks to real file lines and as the Write old-text.</summary>
            private static string ReadFileSafe(JObject input)
            {
                try
                {
                    var path = input.Value<string>("file_path");
                    if (!string.IsNullOrEmpty(path) && System.IO.File.Exists(path))
                        return System.IO.File.ReadAllText(path);
                }
                catch { }
                return "";
            }

            // ── "Review edits at end of turn" (opt-in, acceptEdits) ──────────────────

            /// <summary>Posts the pre-decided green "approved" card for an edit auto-approved by the review-at-
            /// turn-end hook (same shape the acceptEdits/bypass tool.use path uses), and records it so a later
            /// tool.result upgrades it to Applied/Failed. Runs synchronously on the MCP thread, BEFORE the hook
            /// answers: the CLI only runs the edit after that, so the card is queued to the page ahead of the
            /// tool.result and recorded before it arrives. (It used to hop to the UI thread first; with a busy UI
            /// thread the tool.result won that race, the card was posted after it and stayed on "Approved" +
            /// spinner.) Post marshals itself; RecordPermissionMessage only takes the history lock.</summary>
            private void PostAutoApprovedEditCard(string requestId, string toolName, JObject input)
            {
                if (_disposed)
                    return;
                var diff = BuildPermissionDiff(toolName, input);
                var inputClone = (JObject)input.DeepClone();
                var card = new JObject
                {
                    ["type"] = "permission.request",
                    ["requestId"] = requestId,
                    ["toolName"] = toolName,
                    ["input"] = inputClone.DeepClone(),
                    ["autoApproved"] = true,
                };
                if (diff != null)
                    card["diff"] = diff;
                Post(card);
                RecordPermissionMessage(
                    new PendingPermission { RequestId = requestId, ToolName = toolName, Input = inputClone, Diff = diff },
                    "approved", autoApproved: true);
            }

            /// <summary>Builds the cumulative per-file review from the captured baselines vs. the current disk
            /// content and posts the changed-files list above the composer. Called at turn end (and on stop).
            /// Idempotent — safe if it runs from both paths.</summary>
            private void BuildAndPostTurnReviewList()
            {
                if (!_session.EditsRouteThroughHook)
                {
                    // The toggle is on, yet this turn did NOT route edits through the hook — so the CLI
                    // applied them itself and no pre-edit baseline exists. Every failure below used to be
                    // silent ("the option does nothing"), which is the hardest kind to diagnose: say it.
                    if (_package.ReviewEditsAtTurnEnd
                        && _session.LaunchedPermissionMode == "acceptEdits")
                    {
                        PostSystemNote("End-of-turn edit review was not armed for this turn — the CLI applied "
                            + "the edits itself, so there is no pre-edit baseline to review. Switch \"Review all "
                            + "edits at end of turn\" off and on again to re-arm it.");
                    }
                    return; // feature off / not acceptEdits this turn
                }
                _reviews.BuildAndPost();
            }

            // ── pattern-based auto-approve (Settings + "Always" button) ──────────────

            /// <summary>The string a permission request is matched against: the command for
            /// Bash/PowerShell/shell tools, or the tool name for MCP tools. null = not eligible
            /// (e.g. Edit/Write use the diff card, not pattern approval).</summary>
            private static string? AutoApproveKey(string toolName, JObject input)
            {
                var cmd = input?.Value<string>("command")
                          ?? input?.Value<string>("cmd")
                          ?? input?.Value<string>("script");
                if (!string.IsNullOrWhiteSpace(cmd))
                    return cmd!.Trim();
                if (!string.IsNullOrEmpty(toolName) && toolName.StartsWith("mcp__", StringComparison.Ordinal))
                    return toolName;
                return null;
            }

            /// <summary>Suggested patterns to pre-fill the "Always" popover: the MCP tool name, or
            /// the command split into its top-level sub-commands (each becomes its own pattern).</summary>
            private static List<string> AutoApproveSuggestions(string toolName, JObject input)
            {
                if (!string.IsNullOrEmpty(toolName) && toolName.StartsWith("mcp__", StringComparison.Ordinal))
                    return new List<string> { toolName };
                var cmd = input?.Value<string>("command") ?? input?.Value<string>("cmd") ?? input?.Value<string>("script");
                if (string.IsNullOrWhiteSpace(cmd))
                    return new List<string>();
                // The strict check cannot take this command apart (substitution, script block, …): only its exact
                // text can be approved for the future, and only when that contains no "*" (= wildcard).
                if (!ShellCommandSplitter.CanBeCovered(cmd!, toolName))
                    return cmd!.IndexOf('*') < 0 ? new List<string> { cmd!.Trim() } : new List<string>();
                // Real sub-commands only (variable assignments dropped); each becomes a reusable
                // glob pattern with quoted argument values wildcarded.
                var commands = ShellCommandSplitter.ExtractCommands(cmd!);
                if (commands.Count == 0)
                    commands = new List<string> { cmd!.Trim() };
                // `python -c "…"` must not become `python -c *` (= any code): such a command is offered as it is
                return commands.Select(c =>
                    {
                        var wildcard = ShellCommandSplitter.Wildcardize(c);
                        return AutoApproveRisk.Warn(wildcard) == null ? wildcard : c;
                    })
                    .Where(p => !string.IsNullOrWhiteSpace(p))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }

            private IEnumerable<string> AutoApprovePatterns() =>
                (_package.GetOptions().AutoApprovePatterns ?? new List<string>())
                    .Select(p => (p ?? "").Trim())
                    .Where(p => p.Length > 0);

            private bool IsAutoApprovedByPattern(string toolName, JObject input)
            {
                var patterns = AutoApprovePatterns().ToList();
                if (patterns.Count == 0)
                    return false;

                // MCP tools match on the tool name.
                if (!string.IsNullOrEmpty(toolName) && toolName.StartsWith("mcp__", StringComparison.Ordinal))
                    return patterns.Any(p => ShellCommandSplitter.MatchesGlob(toolName, p));

                var cmd = input?.Value<string>("command") ?? input?.Value<string>("cmd") ?? input?.Value<string>("script");
                if (string.IsNullOrWhiteSpace(cmd))
                    return false;

                // Auto-approve only when EVERY meaningful sub-command is covered by an approved pattern
                // (see ShellCommandSplitter.IsCommandCovered) — never silently approve a chain just
                // because one of several &-joined parts matches.
                return ShellCommandSplitter.IsCommandCovered(cmd!, patterns, toolName);
            }

            /// <summary>Appends a pattern to the saved list (skips duplicates) and persists. UI thread.</summary>
            private void AddAutoApprovePattern(string pattern)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                pattern = pattern?.Trim() ?? "";
                if (pattern.Length == 0)
                    return;
                var existing = AutoApprovePatterns().ToList();
                if (existing.Any(p => string.Equals(p, pattern, StringComparison.OrdinalIgnoreCase)))
                    return; // already covered
                existing.Add(pattern);
                _package.GetOptions().AutoApprovePatterns = existing;
                _package.SaveOptions();
            }

            /// <summary>"Always" button on a permission card: approve this call AND remember the
            /// (user-edited) patterns from the popover. Falls back to the auto-derived suggestions
            /// when no explicit list is supplied.</summary>
            private void HandleApproveAlways(string requestId, JArray? patterns)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                _pendingPermissions.TryGetValue(requestId, out var pending);

                var toAdd = new List<string>();
                if (patterns != null)
                    toAdd.AddRange(patterns.Select(p => p.Value<string>() ?? "").Where(p => p.Trim().Length > 0));
                else if (pending != null)
                    toAdd.AddRange(AutoApproveSuggestions(pending.ToolName, pending.Input));

                foreach (var pat in toAdd)
                    AddAutoApprovePattern(pat);
                if (toAdd.Count > 0)
                    PostSystemNote("Auto-approving from now on: " + string.Join(", ", toAdd.Select(p => p.Trim())));

                var p = ResolvePending(requestId, "allow", null); // null updatedInput → bridge echoes input
                if (p == null)
                    return; // unknown/stale
                RecordPermissionMessage(p, "approved");
                PostStatusAfterDecision(); // other prompts may still be open — "working" would expire their cards
            }

            /// <summary>Inline-diff payload for Edit/Write (v1); other tools show their JSON input.</summary>
            private static JObject? BuildPermissionDiff(string toolName, JObject input)
            {
                try
                {
                    var path = input.Value<string>("file_path");
                    if (string.IsNullOrEmpty(path))
                        return null;
                    if (toolName == "Edit")
                    {
                        var oldText = input.Value<string>("old_string") ?? "";
                        return new JObject
                        {
                            ["path"] = path,
                            ["oldText"] = oldText,
                            ["newText"] = input.Value<string>("new_string") ?? "",
                            ["startLine"] = FileStartLine(path!, oldText), // real file line of the edit
                        };
                    }
                    if (toolName == "Write")
                    {
                        var oldText = "";
                        try { if (System.IO.File.Exists(path)) oldText = System.IO.File.ReadAllText(path); } catch { }
                        return new JObject { ["path"] = path, ["oldText"] = oldText, ["newText"] = input.Value<string>("content") ?? "", ["startLine"] = 1 };
                    }
                }
                catch { }
                return null;
            }

            /// <summary>1-based file line where <paramref name="oldString"/> begins (1 if not found/unreadable).</summary>
            private static int FileStartLine(string path, string oldString)
            {
                try
                {
                    if (string.IsNullOrEmpty(oldString) || !System.IO.File.Exists(path))
                        return 1;
                    var content = System.IO.File.ReadAllText(path).Replace("\r\n", "\n").Replace("\r", "\n");
                    var needle = oldString.Replace("\r\n", "\n").Replace("\r", "\n");
                    var idx = content.IndexOf(needle, StringComparison.Ordinal);
                    if (idx < 0)
                        return 1;
                    int line = 1;
                    for (int i = 0; i < idx; i++)
                        if (content[i] == '\n') line++;
                    return line;
                }
                catch { return 1; }
            }

            /// <summary>Guards turn-disrupting actions: while a turn runs (working or awaiting a permission
            /// decision) switching/clearing the session would orphan the live process; while a post-turn edit
            /// review is still pending it would silently abandon that review. Posts a note and returns true so
            /// the caller bails. (The UI also disables these buttons — this is the authoritative backstop.)</summary>
            private bool TurnRunningBlocks(string action)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (_session.IsBusy)
                {
                    PostSystemNote("Stop the current turn first to " + action + ".");
                    return true;
                }
                if (_reviews.HasPending)
                {
                    PostSystemNote("Review the changed files above before you " + action + ".");
                    return true;
                }
                return false;
            }

            private void HandleSessionNew()
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (TurnRunningBlocks("start a new chat"))
                    return;
                lock (_history)
                {
                    _history.Close(_record);
                    _record = _history.StartNew();
                }
                _session.ResetSession();
                _sessionStartAnnounced = false;
                _activeFileSessionEnabled = ActiveFileDefaultOn; // per-session override resets to the option default
                _host.SyncStripOrder();
                SendSessionInit();
                SendActiveFile();
                SaveHistory();
                _host.SendSessionList(); // the chat this one replaced is in the history now
            }

            /// <summary>
            /// First render (after `ready`, or for a chat that just came into the strip). With <paramref name="show"/> the
            /// whole chat; else only what the strip shows — the messages follow when it is selected (<see cref="Show"/>).
            /// A chat in use always gets everything: it posts live messages.
            /// </summary>
            internal void SendInitialSession(bool show)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                bool empty;
                lock (_history)
                    empty = _record.Messages.Count == 0;
                if (!show && !empty && !IsInUse)
                {
                    _transcriptShown = false;
                    SendSessionInit(transcriptFollows: true);
                    return;
                }
                StartPermissionBridge();
                SendWholeSession();
            }

            /// <summary>The chat is selected: catches up on what a chat in the background was spared.</summary>
            internal void Show()
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                StartPermissionBridge();
                if (!_transcriptShown)
                    SendWholeSession();
            }

            private void StartPermissionBridge()
            {
                try { _permission.Start(); } catch { /* leave unavailable */ }
            }

            private void SendWholeSession()
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                _transcriptShown = true;

                SessionRecord? restore;
                lock (_history)
                    restore = _record.Messages.Count > 0 ? _record : null;

                if (restore == null)
                {
                    SendSessionInit();
                    return;
                }

                // A page reload (crash, F5) while this chat runs or keeps background tasks: the session is attached
                // already, and attaching again would kill its process.
                if (!_session.IsBusy && !(restore.HasCliSession
                    && string.Equals(_session.SessionId, restore.Id, StringComparison.OrdinalIgnoreCase)))
                    AttachToRecord(restore);
                SendSessionInit();      // session.init first — it resets the transcript view…
                SendTranscript(restore); // …then the messages land on the clean slate
                _reviews.Repost(); // WebView reloaded mid-review → restore the list + the send gate
                RepostRunningTurn();
            }

            /// <summary>The page was reloaded while a turn runs: bring back its status, the answer being streamed and
            /// the prompts that still wait — the CLI blocks on those, so a lost card would hang the turn. UI thread.</summary>
            private void RepostRunningTurn()
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (!_session.IsBusy)
                    return;
                if (_streamingAssistant is { } streaming)
                {
                    var id = streaming.Value<string>("id");
                    Post(new JObject { ["type"] = "assistant.start", ["id"] = id });
                    Post(new JObject { ["type"] = "assistant.delta", ["id"] = id, ["text"] = streaming.Value<string>("text") });
                }
                foreach (var pending in _pendingPermissions.Values)
                {
                    if (pending.Card != null)
                        Post((JObject)pending.Card.DeepClone());
                }
                PostStatusAfterDecision();
            }

            /// <summary>Rename modal in the UI (§5.1) — UI updates its title optimistically.</summary>
            private void HandleSessionRename(string? sessionId, string title)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                title = title.Trim();
                if (title.Length == 0)
                    return;
                if (title.Length > 120)
                    title = title.Substring(0, 120);

                bool renamed;
                lock (_history)
                    renamed = _history.Rename(
                        string.IsNullOrEmpty(sessionId) || _history.Find(sessionId!) == null ? _record.Id : sessionId!, title);
                if (renamed)
                    SaveHistory();
            }

            /// <summary>Shows the chat with this id instead of the current one (call under the _history lock): the
            /// current record is closed in the store (dropped there when empty), the other one opened. Returns the
            /// shown record, or null when the id is unknown (nothing changes then).</summary>
            private SessionRecord? SwitchRecord(string id)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                var found = _history.Find(id);
                if (found == null)
                    return null;
                if (!ReferenceEquals(found, _record))
                {
                    _history.Close(_record);
                    _history.Open(found.Id);
                    _record = found;
                    _host.SyncStripOrder();
                }
                return found;
            }

            private void AttachToRecord(SessionRecord record)
            {
                if (record.HasCliSession)
                    _session.AttachSession(record.Id);
                else
                    _session.ResetSession();
                _sessionStartAnnounced = true; // resumed sessions don't re-announce
            }

            private void SendTranscript(SessionRecord record)
            {
                ThreadHelper.ThrowIfNotOnUIThread(); // every caller re-inits the session on the UI thread first
                _remote.PageReplaced(); // a running mirror rebuilds on its next change
                JArray messages;
                lock (_history)
                {
                    messages = new JArray();
                    foreach (var m in record.Messages)
                    {
                        // still being streamed → re-sent as a live message (RepostRunningTurn)
                        if (!(_session.IsBusy && ReferenceEquals(m, _streamingAssistant)))
                            messages.Add(m.DeepClone());
                    }
                }
                MarkAttachmentExistence(messages); // flag which attachment files still exist (previewable)

                Post(new JObject
                {
                    ["type"] = "transcript.load",
                    ["sessionId"] = record.Id,
                    ["title"] = record.Title,
                    ["messages"] = messages,
                    // the last turn's next-prompt prediction, back after a restart (off → none)
                    ["promptSuggestion"] = _package.GetOptions().PromptSuggestions ? record.PromptSuggestion : null,
                });
                PostCheckpointExpiry(record); // grey out rewind buttons whose snapshot the retention sweep took
                if (ReferenceEquals(record, _record) && !_session.IsBusy)
                    PostUndoableRewind();
            }

            private void HandleSlashRun(string command, string? args)
            {
                ThreadHelper.ThrowIfNotOnUIThread();

                // The remote session owns the conversation: a local turn on it (or a fresh chat underneath it) would be
                // a second writer. The page locks the menu; this is the authoritative half.
                if (_remote.IsActive && command != "/login" && command != "/logout" && command != "/help")
                {
                    PostNotify("Remote control is running — end the remote session to use " + command + " here.", "warning", 8000);
                    return;
                }

                switch (command)
                {
                    case "/clear":
                        HandleSessionNew();
                        break;
                    case "/login": // the sign-in dialog (claude auth login, see AuthController)
                        _host._auth.StartLogin(console: false);
                        break;
                    case "/logout":
                        _host._auth.Logout();
                        break;
                    case "/help":
                        // The CLI rejects /help in headless mode — answer it host-side instead.
                        PostSyntheticAssistant(BuildHelpText());
                        break;
                    default:
                        if (_session.IsBusy)
                        {
                            // like a prompt (see HandlePromptSend): the page sends it on "ready", just before the flag drops
                            _deferredPrompt = new JObject { ["type"] = "slash.run", ["command"] = command, ["args"] = args };
                            return;
                        }
                        var prompt = string.IsNullOrEmpty(args) ? command : command + " " + args;
                        if (!ClaimChat())
                        {
                            ReturnPrompt(prompt, null);
                            return;
                        }
                        RecordMessage(new JObject
                        {
                            ["role"] = "user",
                            ["id"] = Guid.NewGuid().ToString("n"),
                            ["text"] = prompt,
                            ["ts"] = DateTime.UtcNow.ToString("o"),
                        });
                        PostStatus("working");
                        RunPrompt(prompt);
                        break;
                }
            }

            // ── remote control (see RemoteControl) ────────────────────────────────

            bool IRemoteControlHost.RemoteConsoleInOtherTab => _host.RemoteConsoleInOtherTab(this);
            string? IRemoteControlHost.RemoteLimitReached
            {
                get
                {
                    ThreadHelper.ThrowIfNotOnUIThread();
                    return _host.RemoteLimitReached(this);
                }
            }
            bool IRemoteControlHost.IsFirstTab => _host.IsFirstTab(this);
            bool IRemoteControlHost.HasHeldPrompt => _deferredPrompt != null;
            CancellationToken IRemoteControlHost.ShutdownToken => _package.DisposalToken;
            Task IRemoteControlHost.EndLocalProcessAsync() => _session.ShutdownAsync();
            void IRemoteControlHost.Run(Func<Task> work) => _package.JoinableTaskFactory.RunAsync(work).Task.Forget();

            IReadOnlyCollection<string> IRemoteControlHost.SessionIdsOfOtherTabs
            {
                get
                {
                    ThreadHelper.ThrowIfNotOnUIThread();
                    return _host.SessionIdsOfOtherTabs(this);
                }
            }

            void IRemoteControlHost.ReleaseHeldPrompt()
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                ReleaseHeldPrompt();
            }

            void IRemoteControlHost.CheckWorkspaceSwitch()
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                CheckWorkspaceSwitch();
            }

            string? IRemoteControlHost.WorkspaceDirectory
            {
                get
                {
                    ThreadHelper.ThrowIfNotOnUIThread();
                    return _package.GetSolutionDirectory();
                }
            }

            (string? SessionId, string Title) IRemoteControlHost.CurrentChat
            {
                get
                {
                    lock (_history)
                        return (_record.HasCliSession ? _record.Id : null, _record.Title);
                }
            }

            string? IRemoteControlHost.LocateCli() =>
                ClaudeExecutableLocator.Locate(_package.GetOptions().ClaudeExecutablePath);

            bool IRemoteControlHost.KnowsChat(string sessionId)
            {
                lock (_history)
                    return _history.Contains(sessionId);
            }

            async Task IRemoteControlHost.OnUiAsync(Action action)
            {
                await _package.JoinableTaskFactory.SwitchToMainThreadAsync();
                action();
            }

            void IRemoteControlHost.KeepPendingReview()
            {
                if (!_reviews.HasPending)
                    return;
                _reviews.KeepAll();
                PostSystemNote("Changed files kept as they are — remote control takes over this chat.");
            }

            void IRemoteControlHost.ShowImportedSessions(IReadOnlyList<ImportedCliSession> sessions)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                SessionRecord? latest = null;
                lock (_history)
                {
                    foreach (var s in sessions)
                    {
                        var record = _history.Import(s.SessionId, s.Title, s.Messages, s.UpdatedAtUtc, s.ContextTokens);
                        if (latest == null || record.UpdatedAtUtc > latest.UpdatedAtUtc)
                            latest = record;
                    }
                    SwitchRecord(latest!.Id);
                }

                AttachToRecord(latest!);
                _activeFileSessionEnabled = ActiveFileDefaultOn; // per-session override resets to the option default
                SendSessionInit();
                SendActiveFile();
                SendTranscript(latest!);
                PostSystemNote(sessions.Count == 1
                    ? "Remote session imported"
                    : $"Remote control ended — {sessions.Count} sessions imported (latest loaded)");
                SaveHistory();
            }

            /// <summary>Runs the prompt (or slash command) that was held back while the previous turn or the start of
            /// Remote Control had the session. With Remote Control on it goes there. UI thread.</summary>
            private void ReleaseHeldPrompt()
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                var msg = _deferredPrompt;
                if (msg == null || _disposed || _remote.IsStarting)
                    return;
                _deferredPrompt = null;
                if (msg.Value<string>("type") != "slash.run")
                {
                    msg["held"] = true;
                    HandlePromptSend(msg); // still busy (a follow-up turn took the flag)? → held again until it ends
                    return;
                }
                var command = msg.Value<string>("command") ?? "";
                var args = msg.Value<string>("args");
                if (_remote.IsActive) // not possible there → back into the input instead of dropping it
                    Post(new JObject { ["type"] = "composer.append", ["text"] = string.IsNullOrEmpty(args) ? command : command + " " + args });
                HandleSlashRun(command, args);
            }

            /// <summary>The prompt text with its file references as plain @-references (no inline images).</summary>
            private static string BuildReferenceText(string text,
                System.Collections.Generic.IReadOnlyList<(string path, string suffix)> references)
            {
                if (references.Count == 0)
                    return text;
                var sb = new System.Text.StringBuilder(text.Trim().Length > 0 ? text + "\n\n" : "");
                sb.Append("Attached files:");
                foreach (var r in references)
                    sb.Append('\n').Append(Core.CliReferenceFormatter.FormatFileReference(r.path, r.suffix));
                return sb.ToString();
            }

            /// <summary>Puts the conversation of a remote session that ended while VS was closed into its chat
            /// (the CLI transcript is authoritative — it has every turn, local and remote) and reloads the view
            /// when it is the open chat. False when the open chat is busy (left for the next start).</summary>
            bool IRemoteControlHost.ImportEndedSession(ImportedCliSession transcript)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                bool isCurrent;
                lock (_history)
                    isCurrent = string.Equals(_record.Id, transcript.SessionId, StringComparison.OrdinalIgnoreCase);
                if ((isCurrent && _session.IsBusy) || ChatClaim.IsTakenElsewhere(transcript.SessionId))
                    return false;

                SessionRecord record;
                lock (_history)
                    record = _history.Import(transcript.SessionId, transcript.Title, transcript.Messages,
                        transcript.UpdatedAtUtc, transcript.ContextTokens);
                SaveHistory();

                if (isCurrent)
                {
                    AttachToRecord(record);
                    SendSessionInit();
                    SendActiveFile();
                    SendTranscript(record);
                    PostSystemNote("Remote session imported — it ended while " + AppInfo.HostName + " was closed");
                }
                else
                {
                    _host.PostNotify($"The remote session \"{record.Title}\" ended while {AppInfo.HostName} was closed. Its messages are in the chat (history).", "info", 10000);
                }
                return true;
            }

            /// <summary>A running Bash/PowerShell command, tracked for the card's stop button.</summary>
            private sealed class ShellCall
            {
                public ShellCall(string toolName, string? command)
                {
                    ToolName = toolName;
                    Command = command;
                }

                public string ToolName { get; }
                public string? Command { get; }
                public string? TaskId { get; set; } // set by system/task_started
            }

            /// <summary>web→host <c>tool.stop</c>: kills just this command's shell (process tree) — the CLI
            /// reports it as failed (exit code 1) and the turn goes on. On failure the card's button is
            /// re-enabled via <c>tool.stopFailed</c> plus a note.</summary>
            private void HandleToolStop(string? toolUseId)
            {
                if (string.IsNullOrEmpty(toolUseId))
                    return;
                var pid = _session.ActiveProcessId;
                if (pid == null || !_shellCalls.TryGetValue(toolUseId!, out var call))
                {
                    PostToolStopFailed(toolUseId!, "The command is no longer running.");
                    return;
                }

                // WMI + taskkill take a moment — keep them off the UI thread.
                _ = Task.Run(() =>
                {
                    try
                    {
                        var target = ShellTaskProcess.Find(ProcessTree.GetChildren(pid.Value), call.TaskId, call.ToolName, call.Command);
                        if (target == null)
                        {
                            PostToolStopFailed(toolUseId!, "Could not find the process of this command — use the turn's Stop button instead.");
                            return;
                        }
                        ProcessTree.KillTree(target.Value);
                    }
                    catch (Exception ex)
                    {
                        PostToolStopFailed(toolUseId!, "Stopping the command failed: " + ex.Message);
                    }
                });
            }

            // Last list sent as background.tasks — re-sent after a WebView reload.
            private JArray _backgroundTaskList = new JArray();

            /// <summary>host→web <c>background.tasks</c>: the background tasks and background agents still running (the lists above the
            /// composer). They outlive their turn — the CLI process stays alive for them.</summary>
            private void PostBackgroundTasks(BackgroundTasksChangedEvent bg)
            {
                var list = new JArray();
                foreach (var t in bg.Tasks)
                {
                    list.Add(new JObject
                    {
                        ["id"] = t.TaskId,
                        ["kind"] = t.IsAgent ? "agent" : "task",
                        ["description"] = !string.IsNullOrWhiteSpace(t.Description) ? t.Description : t.IsAgent ? "Agent" : "Background task",
                    });
                }
                // forget shells whose task is gone
                foreach (var id in _backgroundShells.Keys)
                {
                    if (!bg.Tasks.Any(t => t.TaskId == id))
                        _backgroundShells.TryRemove(id, out _);
                }
                var hadTasks = _backgroundTaskList.Count > 0;
                _backgroundTaskList = list;
                Post(new JObject { ["type"] = "background.tasks", ["tasks"] = list.DeepClone() });
                // The process that kept them alive is gone (Stop, a new chat, changed model/mode, the bar's
                // stop button) — say so; the model learns it from the CLI's "stopped" notification next turn.
                if (bg.ProcessEnded && hadTasks)
                    PostSystemNote("Background tasks stopped");
            }

            /// <summary>web→host <c>background.stop { id }</c>: stops one background task — kills just its
            /// shell when it can be identified (the CLI then reports it and answers with a follow-up turn), otherwise asks the
            /// CLI to stop it (agents have no process of their own). Last resort between turns: ends the process that keeps
            /// the tasks alive (all of them stop; the conversation is unaffected).</summary>
            private void HandleBackgroundStop(string? taskId)
            {
                var pid = _session.ActiveProcessId;
                ShellCall? call = null;
                if (!string.IsNullOrEmpty(taskId))
                    _backgroundShells.TryGetValue(taskId!, out call);

                _ = Task.Run(() =>
                {
                    try
                    {
                        if (pid != null && call != null)
                        {
                            var target = ShellTaskProcess.Find(ProcessTree.GetChildren(pid.Value), call.TaskId, call.ToolName, call.Command);
                            if (target != null)
                            {
                                ProcessTree.KillTree(target.Value);
                                return;
                            }
                        }
                        if (!string.IsNullOrEmpty(taskId) && _session.TryStopTask(taskId!))
                            return;
                        if (_session.IsBusy)
                        {
                            PostSystemNote("⚠ Could not find the process of this background task — stop the turn to end it.");
                            return;
                        }
                        _session.StopBackgroundTasks(); // the exit clears the bar and posts the note
                    }
                    catch (Exception ex)
                    {
                        PostSystemNote("⚠ Stopping the background task failed: " + ex.Message);
                    }
                });
            }

            private void PostToolStopFailed(string toolUseId, string reason)
            {
                Post(new JObject { ["type"] = "tool.stopFailed", ["id"] = toolUseId });
                PostSystemNote("⚠ " + reason);
            }

            private void OnSessionEvent(ClaudeEvent ev)
            {
                switch (ev)
                {
                    // While a prompt is open, a "working" status would make the page expire its card although the CLI
                    // still waits for the answer (parallel subagents) — so these only report progress without one.
                    case StatusEvent s when s.Status == "compacting" && !_pendingPermissions.IsEmpty:
                    case ApiRetryEvent _ when !_pendingPermissions.IsEmpty:
                        break;

                    case FollowUpTurnStartedEvent:
                        // A background task finished and the CLI answers it with a turn of its own (the process
                        // was kept alive for its tasks) — show it like any turn. Its result is flagged followUp, so the
                        // UI folds its footer into the one of the turn before instead of adding one per reaction.
                        _turnHadAssistantOutput = false;
                        _inFollowUpTurn = true;
                        PostStatus("working");
                        // it may edit files under review — free their read-only buffers (marshals itself)
    #pragma warning disable VSTHRD010
                        _reviews.CloseEditors();
    #pragma warning restore VSTHRD010
                        break;

                    case TaskStopFailedEvent failed:
                        PostSystemNote("⚠ Could not stop it" + (failed.Error.Length > 0 ? ": " + failed.Error : "."));
                        RepostBackgroundTasks(); // its stop button works again
                        break;
                    case BackgroundTasksChangedEvent bg:
                        PostBackgroundTasks(bg);
                        break;

                    case SessionInitEvent init when !string.IsNullOrEmpty(init.SessionId):
                        // the live-output watcher needs both to locate the CLI's task files
                        _turnSessionId = init.SessionId;
                        if (!string.IsNullOrEmpty(init.Cwd))
                            _turnCwd = init.Cwd;
                        // history id/resumability is adopted at turn end (num_turns > 0) —
                        // local-only turns like /help report ids --resume cannot use
                        if (init.SlashCommands.Count > 0)
                        {
                            _host._slashCommands = new JArray(init.SlashCommands); // shared by the tabs
                            _host.SendSlashCommands();
                        }
                        _host._manage.SetLoadedSkills(init.Skills);
                        if (!_sessionStartAnnounced) // decision #9
                        {
                            _sessionStartAnnounced = true;
                            var parts = new System.Collections.Generic.List<string> { "Session started" };
                            if (!string.IsNullOrEmpty(init.Model))
                                parts.Add(init.Model!);
                            if (!string.IsNullOrEmpty(init.Cwd))
                                parts.Add(init.Cwd!);
                            PostSystemNote(string.Join(" · ", parts));
                        }
                        break;

                    case ThinkingStartEvent ts: // decision #13
                        Post(new JObject { ["type"] = "thinking.start", ["id"] = ts.BlockId });
                        break;

                    case ThinkingDeltaEvent td:
                        Post(new JObject
                        {
                            ["type"] = "thinking.delta",
                            ["id"] = td.BlockId,
                            ["text"] = td.Text,
                            ["estimatedTokens"] = td.EstimatedTokens,
                        });
                        break;

                    case ThinkingEndEvent te:
                        Post(new JObject { ["type"] = "thinking.end", ["id"] = te.BlockId });
                        break;

                    case CompactBoundaryEvent compact: // decision #12
                        if (compact.PostTokens > 0)
                        {
                            // the /compact turn's result reports usage 0 — the boundary
                            // metadata is the only source for the new context size
                            _record.ContextTokens = compact.PostTokens;
                            Post(new JObject
                            {
                                ["type"] = "usage.update",
                                ["contextTokens"] = compact.PostTokens,
                            });
                        }
                        PostSystemNote(compact.PreTokens > 0 && compact.PostTokens > 0
                            ? $"Context compacted · {compact.PreTokens:N0} → {compact.PostTokens:N0} tokens"
                            : "Context compacted");
                        break;

                    case StatusEvent status when status.Status == "compacting":
                        PostStatus("working", "Compacting context…");
                        break;

                    case AssistantStartEvent start:
                        _streamingAssistant = new JObject
                        {
                            ["role"] = "assistant",
                            ["id"] = start.MessageId,
                            ["text"] = "",
                            ["ts"] = DateTime.UtcNow.ToString("o"),
                        };
                        RecordMessage(_streamingAssistant);
                        _turnHadAssistantOutput = true;
                        Post(new JObject { ["type"] = "assistant.start", ["id"] = start.MessageId });
                        break;

                    case AssistantDeltaEvent delta:
                        if (_streamingAssistant != null)
                            _streamingAssistant["text"] = (_streamingAssistant.Value<string>("text") ?? "") + delta.Text;
                        Post(new JObject { ["type"] = "assistant.delta", ["id"] = delta.MessageId, ["text"] = delta.Text });
                        break;

                    case AssistantEndEvent end:
                        _streamingAssistant = null;
                        Post(new JObject { ["type"] = "assistant.end", ["id"] = end.MessageId });
                        break;

                    case ToolUseEvent tool:
                        RecordMessage(new JObject
                        {
                            ["role"] = "tool",
                            ["id"] = tool.ToolUseId,
                            ["toolName"] = tool.Name,
                            ["input"] = tool.Input.DeepClone(),
                            ["status"] = "running",
                            ["ts"] = DateTime.UtcNow.ToString("o"),
                        });
                        Post(new JObject
                        {
                            ["type"] = "tool.use",
                            ["id"] = tool.ToolUseId,
                            ["name"] = tool.Name,
                            ["input"] = tool.Input.DeepClone(),
                            ["status"] = "running",
                        });
                        if (tool.Name is "Bash" or "PowerShell" && !string.IsNullOrEmpty(tool.ToolUseId))
                            _shellCalls[tool.ToolUseId] = new ShellCall(tool.Name, tool.Input.Value<string>("command"));
                        // decision #19— edits the CLI approves without asking (acceptEdits/bypass) get
                        // the SAME green permission card as the manual flow (pre-decided "approved"),
                        // not a plain tool card + "Auto-approved" note. tool.result upgrades it to
                        // Applied/Failed via UpgradePermissionResult, exactly like an approved edit.
                        // Match the mode the RUNNING process was launched with — not the live setting.
                        // After a mid-turn switch (e.g. plan approval flips Settings to acceptEdits) the
                        // process is still in its old mode and fires the real permission hook; pre-rendering
                        // an auto-approved card here would then collide with it (duplicate cards).
                        // When "Review edits at end of turn" is active, edits are routed through the permission
                        // hook (which posts this same green card + captures the baseline), so skip it here to
                        // avoid a duplicate card. Reviewable edits go through the hook; NotebookEdit still auto-
                        // applies CLI-side and is pre-rendered here as before.
                        if (IsEditTool(tool.Name)
                            && _session.LaunchedPermissionMode is "acceptEdits" or "bypass"
                            && !(_session.EditsRouteThroughHook && EditReviewSession.IsReviewableTool(tool.Name)))
                        {
                            var diff = BuildPermissionDiff(tool.Name, tool.Input);
                            var card = new JObject
                            {
                                ["type"] = "permission.request",
                                ["requestId"] = tool.ToolUseId,
                                ["toolName"] = tool.Name,
                                ["input"] = tool.Input.DeepClone(),
                                ["autoApproved"] = true, // render pre-decided, no Approve/Reject buttons
                            };
                            if (diff != null)
                                card["diff"] = diff;
                            Post(card);
                            RecordPermissionMessage(
                                new PendingPermission { RequestId = tool.ToolUseId, ToolName = tool.Name, Input = tool.Input, Diff = diff },
                                "approved", autoApproved: true);
                        }
                        break;

                    case TaskStartedEvent task:
                        // A foreground shell command started: stream its output into the card while it
                        // runs. Background tasks answer their tool_use immediately ("running in the
                        // background") and are killed with the per-turn process anyway — not tailed.
                        // A background shell: remember its command for the stop button of the background bar.
                        if (task.IsBackgrounded && !string.IsNullOrEmpty(task.TaskId) && !string.IsNullOrEmpty(task.ToolUseId)
                            && _shellCalls.TryGetValue(task.ToolUseId, out var bgCall))
                        {
                            _backgroundShells[task.TaskId] = new ShellCall(bgCall.ToolName, bgCall.Command) { TaskId = task.TaskId };
                        }
                        if (task.TaskType == "local_bash" && !task.IsBackgrounded)
                        {
                            if (!string.IsNullOrEmpty(task.ToolUseId) && _shellCalls.TryGetValue(task.ToolUseId, out var call))
                                call.TaskId = task.TaskId;
                            _taskOutput.Start(task.TaskId, task.ToolUseId,
                                string.IsNullOrEmpty(task.SessionId) ? _turnSessionId : task.SessionId,
                                _turnCwd);
                            // Open the (empty) console right away so the card shows it is live even while
                            // the command prints nothing yet — e.g. `… | Select-Object -Last 8` holds every
                            // line back until the command ends.
                            Post(new JObject { ["type"] = "tool.output", ["id"] = task.ToolUseId, ["text"] = "", ["start"] = true });
                        }
                        break;

                    case TaskNotificationEvent task:
                        _taskOutput.Stop(task.TaskId); // final read, then stop tailing
                        break;

                    case ToolResultEvent result:
                        _taskOutput.StopByToolUse(result.ToolUseId); // flush any live output before the result
                        if (!string.IsNullOrEmpty(result.ToolUseId))
                            _shellCalls.TryRemove(result.ToolUseId, out _);
                        // A result for a tool whose permission/question prompt is STILL open means the
                        // CLI abandoned the prompt itself (e.g. the AskUserQuestion/permission tool timed
                        // out and the turn moved on). Settle it, close the orphaned card, and restore the
                        // status — otherwise the card stays interactive and the "working" rocket never
                        // comes back (status stuck on "waiting-permission" for the rest of the turn).
                        if (!string.IsNullOrEmpty(result.ToolUseId)
                            && _pendingPermissions.ContainsKey(result.ToolUseId))
                        {
                            ResolvePending(result.ToolUseId, "deny", "Timed out — no answer");
                            // Close() is thread-safe — it marshals to the UI thread itself (this runs on a
                            // CLI background thread). The VSTHRD010 analyzer can't see that, hence the suppression.
    #pragma warning disable VSTHRD010
                            _editReview.Close(result.ToolUseId); // tear down any open editor-review adornments
    #pragma warning restore VSTHRD010
                            Post(new JObject { ["type"] = "permission.expire", ["requestId"] = result.ToolUseId });
                            // background thread → can't call PostStatusAfterDecision (UI-thread only); Post
                            // marshals, so compute the same state inline (working unless others are open).
                            if (_session.IsBusy)
                                PostStatus(_pendingPermissions.IsEmpty ? "working" : "waiting-permission");
                        }
                        Post(new JObject
                        {
                            ["type"] = "tool.result",
                            ["id"] = result.ToolUseId,
                            ["status"] = result.IsError ? "error" : "ok",
                            ["summary"] = result.Summary,
                        });
                        UpgradePermissionResult(result.ToolUseId, result.IsError, result.Summary); // approved card → applied/failed
                        RecordToolResult(result.ToolUseId, result.IsError, result.Summary);
                        // A subagent finished (CLI 2.1.287 sends no result event of its own for it any more):
                        // its footer comes from the hand-back's stats — time, tool uses, tokens; no cost.
                        if (result.Agent is { } agent && (agent.DurationMs > 0 || agent.TotalTokens > 0))
                        {
                            Post(new JObject
                            {
                                ["type"] = "agent.result",
                                ["parentToolUseId"] = result.ToolUseId,
                                ["durationMs"] = agent.DurationMs,
                                ["totalTokens"] = agent.TotalTokens,
                                ["toolUses"] = agent.ToolUses,
                                ["model"] = agent.Model,
                                ["isError"] = result.IsError || agent.Status is "failed" or "error",
                            });
                        }
                        break;

                    case TurnResultEvent turn when !string.IsNullOrEmpty(turn.ParentToolUseId):
                        // A subagent (Task tool) finished — the CLI emits its own `result` tagged with
                        // parent_tool_use_id. This is NOT the turn's end: render it as a subordinate
                        // agent footer (its own time/tokens/cost, a subset of the turn total) instead of
                        // a second turn footer, and skip all turn-end bookkeeping (context size, session
                        // id, /usage refresh — those belong to the main result that follows).
                        Post(new JObject
                        {
                            ["type"] = "agent.result",
                            ["parentToolUseId"] = turn.ParentToolUseId,
                            ["costUsd"] = turn.CostUsd,
                            ["durationMs"] = turn.DurationMs,
                            ["turnOutputTokens"] = turn.OutputTokens,
                            ["isError"] = turn.IsError,
                        });
                        break;

                    case NotificationTurnResultEvent notification:
                        // opens a resumed run: its total is the session total before the prompt — a baseline
                        // for the turn cost when the record has none yet
                        if (_record.CostTotalUsd == null && notification.CostUsd > 0)
                            _record.CostTotalUsd = notification.CostUsd;
                        break;

                    case TurnResultEvent turn:
                        _turnResultText = turn.ResultText; // for the turn-end notification (OnTurnCompleted)
                        if (turn.AuthFailed && string.IsNullOrEmpty(turn.ParentToolUseId))
                        {
                            // not signed in / login expired → a "Sign in again" card in this tab, the header follows
                            Post(new JObject { ["type"] = "auth.required", ["message"] = turn.ResultText });
                            _host._auth.OnAuthFailed();
                        }
                        var turnCost = TurnCostUsd(turn); // before HasCliSession flips below
                        _record.UpdatedAtUtc = DateTime.UtcNow;
                        if (turn.NumTurns > 0 && !string.IsNullOrEmpty(turn.SessionId))
                        {
                            if (!string.Equals(_record.Id, turn.SessionId, StringComparison.OrdinalIgnoreCase))
                                Post(new JObject { ["type"] = "session.id", ["sessionId"] = turn.SessionId }); // the lists go by it
                            _record.Id = turn.SessionId;
                            _record.HasCliSession = true;
                        }
                        // context size = the LAST assistant message's usage (one API call). The
                        // result-event aggregate (InputTokens) re-counts the cached context for every
                        // round-trip in the turn, so it massively over-counts (showed Ctx 100% / huge
                        // footer). ContextInputTokens/OutputTokens hold the real occupancy.
                        long contextTokens = turn.ContextInputTokens + turn.ContextOutputTokens;
                        if (contextTokens > 0)
                            _record.ContextTokens = contextTokens;
                        if (turn.ContextWindow > 0)
                            _record.ContextWindow = turn.ContextWindow;
                        // result-only turns (e.g. /help) carry no assistant-message usage — fall back
                        // to the aggregate (a single round-trip, so it equals the real size there)
                        long footerInput = contextTokens > 0 ? turn.ContextInputTokens : turn.InputTokens;
                        long footerOutput = contextTokens > 0 ? turn.ContextOutputTokens : turn.OutputTokens;
                        // decision #8 — slash commands & friends often answer only via the
                        // result line; render it as a full block when nothing was streamed.
                        if (!_turnHadAssistantOutput && !turn.IsError
                            && !string.IsNullOrWhiteSpace(turn.ResultText))
                        {
                            PostSyntheticAssistant(turn.ResultText!);
                            _turnHadAssistantOutput = true;
                        }
                        Post(new JObject
                        {
                            ["type"] = "turn.result",
                            ["sessionId"] = turn.SessionId,
                            // a turn the CLI started by itself (background task reported) — not one the user sent
                            ["followUp"] = _inFollowUpTurn,
                            // this turn's cost (session total minus the total after the previous turn) —
                            // null when no baseline is known; the session total goes along for the tooltip
                            ["costUsd"] = turnCost,
                            ["sessionCostUsd"] = turn.CostUsd,
                            // footer mirrors the real context size (not the aggregated round-trip
                            // total) so the chat footer and the Ctx meter agree
                            ["tokens"] = new JObject
                            {
                                ["input"] = footerInput,
                                ["output"] = footerOutput,
                                ["total"] = footerInput + footerOutput,
                            },
                            ["durationMs"] = turn.DurationMs,
                            // tokens GENERATED this turn (aggregate output over all round-trips) — the
                            // turn-footer's "work produced" figure. Distinct from the context-size
                            // tokens above (last message), which feed the Ctx meter.
                            ["turnOutputTokens"] = turn.OutputTokens,
                            ["contextTokens"] = _record.ContextTokens,
                            ["contextWindow"] = _record.ContextWindow,
                            // last known utilization; RefreshUsage() right after turn end updates it
                            ["limits"] = BuildLimits(),
                        });
                        // "Review edits at end of turn": surface the collected changed-files list above the
                        // composer and gate the next prompt until it's cleared. Safe on this background thread:
                        // it only reads files + posts + forms UI callbacks (invoked later on the UI thread) and
                        // the auto-attach marshals internally — the analyzer can't see that, hence the suppression.
    #pragma warning disable VSTHRD010
                        BuildAndPostTurnReviewList();
    #pragma warning restore VSTHRD010
                        break;

                    case ContextUsageEvent usage:
                        // The CLI's answer to the context request sent at the turn's result (see
                        // ClaudeSessionService.OnTurnResult) — arrives right after the turn was handed back.
                        var contextUsage = BuildContextUsage(usage);
                        _record.ContextUsage = contextUsage;
                        if (usage.MaxTokens > 0)
                            _record.ContextWindow = usage.MaxTokens;
                        Post(new JObject
                        {
                            ["type"] = "context.usage",
                            ["usage"] = contextUsage.DeepClone(),
                        });
                        break;

                    case PromptSuggestionEvent suggestion:
                        // Arrives after the turn was already handed back (see ClaudeSessionService). The UI
                        // shows it as ghost text in the empty composer; Tab takes it over. Kept on the chat record
                        // so it is back after a VS restart / solution reload (sent along with transcript.load).
                        lock (_history)
                        {
                            if (string.IsNullOrEmpty(suggestion.SessionId)
                                || string.Equals(suggestion.SessionId, _record.Id, StringComparison.OrdinalIgnoreCase))
                                _record.PromptSuggestion = suggestion.Suggestion;
                        }
                        SaveHistory();
                        Post(new JObject
                        {
                            ["type"] = "prompt.suggestion",
                            ["text"] = suggestion.Suggestion,
                            ["sessionId"] = suggestion.SessionId,
                        });
                        break;

                    case ApiRetryEvent retry:
                        Post(new JObject
                        {
                            ["type"] = "status",
                            ["state"] = "working",
                            ["text"] = string.IsNullOrEmpty(retry.Message) ? "Retrying…" : retry.Message,
                        });
                        break;

                    case StreamErrorEvent error:
                        PostError(error.Message);
                        break;
                }
            }

            /// <summary>The session let go of its busy flag (any thread): run a prompt that came in just before.</summary>
            private void OnTurnReleased()
            {
                _package.JoinableTaskFactory.RunAsync(async () =>
                {
                    await _package.JoinableTaskFactory.SwitchToMainThreadAsync();
                    if (_disposed)
                        return;
                    if (_remote.OnTurnReleased())
                        return; // its start still waits (a follow-up turn took the flag)
                    ReleaseHeldPrompt(); // waits for Remote Control if that is starting now
                }).Task.Forget();
            }

            private void OnTurnCompleted(ClaudeTurnExit exit, string? error)
            {
                // A turn can end while a tools/call is still blocked (CLI crash/error/normal end);
                // settle any open permission so the card doesn't orphan and the handler task frees.
                // Its only UI work (EditReviewController.Close / Post) self-marshals, so it is safe on this
                // background callback; VSTHRD010 propagates the inner Close affinity here, hence suppression.
    #pragma warning disable VSTHRD010
                DenyAllPendingPermissions("Turn ended");
    #pragma warning restore VSTHRD010
                _taskOutput.StopAll(); // the process is gone — nothing more will be written
                _shellCalls.Clear();
                lock (_history)
                {
                    _recordedPermissions.Clear(); // tool.result correlation is per-turn
                    _earlyToolResults.Clear();
                }
                if (error != null)
                {
                    PostError(error);
                    PostStatus("error");
                }
                else
                {
                    PostStatus("ready");
                }
                // a turn the user stopped needs no notification — they are right there
                if (!exit.WasCancelled)
                    NotifyToast(TurnToastTag, ToastContent.ForTurnEnd(_turnResultText, error));
                _turnResultText = null;
                if (exit.NeverStarted)
                {
                    // stopped before Claude got the prompt: the rewind note is still owed, and there is nothing to snapshot
                    _record.RestoreNote = _record.RestoreNote ?? _launchedRestoreNote;
                    _checkpointTurn = null;
                }
                RefreshUsage(); // the turn just consumed quota — update the meters
                TakePostTurnCheckpoint(); // "after" snapshot → this turn's diff is pre..post
                SaveHistory();
#pragma warning disable VSTHRD010 // thread-agnostic: marshals to the UI thread itself
                RetryPendingWorkspaceSwitch(); // the solution changed while this turn ran
#pragma warning restore VSTHRD010
            }

            /// <summary>
            /// This turn's cost. The CLI's <c>total_cost_usd</c> is the running total of the whole session —
            /// across turns in one process and across <c>--resume</c> (measured 2.1.287) — so the footer used to
            /// show e.g. "$141.06" for a 1½-minute turn of a long session. The turn's share is the difference
            /// to the total after the previous turn (kept on the session record, persisted). A brand-new
            /// conversation starts at 0; a resumed one without a known baseline (older record, imported
            /// session) yields null — the footer then leaves the cost out once. Updates the baseline.
            /// </summary>
            private double? TurnCostUsd(TurnResultEvent turn)
            {
                var record = _record;
                var cost = TurnCost(record.CostTotalUsd, record.HasCliSession, turn.CostUsd);
                if (turn.NumTurns > 0 || turn.CostUsd > 0)
                    record.CostTotalUsd = turn.CostUsd;
                return cost;
            }

            /// <summary>Output kept per tool card in the history — enough to see what a command printed after a
            /// reload without letting a long chat's file balloon (the live card gets up to 10k chars).</summary>
            internal const int RecordedToolOutputMaxChars = 4000;

            /// <summary>Keeps the outcome (status + output, capped) on the recorded tool message, so a reloaded
            /// chat shows the same card: failed tools with a cross, and the output when expanded. Cards that a
            /// permission card replaced have no tool message any more — nothing to do for them.</summary>
            private void RecordToolResult(string toolUseId, bool isError, string? summary)
            {
                if (string.IsNullOrEmpty(toolUseId))
                    return;
                lock (_history)
                {
                    var msgs = _record.Messages;
                    for (int i = msgs.Count - 1; i >= 0; i--)
                    {
                        var m = msgs[i];
                        if (m.Value<string>("role") != "tool" || m.Value<string>("id") != toolUseId)
                            continue;
                        m["status"] = isError ? "error" : "ok";
                        if (!string.IsNullOrEmpty(summary))
                            m["summary"] = CapRecordedOutput(summary!);
                        return;
                    }
                }
            }

            internal static string CapRecordedOutput(string summary) =>
                summary.Length <= RecordedToolOutputMaxChars
                    ? summary
                    : summary.Substring(0, RecordedToolOutputMaxChars) + "\n… (truncated)";

            /// <summary>What an approved command printed, for the reopened chat. A successful edit shows its diff and an
            /// approved plan itself — their success line adds nothing. Call under the _history lock.</summary>
            private static void RecordPermissionOutput(JObject rec, bool isError, string? output)
            {
                if (string.IsNullOrEmpty(output)
                    || (!isError && (rec["diff"] != null || rec.Value<string>("toolName") is "ExitPlanMode" or "exit_plan_mode")))
                    return;
                rec["summary"] = CapRecordedOutput(output!);
            }

            /// <summary>When an approved edit's tool.result arrives, upgrade the persisted card +
            /// live UI status to applied/failed so the outcome is visible (and survives reload).</summary>
            private void UpgradePermissionResult(string toolUseId, bool isError, string? output)
            {
                if (string.IsNullOrEmpty(toolUseId))
                    return;
                var status = isError ? "failed" : "applied";
                lock (_history)
                {
                    if (!_recordedPermissions.TryGetValue(toolUseId, out var rec))
                    {
                        // no approved card (yet): most tools never get one — but if its decision is still
                        // being recorded on another thread, RecordPermissionMessage picks this up
                        _earlyToolResults[toolUseId] = (isError, output);
                        return;
                    }
                    rec["status"] = status;
                    RecordPermissionOutput(rec, isError, output);
                    _recordedPermissions.Remove(toolUseId);
                }
                Post(new JObject { ["type"] = "permission.result", ["requestId"] = toolUseId, ["status"] = status });
            }

            /// <summary>
            /// Chip toggle in the composer — a per-session override only; it does NOT change
            /// the option. The option (settings) is the master switch and takes priority.
            /// </summary>
            private void HandleActiveFileSetEnabled(bool enabled)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                _activeFileSessionEnabled = enabled;
                SendActiveFile();
            }

            /// <summary>True only when both the option and the per-session toggle are on.</summary>
            private bool ActiveFileEffective =>
                _package.GetOptions().AutoAddActiveFile && _activeFileSessionEnabled;

            /// <summary>Initial state of the per-session active-file toggle for a fresh session
            /// (the "Reference it by default in new chats" option; the user can still flip it per chat).</summary>
            private bool ActiveFileDefaultOn => _package.GetOptions().ActiveFileOnByDefault;

            /// <summary>
            /// Tells the UI about the active editor file: <c>optionEnabled</c> governs whether
            /// the chip shows at all, <c>enabled</c> is the per-session toggle (strike-through),
            /// <c>lines</c> is the selected line range (e.g. "10-20", null when none/disabled).
            /// </summary>
            internal void SendActiveFile()
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                var path = ActiveDocumentPath;
                var sel = GetActiveSelection();
                Post(new JObject
                {
                    ["type"] = "activeFile",
                    ["path"] = path,
                    ["name"] = string.IsNullOrEmpty(path) ? null : System.IO.Path.GetFileName(path),
                    ["optionEnabled"] = _package.GetOptions().AutoAddActiveFile,
                    ["enabled"] = _activeFileSessionEnabled,
                    ["lines"] = sel == null ? null
                        : (sel.Value.top == sel.Value.bottom ? sel.Value.top.ToString()
                                                              : sel.Value.top + "-" + sel.Value.bottom),
                });
            }

            /// <summary>
            /// Snapshot taken BEFORE the CLI starts — deliberately awaited, since an edit made during the
            /// turn must not end up inside that turn's own "before" state. Best-effort: on failure the turn
            /// just runs without a rewind point for this message.
            /// </summary>
            private async Task TakePreTurnCheckpointAsync(string cwd, string sessionKey, string turnKey, JObject? message,
                CancellationToken stopped)
            {
                PostStatus("working", "Creating checkpoint…", GitCheckpointService.IsFirstSnapshot(cwd)
                    ? "Creating the first checkpoint of this workspace — a one-time step that can take a minute in a large project."
                    : null);
                CheckpointInfo? info;
                try
                {
                    info = await _checkpoints.SnapshotAsync(cwd,
                        GitCheckpointService.BuildRefName(sessionKey, turnKey + "-pre"),
                        "before turn · " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                        CheckpointSnapshotTimeoutMs).ConfigureAwait(false);
                }
                catch
                {
                    info = null; // never keep the prompt from running
                }
                // Stopped meanwhile: the snapshot finished on its own, long after the UI went back to "ready".
                if (!stopped.IsCancellationRequested)
                    PostStatus("working");
                if (info == null || message == null)
                    return;

                lock (_history)
                {
                    message["checkpointSha"] = info.Sha;
                    message["checkpointShortSha"] = info.ShortSha;
                }
                Post(new JObject
                {
                    ["type"] = "checkpoint.created",
                    ["messageId"] = message.Value<string>("id") ?? "",
                    ["sha"] = info.Sha,
                    ["shortSha"] = info.ShortSha,
                    ["createdAt"] = info.CreatedUtc.ToString("o"),
                });
            }

            /// <summary>End-of-turn snapshot (fire-and-forget; also runs after a stop or an error, so the
            /// turn's diff is always bounded). Without it the next prompt's "-pre" acts as the fallback.</summary>
            private void TakePostTurnCheckpoint()
            {
                var turn = _checkpointTurn;
                _checkpointTurn = null;
                if (turn == null)
                    return;
                _package.JoinableTaskFactory.RunAsync(async () =>
                {
                    await TaskScheduler.Default;
                    var info = await _checkpoints.SnapshotAsync(turn.Cwd, turn.PostRef,
                        "after turn · " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                        CheckpointSnapshotTimeoutMs).ConfigureAwait(false);
                    // Pack loose objects once enough have accumulated — cheap no-op otherwise, and it keeps
                    // the shadow repo from turning into tens of thousands of small files.
                    await _checkpoints.MaintainAsync(turn.Cwd).ConfigureAwait(false);
                    if (info == null || turn.Message == null)
                        return;
                    lock (_history)
                        turn.Message["checkpointPostSha"] = info.Sha;
                    SaveHistory();
                }).Task.Forget();
            }

            /// <summary>After a transcript load: any checkpoint whose snapshot the retention sweep already
            /// removed is reported so the UI can grey out its rewind button ("Checkpoint expired").</summary>
            private void PostCheckpointExpiry(SessionRecord record)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (!_package.GetOptions().CheckpointsEnabled || !GitCheckpointService.IsGitAvailable())
                    return;
                var cwd = _package.GetSolutionDirectory();
                if (string.IsNullOrEmpty(cwd))
                    return;

                var shas = new List<string>();
                lock (_history)
                {
                    foreach (var m in record.Messages)
                    {
                        var sha = m.Value<string>("checkpointSha");
                        if (!string.IsNullOrEmpty(sha))
                            shas.Add(sha!);
                    }
                }
                if (shas.Count == 0)
                    return;

                _package.JoinableTaskFactory.RunAsync(async () =>
                {
                    await TaskScheduler.Default;
                    var alive = await _checkpoints.FilterExistingAsync(cwd!, shas).ConfigureAwait(false);
                    var gone = shas.Where(s => !alive.Contains(s)).Distinct().ToArray();
                    if (gone.Length == 0)
                        return;
                    Post(new JObject
                    {
                        ["type"] = "checkpoint.expired",
                        ["shas"] = new JArray(gone),
                    });
                }).Task.Forget();
            }

            /// <summary>The set of files Claude's turns touched since a checkpoint (see class comment).</summary>
            private sealed class CheckpointScope
            {
                public List<string> Paths = new List<string>();
                public bool PostMissing;  // a turn ended without its "after" snapshot → the diff may include
                                          // edits the user made between turns
            }

            /// <summary>
            /// Walks the turns from the target checkpoint forward and unions each turn's pre..post diff.
            /// Returns null when the checkpoint isn't in the current transcript (loaded from an older
            /// history, no post shas at all) — the caller then falls back to the whole work-tree.
            /// </summary>
            private async Task<CheckpointScope?> BuildTurnScopeAsync(string cwd, string sha)
            {
                var turns = new List<(string Pre, string? Post)>();
                lock (_history)
                {
                    var messages = _record.Messages;
                    var start = -1;
                    for (var i = 0; i < messages.Count; i++)
                    {
                        if (string.Equals(messages[i].Value<string>("checkpointSha"), sha, StringComparison.OrdinalIgnoreCase))
                        {
                            start = i;
                            break;
                        }
                    }
                    if (start < 0)
                        return null;
                    for (var i = start; i < messages.Count && turns.Count < CheckpointScopeMaxTurns; i++)
                    {
                        var pre = messages[i].Value<string>("checkpointSha");
                        if (string.IsNullOrEmpty(pre))
                            continue;
                        turns.Add((pre!, messages[i].Value<string>("checkpointPostSha")));
                    }
                }
                if (turns.Count == 0)
                    return null;

                var scope = new CheckpointScope();
                var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < turns.Count; i++)
                {
                    var post = turns[i].Post;
                    if (string.IsNullOrEmpty(post))
                    {
                        // No end-of-turn snapshot (stop/crash). The next turn's "before" snapshot is the
                        // closest bound; for the newest turn compare against the work-tree (post = null).
                        var isLast = i == turns.Count - 1;
                        post = isLast ? null : turns[i + 1].Pre;
                        scope.PostMissing = true;
                    }
                    var changes = await _checkpoints.DiffAsync(cwd, turns[i].Pre, post, null).ConfigureAwait(false);
                    foreach (var change in changes)
                        paths.Add(change.Path);
                }
                scope.Paths = paths.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
                return scope;
            }

            /// <summary>web→host <c>checkpoint.previewRequest</c>: what a rewind to this point would change.</summary>
            private void HandleCheckpointPreview(string sha, string scope)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                var cwd = _package.GetSolutionDirectory();
                if (string.IsNullOrEmpty(sha) || string.IsNullOrEmpty(cwd))
                {
                    Post(new JObject { ["type"] = "checkpoint.preview", ["sha"] = sha, ["files"] = new JArray() });
                    return;
                }
                var wantAll = scope == "all";

                _package.JoinableTaskFactory.RunAsync(async () =>
                {
                    await TaskScheduler.Default;
                    var filtered = false;
                    var postMissing = false;
                    IReadOnlyList<CheckpointFileChange> changes;
                    if (wantAll)
                    {
                        changes = await _checkpoints.DiffAsync(cwd!, sha, null, null).ConfigureAwait(false);
                    }
                    else
                    {
                        var turnScope = await BuildTurnScopeAsync(cwd!, sha).ConfigureAwait(false);
                        if (turnScope == null)
                        {
                            changes = await _checkpoints.DiffAsync(cwd!, sha, null, null).ConfigureAwait(false);
                        }
                        else
                        {
                            filtered = true;
                            postMissing = turnScope.PostMissing;
                            changes = turnScope.Paths.Count == 0
                                ? new List<CheckpointFileChange>()
                                : await _checkpoints.DiffAsync(cwd!, sha, null, turnScope.Paths).ConfigureAwait(false);
                        }
                    }

                    var files = new JArray();
                    foreach (var change in changes.Take(400))
                    {
                        files.Add(new JObject
                        {
                            ["path"] = change.Path,
                            ["added"] = change.Added,
                            ["removed"] = change.Removed,
                            ["binary"] = change.Binary,
                            ["status"] = change.Status,
                        });
                    }
                    Post(new JObject
                    {
                        ["type"] = "checkpoint.preview",
                        ["sha"] = sha,
                        ["scope"] = wantAll ? "all" : "turns",
                        ["filtered"] = filtered,
                        ["postMissing"] = postMissing,
                        ["truncated"] = changes.Count > 400,
                        ["files"] = files,
                    });
                }).Task.Forget();
            }

            /// <summary>
            /// web→host <c>checkpoint.restore</c>. Scope "code" writes the selected files back, "conversation"
            /// marks the later turns as discarded (and tells the next prompt about it), "both" does each.
            /// Blocked while a turn runs.
            /// </summary>
            private void HandleCheckpointRestore(JObject msg)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                var sha = msg.Value<string>("sha") ?? "";
                var scope = msg.Value<string>("scope") ?? "code";
                if (string.IsNullOrEmpty(sha))
                    return;
                if (_session.IsBusy || _remote.IsActive)
                {
                    PostNotify("Stop the current turn before rewinding.", "warning", 4000);
                    return;
                }
                if (!ClaimChat())
                    return;

                var cwd = _package.GetSolutionDirectory();
                var restoreCode = scope == "code" || scope == "both";
                var restoreConversation = scope == "conversation" || scope == "both";

                // paths semantics: absent or allFiles → restore everything that changed; present with
                // entries → exactly those; present but EMPTY → nothing to undo (the preview was empty or
                // the user deselected every file), so the file part is skipped rather than widened to the
                // whole work-tree, which would revert the user's own edits too.
                List<string>? paths = null;
                if (msg["paths"] is JArray selected && !(msg.Value<bool?>("allFiles") ?? false))
                {
                    paths = selected.Select(p => p.Value<string>() ?? "").Where(p => p.Length > 0).ToList();
                    if (paths.Count == 0)
                        restoreCode = false;
                }

                if (!restoreCode || string.IsNullOrEmpty(cwd))
                {
                    FinishCheckpointRestore(sha, scope, new RestoreResult(), restoreConversation);
                    return;
                }

                PostStatus("working", "Rewinding files…");
                _rewinding = true;
                _package.JoinableTaskFactory.RunAsync(async () =>
                {
                    await TaskScheduler.Default;
                    var safetyRef = GitCheckpointService.BuildRefName(
                        _record.Id, "safety-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"));
                    var result = await _checkpoints.RestoreAsync(cwd!, sha, paths, safetyRef).ConfigureAwait(false);
                    await _package.JoinableTaskFactory.SwitchToMainThreadAsync();
                    _rewinding = false;
                    PostStatus("ready");
                    FinishCheckpointRestore(sha, scope, result, restoreConversation);
                }).Task.Forget();
            }

            /// <summary>Reports the outcome, notes it in the transcript and queues the hint for Claude.</summary>
            private void FinishCheckpointRestore(string sha, string scope, RestoreResult result,
                bool restoredConversation)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                var ok = result.Error == null;
                var noteId = "rewind-" + Guid.NewGuid().ToString("n");
                Post(new JObject
                {
                    ["type"] = "checkpoint.restored",
                    ["noteId"] = noteId,
                    ["sha"] = sha,
                    ["scope"] = scope,
                    ["ok"] = ok,
                    ["restoredCount"] = result.RestoredCount,
                    ["deletedCount"] = result.DeletedCount,
                    ["skipped"] = new JArray(result.Skipped.Cast<object>().ToArray()),
                    ["error"] = result.Error,
                });

                if (!ok)
                {
                    PostNotify("Rewind failed: " + result.Error, "error");
                    return;
                }

                // Only now: a failed rewind must leave the conversation as it is — Claude is not told anything then.
                var turnNumber = restoredConversation ? MarkConversationRewound(sha, noteId) : 0;

                var shortSha = sha.Length >= 8 ? sha.Substring(0, 8) : sha;
                var parts = new List<string>();
                if (scope != "conversation")
                    parts.Add(result.RestoredCount + result.DeletedCount == 0
                        ? "no file changes to undo"
                        : result.RestoredCount + " file(s) restored"
                          + (result.DeletedCount > 0 ? ", " + result.DeletedCount + " removed" : ""));
                if (restoredConversation)
                    parts.Add("conversation marked as discarded from this point");
                if (result.Skipped.Count > 0)
                    parts.Add("skipped " + result.Skipped.Count + " file(s), reasons in the list");
                if (result.LeftInPlace.Count > 0)
                    parts.Add("left " + result.LeftInPlace.Count + " file(s) in place that look renamed and edited — delete them yourself if they are not needed");
                // Expandable note: the summary line is always visible, the file list only when opened.
                var touched = result.Touched.ToList();
                var noteBefore = _record.RestoreNote; // an earlier rewind Claude has not heard of yet
                PostRewindNote(noteId, "Rewound to checkpoint " + shortSha + " — " + string.Join("; ", parts) + ".",
                    BuildRewindNoteFiles(result),
                    touched.Count == 0 && turnNumber == 0 ? null : new JObject
                    {
                        ["sha"] = touched.Count > 0 ? result.SafetySha : null, // the files as they were before the rewind
                        ["target"] = sha,
                        ["paths"] = new JArray(touched.Cast<object>().ToArray()),
                        ["noteBefore"] = noteBefore,
                    });

                // What the next prompt tells Claude. Files and conversation are worded separately: the CLI
                // session still HAS the later turns in its context, so it has to be told to ignore them.
                var turnText = turnNumber > 0 ? "turn " + turnNumber : "the selected turn";
                var restoredFiles = result.RestoredCount + result.DeletedCount > 0;
                var note = new System.Text.StringBuilder("[System] ");
                if (scope != "conversation" && restoredFiles)
                {
                    note.Append("These files were rewound to their state before ").Append(turnText)
                        .Append(" (checkpoint ").Append(shortSha).Append("): ")
                        .Append(FormatPathList(result.Touched, 40));
                    if (result.Skipped.Count > 0)
                        note.Append(" (not rewound, still in their current state: ").Append(FormatPathList(result.Skipped, 20)).Append(')');
                    note.Append(". Any change made to them after that point is gone. ");
                    if (result.LeftInPlace.Count > 0)
                        note.Append("These files look like renamed and edited versions of rewound ones and still exist: ")
                            .Append(FormatPathList(result.LeftInPlace, 20)).Append(". ");
                }
                if (restoredConversation)
                {
                    note.Append("The conversation was rewound to just before ").Append(turnText)
                        .Append(restoredFiles ? " as well" : " (checkpoint " + shortSha + ")")
                        .Append(": treat ").Append(turnText)
                        .Append(" and everything after it in this conversation as discarded and ignore it. ");
                    if (!restoredFiles)
                        note.Append("No file changes had to be undone. ");
                }
                note.Append("Re-read files before relying on their contents.");
                _record.RestoreNote = string.IsNullOrEmpty(noteBefore) ? note.ToString() : noteBefore + "\n" + note;
                SaveHistory();
                PostUndoableRewind();
            }

            /// <summary>The rewind that can still be undone: the newest one not undone yet, as long as nothing followed
            /// it. Once Claude has worked on, going back would mix two states.</summary>
            private JObject? UndoableRewind()
            {
                lock (_history)
                {
                    for (var i = _record.Messages.Count - 1; i >= 0; i--)
                    {
                        var message = _record.Messages[i];
                        switch (message.Value<string>("role"))
                        {
                            case "rewind":
                                if (message["undo"] is JObject && message.Value<bool?>("undone") != true)
                                    return message;
                                continue; // undone, or the note about an undo
                            case "system":
                            case "error":
                                continue;
                            default:
                                return null;
                        }
                    }
                    return null;
                }
            }

            private void PostUndoableRewind() =>
                Post(new JObject { ["type"] = "rewind.undoable", ["id"] = UndoableRewind()?.Value<string>("id") });

            /// <summary>web→host rewind.undo { id, force }: brings back what a rewind discarded. Files that changed since
            /// the rewind are named first (rewind.undoConfirm), force = the user confirmed.</summary>
            private void HandleRewindUndo(string id, bool force)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (_session.IsBusy || _remote.IsActive)
                {
                    PostNotify("Stop the current turn or remote session before undoing the rewind.", "warning", 6000);
                    if (!_session.IsBusy)
                        PostUndoableRewind(); // the page disabled the button on the click
                    return;
                }
                var note = UndoableRewind();
                if (note == null || note.Value<string>("id") != id)
                {
                    PostNotify("This rewind can't be undone any more — the conversation has moved on.", "warning", 6000);
                    PostUndoableRewind();
                    return;
                }
                if (!ClaimChat())
                {
                    PostUndoableRewind();
                    return;
                }
                var undo = (JObject)note["undo"]!;
                var safetySha = undo.Value<string>("sha");
                var target = undo.Value<string>("target") ?? "";
                var paths = (undo["paths"] as JArray ?? new JArray()).Select(p => p.Value<string>() ?? "")
                    .Where(p => p.Length > 0).ToList();
                var cwd = _package.GetSolutionDirectory();
                if (paths.Count == 0 || string.IsNullOrEmpty(safetySha) || string.IsNullOrEmpty(cwd))
                {
                    FinishRewindUndo(note, new RestoreResult());
                    return;
                }

                PostStatus("working", "Undoing the rewind…");
                _rewinding = true;
                _package.JoinableTaskFactory.RunAsync(async () =>
                {
                    await TaskScheduler.Default;
                    RestoreResult? result = null;
                    var changed = new List<string>();
                    if (!(await _checkpoints.FilterExistingAsync(cwd!, new[] { safetySha! }).ConfigureAwait(false)).Contains(safetySha!))
                    {
                        result = new RestoreResult { Error = "the saved state has expired" };
                    }
                    else
                    {
                        if (!force)
                            changed = (await _checkpoints.DiffAsync(cwd!, target, null, paths).ConfigureAwait(false))
                                .Select(c => c.Path).ToList();
                        if (changed.Count == 0)
                        {
                            var safetyRef = GitCheckpointService.BuildRefName(
                                _record.Id, "safety-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff"));
                            result = await _checkpoints.RestoreAsync(cwd!, safetySha!, paths, safetyRef, exact: true)
                                .ConfigureAwait(false);
                        }
                    }
                    await _package.JoinableTaskFactory.SwitchToMainThreadAsync();
                    _rewinding = false;
                    PostStatus("ready");
                    if (result == null)
                        Post(new JObject
                        {
                            ["type"] = "rewind.undoConfirm",
                            ["id"] = id,
                            ["files"] = new JArray(changed.Cast<object>().ToArray()),
                        });
                    else
                        FinishRewindUndo(note, result);
                }).Task.Forget();
            }

            private void FinishRewindUndo(JObject note, RestoreResult result)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (result.Error != null)
                {
                    PostNotify("Undoing the rewind failed: " + result.Error, "error");
                    PostUndoableRewind();
                    return;
                }
                var id = note.Value<string>("id")!;
                if (!_record.Messages.Contains(note))
                {
                    PostNotify("The rewound files are back, but the chat was switched meanwhile — it still shows the rewind.", "warning");
                    return;
                }
                var turns = 0;
                lock (_history)
                {
                    note["undone"] = true;
                    foreach (var message in _record.Messages.Where(m => m.Value<string>("rewoundBy") == id))
                    {
                        message.Remove("rewound");
                        message.Remove("rewoundBy");
                        if (message.Value<string>("role") == "user")
                            turns++;
                    }
                }
                // Claude is told nothing about a rewind that did not happen (an earlier one it still has to hear of stays)
                _record.RestoreNote = note["undo"]!.Value<string>("noteBefore");

                Post(new JObject { ["type"] = "rewind.undone", ["id"] = id });
                var parts = new List<string>();
                var count = result.RestoredCount + result.DeletedCount;
                if (count > 0)
                    parts.Add(count + " file(s) back to how they were before it");
                if (turns > 0)
                    parts.Add(turns == 1 ? "1 discarded turn is part of the conversation again"
                        : turns + " discarded turns are part of the conversation again");
                if (result.Skipped.Count > 0)
                    parts.Add("skipped " + result.Skipped.Count + " file(s), reasons in the list");
                PostRewindNote("rewind-" + Guid.NewGuid().ToString("n"), "Rewind undone"
                    + (parts.Count > 0 ? " — " + string.Join("; ", parts) : "") + ".", BuildRewindNoteFiles(result), null);
                SaveHistory();
                PostUndoableRewind();
            }

            /// <summary>File rows for the expandable rewind note — same `+n/−m` figures the preview
            /// showed, plus what happened to each path.</summary>
            private static JArray BuildRewindNoteFiles(RestoreResult result)
            {
                var deleted = new HashSet<string>(result.Deleted, StringComparer.OrdinalIgnoreCase);
                var files = new JArray();
                foreach (var change in result.Applied)
                {
                    files.Add(new JObject
                    {
                        ["path"] = change.Path,
                        ["added"] = change.Added,
                        ["removed"] = change.Removed,
                        ["binary"] = change.Binary,
                        ["status"] = change.Status,
                        ["action"] = deleted.Contains(change.Path) ? "deleted" : "restored",
                    });
                }
                foreach (var path in result.Skipped)
                {
                    files.Add(new JObject
                    {
                        ["path"] = path,
                        ["action"] = "skipped",
                        ["reason"] = result.SkipReasons.TryGetValue(path, out var reason) ? reason : null,
                    });
                }
                foreach (var path in result.LeftInPlace)
                {
                    files.Add(new JObject
                    {
                        ["path"] = path,
                        ["action"] = "kept",
                        ["reason"] = "looks renamed and edited after the checkpoint — left in place",
                    });
                }
                return files;
            }

            /// <summary>Dim transcript line like a system note, but with a chevron that reveals the list of
            /// files the rewind touched. Persisted as its own message role so it survives a reload.</summary>
            private void PostRewindNote(string id, string text, JArray files, JObject? undo)
            {
                var message = new JObject
                {
                    ["role"] = "rewind",
                    ["id"] = id,
                    ["text"] = text,
                    ["files"] = files,
                    ["ts"] = DateTime.UtcNow.ToString("o"),
                };
                if (undo != null)
                    message["undo"] = undo; // see UndoableRewind
                RecordMessage(message);
                Post(new JObject
                {
                    ["type"] = "rewind.note",
                    ["id"] = id,
                    ["text"] = text,
                    ["files"] = files.DeepClone(),
                });
            }

            /// <summary>Comma-separated path list, capped so a wide rewind doesn't flood the transcript
            /// note (or the prompt) — the rest is summarized as "…and N more".</summary>
            private static string FormatPathList(IEnumerable<string> paths, int max)
            {
                var all = paths.ToList();
                if (all.Count == 0)
                    return "(none)";
                var shown = string.Join(", ", all.Take(max));
                return all.Count <= max ? shown : shown + ", …and " + (all.Count - max) + " more";
            }

            /// <summary>Flags every message after the checkpoint as rewound (persisted, so the greyed-out
            /// state survives a reload). Returns the 1-based turn number of the target message.</summary>
            private int MarkConversationRewound(string sha, string noteId)
            {
                lock (_history)
                {
                    var messages = _record.Messages;
                    var start = -1;
                    var turnNumber = 0;
                    for (var i = 0; i < messages.Count; i++)
                    {
                        if (messages[i].Value<string>("role") == "user")
                            turnNumber++;
                        if (string.Equals(messages[i].Value<string>("checkpointSha"), sha, StringComparison.OrdinalIgnoreCase))
                        {
                            start = i;
                            break;
                        }
                    }
                    if (start < 0)
                        return 0;
                    // From the target INCLUSIVE: the checkpoint is the state before that turn ran, so the
                    // prompt itself is discarded as well (the UI puts it back into the composer).
                    for (var i = start; i < messages.Count; i++)
                    {
                        if (messages[i].Value<bool?>("rewound") == true)
                            continue; // an earlier rewind's — undoing this one must not bring it back
                        messages[i]["rewound"] = true;
                        messages[i]["rewoundBy"] = noteId;
                    }
                    return turnNumber;
                }
            }

            // ── host → web senders ────────────────────────────────────────────────

            /// <param name="transcriptFollows">Only the frame: the chat is in the background, its messages come when it is
            /// selected.</param>
            private void SendSessionInit(bool transcriptFollows = false)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                var options = _package.GetOptions();
                Post(new JObject
                {
                    ["type"] = "session.init",
                    ["sessionId"] = _record.Id,
                    ["title"] = _record.Title,
                    ["transcriptFollows"] = transcriptFollows,
                    ["model"] = _session.Settings.Model ?? "",
                    ["effort"] = _session.Settings.Effort,
                    ["planMode"] = _session.Settings.PlanMode,
                    ["ultracode"] = _session.Settings.Ultracode,
                    ["permissionMode"] = _session.Settings.PermissionMode,
                    ["autoAcceptCommands"] = options.AutoAcceptCommands,
                    ["reviewEditsInEditor"] = _package.ReviewEditsInEditor,
                    ["reviewEditsAtTurnEnd"] = _package.ReviewEditsAtTurnEnd,
                    ["cwd"] = _package.GetSolutionDirectory() ?? "",
                    ["tokens"] = _session.TotalTokens,
                    ["contextTokens"] = _record.ContextTokens,
                    ["contextWindow"] = _record.ContextWindow,
                    ["contextUsage"] = _record.ContextUsage?.DeepClone(),
                    ["limits"] = BuildLimits(),
                    ["plan"] = _planLabel ?? "",
                    ["verbosity"] = options.VerbosityString,
                    ["accent"] = options.AccentColor ?? "",
                    ["noticeFetchEnabled"] = options.NoticeFetchEnabled,
                    ["noticeFetchDecided"] = options.NoticeFetchDecided,
                    ["updateCheckEnabled"] = options.UpdateCheckEnabled,
                    ["updateCheckDecided"] = options.UpdateCheckDecided,
                    ["modelCatalogFetchEnabled"] = options.ModelCatalogFetchEnabled,
                    ["modelCatalogFetchDecided"] = options.ModelCatalogFetchDecided,
                    ["autoUpdateEnabled"] = options.AutoUpdateEnabled,
                    ["autoUpdateDecided"] = options.AutoUpdateDecided,
                    ["checkpoints"] = BuildCheckpointsState(),
                    ["appVersion"] = _host.GetInstalledVersion(),
                    ["hostName"] = AppInfo.HostName,
                    ["hasEditor"] = _package.HasEditor,
                    ["elsewhere"] = _elsewhere,
                });
            }

            /// <summary>Live console text of a running Bash/PowerShell command (<c>tool.output</c>, appended
            /// by the WebUI to the card's console). Called from the watcher's timer thread; Post marshals.</summary>
            private void PostToolOutput(string toolUseId, string text)
            {
                if (string.IsNullOrEmpty(toolUseId) || string.IsNullOrEmpty(text))
                    return;
                Post(new JObject { ["type"] = "tool.output", ["id"] = toolUseId, ["text"] = text });
            }

            /// <summary>Re-pushes the Model·Mode popover state (mode + its sub-toggles) after an options
            /// change. Uses <c>mode.update</c> rather than <c>session.init</c> on purpose: session.init
            /// clears the transcript view. Without this the popover kept rendering whatever it was last told
            /// while the host had moved on — the toggle looked on while the turn ran with it off.</summary>
            internal void SendModeState()
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                var options = _package.GetOptions();
                Post(new JObject
                {
                    ["type"] = "mode.update",
                    ["permissionMode"] = _session.Settings.PermissionMode,
                    ["planMode"] = _session.Settings.PlanMode,
                    ["autoAcceptCommands"] = options.AutoAcceptCommands,
                    ["reviewEditsInEditor"] = _package.ReviewEditsInEditor,
                    ["reviewEditsAtTurnEnd"] = _package.ReviewEditsAtTurnEnd,
                });
            }

            /// <summary>Dim one-line system note in the transcript (display option "C").</summary>
            internal void PostSystemNote(string text)
            {
                var id = "note-" + Guid.NewGuid().ToString("n");
                RecordMessage(new JObject
                {
                    ["role"] = "system",
                    ["id"] = id,
                    ["text"] = text,
                    ["ts"] = DateTime.UtcNow.ToString("o"),
                });
                Post(new JObject { ["type"] = "system.note", ["id"] = id, ["text"] = text });
            }

            /// <param name="detail">Longer explanation, shown only as the statusbar tooltip.</param>
            internal void PostStatus(string state, string? text = null, string? detail = null)
            {
                var msg = new JObject { ["type"] = "status", ["state"] = state };
                if (text != null)
                    msg["text"] = text;
                if (detail != null)
                    msg["detail"] = detail;
                Post(msg);
            }

            private void PostError(string message)
            {
                RecordMessage(new JObject
                {
                    ["role"] = "error",
                    ["id"] = Guid.NewGuid().ToString("n"),
                    ["text"] = message,
                    ["ts"] = DateTime.UtcNow.ToString("o"),
                });
                Post(new JObject { ["type"] = "error", ["message"] = message });
            }

            /// <summary>"Notify me" option: a Windows notification — unless the option is off, or the user is
            /// looking at Visual Studio and asked to be notified only when it is in the background. Any thread.</summary>
            /// <summary>Toast tags are per tab ("t2-turn", "t2-&lt;request id&gt;"): the tabs share one notifier, and a click
            /// on a toast selects its tab (<see cref="WebViewBridge.OnToastActivated"/>).</summary>
            private string ToastTag(string tag) => Id + "-" + tag;

            private void NotifyToast(string tag, ToastText text)
            {
                var options = _package.GetOptions();
                if (_disposed || !options.ToastNotifications)
                    return;
                if (options.ToastOnlyWhenInactive && WindowsToastNotifier.IsOwnWindowForeground())
                    return;
                string title;
                lock (_history)
                    title = _record.Title;
                // workspace first: with several Visual Studio instances open, it says which one is meant
                _toasts.Show(ToastTag(tag), text, ToastContent.Attribution(_toastWorkspace, title));
            }

            /// <summary>Host-generated informational message rendered as an assistant block.</summary>
            private void PostSyntheticAssistant(string text)
            {
                var id = "host-" + Guid.NewGuid().ToString("n");
                RecordMessage(new JObject
                {
                    ["role"] = "assistant",
                    ["id"] = id,
                    ["text"] = text,
                    ["ts"] = DateTime.UtcNow.ToString("o"),
                });
                Post(new JObject { ["type"] = "assistant.start", ["id"] = id });
                Post(new JObject { ["type"] = "assistant.delta", ["id"] = id, ["text"] = text });
                Post(new JObject { ["type"] = "assistant.end", ["id"] = id });
            }

            private void RecordMessage(JObject message)
            {
                lock (_history)
                {
                    _record.Messages.Add(message);
                    _record.UpdatedAtUtc = DateTime.UtcNow;
                }
            }


            // ── web → host (this tab's messages) ─────────────────────────────────

            /// <summary>Handles a web→host message that belongs to a chat tab. False = not a session message (the
            /// host handles it). UI thread.</summary>
            internal bool HandleMessage(JObject msg)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                switch (msg.Value<string>("type"))
                {
                    case "prompt.send":
                        HandlePromptSend(msg);
                        return true;
                    case "turn.stop":
                        StopTurnByUser();
                        return true;
                    case "tool.stop":
                        HandleToolStop(msg.Value<string>("id"));
                        return true;
                    case "background.stop":
                        HandleBackgroundStop(msg.Value<string>("id"));
                        return true;
                    case "session.new":
                        HandleSessionNew();
                        return true;
                    case "tab.draft":
                        HasDraft = msg.Value<bool?>("draft") ?? false;
                        return true;
                    case "session.rename":
                        HandleSessionRename(msg.Value<string>("sessionId"), msg.Value<string>("title") ?? "");
                        return true;
                    case "model.set":
                    case "effort.set":
                    case "ultracode.set":
                    case "permission.set":
                        return HandleModeChange(msg);
                    case "mode.set": // plan mode is per tab (not a persisted option)
                        _session.Settings.PlanMode = msg.Value<bool?>("planMode") ?? false;
                        return true;
                    case "editReview.open":
                        HandleEditReviewOpen(msg.Value<string>("requestId") ?? "");
                        return true;
                    case "editReview.openTurnFile":
                        _reviews.Open(msg.Value<string>("path") ?? "");
                        return true;
                    case "editReview.finishTurnFile":
                        _reviews.Finish(msg.Value<string>("path") ?? "");
                        return true;
                    case "editReview.keepAll":
                        _reviews.KeepAll();
                        return true;
                    case "editReview.discardAll":
                        _reviews.DiscardAll();
                        return true;
                    case "checkpoint.previewRequest":
                        HandleCheckpointPreview(msg.Value<string>("sha") ?? "", msg.Value<string>("scope") ?? "turns");
                        return true;
                    case "checkpoint.restore":
                        HandleCheckpointRestore(msg);
                        return true;
                    case "prompt.suggestionDismissed": // Escape on the ghost text → don't bring it back after a restart
                        lock (_history)
                            _record.PromptSuggestion = null;
                        _host.SaveHistory();
                        return true;
                    case "rewind.undo":
                        HandleRewindUndo(msg.Value<string>("id") ?? "", msg.Value<bool?>("force") == true);
                        return true;
                    case "permission.decision":
                        HandlePermissionDecision(msg);
                        return true;
                    case "permission.approveAlways":
                        HandleApproveAlways(msg.Value<string>("requestId") ?? "", msg["patterns"] as JArray);
                        return true;
                    case "question.answer":
                        HandleQuestionAnswer(msg);
                        return true;
                    case "question.cancel":
                        HandleQuestionCancel(msg.Value<string>("requestId") ?? "");
                        return true;
                    case "slash.run":
                        HandleSlashRun(msg.Value<string>("command") ?? "", msg.Value<string>("args"));
                        return true;
                    case "remote.start":
                        _remote.Start();
                        return true;
                    case "remote.openTerminal":
                        _remote.OpenTerminal();
                        return true;
                    case "remote.stop":
                        _remote.Stop();
                        return true;
                    case "remote.cancelPrompt":
                        _remote.CancelPrompt();
                        return true;
                    case "activeFile.setEnabled":
                        HandleActiveFileSetEnabled(msg.Value<bool?>("enabled") ?? true);
                        return true;
                    default:
                        return false;
                }
            }

            /// <summary>The host switched the history store to another workspace (<see cref="WebViewBridge.CheckWorkspaceSwitch"/>,
            /// only while this tab is idle): start a fresh chat in the new store and drop the old workspace's CLI
            /// session (and a process kept for its tasks) and pending review. UI thread, store already reloaded.</summary>
            internal void ResetForWorkspace()
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                lock (_history)
                    _record = _history.StartNew();
                _session.ResetSession();
                _sessionStartAnnounced = false;
                _remote.AllowAdopt();
                _activeFileSessionEnabled = ActiveFileDefaultOn;
                if (_reviews.HasPending)
                {
                    _reviews.CloseEditors();
                    _reviews.Clear();
                }
            }

            /// <summary>Shows the chat with this id. False when it is unknown or already open elsewhere. Call before the tab's
            /// first <see cref="SendInitialSession"/>.</summary>
            /// <param name="asItWasLeft">On a start: with the model and permission mode it had. A chat loaded from the history
            /// runs in the mode chosen last, not in the one it was left in.</param>
            internal bool OpenChat(string id, bool asItWasLeft)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                SessionRecord? record;
                lock (_history)
                {
                    if (_history.IsOpen(id) && !string.Equals(_record.Id, id, StringComparison.OrdinalIgnoreCase))
                        return false;
                    record = SwitchRecord(id);
                }
                if (record == null)
                    return false;
                if (asItWasLeft)
                    _mode.Apply(record.Mode);
                SyncSessionSettingsFromOptions();
                StampMode();
                AttachToRecord(record);
                return true;
            }

            /// <summary>True when this tab has the permission/question request with this id open.</summary>
            internal bool HasPendingRequest(string requestId) => _pendingPermissions.ContainsKey(requestId ?? "");

            /// <summary>The chat leaves the strip: like <see cref="Dispose"/>, plus its chat is closed in the
            /// store (kept in the history when it has messages) and its pending end-of-turn review is dropped
            /// (the edits stay on disk). UI thread.</summary>
            internal void Close()
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (_reviews.HasPending)
                {
                    _reviews.CloseEditors();
                    _reviews.Clear();
                }
                Dispose();
                lock (_history)
                    _history.Close(_record);
            }

            /// <summary>WebView reloaded while background tasks run → their bar comes back.</summary>
            internal void RepostBackgroundTasks()
            {
                if (_backgroundTaskList.Count > 0)
                    Post(new JObject { ["type"] = "background.tasks", ["tasks"] = _backgroundTaskList.DeepClone() });
            }
        }
    }
}
