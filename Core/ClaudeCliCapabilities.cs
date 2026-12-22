using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace CodeAstrogator.Core
{
    /// <summary>
    /// What the installed CLI actually supports, read from <c>claude --help</c> once per executable
    /// and cached for the process (only when the read was conclusive). Exists for one reason: the value that means "ask the user about
    /// every tool" was renamed, and getting it wrong is silent.
    /// <para>
    /// CLI ≤ 2.1.178 offered <c>default | acceptEdits | plan | bypassPermissions</c> (plus the then
    /// unused <c>auto</c>/<c>dontAsk</c>); 2.1.263 offers
    /// <c>acceptEdits | auto | bypassPermissions | manual | dontAsk | plan</c> — <c>default</c> is
    /// gone, "ask" is now <c>manual</c>, and <b>omitting</b> the flag resolves to <c>auto</c>, which
    /// lets the MODEL decide whether to consult <c>--permission-prompt-tool</c> at all (measured
    /// 2026-09-10: Opus 5 self-approves ordinary edits and never calls the hook, Haiku calls it).
    /// So neither an explicit legacy value nor omission works everywhere — we have to ask the binary.
    /// </para>
    /// </summary>
    public static class ClaudeCliCapabilities
    {
        /// <summary>Per-executable cache (the user can repoint the path in the settings), guarded by itself. Holds
        /// conclusive probes and the one that is running, so concurrent callers share it; an inconclusive probe
        /// takes itself out.</summary>
        private static readonly Dictionary<string, Probe> Cache = new Dictionary<string, Probe>(StringComparer.OrdinalIgnoreCase);

        private sealed class Probe
        {
            public Task<CliCapabilities> Result = Task.FromResult(CliCapabilities.Unknown);
        }

        /// <summary>The last conclusive result per executable, for the lifetime of the process (survives
        /// <see cref="Invalidate"/>): what a later, failed probe falls back to.</summary>
        private static readonly ConcurrentDictionary<string, CliCapabilities> LastGood =
            new ConcurrentDictionary<string, CliCapabilities>(StringComparer.OrdinalIgnoreCase);

        /// <summary>How long one <c>--help</c> run may take.</summary>
        private const int ProbeTimeoutMs = 20_000;

        /// <summary>Pause before the second attempt.</summary>
        internal const int RetryDelayMs = 300;

        /// <summary>
        /// Reads the capabilities of <paramref name="exePath"/>; cached once the <c>--permission-mode</c> values
        /// could be read. Never throws. A probe that did not get them (CLI not startable, timeout, cut-off output) is
        /// repeated once and never cached — the next call probes again; meanwhile the result is the last good one
        /// (<see cref="CliCapabilities.IsFallback"/>) or, without one, <see cref="CliCapabilities.Known"/> = false.
        /// Then "ask about everything" cannot be passed to the CLI, and omitting the flag means <c>auto</c> on
        /// 2.1.2xx+: the caller has to tell the user. Cancelling <paramref name="ct"/> only ends this caller's wait.
        /// </summary>
        public static Task<CliCapabilities> GetAsync(string exePath, CancellationToken ct = default) =>
            GetAsync(exePath, RunHelpAsync, ct);

        /// <summary>As above with the <c>--help</c> run replaced (tests).</summary>
        internal static async Task<CliCapabilities> GetAsync(string exePath, Func<string, Task<string?>> runHelp, CancellationToken ct)
        {
            if (string.IsNullOrEmpty(exePath))
                return CliCapabilities.Unknown;
            Task<CliCapabilities> probe;
            lock (Cache)
            {
                if (!Cache.TryGetValue(exePath, out var entry))
                {
                    Cache[exePath] = entry = new Probe();
                    // Task.Run: a caller may be on the UI thread, starting a process does not belong there
                    entry.Result = Task.Run(() => ProbeAsync(exePath, runHelp, entry));
                }
                probe = entry.Result;
            }
#pragma warning disable VSTHRD003 // the shared probe runs on the thread pool and never needs the UI thread
            if (!ct.CanBeCanceled || probe.IsCompleted)
                return await probe.ConfigureAwait(false);

            var cancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (ct.Register(() => cancelled.TrySetResult(true)))
            {
                if (await Task.WhenAny(probe, cancelled.Task).ConfigureAwait(false) == probe)
                    return await probe.ConfigureAwait(false);
            }
#pragma warning restore VSTHRD003
            return Fallback(exePath, CliCapabilities.Unknown);
        }

        /// <summary>Drops the cache (used when the configured executable path changes).</summary>
        public static void Invalidate()
        {
            lock (Cache)
                Cache.Clear();
        }

        /// <summary>Pins the capabilities of <paramref name="exePath"/> without probing (tests only).</summary>
        internal static void SetForTesting(string exePath, CliCapabilities capabilities)
        {
            lock (Cache)
                Cache[exePath] = new Probe { Result = Task.FromResult(capabilities) };
        }

        private static async Task<CliCapabilities> ProbeAsync(string exePath, Func<string, Task<string?>> runHelp, Probe entry)
        {
            var result = CliCapabilities.Unknown;
            for (var attempt = 0; attempt < 2; attempt++)
            {
                if (attempt > 0)
                    await Task.Delay(RetryDelayMs).ConfigureAwait(false);
                string? help;
                try { help = await runHelp(exePath).ConfigureAwait(false); }
                catch { help = null; }
                if (string.IsNullOrWhiteSpace(help))
                    continue;
                result = ParseHelp(help!);
                if (result.Known)
                {
                    LastGood[exePath] = result;
                    return result;
                }
            }
            lock (Cache)
            {
                // only this probe's own entry — not one that replaced it after Invalidate
                if (Cache.TryGetValue(exePath, out var current) && current == entry)
                    Cache.Remove(exePath);
            }
            return Fallback(exePath, result);
        }

        private static CliCapabilities Fallback(string exePath, CliCapabilities otherwise) =>
            LastGood.TryGetValue(exePath, out var good) ? good.AsFallback() : otherwise;

        /// <summary>Extracts the <c>--permission-mode</c> choice list from a <c>--help</c> dump.
        /// Internal for testing. When the list cannot be found, <see cref="CliCapabilities.Known"/> is false (the
        /// flags that were listed are still reported).</summary>
        internal static CliCapabilities ParseHelp(string help)
        {
            // The help text wraps the choices over several lines, e.g.
            //   --permission-mode <mode>   Permission mode to use for the session
            //                              (choices: "acceptEdits", "auto",
            //                              "bypassPermissions", "manual", …)
            // --prompt-suggestions (2.1.28x): an unknown flag would fail the whole turn, so only pass
            // it when this binary lists it.
            var promptSuggestions = help.IndexOf("--prompt-suggestions", StringComparison.Ordinal) >= 0;
            // --replay-user-messages: acknowledges each stdin message when the CLI takes it up — marks
            // where a prompt written into a live process really starts (see ClaudeSessionService).
            var replayUserMessages = help.IndexOf("--replay-user-messages", StringComparison.Ordinal) >= 0;
            // --bg (2.1.29x): background sessions hosted by the CLI's daemon — Remote Control without a
            // console window (see ClaudeBackgroundSessions).
            var backgroundSessions = Regex.IsMatch(help, @"--bg\b");
            // --no-session-persistence: the status probes (/usage every minute, /model) would otherwise
            // each leave a session file in ~/.claude/projects (thousands a week).
            var noSessionPersistence = help.IndexOf("--no-session-persistence", StringComparison.Ordinal) >= 0;

            var modes = ParsePermissionModes(help);
            return new CliCapabilities
            {
                ProbeSucceeded = !string.IsNullOrWhiteSpace(help),
                Known = modes.Count > 0,
                SupportsManualPermissionMode = modes.Contains("manual"),
                SupportsDefaultPermissionMode = modes.Contains("default"),
                SupportsPromptSuggestions = promptSuggestions,
                SupportsReplayUserMessages = replayUserMessages,
                SupportsBackgroundSessions = backgroundSessions,
                SupportsNoSessionPersistence = noSessionPersistence,
            };
        }

        /// <summary>The values listed for <c>--permission-mode</c>; empty when the list is missing or cut off (half a
        /// list could lack <c>manual</c> and pass for an old CLI).</summary>
        private static HashSet<string> ParsePermissionModes(string help)
        {
            var modes = new HashSet<string>(StringComparer.Ordinal);
            var start = help.IndexOf("--permission-mode", StringComparison.Ordinal);
            var choices = start < 0 ? -1 : help.IndexOf("choices:", start, StringComparison.Ordinal);
            var end = choices < 0 ? -1 : help.IndexOf(')', choices);
            if (end < 0)
                return modes;
            foreach (Match m in Regex.Matches(help.Substring(choices, end - choices), "\"([A-Za-z-]+)\""))
                modes.Add(m.Groups[1].Value);
            return modes;
        }

        /// <summary>Runs <c>claude --help</c> with no console window and returns stdout (null on
        /// failure/timeout). Same hidden-process shape as <see cref="ClaudeUsageClient"/>, so this
        /// cannot flash a console window either.</summary>
        private static async Task<string?> RunHelpAsync(string exePath)
        {
            try
            {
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
                CliStart.Apply(psi, exePath, "--help");

                using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
                var stdout = new StringBuilder();
                var exited = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
                process.Exited += (_, __) =>
                {
                    try { exited.TrySetResult(process.ExitCode); }
                    catch { exited.TrySetResult(-1); }
                };
                var drained = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                process.OutputDataReceived += (_, e) =>
                {
                    if (e.Data == null)
                        drained.TrySetResult(true);
                    else
                        lock (stdout) stdout.AppendLine(e.Data);
                };
                process.ErrorDataReceived += (_, __) => { /* --help writes to stdout; ignore */ };

                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                try { process.StandardInput.Close(); } catch { }

                if (await Task.WhenAny(exited.Task, Task.Delay(ProbeTimeoutMs)).ConfigureAwait(false) != exited.Task)
                {
                    // the tree: behind an npm claude.cmd the CLI itself is a child
                    try { ProcessTree.KillTree(process.Id); }
                    catch { /* already gone */ }
                    return null;
                }
                // The rest of the output — bounded: a child holding the pipe open must not block every turn.
                await Task.WhenAny(drained.Task, Task.Delay(2000)).ConfigureAwait(false);
                if (await exited.Task.ConfigureAwait(false) != 0)
                    return null; // crashed half-way: not an answer to rely on
                lock (stdout) return stdout.ToString();
            }
            catch (Exception)
            {
                return null; // not launchable / no permission → treat as unknown
            }
        }
    }

    /// <summary>Capabilities of one <c>claude</c> executable (see <see cref="ClaudeCliCapabilities"/>).</summary>
    public sealed class CliCapabilities
    {
        /// <summary>Nothing could be read (probe failed).</summary>
        public static readonly CliCapabilities Unknown = new CliCapabilities();

        /// <summary>True when the <c>--permission-mode</c> values were read, so <see cref="AskPermissionModeArg"/> is
        /// reliable — null then really means an old CLI where omitting the flag asks. False = not known: null
        /// may just as well run a new CLI in <c>auto</c>, where it need not ask — worth telling the user.</summary>
        public bool Known { get; set; }

        /// <summary><c>--help</c> ran and printed something. With <see cref="Known"/> = false: its text has no
        /// (complete) list of permission modes — cut off, or the format changed.</summary>
        public bool ProbeSucceeded { get; set; }

        /// <summary>The probe failed just now; these are the values of the last good one for this executable.</summary>
        public bool IsFallback { get; private set; }

        internal CliCapabilities AsFallback()
        {
            var copy = (CliCapabilities)MemberwiseClone();
            copy.IsFallback = true;
            return copy;
        }

        /// <summary>CLI accepts <c>--permission-mode manual</c> (2.1.2xx+): the only value that
        /// reliably routes every edit through <c>--permission-prompt-tool</c>.</summary>
        public bool SupportsManualPermissionMode { get; set; }

        /// <summary>CLI still accepts the legacy <c>--permission-mode default</c> (≤ 2.1.1xx).</summary>
        public bool SupportsDefaultPermissionMode { get; set; }

        /// <summary>CLI accepts <c>--prompt-suggestions</c> (emits <c>prompt_suggestion</c> after each
        /// turn in stream-json mode).</summary>
        public bool SupportsPromptSuggestions { get; set; }

        /// <summary>CLI accepts <c>--replay-user-messages</c> (re-emits each stdin user message as a
        /// <c>user</c> event with <c>isReplay: true</c> when it takes it up).</summary>
        public bool SupportsReplayUserMessages { get; set; }

        /// <summary>CLI accepts <c>--bg</c> (background sessions: <c>agents --json</c>, <c>logs</c>,
        /// <c>stop</c>, <c>rm</c>, <c>attach</c>).</summary>
        public bool SupportsBackgroundSessions { get; set; }

        /// <summary>CLI accepts <c>--no-session-persistence</c> (a <c>-p</c> run leaves no session file).</summary>
        public bool SupportsNoSessionPersistence { get; set; }

        /// <summary>The value to pass for "ask the user about everything", or null to omit the flag
        /// (legacy CLIs, where omission still means exactly that — check <see cref="Known"/>).</summary>
        public string? AskPermissionModeArg => SupportsManualPermissionMode ? "manual" : null;
    }
}
