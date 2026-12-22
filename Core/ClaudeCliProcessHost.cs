using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CodeAstrogator.Core
{
    /// <summary>
    /// Runs <c>claude -p</c> with stream-json output, one process per turn (Teil A §A3).
    /// The prompt is written to stdin (not argv) so multiline prompts survive the
    /// Windows command line and the npm .cmd shim unscathed — as one stream-json user message
    /// (<see cref="StreamJsonInput"/>), after which stdin is closed.
    /// </summary>
    public sealed class ClaudeCliProcessHost : IClaudeProcessHost
    {
        public async Task<ClaudeTurnExit> RunTurnAsync(
            ClaudeTurnRequest request,
            Action<string> onStdoutLine,
            CancellationToken ct)
        {
            if (string.IsNullOrEmpty(request.ExecutablePath))
                throw new InvalidOperationException("Claude executable path is not set.");

            var psi = new ProcessStartInfo
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            CliStart.Apply(psi, request.ExecutablePath, BuildArguments(request));

            if (!string.IsNullOrEmpty(request.WorkingDirectory))
                psi.WorkingDirectory = request.WorkingDirectory;

            foreach (var kv in request.Environment)
                psi.EnvironmentVariables[kv.Key] = kv.Value;

            var stderrTail = new ConcurrentTail(40);

            using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
            var exited = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            process.Exited += (_, __) =>
            {
                try { exited.TrySetResult(process.ExitCode); }
                catch { exited.TrySetResult(-1); }
            };

            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data != null)
                    Deliver(onStdoutLine, e.Data, stderrTail.Add);
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data != null)
                    Deliver(stderrTail.Add, e.Data, null);
            };

            process.Start();
            var pid = process.Id;
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            try { request.ProcessStarted?.Invoke(pid); } catch { /* listener errors are not ours */ }

            // One stream-json user message. stdout is already being read above, so a large message
            // cannot deadlock against a full stdout pipe. stdin stays open: the session service closes
            // it at the turn's result (the CLI then finishes the turn, delivers its prompt suggestion
            // and exits) — or keeps it open while background tasks run, for the next prompt.
            var input = new StdinInput(process.StandardInput);
            await process.StandardInput.WriteAsync(StreamJsonInput.BuildUserMessage(request.Prompt, request.ImagePaths)).ConfigureAwait(false);
            await process.StandardInput.FlushAsync().ConfigureAwait(false);
            if (request.InputOpened != null)
            {
                try { request.InputOpened(input); } catch { /* listener errors are not ours */ }
            }
            else
            {
                input.Close(); // nobody can close it later — EOF right away, as before
            }

            var cancelled = false;
            using (ct.Register(() =>
            {
                cancelled = true;
                // Kill the whole tree, not just claude.exe: a running Bash/PowerShell command (and
                // whatever it launched) would otherwise survive the stop as an orphan. Off the calling
                // thread — Cancel() comes from the UI thread and taskkill takes a moment.
                _ = Task.Run(() =>
                {
                    try
                    {
                        if (!process.HasExited)
                            ProcessTree.KillTree(pid);
                    }
                    catch
                    {
                        // process already gone / disposed
                    }
                });
            }))
            {
                var exitCode = await exited.Task.ConfigureAwait(false);
                input.Close(); // the process is gone — later sends must fail, not throw
                // Drain async output handlers.
                try { process.WaitForExit(); } catch { }

                return new ClaudeTurnExit
                {
                    ExitCode = exitCode,
                    WasCancelled = cancelled,
                    StdErrTail = stderrTail.ToString(),
                };
            }
        }

        /// <summary>
        /// Hands one output line over without letting an exception out: it would surface on the output callback's
        /// thread, where nothing catches it and .NET Framework ends the process — Visual Studio. The line is lost,
        /// the next ones still arrive. The problem goes to the trace output and, via <paramref name="report"/>,
        /// into the stderr tail, so a turn that fails afterwards names it.
        /// </summary>
        internal static void Deliver(Action<string> sink, string line, Action<string>? report)
        {
            try
            {
                sink(line);
            }
            catch (Exception ex)
            {
                try
                {
                    System.Diagnostics.Trace.TraceError("Code Astrogator: processing a line of CLI output failed: " + ex);
                    report?.Invoke("[Code Astrogator] processing a line of CLI output failed: "
                        + ex.GetType().Name + ": " + ex.Message);
                }
                catch
                {
                    // a broken trace listener must not undo the point of this method
                }
            }
        }

        internal static string BuildArguments(ClaudeTurnRequest request)
        {
            var args = new List<string>
            {
                "-p", // prompt arrives via stdin
                "--input-format", "stream-json",
                "--output-format", "stream-json",
                "--verbose",
                "--include-partial-messages",
            };

            if (!string.IsNullOrEmpty(request.SessionId))
            {
                args.Add("--resume");
                args.Add(Quote(request.SessionId!));
            }

            if (!string.IsNullOrEmpty(request.Model))
            {
                args.Add("--model");
                args.Add(Quote(request.Model!));
            }

            if (!string.IsNullOrEmpty(request.Effort))
            {
                args.Add("--effort");
                args.Add(request.Effort!);
            }

            if (!string.IsNullOrEmpty(request.PermissionMode) && request.PermissionMode != "default")
            {
                args.Add("--permission-mode");
                args.Add(request.PermissionMode!);
            }

            foreach (var extra in request.ExtraArgs)
                args.Add(extra);

            return string.Join(" ", args);
        }

        /// <summary>
        /// Quotes an argument for the Windows command line (CommandLineToArgvW rules:
        /// backslashes before a quote must be doubled, embedded quotes escaped).
        /// </summary>
        internal static string Quote(string value)
        {
            if (value.Length > 0 && value.IndexOfAny(new[] { ' ', '\t', '"', '\n', '\r' }) < 0)
                return value;

            var sb = new StringBuilder("\"");
            int backslashes = 0;
            foreach (var c in value)
            {
                if (c == '\\')
                {
                    backslashes++;
                    continue;
                }
                if (c == '"')
                {
                    sb.Append('\\', backslashes * 2 + 1);
                    backslashes = 0;
                    sb.Append('"');
                    continue;
                }
                sb.Append('\\', backslashes);
                backslashes = 0;
                sb.Append(c);
            }
            sb.Append('\\', backslashes * 2);
            sb.Append('"');
            return sb.ToString();
        }

        /// <summary>The process's stdin as <see cref="IClaudeTurnInput"/>.</summary>
        private sealed class StdinInput : IClaudeTurnInput
        {
            private readonly object _lock = new object();
            private readonly System.IO.StreamWriter _stdin;
            private bool _closed;

            public StdinInput(System.IO.StreamWriter stdin) => _stdin = stdin;

            public bool TrySend(string line)
            {
                lock (_lock)
                {
                    if (_closed)
                        return false;
                    try
                    {
                        _stdin.Write(line);
                        _stdin.Flush();
                        return true;
                    }
                    catch
                    {
                        _closed = true; // broken pipe — the process is exiting
                        return false;
                    }
                }
            }

            public void Close()
            {
                lock (_lock)
                {
                    if (_closed)
                        return;
                    _closed = true;
                    try { _stdin.Close(); } catch { /* already gone */ }
                }
            }
        }

        /// <summary>Keeps the last N lines of stderr for diagnostics.</summary>
        private sealed class ConcurrentTail
        {
            private readonly object _lock = new object();
            private readonly Queue<string> _lines = new Queue<string>();
            private readonly int _max;

            public ConcurrentTail(int max) => _max = max;

            public void Add(string line)
            {
                lock (_lock)
                {
                    _lines.Enqueue(line);
                    while (_lines.Count > _max)
                        _lines.Dequeue();
                }
            }

            public override string ToString()
            {
                lock (_lock)
                    return string.Join("\n", _lines);
            }
        }
    }
}
