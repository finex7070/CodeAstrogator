using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CodeAstrogator.Core;
using Xunit;

namespace CodeAstrogator.Tests
{
    /// <summary>
    /// Covers the <c>--permission-mode</c> value selection. The regression behind these tests:
    /// omitting the flag used to mean "ask about everything", but on CLI 2.1.2xx+ it resolves to
    /// <c>auto</c>, where the model decides whether to consult <c>--permission-prompt-tool</c> —
    /// so "Review edits at end of turn" captured no baseline and silently produced no review.
    /// </summary>
    public class CliCapabilitiesTests
    {
        /// <summary>Never actually launched here — MapPermissionMode is pure.</summary>
        private sealed class StubProcessHost : IClaudeProcessHost
        {
            public Task<ClaudeTurnExit> RunTurnAsync(ClaudeTurnRequest request, Action<string> onStdoutLine, CancellationToken ct)
                => Task.FromResult(new ClaudeTurnExit { ExitCode = 1, StdErrTail = "not used" });
        }

        // Verbatim shape of `claude --help` on 2.1.263 (wrapped exactly as the CLI prints it).
        private const string Help2_1_263 = @"Usage: claude [options] [command] [prompt]

Options:
  -d, --debug [filter]                  Enable debug mode
  --permission-mode <mode>              Permission mode to use for the session
                                        (choices: ""acceptEdits"", ""auto"",
                                        ""bypassPermissions"", ""manual"",
                                        ""dontAsk"", ""plan"")
  -c, --continue                        Continue the most recent conversation
";

        // Legacy shape (<= 2.1.178): no `manual`, but a `default` value.
        private const string HelpLegacy = @"Options:
  --permission-mode <mode>              Permission mode to use for the session
                                        (choices: ""default"", ""acceptEdits"",
                                        ""plan"", ""bypassPermissions"")
";

        [Fact]
        public void ParseHelp_CurrentCli_OffersManual()
        {
            var caps = ClaudeCliCapabilities.ParseHelp(Help2_1_263);

            Assert.True(caps.Known);
            Assert.True(caps.SupportsManualPermissionMode);
            Assert.False(caps.SupportsDefaultPermissionMode);
            Assert.Equal("manual", caps.AskPermissionModeArg);
        }

        [Fact]
        public void ParseHelp_PromptSuggestions_OnlyWhenListed()
        {
            Assert.False(ClaudeCliCapabilities.ParseHelp(Help2_1_263).SupportsPromptSuggestions);

            var withFlag = Help2_1_263 +
                "  --prompt-suggestions [value]          Enable prompt suggestions. In print/SDK\n" +
                "                                        mode, emits a prompt_suggestion message\n";
            Assert.True(ClaudeCliCapabilities.ParseHelp(withFlag).SupportsPromptSuggestions);
        }

        [Fact]
        public void ParseHelp_NoSessionPersistence_OnlyWhenListed()
        {
            Assert.False(ClaudeCliCapabilities.ParseHelp(Help2_1_263).SupportsNoSessionPersistence);

            var withFlag = Help2_1_263 +
                "  --no-session-persistence              Disable session persistence - sessions\n" +
                "                                        will not be saved to disk\n";
            Assert.True(ClaudeCliCapabilities.ParseHelp(withFlag).SupportsNoSessionPersistence);
        }

        [Fact]
        public void ParseHelp_LegacyCli_HasNoManual_SoTheFlagIsOmitted()
        {
            var caps = ClaudeCliCapabilities.ParseHelp(HelpLegacy);

            Assert.True(caps.Known);
            Assert.False(caps.SupportsManualPermissionMode);
            Assert.True(caps.SupportsDefaultPermissionMode);
            Assert.Null(caps.AskPermissionModeArg); // omission still means "ask" there
        }

        [Theory]
        [InlineData("")]
        [InlineData("Usage: claude [options]\n  -d, --debug  Enable debug mode\n")]
        [InlineData("  --permission-mode <mode>  Permission mode to use for the session\n")]
        public void ParseHelp_Unreadable_ReportsUnknown(string help)
        {
            var caps = ClaudeCliCapabilities.ParseHelp(help);

            Assert.False(caps.Known);
            Assert.Null(caps.AskPermissionModeArg); // → callers keep the legacy behaviour
        }

        [Fact]
        public void ReviewEditsAtTurnEnd_PassesTheAskModeExplicitly()
        {
            var session = new ClaudeSessionService(new StubProcessHost());
            session.Settings.PermissionMode = "acceptEdits";
            session.Settings.ReviewEditsAtTurnEnd = true;
            session.AskPermissionModeArg = "manual"; // what the probe found on this CLI

            // NOT "acceptEdits" (the CLI would apply edits itself, no baseline) and NOT null
            // (that is `auto`, where the model may skip the hook entirely).
            Assert.Equal("manual", session.MapPermissionMode());
        }

        [Fact]
        public void ReviewEditsAtTurnEnd_OnLegacyCli_FallsBackToOmittingTheFlag()
        {
            var session = new ClaudeSessionService(new StubProcessHost());
            session.Settings.PermissionMode = "acceptEdits";
            session.Settings.ReviewEditsAtTurnEnd = true;
            session.AskPermissionModeArg = null; // legacy CLI: no `manual` value exists

            Assert.Null(session.MapPermissionMode());
        }

        [Fact]
        public void AskMode_AlsoPassesTheAskModeExplicitly()
        {
            var session = new ClaudeSessionService(new StubProcessHost());
            session.Settings.PermissionMode = "ask";
            session.AskPermissionModeArg = "manual";

            // Same bug hits plain "Ask before edits": on `auto` the CLI may apply an edit
            // without ever prompting.
            Assert.Equal("manual", session.MapPermissionMode());
        }

        [Fact]
        public void PlanMode_AndAcceptEdits_AreUnaffectedByTheProbe()
        {
            var plan = new ClaudeSessionService(new StubProcessHost());
            plan.Settings.PermissionMode = "ask";
            plan.Settings.PlanMode = true;
            plan.AskPermissionModeArg = "manual";
            Assert.Equal("plan", plan.MapPermissionMode());

            var accept = new ClaudeSessionService(new StubProcessHost());
            accept.Settings.PermissionMode = "acceptEdits";
            accept.Settings.ReviewEditsAtTurnEnd = false;
            accept.AskPermissionModeArg = "manual";
            Assert.Equal("acceptEdits", accept.MapPermissionMode());
        }

        // ── probe: retry, sharing, fallback ──────────────────────────────────────

        private static string NewExe() => @"C:\fake\" + Guid.NewGuid().ToString("n") + ".exe"; // never started

        [Fact]
        public async Task Probe_FailureIsRetriedOnce_AndNotCached()
        {
            var exe = NewExe();
            var runs = 0;
            Task<string?> HelpAsync(string _) => Task.FromResult(++runs <= 2 ? null : Help2_1_263);

            var failed = await ClaudeCliCapabilities.GetAsync(exe, HelpAsync, CancellationToken.None);
            Assert.Equal(2, runs); // the attempt + one retry
            Assert.False(failed.Known);
            Assert.False(failed.ProbeSucceeded);
            Assert.False(failed.IsFallback);

            var next = await ClaudeCliCapabilities.GetAsync(exe, HelpAsync, CancellationToken.None); // probes again
            Assert.True(next.Known);
            Assert.Equal("manual", next.AskPermissionModeArg);
            Assert.Equal(3, runs);

            await ClaudeCliCapabilities.GetAsync(exe, HelpAsync, CancellationToken.None);
            Assert.Equal(3, runs); // a good result is cached
        }

        [Fact]
        public async Task Probe_RetrySucceeds_WithinTheSameCall()
        {
            var runs = 0;
            var caps = await ClaudeCliCapabilities.GetAsync(NewExe(),
                _ => ++runs == 1 ? throw new InvalidOperationException("busy") : Task.FromResult<string?>(Help2_1_263),
                CancellationToken.None);
            Assert.True(caps.Known);
            Assert.False(caps.IsFallback);
        }

        [Fact]
        public async Task Probe_ConcurrentCallers_ShareOneRun()
        {
            var exe = NewExe();
            var runs = 0;
            var gate = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
#pragma warning disable VSTHRD003 // the gate is this test's own
            Task<string?> HelpAsync(string _)
            {
                Interlocked.Increment(ref runs);
                return gate.Task;
            }
#pragma warning restore VSTHRD003
            using var cts = new CancellationTokenSource();
            var impatient = ClaudeCliCapabilities.GetAsync(exe, HelpAsync, cts.Token);
            var others = Enumerable.Range(0, 8)
                .Select(_ => ClaudeCliCapabilities.GetAsync(exe, HelpAsync, CancellationToken.None)).ToArray();

            cts.Cancel(); // ends this caller's wait only — it must not spoil the shared probe
            Assert.False((await impatient).Known);

            gate.SetResult(Help2_1_263);
            Assert.All(await Task.WhenAll(others), c => Assert.True(c.Known));
            Assert.Equal(1, runs);
        }

        [Fact]
        public async Task Probe_FailsAfterAGoodOne_FallsBackToIt()
        {
            var exe = NewExe();
            await ClaudeCliCapabilities.GetAsync(exe, _ => Task.FromResult<string?>(Help2_1_263), CancellationToken.None);
            ClaudeCliCapabilities.Invalidate(); // settings saved

            var caps = await ClaudeCliCapabilities.GetAsync(exe, _ => Task.FromResult<string?>(null), CancellationToken.None);
            Assert.True(caps.Known);
            Assert.True(caps.IsFallback);
            Assert.Equal("manual", caps.AskPermissionModeArg);
        }

        [Fact]
        public async Task Probe_LegacyCli_IsAnAnswer_NotAFailure()
        {
            var runs = 0;
            var caps = await ClaudeCliCapabilities.GetAsync(NewExe(),
                _ => { runs++; return Task.FromResult<string?>(HelpLegacy); }, CancellationToken.None);

            Assert.Equal(1, runs); // conclusive → no retry
            Assert.True(caps.Known);
            Assert.True(caps.ProbeSucceeded);
            Assert.Null(caps.AskPermissionModeArg);
        }

        [Fact]
        public void ParseHelp_ListCutOff_IsUnknown_NotLegacy()
        {
            // output that ends inside the list: "manual" may have been next
            var caps = ClaudeCliCapabilities.ParseHelp(
                Help2_1_263.Substring(0, Help2_1_263.IndexOf("\"manual\"", StringComparison.Ordinal)));
            Assert.True(caps.ProbeSucceeded);
            Assert.False(caps.Known);
        }

        [Fact]
        public async Task Probe_RealProcess_ReadsTheOutput_AndReportsAFailingOne()
        {
            var dir = Path.Combine(Path.GetTempPath(), "caps-" + Guid.NewGuid().ToString("n"));
            Directory.CreateDirectory(dir);
            try
            {
                var good = Path.Combine(dir, "good.cmd");
                File.WriteAllText(good, "@echo off\r\necho   --permission-mode ^<mode^>  Mode (choices: \"manual\", \"plan\")\r\n");
                Assert.Equal("manual", (await ClaudeCliCapabilities.GetAsync(good)).AskPermissionModeArg);

                var bad = Path.Combine(dir, "bad.cmd");
                File.WriteAllText(bad, "@echo off\r\necho   --permission-mode ^<mode^>  Mode (choices: \"plan\")\r\nexit 3\r\n");
                var caps = await ClaudeCliCapabilities.GetAsync(bad);
                Assert.False(caps.Known);
                Assert.False(caps.ProbeSucceeded);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
