using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CodeAstrogator.Bridge;
using CodeAstrogator.Core;
using CodeAstrogator.Services;
using Newtonsoft.Json.Linq;
using Xunit;

namespace CodeAstrogator.Tests
{
    /// <summary>Remote Control of a chat tab, without a CLI: who has the chat when, and what reaches the page.</summary>
    public sealed class RemoteControlTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "ca-remote-" + Guid.NewGuid().ToString("n"));
        private readonly FakeHost _host = new FakeHost();
        private readonly FakeCli _cli = new FakeCli();
        private readonly RemoteControl _remote;

        public RemoteControlTests()
        {
            Directory.CreateDirectory(_dir);
            _cli.ProjectDir = _dir;
            _remote = new RemoteControl(_host, _cli);
        }

        public void Dispose()
        {
            _remote.Dispose();
            Directory.Delete(_dir, recursive: true);
        }

        private string? LastState => _host.Of("remote.state").LastOrDefault()?.Value<string>("state");

        private void WriteTranscript(string id, params string[] prompts)
        {
            File.WriteAllLines(Path.Combine(_dir, id + ".jsonl"), prompts.Select((p, i) => new JObject
            {
                ["type"] = "user",
                ["uuid"] = "u" + i,
                ["message"] = new JObject { ["role"] = "user", ["content"] = p },
            }.ToString(Newtonsoft.Json.Formatting.None)));
        }

        private async Task StartedAsync()
        {
            _remote.Start();
            _cli.Session.Started.SetResult(true);
            await _host.SettleAsync();
            Assert.Equal("ready", LastState);
        }

        [Fact]
        public async Task The_chat_belongs_to_the_remote_session_from_the_click_on()
        {
            _remote.Start();
            Assert.True(_remote.IsActive);
            Assert.True(_remote.IsStarting);
            Assert.Equal("starting", LastState);

            _cli.Session.Started.SetResult(true);
            await _host.SettleAsync();

            Assert.False(_remote.IsStarting);
            Assert.True(_remote.IsActive);
            Assert.Equal("chat-1", _cli.Session.ResumedId);
            Assert.Equal(1, _host.LocalProcessEnded);
            Assert.Equal(1, _host.HeldPromptReleased);
        }

        [Fact]
        public async Task During_a_turn_the_start_waits_for_the_turn()
        {
            _host.IsTurnRunning = true;
            _remote.Start();
            Assert.Equal("pending", LastState);
            Assert.False(_remote.IsActive);
            Assert.True(_remote.OnTurnReleased()); // a follow-up turn took over → still waits

            _host.IsTurnRunning = false;
            Assert.False(_remote.OnTurnReleased());
            Assert.True(_remote.IsActive);
            _cli.Session.Started.SetResult(true);
            await _host.SettleAsync();
            Assert.Equal("ready", LastState);
        }

        [Fact]
        public void A_waiting_start_can_be_called_off()
        {
            _host.IsTurnRunning = true;
            _remote.Start();
            _remote.Stop();
            _host.IsTurnRunning = false;

            Assert.False(_remote.OnTurnReleased());
            Assert.Equal("stopped", LastState);
            Assert.False(_remote.IsActive);
        }

        [Fact]
        public async Task Stop_while_starting_ends_the_session_as_soon_as_it_is_up()
        {
            _remote.Start();
            _remote.Stop();
            Assert.Equal(0, _cli.Session.EndCalls);

            _cli.Session.Started.SetResult(true);
            await _host.SettleAsync();

            Assert.Equal(1, _cli.Session.EndCalls);
            Assert.False(_remote.IsActive);
            Assert.Equal("stopped", LastState);
        }

        [Fact]
        public async Task A_failed_start_reports_the_reason_and_gives_the_chat_back()
        {
            _remote.Start();
            _cli.Session.LastError = "not logged in";
            _cli.Session.Started.SetResult(false);
            await _host.SettleAsync();

            var state = _host.Of("remote.state").Last();
            Assert.Equal("error", state.Value<string>("state"));
            Assert.Contains("not logged in", state.Value<string>("message"));
            Assert.False(_remote.IsActive);
        }

        [Fact]
        public async Task A_failed_start_unlocks_the_chat_at_once_when_a_prompt_waits()
        {
            _host.HasHeldPrompt = true;
            _remote.Start();
            _cli.Session.Started.SetResult(false);
            await _host.SettleAsync();

            Assert.Equal("stopped", LastState);
            Assert.Single(_host.Errors);
            Assert.Equal(1, _host.HeldPromptReleased);
        }

        [Fact]
        public void A_start_that_cannot_work_leaves_the_pending_review_alone()
        {
            _host.Exe = null;
            _remote.Start();

            Assert.Equal("error", LastState);
            Assert.Equal(0, _host.ReviewsKept);
        }

        [Fact]
        public void A_start_beyond_the_limit_says_so_and_leaves_the_chat_unlocked()
        {
            _host.RemoteLimitReached = "Remote control already runs in 3 chats";
            _remote.Start();

            Assert.Equal("stopped", LastState);
            Assert.False(_remote.IsActive);
            Assert.Equal(0, _host.ReviewsKept);
        }

        [Theory]
        [InlineData(true, "ready")]
        [InlineData(false, "error")] // a console does not tell which conversation is its own
        public async Task Only_consoles_are_limited_to_one_tab(bool background, string expected)
        {
            _host.RemoteConsoleInOtherTab = true;
            _cli.Background = background;
            _remote.Start();
            _cli.Session.Started.SetResult(true);
            await _host.SettleAsync();

            Assert.Equal(expected, LastState);
            Assert.Equal(background, _remote.IsActive);
        }

        [Fact]
        public async Task The_end_imports_the_conversation_and_only_that_one()
        {
            await StartedAsync();
            WriteTranscript("chat-1", "from the phone");
            WriteTranscript("someone-else", "a terminal next door");
            _cli.Session.RaiseEnded();
            await _host.SettleAsync();

            Assert.Equal("stopped", LastState);
            Assert.Equal("chat-1", Assert.Single(_host.Shown).SessionId);
            Assert.Equal(1, _host.WorkspaceChecks);
        }

        [Fact]
        public async Task An_end_without_changes_says_so()
        {
            await StartedAsync();
            _cli.Session.RaiseEnded();
            await _host.SettleAsync();

            Assert.Contains("no changes", Assert.Single(_host.Notes));
            Assert.Empty(_host.Shown);
        }

        [Fact]
        public async Task A_prompt_waits_while_Claude_works_there_and_goes_out_when_idle()
        {
            await StartedAsync();
            _cli.Session.Activity = "busy";
            _remote.SubmitPrompt("hello", held: false);
            _cli.Session.RaiseChanged();
            await _host.SettleAsync();
            Assert.Empty(_cli.SentPrompts);

            _cli.Session.Activity = "idle";
            _cli.Session.RaiseChanged();
            await _host.SettleAsync();

            Assert.Equal(new[] { "hello" }, _cli.SentPrompts);
            Assert.Equal(new[] { "queued", "sending", "sent" }, _host.PromptStates);
        }

        [Fact]
        public async Task A_prompt_that_fails_reports_why()
        {
            await StartedAsync();
            _cli.SendError = "a dialog is open there";
            _remote.SubmitPrompt("hello", held: true);
            await _host.SettleAsync();

            Assert.Equal(new[] { "sending", "error" }, _host.PromptStates);
            Assert.Equal("hello", Assert.Single(_host.Of("composer.append")).Value<string>("text"));
        }

        [Fact]
        public async Task A_session_still_running_from_before_a_restart_is_adopted()
        {
            WriteTranscript("chat-1", "done on the phone meanwhile");
            _cli.Sessions.Add(new BackgroundSessionInfo { Id = "b1", SessionId = "chat-1", Kind = "background", Status = "idle" });
            _remote.ResumeOnReady();
            await _host.SettleAsync();

            Assert.True(_remote.IsActive);
            Assert.Equal("ready", LastState);
            _cli.Session.RaiseChanged();
            Assert.Single(_host.Of("transcript.mirror")); // the chat shown here was behind
        }

        [Fact]
        public async Task A_session_that_ended_meanwhile_is_imported_once_and_removed()
        {
            WriteTranscript("chat-1", "done on the phone");
            WriteTranscript("unknown", "not a chat of this workspace");
            foreach (var id in new[] { "chat-1", "unknown" })
                _cli.Sessions.Add(new BackgroundSessionInfo { Id = "b-" + id, SessionId = id, Kind = "background", State = "done" });
            _remote.TryAdopt();
            await _host.SettleAsync();
            _remote.TryAdopt(); // looks once only
            await _host.SettleAsync();

            Assert.Equal("chat-1", Assert.Single(_host.ImportedEnded).SessionId);
            Assert.Equal(new[] { "b-chat-1" }, _cli.Removed);
            Assert.False(_remote.IsActive);
        }

        [Theory]
        [InlineData(true, new[] { "chat-1", "chat-closed" })] // the first tab: its own chat and those no tab shows
        [InlineData(false, new[] { "chat-1" })]
        public async Task Each_tab_imports_what_ended_for_its_own_chat(bool firstTab, string[] expected)
        {
            _host.IsFirstTab = firstTab;
            _host.SessionIdsOfOtherTabs = new[] { "chat-2" };
            foreach (var id in new[] { "chat-1", "chat-2", "chat-closed" })
            {
                WriteTranscript(id, "done on the phone");
                _cli.Sessions.Add(new BackgroundSessionInfo { Id = "b-" + id, SessionId = id, Kind = "background", State = "done" });
            }
            _remote.TryAdopt();
            await _host.SettleAsync();

            Assert.Equal(expected, _host.ImportedEnded.Select(s => s.SessionId));
            Assert.Equal(expected.Select(id => "b-" + id), _cli.Removed);
        }

        private sealed class FakeHost : IRemoteControlHost
        {
            private readonly List<Task> _work = new List<Task>();
            private readonly List<JObject> _posted = new List<JObject>();
            private readonly object _ui = new object(); // "the UI thread": one action at a time

            public readonly List<string> Notes = new List<string>();
            public readonly List<string> Errors = new List<string>();
            public readonly List<ImportedCliSession> Shown = new List<ImportedCliSession>();
            public readonly List<ImportedCliSession> ImportedEnded = new List<ImportedCliSession>();
            public string? Exe = "claude.exe";
            public int ReviewsKept, LocalProcessEnded, HeldPromptReleased, WorkspaceChecks;

            public bool IsTurnRunning { get; set; }
            public bool RemoteConsoleInOtherTab { get; set; }
            public string? RemoteLimitReached { get; set; }
            public bool IsFirstTab { get; set; } = true;
            public bool HasHeldPrompt { get; set; }
            public bool ChatIsFree { get; set; } = true;
            public bool ClaimChat(bool quiet) => ChatIsFree;
            public string? WorkspaceDirectory => @"C:\SampleShop";
            public (string? SessionId, string Title) CurrentChat => ("chat-1", "Sample chat");
            public CancellationToken ShutdownToken => CancellationToken.None;
            public string? LocateCli() => Exe;
            public bool KnowsChat(string sessionId) => sessionId.StartsWith("chat-");
            public IReadOnlyCollection<string> SessionIdsOfOtherTabs { get; set; } = Array.Empty<string>();
            public void KeepPendingReview() => ReviewsKept++;
            public Task EndLocalProcessAsync() { LocalProcessEnded++; return Task.CompletedTask; }
            public void ReleaseHeldPrompt() => HeldPromptReleased++;
            public bool ImportEndedSession(ImportedCliSession session) { ImportedEnded.Add(session); return true; }
            public void ShowImportedSessions(IReadOnlyList<ImportedCliSession> sessions) => Shown.AddRange(sessions);
            public void CheckWorkspaceSwitch() => WorkspaceChecks++;
            public void Note(string text) => Notes.Add(text);
            public void Error(string text) => Errors.Add(text);
            public void Post(JObject message) { lock (_posted) _posted.Add(message); }
            public void Run(Func<Task> work) { var task = work(); lock (_work) _work.Add(task); }
            public Task OnUiAsync(Action action) { lock (_ui) action(); return Task.CompletedTask; }

            public List<JObject> Of(string type) { lock (_posted) return _posted.Where(m => m.Value<string>("type") == type).ToList(); }
            public string[] PromptStates => Of("remote.prompt").Select(m => m.Value<string>("state")!).ToArray();

            /// <summary>Waits until everything started is done, including what that started.</summary>
            public async Task SettleAsync()
            {
                while (true)
                {
                    Task[] open;
                    lock (_work)
                    {
                        open = _work.ToArray();
                        _work.Clear();
                    }
                    if (open.Length == 0)
                        return;
                    var all = Task.WhenAll(open);
                    Assert.Same(all, await Task.WhenAny(all, Task.Delay(10000)));
                    await all;
                }
            }
        }

        private sealed class FakeCli : RemoteControlCli
        {
            public readonly FakeSession Session = new FakeSession();
            public readonly List<BackgroundSessionInfo> Sessions = new List<BackgroundSessionInfo>();
            public readonly List<string> Removed = new List<string>();
            public readonly List<string> SentPrompts = new List<string>();
            public string? ProjectDir, SendError;
            public bool Background = true;

            public override Task<bool> SupportsBackgroundSessionsAsync(string exe) => Task.FromResult(Background);
            public override IRemoteSession CreateSession(bool background) => Session;
            public override void Adopt(string exe, string? cwd, BackgroundSessionInfo running, Action<IRemoteSession> attach)
            {
                attach(Session);
                Session.SessionId = running.SessionId;
                Session.IsActive = true;
            }
            public override Task<IReadOnlyList<BackgroundSessionInfo>> ListSessionsAsync(string exe, string? cwd, CancellationToken ct) =>
                Task.FromResult<IReadOnlyList<BackgroundSessionInfo>>(Sessions);
            public override Task RemoveSessionAsync(string exe, string id, string? cwd) { Removed.Add(id); return Task.CompletedTask; }
            public override Task<string?> SendPromptAsync(string exe, string id, string text, string? cwd, CancellationToken ct)
            {
                SentPrompts.Add(text);
                return Task.FromResult(SendError);
            }
            public override void TrustWorkspace(string? cwd) { } // the real one writes ~/.claude.json
            public override string? ProjectDirectory(string? cwd) => ProjectDir;
            public override TimeSpan FlushDelay => TimeSpan.Zero;
        }

        private sealed class FakeSession : IRemoteSession
        {
            public readonly TaskCompletionSource<bool> Started = new TaskCompletionSource<bool>();
            public string? ResumedId;
            public int EndCalls;
            public bool IsActive { get; set; }
            public DateTime StartedUtc { get; } = DateTime.UtcNow;
            public string? LastError { get; set; }
            public string? Url => "https://claude.ai/code/session_x";
            public string? SessionId { get; set; }
            public string? BackgroundId => "b1";
            public bool RunsInConsole => false;
            public string? Activity { get; set; } = "idle";
            public bool CanOpenTerminal => true;
            public event Action? Ended;
            public event Action? Changed;

            public async Task<bool> StartAsync(string exe, string? resumeSessionId, string? cwd, string? name, CancellationToken ct)
            {
                ResumedId = SessionId = resumeSessionId;
                return IsActive = await Started.Task;
            }
            public Task EndAsync(CancellationToken ct) { EndCalls++; RaiseEnded(); return Task.CompletedTask; }
            public void RaiseEnded() { IsActive = false; Ended?.Invoke(); }
            public void RaiseChanged() => Changed?.Invoke();
            public void OpenTerminal() { }
            public void Dispose() { }
        }
    }
}
