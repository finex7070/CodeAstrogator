using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace CodeAstrogator.Core
{
    /// <summary>
    /// Spots auto-approve patterns that approve far more than they look like: <c>bash -c *</c> or <c>python *</c>
    /// lets any code run without asking. Only for a warning where patterns are created — it knows the common shells
    /// and interpreters, not every program that can start another one (<c>git</c>, <c>npm</c> and <c>find</c> can),
    /// and never decides about a command (that is <see cref="ShellCommandSplitter.IsCommandCovered"/>).
    /// </summary>
    internal static class AutoApproveRisk
    {
        private enum Kind { Shell, Cmd, PowerShell, Python, Script, Wrapper, Evaluator }

        private static readonly Dictionary<string, Kind> Runners = new Dictionary<string, Kind>(StringComparer.OrdinalIgnoreCase)
        {
            ["bash"] = Kind.Shell, ["sh"] = Kind.Shell, ["zsh"] = Kind.Shell, ["dash"] = Kind.Shell,
            ["ksh"] = Kind.Shell, ["fish"] = Kind.Shell,
            ["cmd"] = Kind.Cmd,
            ["powershell"] = Kind.PowerShell, ["pwsh"] = Kind.PowerShell,
            ["python"] = Kind.Python, ["pythonw"] = Kind.Python, ["py"] = Kind.Python, ["pypy"] = Kind.Python,
            ["node"] = Kind.Script, ["nodejs"] = Kind.Script, ["deno"] = Kind.Script, ["bun"] = Kind.Script,
            ["perl"] = Kind.Script, ["ruby"] = Kind.Script, ["php"] = Kind.Script, ["lua"] = Kind.Script,
            ["rscript"] = Kind.Script,
            // start the program named by their arguments
            ["env"] = Kind.Wrapper, ["sudo"] = Kind.Wrapper, ["xargs"] = Kind.Wrapper, ["nohup"] = Kind.Wrapper,
            ["time"] = Kind.Wrapper, ["timeout"] = Kind.Wrapper, ["nice"] = Kind.Wrapper, ["exec"] = Kind.Wrapper,
            ["command"] = Kind.Wrapper, ["wsl"] = Kind.Wrapper, ["npx"] = Kind.Wrapper, ["bunx"] = Kind.Wrapper,
            ["uvx"] = Kind.Wrapper, ["start"] = Kind.Wrapper, ["start-process"] = Kind.Wrapper, ["saps"] = Kind.Wrapper,
            // their argument is code
            ["eval"] = Kind.Evaluator, ["iex"] = Kind.Evaluator, ["invoke-expression"] = Kind.Evaluator,
        };

        /// <summary>PowerShell parameters followed by a value (matched by prefix, as PowerShell does).</summary>
        private static readonly string[] PowerShellValueOptions =
            { "-executionpolicy", "-ep", "-windowstyle", "-outputformat", "-inputformat", "-version", "-configurationname",
              "-workingdirectory", "-wd", "-settingsfile", "-psconsolefile" };

        private static readonly Regex TokenRx = new Regex("(?:\"[^\"]*\"|'[^']*'|[^\\s\"'])+|[\"']\\S*");
        private static readonly Regex VersionRx = new Regex(@"[\d.]+$");

        /// <summary>One sentence for the user, or null when the pattern looks specific enough.</summary>
        public static string? Warn(string? pattern)
        {
            var p = (pattern ?? "").Trim();
            if (p.IndexOf('*') < 0 || p.StartsWith("mcp__", StringComparison.OrdinalIgnoreCase))
                return null; // approves exactly this command / only tools of an MCP server
            return Check(p);
        }

        private static string? Check(string pattern)
        {
            var star = pattern.IndexOf('*');
            if (star < 0)
                return null;
            var fixedPart = pattern.Substring(0, star);
            var openEnd = fixedPart.Length == 0 || char.IsWhiteSpace(fixedPart[fixedPart.Length - 1]);
            var tokens = TokenRx.Matches(fixedPart).Cast<Match>().Select(m => m.Value).ToList();
            if (tokens.Count > 0 && tokens[0] == "&")
                tokens.RemoveAt(0); // PowerShell's call operator
            if (tokens.Count == 0)
                return "Approves every command without asking.";

            var path = tokens[0].Trim('"', '\'');
            var name = Regex.Replace(path.Substring(path.LastIndexOfAny(new[] { '/', '\\' }) + 1),
                @"\.(exe|cmd|bat)$", "", RegexOptions.IgnoreCase);
            if (tokens.Count == 1 && !openEnd) // the * is part of the program's name
            {
                if (name.Length == 0)
                    return "Approves every program in this folder, with any arguments.";
                var hit = Runners.Keys.FirstOrDefault(r => r.StartsWith(name, StringComparison.OrdinalIgnoreCase))
                    ?? (Runners.ContainsKey(VersionRx.Replace(name, "")) ? name : null);
                return hit == null ? null : AnyCode(hit);
            }

            if (!Runners.TryGetValue(name, out var kind) && !Runners.TryGetValue(VersionRx.Replace(name, ""), out kind))
                return null;
            if (kind == Kind.Evaluator)
                return AnyCode(name);

            // The complete words between the program and the *, then what is left of the word the * is in.
            var last = openEnd ? tokens.Count : tokens.Count - 1;
            for (var i = 1; i < last; i++)
            {
                var token = tokens[i].Trim('"', '\'');
                if (IsCodeOption(kind, name, token))
                    return AnyCode(name);
                if (IsOption(kind, token))
                {
                    if (kind == Kind.PowerShell && TakesValue(token))
                        i++;
                    continue;
                }
                if (kind == Kind.Wrapper)
                {
                    if (name.Equals("env", StringComparison.OrdinalIgnoreCase) && token.IndexOf('=') > 0
                        || name.Equals("timeout", StringComparison.OrdinalIgnoreCase) && char.IsDigit(token[0]))
                        continue;
                    // what it starts decides
                    return Check(string.Join(" ", tokens.Skip(i)) + (openEnd ? " " : "") + pattern.Substring(star));
                }
                // Windows PowerShell takes the first plain word as code; everything else runs that script file
                return name.Equals("powershell", StringComparison.OrdinalIgnoreCase)
                        && !IsFileOption(tokens[i - 1]) ? AnyCode(name) : null;
            }
            if (openEnd)
                return AnyCode(name); // the * can be "-c <anything>"
            var begun = tokens[tokens.Count - 1].Trim('"', '\'');
            if (begun.Length == 0 || IsOption(kind, begun))
                return AnyCode(name);
            if (kind == Kind.Wrapper)
                return Check(begun + pattern.Substring(star));
            return null; // e.g. python scripts/*
        }

        private static string AnyCode(string program) =>
            "Approves any code: \"" + program + "\" runs whatever takes the place of the *.";

        private static bool IsOption(Kind kind, string token) =>
            token.StartsWith("-", StringComparison.Ordinal)
            || kind == Kind.Cmd && token.StartsWith("/", StringComparison.Ordinal);

        private static bool IsCodeOption(Kind kind, string name, string token)
        {
            switch (kind)
            {
                case Kind.Shell:
                case Kind.Python:
                    return Regex.IsMatch(token, "^-[A-Za-z]*c$");
                case Kind.Cmd:
                    return Regex.IsMatch(token, "^//?[ckr]$", RegexOptions.IgnoreCase);
                case Kind.PowerShell:
                    // -c(ommand), -e(ncodedcommand), -ec, -cwa — but not -ep / -ex(ecutionpolicy) / -config…
                    return Regex.IsMatch(token, "^-(c|co|com|comm|comma|comman|command|commandwithargs|cwa|e|ec|en[a-z]*)$",
                        RegexOptions.IgnoreCase);
                case Kind.Script:
                    return Regex.IsMatch(token, "^(-[a-zA-Z0-9]*[eE]|-p|-r|--eval|--print|--exec)$")
                        || name.Equals("deno", StringComparison.OrdinalIgnoreCase) && token == "eval";
                default:
                    return false;
            }
        }

        private static bool TakesValue(string option) =>
            option.Length > 2 && PowerShellValueOptions.Any(o => o.StartsWith(option, StringComparison.OrdinalIgnoreCase));

        private static bool IsFileOption(string option) =>
            option.Length > 1 && "-file".StartsWith(option.Trim('"', '\''), StringComparison.OrdinalIgnoreCase);
    }
}
