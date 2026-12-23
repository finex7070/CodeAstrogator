using System.Collections.Generic;
using System.Linq;

namespace CodeAstrogator.Options
{
    /// <summary>
    /// In-memory snapshot of the persisted settings. Loaded by the package from the
    /// WritableSettingsStore on startup and updated when the settings window (or the gear
    /// popover) writes a value. The property initializers below define the defaults
    /// (also used by the settings window's "Reset to defaults").
    /// </summary>
    internal sealed class AstrogatorOptions
    {
        public string ClaudeExecutablePath { get; set; } = "";

        /// <summary>Standalone app only: the command line that opens a source file, with {file}, {line} and {column}
        /// (see Standalone/EditorCommand). Empty = Visual Studio Code if installed, else Notepad.</summary>
        public string EditorCommand { get; set; } = "";

        // ── Model·Mode popover state (persisted across new chats + VS restarts) ──
        // These are driven by the in-chat Model·Mode popover (model.set / effort.set /
        // ultracode.set / permission.set), NOT by the settings window. They are the sticky
        // defaults a new session starts with.
        public string DefaultModel { get; set; } = "";
        public string DefaultEffortString { get; set; } = "high";
        public bool UltracodeEnabled { get; set; } = false;
        public string PermissionModeString { get; set; } = "ask";

        /// <summary>When on, "Auto-accept edits" mode also auto-approves every non-question tool
        /// (Bash/PowerShell/MCP …) without a prompt — edits are already auto-accepted by the CLI
        /// in that mode, so this extends the same trust to commands. AskUserQuestion still prompts.
        /// No effect outside acceptEdits. Off by default; toggled in the Model·Mode popover.</summary>
        public bool AutoAcceptCommands { get; set; } = false;

        /// <summary>Glob patterns (<c>*</c> = wildcard). A Bash/PowerShell command or MCP tool name
        /// matching any pattern is auto-approved without a permission prompt. Persisted as a JSON
        /// array (legacy newline-separated strings are still read for backward compatibility).
        /// Grown by the "Always" button on permission cards; editable in the settings window.</summary>
        public List<string> AutoApprovePatterns { get; set; } = new List<string>();

        /// <summary>Custom brand/accent color as a CSS hex string (e.g. <c>#8d5fc7</c>). Empty =
        /// use the built-in per-theme default. Set from the gear popover's color picker.</summary>
        public string AccentColor { get; set; } = "";

        /// <summary>Colors of code blocks (gear popover → Syntax theme, under the accent color): one of
        /// <see cref="SyntaxThemes"/>; each has a dark and a light variant that follows the panel theme.</summary>
        public string SyntaxTheme { get; set; } = "default";
        public static readonly string[] SyntaxThemes = { "default", "vs", "github", "monokai", "solarized" };

        /// <summary>Tint of your own messages as CSS hex; empty = the built-in blue (settings window).</summary>
        public string UserMessageColor { get; set; } = "";

        /// <summary>Diffs in blue/orange instead of green/red — panel and inline editor review (settings window).</summary>
        public bool ColorBlindDiffs { get; set; }

        /// <summary>Show each message's date + time on the bubble itself, not only on hover (settings window).</summary>
        public bool ShowMessageTimestamps { get; set; }

        /// <summary>The rocket and the astronaut above the input (settings window); off = a plain line while a turn runs.</summary>
        public bool ShowRocketStage { get; set; } = true;

        /// <summary>Decorate the rocket stage at Christmas, New Year, Easter, Halloween and a few other days (settings window; needs <see cref="ShowRocketStage"/>).</summary>
        public bool SeasonalEvents { get; set; } = true;

        /// <summary>How strongly message bubbles are tinted: <c>off</c> | <c>subtle</c> | <c>normal</c> | <c>strong</c>.</summary>
        public string BubbleIntensity { get; set; } = "normal";
        public static readonly string[] BubbleIntensities = { "off", "subtle", "normal", "strong" };

        public static string NormalizeSyntaxTheme(string? v) => SyntaxThemes.Contains(v ?? "") ? v! : "default";
        public static string NormalizeBubbleIntensity(string? v) => BubbleIntensities.Contains(v ?? "") ? v! : "normal";

        /// <summary>Font of the whole panel (gear popover → Font → UI): a built-in id (<see cref="BuiltInFonts"/>)
        /// or <c>custom:&lt;file&gt;</c> = one of <see cref="CustomFonts"/>.</summary>
        public string ChatFont { get; set; } = DefaultFont;

        /// <summary>UI size factor in percent (<see cref="FontScales"/>): every element's own font size × it.</summary>
        public int ChatFontScale { get; set; } = 100;

        /// <summary>Font of code blocks, diffs and command output (gear popover → Font → Code).</summary>
        public string CodeFont { get; set; } = DefaultFont;

        /// <summary>Code size factor in percent (<see cref="FontScales"/>).</summary>
        public int CodeFontScale { get; set; } = 100;

        /// <summary>The size factors the dropdowns offer, in percent (0.7× … 1.5× in 0.1 steps; below/above that the panel is hardly
        /// usable).</summary>
        public static readonly int[] FontScales = { 70, 80, 90, 100, 110, 120, 130, 140, 150 };

        /// <summary>The user's own fonts, added/removed in the settings window: file names under
        /// <c>%LocalAppData%\CodeAstrogator\fonts</c> (copies, so moving the original doesn't matter).</summary>
        public List<string> CustomFonts { get; set; } = new List<string>();

        /// <summary><c>default</c> = the built-in look: UI → Segoe UI for the chrome + Cascadia Code for the text,
        /// Code → Cascadia Code.</summary>
        public const string DefaultFont = "default";
        public const string CustomFontPrefix = "custom:";

        /// <summary>The fonts every dropdown offers: Default, Cascadia Code, Roboto (shipped in the WebUI, OFL),
        /// and the best-known sans-serif and serif fonts of Windows.</summary>
        public static readonly string[] BuiltInFonts = { "default", "cascadia", "roboto", "arial", "times" };

        /// <summary>A known font id, or <see cref="DefaultFont"/>. <c>custom:x</c> must name a loaded font.</summary>
        public static string NormalizeFont(string? value, IEnumerable<string>? customFonts)
        {
            var v = (value ?? "").Trim();
            if (BuiltInFonts.Contains(v))
                return v;
            if (v.StartsWith(CustomFontPrefix, System.StringComparison.Ordinal)
                && (customFonts ?? Enumerable.Empty<string>()).Contains(v.Substring(CustomFontPrefix.Length), System.StringComparer.OrdinalIgnoreCase))
                return v;
            return DefaultFont;
        }

        /// <summary>The nearest offered size factor (<see cref="FontScales"/>); 0 or less = 100 (1×).</summary>
        public static int ClampFontScale(int percent) =>
            percent <= 0 ? 100 : FontScales.OrderBy(s => System.Math.Abs(s - percent)).First();

        /// <summary>Whether the WebUI may periodically fetch the announcement/notice file from the
        /// project's GitHub (a network request on each window open) and show it as a banner.
        /// Off by default; the user opts in via the first-run consent popup or the settings window.</summary>
        public bool NoticeFetchEnabled { get; set; } = false;

        /// <summary>Whether the user has already answered the first-run notice-fetch consent popup
        /// (or set the value in the settings window). While false, the popup is shown once.</summary>
        public bool NoticeFetchDecided { get; set; } = false;

        /// <summary>Whether the WebUI may periodically check the project's GitHub (version.json) for a
        /// newer release and show an update banner. Off by default; opted in via the consent popup or
        /// the settings window. Shares the first-run consent popup with <see cref="NoticeFetchEnabled"/>.</summary>
        public bool UpdateCheckEnabled { get; set; } = false;

        /// <summary>Whether the user has decided the update-check opt-in (consent popup or settings).
        /// While false (for either this or <see cref="NoticeFetchDecided"/>), the popup is shown.</summary>
        public bool UpdateCheckDecided { get; set; } = false;

        /// <summary>Whether the host may fetch the model catalog (<c>models.json</c>) from the project's
        /// GitHub, so newly released Claude models show up in the picker without an extension update
        /// (at most once every 12 h, host-side). Off by default; opted in via the consent popup or the
        /// settings window. With it off, the copy bundled in the VSIX is used and nothing leaves the
        /// machine — the CLI probe itself is local either way.</summary>
        public bool ModelCatalogFetchEnabled { get; set; } = false;

        /// <summary>Whether the user has decided the model-catalog opt-in. While false (for this or one
        /// of the other consent values), the first-run popup is shown — which is why an existing install
        /// sees it once more after updating to the version that introduced this option.</summary>
        public bool ModelCatalogFetchDecided { get; set; } = false;

        /// <summary>Whether new releases are downloaded from the project's GitHub and installed when
        /// Visual Studio closes (<c>ExtensionUpdater</c>). <b>On by default</b> (pre-ticked in the consent
        /// popup), but nothing is fetched or installed until <see cref="AutoUpdateDecided"/> — the user
        /// has seen the choice once (consent popup or settings window).</summary>
        public bool AutoUpdateEnabled { get; set; } = true;

        /// <summary>Whether the user has decided the auto-update opt-in (consent popup or settings).</summary>
        public bool AutoUpdateDecided { get; set; } = false;

        /// <summary>How long (minutes) the CLI waits on a permission/AskUserQuestion prompt before
        /// it times out (applied via MCP_TOOL_TIMEOUT). Clamped to [<see cref="MinPromptTimeoutMinutes"/>,
        /// <see cref="MaxPromptTimeoutMinutes"/>]. Default 60 (1 h).</summary>
        public int PromptTimeoutMinutes { get; set; } = 60;
        public const int MinPromptTimeoutMinutes = 1;
        public const int MaxPromptTimeoutMinutes = 240; // 4 h

        /// <summary>Clamps an arbitrary minutes value into the allowed range.</summary>
        public static int ClampPromptTimeoutMinutes(int minutes) =>
            minutes < MinPromptTimeoutMinutes ? MinPromptTimeoutMinutes
            : minutes > MaxPromptTimeoutMinutes ? MaxPromptTimeoutMinutes
            : minutes;

        /// <summary>The extension version whose "What's new" popup the user has seen (empty = never). Not shown in the
        /// settings window; the popup sets it.</summary>
        public string LastSeenVersion { get; set; } = "";

        public bool RestoreLastSession { get; set; } = true;
        /// <summary>After each turn, ask the CLI for a predicted next prompt and show it as ghost text
        /// in the empty composer (Tab takes it over). Costs one extra, mostly cached API call per turn.</summary>
        public bool PromptSuggestions { get; set; } = true;
        /// <summary>Show a Windows notification (toast) when a turn ends and whenever Claude waits for the
        /// user — a permission prompt, a question, a plan to approve. On by default (with
        /// <see cref="ToastOnlyWhenInactive"/> it stays quiet while the user looks at VS); settings window.</summary>
        public bool ToastNotifications { get; set; } = true;
        /// <summary>Only notify while Visual Studio is not the active window (the user looks elsewhere).
        /// Only meaningful with <see cref="ToastNotifications"/>.</summary>
        public bool ToastOnlyWhenInactive { get; set; } = true;
        public bool AutoAddActiveFile { get; set; } = true;
        public bool IncludeSelectedLines { get; set; } = true;
        /// <summary>Default state of the per-chat active-file reference: true = a new chat starts
        /// with the file referenced (chip on); false = it starts off and the user toggles it on via
        /// the composer chip. Only meaningful when <see cref="AutoAddActiveFile"/> is enabled.</summary>
        public bool ActiveFileOnByDefault { get; set; } = true;
        public string ThemeModeString { get; set; } = "auto";
        public string VerbosityString { get; set; } = "normal";

        /// <summary>When on, file-edit permission prompts (Edit/Write/MultiEdit) are reviewed
        /// <em>in the code editor</em> instead of via the inline diff card: the chat shows a file
        /// card, clicking it opens the file with an inline red/green diff and per-hunk Accept/Reject
        /// (partial acceptance is returned to the CLI via <c>updatedInput</c>). Off by default;
        /// toggled in the gear/appearance popover. Only takes effect in the modes that actually
        /// prompt for edits (Ask/Plan) — in Auto-accept/Bypass the CLI applies edits without a prompt.</summary>
        public bool ReviewEditsInEditor { get; set; } = false;

        /// <summary>When on, "Auto-accept edits" mode still applies every edit live during the turn,
        /// but at the <em>end of the turn</em> a list of all changed files appears above the composer.
        /// Clicking a file opens it in the same in-editor red/green per-hunk review; rejecting a hunk
        /// reverts the already-applied change on disk. The next prompt is blocked until the list is
        /// cleared (every file reviewed, or "Keep all"). Off by default; toggled in the Model·Mode
        /// popover under Auto-accept edits. Only meaningful in <c>acceptEdits</c> mode — to guarantee a
        /// pre-edit baseline it launches the CLI so edits pass through the permission hook (auto-approved
        /// there) instead of the CLI's own auto-accept.</summary>
        public bool ReviewEditsAtTurnEnd { get; set; } = false;

        /// <summary>Move chats from the history to the archive after this many days without activity; <c>0</c> = never.
        /// Always shorter than Claude Code's own <c>cleanupPeriodDays</c>, which decides when chats are deleted — what
        /// counts is <c>Core.ChatCleanupSettings.EffectiveArchiveDays</c>. Default 7.</summary>
        public int ArchiveAfterDays { get; set; } = 7;

        /// <summary>Auto-delete pasted-image files (…\CodeAstrogator\pasted) older than this many days.
        /// Runs on VS startup and whenever the settings are saved. <c>0</c> = keep forever. Default 30.</summary>
        public int PastedRetentionDays { get; set; } = 30;

        /// <summary>When on, a file snapshot ("checkpoint") is taken before every prompt and at the end
        /// of every turn, so any message can be rewound to — Claude's edits <em>and</em> whatever its bash
        /// commands and scripts changed. Snapshots live in a shadow git repo outside the project (see
        /// <c>Core/GitCheckpointService</c>); the user's own repo is never touched. Requires git on PATH.
        /// On by default (like the Claude desktop app); asked in the first-run consent popup and
        /// toggleable in the gear popover.</summary>
        public bool CheckpointsEnabled { get; set; } = true;

        /// <summary>Whether the user has answered the checkpoint question (consent popup or settings
        /// window). While false — as for the notice/update opt-ins — the consent popup is shown.</summary>
        public bool CheckpointsDecided { get; set; } = false;

        /// <summary>Auto-delete file checkpoints older than this many days (swept on VS startup and on
        /// every settings save). <c>0</c> = keep forever. Default 30 — same window the CLI uses, and
        /// possibly shorter than the chats live: snapshots cost disk space, chats barely any, so a checkpoint may expire before the chat it belongs to.</summary>
        public int CheckpointRetentionDays { get; set; } = 30;

        /// <summary>Largest file (MB) a checkpoint snapshot includes. Big binaries are what makes a
        /// snapshot expensive, and a rewind is meant for source recovery. <c>0</c> = no limit.
        /// Default 10.</summary>
        public int CheckpointMaxFileMb { get; set; } = 10;
        public const int MaxCheckpointFileMb = 4096;

        /// <summary>How <see cref="CheckpointExtensions"/> is read: <c>false</c> (default) = blacklist,
        /// those extensions are skipped; <c>true</c> = whitelist, only those are snapshotted.</summary>
        public bool CheckpointExtensionsAreWhitelist { get; set; } = false;

        /// <summary>File extensions for the checkpoint filter (normalized to lowercase with a leading
        /// dot). Persisted as a JSON array, like <see cref="AutoApprovePatterns"/>.</summary>
        public List<string> CheckpointExtensions { get; set; } = new List<string>(DefaultCheckpointExtensions);

        /// <summary>Default blacklist: build output, binaries, archives, media, captures and databases —
        /// the things that blow up a snapshot without ever being worth rewinding. Media and 3D assets were
        /// added in 1.0.1: in a Unity workspace textures (.tga/.hdr/.png/.exr), audio and .fbx were ~95 % of
        /// 9 GB of checkpoint data, while the scenes/prefabs Claude actually edits are text.</summary>
        public static readonly string[] DefaultCheckpointExtensions =
        {
            ".exe", ".dll", ".lib", ".so", ".bin", ".dat", ".zip", ".7z", ".rar", ".gz", ".tar", ".iso", ".msi",
            ".cache", ".apk", ".aab", ".pak", ".pdb", ".dmp", ".log", ".trace",
            // native libraries / packages
            ".a", ".dylib", ".aar", ".jar", ".nupkg", ".unitypackage",
            // images
            ".png", ".jpg", ".jpeg", ".tga", ".tif", ".tiff", ".psd", ".psb", ".exr", ".hdr", ".bmp", ".gif",
            ".dds", ".ktx", ".ktx2", ".webp", ".ico", ".cubemap",
            // audio / video
            ".wav", ".mp3", ".ogg", ".flac", ".aif", ".aiff", ".m4a", ".mp4", ".mov", ".avi", ".webm", ".mkv",
            // 3D / DCC
            ".fbx", ".obj", ".blend", ".max", ".ma", ".mb", ".3ds", ".dae", ".glb", ".gltf", ".usdz", ".abc",
            // fonts
            ".ttf", ".otf",
        };

        /// <summary>The default blacklist up to 1.0.0. A stored list that still equals it (the user never
        /// edited it) is lifted to <see cref="DefaultCheckpointExtensions"/> on load.</summary>
        public static readonly string[] LegacyDefaultCheckpointExtensions =
        {
            ".exe", ".dll", ".lib", ".so", ".bin", ".dat", ".zip", ".7z", ".rar", ".gz", ".tar", ".iso", ".msi",
            ".cache", ".apk", ".aab", ".pak", ".pdb", ".dmp", ".log", ".trace"
        };

        /// <summary>Lifts an untouched pre-1.0.1 default list to the current default; anything else unchanged.</summary>
        public static List<string> UpgradeDefaultExtensions(List<string> stored, bool whitelist)
        {
            if (whitelist || stored == null)
                return stored ?? new List<string>(DefaultCheckpointExtensions);
            var legacy = new HashSet<string>(LegacyDefaultCheckpointExtensions, System.StringComparer.OrdinalIgnoreCase);
            return legacy.SetEquals(stored) ? new List<string>(DefaultCheckpointExtensions) : stored;
        }

        /// <summary>Clamps the file-size limit to a sane range (negative → 0 = no limit).</summary>
        public static int ClampCheckpointMaxFileMb(int mb) =>
            mb < 0 ? 0 : mb > MaxCheckpointFileMb ? MaxCheckpointFileMb : mb;

        /// <summary>Normalizes user input ("EXE", " .Bin ") to lowercase extensions with a leading dot.</summary>
        public static List<string> NormalizeExtensions(IEnumerable<string>? items)
        {
            var result = new List<string>();
            foreach (var raw in items ?? Enumerable.Empty<string>())
            {
                var e = (raw ?? "").Trim().Trim(',', ';').ToLowerInvariant();
                if (e.Length == 0)
                    continue;
                if (e[0] != '.')
                    e = "." + e;
                if (e.Length > 1 && !result.Contains(e))
                    result.Add(e);
            }
            return result;
        }

        /// <summary>Retention-days presets offered in the settings window (0 = "Never").</summary>
        public static readonly int[] RetentionDayChoices = { 0, 7, 14, 30, 60, 90, 180, 365 };

        /// <summary>Snaps an arbitrary retention value to a non-negative day count (negatives → 0).</summary>
        public static int ClampRetentionDays(int days) => days < 0 ? 0 : days;
    }
}
