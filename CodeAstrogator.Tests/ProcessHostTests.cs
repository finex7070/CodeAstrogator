using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CodeAstrogator.Core;
using Xunit;

namespace CodeAstrogator.Tests
{
    public class ProcessHostTests
    {
        [Fact]
        public void BuildArguments_MinimalTurn_PromptStaysOffTheCommandLine()
        {
            var args = ClaudeCliProcessHost.BuildArguments(new ClaudeTurnRequest
            {
                Prompt = "hello multi\nline prompt",
                ExecutablePath = "claude.exe",
            });

            // prompt is piped via stdin (as a stream-json user message), never via argv
            Assert.Equal("-p --input-format stream-json --output-format stream-json --verbose --include-partial-messages", args);
        }

        /// <summary>An npm installation is a claude.cmd that passes its arguments on (<c>%*</c>): cmd.exe must not take
        /// anything in them for a command, a variable or an escape.</summary>
        [Fact]
        public async Task BatchFile_PassesArgumentsOnUnchanged()
        {
            var dir = Path.Combine(Path.GetTempPath(), "ca shim (" + Guid.NewGuid().ToString("n") + ")");
            Directory.CreateDirectory(dir);
            try
            {
                File.WriteAllText(Path.Combine(dir, "args.ps1"),
                    "$i = 0; foreach ($a in $args) { [Console]::Out.WriteLine('[' + $i++ + ']' + $a) }");
                var shim = Path.Combine(dir, "claude.cmd");
                File.WriteAllText(shim, "@ECHO off\r\nSETLOCAL\r\npowershell -NoProfile -ExecutionPolicy Bypass -File \"%~dp0args.ps1\" %*\r\n");
                var args = new[]
                {
                    "https://h/mcp?a=1&b=2", "Say \"hi & echo HACKED", "100%PATH%x", "a^b|c>d<e", "C:\\a b\\", "x (y) !z!",
                    "{\"worktree\":{\"bgIsolation\":\"none\"}}", "say \"%PATH%\" & echo HACKED", "plain",
                };
                var result = await CliCommandRunner.RunAsync(shim, new CliCommand { Args = args, TimeoutMs = 60_000 }, CancellationToken.None);
                Assert.Equal(args.Select((a, i) => "[" + i + "]" + a),
                    result.StdOut.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
                Assert.Equal("", result.StdErr.Trim());
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public void ExeFile_IsStartedDirectly()
        {
            var psi = new System.Diagnostics.ProcessStartInfo();
            CliStart.Apply(psi, @"C:\a b\claude.exe", "-p \"x & y\"");
            Assert.Equal(@"C:\a b\claude.exe", psi.FileName);
            Assert.Equal("-p \"x & y\"", psi.Arguments);
            Assert.Equal("\"C:\\a b\\claude.exe\" attach 1", CliStart.CommandLine(@"C:\a b\claude.exe", "attach 1"));
        }

        [Fact]
        public void StreamJsonInput_IsOneAsciiOnlyUserMessageLine()
        {
            var line = StreamJsonInput.BuildUserMessage("Größe \"ok\"\nzweite Zeile 🚀");

            Assert.EndsWith("\n", line);
            Assert.Equal(1, line.Count(c => c == '\n')); // the prompt's own newline is escaped
            Assert.True(line.All(c => c < 128), "non-ASCII must be \\u-escaped");

            var obj = Newtonsoft.Json.Linq.JObject.Parse(line);
            Assert.Equal("user", obj.Value<string>("type"));
            Assert.Equal("user", obj["message"]!.Value<string>("role"));
            var block = (Newtonsoft.Json.Linq.JObject)obj["message"]!["content"]![0]!;
            Assert.Equal("text", block.Value<string>("type"));
            Assert.Equal("Größe \"ok\"\nzweite Zeile 🚀", block.Value<string>("text"));
        }

        [Fact]
        public void BuildArguments_WithResumeModelAndPermissionMode()
        {
            var args = ClaudeCliProcessHost.BuildArguments(new ClaudeTurnRequest
            {
                Prompt = "do it",
                SessionId = "sess-1",
                Model = "opus",
                PermissionMode = "acceptEdits",
            });

            Assert.Contains("--resume sess-1", args);
            Assert.Contains("--model opus", args);
            Assert.Contains("--permission-mode acceptEdits", args);
            Assert.DoesNotContain("do it", args);
        }

        [Fact]
        public void BuildArguments_WithEffort()
        {
            var args = ClaudeCliProcessHost.BuildArguments(new ClaudeTurnRequest
            {
                Prompt = "x",
                Effort = "xhigh",
            });

            Assert.Contains("--effort xhigh", args);
        }

        [Fact]
        public void BuildArguments_DefaultPermissionMode_OmitsFlag()
        {
            var args = ClaudeCliProcessHost.BuildArguments(new ClaudeTurnRequest
            {
                Prompt = "x",
                PermissionMode = "default",
            });

            Assert.DoesNotContain("--permission-mode", args);
        }

        [Theory]
        [InlineData("plain", "plain")]
        [InlineData("two words", "\"two words\"")]
        [InlineData("say \"hi\"", "\"say \\\"hi\\\"\"")]
        [InlineData("", "\"\"")]
        public void Quote_FollowsWindowsArgvRules(string input, string expected)
        {
            Assert.Equal(expected, ClaudeCliProcessHost.Quote(input));
        }

        [Fact]
        public void Quote_TrailingBackslashBeforeClosingQuote_IsDoubled()
        {
            Assert.Equal("\"C:\\path with space\\\\\"", ClaudeCliProcessHost.Quote("C:\\path with space\\"));
        }

        [Fact]
        public void Deliver_KeepsTheExceptionIn_AndReportsIt()
        {
            string? report = null;
            ClaudeCliProcessHost.Deliver(_ => throw new InvalidOperationException("odd line"), "x", r => report = r);
            Assert.Contains("InvalidOperationException: odd line", report);

            // not even a failing report gets out
            ClaudeCliProcessHost.Deliver(_ => throw new InvalidOperationException(), "x", _ => throw new Exception());
        }

        [Fact]
        public async Task RunTurn_ThrowingLineHandler_DoesNotEndTheProcess_LaterLinesStillArrive()
        {
            // An exception out of OutputDataReceived is unhandled on .NET Framework: without the guard this takes the
            // whole test host down (in the extension: Visual Studio).
            var script = Path.Combine(Path.GetTempPath(), "host-" + Guid.NewGuid().ToString("n") + ".cmd");
            File.WriteAllText(script, "@echo off\r\nset /p line=\r\necho first\r\necho second\r\nexit 5\r\n");
            try
            {
                var lines = new List<string>();
                var exit = await new ClaudeCliProcessHost().RunTurnAsync(
                    new ClaudeTurnRequest { ExecutablePath = script, Prompt = "hi" },
                    line =>
                    {
                        lines.Add(line);
                        if (line == "first")
                            throw new InvalidOperationException("odd line");
                    },
                    CancellationToken.None);

                Assert.Equal(new[] { "first", "second" }, lines);
                Assert.Equal(5, exit.ExitCode);
                Assert.Contains("odd line", exit.StdErrTail); // shown with the turn's error
            }
            finally
            {
                File.Delete(script);
            }
        }
    }
}
