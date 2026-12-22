using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CodeAstrogator.Core
{
    /// <summary>
    /// Splits a shell command line into its top-level sub-commands so each can be suggested
    /// as a separate auto-approve pattern. Splits on <c>&amp;&amp;</c>, <c>||</c>, <c>;</c> and a
    /// whitespace-surrounded bare <c>&amp;</c> (sequential). Pipes (<c>|</c>) are NOT split — they
    /// belong to one pipeline. Operators inside single/double quotes are ignored, and a bare
    /// <c>&amp;</c> without surrounding whitespace (e.g. the <c>2&gt;&amp;1</c> redirect) is kept.
    /// Heuristic — the result only pre-fills an editable popover.
    /// </summary>
    public static class ShellCommandSplitter
    {
        public static List<string> Split(string command)
        {
            var parts = new List<string>();
            if (string.IsNullOrWhiteSpace(command))
                return parts;

            var buf = new StringBuilder();
            char quote = '\0';

            void Flush()
            {
                var s = buf.ToString().Trim();
                if (s.Length > 0) parts.Add(s);
                buf.Clear();
            }

            for (int i = 0; i < command.Length; i++)
            {
                char c = command[i];
                if (quote != '\0')
                {
                    buf.Append(c);
                    if (c == quote) quote = '\0';
                    continue;
                }
                if (c == '"' || c == '\'')
                {
                    quote = c;
                    buf.Append(c);
                    continue;
                }
                // && or ||  → split, skip the second operator char
                if ((c == '&' || c == '|') && i + 1 < command.Length && command[i + 1] == c)
                {
                    Flush();
                    i++;
                    continue;
                }
                if (c == ';')
                {
                    Flush();
                    continue;
                }
                // bare & as a sequential separator: only when whitespace-surrounded (so 2>&1 stays)
                if (c == '&'
                    && i > 0 && char.IsWhiteSpace(command[i - 1])
                    && i + 1 < command.Length && char.IsWhiteSpace(command[i + 1]))
                {
                    Flush();
                    continue;
                }
                buf.Append(c);
            }
            Flush();
            return parts;
        }

        // ── Auto-approve pattern extraction ──────────────────────────────────────
        // $x = …  (PowerShell)
        private static readonly Regex PsAssignmentRx =
            new Regex(@"^\$(\w+)\s*\+?=(?!=)\s*(.*)$", RegexOptions.Compiled | RegexOptions.Singleline);
        // VAR=…  (bash; also matches the env prefix form "VAR=… command")
        private static readonly Regex BashAssignmentRx =
            new Regex(@"^([A-Za-z_]\w*)\+?=(?!=)(.*)$", RegexOptions.Compiled | RegexOptions.Singleline);
        // $x  /  $env:X  /  $x.Length — only prints the value (PowerShell; bash would RUN it)
        private static readonly Regex PsBareVariableRx =
            new Regex(@"^\$(\w+:)?\w+(\.\w+)*$", RegexOptions.Compiled);

        // the plain literals an assignment may hold without anything to approve
        private static readonly Regex BashWordRx = new Regex(@"^[\w./:@%+,=-]*$", RegexOptions.Compiled);
        private static readonly Regex BashSingleQuotedRx = new Regex(@"^'([^']*)'$", RegexOptions.Compiled);
        private static readonly Regex BashDoubleQuotedRx =
            new Regex(@"^""((?:[^""\\]|\\.)*)""$", RegexOptions.Compiled | RegexOptions.Singleline);
        private static readonly Regex PsSingleQuotedRx = new Regex(@"^'((?:[^']|'')*)'$", RegexOptions.Compiled);
        private static readonly Regex PsDoubleQuotedRx = new Regex(@"^""([^""`$]*)""$", RegexOptions.Compiled);
        // Values only: variables, numbers, strings and here-strings, joined by operators. Spelled out rather than
        // "starts with $ or a quote": "$a = $b = cmd" and "$a = 7z x file" run something.
        private const string PsValue =
            @"(?:\$(?:\w+:)?\w+(?:\.\w+)*|-?\d+(?:\.\d+)?(?![\w.])|'(?:[^']|'')*'|""(?:[^""`]|`.|"""")*"""
            + @"|@'[ \t]*\r?\n.*?\n'@|@""[ \t]*\r?\n.*?\n""@)";
        private static readonly Regex PsExpressionRx = new Regex(
            "^" + PsValue + @"(?:\s*(?:[+,*/]|-[a-z]+)\s*" + PsValue + ")*$",
            RegexOptions.Compiled | RegexOptions.Singleline | RegexOptions.IgnoreCase);
        // starts like a command: name, path, call/dot operator
        private static readonly Regex PsCommandStartRx = new Regex(@"^[\w&./\\]", RegexOptions.Compiled);

        /// <summary>Stands for a variable value that is not known: only a wildcard in a pattern matches it.</summary>
        private const string UnknownValue = "\uFFFF";

        /// <summary>
        /// Extracts the meaningful sub-commands from a (possibly multi-line, multi-statement)
        /// command line as <b>suggestions</b> for the "Always" popover. Splits on newlines, <c>;</c>,
        /// <c>&amp;&amp;</c>, <c>||</c>, a whitespace-surrounded bare <c>&amp;</c> and pipeline
        /// stages (<c>|</c>); respects single/double quotes and here-strings (<c>@'…'@</c> /
        /// <c>@"…"@</c>). Assignments of a plain value (<c>$x = 'a'</c>, <c>x=1</c>), bare variable
        /// references (<c>$x</c>) and comments are dropped so only real commands remain; an assignment that
        /// runs something yields that command. Lenient on purpose — whether a command may run without
        /// asking is decided by <see cref="IsCommandCovered"/> alone, with a strict reading of its own.
        /// </summary>
        public static List<string> ExtractCommands(string command)
        {
            var result = new List<string>();
            foreach (var seg in SplitSegments(command))
            {
                var s = seg.Trim();
                var approve = CommandToApprove(s, bash: true, powerShell: true, out _, out _);
                if (string.IsNullOrEmpty(approve) || (approve == s && PsAssignmentRx.IsMatch(s)))
                    continue; // nothing runs, or an expression no pattern would be useful for
                result.Add(approve!);
            }
            return result;
        }

        /// <summary>
        /// What has to be approved for one statement: the text itself, the right-hand side of a PowerShell
        /// assignment that runs a command (<c>$out = npm test</c> → <c>npm test</c>), or null when there is
        /// nothing to approve (a plain value goes into a variable, a variable is printed). Bash: an env prefix
        /// (<c>FOO=1 npm test</c>) stays part of the command, and so does an assignment to a name that may be
        /// an environment variable (<c>PATH=…</c>, any upper-case name) — it changes what later commands do.
        /// </summary>
        private static string? CommandToApprove(string s, bool bash, bool powerShell, out string? variable, out string value)
        {
            variable = null;
            value = UnknownValue;
            if (s.Length == 0)
                return null;

            if (powerShell)
            {
                if (PsBareVariableRx.IsMatch(s))
                    return null;
                var m = PsAssignmentRx.Match(s);
                if (m.Success)
                {
                    var rhs = m.Groups[2].Value;
                    if (rhs.Length == 0)
                        return s;
                    variable = m.Groups[1].Value;
                    var quoted = PsSingleQuotedRx.Match(rhs);
                    var expandable = PsDoubleQuotedRx.Match(rhs);
                    if (quoted.Success)
                        value = quoted.Groups[1].Value.Replace("''", "'");
                    else if (expandable.Success)
                        value = expandable.Groups[1].Value;
                    return PsExpressionRx.IsMatch(rhs) ? null
                        : PsCommandStartRx.IsMatch(rhs) ? rhs
                        : s; // [int]"5", $b = …, … — not taken apart
                }
            }
            if (bash)
            {
                var m = BashAssignmentRx.Match(s);
                if (m.Success && IsShellLocalName(m.Groups[1].Value))
                {
                    var rhs = m.Groups[2].Value;
                    var quoted = BashSingleQuotedRx.Match(rhs);
                    var expandable = BashDoubleQuotedRx.Match(rhs);
                    if (BashWordRx.IsMatch(rhs))
                        value = rhs;
                    else if (quoted.Success)
                        value = quoted.Groups[1].Value;
                    else if (expandable.Success)
                        value = rhs.IndexOfAny(new[] { '$', '\\', '`' }) < 0 ? expandable.Groups[1].Value : UnknownValue;
                    else
                        return s; // "x=1 command", "x=$y", … — not a plain value
                    variable = m.Groups[1].Value;
                    return null;
                }
            }
            return s;
        }

        /// <summary>A bash name that only the script itself reads. Assigning to an already exported variable
        /// changes it for every command after it; those are upper-case by convention, plus a few known
        /// lower-case ones.</summary>
        private static bool IsShellLocalName(string name) =>
            !name.Any(c => c >= 'A' && c <= 'Z')
            && !name.StartsWith("npm_", StringComparison.Ordinal)
            && !name.EndsWith("_proxy", StringComparison.Ordinal);

        /// <summary>Turns a command into a reusable glob pattern by replacing each quoted argument
        /// (<b>including the surrounding quotes</b>) with a bare <c>*</c> — e.g.
        /// <c>Out-File -FilePath "x.txt"</c> → <c>Out-File -FilePath *</c>. Dropping the quotes makes
        /// the pattern quote-agnostic: it then matches the same command whether the next invocation
        /// uses double quotes, single quotes or no quotes at all (the literal quote chars used to have
        /// to match exactly, which is why <c>*</c> often appeared not to work). Runs of resulting
        /// wildcards are collapsed so <c>* *</c> can't bloat. Matching is always per sub-command, so
        /// a wildcard can never span a real command separator.</summary>
        public static string Wildcardize(string command)
        {
            if (string.IsNullOrEmpty(command)) return command;
            var s = Regex.Replace(command, "\"[^\"]*\"", "*");
            s = Regex.Replace(s, "'[^']*'", "*");
            s = Regex.Replace(s, @"\*(\s+\*)+", "*"); // collapse "* *" → "*"
            return s;
        }

        /// <summary>Glob match over the <b>whole</b> string: <c>*</c> = any run (incl. none),
        /// everything else literal, case-insensitive, newlines included. The single source of truth
        /// for auto-approve pattern matching (host + tests).</summary>
        public static bool MatchesGlob(string value, string pattern)
        {
            if (value == null || pattern == null) return false;
            try
            {
                var rx = "^" + Regex.Escape(pattern).Replace("\\*", ".*") + "$";
                return Regex.IsMatch(value, rx, RegexOptions.IgnoreCase | RegexOptions.Singleline);
            }
            catch { return false; }
        }

        // ── approval check (strict, fail closed) ─────────────────────────────────

        /// <summary>
        /// True when <b>every</b> sub-command of <paramref name="command"/> is covered by at least one of
        /// <paramref name="patterns"/>, so the call may run without asking. Fail closed: the command is read
        /// exactly as the shell named by <paramref name="toolName"/> (<c>Bash</c> / <c>PowerShell</c>) reads it, and
        /// anything that is not understood with certainty — command substitution, subshells and script blocks,
        /// redirection to a file, heredocs, unbalanced quotes, … (see <see cref="StrictReader"/>) — means
        /// "not covered": the card is shown. Any other tool name (or null) = it must be safe in both shells.
        /// <para>Two things need no analysis: the pattern <c>*</c> (approve everything), and a pattern without
        /// a wildcard that is the whole command, character for character.</para>
        /// </summary>
        public static bool IsCommandCovered(string command, IEnumerable<string> patterns, string? toolName = null)
        {
            var pats = (patterns ?? Enumerable.Empty<string>())
                .Select(p => (p ?? "").Trim())
                .Where(p => p.Length > 0)
                .ToList();
            var whole = (command ?? "").Trim();
            if (pats.Count == 0 || whole.Length == 0) return false;
            if (pats.Any(p => p.Trim('*').Length == 0 || (p.IndexOf('*') < 0 && p == whole)))
                return true;

            var readings = StrictReadings(whole, toolName);
            return readings != null && readings.All(reading => reading.All(
                alternatives => alternatives.Any(text => pats.Any(p => MatchesGlob(text, p)))));
        }

        /// <summary>False when no pattern can ever approve <paramref name="command"/> (apart from <c>*</c> or its
        /// exact text), because the strict check does not understand it — offering "Always" for its parts would
        /// not stop the prompts.</summary>
        public static bool CanBeCovered(string command, string? toolName = null) =>
            StrictReadings((command ?? "").Trim(), toolName) != null;

        /// <summary>One reading per shell that has to agree, or null when a shell's reading failed. A reading lists
        /// what must be approved; each entry holds equivalent spellings of one command (one match is enough).</summary>
        private static List<List<string[]>>? StrictReadings(string command, string? toolName)
        {
            var isBash = string.Equals(toolName, "Bash", StringComparison.OrdinalIgnoreCase);
            var isPowerShell = string.Equals(toolName, "PowerShell", StringComparison.OrdinalIgnoreCase);
            var readings = new List<List<string[]>>();
            foreach (var bash in new[] { true, false })
            {
                if (bash ? isPowerShell : isBash)
                    continue;
                var reading = new StrictReader(command, bash).Read();
                if (reading == null)
                    return null;
                readings.Add(reading);
            }
            return readings;
        }

        /// <summary>
        /// Reads a command line the way one shell does, for a deliberately small part of its syntax: words, quotes,
        /// simple variables, comments, line continuations, statement/pipeline separators and redirections that
        /// write no file (<c>2&gt;&amp;1</c>, <c>&gt;/dev/null</c>, <c>2&gt;$null</c>). Everything else makes
        /// <see cref="Read"/> return null.
        /// <para>
        /// The rule for extending it: text may only be left out of the result (comments, plain assignments) or
        /// taken as quoted when the shell certainly does the same — a wrong guess hides a command. A separator
        /// too many is harmless: every part still has to be approved.
        /// </para>
        /// </summary>
        private sealed class StrictReader
        {
            private const string End = @"(?=[\s;|&]|\z)"; // the word ends here ("/dev/null", not "/dev/nullx")
            private static readonly Regex BashRedirectRx =
                new Regex(@"\G(?:(?:&>>?|>>?|<)[ \t]*/dev/null|[<>]&[0-9])" + End, RegexOptions.Compiled);
            private static readonly Regex PsRedirectRx =
                new Regex(@"\G(?:>>?[ \t]*\$null|>&[12])" + End, RegexOptions.Compiled | RegexOptions.IgnoreCase);
            // the stream number in front of it, as a word of its own: "2" of "npm test 2>&1"
            private static readonly Regex BashStreamRx = new Regex(@"(^|[ \t])[0-9]$", RegexOptions.Compiled);
            private static readonly Regex PsStreamRx = new Regex(@"(^|[ \t])[1-6*]$", RegexOptions.Compiled);
            // $x, ${x}, $1, $?, $env:X — a value, nothing that runs. A lone $ is a literal.
            private static readonly Regex BashVariableRx =
                new Regex(@"\G\$(?:\w+|\{\w+\}|[?#@*!$-]|(?=[\s""/.,:;|&]|\z))", RegexOptions.Compiled);
            private static readonly Regex PsVariableRx =
                new Regex(@"\G\$(?:(?:\w+:)?\w+|\{[\w:]+\}|[?$^]|(?=[\s""]|\z))", RegexOptions.Compiled);
            private static readonly Regex VariableUseRx = new Regex(@"\$(?:\{(\w+)\}|(\w+))", RegexOptions.Compiled);
            private static readonly Regex PsPendingAssignmentRx = new Regex(@"^\s*\$\w+\s*\+?=\s*$", RegexOptions.Compiled);
            // PowerShell takes typographic quotes as quotes
            private static readonly char[] PsTypographicQuotes =
                { '\u2018', '\u2019', '\u201A', '\u201B', '\u201C', '\u201D', '\u201E' };

            private readonly string _s;
            private readonly bool _bash;
            private readonly StringBuilder _text = new StringBuilder(); // the command as written
            private readonly StringBuilder _bare = new StringBuilder(); // … without its harmless redirections
            private readonly List<string[]> _result = new List<string[]>();
            private readonly Dictionary<string, string> _variables;
            private int _i;
            private bool _wordStart = true; // the next character starts a word (a # there starts a comment)

            public StrictReader(string command, bool bash)
            {
                // bash takes \r as an ordinary character ("\" + CRLF is NOT a continuation) — rejected in Read
                _s = bash ? command : command.Replace("\r\n", "\n");
                _bash = bash;
                _variables = new Dictionary<string, string>(bash ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
            }

            /// <summary>What has to be approved, or null when the command is not understood.</summary>
            public List<string[]>? Read()
            {
                // Control characters and Unicode blanks/line breaks (U+00A0, U+0085, U+2028, …): the shells and .NET
                // do not agree on which of them separate words.
                if (_s.Any(c => c != '\n' && c != '\t' && c != ' ' && (char.IsControl(c) || char.IsWhiteSpace(c))))
                    return null;
                if (!_bash && _s.IndexOfAny(PsTypographicQuotes) >= 0)
                    return null;

                while (_i < _s.Length)
                {
                    if (!Step())
                        return null;
                }
                if (!Flush())
                    return null;
                if (_result.Count == 0)
                    _result.Add(new[] { _s }); // only assignments/comments — nothing to go by, match it as a whole
                return _result;
            }

            private char Next => _i + 1 < _s.Length ? _s[_i + 1] : '\0';

            /// <summary>Takes <paramref name="count"/> characters over as part of the current word.</summary>
            private bool Take(int count)
            {
                _text.Append(_s, _i, count);
                _bare.Append(_s, _i, count);
                _i += count;
                _wordStart = false;
                return true;
            }

            private bool Step()
            {
                var c = _s[_i];
                switch (c)
                {
                    case ' ':
                    case '\t':
                        Take(1);
                        _wordStart = true;
                        return true;
                    case '\n':
                        // "a, b,⏎$x": PowerShell goes on reading the list — $x would not be a statement
                        if (!_bash && _text.ToString().TrimEnd().EndsWith(",", StringComparison.Ordinal))
                            return false;
                        return Separator(1);
                    case ';':
                        return Separator(1);
                    case '|':
                        return Separator(Next == '|' || (_bash && Next == '&') ? 2 : 1);
                    case '&':
                        return Ampersand();
                    case '<':
                    case '>':
                        return Redirect();
                    case '\'':
                        return SingleQuoted();
                    case '"':
                        return DoubleQuoted();
                    case '$':
                        return Variable();
                    case '#':
                        if (_wordStart)
                        {
                            var end = _s.IndexOf('\n', _i);
                            _i = end < 0 ? _s.Length : end;
                            return true;
                        }
                        return _bash && Take(1); // mid-word: a literal in bash, not always in PowerShell
                    case '\\':
                        if (!_bash)
                            return Take(1); // an ordinary character (Windows paths)
                        if (_i + 1 >= _s.Length)
                            return false;
                        return Next == '\n' ? Continuation() : Take(2);
                    case '`':
                        // bash: command substitution. PowerShell: only the line continuation " `⏎"
                        return !_bash && Next == '\n' && _wordStart && Continuation();
                    case '(':
                    case ')':
                        return false; // subshell, function, call, sub-expression, process substitution
                    case '{':
                    case '}':
                        // bash: brace expansion / group — splitting on ; still shows every command in it
                        return _bash && Take(1);
                    case '@':
                        if (_bash || (Next != '\'' && Next != '"'))
                            return Take(1);
                        return _wordStart && HereString(); // inside a word: "@" and an ordinary string
                    case '-':
                        // PowerShell's stop-parsing token: quotes mean nothing after it
                        if (!_bash && string.CompareOrdinal(_s, _i, "--%", 0, 3) == 0)
                            return false;
                        return Take(1);
                    default:
                        return Take(1);
                }
            }

            /// <summary>Backslash/backtick + line break: gone, together with the indentation of the next line
            /// when a blank precedes it.</summary>
            private bool Continuation()
            {
                _i += 2;
                while (_wordStart && _i < _s.Length && (_s[_i] == ' ' || _s[_i] == '\t'))
                    _i++;
                return true;
            }

            private bool Separator(int length)
            {
                _i += length;
                _wordStart = true;
                return Flush();
            }

            private bool Ampersand()
            {
                if (Next == '&')
                    return Separator(2);
                if (Next == '>')
                    return _bash && Redirect(); // &>/dev/null
                var before = _text.ToString();
                var atStart = before.Trim().Length == 0;
                if (_bash)
                    return !atStart && Separator(1); // background — with or without blanks around it
                // PowerShell: the call operator (& "C:\x.exe" …), also behind "$x =", else a background job
                if (atStart || PsPendingAssignmentRx.IsMatch(before))
                {
                    Take(1);
                    _wordStart = true;
                    return true;
                }
                return Separator(1);
            }

            /// <summary>Only redirections that write no file: merging streams and the null device.</summary>
            private bool Redirect()
            {
                var m = (_bash ? BashRedirectRx : PsRedirectRx).Match(_s, _i);
                if (!m.Success)
                    return false;
                _text.Append(m.Value);
                var stream = (_bash ? BashStreamRx : PsStreamRx).Match(_bare.ToString());
                if (!_bash && !_wordStart && !stream.Success)
                    return false; // PowerShell: "npm>$null" is the name of a command
                if (stream.Success && m.Value[0] != '&')
                    _bare.Length -= 1;
                while (_bare.Length > 0 && (_bare[_bare.Length - 1] == ' ' || _bare[_bare.Length - 1] == '\t'))
                    _bare.Length -= 1;
                if (!_bash)
                {
                    // PowerShell takes a redirection in front of the command for the command's name
                    var before = _bare.ToString().Trim('&', ' ', '\t');
                    if (before.Length == 0 || PsPendingAssignmentRx.IsMatch(before))
                        return false;
                }
                _i += m.Length;
                _wordStart = false;
                return true;
            }

            private bool SingleQuoted()
            {
                var end = _i;
                do
                {
                    end = _s.IndexOf('\'', end + 1);
                    if (end < 0)
                        return false;
                    // PowerShell: '' is a literal quote. (Bash: two strings side by side — the same extent.)
                }
                while (!_bash && end + 1 < _s.Length && _s[end + 1] == '\'' && ++end > 0);
                return Take(end + 1 - _i);
            }

            private bool DoubleQuoted()
            {
                for (var end = _i + 1; end < _s.Length; end++)
                {
                    var c = _s[end];
                    if (c == '"')
                    {
                        if (!_bash && end + 1 < _s.Length && _s[end + 1] == '"')
                        {
                            end++; // "" is a literal quote
                            continue;
                        }
                        return Take(end + 1 - _i);
                    }
                    if (c == '`' && _bash)
                        return false;
                    if (c == (_bash ? '\\' : '`'))
                        end++; // the next character is a literal
                    else if (c == '$' && !IsPlainVariable(ref end))
                        return false;
                }
                return false; // not closed
            }

            /// <summary><c>@'⏎…⏎'@</c> / <c>@"⏎…⏎"@</c>: starts at the end of a line, ends at the start of one.</summary>
            private bool HereString()
            {
                var quote = Next;
                var line = _i + 2;
                while (line < _s.Length && (_s[line] == ' ' || _s[line] == '\t'))
                    line++;
                if (line >= _s.Length || _s[line] != '\n')
                    return false;
                var close = _s.IndexOf("\n" + quote + "@", line, StringComparison.Ordinal);
                if (close < 0)
                    return false;
                if (quote == '"')
                {
                    for (var p = line; p < close; p++)
                    {
                        if (_s[p] == '`')
                            p++;
                        else if (_s[p] == '$' && !IsPlainVariable(ref p))
                            return false;
                    }
                }
                return Take(close + 3 - _i);
            }

            /// <summary>At a <c>$</c> inside a string: true for a plain variable or a literal <c>$</c>;
            /// <paramref name="at"/> then is its last character.</summary>
            private bool IsPlainVariable(ref int at)
            {
                var m = (_bash ? BashVariableRx : PsVariableRx).Match(_s, at);
                if (!m.Success)
                    return false;
                at += m.Length - 1;
                return true;
            }

            private bool Variable()
            {
                // $'…' and $"…" are quoting forms of their own in bash
                if (Next == '\'' || Next == '"')
                    return false;
                // PowerShell, inside a word ("@${x}", "$y${x}"): may be read as "$" and the script block {x}
                if (!_bash && Next == '{' && !_wordStart)
                    return false;
                var end = _i;
                return IsPlainVariable(ref end) && Take(end + 1 - _i);
            }

            /// <summary>Ends the current command: records what has to be approved for it.</summary>
            private bool Flush()
            {
                var text = _text.ToString().Trim();
                var bare = _bare.ToString().Trim();
                _text.Clear();
                _bare.Clear();
                if (text.Length == 0)
                    return true;

                var known = new Dictionary<string, string>(_variables, _variables.Comparer);
                var approve = CommandToApprove(text, _bash, !_bash, out var variable, out var value);
                var approveBare = CommandToApprove(bare, _bash, !_bash, out _, out _);
                if (variable != null)
                    _variables[variable] = value;
                if (approve == null)
                    return true;

                // The spellings a saved pattern may use: as written, without 2>&1 & co., without the call operator.
                var spellings = new List<string> { approve };
                if (!string.IsNullOrEmpty(approveBare))
                    spellings.Add(approveBare!);
                if (!_bash)
                {
                    foreach (var s in spellings.ToList())
                    {
                        var target = s.TrimStart('&', ' ', '\t');
                        if (target.Length > 0)
                            spellings.Add(target); // never the other way round: "& *" must not match every command
                    }
                }
                _result.Add(spellings.Distinct().ToArray());

                // A variable set in this command line hides what really runs ("$x": the pattern was saved for
                // another value) → the command must be covered with the value filled in, too.
                var filledIn = spellings.Select(s => FillIn(s, known)).Distinct().ToArray();
                if (!filledIn.SequenceEqual(spellings.Distinct()))
                    _result.Add(filledIn);
                return true;
            }

            private static string FillIn(string text, Dictionary<string, string> variables) =>
                variables.Count == 0 ? text : VariableUseRx.Replace(text, m =>
                    variables.TryGetValue(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value, out var v) ? v : m.Value);
        }

        // Splits on top-level statement/pipeline separators, treating quotes + here-strings as
        // atomic. Hardened for the two shells this extension drives (PowerShell + bash):
        //   • Escapes: PowerShell backtick (`) and bash backslash (\") are honoured so an escaped
        //     quote or operator never flips the parser's state. (Bare backslash stays literal so
        //     Windows paths like WebUI\app.js are untouched — PowerShell has no \ escape.)
        //   • Doubled quotes ("" / '') inside a string are the PowerShell escape for a literal
        //     quote and are kept inside the string instead of closing it.
        //   • Nesting: separators inside (...), $(...), @(...) and { ... } are NOT split — they
        //     belong to one statement (e.g. foreach ($i in $x) { a; b } stays whole).
        //   • Line continuations (" \" / " `" at the end of a line) join the lines; comments are dropped.
        // For suggestions only: where the shells differ it guesses. The approval check has its own reading.
        private static List<string> SplitSegments(string command)
        {
            var parts = new List<string>();
            if (string.IsNullOrWhiteSpace(command)) return parts;

            var buf = new StringBuilder();
            const int Normal = 0, HereSingle = 1, HereDouble = 2; // plus '\'' / '"' for quotes
            int state = Normal;
            int depth = 0; // nesting of () and {} while in Normal state

            void Flush()
            {
                var s = buf.ToString().Trim();
                if (s.Length > 0) parts.Add(s);
                buf.Clear();
            }

            for (int i = 0; i < command.Length; i++)
            {
                char c = command[i];
                char next = i + 1 < command.Length ? command[i + 1] : '\0';

                if (state == HereSingle) { buf.Append(c); if (c == '\'' && next == '@') { buf.Append('@'); i++; state = Normal; } continue; }
                if (state == HereDouble) { buf.Append(c); if (c == '"' && next == '@') { buf.Append('@'); i++; state = Normal; } continue; }

                // Inside a single-quoted string: literal except a doubled '' (PowerShell escape).
                if (state == '\'')
                {
                    buf.Append(c);
                    if (c == '\'') { if (next == '\'') { buf.Append(next); i++; } else state = Normal; }
                    continue;
                }
                // Inside a double-quoted string: backtick/backslash escape the next char, a doubled
                // "" is a literal quote, a lone " closes the string.
                if (state == '"')
                {
                    if ((c == '`' || c == '\\') && next != '\0') { buf.Append(c); buf.Append(next); i++; continue; }
                    buf.Append(c);
                    if (c == '"') { if (next == '"') { buf.Append(next); i++; } else state = Normal; }
                    continue;
                }

                // Normal state
                if ((c == '\\' || c == '`') && EndsWithBlank(buf) && LineBreakLength(command, i + 1) is var br && br > 0)
                {
                    i += br;
                    while (i + 1 < command.Length && (command[i + 1] == ' ' || command[i + 1] == '\t')) i++;
                    continue;
                }
                if (c == '#' && depth == 0 && (buf.Length == 0 || EndsWithBlank(buf)))
                {
                    while (i + 1 < command.Length && command[i + 1] != '\n' && command[i + 1] != '\r') i++;
                    continue;
                }
                if (c == '`' && next != '\0') { buf.Append(c); buf.Append(next); i++; continue; } // PowerShell escape
                if (c == '@' && (next == '\'' || next == '"')) { state = next == '\'' ? HereSingle : HereDouble; buf.Append(c); buf.Append(next); i++; continue; }
                if (c == '\'' || c == '"') { state = c; buf.Append(c); continue; }
                if (c == '(' || c == '{') { depth++; buf.Append(c); continue; }
                if (c == ')' || c == '}') { if (depth > 0) depth--; buf.Append(c); continue; }
                if (depth > 0) { buf.Append(c); continue; } // separators inside (...) / {...} don't split
                if (c == '\n' || c == '\r') { Flush(); continue; }
                if ((c == '&' || c == '|') && next == c) { Flush(); i++; continue; }       // && ||
                if (c == ';' || c == '|') { Flush(); continue; }                            // ; or pipeline stage
                if (c == '&' && i > 0 && char.IsWhiteSpace(command[i - 1]) && char.IsWhiteSpace(next)) { Flush(); continue; } // bare &
                buf.Append(c);
            }
            Flush();
            return parts;
        }

        private static bool EndsWithBlank(StringBuilder sb) =>
            sb.Length > 0 && (sb[sb.Length - 1] == ' ' || sb[sb.Length - 1] == '\t');

        /// <summary>1 for "\n", 2 for "\r\n" at <paramref name="i"/>, else 0.</summary>
        private static int LineBreakLength(string s, int i) =>
            i < s.Length && s[i] == '\n' ? 1
            : i + 1 < s.Length && s[i] == '\r' && s[i + 1] == '\n' ? 2 : 0;
    }
}
