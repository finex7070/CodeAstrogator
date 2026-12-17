using System;
using System.Globalization;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace CodeAstrogator.Core
{
    /// <summary>
    /// The CLI's auto-compact window (<c>autoCompactWindow</c>) — read and set from the context popover.
    /// Measured in the CLI 2.1.332 binary (settings schema + resolver), not documented:
    ///  - <c>CLAUDE_CODE_AUTO_COMPACT_WINDOW</c> (process env or a settings file's <c>env</c>) wins over everything;
    ///  - a settings file's <c>modelSettings["&lt;canonical model&gt;"].autoCompactWindow</c> replaces that file's
    ///    top-level <c>autoCompactWindow</c> for the model (<c>/autocompact</c> writes there);
    ///  - values: <c>"auto"</c> or tokens, at least 100 000; the CLI caps them at the model's context size.
    /// The extension writes only the user file (<c>~/.claude/settings.json</c>) — the same place a user edits by hand.
    /// </summary>
    public static class AutoCompactSettings
    {
        public const string Key = "autoCompactWindow";
        public const string EnvVar = "CLAUDE_CODE_AUTO_COMPACT_WINDOW";
        public const long MinWindow = 100_000;

        /// <summary>What applies for one model, and where it comes from.</summary>
        public sealed class State
        {
            /// <summary>The user file's value for the model: tokens, or null = auto (not set).</summary>
            public long? UserWindow { get; set; }
            /// <summary>True when the user file sets it under <c>modelSettings</c> for this model.</summary>
            public bool UserPerModel { get; set; }
            /// <summary>A project/local settings file that overrides the user value ("project" / "local"), or null.</summary>
            public string? OverrideScope { get; set; }
            /// <summary>That file's value (null = "auto" there).</summary>
            public long? OverrideWindow { get; set; }
            /// <summary>The env var is set — it wins, the popover cannot change anything.</summary>
            public bool EnvSet { get; set; }
            public string? EnvValue { get; set; }
            public string? UserFile { get; set; }
        }

        /// <summary>"claude-opus-5-5[1m]" / "claude-opus-5-5-20261001" → "claude-opus-5-5" (the settings key; the CLI
        /// matches dated and [1m] spellings to it as well).</summary>
        public static string CanonicalModel(string? model)
        {
            var m = (model ?? "").Trim();
            var bracket = m.IndexOf('[');
            if (bracket >= 0)
                m = m.Substring(0, bracket);
            return Regex.Replace(m, @"-\d{8}$", "");
        }

        /// <summary>"auto" → null; a number (≥ 100k) → it; anything else → exception text via <paramref name="error"/>.</summary>
        public static bool TryParse(JToken? value, out long? window, out string? error)
        {
            window = null;
            error = null;
            if (value == null || value.Type == JTokenType.Null)
                return true;
            var s = value.ToString().Trim();
            if (s.Length == 0 || s.Equals("auto", StringComparison.OrdinalIgnoreCase))
                return true;
            if (!long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) || n < MinWindow)
            {
                error = "Expected \"auto\" or at least 100000 tokens.";
                return false;
            }
            window = n;
            return true;
        }

        /// <summary>One file's value for the model: (found, tokens-or-null-for-auto).</summary>
        internal static (bool found, long? window) FileValue(JObject? root, string canonicalModel)
        {
            if (root == null)
                return (false, null);
            if (root["modelSettings"] is JObject ms)
            {
                foreach (var p in ms.Properties())
                {
                    if (CanonicalModel(p.Name).Equals(canonicalModel, StringComparison.OrdinalIgnoreCase)
                        && p.Value is JObject entry && entry[Key] != null)
                        return (true, AsWindow(entry[Key]));
                }
            }
            return root[Key] != null ? (true, AsWindow(root[Key])) : (false, null);
        }

        private static long? AsWindow(JToken? t) => TryParse(t, out var w, out _) ? w : null;

        private static string? EnvFrom(JObject? root) => (root?["env"] as JObject)?.Value<string>(EnvVar);

        public static State Read(string? model, string? workspace, string? userClaudeDir = null,
            Func<string, string?>? getEnv = null)
        {
            getEnv ??= Environment.GetEnvironmentVariable;
            var canonical = CanonicalModel(model);
            var userPath = ClaudeSettingsFiles.PathOf(ClaudeSettingsFiles.User, workspace, userClaudeDir);
            var user = ClaudeSettingsFiles.Read(userPath);
            var project = ClaudeSettingsFiles.Read(ClaudeSettingsFiles.PathOf(ClaudeSettingsFiles.Project, workspace, userClaudeDir));
            var local = ClaudeSettingsFiles.Read(ClaudeSettingsFiles.PathOf(ClaudeSettingsFiles.Local, workspace, userClaudeDir));

            var state = new State { UserFile = userPath };
            var (_, userWindow) = FileValue(user, canonical);
            state.UserWindow = userWindow;
            state.UserPerModel = IsPerModel(user, canonical);

            // local beats project beats user
            foreach (var (scope, root) in new[] { (ClaudeSettingsFiles.Local, local), (ClaudeSettingsFiles.Project, project) })
            {
                var (found, w) = FileValue(root, canonical);
                if (!found)
                    continue;
                state.OverrideScope = scope;
                state.OverrideWindow = w;
                break;
            }

            var env = getEnv(EnvVar);
            if (string.IsNullOrWhiteSpace(env))
                env = EnvFrom(local) ?? EnvFrom(project) ?? EnvFrom(user);
            if (!string.IsNullOrWhiteSpace(env))
            {
                state.EnvSet = true;
                state.EnvValue = env!.Trim();
            }
            return state;
        }

        private static bool IsPerModel(JObject? root, string canonical)
        {
            if (!(root?["modelSettings"] is JObject ms))
                return false;
            foreach (var p in ms.Properties())
            {
                if (CanonicalModel(p.Name).Equals(canonical, StringComparison.OrdinalIgnoreCase)
                    && p.Value is JObject entry && entry[Key] != null)
                    return true;
            }
            return false;
        }

        /// <summary>Sets the user file's window for the model (null = auto). Where the file already has a
        /// <c>modelSettings</c> entry for the model, that one is changed (it replaces the top-level value);
        /// otherwise the top-level <c>autoCompactWindow</c>, which "auto" removes. False when the file is not valid JSON.</summary>
        public static bool WriteUser(string? model, long? window, string? userClaudeDir = null)
        {
            if (window.HasValue && window.Value < MinWindow)
                throw new ArgumentOutOfRangeException(nameof(window), "At least 100000 tokens.");
            var canonical = CanonicalModel(model);
            var path = ClaudeSettingsFiles.PathOf(ClaudeSettingsFiles.User, null, userClaudeDir)!;
            return ClaudeSettingsFiles.Update(path, root =>
            {
                if (canonical.Length > 0 && root["modelSettings"] is JObject ms)
                {
                    foreach (var p in ms.Properties())
                    {
                        if (CanonicalModel(p.Name).Equals(canonical, StringComparison.OrdinalIgnoreCase)
                            && p.Value is JObject entry && entry[Key] != null)
                        {
                            entry[Key] = window.HasValue ? (JToken)window.Value : "auto";
                            return;
                        }
                    }
                }
                if (window.HasValue)
                    root[Key] = window.Value;
                else
                    root.Remove(Key);
            });
        }
    }
}
