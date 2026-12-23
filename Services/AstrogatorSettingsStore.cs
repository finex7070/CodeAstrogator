using System;
using System.Collections.Generic;
using System.Linq;
using CodeAstrogator.Options;
using Microsoft.VisualStudio.Settings;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Settings;
using Newtonsoft.Json;

namespace CodeAstrogator.Services
{
    /// <summary>
    /// Persists <see cref="AstrogatorOptions"/> via the classic VS <see cref="WritableSettingsStore"/>
    /// (always available in-process, no preview API). Replaces the Unified Settings in-proc
    /// Extensibility API, whose <c>VisualStudioExtensibility</c> service is not proffered in
    /// VS 2026 (see docs/NOTES.md). The settings UI is the host-side AstrogatorSettingsWindow.
    /// </summary>
    internal sealed class AstrogatorSettingsStore
    {
        private const string Collection = "CodeAstrogator";
        private readonly WritableSettingsStore _store;
        /// <summary>The values this instance last read or wrote (see <see cref="Write"/>). The defaults until the
        /// first read, so that a failed one doesn't end in overwriting everything with defaults.</summary>
        private Dictionary<string, object> _known = ToValues(new AstrogatorOptions());

        private AstrogatorSettingsStore(WritableSettingsStore store) => _store = store;

        /// <summary>Creates the store. Must be called on the UI thread.</summary>
        public static AstrogatorSettingsStore Create(IServiceProvider serviceProvider)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var manager = new ShellSettingsManager(serviceProvider);
            var store = manager.GetWritableSettingsStore(SettingsScope.UserSettings);
            if (!store.CollectionExists(Collection))
                store.CreateCollection(Collection);
            return new AstrogatorSettingsStore(store);
        }

        /// <summary>Reads all values into a fresh snapshot, falling back to the defaults.</summary>
        public AstrogatorOptions Read()
        {
            var d = new AstrogatorOptions(); // property initializers define the defaults
            var options = new AstrogatorOptions
            {
                ClaudeExecutablePath = GetString(nameof(AstrogatorOptions.ClaudeExecutablePath), d.ClaudeExecutablePath),
                DefaultModel = GetString(nameof(AstrogatorOptions.DefaultModel), d.DefaultModel),
                DefaultEffortString = GetString(nameof(AstrogatorOptions.DefaultEffortString), d.DefaultEffortString),
                UltracodeEnabled = GetBool(nameof(AstrogatorOptions.UltracodeEnabled), d.UltracodeEnabled),
                PermissionModeString = GetString(nameof(AstrogatorOptions.PermissionModeString), d.PermissionModeString),
                AutoAcceptCommands = GetBool(nameof(AstrogatorOptions.AutoAcceptCommands), d.AutoAcceptCommands),
                AutoApprovePatterns = GetPatterns(nameof(AstrogatorOptions.AutoApprovePatterns), d.AutoApprovePatterns),
                AccentColor = GetString(nameof(AstrogatorOptions.AccentColor), d.AccentColor),
                SyntaxTheme = AstrogatorOptions.NormalizeSyntaxTheme(GetString(nameof(AstrogatorOptions.SyntaxTheme), d.SyntaxTheme)),
                UserMessageColor = GetString(nameof(AstrogatorOptions.UserMessageColor), d.UserMessageColor),
                ColorBlindDiffs = GetBool(nameof(AstrogatorOptions.ColorBlindDiffs), d.ColorBlindDiffs),
                ShowMessageTimestamps = GetBool(nameof(AstrogatorOptions.ShowMessageTimestamps), d.ShowMessageTimestamps),
                ShowRocketStage = GetBool(nameof(AstrogatorOptions.ShowRocketStage), d.ShowRocketStage),
                SeasonalEvents = GetBool(nameof(AstrogatorOptions.SeasonalEvents), d.SeasonalEvents),
                BubbleIntensity = AstrogatorOptions.NormalizeBubbleIntensity(GetString(nameof(AstrogatorOptions.BubbleIntensity), d.BubbleIntensity)),
                // font ids are validated where they are used (they depend on CustomFonts)
                ChatFont = GetString(nameof(AstrogatorOptions.ChatFont), d.ChatFont),
                ChatFontScale = AstrogatorOptions.ClampFontScale(GetInt(nameof(AstrogatorOptions.ChatFontScale), d.ChatFontScale)),
                CodeFont = GetString(nameof(AstrogatorOptions.CodeFont), d.CodeFont),
                CodeFontScale = AstrogatorOptions.ClampFontScale(GetInt(nameof(AstrogatorOptions.CodeFontScale), d.CodeFontScale)),
                CustomFonts = GetPatterns(nameof(AstrogatorOptions.CustomFonts), d.CustomFonts),
                NoticeFetchEnabled = GetBool(nameof(AstrogatorOptions.NoticeFetchEnabled), d.NoticeFetchEnabled),
                NoticeFetchDecided = GetBool(nameof(AstrogatorOptions.NoticeFetchDecided), d.NoticeFetchDecided),
                UpdateCheckEnabled = GetBool(nameof(AstrogatorOptions.UpdateCheckEnabled), d.UpdateCheckEnabled),
                UpdateCheckDecided = GetBool(nameof(AstrogatorOptions.UpdateCheckDecided), d.UpdateCheckDecided),
                ModelCatalogFetchEnabled = GetBool(nameof(AstrogatorOptions.ModelCatalogFetchEnabled), d.ModelCatalogFetchEnabled),
                ModelCatalogFetchDecided = GetBool(nameof(AstrogatorOptions.ModelCatalogFetchDecided), d.ModelCatalogFetchDecided),
                AutoUpdateEnabled = GetBool(nameof(AstrogatorOptions.AutoUpdateEnabled), d.AutoUpdateEnabled),
                AutoUpdateDecided = GetBool(nameof(AstrogatorOptions.AutoUpdateDecided), d.AutoUpdateDecided),
                PromptTimeoutMinutes = AstrogatorOptions.ClampPromptTimeoutMinutes(
                    GetInt(nameof(AstrogatorOptions.PromptTimeoutMinutes), d.PromptTimeoutMinutes)),
                LastSeenVersion = GetString(nameof(AstrogatorOptions.LastSeenVersion), d.LastSeenVersion),
                RestoreLastSession = GetBool(nameof(AstrogatorOptions.RestoreLastSession), d.RestoreLastSession),
                PromptSuggestions = GetBool(nameof(AstrogatorOptions.PromptSuggestions), d.PromptSuggestions),
                ToastNotifications = GetBool(nameof(AstrogatorOptions.ToastNotifications), d.ToastNotifications),
                ToastOnlyWhenInactive = GetBool(nameof(AstrogatorOptions.ToastOnlyWhenInactive), d.ToastOnlyWhenInactive),
                AutoAddActiveFile = GetBool(nameof(AstrogatorOptions.AutoAddActiveFile), d.AutoAddActiveFile),
                IncludeSelectedLines = GetBool(nameof(AstrogatorOptions.IncludeSelectedLines), d.IncludeSelectedLines),
                ActiveFileOnByDefault = GetBool(nameof(AstrogatorOptions.ActiveFileOnByDefault), d.ActiveFileOnByDefault),
                ThemeModeString = GetString(nameof(AstrogatorOptions.ThemeModeString), d.ThemeModeString),
                VerbosityString = GetString(nameof(AstrogatorOptions.VerbosityString), d.VerbosityString),
                ReviewEditsInEditor = GetBool(nameof(AstrogatorOptions.ReviewEditsInEditor), d.ReviewEditsInEditor),
                ReviewEditsAtTurnEnd = GetBool(nameof(AstrogatorOptions.ReviewEditsAtTurnEnd), d.ReviewEditsAtTurnEnd),
                ArchiveAfterDays = AstrogatorOptions.ClampRetentionDays(
                    GetInt(nameof(AstrogatorOptions.ArchiveAfterDays), d.ArchiveAfterDays)),
                PastedRetentionDays = AstrogatorOptions.ClampRetentionDays(
                    GetInt(nameof(AstrogatorOptions.PastedRetentionDays), d.PastedRetentionDays)),
                CheckpointsEnabled = GetBool(nameof(AstrogatorOptions.CheckpointsEnabled), d.CheckpointsEnabled),
                CheckpointsDecided = GetBool(nameof(AstrogatorOptions.CheckpointsDecided), d.CheckpointsDecided),
                CheckpointRetentionDays = AstrogatorOptions.ClampRetentionDays(
                    GetInt(nameof(AstrogatorOptions.CheckpointRetentionDays), d.CheckpointRetentionDays)),
                CheckpointMaxFileMb = AstrogatorOptions.ClampCheckpointMaxFileMb(
                    GetInt(nameof(AstrogatorOptions.CheckpointMaxFileMb), d.CheckpointMaxFileMb)),
                CheckpointExtensionsAreWhitelist = GetBool(
                    nameof(AstrogatorOptions.CheckpointExtensionsAreWhitelist), d.CheckpointExtensionsAreWhitelist),
                CheckpointExtensions = GetCheckpointExtensions(d),
            };
            _known = ToValues(options);
            return options;
        }

        /// <summary>
        /// Saves what changed since this instance last read or wrote the settings — not the whole snapshot: every
        /// VS window has its own copy, and writing all of it took back whatever another window had changed in the
        /// meantime. Lists are merged entry by entry. Must be called on the UI thread.
        /// </summary>
        public void Write(AstrogatorOptions o)
        {
            if (!_store.CollectionExists(Collection))
                _store.CreateCollection(Collection);
            var values = ToValues(o);
            foreach (var change in Changes(_known, values, GetStoredList,
                name => _store.PropertyExists(Collection, name)))
            {
                switch (change.Value)
                {
                    case bool flag: _store.SetBoolean(Collection, change.Key, flag); break;
                    case int number: _store.SetInt32(Collection, change.Key, number); break;
                    case List<string> list: _store.SetString(Collection, change.Key, JsonConvert.SerializeObject(list)); break;
                    default: _store.SetString(Collection, change.Key, (string)change.Value); break;
                }
            }
            // our own view, not the merged one: the next comparison has to find only what changes here
            _known = values;
        }

        /// <summary>The fonts any window has in its list — their files must stay.</summary>
        public List<string> StoredCustomFonts() => GetPatterns(nameof(AstrogatorOptions.CustomFonts), new List<string>());

        /// <summary>The auto-approve patterns as saved right now, also by other windows.</summary>
        public List<string> RefreshAutoApprovePatterns()
        {
            var patterns = GetPatterns(nameof(AstrogatorOptions.AutoApprovePatterns), new List<string>());
            _known[nameof(AstrogatorOptions.AutoApprovePatterns)] = new List<string>(patterns);
            return patterns;
        }

        /// <summary>What to write so that exactly the differences between <paramref name="known"/> and
        /// <paramref name="current"/> end up in the store. A list becomes the stored one plus the entries added and
        /// minus the ones removed here.</summary>
        internal static Dictionary<string, object> Changes(IReadOnlyDictionary<string, object> known,
            IReadOnlyDictionary<string, object> current, Func<string, List<string>> storedList, Func<string, bool> isStored)
        {
            var changes = new Dictionary<string, object>();
            foreach (var entry in current)
            {
                known.TryGetValue(entry.Key, out var before);
                if (!(entry.Value is List<string> now))
                {
                    if (!Equals(before, entry.Value))
                        changes[entry.Key] = entry.Value;
                    continue;
                }
                var was = before as List<string> ?? new List<string>();
                if (was.SequenceEqual(now, StringComparer.Ordinal))
                    continue;
                // nothing stored yet = the defaults this instance started with
                var stored = isStored(entry.Key) ? storedList(entry.Key) : was;
                changes[entry.Key] = stored
                    .Where(item => now.Contains(item, StringComparer.OrdinalIgnoreCase)
                        || !was.Contains(item, StringComparer.OrdinalIgnoreCase))
                    .Concat(now.Where(item => !was.Contains(item, StringComparer.OrdinalIgnoreCase)))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            return changes;
        }

        /// <summary>Every persisted option by name: string, bool, int or a list of strings.</summary>
        internal static Dictionary<string, object> ToValues(AstrogatorOptions o) => new Dictionary<string, object>
        {
            [nameof(AstrogatorOptions.ClaudeExecutablePath)] = o.ClaudeExecutablePath ?? "",
            [nameof(AstrogatorOptions.DefaultModel)] = o.DefaultModel ?? "",
            [nameof(AstrogatorOptions.DefaultEffortString)] = o.DefaultEffortString ?? "high",
            [nameof(AstrogatorOptions.UltracodeEnabled)] = o.UltracodeEnabled,
            [nameof(AstrogatorOptions.PermissionModeString)] = o.PermissionModeString ?? "ask",
            [nameof(AstrogatorOptions.AutoAcceptCommands)] = o.AutoAcceptCommands,
            [nameof(AstrogatorOptions.AutoApprovePatterns)] = new List<string>(Normalize(o.AutoApprovePatterns)),
            [nameof(AstrogatorOptions.AccentColor)] = o.AccentColor ?? "",
            [nameof(AstrogatorOptions.SyntaxTheme)] = AstrogatorOptions.NormalizeSyntaxTheme(o.SyntaxTheme),
            [nameof(AstrogatorOptions.UserMessageColor)] = o.UserMessageColor ?? "",
            [nameof(AstrogatorOptions.ColorBlindDiffs)] = o.ColorBlindDiffs,
            [nameof(AstrogatorOptions.ShowMessageTimestamps)] = o.ShowMessageTimestamps,
            [nameof(AstrogatorOptions.ShowRocketStage)] = o.ShowRocketStage,
            [nameof(AstrogatorOptions.SeasonalEvents)] = o.SeasonalEvents,
            [nameof(AstrogatorOptions.BubbleIntensity)] = AstrogatorOptions.NormalizeBubbleIntensity(o.BubbleIntensity),
            [nameof(AstrogatorOptions.ChatFont)] = o.ChatFont ?? AstrogatorOptions.DefaultFont,
            [nameof(AstrogatorOptions.ChatFontScale)] = AstrogatorOptions.ClampFontScale(o.ChatFontScale),
            [nameof(AstrogatorOptions.CodeFont)] = o.CodeFont ?? AstrogatorOptions.DefaultFont,
            [nameof(AstrogatorOptions.CodeFontScale)] = AstrogatorOptions.ClampFontScale(o.CodeFontScale),
            [nameof(AstrogatorOptions.CustomFonts)] = new List<string>(Normalize(o.CustomFonts)),
            [nameof(AstrogatorOptions.NoticeFetchEnabled)] = o.NoticeFetchEnabled,
            [nameof(AstrogatorOptions.NoticeFetchDecided)] = o.NoticeFetchDecided,
            [nameof(AstrogatorOptions.ModelCatalogFetchEnabled)] = o.ModelCatalogFetchEnabled,
            [nameof(AstrogatorOptions.ModelCatalogFetchDecided)] = o.ModelCatalogFetchDecided,
            [nameof(AstrogatorOptions.AutoUpdateEnabled)] = o.AutoUpdateEnabled,
            [nameof(AstrogatorOptions.AutoUpdateDecided)] = o.AutoUpdateDecided,
            [nameof(AstrogatorOptions.UpdateCheckEnabled)] = o.UpdateCheckEnabled,
            [nameof(AstrogatorOptions.UpdateCheckDecided)] = o.UpdateCheckDecided,
            [nameof(AstrogatorOptions.PromptTimeoutMinutes)] = AstrogatorOptions.ClampPromptTimeoutMinutes(o.PromptTimeoutMinutes),
            [nameof(AstrogatorOptions.LastSeenVersion)] = o.LastSeenVersion ?? "",
            [nameof(AstrogatorOptions.RestoreLastSession)] = o.RestoreLastSession,
            [nameof(AstrogatorOptions.PromptSuggestions)] = o.PromptSuggestions,
            [nameof(AstrogatorOptions.ToastNotifications)] = o.ToastNotifications,
            [nameof(AstrogatorOptions.ToastOnlyWhenInactive)] = o.ToastOnlyWhenInactive,
            [nameof(AstrogatorOptions.AutoAddActiveFile)] = o.AutoAddActiveFile,
            [nameof(AstrogatorOptions.IncludeSelectedLines)] = o.IncludeSelectedLines,
            [nameof(AstrogatorOptions.ActiveFileOnByDefault)] = o.ActiveFileOnByDefault,
            [nameof(AstrogatorOptions.ThemeModeString)] = o.ThemeModeString ?? "auto",
            [nameof(AstrogatorOptions.VerbosityString)] = o.VerbosityString ?? "normal",
            [nameof(AstrogatorOptions.ReviewEditsInEditor)] = o.ReviewEditsInEditor,
            [nameof(AstrogatorOptions.ReviewEditsAtTurnEnd)] = o.ReviewEditsAtTurnEnd,
            [nameof(AstrogatorOptions.ArchiveAfterDays)] = AstrogatorOptions.ClampRetentionDays(o.ArchiveAfterDays),
            [nameof(AstrogatorOptions.PastedRetentionDays)] = AstrogatorOptions.ClampRetentionDays(o.PastedRetentionDays),
            [nameof(AstrogatorOptions.CheckpointsEnabled)] = o.CheckpointsEnabled,
            [nameof(AstrogatorOptions.CheckpointsDecided)] = o.CheckpointsDecided,
            [nameof(AstrogatorOptions.CheckpointRetentionDays)] = AstrogatorOptions.ClampRetentionDays(o.CheckpointRetentionDays),
            [nameof(AstrogatorOptions.CheckpointMaxFileMb)] = AstrogatorOptions.ClampCheckpointMaxFileMb(o.CheckpointMaxFileMb),
            [nameof(AstrogatorOptions.CheckpointExtensionsAreWhitelist)] = o.CheckpointExtensionsAreWhitelist,
            [nameof(AstrogatorOptions.CheckpointExtensions)] = new List<string>(AstrogatorOptions.NormalizeExtensions(o.CheckpointExtensions)),
        };

        private List<string> GetStoredList(string name) =>
            name == nameof(AstrogatorOptions.CheckpointExtensions)
                ? GetCheckpointExtensions(new AstrogatorOptions())
                : GetPatterns(name, new List<string>());

        private List<string> GetCheckpointExtensions(AstrogatorOptions defaults) =>
            _store.PropertyExists(Collection, nameof(AstrogatorOptions.CheckpointExtensions))
                ? AstrogatorOptions.UpgradeDefaultExtensions( // an untouched pre-1.0.1 default gains the media types
                    AstrogatorOptions.NormalizeExtensions(
                        ParsePatterns(_store.GetString(Collection, nameof(AstrogatorOptions.CheckpointExtensions), ""))),
                    GetBool(nameof(AstrogatorOptions.CheckpointExtensionsAreWhitelist), defaults.CheckpointExtensionsAreWhitelist))
                : defaults.CheckpointExtensions;

        private string GetString(string name, string fallback) =>
            _store.PropertyExists(Collection, name) ? _store.GetString(Collection, name, fallback) : fallback;

        private bool GetBool(string name, bool fallback) =>
            _store.PropertyExists(Collection, name) ? _store.GetBoolean(Collection, name, fallback) : fallback;

        private int GetInt(string name, int fallback) =>
            _store.PropertyExists(Collection, name) ? _store.GetInt32(Collection, name, fallback) : fallback;

        private List<string> GetPatterns(string name, List<string> fallback) =>
            _store.PropertyExists(Collection, name)
                ? ParsePatterns(_store.GetString(Collection, name, ""))
                : fallback;

        /// <summary>Parses the stored pattern value. New format = JSON array; the legacy
        /// newline-separated string is still accepted so existing settings keep working.</summary>
        internal static List<string> ParsePatterns(string? raw)
        {
            var s = raw?.Trim() ?? "";
            if (s.Length == 0)
                return new List<string>();
            if (s[0] == '[') // JSON array (current format)
            {
                try
                {
                    var list = JsonConvert.DeserializeObject<List<string>>(s);
                    if (list != null)
                        return Normalize(list);
                }
                catch { /* malformed JSON → fall back to legacy parse below */ }
            }
            return Normalize(s.Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries));
        }

        /// <summary>Trims, drops blanks and removes case-insensitive duplicates (order preserved).</summary>
        internal static List<string> Normalize(IEnumerable<string> items) =>
            (items ?? Enumerable.Empty<string>())
                .Select(p => (p ?? "").Trim())
                .Where(p => p.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
    }
}
