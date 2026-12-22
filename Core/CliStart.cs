using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace CodeAstrogator.Core
{
    /// <summary>
    /// How to start the CLI with an argument line quoted by <see cref="ClaudeCliProcessHost.Quote"/>. An npm
    /// installation is a <c>claude.cmd</c>: Windows runs it through <c>cmd.exe</c>, which reads the line by its own rules
    /// first — a <c>&amp;</c> in an argument (a URL, a chat title) started a second command, and <c>%PATH%</c> was replaced.
    /// </summary>
    internal static class CliStart
    {
        public static void Apply(ProcessStartInfo psi, string exe, string arguments)
        {
            if (!IsBatch(exe))
            {
                psi.FileName = exe;
                psi.Arguments = arguments;
                return;
            }
            psi.FileName = Shell;
            psi.Arguments = ShellArguments(exe, arguments);
        }

        /// <summary>The same as one command line (for <c>CreateProcess</c>).</summary>
        public static string CommandLine(string exe, string arguments) =>
            IsBatch(exe) ? "\"" + Shell + "\" " + ShellArguments(exe, arguments) : ClaudeCliProcessHost.Quote(exe) + " " + arguments;

        private static string Shell => Environment.GetEnvironmentVariable("ComSpec") is { Length: > 0 } shell
            ? shell
            : Path.Combine(Environment.SystemDirectory, "cmd.exe");

        internal static bool IsBatch(string exe) =>
            exe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || exe.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);

        // Every special character gets a caret, quotes included, so cmd never sees a quoted part. Twice, because the
        // line is read twice: by our cmd, and again where the script passes on %*. /v:off: no !x! expansion.
        private static string ShellArguments(string exe, string arguments) =>
            "/d /v:off /s /c \"\"" + exe + "\" " + Escape(Escape(Regex.Replace(arguments, @"[\r\n]+", " "))) + "\"";

        private static string Escape(string text) => Regex.Replace(text, "[()%!^\"<>&|]", "^$0");
    }
}
