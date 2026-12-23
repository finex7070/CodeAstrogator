using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CodeAstrogator.Core;
using CodeAstrogator.Services;
using Newtonsoft.Json.Linq;

namespace CodeAstrogator.Bridge
{
    /// <summary>What <see cref="RemoteControl"/> needs from its chat tab. UI thread, unless noted.</summary>
    internal interface IRemoteControlHost : IChatTab
    {
        /// <summary>Another tab's remote session runs in a console (CLI without background sessions).</summary>
        bool RemoteConsoleInOtherTab { get; }

        /// <summary>Why no further chat may start Remote Control (<see cref="ChatStrip.MaxRemote"/>); null = it may.</summary>
        string? RemoteLimitReached { get; }

        /// <summary>The first tab also takes care of the chats no tab shows (importing what ended while VS was closed).</summary>
        bool IsFirstTab { get; }

        /// <summary>A prompt or slash command waits until Remote Control has started (or failed to).</summary>
        bool HasHeldPrompt { get; }

        string? WorkspaceDirectory { get; }

        /// <summary>Remote Control is about to use the chat. False when another window works in it (the user is told unless
        /// <paramref name="quiet"/>).</summary>
        bool ClaimChat(bool quiet);

        /// <summary>The shown chat: its CLI session (null before the first turn) and its title.</summary>
        (string? SessionId, string Title) CurrentChat { get; }

        /// <summary>Cancelled when VS shuts down. Any thread.</summary>
        CancellationToken ShutdownToken { get; }

        string? LocateCli();

        /// <summary>The chat history knows this CLI session. Any thread.</summary>
        bool KnowsChat(string sessionId);

        /// <summary>The CLI sessions that belong to the other tabs.</summary>
        IReadOnlyCollection<string> SessionIdsOfOtherTabs { get; }

        /// <summary>Remote Control takes the chat over: a pending end-of-turn review ends, its changes stay.</summary>
        void KeepPendingReview();

        /// <summary>Ends this chat's own CLI process (it may outlive its turn). Any thread.</summary>
        Task EndLocalProcessAsync();

        /// <summary>Runs the held prompt — in the remote session when it is up, else here.</summary>
        void ReleaseHeldPrompt();

        /// <summary>Puts a remote session that ended while VS was closed into the history. False = not now.</summary>
        bool ImportEndedSession(ImportedCliSession session);

        /// <summary>Remote Control ended: takes these sessions into the history and shows the latest.</summary>
        void ShowImportedSessions(IReadOnlyList<ImportedCliSession> sessions);

        /// <summary>The solution may have changed while the remote session ran.</summary>
        void CheckWorkspaceSwitch();

        /// <summary>Starts <paramref name="work"/> without waiting for it. Any thread.</summary>
        void Run(Func<Task> work);

        /// <summary>Runs <paramref name="action"/> on the UI thread; completes when it is done. Any thread.</summary>
        Task OnUiAsync(Action action);
    }

    /// <summary>The CLI side of Remote Control (replaced in tests).</summary>
    internal class RemoteControlCli
    {
        /// <summary>CLI 2.1.29x+ hosts the session in the background (no window; link/QR in the panel).</summary>
        public virtual async Task<bool> SupportsBackgroundSessionsAsync(string exe) =>
            (await ClaudeCliCapabilities.GetAsync(exe).ConfigureAwait(false)).SupportsBackgroundSessions;

        public virtual IRemoteSession CreateSession(bool background) =>
            background ? new BackgroundRemoteSession() : new RemoteTerminalLauncher();

        /// <summary>Takes over a background session that runs already; <paramref name="attach"/> wires it up before its
        /// first status poll.</summary>
        public virtual void Adopt(string exe, string? cwd, BackgroundSessionInfo running, Action<IRemoteSession> attach)
        {
            var session = new BackgroundRemoteSession();
            attach(session);
            session.Adopt(exe, cwd, running);
        }

        public virtual async Task<IReadOnlyList<BackgroundSessionInfo>> ListSessionsAsync(string exe, string? cwd, CancellationToken ct)
        {
            var run = await ClaudeBackgroundSessions.RunAsync(exe, "agents --json --all", cwd, 30000, ct).ConfigureAwait(false);
            return ClaudeBackgroundSessions.ParseAgents(run.Output);
        }

        /// <summary>Drops an ended session's registry entry (the transcript stays).</summary>
        public virtual Task RemoveSessionAsync(string exe, string id, string? cwd) =>
            ClaudeBackgroundSessions.RunAsync(exe, "rm " + id, cwd, 30000, CancellationToken.None);

        /// <summary>Null = sent, else what went wrong.</summary>
        public virtual Task<string?> SendPromptAsync(string exe, string id, string text, string? cwd, CancellationToken ct) =>
            RemotePromptSender.SendAsync(exe, id, text, cwd, ct);

        /// <summary>Remote control refuses an untrusted workspace — pre-accepts it (best-effort).</summary>
        public virtual void TrustWorkspace(string? cwd) => ClaudeWorkspaceTrust.EnsureTrusted(cwd);

        /// <summary>The CLI's transcript folder of the workspace.</summary>
        public virtual string? ProjectDirectory(string? cwd) => CliSessionReader.GetProjectDirectory(cwd ?? "");

        /// <summary>How long the CLI gets to flush its session files after the end.</summary>
        public virtual TimeSpan FlushDelay => TimeSpan.FromMilliseconds(500);
    }

    /// <summary>One <c>claude agents</c> for all chats: on a start each of the (up to ten) chats in the strip looks for its own
    /// remote session.</summary>
    internal sealed class SharedRemoteControlCli : RemoteControlCli
    {
        private static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(10);
        private readonly object _lock = new object();
        private Task<IReadOnlyList<BackgroundSessionInfo>>? _list;
        private string? _key;
        private DateTime _startedUtc;

        public override Task<IReadOnlyList<BackgroundSessionInfo>> ListSessionsAsync(string exe, string? cwd, CancellationToken ct)
        {
            lock (_lock)
            {
                var key = exe + "|" + cwd;
                if (_list == null || _list.IsFaulted || _list.IsCanceled || key != _key || DateTime.UtcNow - _startedUtc > MaxAge)
                {
                    _key = key;
                    _startedUtc = DateTime.UtcNow;
                    _list = base.ListSessionsAsync(exe, cwd, ct);
                }
                return _list;
            }
        }
    }

    /// <summary>
    /// Remote Control of one chat tab: starts the CLI's remote session on the tab's chat (or adopts one that still runs
    /// from before a VS restart), keeps the panel's link/state up to date, mirrors the conversation live
    /// (<see cref="RemoteTranscriptMirror"/>), passes prompts on (<see cref="RemotePromptQueue"/>) and imports the
    /// conversation when it ends. While it is <see cref="IsActive"/> the chat belongs to the remote session — a local
    /// turn would be a second writer. UI thread, unless noted. See docs/NOTES.md ("Remote Control").
    /// </summary>
    internal sealed class RemoteControl : IDisposable
    {
        private const string PendingMessage = "Remote control starts as soon as Claude has finished this turn.";
        private const string OtherConsoleMessage = "Remote control already runs in another chat. Several at once need Claude Code CLI 2.1.29x or newer.";

        private readonly IRemoteControlHost _host;
        private readonly RemoteControlCli _cli;
        private readonly RemoteTranscriptMirror _mirror;
        private readonly RemotePromptQueue _prompts;
        private volatile IRemoteSession? _session;
        /// <summary>Clicked while a turn ran: two processes must not work on one conversation, so the start waits for the
        /// turn to let go (<see cref="OnTurnReleased"/>).</summary>
        private bool _startPending;
        /// <summary>From the start of `claude --bg` until it answered. The chat belongs to the remote session from here on.</summary>
        private volatile bool _starting;
        private bool _stopRequested; // "End remote session" clicked while it was starting → it ends as soon as it is up
        private bool _adoptChecked;  // looked for a session from before the restart already

        public RemoteControl(IRemoteControlHost host, RemoteControlCli? cli = null)
        {
            _host = host;
            _cli = cli ?? new RemoteControlCli();
            _mirror = new RemoteTranscriptMirror(host.Post);
            _prompts = new RemotePromptQueue(host.Post, SendPrompt);
        }

        /// <summary>The remote session has the chat (also while it is still starting). Any thread.</summary>
        public bool IsActive => _starting || _session?.IsActive == true;

        /// <summary>It is on, or waits for the turn to end.</summary>
        public bool IsActiveOrPending => _startPending || IsActive;

        /// <summary>The CLI session the running remote session works on, once known. Any thread.</summary>
        public string? SessionId => _session is { IsActive: true } session ? session.SessionId : null;

        /// <summary>It runs in a console window (CLI without background sessions).</summary>
        public bool RunsInConsole => _session is { IsActive: true, RunsInConsole: true };

        /// <summary>`claude --bg` has not answered yet: whether the chat runs here or there is still open.</summary>
        public bool IsStarting => _starting;

        /// <summary>The tab goes. The remote session itself keeps running (you may still be on the phone); the next VS
        /// start adopts it again.</summary>
        public void Dispose()
        {
            _mirror.Dispose();
            _session?.Dispose();
        }

        // ── start ────────────────────────────────────────────────────────────────

        /// <summary>web→host <c>remote.start</c>.</summary>
        public void Start()
        {
            if (_host.IsTurnRunning)
            {
                _startPending = true;
                PostState("pending", PendingMessage);
                return;
            }
            _startPending = false;
            if (IsActive)
            {
                PostSessionState(); // already running (e.g. UI reloaded) — re-announce the current state
                return;
            }
            if (_host.RemoteLimitReached is { } limit)
            {
                PostState("stopped");
                _host.Error(limit);
                return;
            }
            var exe = _host.LocateCli();
            if (exe == null)
            {
                PostState("error", "Claude CLI not found — set the executable path via the gear menu → Advanced options.");
                return;
            }

            if (!_host.ClaimChat(quiet: false))
            {
                PostState("stopped");
                return;
            }

            // only now that it really starts: a review list the turn just built must neither block it nor be lost for nothing
            _host.KeepPendingReview();

            // Resume the current chat's CLI session if it has one (≥1 turn); otherwise start fresh.
            var (resumeId, title) = _host.CurrentChat;
            var cwd = _host.WorkspaceDirectory;
            _cli.TrustWorkspace(cwd);

            PostState("starting");
            _starting = true;
            _stopRequested = false;
            _host.Run(() => StartAsync(exe, resumeId, title, cwd));
        }

        private async Task StartAsync(string exe, string? resumeId, string title, string? cwd)
        {
            try
            {
                // This chat's own CLI process may still be alive (finishing a prompt suggestion right after the turn, or
                // kept for background tasks). `--resume` of a session that is still running starts a COPY under a new id
                // (CLI 2.1.33x) — end it first so the remote session continues this very chat.
                await _host.EndLocalProcessAsync().ConfigureAwait(false);
                var background = await _cli.SupportsBackgroundSessionsAsync(exe).ConfigureAwait(false);
                var session = _cli.CreateSession(background);
                var refused = false;
                await _host.OnUiAsync(() =>
                {
                    // A console does not tell its session id, so with two of them the import at the end could not tell
                    // whose conversation is whose. Background sessions run in as many tabs as there are.
                    refused = !background && _host.RemoteConsoleInOtherTab;
                    if (refused)
                        PostStartError(OtherConsoleMessage);
                    else
                        Attach(session, fromStart: false);
                }).ConfigureAwait(false);
                if (refused)
                    return;

                // The name the session gets in the Claude app's list
                var name = string.IsNullOrWhiteSpace(title) || title == "Untitled" ? "Code Astrogator" : title;
                bool ok;
                try { ok = await session.StartAsync(exe, resumeId, cwd, name, _host.ShutdownToken).ConfigureAwait(false); }
                catch { ok = false; }

                var end = false;
                await _host.OnUiAsync(() =>
                {
                    end = ok && _stopRequested;
                    if (ok)
                        PostSessionState(resumeId != null);
                    else if (_stopRequested)
                        PostState("stopped");
                    else
                        PostStartError("Couldn't start remote control" + (session.LastError != null ? ": " + session.LastError : "."));
                }).ConfigureAwait(false);
                if (end)
                    await session.EndAsync(_host.ShutdownToken).ConfigureAwait(false); // Ended imports the chat and unlocks the panel
            }
            catch (Exception ex) when (!(ex is OperationCanceledException))
            {
                await _host.OnUiAsync(() => PostStartError("Couldn't start remote control: " + ex.Message)).ConfigureAwait(false);
            }
            finally
            {
                await _host.OnUiAsync(() =>
                {
                    _starting = false;
                    _host.ReleaseHeldPrompt();
                }).ConfigureAwait(false);
            }
        }

        /// <summary>The error stays in the Remote Control panel, which keeps the chat locked until it is closed — unless a
        /// prompt waits: that runs here now, so the chat is unlocked at once.</summary>
        private void PostStartError(string message)
        {
            if (!_host.HasHeldPrompt)
            {
                PostState("error", message);
                return;
            }
            PostState("stopped");
            _host.Error(message);
        }

        /// <summary>The turn let go of the chat: a start that waited for it runs now. True = it still waits (a follow-up
        /// turn took over).</summary>
        public bool OnTurnReleased()
        {
            if (_startPending)
                Start();
            return _startPending;
        }

        /// <summary>Makes <paramref name="session"/> the current remote session and wires its events.</summary>
        private void Attach(IRemoteSession session, bool fromStart)
        {
            var previous = _session;
            if (previous != null)
            {
                previous.Ended -= OnSessionEnded;
                previous.Changed -= OnSessionChanged;
                previous.Dispose();
            }
            _session = session;
            _mirror.Begin(_cli.ProjectDirectory(_host.WorkspaceDirectory), fromStart);
            _prompts.Reset();
            session.Ended += OnSessionEnded;
            session.Changed += OnSessionChanged;
        }

        // ── sessions from before a restart ───────────────────────────────────────

        /// <summary>On <c>ready</c>: re-announces a session that still runs (WebView reload), or looks for one from before
        /// a VS restart.</summary>
        public void ResumeOnReady()
        {
            if (IsActive)
                PostSessionState();
            else if (_startPending)
                PostState("pending", PendingMessage);
            else
                TryAdopt();
        }

        /// <summary>The tab shows another workspace: <see cref="TryAdopt"/> looks again.</summary>
        public void AllowAdopt() => _adoptChecked = false;

        /// <summary>Remote sessions from before a VS restart (or a reload of the tool window), once per workspace:
        /// <list type="bullet">
        /// <item>one that <b>ended while VS was closed</b> (PC shut down, ended from the phone, …) never got its
        /// end-of-session import — its conversation is imported into the chat's history now and the leftover
        /// registry entry removed (<c>claude rm</c>), so this happens once. Each tab does it for the chat it shows (its view
        /// has to follow), the first tab also for the chats no tab shows;</item>
        /// <item>one <b>still running</b> on the current chat is adopted: the panel locks again instead of
        /// letting a prompt race it.</item>
        /// </list></summary>
        public void TryAdopt()
        {
            if (_adoptChecked || IsActive)
                return;
            _adoptChecked = true;
            var exe = _host.LocateCli();
            if (exe == null)
                return;
            var currentId = _host.CurrentChat.SessionId;
            var cwd = _host.WorkspaceDirectory;
            var firstTab = _host.IsFirstTab;
            var otherTabs = _host.SessionIdsOfOtherTabs;
            bool ImportsHere(string id) => string.Equals(id, currentId, StringComparison.OrdinalIgnoreCase)
                || (firstTab && !otherTabs.Contains(id, StringComparer.OrdinalIgnoreCase));
            _host.Run(async () =>
            {
                try { await AdoptAsync(exe, cwd, currentId, ImportsHere).ConfigureAwait(false); }
                catch { /* best-effort — nothing adopted */ }
            });
        }

        private async Task AdoptAsync(string exe, string? cwd, string? currentId, Func<string, bool> importsHere)
        {
            if (!await _cli.SupportsBackgroundSessionsAsync(exe).ConfigureAwait(false))
                return;
            var background = (await _cli.ListSessionsAsync(exe, cwd, _host.ShutdownToken).ConfigureAwait(false))
                .Where(s => s.Kind == "background" && !string.IsNullOrEmpty(s.Id) && !string.IsNullOrEmpty(s.SessionId))
                .ToList();

            var ended = await Task.Run(() => ReadEndedSessions(
                background.Where(s => importsHere(s.SessionId!)), _cli.ProjectDirectory(cwd))).ConfigureAwait(false);

            var removed = new List<string>();
            await _host.OnUiAsync(() =>
            {
                foreach (var (id, transcript) in ended)
                {
                    if (_host.ImportEndedSession(transcript))
                        removed.Add(id);
                }

                var running = currentId == null ? null : background.FirstOrDefault(s =>
                    string.Equals(s.SessionId, currentId, StringComparison.OrdinalIgnoreCase)
                    && !ClaudeBackgroundSessions.HasEnded(s));
                if (running == null || IsActive || _host.IsTurnRunning || !_host.ClaimChat(quiet: true))
                    return;
                // the chat may have moved on on the phone while VS was closed → mirror from the start
                _cli.Adopt(exe, cwd, running, session => Attach(session, fromStart: true));
                PostSessionState();
                _host.Note("Remote control is still running for this chat");
            }).ConfigureAwait(false);

            // drop the leftover registry entries (the transcripts stay) — best-effort
            foreach (var id in removed)
                await _cli.RemoveSessionAsync(exe, id, cwd).ConfigureAwait(false);
        }

        /// <summary>The conversations of this workspace's chats whose remote session ended while VS was closed.</summary>
        private List<(string Id, ImportedCliSession Transcript)> ReadEndedSessions(
            IEnumerable<BackgroundSessionInfo> sessions, string? projectDir)
        {
            var result = new List<(string, ImportedCliSession)>();
            if (projectDir == null)
                return result;
            foreach (var s in sessions)
            {
                if (!ClaudeBackgroundSessions.HasEnded(s) || !_host.KnowsChat(s.SessionId!))
                    continue;
                var transcript = CliSessionReader.ImportTranscript(Path.Combine(projectDir, s.SessionId + ".jsonl"));
                if (transcript != null)
                    result.Add((s.Id!, transcript));
            }
            return result;
        }

        // ── while it runs ────────────────────────────────────────────────────────

        /// <summary>Background thread: the remote session polled. Updates the panel (link/QR once known, busy/idle),
        /// mirrors the conversation and lets a waiting prompt go.</summary>
        private void OnSessionChanged()
        {
            var session = _session;
            if (session == null || !session.IsActive)
                return;
            PostSessionState();
            _mirror.Follow(session.SessionId);
            if (!IsActivity(session, "idle"))
                return;
            _host.Run(() => _host.OnUiAsync(() =>
            {
                if (_session == session && session.IsActive && session.BackgroundId != null)
                    _prompts.OnIdle();
            }));
        }

        private static bool IsActivity(IRemoteSession session, string activity) =>
            string.Equals(session.Activity, activity, StringComparison.OrdinalIgnoreCase);

        /// <summary>A prompt from the panel: typed into the remote session's input box, now or when Claude is done there;
        /// the live mirror then shows it. <paramref name="held"/>: see <see cref="RemotePromptQueue"/>.</summary>
        public void SubmitPrompt(string text, bool held)
        {
            var session = _session;
            _prompts.Submit(text, held,
                canPrompt: session?.BackgroundId != null,
                busy: session != null && IsActivity(session, "busy"));
        }

        /// <summary>web→host <c>remote.cancelPrompt</c>: takes back a waiting prompt.</summary>
        public void CancelPrompt() => _prompts.Cancel();

        private void SendPrompt(string text)
        {
            var session = _session;
            var id = session?.BackgroundId;
            var exe = _host.LocateCli();
            if (exe == null || id == null)
            {
                _prompts.Sent("Claude CLI not found.");
                return;
            }
            var cwd = _host.WorkspaceDirectory;
            _host.Run(async () =>
            {
                string? error;
                try { error = await Task.Run(() => _cli.SendPromptAsync(exe, id, text, cwd, _host.ShutdownToken)).ConfigureAwait(false); }
                catch (Exception ex) { error = ex.Message; }
                var show = false;
                await _host.OnUiAsync(() =>
                {
                    _prompts.Sent(error);
                    show = error == null && _session == session;
                }).ConfigureAwait(false);
                if (show)
                    await Task.Run(() => _mirror.Update(session!.SessionId)).ConfigureAwait(false); // show it right away
            });
        }

        /// <summary>The page shows the chat's record now, not the mirrored transcript.</summary>
        public void PageReplaced() => _mirror.PageReplaced();

        /// <summary>web→host <c>remote.openTerminal</c>.</summary>
        public void OpenTerminal() => _session?.OpenTerminal();

        // ── end ──────────────────────────────────────────────────────────────────

        /// <summary>web→host <c>remote.stop</c>: ends the session; <see cref="OnSessionEnded"/> then imports the
        /// conversation and unlocks the chat.</summary>
        public void Stop()
        {
            if (_startPending)
            {
                _startPending = false; // cancelled before it started
                PostState("stopped");
                return;
            }
            if (_starting)
            {
                _stopRequested = true;
                return;
            }
            var session = _session;
            if (session == null || !session.IsActive)
            {
                PostState("stopped");
                return;
            }
            _host.Run(async () =>
            {
                try { await session.EndAsync(_host.ShutdownToken).ConfigureAwait(false); }
                catch { /* Ended still fires; the import/unlock happens there */ }
            });
        }

        /// <summary>Background thread: the remote session ended (from here, the phone, or its console was closed). Imports
        /// the CLI sessions touched since its start — for a resumed session the same conversation, now advanced by
        /// whatever happened there — and unlocks the chat.</summary>
        private void OnSessionEnded()
        {
            // small slack: the pre-created session file may predate StartedUtc slightly
            var since = (_session?.StartedUtc ?? DateTime.UtcNow).AddSeconds(-10);
            var sessionId = _session?.SessionId; // null: console variant, the CLI didn't tell us
            _mirror.Stop();
            _host.Run(() => ImportAfterEndAsync(sessionId, since));
        }

        private async Task ImportAfterEndAsync(string? sessionId, DateTime since)
        {
            string? cwd = null;
            IReadOnlyCollection<string> otherTabs = Array.Empty<string>();
            await _host.OnUiAsync(() =>
            {
                _prompts.SessionEnded();
                cwd = _host.WorkspaceDirectory;
                otherTabs = _host.SessionIdsOfOtherTabs;
            }).ConfigureAwait(false);

            await Task.Delay(_cli.FlushDelay).ConfigureAwait(false);
            var imported = new List<ImportedCliSession>();
            string? error = null;
            try { imported = await Task.Run(() => ReadSessionsSince(cwd, since, sessionId, otherTabs)).ConfigureAwait(false); }
            catch (Exception ex) { error = ex.Message; }

            await _host.OnUiAsync(() =>
            {
                PostState("stopped"); // always unlock the UI first
                if (error != null)
                    _host.Error("Importing the remote session failed: " + error);
                else if (imported.Count == 0)
                    _host.Note("Remote control ended — no changes to import");
                else
                    _host.ShowImportedSessions(imported);
                _host.CheckWorkspaceSwitch();
            }).ConfigureAwait(false);
        }

        private List<ImportedCliSession> ReadSessionsSince(string? cwd, DateTime since, string? sessionId,
            IReadOnlyCollection<string> otherTabs)
        {
            var projectDir = _cli.ProjectDirectory(cwd);
            if (projectDir == null)
                return new List<ImportedCliSession>();
            // Other tabs (and terminals) write their sessions into the same folder meanwhile. Importing those would
            // replace their chats, checkpoints included — only the remote one is ours.
            return ClaudeBackgroundSessions.SelectRemoteSessionFiles(
                    CliSessionReader.FindSessionsSince(projectDir, since), sessionId, otherTabs)
                .Select(CliSessionReader.ImportTranscript)
                .OfType<ImportedCliSession>()
                .ToList();
        }

        // ── state for the page ───────────────────────────────────────────────────

        /// <summary>Posts the running session's state: <c>ready</c> + message, and for a background session the link
        /// (→ QR), busy/idle and whether it can be opened in a terminal. Any thread.</summary>
        private void PostSessionState(bool resumed = true)
        {
            var session = _session;
            if (session != null && session.IsActive)
                PostState("ready", RunningMessage(session, resumed), session);
        }

        private static string RunningMessage(IRemoteSession session, bool resumed)
        {
            if (session.RunsInConsole)
                return (resumed ? "This chat is now live in the terminal. " : "A new remote session is live in the terminal. ")
                    + "Open the link shown there from the Claude app or claude.ai/code. "
                    + "When you're done, close the terminal or click \"End remote session\" to return here.";
            if (session.Url == null)
                return "Connecting to Remote Control…";
            return (resumed ? "This chat is live for Remote Control. " : "A new remote session is live. ")
                + "Scan the code or open the link in the Claude app / claude.ai/code — what happens there shows "
                + "up below. \"End remote session\" returns the chat to this window.";
        }

        private void PostState(string state, string? message = null, IRemoteSession? session = null)
        {
            var msg = new JObject
            {
                ["type"] = "remote.state",
                ["state"] = state,
                ["inTerminal"] = session == null || session.RunsInConsole,
            };
            if (message != null)
                msg["message"] = message;
            if (session != null)
            {
                if (session.Url != null)
                    msg["url"] = session.Url;
                if (session.Activity != null)
                    msg["activity"] = session.Activity;
                msg["canOpenTerminal"] = session.CanOpenTerminal;
                msg["canPrompt"] = session.BackgroundId != null; // the composer stays usable (RemotePromptSender)
            }
            _host.Post(msg);
        }
    }
}
