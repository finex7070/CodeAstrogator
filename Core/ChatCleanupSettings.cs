using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace CodeAstrogator.Core
{
    /// <summary>
    /// How long chats live: Claude Code's own <c>cleanupPeriodDays</c> (default 30, at least 1; the CLI deletes older
    /// transcripts in the background). The settings window shows and changes it in the user file
    /// (<c>~/.claude/settings.json</c>), so it applies to the terminal and to every project. The archive period is ours and
    /// always shorter.
    /// </summary>
    internal static class ChatCleanupSettings
    {
        public const string Key = "cleanupPeriodDays";
        public const int DefaultDays = 30;

        /// <summary>"Never": the setting knows no such value (0 is invalid), so it is ten years.</summary>
        public const int NeverDays = 3650;

        /// <summary>Choices for "Delete chats after".</summary>
        public static readonly int[] DeleteDayChoices = { 7, 14, 30, 60, 90, 180, 365, NeverDays };

        /// <summary>Choices for "Archive chats after"; 0 = never.</summary>
        public static readonly int[] ArchiveDayChoices = { 1, 3, 7, 14, 30, 60, 90, 180, 0 };

        internal sealed class State
        {
            /// <summary>The user file's value; null = not set.</summary>
            public int? UserDays { get; set; }
            /// <summary>"managed" / "local" / "project" when such a file sets it (it wins over the user's), else null.</summary>
            public string? OverrideScope { get; set; }
            public int? OverrideDays { get; set; }
            /// <summary>What the CLI goes by.</summary>
            public int EffectiveDays => OverrideDays ?? UserDays ?? DefaultDays;
        }

        /// <summary>Settings an administrator sets for the whole computer.</summary>
        internal static string ManagedFile => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ClaudeCode", "managed-settings.json");

        public static State Read(string? workspace, string? userClaudeDir = null, string? managedFile = null)
        {
            userClaudeDir ??= ClaudeSettingsFiles.ConfigDir();
            var state = new State
            {
                UserDays = Days(ClaudeSettingsFiles.PathOf(ClaudeSettingsFiles.User, workspace, userClaudeDir)),
            };
            foreach (var (scope, path) in new[]
            {
                ("managed", managedFile ?? ManagedFile),
                (ClaudeSettingsFiles.Local, ClaudeSettingsFiles.PathOf(ClaudeSettingsFiles.Local, workspace)),
                (ClaudeSettingsFiles.Project, ClaudeSettingsFiles.PathOf(ClaudeSettingsFiles.Project, workspace)),
            })
            {
                if (!(Days(path) is { } days))
                    continue;
                state.OverrideScope = scope;
                state.OverrideDays = days;
                break;
            }
            return state;
        }

        /// <summary>Sets the user file's value. False when that file is not valid JSON (it is left alone).</summary>
        public static bool WriteUser(int days, string? userClaudeDir = null)
        {
            if (days < 1)
                throw new ArgumentOutOfRangeException(nameof(days), "At least 1 day.");
            var path = ClaudeSettingsFiles.PathOf(ClaudeSettingsFiles.User, null, userClaudeDir ?? ClaudeSettingsFiles.ConfigDir())!;
            return ClaudeSettingsFiles.Update(path, root => root[Key] = days);
        }

        private static int? Days(string? path)
        {
            var value = ClaudeSettingsFiles.Read(path)?[Key];
            if (value == null || (value.Type != JTokenType.Integer && value.Type != JTokenType.Float))
                return null;
            var days = value.Value<double>();
            return days < 1 ? (int?)null : (int)Math.Min(days, 100_000);
        }

        public static bool IsNever(int deleteDays) => deleteDays >= NeverDays;

        /// <summary>The archive periods that make sense with this delete period: shorter ones, and "never" (0) only when
        /// chats are never deleted either.</summary>
        public static int[] ArchiveChoicesFor(int deleteDays) =>
            ArchiveDayChoices.Where(days => IsNever(deleteDays) || (days > 0 && days < deleteDays)).ToArray();

        /// <summary>The archive period in effect: the chosen one, or the longest that is shorter than the delete period.
        /// 0 = never archived by age.</summary>
        public static int EffectiveArchiveDays(int chosen, int deleteDays)
        {
            if (IsNever(deleteDays))
                return Math.Max(0, chosen);
            if (chosen > 0 && chosen < deleteDays)
                return chosen;
            return ArchiveChoicesFor(deleteDays).DefaultIfEmpty(0).Max();
        }
    }
}
