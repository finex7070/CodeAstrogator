# Implementation notes (deviations / additions vs. the plan)

Status: 2026-06-16 — v1 + numerous extensions. Spec = `docs/claude-vs-2026-plan.md`
(unchanged, Parts A/B); this document records all deviations and the current state.
The **chronological feature/version history lives in `CHANGELOG.md`** — here you only find the
current reference/architecture knowledge (protocols, design decisions, code map, roadmap).
Superseded/removed features are no longer kept around "for traceability" (that is in Git).

**Versioning:** Version in `source.extension.vsixmanifest` (`<Identity Version>`). The convention
is in **`CLAUDE.md`** (section "Versioning"): +0.0.1/prompt, +0.1.0/larger change,
Major only on request.

**Verification status (in VS 2026):**
- ✓ 2026-06-03 features verified (Remote Control E2E incl. Stop fix, Ctrl+V
  file/image, dynamic slash menu + /help, Ctx meter + /compact).
- ✓ **Permission hook Phase 1 verified in VS (2026-06-04):** "Ask" → Edit/Write/Bash trigger the
  permission card, Approve writes, Reject lets Claude re-plan; **one** card per tool call
  (permission card replaces the tool card), transition running → Diff → **✓ Applied / ✗ Failed /
  ✕ Rejected**, collapsible with chevron on the left + line numbers; read-only commands don't prompt;
  decided card survives reload.
- ⏳ **Still to be verified (2026-06-04, only build/mock checked):**
  1. **Settings via the new window**: gear → "Advanced options…"
     → window opens, all options editable (Model/Effort have moved into the popover),
     theme-consistent (Dark/Light: text + field
     backgrounds follow); "Reset to defaults" loads defaults into the form; changes apply live and
     persist (across VS restart), **Cancel/Esc** reverts, **Done/X** keeps (since 2026-10-29, see
     "Settings window layout"). On store error: ⚠ system note in the chat +
     `%LocalAppData%\CodeAstrogator\settings-error.log`.
  2. Active-file chip: name+`:lines`, truncation on long names, click = session toggle
     (struck through), disappears when the option is off.

**Defender false positive (2026-06-04, harmless):** Defender reported
`Backdoor:ASP/Dirtelti.G!MTB` on a **CLI session log file**
(`~/.claude/projects/<munged>/<id>.jsonl`) — a pure conversation transcript, **not**
code/no VSIX. The heuristic (`!MTB`) triggered on Remote-Control terms + Base64
signatures in the log. Recommendation: letting the file be removed is fine; on repetition,
add a Defender exception for `%USERPROFILE%\.claude\projects`. The VSIX itself was not
flagged.

## Getting back in (Build / Test / Install)
```powershell
# Build (ONLY VS-MSBuild — dotnet build can't handle the VSIX targets):
& "C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe" `
  CodeAstrogator.slnx /t:Restore,Build /p:Configuration=Release /m /v:m

# Tests (78 green as of the status above — pick the path matching the build configuration!):
& "C:\Program Files\Microsoft Visual Studio\18\Community\Common7\IDE\CommonExtensions\Microsoft\TestWindow\vstest.console.exe" `
  CodeAstrogator.Tests\bin\Release\net472\CodeAstrogator.Tests.dll

# Standalone app (built by the solution as well): Standalone\bin\<Configuration>\net10.0-windows10.0.19041.0\win-x64\CodeAstrogator.exe [folder]

# Install: close VS, double-click bin\Release\net472\CodeAstrogator.vsix
# (overinstalls the old version). Debugging: F5 → Experimental Instance.
# Test the UI in isolation: open WebUI\index.html in the browser (mock adapter).
# JS syntax check after each change: node --check WebUI\app.js (and WebUI\stage.js, WebUI\seasons.js, WebUI\qr.js)
```
Checked against **Claude Code CLI 2.1.178** (full re-verification 2026-06-17; earlier baseline
2.1.161/2.1.162 — re-test flags/endpoints on CLI update). **2.1.178 re-test summary:** `--effort`
values (low/medium/high/xhigh/max) ✓ unchanged; `--permission-mode` still accepts
default/acceptEdits/plan/bypassPermissions (new, unused: `auto`, `dontAsk`) ✓; `/usage` report text +
`ParseUsageText` regexes ✓ unchanged (`num_turns:0`, no cost); MCP permission protocol ✓ unchanged
(`protocolVersion 2025-11-25`, tools/call arg **`input`**, allow needs `updatedInput`); AskUserQuestion
✓ routes through the hook (deny+message feeds the answer back); `slash_commands` ✓ still a JSON string
array (now **28** entries, skills listed first → see "Slash commands" popover-scroll fix). **One change
found & fixed:** the MCP tool-call **timeout deliverer** — the config `timeout` field now takes
**precedence** over `MCP_TOOL_TIMEOUT` (see "Prompt timeout too short").

**CLI 2.1.263 spot re-verification (2026-09-10, driven by "no end-of-turn review any more"):** the whole
permission-hook path is ✓ **unchanged and healthy** — a stand-in server replaying `McpPermissionBridge`
byte for byte (`X-Auth`, `protocolVersion 2025-11-25` echoed, tools/call arg **`input`**, allow with
`updatedInput`, result delivered as an **SSE** `data:` event after keep-alives) was accepted by the CLI,
and `Edit`/`Write` still reach the hook when `--permission-mode` is **omitted** (the mode
`MapPermissionMode` returns for "Review edits at end of turn"). The **pre-edit baseline guarantee also
still holds**: measured at `tools/call` time, `old_string` was still on disk and the new text was not
(the CLI really does block on our reply before writing). One change to know about:
- **`--permission-mode` choices were renamed/extended:** now `acceptEdits | auto | bypassPermissions |
  manual | dontAsk | plan`. **`default` is gone; the old "ask" is `manual`, and omitting the flag now
  resolves to `auto`** (or to whatever `permissions.defaultMode` in `~/.claude/settings.json` says).
- **`auto` mode consults `--permission-prompt-tool` only when the MODEL decides to — this broke the
  end-of-turn review (2026-09-10).** Measured in the same project, with the same flags, `--permission-mode`
  omitted and the hook wired, changing **only the model**: `--model claude-haiku-4-5` → hook called for
  `Edit`; `--model claude-opus-5 --effort high` → `initialize` + `tools/list` only, **no `tools/call`**,
  and the edit applied anyway. So "omit the flag ⇒ every edit reaches the blocking hook" — the assumption
  the whole baseline capture rests on — is **no longer true**, and with Opus 5 the review silently had
  nothing to build from. `--permission-mode manual` + Opus 5 ✓ calls the hook. Same trap for plain
  **"Ask before edits"**: on `auto` the CLI may apply an edit without ever prompting.
- **Therefore the ask-mode value is now passed explicitly — and probed, not assumed.** No single literal
  works on both versions (2.1.178 has no `manual`, 2.1.263 has no `default`), so
  **`ClaudeCliCapabilities`** runs `claude --help` **once per executable** (cached, hidden process, same
  shape as `ClaudeUsageClient` so no console flash), parses the `--permission-mode` choice list and
  yields `AskPermissionModeArg` = `"manual"` when offered, else **null** (omit the flag = the old
  behaviour, which is correct on those CLIs). `ClaudeSessionService` resolves it before mapping the mode
  and `MapPermissionMode` returns it for both the review case and UI "ask". **A failed probe is not cached
  (2026-12-22)**: it is retried once, then the last good result for that exe is used (`IsFallback`). It used to be
  cached as "unknown" and omit the flag, i.e. "Ask before edits" silently ran in `auto` until VS restarted.
  `Known = false` (mode list not readable — not the same as an old CLI without `manual`) now passes `manual`
  anyway: asking is what the user chose, and a CLI that rejects the value fails visibly. `OnOptionsChanged` invalidates the cache (the exe path may
  have changed). Covered by `CliCapabilitiesTests` (both help shapes + unreadable output).

## Structure / code map
- By request, **everything in one project** (`CodeAstrogator.csproj`) instead of the four
  projects named in the plan. Tests separately in `CodeAstrogator.Tests` (xUnit, net472, NDJSON fixtures).
- `Core/` (UI-free, testable):
  `NdjsonParser` (stream-json → domain events), `ClaudeEvents` (event types),
  `ClaudeCliProcessHost` + `IClaudeProcessHost` (one `claude -p` process per turn, prompt via stdin),
  `ClaudeSessionService` (turn orchestration, --resume, retry, Ultracode injection),
  `ModelCatalog` + `ClaudeModelCatalog` (models.json defaults + local cache + CLI probe, see
  "Model catalog / CLI model probe"),
  `ClaudeExecutableLocator` (CLI discovery + auth probe), `ClaudeUsageClient` (limits/plan),
  `WorkspaceFileLister` + `WorkspaceFileSearch` (@-mention search), `FileReferenceResolver` (file links in answers),
  `ChatModeSettings` (a tab's model and mode), `IPermissionBridge` + `McpPermissionBridge`
  (in-process MCP server for `--permission-prompt-tool`, Phase 1, see "Permission hook"),
  `CliSessionReader` (CLI session discovery + transcript import, see "Remote Control";
  the live mirror is `RemoteTranscriptMirror`, a prompt on its way to the remote session `RemotePromptQueue`),
  `EditReview/TurnReviews` ("Review edits at end of turn" of one tab), `IChatTab` (what those parts need from the tab),
  `CliStart` (starts the CLI, also as an npm `.cmd` shim — see "Starting the CLI"), `NetworkPaths` (UNC/device paths),
  `EnclosingGitignore` (ignore rules above the solution folder, for the checkpoints),
  `GitCheckpointService` (shadow-repo file checkpoints per turn + rewind, see "File checkpoints / rewind"),
  `CliCommandRunner` + `ClaudePluginClient` + `ClaudeMcpClient` + `SkillCatalog` + `ClaudeSettingsFiles`
  (plugins/skills/MCP management, see "Plugins, skills & MCP panel"), `ToastContent` (notification texts),
  `ClaudeAuth` + `ClaudeLoginProcess` (sign-in through `claude auth …`, see "Sign-in").
- `Bridge/ManagementPanel.cs` — host side of the plugins/skills/MCP panel (`manage.*`).
- `Bridge/AuthController.cs` — sign in / out, account state (`auth.*`).
- `Bridge/WebViewBridge.cs` — the chat host: §3 message contract host-side, thread marshaling, everything the
  chat tabs share; `Bridge/ChatSession.cs` — one chat tab (nested `WebViewBridge.ChatSession`, see "Chat tabs").
- `Bridge/RemoteControl.cs` — Remote Control of one tab: start, adopt, prompts, import at the end. Split out of `ChatSession`
  together with `Core/EditReview/TurnReviews` on 2026-12-22 (4,360 → 3,240 lines). Both see the tab only through a small
  interface (`IRemoteControlHost`, `ITurnReviewHost`, both on `Core/IChatTab`) and the CLI / editor through
  `RemoteControlCli` / `ITurnReviewEditor`, so they are tested without VS (`RemoteControlTests`, `TurnReviewsTests`).
  They have no thread checks of their own: `ChatSession` checks in the interface members that need the UI thread.
- `Bridge/ChatSharing.cs` — the same chats in several windows (`Core/ChatClaim`, `Core/DataLock`, see "One data folder").
- `Services/` — `ThemeService` (VS colors → CSS vars), `SessionHistoryStore`
  (JSON persistence), `ActiveDocumentTracker` (`IVsMonitorSelection` → active editor file),
  `WindowsToastNotifier` (Windows notifications, see "Windows notifications (toasts)"; texts in `Core/ToastContent`).
- `ToolWindows/` — `ClaudeChatWindow(Control)` (WebView2, virtual host `codeastrogator.local`).
- `Options/AstrogatorOptions.cs` — in-memory snapshot of the Unified Settings (CLI path, model,
  Effort, Theme, Verbosity, Restore last session, AutoAddActiveFile, IncludeSelectedLines,
  ActiveFileOnByDefault, the three repo-fetch opt-ins);
  definitions in `CodeAstrogatorExtension.cs` (see "Unified Settings").
- `WebUI/` — index.html / app.css / app.js / stage.js / seasons.js / qr.js (dependency-free; mock adapter when the
  host is missing; qr.js = own QR encoder for the remote link).

## Standalone app and the host layer (2026-12-23)
The same chat as a Windows program without Visual Studio, plus one release workflow for both.

**Shared code, two hosts.** `Bridge/ChatHost` is the program around the chat as the bridge sees it: workspace, theme, editor,
window, updates. It also holds the settings logic that used to live in the package. `Services/VsChatHost` is the extension's
implementation (the code moved there unchanged from `CodeAstrogatorPackage`, `WebViewBridge` and the document tracker);
`Standalone/StandaloneHost` is the app's. In the bridge the field is still called `_package`, to keep the diff small.
- `Standalone/CodeAstrogator.Standalone.csproj` (net10.0-windows, WPF) **links** the shared files. Never copy one. New files in
  `Core/`, `Bridge/`, `Options/` and `Services/` are picked up by glob; one that needs Visual Studio goes to `Services/Vs*.cs`
  (excluded there) or into the csproj's `Exclude`.
- `Standalone/VsShims.cs` rebuilds the few VS types the shared code uses by name (`ThreadHelper`, `DialogWindow`, `VsBrushes`,
  `VsResourceKeys`), so the shared files need no `#if`. `Microsoft.VisualStudio.Threading` is a normal package and works
  without VS. The only `#if` is in `WindowsToastNotifier`: .NET 5+ has no built-in WinRT, the types come from
  `Microsoft.Windows.SDK.NET`.
- `Core/AppInfo`: the program's name in texts and the data folder. Both programs use the same one (see
  "One data folder"). Use `AppInfo.DataDir`, never the folder name.
- The page gets `hostName` and `hasEditor` with `session.init`. Without an editor it hides both edit reviews and "Insert into
  editor"; `ChatHost.ReviewEditsInEditor/-AtTurnEnd` are off there, whatever is saved.
- The app's window has no controls of its own: the folder menu is the "Workspace" section at the top of the gear popover. Contract:
  host→web `folder.state { folder, recent[] }` (on `ready`, after a switch and on `folder.refresh`; the extension never sends it,
  so the page shows no section there), web→host `folder.open { path }`, `folder.change` (the start page), `folder.newWindow`,
  `folder.reveal`. Ctrl+O and Ctrl+Shift+N are handled by the page (by WPF only on the start page).
- Debug builds take another data folder from the `CODEASTROGATOR_DATA` environment variable — use it for tests. With
  `CODEASTROGATOR_AS_VS=1` the app plays the extension (own browser folder, no `FolderClaim`): two windows on one folder.
- Settings: `AstrogatorSettingsStore` works on an `ISettingsBackend` (`JsonSettingsBackend`: `settings.json`, for both
  programs; `VsSettingsBackend` is only read once, for the import).

**The app.** One process per window, one window per folder (`FolderClaim`, a named event). The
extension does not take part in that: it may have the same folder open. Files open through `EditorCommand` (setting "Your editor"; default VS Code, else Notepad): started
directly, never through a shell, and `.cmd`/`.bat` are refused, because the file name comes from the model.

**Installer and updates (Velopack).** The package id `CodeAstrogatorApp` is also the install folder under `%LocalAppData%`, and
uninstalling deletes that folder: it must never be the name of a data folder. An update is downloaded in the background and
installed when the **last** window closes, or by "Restart now", which refuses while another window is open (installing ends every
process of the program). Auto-apply on start is off for the same reason. Checked on 2026-12-23 with local 2.0.1 → 2.0.2 packages:
install, banner, restart with the same folder and chat, two windows, portable build, uninstall (chats stay). **Not checked yet:**
the download from a real GitHub release (needs two releases that contain the app). Nothing is signed, so SmartScreen warns.

**Release (`.github/workflows/release.yml`).** A tag `v<version>` on `main` builds and tests the extension, builds the app and
publishes both in one release; the text is the version's CHANGELOG section. It fails when the tag, the manifest version or the
changelog don't fit together. The release stays a draft until all files are attached, because both updaters read
`/releases/latest`. `releases.win.json` and the `.nupkg` must keep their names (the app's updater reads them). Keep `VPK_VERSION`
in step with the Velopack package. A push that changes the workflow file runs everything except the release.

**Visual Studio Marketplace (job `marketplace`, 2.0.2, user request).** After the GitHub release, the action
`madskristensen/publish-marketplace` (pinned to a commit) uploads the same `.vsix`. This is *Trusted Publishing* (Microsoft, October 2026): the job proves its repository and workflow to the
Marketplace, so there is **no token or secret** — don't add a personal access token. It needs a policy once, at
marketplace.visualstudio.com/manage → publisher CodeAstrogator → Trusted Publishing: owner `finex7070`, repository
`CodeAstrogator`, workflow `release.yml`, no environment. Renaming the workflow file or the repository breaks it.
- `vs-publish.json` describes the store page. `publisher` + `internalName` (`CodeAstrogator.code-astrogator`, the address of the
  listing) must stay as they are, or it is no longer the same listing. Its editor schema rejects the hyphen; the store has it.
- The upload takes the page text from `marketplace-overview.md` and name, description and tags from the vsixmanifest, so
  change those files and not the page in the browser.
- The GitHub release is already out at that point. If the job fails for a reason outside the repository (e.g. the policy):
  "Re-run failed jobs". If the files are wrong: fix them on `main`, then Actions → Release → "Run workflow" on `main` with the
  Marketplace box ticked. That builds `main` with its current version and uploads only to the Marketplace.
- **`<Tags>` in the vsixmanifest are separated with semicolons** (each at most 50 characters). The first real upload (2.0.2,
  2026-12-23) failed with `VsixPub0023` because the list had commas and counted as one tag; the `check` job now looks for it.
  The tags are the ones that were on the store page before.
- **Not `VsixPublisher.exe -oidc` from the runner's Visual Studio:** 18.13.1091 gets its credential, but every upload then fails
  with `VS30063: You are not authorized` (second attempt on 2026-12-23; madskristensen/publish-marketplace#4). The native
  `-oidc` of 18.12.1606 fails earlier (microsoft/vsmarketplace#2310). The action does the exchange itself and uploads with 18.12.1606.
- The tool checks tags and texts only after it has the GitHub identity, so a local run with `-oidc` does not show such errors.
  Limits: name 80, description 280, 3 categories.

## One data folder (2.0.3, 2026-12-23)
User request: extension and app share chats and settings. Both use `%LocalAppData%\CodeAstrogator`: history, archive, checkpoints,
`settings.json`, pasted images, fonts, model cache. Separate are only the browser folder (`WebView2` / `WebView2.App` — its processes
belong to one program; dismissed announcements live there, too) and the Windows notification id. A chat belongs to a **folder**: the
app has to open the folder of the solution, not one above or below it.

**Several windows, one history file.** Every window holds all chats of its workspace, so none may write just what it holds.
- `SessionHistoryStore` remembers a fingerprint per chat of what the file held when it last read or wrote it. `Save` first merges
  what is in the file now (`TakeOver`/`Merge`): changed there only → taken over; changed here only → stays; both → the later one;
  missing there → archived or deleted, unless something new happened here. A chat Claude is working on here (`IsWorking`) is never touched.
- A new chat changes its id when Claude Code gives it one; the other window recognizes it by its first message (`RenamedTo`).
- File format 3. Versions up to 2.0.2 write format 2 and **overwrite what others have saved**. A window that finds format 2
  puts its own chats back, never takes a missing chat for deleted, and warns once.
- The strip (which chats are in the header) belongs to the window; the file has that of the last one that saved.
- `DataLock` (named mutex per data folder) covers every read-change-write of shared files: history, archive, retention.
- `Bridge/ChatSharing.cs` looks every 2 s whether the files have a new time stamp, and shows changes (chat, lists, settings).

**One window works in a chat at a time** (`ChatClaim`, a named event per chat id; Windows drops it when the process ends, so a crash
leaves nothing behind). Taken for a turn, background tasks, a queued prompt, a rewind and Remote Control; given back about two
seconds after the work has ended and been saved. The other windows get `chat.elsewhere { on }` (also `elsewhere` in `session.init`):
Send is off, a hint says why, the prompt suggestion is hidden, the tab shows the working mark. If both send at the same moment, one gets its prompt and attachments
back into the input. Turns always continue the saved session id, so the CLI goes on in the same conversation.

**Settings.** One `settings.json`; "Settings and several VS windows" applies to all windows, and changes are now taken over within
two seconds (not while the settings window is open). On its first start the extension imports what was set in Visual Studio's store
(`SettingsImport`, marker `ImportedFromVisualStudio`); those values win over the app's. The old store stays as it is.

**The app's former folder** `CodeAstrogator.Standalone` (2.0.2 only) is copied in on the first start (`Standalone/FormerDataFolder`);
what is there already stays. The old folder is a backup and is deleted 30 days later (`moved.txt` has the date). If both programs had checkpoints
of the same folder, the extension's stay: two shadow repos cannot be combined, so the app's old chats lose their rewind buttons.

Tested: `SharingTests`; two real windows with a fake CLI (take over, lock, go on in the same session, both at once, theme,
restart); the move with a copy of real data (101 chats, none lost). Jan checked the extension in Visual Studio
next to the app with a real chat (takeover, lock) and the approval cards in the app.

## Notice/announcement + update banner (2026-06-10, generalized + remote-gated + update check 2026-06-16)
- **What:** Generic notice bar **below the header** (`#notice-banner` in `index.html`,
  `.notice-banner` in `app.css`): info icon + title + Markdown content + ✕ button. **Content and
  on/off come from a file delivered via GitHub raw** — no longer hardcoded.
- **notice.json (repo root, delivered via GitHub raw) — two blocks, `extension` and `standalone`, with the same 5 values:**
  - `enabled` (bool) — master switch.
  - `from` (ISO date+time or empty) — from when to show.
  - `to` (ISO date+time or empty) — until when to show.
  - `title` (**plain text**, rendered bold).
  - `content` (**Markdown** — links etc. via `renderMarkdown`).
  **Editing this file + pushing to `master`** shows/changes/hides the banner in all
  installed extensions — **without a VSIX release**. URL hardcoded as `NOTICE_SOURCE_URL` in `app.js`
  (`raw.githubusercontent.com/finex7070/CodeAstrogator/master/notice.json`; raw sends
  `Access-Control-Allow-Origin: *`, CORS fetch ok). There is **no** bundled notice.json anymore.
- **Per program (2.0.2, user request):** each program shows only its own block (`noticeForHost` in `app.js`); a missing block
  or `"enabled": false` = nothing. The same announcement in both = the same text in both blocks.
  **Extensions up to 2.0.1 read the five values from the top level of the file**, so with the two blocks they show nothing. To
  reach them as well, repeat the values at the top level; newer versions ignore them there.
- **Update banner (parallel, 2026-06-16):** Second, independent banner (`#update-banner`, class
  `notice-banner update-banner`) **directly below** the announcement banner — **both visible at the
  same time**. Source: **GitHub Releases API** (`UPDATE_SOURCE_URL` =
  `api.github.com/repos/finex7070/CodeAstrogator/releases/latest`; CORS-capable, the WebView sets its own
  user agent, 3-h throttling keeps us under the 60/h limit). `/releases/latest` = the newest
  **non-draft/non-prerelease**; we use `tag_name` (= version, leading "v" is stripped)
  and `html_url` (release page). `app.js` compares `tag_name` against the **installed** version
  (`appVersion` from `session.init`) via `isNewerVersion` (numeric, dot-separated); if remote is **truly
  newer** → banner "Update available — Version X.Y.Z … [View release ↗]" (link → system browser).
  The host reads the installed version from the deployed `extension.vsixmanifest` (`Identity/@Version`,
  `GetInstalledVersion()`, cached). **Releases:** upload the build + tag = version (e.g. `0.4.0` or
  `v0.4.0`) → as soon as the version is > the installed one, the banner appears.
- **Repo configurable (build time):** The GitHub `owner/repo` (+ `noticeBranch`) is in
  **`WebUI/config.js`** (`window.CPFC_CONFIG`), which is loaded in `index.html` **before** `app.js`. `app.js`
  builds `NOTICE_SOURCE_URL`/`UPDATE_SOURCE_URL` from it (fallback = `finex7070/CodeAstrogator`/`master`,
  if config.js is missing, e.g. browser isolation test). **Only changeable before the build** (it is bundled
  into the VSIX; no runtime/settings override) → change, rebuild, reinstall.
- **Phrases in config.js:** `CPFC_CONFIG.workingPhrases` and the other lists of the astronaut (see "Rocket stage"). `stage.js` filters out empty/non-string entries and otherwise uses the fallback `["Working…"]`
  (if config.js is missing/empty). Editable like the rest of the config: before the build.
- **Opt-in / consent (privacy) — one popup for every opt-in:** Every repo fetch is a network call →
  **gated**. Persisted in `AstrogatorOptions.NoticeFetchEnabled`/`NoticeFetchDecided`,
  `UpdateCheckEnabled`/`UpdateCheckDecided`, **`ModelCatalogFetchEnabled`/`ModelCatalogFetchDecided`**
  (model list, 2026-09-23) and `CheckpointsEnabled`/`CheckpointsDecided` (local only). As long as
  **one** is not yet decided, `app.js` shows **one** in-window consent popup
  (`.modal-backdrop`/`.modal`) when the window opens, with **four checkboxes** (Announcements +
  Updates + Model list + Checkpoints) + "Save". Answer →
  **`consent.set {noticeEnabled, updateEnabled, modelsEnabled, checkpointsEnabled}`** (web→host) →
  sets each enabled + every decided=true. **Adding a new opt-in therefore re-opens the popup once for
  existing installs** — that is the intended upgrade path (`…Decided` defaults to false). Also
  changeable in the **settings window** (three checkboxes under "Announcements & updates" plus the
  checkpoint one); Save sets decided=true and pushes **`banner.settings`** (host→web, via
  `OnOptionsChanged`/`SendBannerSettings`) → banners are loaded/hidden live, and `SendModelCatalog`
  re-runs with the new consent.
- **Load logic (`app.js`):** `applySessionInit` → `evaluateBanners({notice*, update*, appVersion})` (once
  per window load, flag `bannersEvaluated`): one not decided → consent popup; otherwise, depending on opt-in,
  `loadNotice()` and/or `loadUpdate()`; **disabled → no fetch at all, no display at all.**
- **Fetch policy + cache (shared, `fetchThrottledCached`):** Cache in **`localStorage`** (persisted via
  a fixed WebView2 UserDataFolder): `cpfc.notice.*` resp. `cpfc.update.*` (`.cache` = last success, `.lastFetch`
  = ms timestamp of the last **attempt**). Fetch only if **≥1 h** (`MIN_INTERVAL`) since the last attempt
  (timestamp set **before** the attempt → failures throttled too). Success → cache + render. **Failure
  → render from cache; no cache → nothing.** Retry on the next open (1-h throttled).
- **Behavior:** Banners are `hidden` by default in the HTML. ✕ (`#notice-close`/`#update-close`) sets
  `hidden` — **only for the session, no persistence**; re-evaluated on the next open.
- **External link:** `ClaudeChatWindowControl` now registers `core.NewWindowRequested`
  (`OnNewWindowRequested`) → `target="_blank"` links (banner **and** rendered Markdown links) open
  in the **system browser** (`Process.Start`, `UseShellExecute=true`; http/https only) instead of in a
  bare WebView2 popup.

## Auto-update (2026-10-02, `Core/ExtensionUpdater`)
- **Why:** Visual Studio's own extension updater only picks up a new Marketplace version once the
  Extensions dialog has been opened (and then not while a VS update is pending) — installs lagged behind.
- **On by default (user's call, 2026-10-02):** `AutoUpdateEnabled` defaults to **true** and is
  **pre-ticked** in the consent popup (5th row) — but nothing is fetched, staged or installed until
  `AutoUpdateDecided` is set (popup answered or settings saved): `RunAutoUpdateCheck` and the package's
  shutdown hook both require it, so no download starts behind a not-yet-answered first-run popup. Settings
  window: indented under "Notify me about new versions". Adding the option re-opens the consent popup once
  for existing installs (as intended).
- **Check + stage (host, off the UI thread):** on window open, after a consent answer, after an options
  change and on the settings window's update "Check now" (forced): `GET api.github.com/repos/<repo>/releases/latest`
  (repo from `WebUI/config.js`), throttled to **3 h** (`updates\state.json`). Newer than installed **and**
  a `.vsix` asset attached ⇒ download to `%LocalAppData%\CodeAstrogator\updates\CodeAstrogator-<v>.vsix`
  and **verify**: the package's `extension.vsixmanifest` must carry the installed extension's **Identity Id**
  and **exactly the release's version** — otherwise it is deleted and nothing is staged. Success ⇒
  `updates\pending.json` + host→web `update.staged` ⇒ banner "Update ready — installs when you close Visual
  Studio [Restart now] What's new ↗" (it owns the update banner; the WebUI's own release check no longer
  overwrites it). Measured against the real `v0.8.2` release: 0.9 s, 771 887 bytes, identity verified;
  a wrong id is rejected and cleaned up.
- **Install (only possible once VS is gone — a loaded extension cannot be replaced):** the package hooks
  `DTEEvents.OnBeginShutdown`; with auto-update on and a pending update newer than installed it starts
  `powershell.exe -WindowStyle Hidden -File updates\install-update.ps1` (the script is written from
  `ExtensionUpdater.HelperScript`): waits for **this** devenv PID to exit, then runs
  `<IDE>\VSIXInstaller.exe /quiet /instanceIds:<id> /logFile:"…\vsixinstaller.log" "<vsix>"` — switch syntax
  verified against VSIXInstaller 18.10 (it echoes its parsed command line and usage into the log; exit 2001 =
  bad command line). The instance id comes from `vswhere -all -prerelease -format json` by matching the
  running `devenv.exe` path against `installationPath` (this machine: `d0daee8a` = VS 2026, `c71b4c8f` =
  VS 2022) — only the running instance is updated. Same identity id ⇒ also replaces a Marketplace install.
  Exit code goes to `updates\install.log`; `pending.json` is left in place.
- **Progress window (user feedback after the first real test: "no window that shows the update is
  done"):** once devenv has exited, the helper shows a small WinForms window (the PowerShell console stays
  hidden): "Installing the Code Astrogator update to version X …" with a marquee bar → on exit code 0 "Code
  Astrogator X is installed. You can start Visual Studio again." (or "… Starting Visual Studio …" for
  "Restart now"), auto-closing after 8 s; on failure the exit code, "tried again the next time you close
  Visual Studio" and the `vsixinstaller.log` path, staying up until OK. VSIXInstaller is started with
  `-PassThru` (no `-Wait`) and polled by a WinForms timer; `$p.Handle` is touched right after the start —
  without it `ExitCode` is empty once the process has ended. No WinForms ⇒ silent install as before. All
  three states were captured from a run against a fake installer.
- **Next start:** `TakeAppliedUpdate` — pending version == installed ⇒ system note "Code Astrogator was
  updated to X." + cleanup; still newer (install failed) ⇒ banner again, retried at the next close.
- **"Restart now":** web→host `update.restart` ⇒ `pending.Relaunch = true` + `DTE.ExecuteCommand("File.Exit")`
  (unsaved files are prompted for as usual); the helper starts devenv again after installing.
- **Verified:** unit tests (parse, version compare, identity, rejection, throttle, no re-download,
  announce-once, helper args); real GitHub download + verification; the helper script with a fake devenv
  (waited 4 s, then called the installer with correctly quoted paths containing spaces) and a fake installer.
  **Real end-to-end test passed (2026-10-02, user):** a 0.8.1 test build updated itself to the published
  0.8.2 on closing VS — so the `OnBeginShutdown` hook, the helper surviving devenv's exit and the quiet
  VSIXInstaller run all work. Test recipe: build with a manifest version below the latest release
  (`bin\AutoUpdateTest\`), install into VS 2026 only, answer the consent popup with auto-update ticked, wait
  for the "Update ready" banner, close VS.
- **Open / known:** cancelling the save prompt after "Restart now" leaves `Relaunch` set — the next normal
  close then restarts VS after installing. Unsigned VSIX (as published) installs fine per-user.

- **Withdrawn release (2026-12-22):** a staged version that is newer than GitHub's latest release was taken back → it is
  deleted (`StageResult.Withdrawn`) and `update.staged` with an **empty version** hides the banner. No answer from
  GitHub (offline, rate limit) changes nothing.

## Settings window layout (2026-10-02)
- Every block is a **card** (`Section(title, params UIElement[])` in `AstrogatorSettingsWindow`): bold
  title, 1 px rounded border in `VsBrushes.ToolWindowBorderKey`, 12 px padding, 12 px gap below.
- **Three columns (2026-10-29)** — two had grown taller than the screen (Fonts section) and needed scrolling:
  **left** Claude CLI · Appearance · Fonts · History & storage; **middle** Permissions · Behavior ·
  Announcements & updates; **right** Checkpoints (rewind) alone (the tallest block). Width
  `min(1340, work area − 40)`, height still `SizeToContent` capped to the work area (scrolls only past it).
- **Theme + transcript verbosity are no longer in the window** (2026-10-29) — they live in the gear popover
  only (they were in both). The window carries them over from the live options like the other
  popover-managed values (model·mode, accent, syntax theme); the section is now just "Appearance".
- **Live apply (2026-10-29)** — no Save button any more: every change applies right away
  (`ScheduleApply` → 350 ms `DispatcherTimer` → `ApplyAndPersist(preview: true)` →
  `CodeAstrogatorPackage.UpdateOptions(o, preview)`: copied, persisted, `OptionsChanged` raised), so fonts
  and colors can be tried out in the chat while the window is open (modal, but the WebView keeps rendering).
  Text fields (exe path, prompt timeout, MB limit, a typed hex color) apply on **Enter / leaving the field**
  and only when their text was edited; DataGrid rows after the cell edit (no `CommitEdit` during a preview —
  it would end the edit under the cursor). **Held back while previewing** (`preview: true` →
  `CodeAstrogatorPackage.OptionsPreview`): the retention cleanup (a dropdown passing "1 day" must not delete
  history) and `CustomFontStore.DeleteUnused` in `SendFontState` (a removed font must survive a Cancel).
  **Buttons:** "Reset to defaults" (loads the defaults, applied live) · hint "Changes apply right away." ·
  **Cancel** (Esc) = `RevertAndClose` → `UpdateOptions(_original)` with the `SnapshotOptions()` copy taken at
  open (fonts imported meanwhile become unreferenced and are deleted) · **Done** (Enter) and the window's
  **X** keep the changes: the final `ApplyAndPersist(preview: false)` on `Closed` flushes open edits and runs
  what was held back — only if something was changed (`_dirty`), so opening + closing does not mark the
  consent options as decided.
- "Update ready" banner order: text · "What's new ↗" · **Restart now** last (it closes Visual Studio).

## Manual "Check now" (settings window, 2026-10-02)
- **What:** a "Check now" button on the right of each of the three "Announcements & updates" options, with
  a result line below it (`WithCheckNow` in `AstrogatorSettingsWindow`). The check runs **regardless of
  the checkbox** — the click is the consent for that one request.
- **Flow:** window → `CodeAstrogatorPackage.RequestManualCheck(kind)` → `ManualCheckRequested` (handled by the
  chat bridge; returns false when no chat window is open → "Open the Code Astrogator chat window first") →
  result via `ReportManualCheck` → `ManualCheckCompleted` → window (marshalled onto its dispatcher; the
  settings dialog is modal, its nested loop keeps the WebView and JTF switches running).
  - `notice` / `update`: the bridge posts `check.run`; the WebUI owns those fetches (URL, cache,
    rendering), so `runManualCheck` fetches past the throttle, updates the localStorage cache + the
    banner (`renderNotice`/`renderUpdate` now return whether they showed something) and answers
    `check.result`. Messages: "No current announcement." / "Announcement found: “…” — shown at the top of
    the chat." / "Up to date — the latest release is X, you have Y." / "Version X is available (you have
    Y) — shown at the top of the chat." / "Could not reach GitHub …".
  - `models`: host-side `RefreshAsync` with `ModelCatalogContext.ForceRemoteFetch` (ignores the 12 h
    throttle, the opt-in and the per-session "already swept" shortcut), then posts `models.list`;
    `ModelCatalogReport.Describe` builds the line, e.g. "Fetched the latest list from GitHub · 10 of 11
    models available · not yet supported by your CLI 2.1.280: Sonnet 5.5 (hidden until you update the
    CLI)". New models are probed as usual; already-checked ones are not re-probed (results are exact per
    CLI version).
- **Timeout:** the button frees up after 90 s without an answer ("No answer from the chat window").
- **Pitfall (fixed 0.8.3, user report "stuck on Checking…"):** the settings window used to be opened
  *inside* the `WebMessageReceived` handler (`options.open` → `OpenOptions()` → `ShowModal()`). WebView2
  does not re-enter its event handlers, so while that modal loop ran, **no further page → host message was
  delivered** — the banners' `check.result` sat in the queue until the window closed, while the host-side
  model check worked. `options.open` now opens the window after the callback returned
  (`SwitchToMainThreadAsync(alwaysYield: true)`). **Rule: never run a modal loop inside a WebView2 event
  handler if anything in it needs messages from the page.**
- **Verified:** model check end-to-end against GitHub + CLI 2.1.287 (3.8 s, "11 of 11 models available ·
  all supported"); banner checks against the live GitHub endpoints through a fake host page (both "up to
  date" and — with a faked older installed version — "Version 0.8.2 is available" + banner). The WPF
  layout of the window itself was only built, not looked at.

## Tasks banner (2026-06-24)
- **Moved above the composer (2026-10-28, user request):** the live lists now sit together above the input in a
  fixed order — `#tasks-banner` (a card like the others, no longer a `notice-banner`), `#bg-tasks` (background
  tasks), `#agents-running` (subagents), then the edit review and the composer. The top slot below the header is
  now the Remote Control banner.
- **What:** A third banner below the header (`#tasks-banner`, class `notice-banner tasks-banner`)
  that aggregates the CLI's **`Task*` tool calls** into a live, collapsible checklist (☐ pending /
  ◐ in_progress / ☑ completed + a done/total count) so a long multi-step turn can be followed at a
  glance without scrolling the individual tool cards. The cards still render as normal in the
  transcript — the banner is an additive summary.
- **Pure web-side — no new host↔web messages.** Driven entirely by `app.js` off the existing
  `tool.use` / `tool.result` stream and the `transcript.load` history (`role:"tool"` records).
  Nothing changed in the Bridge/Core.
- **Tracking (`app.js`):** `trackTaskTool(name, id, input)` dispatches `TaskCreate`→`taskOnCreate`,
  `TaskUpdate`→`taskOnUpdate`. State lives in `state.tasks` (`[{id, subject, activeForm, status}]`).
  - **Id mapping:** `TaskCreate` input has **no** id, so a task gets a **provisional sequential id**
    (`taskSeq`, matching the CLI's 1-based numbering); on its `tool.result` (`reconcileTaskId`) the
    real id is parsed from the summary text **`Task #N created…`** and overwrites the provisional one
    (so deletions/resumes can't desync the `taskId` mapping). History has no result text → the
    sequential id stands (correct in the common, no-deletion case).
  - `TaskUpdate` (`input.taskId` + `status`/`subject`/`activeForm`) updates the matching row; an
    update for an unseen task (truncated history) **synthesizes** a row; `status:"deleted"` removes it.
  - In_progress rows show `activeForm` (falls back to `subject`); others show `subject`.
- **Lifecycle — one list per turn (2026-06-24):** A task list belongs to **one turn**. When a turn
  ends (`turnResult` sets `taskBatchClosed=true`), the **next `TaskCreate` clears the previous,
  worked-through list and starts a fresh one** instead of appending — so each follow-up prompt shows
  *its own* list, not an ever-growing pile. Mere `TaskUpdate`s (no new create) keep updating the
  current list, and additional `TaskCreate`s **within the same turn** still append. `resetTasks()`
  (from `applySessionInit` / `loadTranscript`) clears everything for a new/loaded chat. ✕
  (`#tasks-close`) dismisses **for the session** (`state.tasksDismissed`); a **new `TaskCreate`**
  re-shows it (status updates do **not** un-dismiss). Head row toggles `.collapsed` to fold just the list.
- **History = no banner (2026-06-24):** The tasks banner is a **live-turn aid only**. Reopening a
  chat (`transcript.load`) does **NOT** rebuild it — `renderHistoricMessage` deliberately skips
  `trackTaskTool` for historic `tool` records, and `loadTranscript`'s `resetTasks()` leaves the banner
  empty. (Live tracking runs solely from `toolUse` / `toolResult`.)
- **Mock:** `WebUI/index.html` (browser isolation) simulates a 3-task `TaskCreate` burst + a
  `TaskUpdate` walk (in_progress → completed) so the banner can be verified without VS.

## Open items / Roadmap (from plan §A8 + findings)
1. **MCP permission bridge + inline diff review** — **Phase 1 implemented** (standard chat card,
   allow/deny), still to be verified in real VS. **Phase 2/3 open** (extended editor inline
   diff per hunk, pulls in #3 `updatedInput`). Details see section "Permission hook &
   inline diff review". `Core/McpPermissionBridge` is live; `IPermissionBridge` is no longer a stub.
2. ~~Persistent bidirectional CLI mode~~ — **dropped in 0.8.0** (implemented, then removed: no
   measurable benefit, a second code path through every turn). See section "Persistent CLI mode —
   REMOVED".
3. `updatedInput` (edit the diff before approve) — **redeemed with #1 (extended mode)**.
   Remaining open: multi-tab, context injection of the active editor.
4. Remote Control expansion (optional): worktree spawn mode (`--spawn worktree`),
   show remote sessions in the history already **during** the run.
   (Context window model-dependent instead of fixed 200k: done 2026-10-28, see `context.usage`.)
5. ~~**Plugin & skill management**~~ — **done in 1.3.0** (panel: installed / discover / skills / marketplaces, all through
   `claude plugin …`, plus MCP servers via `claude mcp …`) — **next**; plan in `docs/plugins-skills-plan.md` (2026-11-06).
6. ~~**Multiple sessions as tabs**~~ — **built for 1.4.0** (2026-11-18, see "Chat tabs"); plan in
   `docs/multi-session-tabs-plan.md`. Still to be verified in real VS (only build, tests and the browser mock so far).
   Per-tab model/mode and tab shortcuts followed on 2026-12-22. Still open: lazy restore of background tabs.

Done (2026-06-03): `session.rename` + limits `resets_at` tooltips; theme fix
(inline vars), copy context menu, Ctrl+V file/image paste, dynamic slash menu +
host-side `/help`, **Remote Control** (button → QR/link → Stop → session import),
**Ctx meter** (context instead of token sum, /compact click, near-limit colors,
compact_boundary evaluation) — details in the respective sections below.

## Contract additions (Part B §3)
- **Remote Control prompts & mirror (2026-11-23)** — host→web `remote.prompt { state, message? }`,
  `remote.state.canPrompt`, `transcript.mirror { reset, from, messages }`; web→host `remote.cancelPrompt`
  (`prompt.send` goes into the remote session while it runs). Details: "Remote Control" → "Prompting from the panel".
- **Sign-in (2026-11-23)** — host→web `auth.state` (extended: email, org, plan, expiresAt, canLogout, reason),
  `auth.login { state, … }`, `auth.required { message }`; web→host `auth.login|open|code|cancel|logout|refresh`.
  Details: section "Sign-in".
- **Chat tabs (1.4.0, 2026-11-18)** — every session message carries **`tab`** (both directions; `manage.*` excepted);
  host→web `tabs.state { tabs: [{ id }], activeId }`, `session.title { title }`; web→host `tab.select { id }`. Details: section "Chat tabs".
- **Strip, history, archive (2.0.0)** — web→host `chat.new`, `chat.move { id, before }`, `chat.toHistory { id }`, `chat.archive { id | sessionId }`,
  `session.load { sessionId }` (history or archive), `tab.draft { draft }`, `archive.listRequest`, `archive.search { query }`, `archive.delete { sessionId }`;
  host→web `session.list { sessions, archived }`, `archive.list { sessions }`, `archive.matches { query, hits }`, `session.id { sessionId }`,
  `session.init.transcriptFollows`. Details: section "Chat strip, history and archive".
- **`manage.*` — "Plugins, skills & MCP" panel (2026-11-10, read-only so far; see `docs/plugins-skills-plan.md`).**
  web→host `manage.load { tab }` (`installed` | `discover` | `skills` | `mcp` | `marketplaces`) and
  `manage.details { id }`; host→web `manage.plugins { installed }`, `manage.available { plugins, installedIds }`,
  `manage.skills { skills, bundledDisabled, bundledScope, loadedKnown, hasWorkspace }`, `manage.mcp { servers }`
  (env/header **names** only), `manage.marketplaces { list }`, `manage.details { id, details|null }`,
  `manage.error { tab, message }`. Served by `Bridge/ManagementPanel` (unknown message types fall through the
  bridge's switch to it). **Actions:** web→host `manage.action { requestId, action, … }` with `action` =
  `plugin.install|enable|disable|update|uninstall`, `marketplace.add|update|remove`, `skill.state|bundled|create|delete`,
  `mcp.addStdio|addRemote|remove|approve`; host→web `manage.actionResult { requestId, action, ok, message,
  confirm?: { command, sha256 }, reload: [tabs], openPath? }` — `confirm` = the marketplace command a person must
  see before it runs (re-sent with `acceptSha256`). Actions are serialized host-side.
- **`context.usage` (host → web, 2026-10-28)** — `{ usage }`: the CLI's context breakdown after a turn
  (see "Context breakdown" under CLI integration). `usage` = `{ totalTokens, maxTokens, percentage,
  autoCompactThreshold, autoCompactEnabled, model, categories: [{ name, tokens, kind }], memoryFiles,
  mcpServers, agents, skills: [{ name, tokens, detail?, count? }], at }` (built by
  `WebViewBridge.BuildContextUsage`, also stored on the session record and replayed as
  `session.init.contextUsage`). `contextWindow` (the model's window size, 0 = unknown) now rides along with
  `contextTokens` in `session.init` / `turn.result` / `usage.update`. **This brings the context meter back**
  (removed in 0.2.1 because the window was a fixed 200k guess): statusbar "Context n%" after the Weekly
  meter — the CLI's `percentage` when a breakdown exists, else `contextTokens / contextWindow`; dimmed "—"
  before the first turn; same ≥75 % warn / ≥90 % crit colours as the usage meters. It is a `<button>`:
  click opens the breakdown popover (`.ctx-pop`, above the statusbar, right-aligned) — headline
  "n% used · used / max", a stacked bar, one row per category (used largest first, then autocompact buffer,
  free space, and the deferred tool definitions with "—" since they are not in the context), collapsed
  `<details>` lists for MCP servers / memory files / custom agents / skills, footer "model · autocompact at
  … · as of the last turn" with a **"Compact" button** (`ctxFooter`): `runSlash("/compact")` = `slash.run`,
  the same path as the slash menu — deliberately not `prompt.send`, which would append the active-file
  `@`-reference and turn it into compact instructions. Warn-coloured from 75 %, disabled while a turn runs /
  remote control is active; the compact turn's result brings a fresh breakdown. Swatch colours: `--ctx-*` vars per theme (Messages / System tools / MCP tools /
  System prompt coloured like the Claude app, the rest grey). No session check in the UI: a process the
  host is ending (session switch) forwards nothing.
- **`prompt.suggestion` (host → web, 2026-10-08)** — `{ text, sessionId? }`: the CLI's predicted next prompt,
  sent a few seconds after `turn.result`/`status: ready`. The WebUI shows it as ghost text while the input is
  empty — an overlay (`.suggestion-ghost`) laid over the textarea with the same font/padding, the real
  placeholder blanked meanwhile — with the "Tab to use" hint **inline right after the text** (2026-10-28; it
  used to sit far right in the toolbar, next to the model button, and the textarea placeholder was the ghost
  text). The hint is a small chip (UI font, border, elevated background, 14 px gap) so it can't be read as
  part of the suggestion. `autoGrow` makes room when a long suggestion wraps. **Deviation from §B
  composer spec (2026-10-28):** the placeholder is now just `Chart a course for Claude…`; "Shift+Enter for a
  new line" moved into the toolbar, left of the model button (`.newline-hint`, hidden below 560 px panel
  width so it never squeezes the file chip / model button). **Tab** copies it into the input (then edit
  or Enter), **Esc** drops it. Never sent on its own. Ignored while a turn runs / remote control is active;
  cleared by `prompt.send`, `status: working`, `session.init`, `transcript.load`. `text: ""` clears it (sent
  when the option is switched off). See "CLI integration → Prompt suggestions".
- **`update.staged` (host → web) / `update.restart` (web → host), 2026-10-02** — auto-update.
  `update.staged { version, installed, url }`: a verified update is downloaded and installs when VS closes →
  "Update ready" banner with "Restart now"; `update.restart` closes VS for an immediate install + relaunch.
  `session.init` / `consent.set` carry `autoUpdateEnabled` (+ `autoUpdateDecided` in session.init).
- **`check.run` (host → web) / `check.result` (web → host), 2026-10-02** — manual "Check now" from the
  settings window. `check.run { kind: "notice" | "update" }` makes the WebUI fetch right away (past the 1 h
  throttle), refresh cache + banner, and answer `check.result { kind, ok, message }` with a ready-to-show
  line. The model catalog check never touches the WebUI (host-side). See "Manual Check now".
- **`tool.output` (host → web, 2026-09-23)** — `{ id, text, start? }`: a chunk of live console output of
  the running Bash/PowerShell command whose card has tool_use id `id`. Appended, never replaces; ignored
  once the card has its `tool.result`. `start: true` (empty `text`) is sent at `task_started` and only opens
  the empty console. See "CLI integration → Live console output".
- **`prompt.send` with attachments only (2026-10-28, user request).** A prompt no longer needs text: a
  screenshot (or any explicit attachment) alone is sendable. WebUI `canSend()` = text **or**
  `state.attachments.length > 0` (`renderAttachments` re-evaluates the send button); host `HandlePromptSend`
  accepts an empty `text` when `attachments` is non-empty (the auto-attached active editor file alone does
  not count). The CLI prompt then starts directly with "Attached files:" (no leading blank lines), images
  still go as base64 blocks; an attachment-only first prompt titles the session after its first file.
- **`turn.result.costUsd` = the turn's own cost, `sessionCostUsd` = the session total (2026-10-28).** User
  report: footers like "1m 31s · 7,782 tok · $141.06" next to "18m 18s · 71,247 tok · $10.19" looked
  arbitrary. Measured against 2.1.287: `result.total_cost_usd` (and `modelUsage.*`) is the **running total of
  the whole session** — cumulative over the turns of one process and **across `--resume`** (run 1: $0.00289,
  resumed run 2: $0.00562) — while `usage.*` and `duration_ms` are per turn. The footer showed that total.
  Now the bridge sends the difference to the total after the previous turn (`SessionRecord.CostTotalUsd`,
  persisted as `costTotalUsd`; a brand-new conversation starts at 0; the zero-turn result of a queued
  task notification also seeds it). Without a baseline (record from before this change, imported session)
  `costUsd` is null and the footer leaves the cost out once. A smaller total than the baseline = the CLI
  started over (stale `--resume` retry) → the total itself. The footer tooltip shows the session total and
  that the figure is at **API list prices** (`costBasis: "list"`) — not billed on a subscription.
  Subagents: CLI 2.1.287 reports no cost for them at all (see "Subagent (Task tool) results"); their cost is
  inside the turn's. Tests: `TurnCostTests`.
- **`background.tasks` (host → web) / `background.stop` (web → host), 2026-10-28** —
  `background.tasks { tasks: [{ id, kind: "agent" | "task", description }] }` replaces the list of background work still running
  (bar above the composer; empty list hides it; re-sent on `ready`). `background.stop { id }` stops one (see
  "Background tasks outlive the turn").
- **`tool.stop` (web → host) / `tool.stopFailed` (host → web), 2026-10-28** — `tool.stop { id }`: the
  stop button of a running Bash/PowerShell card; the host kills just that command's process tree (the turn
  goes on, the CLI answers with a failed `tool.result`, which the card shows as "stopped"). When the
  process cannot be identified or is already gone, the host answers `tool.stopFailed { id }` (re-arms the
  button) plus a system note. See "CLI integration → Stopping commands".
- **`models.list` (host → web, 2026-09-23)** — `{ models: [{ id, label, family, primary }] }`, the list
  the Model·Mode picker renders. `primary: true` = top-level row (newest model of its family the CLI
  accepts), `false` = "More models" submenu. Sent on `ready`, again after an options change, and once
  per probe while a first-run sweep is still running (progressive fill). The WebUI keeps its built-in
  list until the first one arrives and ignores an empty one, so a failed probe never empties the
  picker. See "Model catalog / CLI model probe".
- **Checkpoints / rewind (web ↔ host, 2026-08-28)** — see section "File checkpoints / rewind".
  host→web: `session.init.checkpoints { enabled, gitAvailable, decided, retentionDays }`,
  `checkpoint.settings` (same payload, live update), `checkpoint.created { messageId, sha, shortSha,
  createdAt }`, `checkpoint.expired { shas[] }`, `checkpoint.preview { sha, scope, filtered,
  postMissing, truncated, files[{path, added, removed, binary, status}] }`,
  `checkpoint.restored { sha, scope, ok, restoredCount, deletedCount, skipped[], error? }`.
  web→host: `checkpoint.previewRequest { sha, scope: "turns"|"all" }`,
  `checkpoint.restore { sha, scope: "code"|"conversation"|"both", paths[], allFiles }`,
  and `consent.set` gained `checkpointsEnabled`. Plus `rewind.note` (host→web) / history role
  `rewind` for the expandable "Rewound to checkpoint …" transcript line.
  Persisted per user message in the history: `checkpointSha`, `checkpointShortSha`,
  `checkpointPostSha`, `rewound`.
- **`attach.added` (host → web)** — not defined in the plan, but necessary: on
  `attach.files`/`attach.context`/`attach.browse` the host opens a picker and returns the result as
  `{ type: "attach.added", attachments: [{ name, path }] }`; the UI renders chips.
- **`attachment.preview` (web ↔ host)** — not in the plan: lazy inline preview of an image/text
  attachment in a sent user message. web→host `{ path, token }`; host→web `{ path, token, ok, kind,
  dataUri?|text?, truncated?, reason? }`. See "Expandable attachment previews" below.
- `prompt.send.attachments` carries `{ id, name, path? }`; the host appends `@<path>` references
  to the prompt (the CLI reads the files itself). **Paths with spaces are quoted**
  (`Core/CliReferenceFormatter.FormatFileReference`): otherwise the CLI's `@` parser breaks at the
  first space → the file is silently discarded. Affects mainly **pasted
  screenshots** (which land under `%LocalAppData%\…\pasted\`, i.e. in the user profile; a space in
  the Windows username like "Jan Huels" dragged the path along). Quoted: `@"C:\a b\f.png"`;
  the `#L` line suffix (active file) sits **outside** the quotes: `@"…\f.cs"#L10-20`.
  Verified against the CLI (quoted paths are expanded, unquoted ones with a space are not).
- **Images > 256 KiB are dropped by the CLI → explicit Read hint (2026-08-26).** The CLI expands an
  `@`-referenced image into a real image block **only up to 262144 bytes (256 KiB)**; a bigger file is
  dropped **without any warning or error** and the model receives the path as plain text. Symptom the
  user reported: "the two images did not arrive — I only see the file names, no content". Measured
  against CLI 2.1.224 with `--disallowed-tools Read` (so only the expansion counts): 262074 bytes →
  arrives, 281505 bytes → gone; real pasted screenshots 220234 → arrives, 406454 / 1558864 / 2091689 →
  gone. It is a **per-file** limit, not per prompt (1 small + 1 large → the model sees exactly 1), and
  independent of the pixel size (the failing shots are only ~1900×1000, far below the API's image
  limits). Since pasted screenshots are routinely 0.4–2.4 MB, nearly every screenshot was affected.
  **What still works:** the model sees such a file when it opens it with the **Read tool** (verified on a
  2 MB PNG), and a base64 `image` block over `--input-format stream-json` is delivered directly
  (verified, `num_turns: 1`, no Read needed). **Chosen fix (user's call):** `PromptSend` appends
  `Core/CliAttachmentHint.BuildReadHint(...)` after the "Attached files:" block whenever an attached
  image exceeds the limit — a "Note: … NOT part of this prompt … Open them with the Read tool before
  answering:" line followed by the full paths. Verified end-to-end: the same prompt that produced
  "COUNT=0" now yields two Read calls (`num_turns: 4`) and correct descriptions of both screenshots.
  The image-block route (`stream-json` input) stays the deterministic long-term option if the hint ever
  proves too soft. Re-test the 256 KiB limit on a CLI update — if it rises, the hint simply stops firing.
  - **Superseded 2026-10-08: images go as base64 `image` blocks** (the prompt is a stream-json message
    now anyway, see "CLI integration"). `Core/CliImageAttachments.SelectInline` picks the attachments
    (png/jpg/jpeg/gif/webp/bmp, no `#L` suffix, ≤ 32 MiB each, ≤ 36 MiB per prompt, original order);
    `StreamJsonInput` appends them as `{"type":"image","source":{"type":"base64","media_type":…,"data":…}}`
    after the text block (an unreadable file becomes a short text note). In "Attached files:" such an
    image is listed as `<path> (image, included in this message)` — plain path, no `@`, so the CLI does
    not expand it a second time but the model still knows where the file is. Measured against CLI 2.1.287
    with Read disabled and a word printed on each image: PNG 0.19 / 0.61 / 1.5 / 3.3 / 4.3 MB (1920×1080),
    6.7 / 9.3 / 14.3 MB (up to 3400×2000), **34.6 MB** (5000×3200), 9000×1400 px (> the API's 8000 px),
    JPEG, GIF, **BMP** (the CLI converts it) and **5 images / 38 MB in one prompt** — every word read
    correctly, in order. The CLI downscales on its own; the session JSONL keeps the downscaled copy
    (~0.6–0.8 MB per image), and `--resume` as well as `/compact` keep the images. No upper limit was
    found; the caps simply stay inside the tested range. **The Read hint is now only the fallback** for
    images beyond the caps or in other formats (TIFF, ICO, AVIF …), which still go as `@path`.
- **`system.note` (host → web)** `{ id, text }` — dimmed one-liners in the transcript
  (session start, the turn footer source is `turn.result`, "Turn stopped", "Context compacted",
  "Permission denied by user"). Stored as role `system` in the history. (Auto-approved edits are
  no longer a system note since 2026-06-05, but a green permission card — see "Permission hook".)
- **`thinking.start/delta/end` (host → web)** `{ id, text?, estimatedTokens? }` —
  Extended Thinking. The UI renders a transient "✻ Thinking…" line (details see table
  "Transcript display"); cards only if real thinking texts arrive.
  **Stop cleanup (v0.4.1):** an interrupted turn emits no `thinking.end`, so `applyStatus`
  finalizes any orphaned `state.activeThinking` (`finalizeActiveThinking`) whenever the status
  leaves `working`/`waiting-permission` for a terminal state — the transient line is removed,
  a streamed card just loses its spinner. (Mirrors the permission-card expiry in the same hook;
  no-op on normal turns where `thinking.end` already cleared it.)
  **Same for the streaming answer (2026-12-18, 1.4.6):** a stopped turn's killed CLI often sends no
  `assistant.end` either — the message kept its blinking caret and its raw (un-rendered) markdown.
  `applyStatus` now also calls `finalizeActiveAssistant` (= `assistantEnd` for the open message) on a
  terminal status. The mock's Stop no longer posts an `assistant.end` itself, so it reproduces the host.
- **`accent.set` (web → host)** `{ color }` — custom brand color (CSS hex `#rgb`/`#rrggbb`, or ""
  = default). The host validates (`NormalizeHexColor`), stores it in `AstrogatorOptions.AccentColor` +
  `SaveOptions`. `session.init` additionally carries **`accent`**; the UI applies it via `applyAccent`
  (`:root` inline overrides). From the gear popover (swatches + custom picker).
- **Colors (2026-10-29, 1.1.0).** One host→web message **`appearance.state`** `{ syntaxTheme, userColor,
  bubbleIntensity, colorBlindDiffs }` on `ready` and after every settings save (`SendAppearanceState`, which also sets
  `Editor.EditReviewPalette.ColorBlind`).
  - **Syntax theme** (gear popover, under the accent color; web→host **`syntax.set`** `{ theme }` →
    `AstrogatorOptions.SyntaxTheme`): `default` (the accent-based token colors as before), `vs` (Dark+/Light+),
    `github`, `monokai`, `solarized`. Each has a dark and a light token set (`SYNTAX_THEMES` in app.js), applied as
    `--tok-kw/str/num/com/fn` (`.tok-*` use them with the old colors as fallback) and re-applied when the panel theme
    switches (`applyThemeDependentColors`, also called from `applyTheme`). Only token colors; the code-block
    background stays the panel's. The dropdown is a **customizable `<select>`** (`appearance: base-select` under
    `@supports`, Chromium 135+; WebView2 runtime here 156): the open list uses `--bg-elevated`, accent hover/check
    instead of the OS blue (user feedback); an older runtime falls back to the native list. Note: options only react
    to trusted clicks — a synthetic `option.click()` in a test doesn't select.
  - **Settings window** (Appearance): **color of your messages** (editable combo: presets or a typed
    `#hex`, `UserMessageColor`, "" = built-in blue → `--msg-user-bg/border/fg` with the dark/light alphas of the
    stylesheet), **message bubble tint** (`BubbleIntensity` off/subtle/normal/strong → `:root.bubbles-*`; subtle/strong
    via `color-mix`), **color-blind friendly diffs** (`ColorBlindDiffs` → `:root.diffs-cb` overrides `--diff-add/del` and
    the new `--diff-add-fg/--diff-del-fg` with blue/orange, light variants under `[data-theme="light"]`; the inline
    editor review switches via `EditReviewPalette` — the adorner's and scrollbar margin's brushes became properties
    reading the current palette, picked up on the next redraw).
- **Prompt suggestion persisted (2026-10-30, 1.1.0).** `SessionRecord.PromptSuggestion` (history JSON `promptSuggestion`) is set when
  `PromptSuggestionEvent` arrives for the current chat, cleared in `RunPrompt` and on web→host `prompt.suggestionDismissed`
  (Escape on the ghost text); `transcript.load` carries `promptSuggestion` (only while the option is on) and `loadTranscript`
  restores it unless a turn or remote session is active — so it is back after a VS restart / solution reload / history switch.
- **Chat history follows the workspace (2026-10-29, 1.1.0).** `SessionHistoryStore` is per workspace (`GetHistoryPath`:
  SHA-1 of the solution dir, `global.json` without one) and the bridge picked it once in its ctor. After a VS restart the tool
  window is often created before the solution finished loading → `global` store; it never switched, so the restored
  "last chat" was the global store's — an old conversation (here one from months earlier, its CLI session filed under another
  project's folder) — and the next prompts resumed it with the real workspace as cwd. After the next restart the panel
  came up on the right store and that afternoon seemed lost (it sat in `global.json`). Fix: the bridge subscribes to
  `Shell.Events.SolutionEvents` (open/close solution, open/close folder) and checks on `ready`; `CheckWorkspaceSwitch`
  saves, `SessionHistoryStore.ReloadFrom` (same instance, so all `lock (_history)` stay valid), `ResetSession`, closes a
  pending turn review, then `SendInitialSession` (restores the new workspace's last chat) + a note. During a turn or a
  remote session it only marks `_workspaceSwitchPending`; `OnTurnCompleted` and the remote end retry. Typical trigger: VS opened via the start window (the layout incl. the panel loads first, the solution after). Also
  `GetSolutionDirectory` now falls back to `VSPROPID_SolutionDirectory` — in "Open a folder" mode `GetSolutionInfo` can be empty
  (the August chat in `global.json` came from a folder-mode workspace).
- **Fonts (2026-10-29, from the first Marketplace review: "Would be nice to change the font").** **Settings window →
  Fonts** (first in the gear popover; moved there so the popover keeps only Appearance, Accent color, Syntax theme and
  Verbosity) has two rows, **UI** and **Code**, each a font list plus a size-factor list (0.7× … 1.5×); the own-fonts list
  below feeds both lists live (`RefreshFontCombos`). The web→host `font.set` of the popover version is gone; the
  settings save carries the values and `OnOptionsChanged` → `font.state` applies them.
  **UI** (internally still `target: "chat"`, options `ChatFont`/`ChatFontSize`) sets **`--font-chat`** — all text that
  isn't code: transcript, tool-card heads, todos, notes, prompt box, composer chips, key hints, empty state, dialogs —
  **and `--font-ui`** — title, popovers, buttons, model button, statusbar (user feedback: those stayed Segoe UI).
  **Code** sets **`--font-code`** (default `var(--font-mono)`) = real code only (code blocks, inline code, `.tool-body`,
  `.diff`, `.perm-json`, console, file previews, any `.transcript-inner pre`). No rule uses `--font-mono` directly; the
  "Code Astrogator" wordmark keeps `--font-serif` (branding). The first entry of both dropdowns is **Default** (id
  `default`, `AstrogatorOptions.DefaultFont`): UI = Segoe UI chrome + Cascadia text as before, Code = Cascadia;
  "Cascadia Code" makes everything Cascadia. **Sizes are factors** (0.7× … 1.5× in 0.1 steps — a first 0.25×–2× range was too wide to be usable, options `ChatFontScale`/`CodeFontScale` in percent, `FontScales`,
  `ClampFontScale` snaps to the nearest, 0 → 100): every `font-size: Npx` in app.css is `calc(Npx * var(--fs))` (and the
  one px line-height), so each element keeps its own proportion. `--fs` defaults to `var(--fs-ui)`; `.code-block`,
  `.tool-body`, `.diff`, `.perm-json`, `.att-pre`, `.tool-console` switch it to `var(--fs-code)` (custom properties
  inherit, so everything inside follows); a todo card's `.tool-body.todo-list` switches back to the UI factor. Inline
  code stays with its sentence (UI factor). `applyFonts` sets `--fs-ui`/`--fs-code` on `:root` (the first version had px
  sizes for the transcript only, which left most of the panel unscaled — user feedback).
  - **Built-in fonts:** Default, Cascadia Code, **Roboto** (not installed on Windows → shipped in
    `WebUI/fonts/` as woff2, Latin + Latin Extended, 400/700/italic, `@font-face` with `local()` first; SIL OFL,
    `WebUI/fonts/Roboto-OFL.txt`), Arial and Times New Roman (the best-known sans-serif and serif).
  - **The user's own fonts** are added/removed in the **settings window** (Fonts → "Your own
    fonts", "Add font file…" / "Remove", multi-select .ttf/.otf/.woff/.woff2 ≤ 10 MB). `CustomFontStore` copies
    them to `%LocalAppData%\CodeAstrogator\fonts` at once (originals can move); `AstrogatorOptions.CustomFonts`
    holds the file names. A font added and then cancelled, or removed, is deleted by `CustomFontStore.DeleteUnused`
    on the next `font.state`.
  - **Options:** `ChatFont` / `CodeFont` = `default|cascadia|roboto|arial|times|custom:<file>` (`NormalizeFont`: a
    `custom:` id must name a loaded font, else `default`), `ChatFontScale` / `CodeFontScale` (percent, see
    above). `font.state` carries `scale` instead of a px size; all four values are edited in the settings window.
  - **`font.state` (host → web)** on `ready` and after a settings save: `{ chat: {font,size},
    code: {font,size}, custom: [{id, name}], faces: { "<custom id>": dataUri } }` — data URIs only for the custom
    fonts in use; the UI registers each once as `FontFace("AstroFontN")` (a broken file falls back to the stack).
  - Verified in the browser mock: Roboto loads from the bundled files, chat 14 px / code 13 px apply, a code-font
    change leaves the chat font alone, inline code and code blocks follow the code font.
- **`verbosity.set` (web → host)** `{ level: "compact"|"normal"|"detailed" }` +
  `session.init.verbosity` — purely a client-side display density (the host only persists
  the string + forwards it; CLI output is unaffected). **Compact** (`v-compact`) hides
  `.sys-note` + `.thinking-card` via CSS — and since 2026-10-29 (1.1.0, user request: compact looked almost like
  normal) every tool card that doesn't need the user: finished ones (`.tool-ok` / `.tool-err` / `.tool-stopped` — incl.
  auto-accepted edits and finished subagents) and `.todo-card` (the Tasks bar shows the list). Still shown: a tool card
  without a status class = still running (live console + stop button), `.perm-card` (Ask mode approvals, also after
  the decision) and `.q-card`. Commands that never asked ("Auto-accept commands", an auto-approve pattern, read-only
  commands the CLI doesn't prompt for) have no permission card, so their finished tool card hides; auto-accepted edits
  are pre-decided permission cards → marked `.auto-approved` (live: `m.autoApproved`; persisted: the permission record
  carries `autoApproved`, `RecordPermissionMessage(…, autoApproved: true)`) and hidden as well. **Normal** (no class) shows everything; thinking
  **and** tool cards start collapsed. **Detailed** (`v-detailed`) starts thinking **and** tool
  cards expanded (input/output visible) — wired via `collapsedInit()` at card creation
  (thinking `upgradeThinkingToCard`, live tool card, transcript-rebuild tool card).
  `applyVerbosity()` also **re-applies** the collapse state to existing
  `.thinking-card, .tool-card:not(.todo-card)` so switching takes effect on the current
  transcript live (todo cards stay open). (v0.4.3: before this, Normal vs Detailed only
  differed in the thinking-card default and didn't update existing cards.) Persisted in the
  Unified Settings. A `.mm-hint` line under the gear popover segment describes each level.
- **`files.search { id, query }` (web → host) / `files.matches { id, files: [{path, isDir}] }` (host → web)** — the
  `@`-mention list for the text typed so far (2026-12-22; replaces `files.listRequest`/`files.list`). See "`+` menu & @-mentions".
- **`files.resolve { id, refs[], refresh }` (web → host) / `files.resolved { id, hits: { ref: {path, line, column, isDir} } }`
  (host → web), 2026-12-22** — which paths named in an answer exist. `editor.openFile` gained optional `line`/`column`. See
  "Transcript display → File links".
- **`session.search { query }` (web → host) / `session.matches { query, hits: [{id, snippet}] }` (host → web), 2026-12-22** —
  full-text search of the history panel (prompts and answers, `SessionHistoryStore.Search`); titles are filtered by the page.
- **`rewind.undo { id, force }` (web → host) / `rewind.undoable { id|null }`, `rewind.undoConfirm { id, files[] }`,
  `rewind.undone { id }` (host → web), 2026-12-22** — see "File checkpoints / rewind → Undo rewind". `checkpoint.restored`
  gained `noteId`.
- **`permission.decision` with `behavior: "deny"` carries `reason` (2026-12-22)** instead of a ready-made `message`; the host
  words what Claude gets ("The user rejected this and said: …") and puts the reason into the "Permission denied" note.
- **`options.open` (web → host)** `{}` — "Advanced options…" entry at the bottom of the
  gear popover; the host opens Tools → Options → Code Astrogator → General
  (`Package.ShowOptionPage`). The mock shows a system note instead.
- **"Changelog…" entry (2026-06-18)** — directly below "Advanced options…" in the gear popover.
  No host message: it just calls `window.open(CHANGELOG_URL, "_blank")` with the GitHub URL, which
  the WebView routes through `OnNewWindowRequested` → system browser (same path as transcript links).
- **Installed version line (v0.5.1)** — directly below the "Changelog…" entry, a `.appearance-version`
  div renders `Version <x.y.z>` from the `appVersion` already carried by `session.init`
  (`GetInstalledVersion()` in `WebViewBridge.cs`). Hidden when `appVersion` is empty (e.g. mock).
- **`session.delete` is gone (2.0.0):** chats are deleted in the archive (`archive.delete`). The reusable confirmation is `openConfirmModal`.
- **Turn-running guard (v0.5.1):** switching/clearing the conversation mid-turn would orphan the live CLI
  process (`ResetSession`/`AttachToRecord` don't stop it — events would land on the wrong session). So
  `HandleSessionNew` (`/clear`; since 2.0.0 loading opens a chat of its own instead) bails via
  `TurnRunningBlocks(action)` → `PostSystemNote("Stop the current turn first…")` while `_session.IsBusy`
  (covers both *working* and *waiting-permission*). Client mirrors it: `isTurnActive()` =
  `status === "working" || "waiting-permission"`; `applyStatus` disables **New chat** + **remote** while
  active, the history popover renders read-only (`.history-item.disabled` + `.history-hint`), and the
  remote-start click is guarded. Deleting a *non-active* session mid-turn is still allowed.
- **`session.rename` (web → host)** `{ sessionId, title }` — the edit icon to the right of the
  header title (visible on header hover/focus) opens a rename modal (Enter = Save,
  Esc = Cancel). The UI sets the title optimistically; the host trims, caps at 120
  characters and persists via `SessionHistoryStore.Rename` (recency stays untouched).
  No echo needed — `session.list`/`session.init` deliver the title anyway.
- **Limits with reset times:** `limits` (in `session.init`/`turn.result`) and
  `usage.update` additionally carry `sessionResetsAt`/`weeklyResetsAt` (ISO-8601 from
  the usage endpoint's `resets_at`, null if unknown). The UI shows them as native
  tooltips on the S/W meters ("Session usage: 12% · resets 14:30"; today = time of day,
  tomorrow = "tomorrow", otherwise weekday+date).
- **Further additions from 2026-06-03** (details in dedicated sections below):
  `slash.commands` (host→web), `clipboard.paste` (web→host),
  `remote.start`/`remote.stop` (web→host) + `remote.state` (host→web),
  `contextTokens` in `session.init`/`turn.result`/`usage.update` (+ `contextWindow` since 2026-10-28).
- **Turn footer (2026-06-30):** the divider line below each turn now renders
  **`durationMs · turnOutputTokens tok · costUsd`** (was time-only). `turnOutputTokens`
  = `TurnResultEvent.OutputTokens` = `result.usage.output_tokens`, the **aggregate output
  generated across the whole turn** ("work produced") — deliberately NOT `contextTokens`
  (last-message size, which still feeds the Ctx meter). Each part is dropped when 0/absent
  (`app.js` `turnResult`); cost via `formatCost` ($0.012 sub-dollar → 3 dp, ≥$1 → 2 dp,
  `<$0.001` for tiny). **Cost is shown in every auth mode** (user decision 2026-06-30); note
  that in subscription mode `total_cost_usd` is the *estimated* API-equivalent, not a real
  charge — gating it to API-key / over-limit would be easy to add later (auth proxy:
  `ClaudeUsageClient.ReadPlanLabel`/`oauthAccount`; over-limit has no clean signal today,
  only session/weekly % from `/usage`).
- **Subagent (Task tool) results (0.5.3):** the CLI emits a `result` event per subagent, tagged
  with **`parent_tool_use_id`** (in addition to the main turn's final `result`, which has none).
  Previously each `result` rendered an identical turn footer, so a prompt that ran a subagent
  showed **two** `time · tok · $` footers (the subagent's, then the turn total that includes it) —
  which read as a confusing duplicate. Now `NdjsonParser` fills `TurnResultEvent.ParentToolUseId`;
  the bridge routes a tagged result to a distinct **`agent.result`** message (no turn-end
  bookkeeping — no context-size/session-id update, no `/usage` refresh) and `app.js` `agentResult`
  renders a subordinate **`.agent-footer`** ("Agent finished · …", accent rail, no turn divider)
  instead of a second `turn-footer`. The main result still renders the real turn footer, whose
  totals already include the subagent. **Protocol-dependent — re-verify `parent_tool_use_id` on
  subagent `result` events when the CLI updates.**
  - **CLI 2.1.287 (measured 2026-10-28, Haiku, two `Agent` runs in one session): a subagent emits NO
    `result` event any more** — no `parent_tool_use_id` anywhere, so the footer above never appeared. What
    arrives: `system/task_started` (`task_type: "local_agent"`, `subagent_type`, `prompt`), `task_updated`,
    `task_notification` (`summary` = the report, `usage: {total_tokens, tool_uses, duration_ms}`), then the
    Agent tool's `tool_result`. Its **text** is a model-facing frame — "[Subagent hand-back] The text below is
    the final report of a subagent … The report follows:", the report **indented**, `agentId: … (use
    SendMessage …)`, `<usage>subagent_tokens … tool_uses … duration_ms</usage>` — and that whole frame is
    what the agent card showed. The message's structured **`tool_use_result`** has the clean parts:
    `status`, `content[]` (the report), `resolvedModel`, `totalDurationMs`, `totalTokens`,
    `totalToolUseCount`, `usage`, **no cost**. Now `NdjsonParser` recognises it (`agentId`), puts the clean
    report into the `ToolResultEvent.Summary` (a backgrounded agent's empty launch ack keeps the CLI text)
    and attaches `SubagentStats`; the bridge posts `agent.result { parentToolUseId, durationMs, totalTokens,
    toolUses, model, isError }` → footer "Agent finished · 0.7s · 0 tool uses · 24,043 tok" (tooltip: tokens
    include the subagent's own context; its cost is part of the turn's — verified: the turn's
    `modelUsage.outputTokens` 229 = main 225 + subagent 4). The old `parent_tool_use_id` path stays for older
    CLIs. Tests: `NdjsonParserTests.SubagentHandBack_…` (real line as fixture `subagent-handback.ndjson`).
  - **Safety net (0.6.0):** because that tagging is protocol-dependent (untagged subagent results
    would otherwise each render their own turn footer → several footers at turn end), `app.js`
    `turnResult` now keeps only ONE turn footer per turn: each `turn.result` removes the previous
    turn's `turn-divider`/`turn-footer` (tracked in `curTurnDivider`/`curTurnFooter`) before
    rendering the latest (the last result = the real total). The refs are reset when a new turn
    starts (`applyStatus`, idle/error → working, not a mid-turn permission round-trip) and when the
    transcript is cleared, so a completed turn's footer stays put.

## Sign-in (2026-11-23)
- **What:** sign in / out of the Claude Code CLI from the panel. Gear popover → **Account** (email · organization ·
  plan, **Sign out** with a confirmation — it signs the CLI out on this PC, terminal included); signed out → the
  empty tabs show **Sign in**; `/login` opens the sign-in dialog, `/logout` the confirmation (both handled by the
  page, always in the `/` menu). A turn that fails because the login is missing or **expired** gets a card
  "Claude is not signed in" with **Sign in again** in its tab, and the dialog opens right away (active tab).
- **Only the official CLI** (`Core/ClaudeAuth`, `Bridge/AuthController`): `claude auth status --json` (state;
  exit 1 + JSON when signed out), `claude auth login [--claudeai|--console]`, `claude auth logout`. No token is
  read; the email/org/plan come from `auth status` (not secrets). Older CLIs without `auth status --json` fall back
  to the file-based guess (`ClaudeExecutableLocator.ProbeAuthState`).
- **How `claude auth login` behaves without a terminal (measured 2.1.319, temp `CLAUDE_CONFIG_DIR`):**
  1. it hands a sign-in URL to **`BROWSER`** whose redirect is its **own localhost listener**
     (`redirect_uri=http://localhost:<port>/callback`, listening on 127.0.0.1). `ClaudeLoginProcess` points
     `BROWSER` at a throw-away `open-browser.cmd` (`>"<file>" echo %*`, in `%TEMP%\CodeAstrogator\login-<guid>`)
     that only **records** the URL — the panel's **Open sign-in page** opens it in the default browser and the
     sign-in completes by itself;
  2. it prints `If the browser didn't open, visit: <url>` — redirect = Anthropic's code page
     (`platform.claude.com/oauth/code/callback`), so it works on **any device**: shown as **QR code** + "Copy
     link"; the page shows a code, the panel's code field writes it to stdin (`Paste code here if prompted >`);
     CLI 2.1.355 prints the URL on a **line of its own** below `visit:`; the output is parsed as a whole
     (`ClaudeAuth`), line by line the QR code and "Copy link" were missing (fixed 2026-12-22);
  3. exit 0 = signed in; exit 1 + `Login failed: …` on stderr (e.g. a wrong code: "That code wasn't accepted …").
  Only https URLs on claude.com / claude.ai / anthropic.com are opened or shown (`ClaudeAuth.IsSignInUrl`). Should a
  CLI stop calling `BROWSER`, the button falls back to the code-page URL (paste flow).
- **Capture script and user name:** `open-browser.cmd` writes next to itself (`%~dp0`) — a literal path broke with non-ASCII
  characters in the user name. A code entered after the CLI has ended is answered with an error, not swallowed.
- **Expired login detection:** the CLI answers a turn without a valid login with a synthetic assistant message
  tagged **`"error": "authentication_failed"`** ("Not logged in · Please run /login") and a failed result with the
  same text → `TurnResultEvent.AuthFailed` (parser; also when only the result text asks for `/login` or says "OAuth
  token has expired"). The tab posts `auth.required`; the host re-checks `auth status`. An actually expired token
  could not be reproduced — the tag/text match is the assumption to re-check when it happens.
- **Rules:** one login at a time per window (a new one replaces the running one; Cancel / Esc / closing the window
  kills it); sign-out is refused while a turn or a remote session runs; after sign in / out the plan label and the
  usage meters are re-read. The dialog is its own element in `#overlay-layer` (a tab switch or popover does not close it).
- **Contract:** host→web `auth.state { loggedIn, mode: oauth|apiKey|provider|none, method, provider, email, org, plan,
  expiresAt, canLogout, noCli?, reason?: signedIn|signedOut|expired }`, `auth.login { state:
  starting|waiting|verifying|error|done|cancelled, console, hasLink?, manualUrl?, message? }`, `auth.required
  { message }` (per tab); web→host `auth.login { console }`, `auth.open`, `auth.code { code }`, `auth.cancel`,
  `auth.logout`, `auth.refresh`. The old `/login` help text is gone.
- **Testing:** browser mock (fictional account; a prompt containing "expired" simulates an expired login, a code
  starting with "bad" a rejected one). Against the real CLI **only with `CLAUDE_CONFIG_DIR` on a temp folder** —
  never sign Jan's real CLI out.

## Chat strip, history and archive (2.0.0, 2026-12-22)
Design rationale: **`docs/tabs-archive-plan.md`**. Replaces the three hand-made tabs of 1.4.0; how one chat works inside (routing by `tab`,
`ChatSession`, checkpoints, toasts, …) is still the section "Chat tabs" below.
- **A chat is in exactly one place:** the **strip** (header, at most 10, `Core/ChatStrip`), the **history** or the **archive**. All moves are in
  `Bridge/ChatPlaces.cs` (partial `WebViewBridge`). Header: `[chats…][history][new]` … `[archive][gear]`.
- **Order:** new and loaded chats go to the far left; the rightmost falls into the history. Nothing else reorders by itself — not a click, not a
  prompt. Drag & drop does (pointer events, `beginStripDrag`; HTML5 drag belongs to the file drop). Dropping on the history / archive
  button, the right-click menu and the middle click take a chat out; there is no ✕.
- **How many are visible** is the page's business (`fitStrip`: ~90 px each, measured on resize only). What does not fit is on top of the
  history panel. Always visible, and never pushed out by the host (`ChatSession.IsInUse`): the active chat and those that work, wait, have
  background tasks, a review, a queued prompt, unsent text (`tab.draft`) or Remote Control. Too many of those → they shrink (`.squeezed`).
- **New chat** reuses one that nobody has used (`IsUnused`); `/clear` (`session.new`) still empties the current one in place.
- **Lazy:** a chat in the background gets only `session.init { transcriptFollows: true }`; transcript and MCP listener come with `Show()`.
  All chats of the strip share one `claude agents` call on a start (`SharedRemoteControlCli`). **Remote Control: at most 3** (`ChatStrip.MaxRemote`).
- **Restart:** `openTabs` / `activeTab` in the history file are the strip. "Open the last chat" off → the strip comes back with a new chat in front.
- **History file format 2:** no 50-chat cap any more (it dropped chats silently). A file without `format` is from before 2.0.0: it is copied to
  `<file>.bak` once (removed after 30 days), its strip is filled with the 10 latest chats, a note says where the rest went. Until the panel
  has restored the strip (`StripRestored`), a save writes the strip and the format **as read** — the sweep saves files of closed workspaces.
- **Archive = `Services/ArchiveStore`:** `history\<key>.archive\<id>.json` per chat; `index.json` is only a cache and repairs itself from the files
  (another VS window may write there, too). Moving writes the target first, then removes the source; an interruption leaves the chat twice,
  `ResolveDuplicates` keeps the one last worked on (one of the strip always).
- **Tidying up (`Services/ChatHousekeeping`, rules in `Core/ChatLifetime`):** on `ready`, a workspace switch, when a panel opens (at most every
  30 s), after a settings change and once a day; `RetentionService` does the deletions for workspaces that are not open (not in a file from before 2.0.0: opening it does that, with the note). Archives by last
  activity (ours or the transcript's file time, whichever is later); chats of the strip are never archived by age.
- **Deleting follows the CLI.** "Delete chats for good after" **is** Claude Code's `cleanupPeriodDays` (`Core/ChatCleanupSettings`; default 30, at least 1,
  "never" = 3650; managed > local > project > user, an override is shown and locks the field). Written only on "Done", never while a
  dropdown previews. The archive period is always shorter (`EffectiveArchiveDays`). A chat whose transcript is gone is deleted here, too
  — **only on evidence**: every project folder could be read, the CLI has at least one of our chats (`CliIsReliable`), none has this id, it is
  older than an hour, and either it is past the period or the workspace's own project folder still has other transcripts. A missing
  folder deletes nothing. A chat without a CLI session goes by age.
- **Archive mark = the CLI's:** `~/.claude/projects/<project>/<id>/archived.json` `{"archived":true,"at":"…"}` (`Core/CliTranscripts`). Undocumented on the website; it
  is what `archiveSession` / `unarchiveSession` of the Agent SDK 0.3.355 write and `/resume` of CLI 2.1.355 reads (measured with made-up
  sessions; there is no CLI command for it). Archived there → archived here on the next tidying up, and the other way round.
  **On CLI updates:** check that file and what `deleteSession` removes (`<id>.jsonl` + folder `<id>/`). Whether the desktop app uses the
  same mark is unknown.
- **Delete (archive only)** removes the CLI's transcript, our file, then the checkpoints (`GitCheckpointService.DeleteSnapshotsAsync`, by
  session id and by the shas in the messages). Refused while `claude agents` lists the session as running; a transcript in use → nothing is deleted.
- **`session.id` (host→web):** a new chat's record gets the CLI's id at the end of its first turn; the page kept the old one, so renaming
  such a chat was not saved and the lists did not recognize it.
- **Checked:** unit tests (`ChatLifetimeTests`, `ChatStripTests`), the browser mock, and one run on a **copy** of a real history (105 chats, 18,928
  messages: all still there, 64 archived, file 7.8 → 2.5 MB). **⚠ Needs manual VS verification:** drag & drop inside the tool window,
  Alt+digits, the first start with an old history file.

## Chat tabs — several sessions in one panel (1.4.0, 2026-11-18)
**The strip, its limit, the ✕ / "+", the history panel and the restart are described above since 2.0.0**; the rest applies unchanged.
Design rationale and the phase plan: **`docs/multi-session-tabs-plan.md`**. Current state:
- **What:** one chat per tab, title + status marker each. Rename = the pencil of the active chat or a double-click on its title. A single
  chat looks like a title. Markers: spinner = working · orange = needs you (permission / question / plan) · green =
  finished while you were elsewhere (cleared when the tab is shown) · red = error. **Remote Control button on each tab**
  (2026-12-22, user request; it was in the header): appears like the pencil on hover of the **active** tab (on a narrow background tab it would cover the
  spot you click to switch), and stays on any tab in the accent color while on or armed (it replaces the accent marker). While on,
  a click selects a background tab, on the active one it folds the panel. Collapsed,
  not `display: none`, so the Tab key still reaches it.
- **Host split:** `Bridge/WebViewBridge.cs` = the **chat host** (one per tool window: WebView, `Post`, options,
  usage meters, theme/fonts, model catalog, banners, `ManagementPanel`, workspace switching, active document,
  attachments from outside the page, and the **shared** `SessionHistoryStore`, `GitCheckpointService`,
  `EditReviewController`, `WindowsToastNotifier`); `Bridge/ChatSession.cs` = **one tab** (nested class
  `WebViewBridge.ChatSession`: `ClaudeSessionService` + process host, its **own** `McpPermissionBridge` (own
  port + config file), the chat record it shows, all turn state — permissions/questions, checkpoint turn state,
  end-of-turn review, shell calls, background tasks, Remote Control, the active-file toggle, plan mode).
  The nested class reaches the host's shared services through forwarding properties (`_history`, `_package`, …).
- **Routing:** every host→web message of a tab carries **`tab`** (`ChatSession.Post`); every web→host message
  carries the page's context tab (`post()` in app.js) and the host routes session messages by it
  (`TabFor` → `ChatSession.HandleMessage`; unknown/absent → the active tab), the rest is shared. **Exception:**
  `manage.*` uses `tab` for the plugins panel's own tabs — both sides skip those (`isPanelMessage`).
  A closed tab posts nothing more (`_closed`), and the page drops messages of unknown tabs.
- **Global vs. per tab:** model, effort, permission mode and Ultracode **belong to the tab** (since 2026-12-22,
  `Core/ChatModeSettings`, `ChatSession.HandleModeChange`); the auto-accept/review toggles stay **persisted options** shared by all
  (`SyncAllTabsFromOptions`). The last choice is also the start value of the next new tab (the `Default…` options). Open
  tabs get theirs back after a restart (`SessionRecord.Mode`, saved **for open chats only**): a chat opened from the history
  runs in the tab's mode, so an old one never silently returns in Bypass. Approving a plan switches only that tab to
  Auto-accept. The Model · Mode pill shows the active tab.
- **Keyboard (2026-12-22):** Ctrl+Page Up/Down and Alt+1…9 (0 = the tenth) switch between the visible chats. **Ctrl+.** goes to the next open approval or question
  (also in another tab); a pill does the same while one is out of view. On a permission card reached that way single keys
  answer: A approve / accept all, Shift+A always, O open in editor, R reject, W reject with a reason, Esc back to the prompt.
  The keys are bound to `.key-focus`, which only the jump sets — a click on a card or typing never turns them on, and key
  repeat is ignored, so nothing is approved by accident. **⚠ Needs manual VS verification** (does VS let the keys through?).
- **Find in chat (Ctrl+F, 2026-12-22):** until then Ctrl+F opened **WebView2's own find bar**. That is a separate native window;
  inside VS, clicking elsewhere while it was open left the keyboard stuck in it until VS was restarted (user report with
  1.4.6; the host has no API in our SDK version to close it). The page now takes Ctrl+F, F3 and Ctrl+G itself (window capture
  listener, `preventDefault`) and shows `#find-bar`, part of the transcript area. Matches are `Range`s marked with the CSS
  Custom Highlight API — no DOM changes while an answer streams; text is joined across inline elements, never across blocks; the
  content of collapsed cards is not searched. A `MutationObserver` refreshes at most every 400 ms without moving the view. Esc closes it from
  anywhere (menus and dialogs first); a tab switch searches the other chat. `AreBrowserAcceleratorKeysEnabled` stays on: off
  would also take zoom and reload. **⚠ Needs manual VS verification.**
- **History store:** no single `Current` any more — the records of the strip are **open**; empty records are never listed or saved.
  **One chat, one tab:** loading a chat that is in the strip selects it (`TabShowing`) — two CLI processes must not resume one session.
- **Workspace switch:** waits until **no** tab has a running turn or remote session; then all tabs but the first
  close (their chats stay in the old workspace's history, saved with its open tabs) and the new workspace's saved
  tabs are restored.
- **WebView reload (`ready`):** `tabs.state` first, then every tab's `session.init` + transcript (+ review list),
  background tasks and remote state.
- **Checkpoints:** one service; all snapshots of a workspace stage through one private index (`ca-index`), so
  snapshot / diff against the work-tree / restore / prune / gc take a **per-repo lock** (static, keyed by repo dir;
  `RestoreAsync` runs the unlocked cores inside it). Not across processes (two VS instances — pre-existing). With
  more than one tab the rewind dialog warns that rewinding files can also undo another tab's changes; a turn's
  diff also contains what another tab changed meanwhile.
- **Edit review:** inline — `EditReviewController.Open` already refuses a second review of a file under review
  (the card stays in the chat). End of turn — a file in another tab's pending review is not reviewed again (note
  in the chat); a tab only cancels **its own** in-editor reviews (`CloseTurnReviews(paths)`, not
  `CloseAllTurnReviews`).
- **Toasts:** tags are per tab (`t2-turn`, `t2-<request id>`, then process-scoped `p<pid>-…`); a click brings VS
  up and selects that tab (`WindowsToastNotifier` now passes the clicked toast's tag).
- **Remote Control:** in **up to 3 chats at the same time** (since 2026-12-22; it used to be one). Every tab has
  its own background session (own CLI process, own link/QR), mirror and prompt queue; the tab running it is locked, the
  others stay usable; the panel shows the active tab's session; a chat running it cannot leave the strip. A workspace switch and a
  sign-out wait until all of them have ended. Exception: the **console** variant (CLI without `--bg`) stays limited to one
  tab (`RemoteConsoleInOtherTab`) — it does not tell its session id, so the import at the end could not tell two apart. On start
  every tab adopts a still-running background session **of its own chat** and imports the one that ended while VS was
  closed (the first tab also those of chats no tab shows) — the first tab used to import all, which left another tab's view
  on the old state. The docs limit Remote Control to one session **per Claude Code process** and name no limit across
  processes. **⚠ Two sessions at once still need a manual check against the real CLI.**
- **Same workspace:** a short hint (once per window) when a tab starts a turn while another one works.
- **WebUI:** per-tab state lives on tab objects; `T` = the tab in context (the active one, or — while a host message
  is handled — the message's tab, `inTab`). The per-conversation fields of `state` are **accessors onto `T`**
  (`TAB_STATE_KEYS`), the former module variables are `T.x`. One transcript container per tab (`.transcript-inner`,
  only the active one shown). Shared DOM (statusbar, composer, the bars above it, remote panel, strip) is drawn only
  for the active tab (`isActiveTab()` guards) and redrawn on a switch (`renderTabChrome`); the composer's text and
  caret are saved per tab, a background tab's queued prompt is sent from that saved text. The browser mock runs one
  simulated session per tab (`createMock(tabId)`).
- **Contract:** host→web `tabs.state { tabs: [{ id }], activeId, max }`, `session.title { title }` (the strip
  follows the auto-title of a new chat); web→host `tab.select { id }` (`tab.new` / `tab.close` are gone since 2.0.0).
  **Deviation from the plan:** `tabs.state` carries no `title`/`state`/`unseen` — the page derives title and
  markers from the tab's own session messages.

## "What's new" popup (1.3.0, 2026-11-10)
- **What:** the first time the panel runs on a newer version, a modal shows the CHANGELOG.md sections since the
  last version the user saw (newest first, at most 5), "Full changelog ↗" (GitHub) + "Got it".
- **Source = the shipped file, no network:** `CHANGELOG.md` is a VSIX content item next to the assembly;
  `Core/ChangelogReader` parses `## [x.y.z] – date` sections (en dash or hyphen; `---`/other `## ` end a section)
  and picks `lastSeen < v <= installed` (`System.Version`, numeric).
- **State:** `AstrogatorOptions.LastSeenVersion` (WritableSettingsStore; the settings window carries it over
  unchanged). Host `SendWhatsNew()` runs at the **end of `ready`** — after `session.init`, which may open the
  first-run consent popup: the page then queues the popup until the consent's Save. Rules: installed ≤ last seen →
  nothing; **no** recorded version + no consent decided yet = **fresh install** → only record it; no recorded
  version but consent decided = upgrade from ≤ 1.2.1 → the current version's section; nothing to show → record.
- **Contract:** host→web `whatsnew.show { version, entries: [{ version, date, markdown }] }`; web→host
  `whatsnew.seen { version }` — sent **when shown** (shown = seen; it never repeats, even if VS closes with it open).
- **Rendering:** the chat's `renderMarkdown` with `refs: false` (its own small renderer went when that one learned headings
  and nested lists, 2026-12-22).

## Plugins, skills & MCP panel (1.3.0, 2026-11-10)
Design rationale, the verified CLI facts and the phase log: **`docs/plugins-skills-plan.md`**. Current state:
- **Entry:** gear popover → "Plugins, skills & MCP…" → `.manage-sheet` over the chat (own element in
  `#overlay-layer`, *not* `openModalEl`: confirmation/form dialogs open above it; Esc closes a dialog first, the
  sheet on the next Esc). Tabs Installed · Discover · Skills · MCP servers · Marketplaces, each loaded on first view.
- **Layers:** `Core/CliCommandRunner` (hidden process, stdout/stderr **apart**, stdin, tree-kill) →
  `Core/ClaudePluginClient` (`claude plugin … --json`; result = last stdout line) · `Core/ClaudeMcpClient` (config
  from `~/.claude.json` / `.mcp.json`, status from `claude mcp list` text) · `Core/SkillCatalog` + `Core/ClaudeSettingsFiles`
  (no CLI command for skills) → `Bridge/ManagementPanel` (`manage.*`, actions serialized) → WebUI.
- **The only settings keys the extension writes itself:** `skillOverrides`, `disableBundledSkills` (skills) and
  `enabledMcpjsonServers` / `disabledMcpjsonServers` (project MCP approval, local settings). Read right before
  writing; an unreadable (invalid JSON) file is never overwritten. Everything else goes through the CLI.
- **Pitfalls (all measured against CLI 2.1.319 — re-test on CLI updates):**
  - `--json` failures print the human line on **stderr after** the JSON line → never merge the streams for parsing.
  - "Already enabled/disabled" = `outcome:"failed"` + `alreadyInGoalState:true`, exit 0 → treat as success.
  - Through a .NET pipe `mcp list` prints the **console fallback symbols** (`√ Connected`) → status by word.
  - `plugin list` has scope **`synced`** (claude.ai) → read-only like `managed`.
  - `plugin details` and `mcp list/get` are **text only**; `mcp get` prints header values in clear text (we never
    call it; the panel shows names only).
  - **`claude -p` turns load project `.mcp.json` servers without asking** (docs) → in VS only *Reject* changes
    anything; *Approve* matters for the interactive CLI.
  - `claude mcp login` needs an interactive terminal (paste of the redirect URL) → only a hint in the panel.
  - Project/local scope commands act on the **working directory** → always pass the workspace as cwd.
  - **`claude -p /cost` is NOT free** (went to the model, ~$0.19, 2026-11-10) — don't use it to probe `system/init`.
  - **Sheet layout:** head, tab strip and footer are `flex: 0 0 auto`, only `.manage-body` scrolls (`flex: 1 1 0;
    min-height: 0`). The tab strip's `overflow-x: auto` makes its flex minimum height 0 — with the real Discover
    catalog the list squeezed the tabs away entirely (user report, fixed before release; the 5-row mock never
    overflowed — test the sheet in a short window).
- **Reloading (2026-12-22):** the page keeps list and scroll position until the new list is there (rows of a running action
  stay "Working…" so long); the host reads a list again when it was requested during a read. A plugin without
  details can still be updated and removed.
- **Testing without touching the user's setup:** set `CLAUDE_CONFIG_DIR` to a temp folder (marketplaces, plugins,
  `.claude.json` and settings all move there) and use a temp workspace; that is how phases 1 and 4 were verified.

## Undoing a change at the end of a file (2026-12-22)
Found while testing in Visual Studio: keep one change, undo the deletion of the last line of a CRLF file without a final line break → a lone `\n`
before the restored line. `LineDiff` keeps the `\r` on each line and the last line has none, so an unchanged line that is last in only one of the two
texts has the wrong break once the change below it is undone (appended lines undone: a stray `\r` at the end of the file). `ReconstructUnit` now
takes that line from the original. Tests: `TurnReview_KeepFirst_UndoLastChange_KeepsTheLineBreaks`.

## Rocket stage (2026-12-22)
User request. Replaces the "working" line at the end of the transcript. `WebUI/stage.js` (`AstroStage.create`) + `app.css` "Rocket stage"; the host
only knows the switch `ShowRocketStage` (`appearance.state.showStage`).
- **A row of its own** (`#stage`, 94 px, no background) between the live lists and the composer; `margin-bottom: -9px` covers the composer's padding
  and border, so the rocket stands on the border. Not an overlay: nothing in the transcript is ever covered. `pointer-events: none` except Stop.
- **Rocket, astronaut and bubble sit in the middle of the panel** (`--ship: max(38px, 50% - 170px)`, user decision 2026-12-22); only in a narrow panel
  they move to the left edge. Stop stays at the right edge.
- **The astronaut is the logo itself** (`logo.png`), cut with `clip-path` into body, head and waving forearm. A redrawn vector figure was rejected
  (user: not the same robot). Only the eyes and the other mouths are drawn over it (`FACE`, in logo coordinates). **A new `logo.png` needs new clip
  paths and face coordinates.** The face in the window is the same picture, zoomed to the visor.
- **States:** app.js `renderStage` → `stage.set(tabId, idle | work | ask | error, "done" | "stopped")`. `pos` 0 beside the rocket · 1 aboard ·
  2 in the air walks step by step towards `goal`; a change of mind takes effect after the current step. Another chat than before → shown at once, no
  show (`place`). Landing waits 600 ms, so a queued prompt or a follow-up turn goes on flying. He jumps *behind* the rocket (user decision), shrinking to
  fit behind the hull. The turn never waits for any of this.
- **Lines** come from `config.js` (`workingPhrases`, `idlePhrases`, `askingPhrases`, `landedPhrases`, `stoppedPhrases`, `errorPhrases`). New content
  brings a new working line, at most every 5 s; idle lines change every 16 s.
- **Plain line** (`.stage.plain`: text + Stop, only during a turn): switched off, or panel lower than 400 px. **Still:** reduced motion and a hidden page
  jump to the end state; under reduced motion the sky stands still, too.
- **Cost:** transform and opacity only; landed, nothing runs except a short gesture every few seconds.

### Seasonal events (2026-12-23)
User request. `WebUI/seasons.js` (`window.AstroSeasons`) holds the calendar, the pictures and the shows; `stage.js` puts them up (`dress`) and calls
the shows (`nextShow`/`perform`); lines in `config.js` (`seasonPhrases`, mixed in among the usual ones). Outside the events the stage has no extra
element and no `data-season`, so it looks and behaves as before.

| Event | Days (local time) | Landed | In the air |
|---|---|---|---|
| `winter` | Dec 1–30 | Christmas tree, gifts, snowman, firs; lights blink, snow falls; Santa hat | Santa's sleigh passes |
| `newyear` | Dec 31 + Jan 1 | he swings a sparkler and skyrockets go up from the crates; champagne; party hat | fireworks |
| `easter` | Monday before Easter – Easter Monday | nest, chick, tulips, egg; a bunny peeks out from behind the rocket; bunny ears | the bunny on a carrot rocket, tumbling eggs, an egg as planet |
| `valentine` | Feb 14 | roses, chocolates, mailbox, heart balloons; hearts float up; heart headband, a rose in his hand | a winged letter, hearts, a heart as planet |
| `april` | Apr 1 (before `easter`) | the rocket stands on its nose until he is aboard; rubber duck, banana peel, jack-in-the-box, red button; propeller cap and joke glasses | backwards (the sky runs the other way), rubber duck, falling odds and ends |
| `birthday` | Jun 16 (first published on GitHub) | cake, gifts, balloons, confetti; party hat, a balloon in his hand | balloons, confetti |
| `halloween` | Oct 28 – Nov 1 | pumpkins, grave of a bug, dead tree; a ghost peeks out; witch hat | a witch, bats, a pumpkin as planet |

- **Switch:** `SeasonalEvents` (default on; settings window "Appearance", below the rocket, only with it) → `appearance.state.seasonalEvents` → `stage.seasons`.
- **No dates or years** in the pictures, the lines and the changelog (user decision 2026-12-23); the days are only in the code and in this table.
- **Preview any time in the browser:** `WebUI/index.html?season=winter|newyear|valentine|april|easter|birthday|halloween|none`.
- The day is checked with every new line, so an open panel changes by itself after midnight.
- **Room:** the first piece stands left of the rocket in every panel (`--ship` is at least 66 px during an event); the others need 480, 600 and 720 px
  (`.w1`–`.w3`). Nothing reaches above the row (fireworks included), so the transcript stays uncovered.
- **No endless animation:** shows are one-shot Web Animations every few seconds; their elements (`.sg-guest`) remove themselves. Reduced motion →
  decoration only. The hat is a separate picture because `.sg-head` is clipped; it is in logo coordinates, like the face.

## Stop button & prompt queue (2026-11-04)
- **Pure web-side** (`app.js` "Prompt queue", `index.html` `.send-slot`, `app.css`) — no new host↔web message:
  a queued prompt reaches the host as an ordinary `prompt.send` once the turn is over.
- **Since 2026-12-22 Stop lives in the rocket stage** (`.sg-stop`, right edge, always in view; see "Rocket stage"). Before that:
- **Stop lived in the working indicator** (the line with the rocket at the bottom of the transcript): a small
  "■ Stop" pill (`.wi-stop` → `requestStop`) — user decision 2026-11-04 (a first version floated it above
  the send button). **Right-aligned since 1.2.1** (`margin-left: auto`): right after the one-liner it moved
  with every dot step (1 → 3 dots) and every phrase change. The dots also reserve the width of "···" (an
  invisible `::before` in the same grid cell) so the line itself no longer jitters. Measured: one stop
  position across six phrases + the waiting state (a one-time 10 px shift when the transcript scrollbar appears). The indicator now shows for the **whole turn**, i.e. also on
  **"Awaiting approval"** (`showWorkingIndicator(waiting)`: class `.waiting`, rocket rests, no dots, text
  "Waiting for your answer"; `refreshWorkingPhrase` leaves that text alone; back to a random phrase on
  `working`). Before, the combined send/stop button showed a disabled Send there — no way to stop while a
  prompt was open. Scrolled far up, the stop is out of view (the jump-to-bottom pill brings it back).
- **Send button, three faces** (`updateSendEnabled`): **Send** (idle) · **Queue** (`.queue`, a turn runs;
  enabled when there is text or an attachment) · **✕** (`.unqueue`, a prompt is queued). Enter does what the
  button does (`submitComposer`).
- **Queued** (`state.queued`, `setQueued`): the textarea is `readOnly` and dimmed, attachment ✕ hidden, hint
  "Queued · sends when Claude is done" replaces "Shift+Enter for a new line". One slot only — the queued text
  *is* the composer. **✕ or Esc** takes it back (editable again). Anything else that changes the composer
  (`addAttachment` — file picker, paste, drag-and-drop, `attach.added` —, `composer.append` from the editor's
  context menu, a slash command from the menu clearing a "/…" input) **un-queues** it (`unqueueForEdit`): the
  prompt is no longer the one the user armed; they queue it again.
- **Turn end** (`applyStatus`: working/waiting-permission → anything else → `sendQueuedPrompt(state)`):
  - normal end (`ready`) → `setTimeout(sendPrompt, 0)` — after the rest of the status update — i.e. exactly
    like pressing Send (bubble, `prompt.send`, composer cleared).
  - **Stop** (the host answers a stop with plain `ready`, so the web side remembers the click:
    `stopRequested`, reset when a new turn starts) or **`error`** → **not sent**; it stays in the input,
    un-queued, with an 8 s notify ("… your queued prompt was not sent. It is still in the input.").
  - `waiting-permission` ↔ `working` round-trips are not an end.
  - In a **background tab** (1.4.0) the queued prompt is sent from that tab's saved composer text.
- **Host race (fixed 2026-11-23, colleague report "queued prompts are not always sent"):** `ClaudeSessionService`
  raises `TurnCompleted` while its busy flag is still up — the handler posts `status: ready`, the page sends the
  queued prompt 0 ms later, and the flag only drops after the rest of the handler (toast, usage, checkpoint, save).
  `HandlePromptSend` used to **drop** a prompt that arrived while busy — the page had already shown the bubble and
  cleared the input, so the prompt was lost (sporadic: typing by hand is never that fast). Now the tab holds it
  (`_deferredPrompt`) and runs it on the new **`TurnReleased`** event (raised right after the flag drops, in all
  three release paths: `RunTurnAsync`'s `finally`, `HandBack`, `OnExit` of a follow-up turn). Should a CLI follow-up
  turn take the flag in between, the prompt waits for that one to end. `TurnCompleted` itself stays before the
  flag drops on purpose: its handler still clears the old turn's state, a new turn must not start under it.
- **Verified (2026-11-04, browser):** mock adapter — queue during a turn, approve the open cards, the queued
  prompt is sent as the next turn; Enter queues, Esc un-queues; Stop keeps it + notify. Fake-host page
  (`chrome.webview` stub) — `status:error` keeps it + notify; queued through `waiting-permission` → exactly one
  `prompt.send` at `ready`; `attach.added` / `composer.append` un-queue. Layout at 800 and 380 px. Re-checked
  with the stop in the indicator: shown on working + waiting ("Waiting for your answer"), always the last
  transcript node, its click keeps the queued prompt + notify, a normal end still auto-sends.

- **Stop works from the first moment (2026-12-22):** the turn used to become busy only once the CLI was about to
  start, so a Stop during "Creating checkpoint…" (or the capability probe, or the ≤ 5 s wait for the previous
  process) found nothing to stop: the chat said "Turn stopped" and the prompt ran anyway. The checkpoint is now the
  `prepare` step **inside** `ClaudeSessionService.RunTurnAsync`, which takes the busy flag at once on the calling
  thread; `StopTurn`/`Shutdown` also cancel `_startCts`. Such a turn ends with `ClaudeTurnExit.NeverStarted` (a
  pending rewind note is kept for the next prompt, no "after" snapshot). An abandoned snapshot finishes on its own.
  Same root cause, fixed with it: a workspace switch or tab close while a turn was starting.
- **Slash commands during a turn (2026-12-22)** used to clear the input and vanish. They now take the composer's queue
  slot (`T.slashCommand`) and run via `slash.run` at the turn's end; ✕/Esc/Stop/error as for a queued prompt.
  `/clear`, `/help`, `/login`, `/logout` run at once. A `slash.run` that beats the busy flag is held in
  `_deferredPrompt` like a prompt. While Remote Control is active, autocomplete and `runSlash` are locked like the "/"
  button (the text stays in the input), and `HandleSlashRun` refuses on the host side.

## `+` menu & @-mentions (2026-06-03)
- **Search on the host (2026-12-22, `Core/WorkspaceFileSearch`):** every change of the "@…" text sends `files.search`; the host
  ranks the whole workspace (up to 50 000 entries — the page used to filter the first 2000 and missed the rest of a big
  repo). Order: the file's name, its start, a word in it, its initials ("gcs"), any part, a folder name, the letters in
  order; with a slash the start of the path, then folder and file abbreviated ("co/git"). Unity's `.meta` files come last.
  `WorkspaceFileIndex` keeps the list (10 s; an older one is used at once and renewed in the background). Until the answer
  arrives the old list stays on screen, and Enter then takes the best hit of the **new** one.
- **Unity projects:** `Library`, `Temp` and `Logs` are skipped when `Assets` and `ProjectSettings` lie next to them.
- Paths with spaces are inserted as `@"…"`, for folders with the caret inside the quotes (drill-down).
- *Add file…* → file picker (`attach.files` → `attach.added` chips).
- *Add context…* → inserts `@` at the caret; `@` autocomplete opens (files + folders,
  filter while typing, folder selection drills further). Typing `@` directly triggers it too.
- *Browse the web* → inserts `@browser:` at the caret (no autocomplete for it).

## Settings (own settings window, 2026-06-04; storage since 2.0.3: `settings.json`)
- **Why the switch:** The Unified-Settings **in-proc API does not work in VS 2026** —
  `GetServiceAsync<VisualStudioExtensibility>()` permanently throws `ServiceUnavailableException`
  ("service unavailable"), even after 30 s of retries. The in-proc Extensibility service host
  is never started despite a correct VSIX (`.vsextension/extension.json`, `ExtensionType=VSSDK+…`);
  the 17.14 SDK is the latest version (no 18.x). Hence the entire
  Extensibility hybrid layer was **removed** (Extension class + `SettingDefinitions` deleted,
  `VssdkCompatibleExtension` + Extensibility packages from the csproj, `ExtensionType` from the
  manifest → back to **pure VSSDK**; the MSB4011/CEE0027 warnings are gone with it).
- **Storage since 2.0.3:** `settings.json`, shared with the app (see "One data folder"). **Before:**
  `Services/AstrogatorSettingsStore` wrapped the classic **`WritableSettingsStore`**
  (`ShellSettingsManager` → `SettingsScope.UserSettings`, collection `CodeAstrogator`).
  Always available in-proc, synchronous, no preview API. The package reads at load into the
  `AstrogatorOptions` snapshot (`GetOptions()`), writes via `SaveOptions()`/`UpdateOptions()`
  and still fires `OptionsChanged` (Theme/Verbosity take effect live).
- **Settings UI:** `ToolWindows/AstrogatorSettingsWindow` (hosted VS `DialogWindow`, WPF in
  code, VS-theme-aware). Opened via the gear popover → "Advanced options…" (`options.open`
  → `Package.OpenOptions()` → `ShowModal()`). **Layout (v0.4.1):** content sits in a `ScrollViewer`;
  the window uses `SizeToContent.Height` **capped by `MaxHeight = WorkArea.Height − 40`** so it never
  exceeds the screen — past the cap the ScrollViewer scrolls (small-screen safe). Checkbox labels are
  wrapping `TextBlock`s (`MakeCheck`, `VerticalContentAlignment=Top`) so long descriptions don't clip
  at the right edge. Options editable (TextBox/Combo/Checkbox;
  Model/Effort have been popover-controlled since 2026-06-05 and are no longer here,
  Browse button for the CLI path), **"Reset to defaults"** (= `new AstrogatorOptions()`, only loads into
  the form, persists only on Save). The `IncludeSelectedLines` checkbox is greyed out when
  `AutoAddActiveFile` is off.
- **Buttons & persistence semantics (changed 2026-06-04):** Bottom left **"Reset to defaults"**,
  bottom right **"Cancel"** + **"Save"**. **Save** (`IsDefault`, Enter) → `ApplyAndPersist`
  (`UpdateOptions` → store write + OptionsChanged) + Close; **Cancel** (`IsCancel`, Esc) and the
  window X → **discard** (no writing). Previously every close persisted
  (`OnClosed` removed) — a deliberate behavior change on request (explicit Save/Cancel).
- **Theming (2026-06-04, 2nd iteration):** Every input control gets the **VS-themed
  style** via `SetResourceReference(StyleProperty, VsResourceKeys.…StyleKey)`
  (`TextBoxStyleKey`/`ComboBoxStyleKey`/`CheckBoxStyleKey`/`ButtonStyleKey`). The window `Background`/
  `Foreground` (VsBrushes.Window/WindowText) remains for the surface + labels.
  - **Why not just brushes:** The first attempt set only `Background`/`Foreground`/
    `BorderBrush` via `CommonControlsColors` brush keys. That works for `TextBox` (the template uses
    `TemplateBinding Background`), but **not** for `ComboBox`: its default WPF template has
    its own toggle-button chrome → dropdowns were light grey with unreadable text in Dark mode.
    The `VsResourceKeys` styles replace the complete template (incl. dropdown popup, hover,
    glyphs) theme-correctly for Dark & Light. Local values (MinWidth/Padding) are preserved.
- **Gear write paths** (`theme.setMode`/`verbosity.set`) set the snapshot and call
  `SaveOptions()` (instead of the former `PersistSetting`).
- On store errors: `RecordSettingsError` → `%LocalAppData%\CodeAstrogator\settings-error.log`
  + the bridge shows a ⚠ system note on `ready`; defaults still apply.

## Retention / on-disk cleanup (2026-07-13, checkpoints added 2026-08-28)
- **What:** optional auto-cleanup of the data areas under `%LocalAppData%\CodeAstrogator`:
  pasted-**image** files (`pasted\`), `AstrogatorOptions.PastedRetentionDays` (default **30**, int days, **`0` = keep forever**), and
  checkpoints. **Chats follow Claude Code's own period since 2.0.0** (`HistoryRetentionDays` is gone) — see "Chat strip, history and archive". Presets in
  `RetentionDayChoices` = {0,7,14,30,60,90,180,365}.
- **Settings UI:** "History & storage" section in `AstrogatorSettingsWindow` — combos
  (`MakeRetentionCombo`/`SelectRetention`/`SelectedRetention`) mapping friendly labels ("Never" / "N days")
  to the day ints. Persisted as `Int32` in the store; copied in `CodeAstrogatorPackage.Copy`.
- **When it runs:** `CodeAstrogatorPackage.RunRetentionCleanup()` — on **VS startup** (after `LoadSettings`)
  and after **every settings Save** (`UpdateOptions`) so a shortened window takes effect at once. Runs on a
  background thread (`Task.Run`), no-op when all of them are 0.
- **`Services/RetentionService` (best-effort, all try/catch):**
  - *Pasted:* deletes files in `pasted\` with `LastWriteTimeUtc` older than the cutoff.
  - *Checkpoints:* `GitCheckpointService.PruneAllAsync` — third window
    `CheckpointRetentionDays` (default **30**); see the "File checkpoints / rewind" section.
  - *History:* `ChatHousekeeping.SweepAll` — every workspace, only chats the CLI has deleted; holds `DataLock` over read and write.

- **History files are written atomically (2026-12-22, `Core/AtomicFile`):** temp file + `File.Replace`. A kill during the
  old `File.WriteAllText` left truncated JSON; the next load gave an empty store and the next save **erased every chat
  of the workspace**. Now a damaged file is copied to `<file>.corrupt-<time>` before anything is written, and a locked
  one is read again before the first save (`_unread`, its chats are merged in); both are reported as a banner
  (`TakeLoadProblem`). `DataLock` serializes load, save and the retention sweep, also between processes.

## File checkpoints / rewind (2026-08-28)
Desktop-app parity feature: every message can be rewound to. Plan + research on how Claude Desktop /
the VS Code extension behave: `docs/git-checkpoints-plan.md`.

- **Storage = shadow repo.** A git dir at
  `%LocalAppData%\CodeAstrogator\Checkpoints\<sha1(workspace path)>\.git` whose **work-tree is the
  solution directory** (`git --git-dir=… --work-tree=… …`). Created lazily as `git init --bare` +
  `core.bare=false` (so the `--work-tree` we always pass is accepted), `core.logAllRefUpdates=false`
  (no reflogs → a deleted ref really releases its objects), `core.autocrlf=false`, `gc.auto=0`,
  local `user.name`/`user.email` (commits without a global git identity) and `commit.gpgsign=false`.
  A `meta.json` next to it records the original workspace path.
  The user's own `.git` is never touched — git always excludes a directory called `.git` from
  `add -A`; the project's `.gitignore` files apply automatically, and a project to which **no** `.gitignore` applies gets
  a default exclude list in `info/exclude` (bin/obj/.vs/node_modules/…).
- **Byte-exact (2026-12-22).** The project's `.gitattributes` apply in the shadow repo, too, so `* text=auto` normalized line
  endings on `add` and a rewind wrote them back differently. `info/attributes` (which beats every `.gitattributes`)
  is `* -text -ident !working-tree-encoding`. Projects with attributes get their index rebuilt once
  (`EnsureExactBytesAsync`, config `ca.exactBytes`) — the first checkpoint after the update takes longer. New snapshots carry
  the trailer `ca-exact-bytes: 1`; against an older, converted one, differences only in line endings are not changes, and
  a restore from it runs without the attributes file, so the project's own conversion applies as it did then.
- **`.gitignore` above the solution (2026-12-22, `EnclosingGitignore`).** The work-tree is the solution folder, so git never
  saw the ignore files between it and the outer repo's root. Their rules are rewritten relative to the solution and go into
  `info/exclude`, after the filter block (a whitelist's `!*.cs` would bring `bin/obj` back). Ignored entirely when the
  outer repo ignores the solution folder itself — everything would be excluded.
- **Nested git repositories (2026-12-22).** `add -A` records a folder with its own `.git` as a link (its files were not covered), or
  fails when it has no commit yet. `AddNestedReposAsync` adds their files one by one, listed by the nested repo itself
  (`ls-files -c -o --exclude-standard`, so its own ignore rules count) and run through the same filter; the folders are
  excluded from `add -A` by a block in `info/exclude`. A snapshot that only has the link leaves the files of that repo alone.
- **A snapshot is a parentless commit behind its own ref.**
  `GIT_INDEX_FILE=<gitdir>\ca-index git add -A` → `write-tree` → `commit-tree <tree>` (no `-p`) →
  `update-ref refs/ca-checkpoints/<session>/<messageId>-pre|-post`. Consequences that drove the
  design: pruning is `update-ref -d` + `gc --prune=now` (no history rewrite), and a snapshot's sha
  never changes, so the shas persisted in the chat history stay valid forever. Objects are
  content-addressed, so an unchanged repo costs ~nothing per snapshot. Our own index file keeps the
  repo's default index (and therefore all diffs) independent of anything else.
- **Two snapshots per turn — the reason bash changes are covered.** `-pre` is taken **before** the
  CLI starts (awaited, so an edit made during the turn can't land in its own "before" state); `-post`
  in `OnTurnCompleted` (also after Stop/error). "What did Claude change in turn k" is therefore the
  **diff `pre(k)..post(k)`**, which includes `Bash` (`sed -i`, `rm`, `mv`), scripts Claude started
  (`python fix_all.py`), subagent edits and formatter side effects. The desktop app can't do this —
  it tracks only Write/Edit/NotebookEdit. Edits the *user* makes between turns fall between
  `post(k)` and `pre(k+1)` and are thus **not** in the default restore scope.
  Missing `-post` (crash/kill) → `pre(k+1)` is the fallback bound and the preview says so
  (`postMissing`).
- **Size control (measured 2026-08-28).** A Unity workspace produced **2.14 GiB in 24 758 loose
  objects from just five snapshots** — 26 232 tracked files, of which a single 1.1 GB profiler capture
  and ~600 MB of committed Bakery/OptiX DLLs were nearly everything. The number of snapshots was
  never the problem; one full snapshot of such a project is. Two measures:
  - **A configurable filter (`CheckpointFilter`) decides what goes in:** a size limit
    (`CheckpointMaxFileMb`, default **10**, `0` = no limit) plus an extension list
    (`CheckpointExtensions`) read either as a **blacklist** (default, seeded with
    `DefaultCheckpointExtensions`: binaries and build output, archives, installers, dumps and logs — since
    1.0.1 also media/3D/fonts/native libs, see "Git LFS bypassed everything" below)
    or as a **whitelist** (`CheckpointExtensionsAreWhitelist`). All three live in the settings window;
    `WebViewBridge.BuildCheckpointFilter` assigns them to the service in the ctor and in
    `OnOptionsChanged`, so a change applies to the next snapshot.
  - **Enforced in two places, and both are needed.** The rules go into `info/exclude` as patterns
    (blacklist → `*.exe`; whitelist → the `*` / `!*/` / `!*.cs` idiom), rewritten before every
    `add -A` so untracked files are never staged. And `ApplyFilterAsync` re-checks the freshly written
    tree (`ls-tree -rl` knows every blob's size — no directory walk) and drops offenders from our
    index with `update-index --force-remove`, then writes the tree again. Without that second step a
    path that was tracked *before* the filter changed would stay in, because an ignore rule doesn't
    untrack anything. Size-based drops are additionally recorded as literal paths in `info/exclude`
    (no pattern can express a size). **Before every snapshot `StillOversizedPaths` keeps only those still over the
    limit on disk (2026-12-22)** — git never looks at an ignored path again, so until then a file that was too big
    once stayed out for good, also after the limit was raised.
    A rewind never touches filtered files. For that every snapshot names what it left out because of its size
    (commit-message lines `ca-oversized: <path>`): a big file replaced by a small one has a new creation time and
    would look "created since" → deleted by the rewind. Snapshots without these lines (before 2.0.0) only have the creation-time check.
  - **Objects get packed.** `gc.auto=256` (instead of the earlier `0`) plus `MaintainAsync`
    (`gc --auto --quiet`, fire-and-forget after the post-turn snapshot). `gc.pruneExpire=1.hour.ago`
    cleans up the one orphan the oversized path leaves behind on its *first* snapshot, where the blob
    is written before we know its size — otherwise git would keep it for two weeks.
  - Existing oversized objects stay reachable through the snapshots that already reference them, so
    only retention or "Delete all checkpoints now" reclaims them.
- **The private index repairs itself (2026-12-22).** A `ca-index.lock` left by a killed git blocked every later
  checkpoint without a word. It is removed when nobody has it open and it is older than 2 s (age and
  deletion go through one file handle, never the path — git may have renamed the file meanwhile, and a missing
  path is "old"). A damaged index, or one naming blobs a gc removed, is
  rebuilt once with the
  first-snapshot timeout. Before every gc, `refs/ca-keep/index` pins what the index holds (git doesn't know `ca-index` as
  a root; a preview creates no ref). Other VS instances wait on `Checkpoints\<hash>.lock`.
- **Moves and casing (2026-12-22).** A move keeps the creation time, so it looked like "existed before" and stayed next to the
  restored original. It is undone only with identical, non-empty content, the old path gone and an NTFS change time
  after the checkpoint; renamed **and edited** files stay (`RestoreResult.LeftInPlace`, listed in the rewind note).
  `D Foo.cs` + `A foo.cs` is one `M` (`CurrentPath` = present spelling); it used to delete the file.
- **Results are per file (2026-12-22).** `Error` = no file was rewound; anything partial is in `Skipped` + `SkipReasons`
  (tooltip in the rewind note). The conversation is marked as discarded only after the files were rewound. Links are
  checked in every folder up to the workspace root (git follows junctions). Pathspecs are `:(literal)` — `[id]` is a
  folder name. Switching the dialog's scope clears files + ticks and disables both rewind buttons until the answer for
  that scope arrives (a quick click used to rewind the other scope's list).
- **Git LFS bypassed everything (found 2026-10-29: 15.8 GB of checkpoints, 15.6 GB of it `.git/lfs`).**
  The project's `.gitattributes` (`*.png filter=lfs …`, in Unity projects also `*.prefab`/`*.unity`/`*.asset`)
  applies in the shadow repo too, and the clean filter comes from Git for Windows' **system** gitconfig. So
  `add -A` ran `git-lfs clean` on every LFS-tracked file: the content went **uncompressed into
  `.git/lfs/objects`** — not git's object store, so `gc --prune` never reclaimed it — and the tree got a
  ~130-byte pointer, so the size limit never saw the real size (13 MB `.tga`s went in at "130 bytes"). One
  Unity workspace: 12.2 GB in `lfs/` vs. 89 MB of git objects; 9.2 GB still referenced (`.tga` 2.0 GB,
  `.hdr` 1.8 GB, `.png` 1.6 GB, `.wav` 0.5 GB, `.a` 0.4 GB, `.fbx`, … — the scenes/prefabs/anims only
  ~0.3 GB), 3 GB orphaned by pruned snapshots. Fixes:
  - **Every git call runs with the clean filter off** (`NoLfsClean`: `-c filter.lfs.clean= -c filter.lfs.process=
    -c filter.lfs.required=false`, added in `RunAsync`) → every file is an ordinary zlib-compressed,
    delta-packable, prunable blob with its real size. Not only `add`: a command that writes the index
    re-hashes **racily clean** entries (file mtime = index mtime) through the clean filter — `write-tree`
    right after `add` started `git-lfs filter-process` in ~1 of 8 runs (caught with `GIT_TRACE` in the test). `checkout` (rewind) keeps the filters: a pointer from an older snapshot is
    smudged back to the real content from our `lfs/` store, and plain content passes smudge unchanged
    (git-lfs warns "should have been a pointer", exit 0) — both verified with git-lfs 3.x.
  - **One-time index reset** (`MigrateLfsIndexOnceAsync`, config `ca.lfsMigrated`): git keeps an index
    entry whose file is unchanged on disk, so the pointers would have stayed forever; dropping our private
    `ca-index` once makes the next snapshot hash the real content (slower once).
  - **`PruneLfsStoreAsync`** (part of every retention sweep): deletes `lfs/objects` files no remaining
    pointer blob names (`cat-file --batch-all-objects --batch-check` → blobs < 1 KB → `cat-file --batch` via
    stdin → `oid sha256:`), the whole store once nothing references it. `RunAsync` got an optional `stdin`.
  - **Media in the default blacklist** (`DefaultCheckpointExtensions`, 1.0.1): images, audio/video, 3D/DCC
    files, fonts, native libs (`.a`, `.dylib`, `.aar`, `.jar`, `.unitypackage`, …). A stored list that still
    equals the pre-1.0.1 default (`LegacyDefaultCheckpointExtensions`) is lifted on load
    (`UpgradeDefaultExtensions`); an edited list stays as it is. "Skip all LFS files" was tried and dropped:
    Unity projects keep scenes/prefabs (text, edited by Claude) in LFS too.
  - **Already-tracked but now excluded paths are untracked before `add`** (`ls-files --cached --ignored
    --exclude-standard` → `update-index --force-remove`), so a newly blacklisted extension isn't even read.
    ~3 s on 60 000 tracked paths, so only when the `info/exclude` text changed since the last check
    (`_checkedExcludeRules`, i.e. once per VS session and after a filter change).
  - **First snapshot of a workspace gets a long timeout** (`FirstSnapshotTimeoutMs` = 5 min per git call when
    our `ca-index` doesn't exist yet). The statusbar still says just "Creating checkpoint…"; `IsFirstSnapshot`
    adds the explanation as its tooltip (`status.detail`, new optional field → `#status-text` `title`). Measured 2026-10-29 after "Delete all" in a Unity project:
    ~60 000 files, the 30 s per-call limit of a normal snapshot was hit → no ref → nothing got packed, so
    53 000 loose objects made even `ls-tree -rl` take 5 s. Steady state afterwards: `add` 0.3 s,
    `write-tree` 0.1 s.
  - `user.name` of the shadow repo is now set quoted (it was "Code" — the unquoted value split).
  - **Rewind ignores filter artifacts** (`DropFilterArtifactsAsync`, for diffs against the present
    work-tree: the rewind preview and `RestoreAsync`): `D` (in the checkpoint, not in the present tree) while
    the file is still on disk = the present filter skips it → no rewrite; `A` while the file is older than
    the checkpoint = it was skipped back then → no delete. Without this, the first rewind to an older
    checkpoint after the blacklist change would have written every texture back (or, with a narrowed
    filter, deleted files). The exact snapshot time is a commit-message line `ca-taken: <ticks>` (the commit
    date has whole seconds; old snapshots fall back to that second + 1 — when in doubt a file stays).
- **Nothing heavy on the UI thread.** The settings window measures the repo size and deletes it via
  `_package.JoinableTaskFactory` on a background thread (button shows "measuring…"/"Deleting…").
  Stat-ing 25 000 loose objects synchronously delayed the window's opening noticeably.
- **Restore is non-destructive.** `RestoreAsync` first snapshots the current state to
  `…/safety-<utc>`, then diffs target..safety (`--no-renames`, so a rename is an add + a delete):
  status `A` → delete the file, everything else → `git checkout <sha> -- <path>` (pathspecs chunked
  to stay under the Windows command-line limit).
- **Undo rewind (2026-12-22).** The rewind note keeps what it takes to go back (`undo`: the safety snapshot's sha, the
  checkpoint it went to, the touched paths). The button sits on the newest rewind not undone yet, as long as no prompt
  followed (`UndoableRewind`); after that it would mix two states. Exactly the touched files are restored
  (`RestoreAsync(…, exact: true)` — no filter guessing: a file the rewind brought back keeps its old creation time through
  NTFS tunneling and would be taken for one the filter had left out). Files changed since the rewind are named first
  (`rewind.undoConfirm`). Discarded messages carry `rewoundBy` = the note's id, so undoing one rewind doesn't bring
  back an earlier one's.
- **What the next prompt tells Claude about a rewind** lives on the chat (`SessionRecord.RestoreNote`, persisted) since 2026-12-22.
  It was a field of the tab: after switching the chat the wrong one got it, and a restart lost it. Two rewinds in a row
  are both mentioned.
- **Skipped paths.** Symlinks/junctions (also a file under one) and **hard-linked** files are never
  written through; they are counted and reported as "restored the code, but skipped N files" (same
  behaviour as the CLI). Hard links are detected via `GetFileInformationByHandle`.
  **`BY_HANDLE_FILE_INFORMATION` must be declared `Pack = 4`** — with the default 8-byte alignment
  the two-DWORD FILETIME members shift everything after them, `NumberOfLinks` reads garbage and a
  rewind silently skips *every* file (this cost a debugging round; the tests now cover restore).
- **No git command reads stdin.** `cat-file --batch-check` and `update-ref --stdin` were replaced by
  `rev-list --no-walk --ignore-missing <shas…>` (existence check for the "expired" state) and one
  `update-ref -d` per ref. Argument-based calls only — simpler and it removed a whole failure mode.
- **Settings.** `CheckpointsEnabled` (**default on**, like the desktop app — but gated on git being
  on PATH), `CheckpointsDecided`, `CheckpointRetentionDays` (**default 30**, `0` = Never = keep
  forever; reuses `RetentionDayChoices` + the retention combo helpers). Asked in the **first-run
  consent popup** as a third checkbox next to announcements/updates (`openConsentPopup`; an
  undecided checkpoint setting re-opens the dialog once for existing installs). Everything else lives
  in the settings window under "Checkpoints (rewind)" (on/off, size limit, extension filter with its
  own Add/Remove grid — `MakeItemGrid`/`GridButtons` are shared with the auto-approve list —,
  retention, disk usage, "Delete all checkpoints now"). The window is **two-column** (960+ wide)
  since these sections made a single column far too tall. — there is deliberately **no** gear-popover toggle (it was removed as redundant),
  so `OnOptionsChanged` pushes `checkpoint.settings` to keep the UI in sync after a Save.
- **Retention.** `RetentionService.Cleanup(history, pasted, checkpoints)` →
  `GitCheckpointService.PruneAllAsync(days)` walks **every** workspace repo under `Checkpoints\`,
  deletes refs whose committer date is older than the window, `gc --prune=now`, and drops the whole
  repo dir when no ref is left. Runs on VS startup and after every settings Save. Because a pruned
  sha stays in the chat history, `transcript.load` batch-checks the shas (`FilterExistingAsync`) and
  posts `checkpoint.expired` → the UI greys the button out with "Checkpoint expired".
  Checkpoints deliberately expire **before** the chat history (30 vs. 90 days).
- **UI.** Hovering a user bubble reveals a rewind button (`.msg-rewind-btn`, hidden until
  `:hover`/`:focus-visible`). It opens a dialog with the diff preview — file list with `+n/−m` and a
  checkbox per file (all preselected), plus an "Include all workspace changes" switch (scope `turns`
  → `all`). Three actions:
  - **Cancel** — just closes.
  - **Rewind selected** (`scope: "code"`) — restores only the ticked files, the conversation is left
    alone (nothing is dimmed). Disabled while nothing is ticked. The transcript still gets a note
    **naming the restored files**, and the next prompt still carries the hint for Claude.
  - **Rewind all** (`scope: "both"`) — every file the preview lists (so the "include all workspace
    changes" switch decides how wide that is) **plus** the conversation.
  The desktop app's separate "rewind conversation only" option is deliberately not offered.
- **`paths` semantics on `checkpoint.restore`:** absent or `allFiles: true` → restore everything that
  changed; present with entries → exactly those; **present but empty** → skip the file part (the
  preview was empty or every file was deselected). Widening an empty selection to the whole work-tree
  would revert the user's own edits, so that case is explicitly not "unrestricted".
  "Rewind all" therefore sends the full preview path list, plus `allFiles: true` when the wide scope
  is active (which lets the host drop the filter entirely).
- **`RestoreResult` names what moved** (`Restored`/`Deleted` path lists plus `Applied` = the diff
  entries it acted on, counts derived). The `[System]` hint for Claude lists the paths (capped at 40
  via `FormatPathList`), so a files-only rewind is visible to it too.
- **The transcript's rewind line is its own message role.** `PostRewindNote` records
  `{ role: "rewind", text, files[{path, added, removed, binary, status, action}] }` and posts
  `rewind.note`; the UI renders a dim system-note-like line whose **chevron reveals the file list**
  with the same `+n/−m` figures the dialog showed (`buildRewindNote`, collapsed by default).
  A plain `system.note` couldn't carry the file data through a reload.
- **Nothing is preselected in the dialog.** Ticks exist for "Rewind selected" only; "Rewind all"
  ignores them, so preselecting everything just invited accidental partial rewinds.
- **The rewound turn is discarded too — off-by-one worth remembering.** A message's checkpoint is the
  state *before* that turn ran, so `rewound` is set from the target message **inclusive** (host:
  `MarkConversationRewound`; UI: `applyConversationRewind`) and its prompt is what goes back into the
  composer. Marking only the messages *after* it left the target un-dimmed and outside the collapse,
  which then reported "0 discarded turns".
- **Discarded turns fold away.** Rewound nodes get `.rewound` (dimmed + desaturated + struck through
  for every card type; `pre`/`code`/`.diff-line` keep their normal text so diffs stay readable).
  They stay expanded right after the rewind so you can see what was dropped; **`collapseRewoundRuns`
  wraps each consecutive run into a collapsed `.rewound-group`** ("N discarded turns (rewound)",
  click to expand) when the **next prompt is sent** (`sendPrompt`) and on `transcript.load` — there
  with `onlyIfFollowed: true`, so a run that nothing follows yet stays open and a reload right after
  a rewind looks unchanged. Rewinding to a message that already sits inside a collapsed group calls
  `unwrapRewoundGroups()` first, so the flat-list logic always applies.
- **Conversation rewind is a marking, not a truncation.** There is no headless way to shorten a CLI
  conversation (`--rewind-files` covers files only; the feature requests for a headless
  conversation rewind are closed as "not planned"), and the transcript JSONL format is documented as
  internal/unstable. So: the later messages get `rewound: true` (persisted → survives reload), the
  selected prompt goes back into the composer, and the **next prompt is prefixed with a `[System]`
  note** telling Claude where the files were rolled back to and that the later turns are discarded.
  The CLI session still carries those turns in its context — that is the accepted trade-off, and the
  UI says so.

## Startup behavior & defaults
- **Restore last session** (Settings → Code Astrogator, default on): When the
  tool window opens, the workspace's most recently updated session is loaded
  (`session.init` first, then `transcript.load` — the other way round session.init wipes the
  just-rendered transcript again; this ordering bug previously lived in session.load).
- **Model·Mode defaults are persistent (2026-06-05):** Model/Effort/Ultracode/Permission are
  set in the popover and stored in `AstrogatorOptions` (default effort = high, Permission = ask,
  Model = CLI default, Ultracode = off). New chats and VS restarts start with the last
  chosen values. No longer in the settings window.

## Session resume robustness
- `--resume` adopts the `session_id` **only when `num_turns > 0`** — local turns like
  `/help` report an ID without a persisted conversation ("No conversation found" bug).
- If a `--resume` still fails with "No conversation found", the session ID is
  discarded and the turn is **automatically restarted fresh once**.

- **Page reload / crash mid-turn (2026-12-22):** `SendInitialSession` used to attach the session again, which killed the
  running CLI process. It now only attaches when the session is not attached yet, and `RepostRunningTurn` brings back
  the status, the answer being streamed and the **open permission/question cards** (`PendingPermission.Card`) — the CLI
  blocks on those. `ClaudeChatWindowControl.OnProcessFailed`: renderer gone → reload the page; browser process gone → new
  WebView2 on the same bridge (`AttachWebView`; tabs and turns live on); more than 3 crashes a minute, or a failed
  init → message + "Try again". GPU/utility processes are restarted by WebView2 itself. **⚠ Needs manual VS verification**
  (kill the `msedgewebview2.exe` renderer / browser process of the panel in the Task Manager while a turn runs).
- **Only our page may talk to the bridge (2026-12-22):** `OnNavigationStarting` cancels every navigation away from
  `https://codeastrogator.local/` (a web link dropped onto the panel), `OnWebMessageReceived` ignores other origins.
- **Unexpected CLI output (2026-12-22):** an exception in `OutputDataReceived` ends the process on .NET Framework, i.e.
  Visual Studio. `NdjsonParser` reads every field tolerantly and reports the rest as `UnknownEvent`;
  `ClaudeCliProcessHost.Deliver` keeps handler exceptions in (trace + stderr tail), and `ClaudeSessionService` guards its
  events, so a failing listener cannot keep a `result` from ending the turn.
- **Dates in JSON:** use `NdjsonParser.ParseJson` (`DateParseHandling.None`), not `JObject.Parse`, for anything that goes
  back to the CLI or is shown. Newtonsoft rewrites ISO strings (format, time zone), which changed the arguments of
  approved tool calls — an Edit on such a line then failed.

## Transcript display (decisions from 2026-06-03)
- **Markdown blocks (2026-12-22, `renderBlocks`/`renderList` in app.js):** headings, nested lists (2 spaces are enough, also
  under "1."), task boxes, quotes, rules, code blocks inside list items, numbering that goes on after a code block
  (`start`), hard line breaks. An unclosed code block runs to the end (a cut-off answer). Nesting is limited to 10 levels.
  **A prompt is shown as typed** (`{ user: true }`): its line breaks stay (they used to collapse into spaces) and `# …` is
  no heading.
- **File links (2026-12-22):** `Core/Foo.cs:42`, `Foo.cs#L12`, `Foo.cs(12,5)` in text, inline code or a Markdown link open in
  the editor at that line. The page only marks candidates (`data-ref`); the host checks which exist
  (`Core/FileReferenceResolver`), and only those become links — a bare "Foo.cs" when exactly one file has that name.
  What is missing is asked for once more at the end of the turn: Claude names files before creating them. **Security:** the
  text is the model's and is looked up without a click, so UNC/device paths and mapped drives are never touched (Windows
  would send the user's credentials to `\\host`) unless the workspace itself lies there. A click goes through
  `HandleOpenFile`, i.e. `FileOpenRouter`: nothing is ever run.
- **Inline markdown (2026-12-22):** `renderInline` parks inline code and link tags behind `\0N\0` placeholders before the
  emphasis regexes run (they used to pair the `_` of a URL with the one in `target="_blank"`). `*`/`_` count only at
  word boundaries. Only http/https/mailto become `<a>`; other targets show the text, the target is in the tooltip.
- **Following the transcript (2026-12-22):** `tab.atBottom` is a pinned flag, not a measurement at append time.
  Scrolling updates it (`syncPinned`); a viewport size change (growing composer, bars above it, window resize) re-pins
  (`onTranscriptResize`); content that changes by itself (expanding a card) only re-measures.
- **Narrow statusbar (2026-12-22):** container steps in em (they follow the UI font size): bars → plan badge →
  separators and short labels ("S 12%"); the status text gets an ellipsis last.
- **Date + time on hover (2026-11-23):** every user / assistant / system bubble has a `title` tooltip with when it was
  written (`formatMsgTime`, the OS locale's medium date + short time, e.g. "23.11.2026, 14:35"): stored and mirrored
  messages use their `ts`, a live one the moment it is rendered.
  **Always shown** with the settings-window option "Always show date and time on messages"
  (`AstrogatorOptions.ShowMessageTimestamps` → `appearance.state.showTimestamps` → `:root.show-timestamps`): every
  user / assistant row then shows a small `.msg-time` label above its bubble (rendered always, hidden by CSS otherwise).
- **Full width (2026-09-24):** `.transcript-inner` used to cap itself at a centred 900 px column from a
  521 px container width up. Dropped — in a wide tool window messages and cards ended well short of the
  composer below, which spans the full panel. The transcript now always uses the full width.

| Event | Display |
|---|---|
| Slash/result-only turns (`result.result` without stream) | full assistant block (fallback) |
| Session start, turn footer (time·cost·tokens), Stop, Compact, Auto-Approve, Deny | system line |
| Thinking | transient "✻ Thinking…" line (without token counter; the Print CLI redacts the text — empty `thinking_delta`s); disappears on thinking.end. Once text arrives per item, upgrade to a collapsible card (Detailed: open). The card (`.thinking-card`) has the **tool-card footprint** — flush left, `margin: 6px 0`, `--bg-elevated` — with a neutral grey `--border` and no status colour (2026-09-23; it used to be indented 22 px with a near-black `--border-subtle` edge) |
| Task/Agent tool | tool card with accent edge + description |
| TodoWrite | checklist card (☐/◐/☑, open, collapsible) |
| ExitPlanMode | plan card (Markdown, accent border). **When a permission prompt follows** (plan mode → the MCP hook fires), the perm-card renders the plan as Markdown too and the standalone `.plan-card` is dropped, so the plan shows **once** (not Markdown card + raw-JSON approval card). Dedup handles both arrival orders: `permissionRequest` removes any `.tool-card`/`.plan-card` with the same id; `planCard` skips if a `.perm-card` for the id already exists. |
| Long tool outputs (>1200 chars) | "Show more" collapse in the card (parser limit 10,000 chars) |
| Tool input streaming, stderr warnings | deliberately not shown |

## CLI integration (Part A §A3)
- The prompt is passed to `claude -p` via **stdin** (not argv) — robust against
  multiline prompts and the npm `claude.cmd` shim. **Since 2026-10-08 as one stream-json user message**
  (`--input-format stream-json`, `Core/StreamJsonInput`): `{"type":"user","message":{"role":"user",
  "content":[{"type":"text","text":…}]}}` + `\n`, non-ASCII escaped as `\uXXXX` (stdin encoding under
  net472 is not UTF-8). stdin is closed at the turn's `result` (since 2026-10-28; before that right after
  the message — same effect, the CLI finishes the turn either way) — **still one process per turn**, not
  the removed persistent mode. Only exception: background tasks (see "Background tasks outlive the turn"). Verified against CLI 2.1.287: `@path` expansion ("Attached files:"), custom and built-in slash
  commands (`/context`, `/compact` incl. `compact_boundary`), `--resume` all behave as with plain text.
  Reason: only this input mode surfaces `prompt_suggestion` (plain text: the suggestion is generated but
  never printed).
- **Prompt suggestions (2026-10-08, CLI 2.1.287).** `--prompt-suggestions true` (only passed when the
  binary's `--help` lists it — `CliCapabilities.SupportsPromptSuggestions`; option "Suggest the next prompt",
  default on) makes the CLI fork a small agent after the turn ("[SUGGESTION MODE: Suggest what the user
  might naturally type next…]", 2-12 words or nothing; it filters "thanks"/"looks good"/Claude-voice itself
  and stays silent when the next step is unclear). It arrives as
  `{"type":"prompt_suggestion","suggestion":"python calc.py","uuid":…,"session_id":…}` **4-11 s after the
  `result`**, then the process exits — even with stdin already closed. Cost: one extra request per turn that
  reads the context from the cache (~32-36k cache-read tokens, 300-1000 output tokens incl. thinking).
  - **Turn end moves to the `result`** (`ClaudeSessionService`): with suggestions on, the turn is handed
    back (`TurnCompleted`, busy cleared → `status: ready`) at the top-level, non-error `result` instead of at
    process exit, or the UI would sit on "working" for those seconds. The process keeps running only to
    deliver the suggestion: from then on **only `PromptSuggestionEvent`s are forwarded**, everything else of
    that process is dropped. The next `RunTurnAsync` (and `ResetSession`/`AttachSession`) kills it first
    and waits ≤ 5 s for it to exit, so two processes never write the same session.
  - **While background tasks run** (`system/background_tasks_changed`): CLI 2.1.287 keeps the process alive
    until a `run_in_background` task finishes and then answers its `task_notification` with a **follow-up
    turn in the same process** (`init` → answer → second `result`) — in plain-text mode too. Until
    2026-10-28 the turn therefore stayed "working" until then (a log capture blocked the chat — user report);
    now the turn is handed back at the result and the process stays — see "Background tasks outlive the
    turn" below.
  - Off (option or old CLI): no flag, no early hand-back — behaviour as before.
- **Context breakdown (2026-10-28, CLI 2.1.294, undocumented — retest on CLI updates).** Two sources:
  1. `result.modelUsage["<model>"].contextWindow` (e.g. `1000000` for `claude-opus-5-5[1m]`) →
     `TurnResultEvent.ContextWindow`; with several models in one turn (subagents) the entry with the most
     input (incl. cache) is the main loop (`NdjsonParser.MainContextWindow`).
  2. The stream-json **control request** `{"type":"control_request","request_id":"astrogator-context-<n>",
     "request":{"subtype":"get_context_usage"}}` (`StreamJsonInput.BuildContextUsageRequest`) — the same data
     as `/context` (which via `-p` only returns a markdown table), answered **locally (no model call, $0)** as
     `{"type":"control_response","response":{"subtype":"success","request_id":…,"response":{ categories:
     [{name,tokens,color,kind: used|deferred|buffer|free}], totalTokens, maxTokens, rawMaxTokens, percentage,
     model, autoCompactThreshold, isAutoCompactEnabled, memoryFiles: [{path,type,tokens}], mcpTools:
     [{name,serverName,tokens,isLoaded}] (one per tool — 300+ possible, grouped per server by the parser),
     agents: [{agentType,source,tokens}], skills: {skillFrontmatter: [{name,source,pluginName?,tokens}]},
     slashCommands, messageBreakdown, gridRows, apiUsage }}}`. `ClaudeSessionService.OnTurnResult` writes it
     at every top-level result **before** closing stdin (or into the kept-open stdin while background tasks
     run); **the CLI still answers after EOF** (measured: ~0.5 s after the result, then exits 0). The answer
     → `ContextUsageEvent` → `context.usage`; it is also forwarded in the `Draining` state (next to the prompt
     suggestion). An unknown subtype (older CLI) gets `{"subtype":"error","error":"Unsupported control
     request subtype: …"}` with exit 0 — dropped by the parser, the meter falls back to source 1. Only
     responses whose `request_id` carries our prefix are parsed.
- **Queued background-task notification = its own zero-turn `result` (CLI 2.1.280, 2026-09-23).**
  When a `run_in_background` task from an earlier turn has reported back, the next `-p` run opens with
  `system/task_notification` → `system/init` → **`result`** (`num_turns: 0`, `result: ""`,
  `duration_ms` ≈ 60, `total_cost_usd` = the unchanged session total) and only then runs the user's
  prompt behind a **second** `system/init`, ending with the real `result`. Treated as the turn end, that
  first result drew a **"0s · $x" footer the moment the prompt was sent** (user report on Opus 5.5 —
  model-independent) and ran the whole turn-end bookkeeping early: `BuildAndPostTurnReviewList` (the
  end-of-turn review), usage refresh, `taskBatchClosed`. **Fix:** `NdjsonParser` remembers a
  `task_notification` and emits the next zero-turn, non-subagent result as
  **`NotificationTurnResultEvent`**, which bridge and session service ignore. A zero-turn result
  **without** a preceding notification (`/help`, `/usage` …) still ends the turn; the flag is consumed by
  the first result either way. Note that `task_notification` **also fires after every ordinary foreground
  command mid-turn** (see "Live console output" below) — harmless, because such a turn always ends with
  `num_turns ≥ 1`. Fixture `turn-task-notification.ndjson`. The doubled `system/init` is
  harmless (the "Session started" note is announced once). Re-verify on a CLI update.
- **Live console output of shell commands (2026-09-23, `Core/TaskOutputWatcher`).** The stream is
  silent while a Bash/PowerShell command runs; the output only arrives with the `tool_result`. But the
  CLI announces every command with **`system/task_started`** (`task_id`, **`tool_use_id`** = the card,
  `task_type: "local_bash"` for both tools, `is_backgrounded`) and writes its output **live** to
  **`%TEMP%\claude\<MungePath(cwd)>\<session_id>\tasks\<task_id>.output`** — **UTF-8** (measured: 22 bytes
  per `Größe äöü € N\r\n` line), opened by the CLI for writing, **deleted** when the command ends; then
  `task_notification` (`status: completed`) + the `tool_result`. Measured against CLI 2.1.280.
  - **Host:** on `task_started` (foreground `local_bash` only) the bridge starts tailing with session id +
    cwd from the turn's `system/init`; `TaskOutputWatcher` polls every 300 ms, opens with
    `FileShare.ReadWrite | Delete` (a plain `ReadAllBytes` fails on the CLI's write handle), reads only new
    bytes through a **stateful UTF-8 decoder** (a character split across two reads survives), caps 64 KB per
    poll and skips ahead when > 512 KB behind. If the expected path is missing it searches
    `<root>\*\<session>\tasks\<task>.output` (cwd munged differently); no file within 15 s ⇒ give up.
    Stops on `task_notification` / `tool_result` (with a final read, so nothing before the result is lost),
    `StopAll` on turn end, `Dispose` with the window. Background tasks are not tailed (their tool_use is
    answered immediately; since CLI 2.1.287 the process outlives the result until they finish — see
    "Prompt suggestions" above).
  - **Contract:** host→web **`tool.output { id, text }`** (see "Contract additions").
  - **WebUI:** `toolOutput` appends to a `pre.tool-console.live` in the card body (created on the first
    chunk, blinking block cursor while running), keeps the last 60 000 chars, sticks to the bottom only
    while the user is at the bottom. `consoleText` strips ANSI escapes and honours a bare `\r` the way a
    terminal does (progress bars overwrite their line). On `tool.result` the console is finished in place —
    it keeps whichever is longer, the live text or the (10 000-char-capped) result — instead of adding the
    old `pre.tool-output` copy; a chunk arriving after the result is ignored.
  - **Console opens at `task_started`, not at the first byte:** the bridge posts
    `tool.output { id, text: "", start: true }` together with starting the tail, so the card shows an empty
    live console with a "waiting for output…" placeholder (`.tool-console.live:empty::before`); a command
    that finished without output shows "(no output)". Reason (user report, 0.8.2): Claude often writes
    `… 2>&1 | Select-Object -Last 8` to keep its own context small — **`Select-Object -Last` holds every
    line back until the pipeline ends**, the `.output` file stays at 0 bytes, and a console that only
    appeared with the first byte looked like the feature was broken. Same for `Sort-Object`, `-Tail`-style
    filters etc.
  - **Limits:** undocumented CLI internals — if the layout changes, the card simply behaves as before
    (re-verify on a CLI update). A program that **buffers its own stdout** when it is not attached to a
    console (e.g. a nested `powershell -File …`, Python without `-u`) delivers in chunks or only at the end:
    measured, the `.output` file stayed at 0 bytes until the nested `powershell -File` exited, while the same
    script run in-process (`& .\script.ps1`) streamed line by line. Nothing to fix on our side.
  - **Tests:** `TaskOutputWatcherTests` (layout, incremental reads, split UTF-8, delete ⇒ end, flush on stop,
    fallback search), `NdjsonParserTests.ForegroundCommand_…`; mock turn has a PowerShell deploy with a `\r`
    progress bar and an ANSI colour code.
- **Stopping commands (2026-10-28, `Core/ProcessTree`, `Core/ShellTaskProcess`).** User report: after
  **Stop**, a long Bash command (`timeout 540 <log capture tool> …`) kept running and its card kept spinning on
  "waiting for output…" forever. Two causes: (1) `Process.Kill()` on `claude.exe` (net472 has no
  `entireProcessTree`) orphaned the CLI's shell children and everything they launched; (2) a killed CLI sends
  no `tool_result`, so nothing ever finished the card.
  - **Turn Stop** now kills the whole tree (`ProcessTree.KillTree` = `taskkill /PID … /T /F`, run off the UI
    thread). This also takes down the CLI's stdio MCP servers — they die with the CLI anyway.
  - **WebUI:** when the status goes `ready`/`error`, every tool card still showing its spinner is marked
    **stopped** (`finalizeRunningToolCards`: neutral square glyph, dashed border, console no longer live).
  - **Approved commands (2026-12-22):** the permission card replaces the tool card, so console, stop button and output go
    there (`toolCardFor`); a command that needed an approval used to show none of them. The output is recorded with the
    card (`RecordPermissionOutput`). Edits and plans show theirs only on an error.
  - **Per-command stop button** (square, in the card head next to the status) appears with the live console
    (i.e. only for foreground `local_bash` tasks). `tool.stop` → the bridge looks the command up
    (`_shellCalls`: tool name + command from `tool_use`, task id from `task_started`), lists the direct
    children of the turn's CLI process (`ClaudeSessionService.ActiveProcessId`, WMI `Win32_Process`) and picks
    the command's shell (`ShellTaskProcess.Find`), then kills its tree. The CLI reports the command as failed
    (`exit code 1`) and the model continues — it is **not** told that the user stopped it (no channel for
    that in a one-shot `-p` process); the partial output plus the exit code are what it sees.
  - **How the CLI launches commands** (measured against 2.1.287, 2026-10-28 — undocumented, re-verify on a
    CLI update): **PowerShell tool** = `cmd.exe /d /s /c ""chcp.com" 65001 >nul & "pwsh.exe" … -Command
    "…CLAUDE_CODE_SHELL_LAUNCHER_SCRIPT…" > "…\tasks\<task_id>.output" 2>&1"` → matched exactly by the task
    file name. **Bash tool** = `bash.exe -c "source …shell-snapshots… && eval '<command>' < /dev/null && pwd -P
    >| …"` (no task id) → matched by `eval '<command>'` (bash single-quoting `'` → `'"'"'`, then Windows
    command-line escaping `"` → `\"`). If the command does not match (CLI rewrote it), the only running bash
    child is taken; with several candidates nothing is guessed (`tool.stopFailed` + note "use the turn's Stop
    button"). Other children (stdio MCP servers via `cmd.exe /c npx …`, `unity.exe mcp`, conhost) never match.
    Verified by hand: `taskkill /T /F` on the bash child ends `bash → bash → sleep`, and the CLI reports
    "failed with exit code 1".
  - **Tests:** `ShellTaskProcessTests` (real command lines: PowerShell wrapper, quoted bash command incl.
    single quotes, fallback, ambiguity, MCP children ignored).
- **Background tasks outlive the turn (2026-10-28, `ClaudeSessionService`).** User report: Claude started a
  log capture with `run_in_background` ("tell me when you're done testing") — the chat stayed on
  "Working…" and the only way to answer was Stop, which killed the capture ("Background shell command didn't
  finish before the previous session ended", `status: stopped`).
  - **One footer for a run of follow-up turns (2026-10-29, 1.1.0).** A watched log reports often, and every
    report is a CLI turn of its own with its own `result` → a "time · tokens · cost" footer after almost every
    message (user report). The bridge now flags `turn.result.followUp` (`_inFollowUpTurn`: set on
    `FollowUpTurnStartedEvent`, cleared in `RunPrompt`); the UI (`turnResult`, `footerChain`) removes the previous
    footer and renders one summed footer below the newest message — base = the chain's total at the first result
    of a follow-up turn, the chain's base for further results of the same turn (subagent results still replace).
    The tooltip names how many follow-ups it includes; a prompt the user sends starts a new chain.
  - **Measured against CLI 2.1.287** (probe: `claude -p --input-format stream-json`, stdin kept open, Haiku,
    `sleep 35` in the background): a **second user message written to stdin while the task runs is
    answered right away** (`init` → answer → `result`, task untouched); when the task ends the CLI reports it
    (`task_updated`, `task_notification completed`, `background_tasks_changed []`) and runs its own follow-up
    turn; closing stdin afterwards → clean exit 0. `background_tasks_changed.tasks[]` carries `task_id`,
    `task_type`, `description`.
  - **Process states** (`CliProcess.State`): `Turn` (everything forwarded) → at the top-level `result`:
    tasks running → **`Idle`**: turn handed back (`TurnCompleted`, busy cleared), **stdin stays open**,
    events still forwarded; no tasks → stdin closed, then `Draining` (suggestion only) or wait for the exit
    as before. A prompt sent while `Idle` is **written into that process** (`TryContinueInLiveProcess`) when
    its launch key (exe, cwd, all flags but `--resume`) still matches; otherwise (model/mode/effort changed,
    a follow-up already on its way, broken pipe) the process is ended first — its tasks stop with it — and
    a new one starts with `--resume` as usual. In `Idle`, a `system/init` = the CLI's own **follow-up
    turn**: the service takes the busy flag, raises `FollowUpTurnStartedEvent` (bridge → `status: working`)
    and ends it at its result / the exit (`FollowUp`: nobody awaits it).
  - This is deliberately **not** the removed persistent mode: one process per turn stays the rule; stdin
    only stays open while background tasks keep the process alive anyway.
  - **UI:** host→web `background.tasks` → a bar above the composer (same look as "Agent running") with a
    spinner, the task's description and a stop button per task → web→host `background.stop { id }`: the
    bridge kills just that task's shell when it can identify it (`ShellTaskProcess`, command remembered from
    the `tool_use` at `task_started` with `is_backgrounded`) — the CLI reports it as failed and answers with a
    follow-up turn — otherwise it ends the idle process (`StopBackgroundTasks`: all tasks stop, the
    conversation is unaffected). When the process ends with tasks still listed, the session raises
    `BackgroundTasksChangedEvent { ProcessEnded }` → the bar clears + note "Background tasks stopped".
  - **Agents are not tasks (2026-12-22, user report).** `background_tasks_changed` also lists subagents that run in the background —
    current CLIs start most agents that way unless the model asks for `run_in_background: false`. Their launch ack ends the tool call within ms, so they
    left the "Agent running" list and turned up as "Background task running". The bridge now sends `kind: "agent" | "task"` (from `task_type:
    "local_agent"`), and the page shows agents in the agents list ("in background" + stop button), everything else in the background bar.
    `local_bash` commands of an agent never appear in the list. **Stopping an agent:** control request `stop_task { task_id }`
    (`TryStopTask`, `StreamJsonInput.BuildStopTaskRequest`), during a turn or between turns; before, stopping one agent ended *all* background
    work, or failed while a turn ran. Measured with 2.1.355 (probe, Haiku): the agent and its command are reported as `killed`/`stopped`, another
    agent and a background command go on, the CLI answers with a short follow-up turn. An error answer → `TaskStopFailedEvent` → note, the button works again. Also
    used for tasks whose shell cannot be found (monitors). Undocumented for the CLI — re-check on CLI updates.
  - **Ends the idle process:** turn Stop (while a turn runs in it), a new chat / loading a session, a prompt
    with changed settings, closing the tool window (`Shutdown`).
  - **Race: prompt between a task's end and the follow-up's start (fixed 2026-10-28).** Measured against
    2.1.287 (probe writes a message right after `task_notification`, before the follow-up's `init`): the CLI
    **queues** it — follow-up `init` → answer → `result`, then `init` → our message → answer → `result`;
    nothing is lost. With **`--replay-user-messages`** (passed when `--help` lists it,
    `CliCapabilities.SupportsReplayUserMessages`) the CLI echoes each stdin message as a `user` event with
    `isReplay: true` when it takes it up (`UserMessageReplayedEvent`, internal, not forwarded). So such a
    prompt is now written into the process too (`TryContinueInLiveProcess` accepts a non-reusable idle process
    when `Replay` is on), `AwaitingReplay` counts the unacknowledged messages, and a `result` while it is > 0
    is the follow-up's — shown inside our turn, which only ends at the first result after the replay. The
    first message of every process is replayed as well (ignored: nothing awaited). Without the flag (older
    CLI) the old fallback stays: the process is replaced and the follow-up lost. Test:
    `PromptInTheRaceWindow_IsQueuedBehindTheFollowUp_NothingLost`.
  - **Tests:** `SessionServiceTests` (`LiveProcessHost` with a scripted stdin): prompt goes into the same
    process, follow-up turn shown then exit, changed settings → new process + `ProcessEnded`,
    `StopBackgroundTasks`. Mock: the demo turn leaves a "Tail the API log" task in the bar.
- **Effort:** 5 levels instead of the 3 from §5.4 — the CLI (checked against 2.1.161) knows
  `--effort low|medium|high|xhigh|max`; passed through per turn
  (default **high**, configurable in Tools → Options).
  "ultracode" is deliberately **not** a level (prompt keyword for multi-agent, not an effort level).
- **Turn-failure messages (v0.5.2):** a non-zero exit is no longer reported as the bare
  `claude exited with code N`. Many CLI failures (API errors, low credit balance, prompt-too-long,
  invalid model) arrive on **stdout** as a `result` event with `is_error:true` + a human `result`
  text while **stderr stays empty** — that text was previously discarded (the bridge only renders
  `result.result` when `!is_error`). `ClaudeSessionService` now caches the error `result` text per
  turn (`_lastResultError`, reset at turn start, set in `Bookkeep`) and folds it into the
  `TurnCompleted` error: `claude exited with code N:\n<detail>` where detail = result-error text,
  else the stderr tail, else `(no error output)`. The 40-line `StdErrTail` capture is unchanged.
  - **"Max" looping effect (v0.5.1):** the **max** segment always carries a `seg-effort-max` marker
    class, and `updateModelModeLabel()` toggles `is-max` on `#btn-modelmode` when `state.effort === "max"`
    (the effort click handler now calls `updateModelModeLabel()` so the pill flips immediately). CSS
    `.seg-btn.seg-effort-max.active` and `.modelmode-btn.is-max` apply a flowing purple gradient
    (`@keyframes max-flow`, `background-size:200%`) + pulsing glow — `max-glow` (outer halo, used on the
    free-standing pill) vs `max-glow-inset` (the segment sits in an `overflow:hidden` track, so an outer
    halo would be clipped). A `prefers-reduced-motion` block drops the motion but keeps gradient + a steady glow.
  - **"Ultracode" looping effect (v0.5.1):** the Ultracode toggle row carries an `ultra-row` marker class;
    `.ultra-row.on .toggle-switch` turns the switch into a flowing multi-hue spectrum (cyan→indigo→purple→pink,
    reusing `max-flow` + a tight glow — kept small because `.popover` is `overflow-y:auto`). The bottom pill
    is driven by `updateModelModeLabel()`, which toggles **`is-ultra`** when `state.ultracode` and **`is-max`**
    only when `state.effort === "max" && !state.ultracode` — i.e. **Ultracode wins over Max on the pill**.
    `.modelmode-btn.is-ultra` uses the spectrum gradient + `@keyframes ultra-glow` (cyan/violet halo). The
    `prefers-reduced-motion` block stops the motion (keeps gradient + steady glow).
- **Session/weekly limits:** stream-json delivers no limit data. The host therefore calls
  the **`/usage` slash command headless** (`claude -p /usage --output-format json`,
  `ClaudeUsageClient.FetchAsync(exe, cwd, ct)`): runs **locally, no API turn, no cost**
  (`num_turns: 0`), works with any CLI auth and replaces the former scraping of the
  OAuth token + `GET api.anthropic.com/api/oauth/usage`. stdin is closed immediately (the
  command takes no prompt → no 3-s "no stdin" wait). The report text is parsed:
  `Current session: N%` → S meter, `Current week (all models): N%` → W meter (the per-model
  lines like "(Sonnet only)" are ignored); `resets <Mon> <Day>, <h>pm` → reset tooltip
  (as local wall-clock time, year from "now" incl. year-boundary rollover). Fetched on `ready`
  (window open), after each turn end, **and periodically every minute** (v0.4.1:
  `WebViewBridge._usageTimer`, `System.Threading.Timer`, `UsageRefreshIntervalMs`; disposed with the
  bridge; `RefreshUsage` is thread-agnostic, `Post` is teardown-guarded). **Since 0.5.3 the tick fires
  even while a turn is running** (previously it skipped on `_session.IsBusy`, so a long turn showed
  stale limits the whole time) — the `/usage` fetch is its own short-lived `claude -p /usage` process,
  independent of the turn's process, and an `_usageRefreshInFlight` reentrancy guard (Interlocked)
  ensures the once-a-minute timer never stacks two fetches. Errors (API-key mode
  without limits, offline, 30 s timeout) → meters stay put. Plan badge still from
  `~/.claude.json` → `oauthAccount.organizationType`
  (claude_team → "Team Plan" …). Note: the report wording is undocumented — on a
  CLI update re-test the parser (regex in `ClaudeUsageClient.ParseUsageText`).
- **`/usage` is unreliable → per-window last-known-good (2026-07-02).** Verified the CLI
  sometimes returns only the "What's contributing" section and **drops all three `Current …`
  percentage lines** (an async server fetch that silently times out), and `/usage` in `-p`
  isn't even guaranteed to be treated as the slash command (it can run a real billed turn and
  answer conversationally). So the consumer must never trust a single report. `UsageSnapshot`
  percentages are now **nullable** (`int?`) — "not present" (null) is distinct from a genuine
  "0% used" — and `ClaudeUsageClient.Merge(previous, fresh, fetchedAt)` folds each fresh report
  into a **per-window last-known-good**: only windows present in `fresh` (non-null pct) overwrite
  the cache (with their reset time + a fetch stamp); absent windows keep their prior value/stamp.
  A fully-empty report (`fresh == null`) leaves the cache untouched. `RefreshUsageAsync` does one
  **3 s retry** when the whole block is missing before falling back to the cache. Each window
  carries a `SessionFetchedAt`/`WeeklyFetchedAt`; the host sends them (`sessionFetchedAt`/
  `weeklyFetchedAt`, ISO) in `usage.update` + `session.init.limits`, and the UI dims a meter +
  adds "updated HH:mm (may be out of date)" to its tooltip once its window is stale (> 5 min,
  `USAGE_STALE_MS`). **The statusLine-hook approach was ruled out** for this VSIX — it never fires
  for headless `-p` turns (see the memory note / `usage-polling-plan.md`); `/usage` stays the only
  channel. Poll interval unchanged (1 min); reset times still parsed to a DateTimeOffset with
  graceful fallback (not the raw-string approach the plan floated).
- **`/usage` poll runs hook-free (2026-08-17) — no more console flash.** `-p /usage` is internally a
  regular CLI session, so user hooks (`SessionStart`/`UserPromptSubmit`/`Stop`, e.g. a Hindsight-memory
  integration) fired on **every** poll, and Claude Code spawns hook commands on Windows **without**
  `CREATE_NO_WINDOW` — a console window flashed up and stole focus once a minute plus after every turn
  (upstream bug: anthropics/claude-code #61051, #51867, #64163, #17230). Our own process is already
  `CreateNoWindow = true`, so the flash came from the hook children. Fix: `RunUsageCommandAsync` appends
  **`--settings "%LOCALAPPDATA%\CodeAstrogator\no-hooks-settings.json"`**, a file containing
  `{ "disableAllHooks": true }` that `ClaudeUsageClient.EnsureNoHooksSettingsFile()` writes **once,
  lazily** (cached in a static; existing file is not rewritten, so no I/O per poll). If the write fails
  (no permissions …) the flag is **omitted** and the fetch runs as before — best-effort, never break the
  chat over the usage display. There is no native `--no-hooks` flag (open request #48840) and `--bare`
  would force API-key auth, so `--settings` is the only viable lever. `~/.claude/settings.json` is
  **untouched** — hooks still fire for real chat turns. `--settings` does not change `/usage` output, so
  the parser stays as-is. **Verified against CLI 2.1.224:** `/usage` returns the identical report with and
  without the flag (`Current session: … / Current week (all models): …` both present), and a marker-writing
  `SessionStart` hook fires without the flag and **not** with it — both when the hook lives in the same
  settings file and when it comes from another scope (project `.claude/settings.json`), i.e. `disableAllHooks`
  is global, not file-local. Re-test on a CLI update.
- **Status probes leave no session files (2026-10-29).** Being a regular CLI session, every `-p /usage` poll (once a
  minute) and every `-p /model` probe wrote a `<id>.jsonl` into `~\.claude\projects\<munged cwd>` — found **~11,000**
  such 4 KB files in one workspace folder. Both now pass **`--no-session-persistence`** when `--help` lists it
  (`CliCapabilities.SupportsNoSessionPersistence`; an unknown flag would fail the probe). Verified against 2.1.312:
  same `/usage` report, no file written. Files already written are left alone.

### Starting the CLI (2026-12-22, `Core/CliStart`)
Every start of the CLI goes through `CliStart.Apply`. An `.exe` is started directly. An npm install is a `claude.cmd`, which
runs in **cmd.exe**: `CreateProcess` passed the arguments on unescaped, so a chat title with `&` cut the command line off
(the rest ran as a command of its own) and `%PATH%` was expanded. Now `cmd.exe /d /v:off /s /c` with caret-escaped
arguments — **twice**, because the shim passes `%*` on through a second parse. Measured with a shim like npm's.

`CliSessionReader.MungePath` (the folder name below `~/.claude/projects` and in `%TEMP%\claude`): **every** character except
ASCII letters and digits becomes `-`, umlauts included (measured 2.1.355); keeping umlauts cost the live console output,
the remote mirror and the import in such folders.

## Persistent CLI mode — REMOVED in 0.8.0 (2026-09-23)
- **Gone:** `Core/ClaudePersistentProcessHost`, the `UsePersistentCli` option, the "Advanced → Use a
  persistent CLI session" checkbox, `ClaudeSessionService.SetProcessHost`, the bridge's
  `CreateProcessHost`/`ApplyProcessHostOption` and `PersistentProcessHostTests`. There is now exactly
  one host: `ClaudeCliProcessHost`, one process per turn.
- **Why (user's call):** it made no measurable difference in practice and carried no advantage worth
  the price — a second code path through every turn, interrupt handling, restart heuristics and
  lifecycle that had to be re-tested on every CLI update. Dead weight, so it went.
- **Consequence for the plan (`docs/claude-vs-2026-plan.md` §A2/§A8):** the process host stays behind
  `IClaudeProcessHost`, but the persistent bidirectional mode is off the roadmap. Anyone reviving it
  will find the working implementation in git history (0.7.x and earlier) — it was verified against
  CLI 2.1.162: user message as `{"type":"user","message":{"role":"user","content":[{"type":"text",…}]}}`
  on stdin (plain-string content rejected), `system/init` per turn, interrupt via
  `control_request {"subtype":"interrupt"}` with the process surviving.
- **Stale settings value:** an existing `UsePersistentCli` entry stays in the WritableSettingsStore
  and is simply ignored (nothing reads or writes it any more).

## Model·Mode popover (Part B §5.4)
- **Persistence (2026-06-05):** All popover selections (Model/Effort/Ultracode/Permission) are
  persisted host-side. The bridge handlers (`model.set`/`effort.set`/`ultracode.set`/
  `permission.set`) write the value into `AstrogatorOptions` (`DefaultModel`/`DefaultEffortString`/
  `UltracodeEnabled`/`PermissionModeString`) and call `SaveOptions()` (no `OptionsChanged` →
  no loop). The `WebViewBridge` ctor seeds `_session.Settings` from these options. `session.new`
  does **not** reset the settings (`ResetSession` only nulls the `SessionId`), so they apply
  across new chats; after a VS restart they come from the store. **Per tab since 2026-12-22** — the options are only the
  start value of a new tab, see "Chat tabs → Global vs. per tab". The settings window no longer shows Model/Effort
  (but carries the values through unchanged on Save, so they aren't overwritten).
- The separate **plan-mode toggle was removed**: "Plan" in the permission radio is the same thing
  (`--permission-mode plan`) — two controls for one state was confusing.
  `mode.set` stays in the contract (the host still processes it), the UI no longer sends it.
- **Bypass confirmation (v0.6.0):** selecting the **Bypass** permission radio is gated behind
  `openConfirmModal` (danger style) — it warns that every edit/command runs without asking. Only
  `onConfirm` runs the actual switch (`applyMode` → `permission.set`); Cancel leaves
  `state.permissionMode` untouched. Guarded by `state.permissionMode !== "bypass"` so re-selecting
  the already-active mode (and every non-bypass mode) still switches instantly with no prompt.
- **`mode.update` (host→web, contract addition, v0.3.6):** `{ permissionMode, planMode }` plus the
  **optional** sub-toggles `{ autoAcceptCommands, reviewEditsInEditor, reviewEditsAtTurnEnd }`. The host
  uses it to push a host-side mode change into the UI selector, **without** wiping the transcript
  (unlike `session.init`). Used on plan approve: `ApplyPlanApprovedMode` switches to
  `acceptEdits` and sends `mode.update`; the UI (`applyModeUpdate`) sets `state.permissionMode`/
  `state.planMode` and calls `updateModelModeLabel()`. The sub-toggles are **absent** there and only
  sent by `SendModeState()` on an options change; `applyModeUpdate` applies each one only when it is
  present, so the plan-approval update cannot clear them.
- **Ultracode toggle** (contract addition): web→host `ultracode.set { enabled }`;
  `session.init` additionally carries `ultracode: bool`. With the toggle active, the host appends
  the keyword `ultracode` to every prompt (opt-in for multi-agent workflows in the
  CLI; no CLI flag, hence prompt injection). No duplication if the user types the
  keyword themselves. The button label then shows e.g. `Opus 4.8 · Ask · Ultra`.

## Model catalog / CLI model probe (2026-09-23)
- **Problem:** Anthropic releases a model before the CLI accepts it. Claude Opus 5.5
  (`claude-opus-5-5`, released 2026-09-22) is rejected by CLI 2.1.263 with
  `[claude-code:unrecognized_model]` — offering it unconditionally would break every turn for users on
  an older CLI, hard-coding the previous model would hide the new one from users who updated, and a
  list baked into the code needs a release for every new model.
- **Three layers (`Core/ModelCatalog.cs` = pure logic, `Core/ClaudeModelCatalog.cs` = I/O):**
  1. **Default catalog `models.json`** — repo root, **fetched from GitHub raw** (`ReadRepoConfig`
     reads `githubRepo`/`noticeBranch` out of the shipped `WebUI/config.js`, i.e. the same repo and
     branch as notice.json) and **also bundled into the VSIX** as the offline fallback. It defines
     which models exist plus `label`, `family` and the order. **Order matters:** within a family the
     newest model comes first. Editing + pushing this file adds a model to installed extensions
     **without a release**. Fetch is gated by its **own opt-in** (`ModelCatalogFetchEnabled` /
     `…Decided` — third checkbox in the consent popup, third row under "Announcements & updates" in
     the settings window) and throttled to `RemoteRefreshInterval` = 12 h (`defaultsFetchedAt` in the
     cache); a failed fetch silently falls back to the bundled copy. Unlike the banners this fetch
     runs **host-side** (`HttpClient`), because the catalog is merged and probed host-side.
  2. **Local cache `%LocalAppData%\CodeAstrogator\models.json`** — the merged catalog plus, per model,
     `available` + `checkedCliVersion` + `checkedAt`. `MergeDefaults` keeps probe results and the
     file's order, refreshes label/family of `source: "catalog"` entries, and **never touches
     `source: "user"` entries** — users can add their own models by hand (id/label/family; anything
     written without a `source` counts as a user entry). A default missing from the cache is inserted
     right after its predecessor in the default list, so a newly released model lands next to its own
     generation (and becomes that family's top-level row as soon as the CLI accepts it).
  3. **CLI probe** — everything with no result for the **current CLI version** is verified against the
     binary; a CLI update (`claude --version`) re-probes everything.
- **How the probe works:** there is **no** `claude models` subcommand and no local model list —
  `/model` only prints the alias list (`sonnet, opus, haiku, fable, best, …`), no IDs. What works is
  `claude -p /model --model <id> --output-format json`: the report reads ``Current model: `Opus 5.5` ``
  for an ID the CLI knows and ``Current model: `claude-opus-5-5` `` (the raw ID echoed) for one it does
  not. `ParseModelKnown` compares the backticked name with the probed ID; equal ⇒ unknown.
- **No API call, no token (measured against CLI 2.1.263, 2026-09-23):** `num_turns: 0`,
  `total_cost_usd: 0`, `duration_api_ms: 0`, and the command still answers with `ANTHROPIC_BASE_URL`
  pointed at a dead port ⇒ purely local, the OAuth token is never touched (same rule as `/usage`:
  everything goes through the official binary).
- **Picker layout (`BuildPicker`):** only models with `available == true` are offered (unprobed ⇒ not
  offered — never hand the CLI an ID that fails the turn). The **first available model of each family
  is a top-level row**, every other one goes into the **"More models"** submenu. Family order comes
  from the catalog as a whole, not from what is available, so an old CLI that cannot run the newest
  Opus does not push the whole Opus group to the bottom. Measured on CLI 2.1.263: top level
  Opus 5 · Fable 5.1 · Sonnet 5 · Haiku 4.5, submenu Fable 5 · Opus 4.8 · Opus 4.7 · Opus 4.6 ·
  Sonnet 4.6 (Opus 5.5 dropped). A session saved with a model that is no longer listed keeps running
  on it; the WebUI adds it as an extra selected row and the pill shows its raw ID.
- **"More models" flyout (WebUI):** the submenu is a **separate panel to the LEFT** of the picker
  (`.mm-flyout`, appended to `#overlay-layer`), not an inline expander — the picker must keep its
  size, and a child of `.popover` would be clipped by its `overflow-y: auto` (the `popIn` animation
  leaves a `transform` behind, so even `position: fixed` stays trapped). It flips to the right side
  when there is no room. Teardown rides on `closeAllOverlays` (which calls `closeModelFlyout`), and
  the outside-click handler treats the flyout as part of the overlay — otherwise the `mousedown`
  would remove it before the row's `click` could fire. Opens/closes on **hover** with a 220 ms grace
  period (pointer crossing the gap) plus click for keyboard/touch. The toggle row carries its **own
  radio dot**, lit while the active model is one of the entries inside, and the rows in the flyout
  carry theirs — so both levels show the selection.
- **Wiring:** `RefreshAsync` runs off the UI thread behind a semaphore, reports after **every** probe
  (`models.list` fills in progressively — a first-run sweep is ~4 s per model), writes the cache and
  remembers the swept executable for the process. **`SendModelCatalog` must also post the RETURN value**
  (fix 0.8.1): with a complete cache — every start after the first sweep — nothing is probed, the
  progress callback never fires, and the WebUI stayed on its built-in fallback (Opus 5 on top, the
  selected `claude-opus-5-5` shown as an unknown extra row with its raw ID); `Invalidate()` + re-send on an options change. All
  processes are hidden (`CreateNoWindow`), stdin closed, 30 s timeout, with the shared no-hooks
  `--settings` file from `ClaudeUsageClient` so no hook can flash a console window. A cold start with
  a valid cache costs ~60 ms (measured), no CLI process at all.
- **Failure behaviour:** probe fails ⇒ entry stays unknown and is retried next time; no CLI at all ⇒
  nothing is reported and the WebUI keeps its built-in list; cache unwritable ⇒ the sweep just runs
  again next time.
- **Catalog updates:**
  - **2026-10-02 — Claude Sonnet 5.5** (`claude-sonnet-5-5`, released ~2026-09-28) added as the newest
    sonnet; Sonnet 5 moved behind Fable 5 into the older generations. CLI 2.1.280 does **not** know the ID
    yet (probe echoes it raw) ⇒ hidden, Sonnet 5 stays on top until a CLI update.
  - **2026-10-08 — Claude Haiku 5.5** (`claude-haiku-5-5`) added as the newest haiku; Haiku 4.5 moved behind
    Sonnet 5 into the older generations. CLI 2.1.294 knows it (probe renders the label `Haiku 5.5`); an older
    CLI echoes the ID raw ⇒ hidden, Haiku 4.5 stays on top. The WebUI's built-in fallback list keeps Haiku 4.5
    (models every shipped CLI runs).
  - **2026-11-04 — check, no change.** No new model: the current lineup per the docs (models overview +
    model-deprecations, platform.claude.com) is Fable 5.1 · Opus 5.5 · Sonnet 5.5 · Haiku 5.5 = our top rows, and
    CLI 2.1.312's binary contains no model ID beyond the catalog (only older ones + Mythos). All 12 entries are
    **Active**. **Watch Haiku 4.5:** its "not sooner than" retirement date (2026-10-15) has passed — still Active,
    not deprecated; drop it from the catalog once it is (≥ 60 days' notice). Left out on purpose: Sonnet 4.5
    (deprecated, retires 2026-11-30), Opus 4.5 (active, retirement not sooner than 2026-11-24), Mythos 5/5.1
    (Project Glasswing only).
  - **2026-11-10 — Claude Fable 5.2** (`claude-fable-5-2`, retirement not sooner than 2027-11-09) added as the
    newest fable; Fable 5.1 (now legacy, still active) moved behind Opus 5 into the older generations, right before
    Fable 5. `claude-mythos-5-2` exists too — Project Glasswing only, not in the catalog. CLI 2.1.319 does **not**
    know the ID yet (no `claude-fable-5-2` in its binary) ⇒ hidden by the probe, Fable 5.1 stays on top until a CLI
    update. Everything else unchanged (all other entries still Active).
  - **2026-12-22 — Claude Opus 5.6 + Claude Sonnet 5.6** (`claude-opus-5-6`, `claude-sonnet-5-6`, both retirement
    not sooner than 2027-12-21) added as the newest opus/sonnet; Opus 5.5 and Sonnet 5.5 moved into the older
    generations right after the top rows. CLI 2.1.352 already resolves both (`/model --model …` → label, no model
    call). Still left out: Mythos 5/5.1/5.2 (limited availability — verified organizations only; the CLI knows the
    IDs on every account, so the probe would show them to users who cannot run them). Opus 4.5 is now deprecated
    (retires 2027-01-22) — never was in the catalog. Haiku 4.5 still Active.
  - **Where the remote catalog comes from:** `noticeBranch` in `WebUI/config.js` is still `"master"`, but the
    repo only has `main` + `develope`. `raw.githubusercontent.com` serves `master` as the alias of the
    renamed default branch (`…/master/models.json` → 200, same content as `main`), so the fetch works — but
    it means a catalog change reaches installed extensions **only once it is on `main`**; committing it on
    `develope` alone is not enough.
- **Re-verify on a CLI update:** that the label-vs-echo distinction still holds and that the probe
  stays free of API calls.

## Active-file reference (2026-06-04)
- **Feature:** The file in the active editor tab is automatically appended as an `@<path>` reference
  to every prompt. Shown as a chip to the right of the slash button ("OrderService.cs").
- **Two-level control (the option takes precedence):**
  - **Option** `autoAddActiveFile` (boolean, default on) in the Unified Settings
    (`SettingDefinitions` + `AstrogatorOptions.AutoAddActiveFile`) = **master switch**.
    Off ⇒ feature fully off, **chip completely hidden**, no reference.
  - **Session toggle** = click on the chip → web→host `activeFile.setEnabled { enabled }`.
    Changes **only** `_activeFileSessionEnabled` in the bridge, **does NOT persist** to the
    option; applies until the session changes (reset to `ActiveFileDefaultOn` in
    `HandleSessionNew`/`HandleSessionLoad`/remote import). Off = chip with
    **strikethrough** (CSS `.active-file-chip.off`).
  - **Default option** `ActiveFileOnByDefault` (boolean, default on, v0.4.3) = what the per-session
    toggle resets to at the start of a fresh chat (seeded in the bridge ctor + every session reset
    via `ActiveFileDefaultOn`). On = a new chat references the file immediately (legacy behaviour);
    off = a new chat starts with the chip **off** (strikethrough) and the user clicks it to opt in
    per chat. Sub-option of `AutoAddActiveFile` in the settings window (greyed out when the master
    switch is off, like `IncludeSelectedLines`). Does not retroactively flip the current chat.
  - Effective reference only when `ActiveFileEffective = Option && Session`.
- **Tracking host-side:** `Services/ActiveDocumentTracker` via `IVsMonitorSelection`
  on `SEID_DocumentFrame` (focusing a tool window — including our chat — does not change
  this frame, so the last code file stays put). Path from
  `VSFPROPID_pszMkDocument`. Bridge: `OnActiveDocumentChanged`/`OnOptionsChanged`/
  `ready`/session change → host→web **`activeFile { path, name, optionEnabled, enabled }`**
  (`optionEnabled` controls visibility, `enabled` = session toggle; name=null ⇒ chip off).
- **Selected lines (2026-06-04):** If text is selected in the active editor, the
  reference appends the line range: `@<path>#L<top>` resp. `#L<top>-<bottom>` — verified
  empirically against CLI 2.1.161 (the CLI reads exactly those lines). Own option
  `includeSelectedLines` (boolean, default on; only effective when `autoAddActiveFile`
  is on). The selection is read via **DTE** (`ActiveDocument.Selection` as
  `EnvDTE.TextSelection`, `GetActiveSelection()` in the bridge) — only when the active
  document == the tracked path; the bottom line at column 1 is reduced by 1
  (the selection doesn't actually cover that line). `activeFile` additionally carries `lines`
  (e.g. "42-58", null = none/off); the chip then shows `OrderService.cs:42-58`
  (name + lines in separate spans: the name truncates with an ellipsis, the line span
  never shrinks → lines stay visible even with long file names).
  Live update: the UI sends `activeFile.refresh` (web→host) on **composer focus AND window focus**
  (back into the chat tool window), the host re-reads option + current
  selection (DTE has no usable selection-changed event; the editor selection
  is preserved when focus moves into the WebView tool window). The window-focus
  trigger covers the case "option changed in Tools→Options, then back into the chat".
- **Unified Settings limitation:** A conditional grey-out/disable dependency
  ("grey out IncludeSelectedLines when AutoAddActiveFile is off") is **not** possible
  via the Extensibility settings API — the `Setting.*` types expose
  no `VisibleWhen`/`enableWhen`, and patching the generated `settingsRegistration.json`
  would be fragile (risk: breaks the whole settings registration).
  Functionally it is correct anyway: with `AutoAddActiveFile=false` the chip is off,
  no reference, lines irrelevant — the lines option then simply has no effect.
  When the main option is turned off, the chip disappears (the subscription fires per the docs
  also on external settings-UI changes; the window-focus refresh is the
  additional safeguard against commit timing).
- **Prompt attachment:** In `HandlePromptSend` the active file (if
  `ActiveFileEffective` + not already present as an attachment, case-insensitive) incl.
  `#L` line suffix is included in the same "Attached files:" block as manual attachments.
  With remote active the chip is locked too (`setRemoteLocked`).
- Mock: sends `OrderService.cs:42-58` (optionEnabled always on) and reflects the session toggle.

## Message backgrounds & attachment display (2026-06-05)
- **Color distinction:** `.msg-user .msg-body` (blue) vs. `.msg-assistant .msg-body` (orange),
  each a subtle background + left 2px border. Vars `--msg-user-bg`/`--msg-user-border`/`-fg` +
  `--msg-assistant-bg`/`--msg-assistant-border`/`-fg` in **both** palettes
  (`:root[data-theme=dark|light]`). Deliberately NOT the brand accent (purple) — blue/orange separate the
  roles clearly; orange is the former Claude clay color. `ThemeService` does not overwrite these vars
  (Auto mode falls back to the palette defaults).
- **Glyph in the card (2026-06-05):** `makeMsgRow` now places the role glyph (`›`/`✳`) **inside**
  the bubble (`.msg-body` = flex container with `.gutter` + `.msg-content`), no longer as an
  outer sibling. Glyph color role-specific: user = `--msg-user-fg` (blue), Claude `✳` =
  `--msg-assistant-fg` (orange). `makeMsgRow` still returns `body` = the content element
  (all append paths unchanged). System notes (empty glyph) keep their indentation.
  - **Assistant avatar (2026-06-18):** the assistant `✳` glyph was replaced by the head logo —
    `makeMsgRow` renders an `<img class="gutter-logo" src="head.png">` for `role === "assistant"`
    (user/system still use the text glyph). `WebUI\head.png` = 32-px head icon (downscaled from
    `Resources\codeastrogator-head.png`), served from the WebUI folder like `logo.png`; CSS
    `.gutter-logo` 18×18 + `.msg-assistant .gutter { width:18px }`. The `--msg-assistant-fg`
    glyph color no longer applies (it's an image now).
- **"Copy as Markdown" on assistant bubbles (2026-07-27):** `addCopyMarkdownButton(contentEl, markdown)`
  appends `.msg-copy-btn` as a **third flex child of `.msg-body`** (after `.gutter` + `.msg-content`),
  *not* an absolute overlay — `--msg-assistant-bg` is a translucent `rgba`, so an overlay button would
  have the prose showing through it, and as a flex child it can never cover the first line. Faint
  (`opacity:.3`) until `.msg-assistant .msg-body:hover`. Copies the **raw markdown source**, verified
  byte-identical to the input.
  - **There is no single chokepoint for assistant bubbles** — the raw source must be captured at *both*
    creation sites: `assistantEnd` (`const md = a.accText` **before** `state.activeAssistant = null`) and
    `renderHistoricMessage` `case "assistant"` (`msg.text`). `renderMarkdown` discards its input and
    `state.messages` is a dead field (nothing ever pushes into it), so there is no store to read back from.
  - Deliberately added **only in `assistantEnd`**, never in `assistantStart`/`assistantDelta`, so a
    half-streamed message has no button. The button survives `assistantEnd`'s `a.el.innerHTML = ""`
    because it lives on the **parent**, not in `.msg-content`.
- **`copyText` had a shadowing twin (fixed 2026-07-27):** two `function copyText` declarations existed in
  the same IIFE; declarations hoist and the **last wins**, so every caller silently ran the later one —
  whose fallback was a bare `document.execCommand("copy")` with nothing selected, i.e. a no-op, leaving
  the working `fallbackCopy` textarea path dead. Now **one** declaration only. Keep it that way.
- **Jump-to-latest pill = pure function of scroll position (fixed 2026-07-27):** `updateJumpPill()` sets
  `.jump-pill` from `!isNearBottom()` (tolerance 40 px) and **nothing else** decides its visibility. It
  used to be shown only by `appendNode` when content arrived while scrolled up, so scrolling up by hand
  never revealed it and it disappeared for good once the turn went quiet.
  - Driven by the `scroll` listener **and a `ResizeObserver` on both `transcriptInner` (content height)
    and `transcript` (viewport height)** — scroll events alone are not enough: streaming text, the
    markdown re-render at `assistantEnd`, a card expanding/collapsing, the working rocket, and a
    tool-window resize all move the view relative to the bottom **without firing a scroll event**
    (verified: growing the pane until the content fit produced **0** scroll events, and only the
    observer hid the pill).
  - Safe against observer feedback loops because `.jump-pill` is `position:absolute` — toggling it
    cannot resize the observed elements. If it is ever made part of the flow, this needs re-checking.
  - **Deviation from the plan:** the spec (plan §Auto-scroll) calls it a **"Jump to latest"** pill; the
    label is **"Jump to bottom"**. "Latest" only made sense while the pill meant "new content arrived
    below" — now it appears whenever the view is off the bottom, usually with nothing new down there, so
    the label names the destination instead of implying novelty. The `.jump-pill` class/id keep their
    names.
- **Attachment chips in the transcript:** `appendMsgAttachments(body, attachments)` renders one
  `.att-item` per file (file icon + name, `path` as tooltip). Used by `renderUserMessage` (live) and
  `renderHistoricMessage` (role user). **Bug fixed:** the chips were previously built but never appended to
  the body element.
- **Expandable attachment previews (2026-07-13):** an attachment whose file **still exists** and is an
  **image or text** file (classified by extension: `attKind` / `ATT_IMAGE_EXTS` / `ATT_TEXT_EXTS`) becomes
  an expandable `.att-item.att-expandable` — a clickable chip header (`.att-chip.att-toggle` + `▸` chevron)
  and a hidden `.att-preview` panel below it (`<img class="att-img">` or `<pre class="att-pre">`).
  - **Default open-state by verbosity** (`attDefaultOpen`): **compact** → all closed · **normal** → images
    open, text closed · **detailed** → all open. `applyVerbosity()` re-applies this to every existing
    `.att-item.att-expandable` (via `item.attSetOpen`, which also lazy-loads).
  - **Side by side, collapsed beyond two rows (2026-10-29):** `.msg-attachments` is a wrapping row
    (`flex-flow: row wrap`, tops aligned) instead of one item per line — chips and preview cards sit next to
    each other where they fit (three phone screenshots in one row). A group that needs **more than
    `ATT_MAX_ROWS` (2) rows** with its default previews open starts **fully collapsed**. The preview sizes are
    only known once loaded, so `startAttachmentFit` hides the group (`.att-fitting`, `visibility: hidden`),
    waits until no open item is `.att-loading` (set by the lazy load, cleared by `attPreviewLoaded` on
    `img.onload`/text/downgrade; 2.5 s fallback), counts the rows (distinct `offsetTop`) and then collapses or
    reveals. A chip clicked by hand (`data-user-toggled`) is never overridden; a verbosity switch re-applies the
    defaults and fits again. Rows are measured once (no re-fit on resize). The mock serves a portrait SVG for
    paths containing "phone" (and its SVG is ASCII now — `btoa("×")` made it invalid UTF-8, no preview showed).
  - **Lazy content load:** on first open the WebUI posts **`attachment.preview` (web→host)** `{ path, token }`;
    the host reads the file **off the UI thread** (`HandleAttachmentPreview` → `BuildAttachmentPreview`, image
    ≤ 16 MB → base64 data-URI, text ≤ 200k chars w/ `truncated` flag) and replies **`attachment.preview`
    (host→web)** `{ path, token, ok, kind, dataUri?|text?, truncated?, reason? }`. `onAttachmentPreview`
    matches by `token` (registry `attPreviewReg`) and fills the panel.
  - **Image lightbox (2026-08-26):** the inline `<img class="att-img">` is capped at 320px, too small to
    judge a screenshot, so clicking it (`cursor: zoom-in`, title "Click to enlarge") opens
    **`openImageLightbox(dataUri, name)`** — a `.lb-backdrop` overlay in `#overlay-layer` with a bar
    (name · − · zoom % · + · Reset · ✕) over a clipped `.lb-stage`. Zoom: wheel **at the pointer** (the
    translation is compensated so the point under the cursor stays put), the −/+ buttons, `+`/`-`/`0`
    keys (the backdrop takes focus, `tabIndex=-1`, so keys don't reach the composer), double-click toggles
    fit↔200%; pan by dragging (pointer events + `setPointerCapture`) once zoomed, `cursor: grab`. Closed by
    the ✕, a click on the empty stage, or Esc — `closeAllOverlays()` calls `closeImageLightbox()`, which is
    also how opening one dismisses any other overlay. The mock answers `attachment.preview` with a
    generated SVG (and the history transcript carries a `screenshot.png` attachment), so the whole path is
    testable in `index.html`. Verified there via DevTools: buttons 100→80→125%, wheel 156% with matching
    translate, `0` resets, drag pans, and all three close paths.
  - **Missing / unreadable / non-previewable → plain chip:** on history load the host stamps
    `attachments[].exists` (`MarkAttachmentExistence`, called in `SendTranscript`) so a deleted file renders
    as a non-expandable name chip up front. A late failure (`ok:false`, or the file vanished between load and
    open) is downgraded live by `onAttachmentPreview` (strips the chevron + click, removes the panel).
    Live-sent messages omit `exists` → assumed present (the files were just attached).
- **Live vs. host record:** Live takes `sendPrompt` `state.attachments` **plus** the active file
  (from `state.activeFile`, if `optionEnabled && enabled`; name incl. `:lines`). Host-side
  (`HandlePromptSend`) the user message is persisted with `attachments`=[{name,path}] (explicit + active
  file with `#L` suffix in the path) and `text`=the **typed** text (without the "Attached files:" block);
  to the CLI still goes the text **with** the `@<path>` block. `SessionHistoryStore`
  serializes the whole message → `attachments` survives reload. The mock history shows two chips.

## Remote Control (2026-06-03; reworked 2026-06-21 → interactive, resumes the current chat; 2026-10-28 → CLI background session)
- **Current shape (1.0.0, CLI 2.1.29x+): a CLI background session** — `Services/BackgroundRemoteSession`, chosen when
  `--help` lists `--bg` (`CliCapabilities.SupportsBackgroundSessions`); the console variant below
  (`RemoteTerminalLauncher`) stays as the fallback for older CLIs. Both implement `Services/IRemoteSession`.
  - **CLI facts (measured 2.1.294, 2026-10-28):** `claude --bg [--resume <id>] --remote-control [name]` returns after
    ~2 s printing "backgrounded · `<short id>`" (+ hints `claude attach|logs|stop <id>`); the CLI's **daemon**
    (`claude daemon run --origin transient`) hosts the interactive session in a pseudo terminal (`--bg-pty-host`) —
    no window, independent of the starting process, so it **outlives VS**; the transient daemon exits by itself once
    no session is left. `claude logs <id>` = the session's terminal (ANSI): "/rc connecting…" then after ~8 s
    "/remote-control is active · Continue here, on your phone, or at **https://claude.ai/code/session_…**" — the
    same conversation got the **same** link on a second start. `claude agents --json [--all]` (no TTY) lists every
    active session — interactive ones (our `-p` turns too) and background ones (`id`, `sessionId`, `kind:
    "background"`, `status: busy|idle`, `state: "blocked"` = waiting for input / `"stopped"`, `pid`, `startedAt`).
    `claude stop <id>` → `state: "stopped"` (conversation kept); `claude rm <id>` drops the registry entry — the
    transcript `.jsonl` stays (verified). The old `claude remote-control` **subcommand** is no longer listed and
    ignores `--help` (it starts a server — don't probe it with `--help`).
  - **Flow:** `RemoteControl.Start` → `ClaudeWorkspaceTrust.EnsureTrusted` → `StartAsync` (`--bg [--resume] --remote-control
    "<chat title>"`, short id parsed via `ClaudeBackgroundSessions.ParseStartedId`). A monitor polls `logs` every 2 s until
    `ExtractRemoteUrl` finds the link, then every 3 s `agents --json --all` (busy/idle, the session id of a fresh
    session; **two** consecutive "gone/stopped" observations end it → `Ended` → the unchanged import + reload). Every
    poll raises `Changed`: the bridge posts `remote.state ready { url, activity, canOpenTerminal, inTerminal: false }`
    and **mirrors the transcript live** — when `~\.claude\projects\<munged cwd>\<sessionId>.jsonl` changed (write time),
    it is re-imported (`CliSessionReader.ImportTranscript`) and posted as `transcript.load` (the first sighting only
    records the stamp). "End remote session" = `stop` + `rm`. `remote.openTerminal` → a PowerShell console with
    `claude attach <id>` (closing it leaves the session running). `Dispose` (window/VS closing) only stops the polling;
    on the next `ready` the bridge **re-adopts** a still-running background session of the current chat
    (`RemoteControl.TryAdopt`: `agents --json --all`, `kind background` + `sessionId` = current record) and locks the
    panel again ("Remote control is still running for this chat"). An adopted session mirrors from its **first**
    look (`RemoteTranscriptMirror.Begin(fromStart: true)`) — the phone may have moved the chat on while VS was closed.
  - **Ended while VS was closed (fix 2026-10-29):** the end-of-session import only ran from the monitor's `Ended`,
    so a session that ended without VS watching — the user had Claude **shut the PC down** from the phone, VS died
    with it — never reached the history: the chat showed the state from before the remote start (plus later local
    turns), although the CLI transcript had everything (a local `--resume` turn even knew the remote turns). Such
    an entry stays in the registry as **`"state": "done"`** (no pid; CLI 2.1.312), `HasEnded` counts `done` too.
    Now `TryAdopt` also takes every **ended** background entry whose `sessionId` is a chat of this
    workspace's history (`SessionHistoryStore.Contains`, current or archived), imports `<sessionId>.jsonl`
    (`IRemoteControlHost.ImportEndedSession` → `SessionHistoryStore.Import`, the transcript is authoritative — it holds the local
    turns too), reloads the view when it is the open chat (note "Remote session imported — it ended while Visual
    Studio was closed") and then `claude rm`s the entry, so it happens once. The monitor also `rm`s the entry when
    it sees the session end while VS runs (else the next start would import it a second time). `Import` keeps the
    title of an existing record (it may have been renamed).
  - `ClaudeBackgroundSessions.RunAsync` waits for the **process**, not for EOF on its pipes (the spawned daemon could
    inherit them) — verified: the `--bg` call returns in ~2 s.
  - **WebUI:** `#remote-panel` is a **banner in the flow below the header** (`notice-banner remote-panel`, like the
    old tasks banner) — not an overlay, so the transcript below stays visible with the live mirror (user feedback:
    a card over the transcript hid the chat). Head: icon, "Remote Control", "· working…/· waiting", "Copy link",
    "Open in terminal", "End remote session", chevron; a click on the head folds the body (`.min`, kept across
    status polls; the buttons don't fold). Body: QR (`qr.js`, `drawQr` on a 120 px canvas), link (opens in the
    browser), status text. Statusbar "Remote: Claude is working…" while busy. The console fallback uses the same
    banner (no QR/link — the console shows them). With the background variant the composer stays usable — prompts
    are typed into the remote session (see "Prompting from the panel" below); the console variant keeps it locked
    (two processes on one conversation would race).
  - **Prompting from the panel during a remote session (built 2026-11-23, CLI 2.1.319; background variant only).**
    The CLI still has **no command to send input to a running background session** (2.1.319: `agents`, `attach`,
    `logs`, `respawn`, `stop`, `rm`; a parallel `-p --resume` turn would be a second writer → still rejected). So the
    panel does what a person would do — option (a) of the 2026-10-29 analysis, now with guards that make it safe:
    `Core/RemotePromptSender` runs **`claude attach <id>` in a hidden pseudo console** (`Core/PseudoConsole`, ConPTY;
    `STARTF_USESTDHANDLES` with null handles — else the child writes into the parent's redirected handles, measured),
    waits until the TUI has drawn (`❯` + 800 ms quiet, ~2–3 s), **pastes** the prompt (bracketed paste), checks it
    arrived, presses **Enter**, detaches (only the `attach` process is killed, never its tree — the CLI's daemon hosts
    the session). Measured: the session keeps running (`idle`), the prompt lands in its transcript; E2E with the
    built DLL against a throw-away `--bg` session (local `/context`, no model call): sent in 5.6 s.
    - **Guards** (the TUI is not an API): only when the latest frame shows the **input box** — not a dialog
      (`❯ 1. Yes`, "Do you want", "Enter to select", "Esc to cancel", …), where typed text / Enter would pick an
      option; only while the session is **`idle`** (busy → the tab holds the prompt and sends it at the next idle poll,
      "Waiting · goes to the remote session…", ✕/Esc takes it back = `remote.cancelPrompt`); **`\n` line breaks only** —
      a `\r` inside the paste submits the line (measured, it started a turn); escape/C0/C1 control characters removed;
      a leading `!` (bash mode) or `#` (memory mode) gets a space in front; Enter only after the pasted text is seen in
      the box (first words, or `[Pasted text …]`), else the box is cleared again (Ctrl+U per line, measured) and the send
      fails. Leftover text in the box is cleared first. Files go as @-references (no inline images).
    - **UI:** with `remote.state.canPrompt` the composer, `+` and the active-file chip stay usable (placeholder "Message
      the remote session…"); history / new chat / slash / Model · Mode stay locked (they act on the local session). The
      prompt stays in the input (read-only, "Sending to the remote session…") until `remote.prompt { state: sent }`,
      then the live mirror shows it. Errors → notify, the text stays.
    - **Contract:** host→web `remote.prompt { state: sending|queued|sent|error|cancelled, message?, held? }`,
      `remote.state.canPrompt`; web→host `prompt.send` (routed to the remote session while it runs),
      `remote.cancelPrompt`.
  - **Starting during a turn (2026-11-23):** two processes must not work on one conversation, so "Remote control"
    clicked while the tab's turn runs **arms** the start: `remote.state { state: "pending" }` → a banner "starts as soon
    as Claude has finished this turn" with **Cancel** (`remote.stop`), nothing locked, the turn goes on. The tab starts
    it from `OnTurnReleased` (busy flag down; a CLI follow-up turn keeps it pending); it wins over a prompt held at that
    moment. A WebView reload re-announces it.
    A pending **end-of-turn review** no longer blocks the start (it did, so an armed start failed on the list its
    turn had just built): starting remote control keeps the changes as they are, like "Keep all" (note in the chat) — only
    once it really starts (CLI found, no other tab has it).
  - **While `claude --bg` is starting (2026-12-22):** the chat belongs to the remote session from the click on
    (`IsActive` covers `IsStarting`). A prompt (or slash command) that arrives then, or that was held at the turn's end, waits:
    it goes to the remote session once it is up, or runs here if the start fails — the panel is unlocked at once in that
    case (`stopped` + error notification instead of the `error` state). It used to run next to the start, a second writer on
    the conversation. "End remote session" during the start ends the session as soon as it is up. The page has cleared
    its input for such a prompt, so `remote.prompt` carries **`held: true`** (the page leaves the input alone) and a text that
    can't be sent comes back with `composer.append`.
  - **The mirror never runs on the UI thread (2026-12-22, `RemoteTranscriptMirror`):** it reads and parses the whole `.jsonl`
    (100 MB+ in long chats) and did so under a lock the UI thread takes, too, which froze VS. Now one pass runs at a time,
    outside the lock; a change meanwhile makes it run once more; a result read before the session changed is dropped. The
    file watcher's last event may arrive after its timer is disposed — unhandled, that ended VS.
  - **`--resume` of a running session makes a copy (fix 2026-11-23, CLI 2.1.33x):** if the session is still running,
    `--bg --resume <id>` starts a **copy under a new session id** (help: "…or starts a copy and says so when the session
    is already running"). Right after a turn the panel's own `-p` process is still alive (prompt suggestion / background
    tasks), so an armed remote start wrote into a new transcript (`43f5e671…` next to `726d54a4…`) while the mirror
    watched the old one — no live mirror; the end import then found "2 sessions". Now the start awaits
    `ClaudeSessionService.ShutdownAsync()` before starting, and the monitor takes the session id from `agents --json`
    whenever it differs (not only when unknown), so the mirror follows a copy too.
  - **`state: "done"` is not the end (fix 2026-11-23, CLI 2.1.33x):** `agents --json` reports `"done"` after **every
    finished turn** while the session lives on (pid kept, `status: idle`; measured 2.1.330), and `"done"` without a pid
    after `stop`. `HasEnded` counted every `done` → the monitor imported and removed the running remote session after
    each of its turns ("Remote session imported"). Now `done` ends it only without a pid or with a dead process.
  - **Worktree guard of background sessions (2026-11-23, CLI 2.1.33x):** a `--bg` session may not Edit/Write in the main
    checkout by default — `worktree.bgIsolation` = `"worktree"` (default) blocks it until the session calls
    EnterWorktree; `"none"` lifts it. A remote session continues the user's own chat on their workspace, so
    `BackgroundRemoteSession.BuildStartArguments` starts it with **`--settings {"worktree":{"bgIsolation":"none"}}`** —
    this session only, no settings file touched. Measured 2.1.330: the daemon forwards `--settings` to the session
    (`~/.claude/daemon/roster.json` → `dispatch.launch.args`) and a Write in the checkout then works; the env var
    `CLAUDE_BG_ISOLATION` is read by the CLI but **not** forwarded by the daemon (`dispatch.env`), so it does not help;
    `dispatch.isolation` shows `none` either way (it is about `--worktree`). A session adopted from before this fix
    keeps the guard until it is restarted.
  - **Panel prompts in imported transcripts (fix 2026-11-23):** a prompt the panel sent (stream-json input, since
    2026-10-08, `entrypoint: sdk-cli`) is stored with **content blocks** (`[{type: text}, {type: image}]`), one typed in
    the terminal / the app as a **string**. `CliSessionReader.ImportTranscript` only read strings, so every panel prompt
    vanished from an imported or mirrored remote transcript (user report: the first prompt of a chat was missing after
    "Remote session imported"). Now text blocks become the user message (`<…>` command echoes still skipped), and the
    panel's "Attached files:" section turns back into attachment chips (`BuildUserMessage`).
  - **Live mirror (reworked 2026-11-23):** a `FileSystemWatcher` on `<sessionId>.jsonl` (250 ms debounce) mirrors on every
    write — not only at the 3 s status poll; write time **and size** decide "changed". Only changes go to the page:
    `transcript.mirror { reset, from, messages }` — the first message that differs from what the page has and
    everything after it (usually just the newest message, or a tool card whose result arrived); the first mirror
    after a (re)load rebuilds (`reset`). The page keeps the DOM nodes per mirrored message (`T.mirrorNodes`) and only
    redraws from `from` — no flicker, the scroll position stays unless you were at the bottom. Any `transcript.load` /
    `session.init` ends that bookkeeping (host: `_remoteMirrorSent = null`).
  - **Tests:** `RemotePromptSenderTests` (screen reading: idle box / dialogs / leftover text / paste seen;
    sanitizing), `BackgroundSessionsTests` (start output, logs → link, agents running/stopped, garbage). E2E by hand
    against 2.1.294 with the built DLL: start 1.9 s, link after 8 s, `idle`, end clean, daemon gone, registry empty.
- **The console variant (fallback, unchanged since 2026-06-21):**
- **What it does (v0.5.1):** opens the **current chat** in an **interactive** Claude Code session with
  Remote Control enabled — `claude --resume <id> --remote-control` (a top-level flag) — in a standalone
  **PowerShell** console. So you continue *this* conversation from the Claude app / claude.ai/code.
  A fresh chat with no CLI session yet (`!HasCliSession`) starts a new remote session
  (`claude --remote-control`, no `--resume`).
- **QR vs tracking trade-off (user picked tracking):** the CLI renders its QR code only inside a
  Windows-Terminal session (cmd / standalone-PowerShell conhost show just the link — confirmed with the user).
  A `wt.exe` launch would show the QR, **but** wt hands off to the terminal process and exits immediately, so
  the session can't be tracked (no auto-reload on close, "End" can't reach the terminal). The user preferred
  the clean lifetime over the QR → we launch a standalone **PowerShell** console (trackable) and you get the
  **link** there, not a QR. Rendering the QR in the extension panel isn't possible either: it needs the
  connection URL, which isn't in any readable file (`session-env` empty, `remote-settings.json` minimal, not
  in the session `.jsonl`) and the interactive console isn't captured. `WebUI/qr.js` stays unused.
- **Why this shape (verified against CLI 2.1.178):** the headless `claude remote-control` *subcommand* has
  **no `--resume`** — it always pre-creates a brand-new session (that was the old behaviour: hidden server,
  takeover only on stop). The top-level `--remote-control` flag *does* combine with `--resume` (probed:
  `--remote-control --resume <id> --permission-mode …` co-parse). It needs a real TTY, so it can't run
  headless. The **VS integrated terminal** was the chosen target but isn't viable: its only API
  (`ITerminalService` in `Microsoft.VisualStudio.Terminal.dll`, a brokered service) drags the VS-18 / .NET-10
  ServiceHub + BCL set (`ServiceHub.Framework 4.10` → `System.Text.Json` / `Collections.Immutable` /
  `IO.Pipelines` 10, `StreamJsonRpc 2.25`, `System.Memory 4.0.5`, …) into this net472 / 17.14-SDK project →
  unresolvable `CS1705` cascade; even via reflection the brokered service may not be granted to a 3rd-party
  extension. Hence a standalone PowerShell console (zero VS-internal refs).
- **Contract:** web→host `remote.start {}` / `remote.stop {}`; host→web
  `remote.state { state: "starting"|"ready"|"stopped"|"error", inTerminal: true, message? }` (no url/QR — the
  terminal shows those). The WebUI shows `message` in the panel; the old QR canvas / link / Copy button were removed.
- **Host:** `Services/RemoteTerminalLauncher` runs `powershell.exe -NoExit -Command "& '<exe>' <args>"`
  (single-quoted path; `<args>` = `--resume <id> --remote-control` or just `--remote-control`) with
  `UseShellExecute=true` (its own console). Exposes `IsActive` / `StartedUtc` / `LastError` + an `Ended` event
  fired once (Interlocked) from `Process.Exited` or `EndAsync`. `EndAsync` = `taskkill /PID <id> /T /F` (the
  shell spawns the node CLI child). `RemoteControl.Start` picks the resume id
  (`_history.Current.Id` iff `HasCliSession`), pre-accepts workspace trust, launches, posts `ready` +
  the status line. `prompt.send` / attachment / selection adds are no-ops while `RemoteControl.IsActive`.
  Bridge releases the launcher in `Dispose()`.
- **Session reload on end (`RemoteControl.OnSessionEnded`, fired by `Ended`):** unchanged import path —
  `Core/CliSessionReader` maps cwd → CLI project folder (`~\.claude\projects\<munged>`, non-alphanumeric → `-`,
  case-insensitive drive letter), finds `*.jsonl` touched since `StartedUtc-10s`, imports into our message
  schema (assistant blocks of one message.id merged, tool_use cards with status from tool_result; meta/
  sidechain/command skipped; sessions without a user message skipped), `SessionHistoryStore.Import`, loads the
  latest (`remote.state stopped` first → UI unlocks before `session.init`/`transcript.load`). For a resumed
  session this is the same conversation, now advanced. **Pitfall (kept):** `GetSolutionDirectory()` is
  UI-thread-only — captured on the UI thread before the background discovery; `stopped` always sent via try/catch.
  **Only the remote session itself (2026-12-22, `ClaudeBackgroundSessions.SelectRemoteSessionFiles`):** every session
  file touched meanwhile used to be imported, i.e. also the chats other tabs (or a terminal) worked on — their messages
  were replaced, checkpoints lost, and this tab could end up on another tab's chat. Now the file with the remote
  session's id; without one (old console way) everything no other tab owns.
- **UI:** Broadcast button on the chat tab (until 2026-12-22 left of history); active = panel over the transcript (status line + "End remote
  session"). Locked then: composer (`canSend` + `input.disabled`), all composer controls (+, /, Model·Mode,
  attachment chips via `.remote-locked`) and Rename/History/New chat (`setRemoteLocked`); only the gear stays
  usable. Statusbar state `remote` (accent pulse). Host re-announces `remote.state ready` on WebView reload
  while active. (`WebUI/qr.js` is now unused by this flow but left in place.)
- **Limitation (deliberate, console variant only):** no live mirror in the tool window — you work in the terminal;
  the chat reloads the advanced conversation when the session ends. (The background variant mirrors live.)
- **Workspace trust (v0.4.3, CLI 2.1.178):** Unlike headless `claude -p` (which bypasses the
  workspace-trust check entirely), `claude --remote-control` **refuses to start in an untrusted
  directory** (`"Error: Workspace not trusted. Please run `claude` … first"`). Opening a project
  for the first time and immediately starting a remote session therefore failed with that error.
  Fix: `Core/ClaudeWorkspaceTrust.EnsureTrusted(dir)` pre-sets `projects[dir].hasTrustDialogAccepted
  = true` in `~/.claude.json` (the same flag the interactive trust dialog writes) right before
  the remote session is launched — for the directory the user explicitly opened in
  VS. The project key is the working directory with **forward slashes** (e.g. `C:/Users/Jan/Repo`,
  trailing separators trimmed); an existing entry in any slash/case variant is reused (no duplicate
  key) and left byte-identical when already trusted. Read-modify-write is atomic (temp + replace,
  Newtonsoft `Formatting.Indented` = 2 spaces, matching the CLI). Best-effort: any I/O/parse failure
  is swallowed so the CLI still surfaces its own trust error. **Re-verify the `hasTrustDialogAccepted`
  key on CLI updates.**

## Slash commands (2026-06-03)
- **`slash.commands` (host → web)** `{ commands: ["clear", "compact", …] }` — the CLI's
  `system/init` event carries a `slash_commands` array with the commands actually available
  in headless mode (bare names, incl. skills). The parser
  (`SessionInitEvent.SlashCommands`) → the bridge caches the list and sends it on the
  init event as well as after `ready` (WebView reload). The UI replaces its static
  fallback list with it (in-place mutation, menu + autocomplete share the array);
  descriptions come from a UI map (`SLASH_DESCRIPTIONS`), unknown
  commands appear without subtext.
- **Popover scroll (v0.4.1, CLI 2.1.178):** the `slash_commands` list grew to **28+** entries
  (built-ins **+ skills**, skills now listed first → `deep-research` is index 0). The slash menu
  (`.popover`) and autocomplete (`.popover.autocomplete`) previously had **no height cap**, so the
  oversized list overflowed off-screen (`positionPopover` flipped it below the button → only the
  first item visible). Fix: `.popover` now has `max-height: min(70vh,460px)` + `overflow-y:auto`
  (one rule covers menu **and** autocomplete; short popovers never reach the cap). The
  `slash_commands` format itself is unchanged (still a JSON string array; parser ok).
  - **`grow` option (v0.5.2):** `openPopover(..., { grow: true })` lets a tall popover use the full
    space in its preferred direction (up to the window edge) instead of the static cap.
    `positionPopover(anchor, popEl, opts)` (signature changed to a single `opts` object — all callers
    updated) sets `maxHeight` to the available space above/below the anchor **before measuring**, then
    positions as usual (still flips when the preferred side is too small). The **model·mode popover**
    uses it (`side:"top"`) so it fills upward; other popovers keep the CSS cap.
- **`/help` host-side:** The headless CLI rejects `/help` ("isn't available in this
  environment") — the host instead answers with a synthetic help block
  (like `/login`), incl. a hint about the terminal + `claude --resume <id>` for
  interactive-only commands. `/help` is always appended to the dynamic menu list
  on the UI side.
- **Empirically clarified (CLI 2.1.161):** The bidirectional mode too
  (`--input-format stream-json`, since removed — see "Persistent CLI mode — REMOVED") is headless:
  TUI commands (`/help`, `/remote-control`, `/config`) stay unavailable there. `claude remote-control`
  exists as a standalone server mode (own sessions, no live mirror into the
  tool window); integration deliberately deferred.

## Drag-and-drop of files (2026-06-05, rewritten 2026-06-24)
- **Goal:** Drag files/folders from Windows Explorer onto the chat panel → they get added as
  attachment chips (the CLI reads them via `@<path>`).
- **Why not the DOM:** HTML5 drag-drop delivers `File` objects **without** a filesystem path
  (Chromium sandbox), but the CLI contract needs the real path. So the path must be recovered host-side.
- **Approach = navigation interception (the one that actually works in this runtime):**
  `ClaudeChatWindowControl` sets **`_webView.AllowExternalDrop = true`** so Chromium **accepts** the
  drop, and the page has **no JS drop handler** → Chromium's default action for a dropped file is to
  **navigate to its `file://` URL**. We intercept that:
  - **`CoreWebView2.NavigationStarting`** → if `e.Uri` is `file:` → **`e.Cancel = true`** (never let the
    SPA navigate away) + `AttachDroppedFileUri` → `new Uri(uri).LocalPath` (decodes `%20` etc.) →
    `WebViewBridge.AddFileAttachments`.
  - **`CoreWebView2.NewWindowRequested`** (already used for `target=_blank` → system browser) also
    handles `file:` URLs (a multi-file drop can open extra files as new windows) → same attach path.
  - Both events fire on the **UI thread** (`ThrowIfNotOnUIThread`); folders work too (a dropped dir
    navigates to `file:///dir` → `AddFileAttachments` accepts dirs).
- **⚠️ Dead end — do NOT go back to it:** `AllowExternalDrop = false` + WPF routed drag events
  (`DragOver`/`Drop`, tunneling **or** bubbling). The "forward OS drops to WPF" behaviour is **not in
  the `AllowExternalDrop` spec** and **does not happen** in the current WebView2 runtime — `false` just
  makes Chromium **reject** the drop (the **no-drop cursor** everywhere). Two prior fixes betting on
  WPF routes (2026-06-16 bubbling-only; 2026-06-24 both routes) both failed for this reason.
- **`AddFileAttachments` (public):** filters to existing files/dirs, builds `attach.added`
  ({name,path}); shared with the `+` picker (`HandleAttachFiles`). With remote control active
  it is locked (composer/attachments are locked anyway then). No UI contract needed — the existing
  chip flow. (Drop anywhere on the panel; the appearing chips are the feedback.)

## Editor context menu → prompt (2026-06-16)
- **Two commands in the code-editor right-click menu** (`.vsct`: own group `EditorCtxGroup` in
  `IDM_VS_CTXT_CODEWIN`; buttons `cmdidAddFileToPrompt` 0x0101, `cmdidAddSelectionToPrompt` 0x0102 —
  both `DynamicVisibility`+`DefaultInvisible`):
  - **"Add file to prompt"** → active file as an @-reference chip (`bridge.AddFileAttachments`).
    `BeforeQueryStatus` shows it when `ActiveDocument != null`.
  - **"Add selection to prompt"** → the selected range as an @-reference **attachment chip**
    (label `name:from-to`, path carries a `#L<from>[-<to>]` suffix), exactly like the active-file
    selection chip (`bridge.AddSelectionToPrompt` → host→web **`attach.added`** → existing chip flow).
    The CLI reads the referenced lines itself when the turn is sent; the prompt.send handler splits the
    `#L` suffix back off the path (`SplitLineSuffix`) so it lands outside the quotes of a spaced path.
    `BeforeQueryStatus` only on a non-empty selection (`TextSelection.IsEmpty`). *(Was a fenced code
    block appended via `composer.append` before 2026-07-01.)*
- **Handler** (`CodeAstrogatorPackage`): `OleMenuCommand` with `BeforeQueryStatus`; opens the
  tool window via `ShowAndGetBridgeAsync` and fetches the bridge via
  `ClaudeChatWindow.GetBridgeAsync()` → `ClaudeChatWindowControl.BridgeReady` (TCS, set as soon as the
  bridge exists). **Race protection:** If acted upon on the first open, before the WebUI reports `ready`,
  the bridge buffers the messages (`PostOrQueue`/`_queuedUiMessages`) and flushes them in
  `FlushQueuedUiMessages()` on the `ready` handshake (also applies to `attach.added`).
- With remote control active both are no-ops (composer/attachments locked).

## Autocompact window in the context popover (2026-12-17, 1.4.5)
- **Row "Autocompact window"** in the context breakdown (`autoCompactRow`): a select with "Auto (model default)"
  and 100k…1M; it shows and changes **`autoCompactWindow` in `~/.claude/settings.json`** (user scope), so it
  applies to the terminal CLI as well. web→host `autocompact.get {model}` (on every popover open — the file may
  change outside VS) / `autocompact.set {model, value: "auto"|tokens}` → host→web `autocompact.state`
  (`Core/AutoCompactSettings`, written via `ClaudeSettingsFiles.Update`: atomic, other keys untouched, refuses
  invalid JSON). Applies from the next turn (each turn is a new process; an idle background-task process keeps
  the old window).
- **How the CLI resolves it** (read from the 2.1.332 binary — settings schema + resolver, undocumented):
  `CLAUDE_CODE_AUTO_COMPACT_WINDOW` (process env or a settings file's `env`) wins → per settings file,
  `modelSettings["<canonical model>"].autoCompactWindow` replaces that file's top-level `autoCompactWindow`
  for the model (`/autocompact` writes there; the canonical name also matches `[1m]` / dated spellings) →
  `"auto"` = the window tuned for the model. Values: `"auto"` or ≥ 100 000 tokens; capped at the model's
  context size. The CLI also has a `--autocompact <auto|tokens>` flag (not used: the setting should hold in the
  terminal too).
- **Writing:** an existing `modelSettings` entry for the model is updated (it would shadow the top-level value);
  otherwise the top-level key is set, and "Auto" removes it. The popover warns when the env var is set (select
  disabled, like the CLI's own dialog) or when the solution's `.claude/settings(.local).json` overrides it.
- `maxTokens` of the context usage = the effective window (the "/ 600k"); `autoCompactThreshold` = window − buffer
  (33k). Verified with a local `/context` (no model call): `autoCompactWindow: 600000` → "22.6k / 600k".
- **⏳ Not handled:** `autoCompactEnabled` (the on/off toggle lives in `~/.claude.json`, written by the CLI's
  `/config`) — the popover only shows the threshold when it is on.

## Tool card heads and bodies (2026-12-16, 1.4.5)
- **Head** (`toolHeadLabel`): Bash/PowerShell show the model's `description` (tooltip: the full command), the
  command only when there is none. Glob adds "in <folder>"; LS, WebFetch (URL), WebSearch/ToolSearch (query) and
  Skill (name + args) got a label too (they used to show "running…" and then the first result line).
- **Badges** right of the head, before the status (`toolHeadMeta` → `.tool-meta`): shells — `⏱ <timeout>` when
  `input.timeout` is set (ms → "10m", `formatTimeout`) and "background" for `run_in_background`; Grep — `glob`,
  `type`, `-i`, `multiline` (the head itself is just `"pattern" in <folder>`).
- **Body** (`fillToolBody`): shells — the full command as code (`PS> ` / `$ ` prompt), then the live console /
  output; flat inputs (all values plain: Grep, Glob, Read, WebFetch, Agent, most MCP tools …) — key/value rows
  (`toolParamList`, friendlier names for ripgrep flags); nested inputs keep the JSON. Edit/Write keep their diff.
- **Output** (`appendToolOutput`): now shown for **every** result, not only above 200 chars (a short
  `git status` used to vanish — the head kept the command, the body only had the JSON input). Skipped only for a
  successful Edit/Write (the diff says it) and for a one-line result the head already shows. Errors in red.
- **History**: every tool message keeps `status` + `summary` (output capped at 4000 chars,
  `ChatSession.RecordToolResult`) → a reloaded chat shows failed tools with a cross (used to be a check for all)
  and the output when expanded. Cards replaced by a permission card have no tool message — unchanged.
- **Permission cards** without a diff (`permInputBody`): a command shows its description, the full command and
  its timeout instead of the raw JSON; other flat inputs as rows.

## Claude shows a path or an image — `show_path` / `show_image` (2026-12-16, 1.4.5)
- **Two model-facing MCP tools on the existing in-process server `vsbridge`** (`Core/DisplayTools`, listed by
  `McpPermissionBridge.BuildToolsListResult` after `permission_prompt`). Not a skill: an MCP tool is available
  in every chat of the extension automatically, with no file in the user's config. Input `{path, caption?}`;
  `path` must be absolute (the server does not know the CLI's cwd). **UNC and device paths are refused (2026-12-22,
  `NetworkPaths`)** unless they are on the share the workspace itself is on: the tools are pre-allowed, and merely looking
  a `\\server\share` path up makes Windows send the user's credentials (NTLM hash) to that server.
  - `tools/call` is now routed by `params.name`: `show_path`/`show_image` → `DisplayTools.Handle` (validates
    and answers with a plain text block; `isError` for a missing path, a relative path, a non-image or an
    image over 16 MB — the model sees why and can react). Everything else stays the permission prompt.
  - The server does **not** talk to the UI: the chat renders the card from the stream's `tool_use`
    (`mcp__vsbridge__show_*`) and colours it from the `tool_result`.
  - **Pre-allowed:** `--allowedTools mcp__vsbridge__show_path,mcp__vsbridge__show_image` (and a hook-side
    auto-allow as a safety net). `--mcp-config` is now passed in **bypass** mode too (only
    `--permission-prompt-tool` stays non-bypass), so the tools exist in every mode. `readOnlyHint` annotations.
  - Verified 2026-12-16 against the installed CLI (local `/context` with the new server, no model call):
    `vsbridge=connected`, tools `mcp__vsbridge__show_image` + `mcp__vsbridge__show_path` loaded. Note the
    model also sees `mcp__vsbridge__permission_prompt` (was always the case).
- **WebUI cards** (`showCard`, `.show-card` — deliberately not `.tool-card`: visible in Compact, never
  collapsed): name + folder (cut from the left), caption, buttons **Open** and **Show in Explorer** (hidden
  for folders). The folder/file icon is guessed from the extension, then fixed from the result text ("…as a
  folder card…"). `show_image` embeds the image (max 420 px high) once the result is ok; the data comes over
  the existing `attachment.preview` channel (`attPreviewReg[token].onResult`), click → the existing image
  lightbox (zoom/pan). A failed call turns the card red with the reason, buttons disabled.
- **History:** the tool message keeps `status` + `summary` of these two tools (`RecordDisplayToolResult`) so a
  reloaded chat shows the same card (images re-load from disk; a deleted image shows "no longer available").
- **New web→host `path.open {path, reveal?}`** (`WebViewBridge.HandleOpenPath`): folder → Explorer; file →
  its **default program** (`reveal` → selected in Explorer). The path comes from the model, so nothing that
  runs is shell-opened: executables/installers are only revealed (`FileOpenRouter.IsRunnableFile`), scripts
  (`IsScriptFile`: bat/cmd/ps1/js/py/sh/…) and files without a real default program go to the VS editor
  (`HandleOpenFile`) — no "How do you want to open this file?" chooser.
- Mock: the demo turn shows a folder, a file and an image card (fictional SampleShop paths); `path.open`
  answers with an info notification.
- **⏳ To check with a real turn:** that the model picks the tools up unprompted when it makes sense (only the
  tool descriptions steer that), and that a plan-mode turn may call them.

## Toolbar button + hotkey (2026-12-16, 1.4.5; Standard toolbar 2026-12-17)
- **Button at the end of the Standard toolbar** (`.vsct`: group `StandardToolbarGroup` 0x1032, parent
  `guidSHLMainMenu:IDM_VS_TOOL_STANDARD`, priority 0xF000). It holds only the existing `cmdidShowChatWindow`
  (opens/activates the chat window), placed a second time via `<CommandPlacement>` — no new command or
  handler; shows the logo moniker.
  - **Why not an own toolbar:** 1.4.5 shipped `<Menu type="Toolbar">` `AstrogatorToolbar` (0x1030, with
    `DefaultDocked`). VS registered it **hidden** (DTE `CommandBars["Code Astrogator"].Visible == false`
    after installing, verified 2026-12-17) — it only appears via View → Toolbars, so nobody sees the button.
    The Standard toolbar is visible by default. The 0x1030/0x1031 ids are retired.
- `ProvideMenuResource("Menus.ctmenu", 3)` (1 → 2 for the toolbar, → 3 for the Standard-toolbar move): the
  bump makes VS re-read the command table.
- **Hotkey Alt+C** (`<KeyBinding>` on `cmdidShowChatWindow`, scope `guidVSStd97` = Global).
  Chosen after dumping every effective binding of the running VS 2026 via DTE (`Commands[].Bindings`,
  German UI: `Strg`/`UMSCHALT`) plus the main-menu captions (`CommandBars["MenuBar"]`, mnemonics
  D B A I P E G L S T W F H): Alt+C is neither bound nor a mnemonic (Jan confirmed it free in VS).
  Ctrl+letter is fully taken (only Ctrl+Ö/Ä/Ü free); other free two-key options: Alt+J/K/M/N/O/Q/U/V/
  X/Y/Z; chord Ctrl+K, A. A first draft used Ctrl+Shift+Alt+A — too awkward (four keys). Ctrl+C as a
  chord prefix was rejected (would break Edit.Copy). Avoid Ctrl+Alt+letter on German layouts — it is
  AltGr (Q=@, E=€, M=µ …). Risk: another extension adding a top-level menu with mnemonic C. Users can
  rebind under Tools → Options → Keyboard (`View.CodeAstrogator`).
- **Focus into the prompt field:** the command (View menu, toolbar, hotkey) opens/activates the window,
  awaits the bridge, then `ClaudeChatWindow.FocusComposer` → WPF `WebView2.Focus()` + new host→web
  **`composer.focus`** (no `tab` → active tab; via `PostOrQueue`, so it survives a first open). The page
  (`focusComposer`) puts the caret at the end of the composer — unless it is disabled or a
  modal/popover is open. The notification-click path (`ActivateChatWindow`) is unchanged.
- **⏳ To check in VS 2026 after installing:** that the button shows at the end of the Standard toolbar (a
  user who customized that toolbar may have to reset it or add the command via Customize); that the hotkey
  reaches the command while the focus is inside the chat's WebView2 (it should — VS pre-translates accelerators).

## Clipboard / context menu (2026-06-03)
- **`clipboard.paste` (web → host)** `{}` — Ctrl+V in the composer: the `paste` handling
  in app.js only intercepts file/image content (the paste event has `kind === "file"` items
  resp. `files.length > 0`), `preventDefault` + `clipboard.paste`; plain text paste
  stays native. The host (`WebViewBridge.HandleClipboardPaste`) reads the Windows
  clipboard (WPF `System.Windows.Clipboard`): a file drop list → paths directly;
  otherwise an image → PNG under `%LocalAppData%\CodeAstrogator\pasted\` and answers with
  `attach.added` (the existing chip flow, the CLI reads the paths itself). The mock simulates
  `pasted-image.png`.
- **Copy context menu (UI-only, no contract):** Since `AreDefaultContextMenusEnabled=false`
  (ClaudeChatWindowControl), app.js shows on right-click on an existing
  text selection its own "Copy" popover at the mouse position (uses overlayLayer +
  closeAllOverlays/Esc; copy via `navigator.clipboard.writeText`, fallback execCommand).

## Theme application (Part B §8)
- `applyTheme` (app.js) now **replaces** the inline `vars` on `:root`, instead of only
  augmenting them: previously set keys are removed via `removeProperty` before the new ones
  take effect (`state.appliedThemeVars` remembers the keys). Bugfix: switching from "Auto"
  (the host sends VS-theme `vars` incl. `--bg`) to explicit Light/Dark (empty `vars`,
  palette via `data-theme`) otherwise left the old background vars standing — only the
  palette-only colors (`--comment`, `--accent` …) switched, the background did not.

## Permission bridge (Part A §A5)
- **Status: Phase 1 implemented** (real in-process MCP server `Core/McpPermissionBridge`,
  standard chat card allow/deny). `IPermissionBridge` is no longer just a stub. The extended
  editor inline diff mode (Phase 2/3) is still open. Details + spike findings + review fixes
  see section "Permission hook & inline diff review". Still to be verified in real VS.

## Auto-approve patterns (2026-06-05, v1.2.0)
- **Settings:** `AstrogatorOptions.AutoApprovePatterns` — **a `List<string>` since v1.3.0** (one
  glob pattern per entry, `*` = wildcard), persisted in the WritableSettingsStore as a **JSON array**
  (`JsonConvert.SerializeObject`). **Backward compatible:** `AstrogatorSettingsStore.ParsePatterns` reads
  at load both JSON (leading `[`) and the **old newline format** (split) — existing
  settings survive the upgrade; malformed JSON falls back to the legacy parse. `Normalize`
  (trim / drop blank lines / `Distinct` case-insensitive) runs on read **and** write.
  Store + `Copy` (deep list copy) extended. **UI (v1.2.5):** In the settings window as an editable
  **`DataGrid` list** (one column, theme-tinted via `VsBrushes` — Background/Foreground/Border/
  RowBackground as well as own `ColumnHeaderStyle`/`CellStyle` for Dark&Light) with **"Add"/"Remove"**
  buttons (section "Permissions"). `Load` splits the string at newlines into `PatternItem` rows,
  `ApplyAndPersist` commits the open edit (`CommitEdit`), trims, drops blank lines and dedupes
  (`Distinct`, case-insensitive) → again a `\n` string. "Remove" is disabled as long as the
  selection is empty. (Until v1.2.4 the field was a multiline TextBox.)
- **Match key / matching (reworked):** MCP tools (`mcp__…`) match on the **tool name**.
  Shell commands are split via **`ShellCommandSplitter.ExtractCommands`** into their **real sub-commands**
  (see below); the call is auto-approved only if **EVERY** sub-command is covered by a pattern.
  Since 2026-06-30 the matching is **one source of truth in Core**: `WebViewBridge.IsAutoApprovedByPattern`
  delegates the command case to **`ShellCommandSplitter.IsCommandCovered(cmd, patterns)`**
  (= `ExtractCommands` + `commands.All(sub => patterns.Any(p => MatchesGlob(sub,p)))`) and the MCP case to
  **`ShellCommandSplitter.MatchesGlob`** (the bridge's own private `MatchesGlob` was removed). Splitting an
  `&`-chain and requiring **all** parts prevents one part slipping the whole chain through. `MatchesGlob`
  = anchored, `*`→`.*`, case-insensitive, `Singleline` (so `*` spans newlines). Both helpers are now
  **unit-tested** (`ShellCommandSplitterTests`). Edit/Write → no pattern approval (diff card).
  `AutoApproveKey` remains only for the `canApproveAlways` check (≠ null).
- **`ShellCommandSplitter.ExtractCommands`** (quote- **and** here-string-aware `@'…'@`/`@"…"@`): splits
  on newlines, `;`, `&&`, `||`, whitespace `&` **and pipeline stages `|`**; **discards
  variable assignments** (`$x = …`, `VAR=…`, `AssignmentRx`) and bare variables (`$lorem`,
  `BareVariableRx`). So `$lorem = @'…'@ ; $lorem | Out-File -FilePath "x"` correctly yields
  `Out-File -FilePath "x"` instead of the assignment. **`Wildcardize`** replaces each quoted argument
  — **including the surrounding quotes** — with a bare `*` (`Out-File -FilePath "x"` → `Out-File -FilePath *`),
  collapsing runs `* *`→`*`. **Quote-agnostic (2026-06-30):** the old form kept the quotes (`"*"`),
  so a stored pattern only matched the *same* quote style — a command using single quotes / no quotes
  silently failed to match and the `*` "didn't work". Dropping the quotes makes the pattern match
  regardless of quoting. Safe because matching is per-split-sub-command, so a wildcard's `.*` can never
  span a real command separator. (The old `Split` stays for tests, but is no longer used in production.)
- **Splitter hardening (2026-06-30):** `SplitSegments` (the production splitter behind
  `ExtractCommands`) is now robust for both shells the extension drives. (1) **Escapes:** PowerShell
  backtick `` ` `` (unquoted + inside `"…"`) and bash backslash `\"` (inside `"…"`) escape the next
  char, so an escaped quote no longer flips the parser's quote state and an escaped separator no
  longer splits — e.g. `echo "a\" ; rm -rf /"` stays **one** command (previously the `\"` closed the
  string and ` ; rm -rf /` leaked out as a separate suggested command). A bare `\` stays literal so
  Windows paths (`WebUI\app.js`) are untouched — PowerShell has no `\` escape. (2) **Doubled quotes:**
  `""`/`''` are PowerShell's literal-quote escape and are kept inside the string. (3) **Nesting:** a
  `depth` counter for `(…)`/`$(…)`/`@(…)` and `{ … }` means separators inside a subexpression or
  script block don't split (`foreach ($i in $x) { a; b }` stays whole). Why it mattered: a buggy split
  pre-filled the "Always" popover with garbled/half-commands and could surface a dangerous fragment as
  its own suggestion. **Rejected alternative:** a real parser (`System.Management.Automation.Language.Parser`)
  parses only PowerShell, not the `Bash` tool's commands, and drags a version-fragile GAC assembly into
  the net472 VSIX; no maintained .NET bash parser exists — so the lightweight char scanner stays, hardened.
- **Hook:** `HandlePermissionRequestedAsync` checks `IsAutoApprovedByPattern` at the very top → on a hit
  **silently `allow`** (no card; null `updatedInput` → the MCP bridge echoes the input the CLI
  demands). Runs on the bridge background thread; the `GetOptions()` read is uncritical there.
- **"Always" button + popover (v1.2.2, UI reworked):** The card carries `canApproveAlways` +
  `approveAlwaysSuggestions` (`AutoApproveSuggestions` = `ExtractCommands` + `Wildcardize`, dedupe).
  A click on `.btn-always` opens a **popover** (`openApprovePopover`), which is now **as wide as the
  card** (`openPopover` `matchWidthEl`/`hAnchorEl` = `.perm-card`) and shows the patterns as an **editable
  list** (one row = one input + ✕, "+ Add pattern" — analogous to the settings window) instead of a
  textarea. "Cancel" (the card stays open) / "Add & approve". Save → web→host
  **`permission.approveAlways {requestId, patterns:[…]}`** → `HandleApproveAlways`: each pattern via
  `AddAutoApprovePattern` (dedupe, `SaveOptions`) + `ResolvePending(allow)` + card "Approved" +
  system note.
- **Boundary:** Read-only commands don't prompt anyway (CLI classifier) — patterns only apply
  to calls that would otherwise trigger the card.

- **Approval is strict, suggestions stay lenient (2026-12-22).** The lenient splitter also decided the approval, so
  `npm test` covered `npm test; $x = Remove-Item …` and `npm *` covered `npm test&rm …` or `npm run a $(rm …)`.
  `IsCommandCovered(command, patterns, toolName)` now reads the command as the tool's shell does (`StrictReader`) and
  fails closed: substitutions, parentheses, script blocks, file redirections, heredocs, unbalanced quotes and commands
  hidden in assignments or env prefixes always show the card. Text may only be dropped (comments, plain assignments) when the shell
  certainly ignores it too. `2>&1`, `>/dev/null` and `2>$null` are ignored for matching. `*` alone still approves
  everything; a pattern without `*` that is the whole command, too. For a command the reader cannot take apart
  (`CanBeCovered` false) "Always" suggests exactly its text (no button if that contains a `*`). When extending the
  reader, compare it with PowerShell's `Parser.ParseInput` on random input.
- **Warning for patterns that approve any code (2026-12-22, `Core/AutoApproveRisk`).** `bash -c *`, `python *`, `npx *`,
  `*` … are named where patterns are created: in the "Always" popover (web→host `patterns.check { patterns }` / host→web
  `patterns.checked { warnings: [{pattern, text}] }`, on opening and while typing) and below the list in the settings
  window. It only warns, never blocks, and existing patterns keep working. Known shells and interpreters only — `git *`
  or `npm *` can start other programs as well and are deliberately not flagged (a warning on every pattern is read by
  nobody). "Always" itself used to suggest `python -c *` for `python -c "…"`; it now offers that command as it is.

## "Auto-accept commands" toggle (2026-06-10)
- **What:** A toggle in the Model·Mode popover **below** the permission selection. If it is on, in
  the **`acceptEdits`** mode additionally **all** non-question tools prompted by the hook (Bash/PowerShell/
  MCP/…) are **silently** auto-approved — edits the CLI accepts itself in `acceptEdits` anyway, the toggle
  extends the same trust to commands. **AskUserQuestion stays interactive.** Effectively "bypass
  without the question auto-decline trap" (true `bypass` would disable the hook → questions auto-declined).
- **Gate:** `HandlePermissionRequestedAsync` (directly after the pattern check): `!isQuestion &&
  GetOptions().AutoAcceptCommands && _session.LaunchedPermissionMode == "acceptEdits"` → silently `allow`.
  Deliberately **`LaunchedPermissionMode`** (fixed at turn start), not the live setting — only `acceptEdits`
  routes *commands* (not edits) through the hook, so a mid-turn switch can never accidentally silently approve an
  edit prompt. No card (like pattern approve); the normal tool card of the
  `ToolUseEvent` stays visible.
- **Persistence/sync:** `AstrogatorOptions.AutoAcceptCommands` (default **false**), in the store + `Copy` +
  settings-window snapshot (popover-managed, "carry over untouched") extended. web→host
  **`autoAcceptCommands.set {enabled}`**, host→web in `session.init` (`autoAcceptCommands`). UI:
  `state.autoAcceptCommands`, toggle row + hint; **dimmed** (`.toggle-row.disabled`) when the
  chosen mode ≠ `acceptEdits` (it stays clickable — it is a sticky preference).

## Permission hook & inline diff review (Roadmap #1+#3)
> **Phase 0-A + Phase 1 IMPLEMENTED** (2026-06-04), verified in real VS.
> **Phase 0-B + 2 + 3 (inline edit review in the editor) IMPLEMENTED** (2026-06-19) — code complete,
> builds, the pure diff/reconstruction core is unit-tested; the **WPF adornment rendering still needs
> manual VS verification** (see the "Inline edit review in the editor" subsection below). Plan file:
> `docs/permission-hook-inline-diff-review-plan.md`.

**Spike 0-A — empirically confirmed against CLI 2.1.162 (important, some research assumptions were wrong):**
- HTTP transport works; `GET /mcp` (SSE attempt) may be **405** (the CLI continues POST-only).
- `initialize.protocolVersion = "2025-11-25"` (not 2024-11-05) → reflect back; set
  `Mcp-Session-Id`; the `X-Auth` header comes with every request.
- `tools/call.arguments = { tool_name, input, tool_use_id, _meta }` — the field is called **`input`**
  (the research assumption "tool_input" was **wrong**).
- **Show-stopper:** allow MUST return `{"behavior":"allow","updatedInput":<input>}` — a
  **`null` updatedInput is treated as deny by the CLI** (all tool calls fail). Echo of the
  original input (or an edited variant). deny = `{"behavior":"deny","message":…}`; envelope
  `{content:[{type:"text",text:<json>}],isError:false}`.
- **Large inputs (2026-11-12, CLI 2.1.319):** the permission tool's result goes through the CLI's normal
  MCP large-output handling. Above `MAX_MCP_OUTPUT_TOKENS` (default 25k tokens; can also be changed
  remotely via a feature flag) the CLI saves the result to a file and passes a **string** on. The prompt-tool
  check then fails with *"Permission prompt tool returned an invalid result. Expected a single text block…"*
  and the tool call errors. This happened when echoing a ~1,500-line `Write`. Fix: an unedited
  input over `EchoInputMaxChars` (20k chars) is **not** echoed back; `updatedInput` is left out. In 2.1.319 the
  allow schema has `updatedInput` **optional**. When it is missing or `{}`, the CLI runs the original input
  (permission-prompt-tool path, `kind:"launcher"`). Small inputs are still echoed so older CLIs keep working.
  Edited inputs must go back in full (partial accept in the editor review). So the tool also declares
  **`_meta: {"anthropic/maxResultSizeChars": 500000}`** in `tools/list`, which raises the limit for this one tool;
  other MCP servers keep theirs. The CLI caps the hint at 500k chars. Spike against 2.1.319: an edited
  150k-char `updatedInput` for a small `Write` failed with exactly the error above without the hint, and was
  written in full with it. This is better than raising `MAX_MCP_OUTPUT_TOKENS` for the whole CLI process,
  which would also let other servers' large outputs into the context.
  **Remaining risk:** an edited input over 500k chars still fails. Re-test both hints when the CLI updates.
  The root cause is arguably a CLI bug: the permission tool's result never reaches the model, but it still goes
  through the model-facing "save large output to a file" path.
- Slow decision (10 s) tolerated; `timeout:600000` in the mcp config.
- `TcpListener` chosen (no URL ACL needed); `HttpListener` avoided.

**Two UX levels:**
1. **Standard (like Claude in the chat):** interactive permission card in the chat (the card exists, §5.2),
   whole-call allow/deny. = "off" state of the add-on.
2. **Extended (toggleable):** only for file edits — **file list in the chat** (status
   open/accepted/rejected), a click opens the file in the editor, there an **inline diff** (red/green
   like VS Copilot) with **Accept/Reject per hunk**; partial acceptance via `updatedInput`. Toggle in the
   **Appearance popover** (gear, with Dark/Light/Auto).

**Mechanic reality (drives the design):** The MCP hook fires **per tool call and blocks** —
edits come one after another, not as a batch; at any moment exactly **one** edit is "open". The diff
is a **preview before the allow** — the CLI writes only on "Accept" (possibly with `updatedInput`).

**Phases:**
- **0-A — MCP protocol spike: ✅ done** (see spike block above).
- **1 — MCP bridge + standard chat card: ✅ implemented** (2026-06-04):
  - `Core/McpPermissionBridge : IPermissionBridge, IDisposable` — minimal HTTP/1.1 over
    **`TcpListener`** on `127.0.0.1:0`, `X-Auth`, dispatch (initialize/notifications/tools-list/
    tools-call) via purely testable builders (`BuildInitializeResult`/`BuildToolsListResult`/
    `BuildToolResult`/`BuildMcpConfig`/`IsAuthorized`); mcp config in
    `%LocalAppData%\CodeAstrogator\mcp-permission-<port>.json`; `Start()`/`Dispose()`.
  - `ClaudeSessionService.PermissionBridge` → in `RunTurnAsync` when `IsAvailable` **and the mode ≠
    bypass** `--mcp-config` + `--permission-prompt-tool mcp__vsbridge__permission_prompt` in
    `ExtraArgs`.
    `--permission-mode` controls the firing (Ask=default → Edits/Bash prompt; acceptEdits → only
    Bash/others; plan → idle; bypass → no flags). Makes "Ask" usable in headless `-p` for the first time.
  - `WebViewBridge`: starts/disposes the bridge; `OnPermissionRequested` → requestId, build diff
    (Edit: old/new_string; Write: file→content), post `permission.request`, status
    `waiting-permission`, `ConcurrentDictionary<requestId, PendingPermission>`, await;
    `permission.decision` handler (replaces the stub). UI (`app.js` card §5.2) **unchanged**.
  - Tests: `PermissionBridgeTests` (RPC shaping, mcp config, auth, allow-echo, deny, dispatch).
  - **Review fixes (adversarial workflow review, 3 confirmed findings fixed):**
    (1) **HIGH** open permission on abnormal turn end → `OnTurnCompleted` now calls
    `DenyAllPendingPermissions` (no orphaned card/TCS leak). (2) **MED** `ct.Register`
    registrations → are disposed in `ResolvePending` (no accumulation on the long-lived `_cts`).
    (3) **MED** net472: `NetworkStream.ReadAsync` does **not** honor the CancellationToken mid-read
    → accepted `TcpClient`s are tracked and closed via `Close()` in `Dispose()`, so that
    parked keep-alive reads/sockets don't leak.
- **Card UX + read-only (2026-06-04, after VS verification):** After Approve/Reject the
  **card collapses** (diff + buttons gone) and shows in the header (chevron **at the far left**) a status badge
  + border/header tint; clicking the header re-expands the (read-only) diff. Status:
  **Approved/Rejected** (decision) → after execution **Applied (green) / Failed (red)**, as soon as
  the edit's `tool.result` arrives (`UpgradePermissionResult` correlates via the
  `tool_use_id` = `requestId`; new host→web message **`permission.result {requestId, status}`**).
  **While "Approved" (the transient executing state, before applied/failed) a spinner shows at the
  far right of the card head** (`setPermSpinner`, `.perm-spinner` reusing `.spinner`; added in
  `setPermCardState` when status==="approved", removed in `applyPermissionResult`) — same running
  affordance as the Bash/tool cards. Covers chat-approve, edit-review finalize and auto-approved.
  - **No double card (the permission card REPLACES the tool card):** The CLI sends the `tool_use`
    **before** the permission prompt, so the tool card is shown first. On `permission.request`
    the UI removes the tool card of the same `tool_use_id` (`querySelector('.tool-card[data-tool-id]')`
    .remove()); host-side `RecordPermissionMessage` deletes the previously recorded `role:"tool"`
    message of the same ID and creates the `permission` message. (Pre-suppression failed on the
    event order and left the "running…" card hanging — hence this replacement approach.)
    Auto-allowed read-only tools (without a permission card) keep their tool card. Applies live **and**
    persisted (only the permission card stays in the history).
  - **Persistence (fix):** The decided card is now written into the history as a `role:"permission"`
    message (id=requestId, toolName, input, diff, status, ts) via `RecordPermissionMessage`, and on
    reload rendered by the historic renderer (`renderHistoricMessage`) in the same
    collapsed style with a status badge. Auto-denies (turn end/Stop/Cancel) are
    **not** persisted (only explicit user decisions).
  - The diff shows **old + new line numbers** (gutter, width adjusted to the largest number) —
    **file-relative**: the host determines the real start line of `old_string` via `FileStartLine`
    (Write = 1) → `diff.startLine`; `buildDiff` numbers from there. Line endings are ignored (2026-12-22): Claude writes
    `\n`, so a Write to a CRLF file showed every line as changed. Unchanged stretches are folded to 3 lines of context
    (click to unfold).
  - `app.js`/`app.css` (`permLabel`/`permStatusClass`/`setPermCardState`/`applyPermissionResult`/
    `buildDiff`), `WebViewBridge` (`RecordPermissionMessage`/`UpgradePermissionResult`).
  - **Read-only commands don't
  prompt:** the CLI has a built-in classifier; only **mutating** Bash/PowerShell calls
  (write/delete/install) go through the hook, reading ones (directory listing, `cat`, `git
  status` …) are auto-allowed — matches Claude Code standard behavior, not a bug.
- **Auto-approved edits = pre-decided card (2026-06-05):** In `acceptEdits`/`bypass` the
  MCP hook does **not** fire for edits (the CLI accepts itself), so no `permission.request` arrives.
  Previously: a normal tool card + system note "Auto-approved: …". Now the bridge itself sends, in the
  `ToolUseEvent` auto-approve branch, a `permission.request` with **`autoApproved:true`**
  (requestId = tool_use_id, diff via `BuildPermissionDiff`) and calls `RecordPermissionMessage(…,
  "approved")`. The UI (`permissionRequest`) renders the card on `autoApproved` directly as
  **decided/approved** (green, collapsed, **without** Approve/Reject buttons, no
  `waiting-permission`); the `tool.result` upgrades via the existing `UpgradePermissionResult`
  → `permission.result` to **Applied/Failed**. Applies live + persisted (role `permission`).
  Only `IsEditTool` (Edit/Write/MultiEdit/NotebookEdit); read-only keeps the normal tool card.
  The mock shows an auto-approved `Write` card in the demo turn.
  - **Card stuck on "Approved" + spinner (fix 2026-12-16):** with "Review all edits at end of turn"
    the hook auto-approves edits and `PostAutoApprovedEditCard` used to hop to the UI thread before
    posting + recording the card, while the hook had already answered `allow`. With a busy UI thread
    the CLI wrote the file and its `tool.result` arrived first → `UpgradePermissionResult` found no
    record, the card was posted afterwards and never upgraded. Now (1) the card is posted and recorded
    **synchronously on the MCP thread before the hook answers**; (2) a `tool.result` without a
    recorded card is parked in `_earlyToolResults` and applied by `RecordPermissionMessage` (covers
    the chat-decision paths, which complete the hook before recording); (3) on `ready`/`error` the
    UI drops any leftover `.perm-spinner` (`finalizeRunningToolCards`).
- **Parallel prompts, leftovers (fix 2026-12-22):** "Always" still posted `working` directly, and so did API retries and
  "compacting" — each expired the other open cards while the CLI kept waiting for them. All go through
  `PostStatusAfterDecision` / are held back while a prompt is open.
- **Parallel prompts (fix 2026-06-10):** Claude can call several tools at the same time
  (parallel tool use) → several open cards (Permission + Permission, or Permission +
  AskUserQuestion) at the same time. Bug: When **one** was answered, the other jumped to
  "expired". Cause: (1) host-side, every decision/answer handler posted `PostStatus("working")`
  as soon as the session was busy — even when other prompts were still open; (2) the UI tracked only
  **one** open card (`state.pendingPermission`) and let exactly that one "expire" on the status change away from
  `waiting-permission`. Fix: (1) **`PostStatusAfterDecision()`** stays
  `waiting-permission` as long as `_pendingPermissions` is **not empty**, and only goes to `working` on the last
  prompt; (2) the UI now tracks a **`state.pendingPermissions` (set)**; the
  status-change expiry expires **all still-open** cards (true abandonment, e.g. turn end),
  answered ones are long gone from the set by then. The set is cleared on `session.init`/`transcript.load`.
  Affects `WebViewBridge.HandlePermissionDecision`/`HandleQuestionAnswer` + `app.js`.

### Inline edit review in the editor (Phase 0-B + 2 + 3, 2026-06-19)
Opt-in "Review edits in the editor" (toggle in the **Permission section of the model/mode popover** →
`AstrogatorOptions.ReviewEditsInEditor`, default off). Each **mode radio** carries a one-line description
(`.radio-text` column = label + `.mm-hint`, dot top-aligned via `align-items:flex-start`). Each mode's sub-toggle
is **nested INSIDE that mode's text column** (`text.appendChild(subToggles[mode])`, not a sibling row) and shown
only while that mode is selected (`mm-subtoggle` wrappers, `syncSubToggles` show/hides by `display`): "Review edits
in the editor" under **Ask**, "Auto-accept commands" under **Auto-accept edits**. The `mm-subtoggle` has a full
`--accent` rail down its left and indents the toggle under it, so it reads as a child of the mode (the toggle's
own click `stopPropagation`s so it doesn't re-select the mode).
When **on** and a file-edit prompt (Edit/Write/MultiEdit) fires **in a mode that actually prompts** (Ask/Plan — not
acceptEdits/bypass, where the CLI auto-applies edits), the chat shows a **file
card** ("Accept all" / "Open in editor" / "Reject all") instead of the inline diff card; the diff is reviewed
**in the code editor** with per-hunk Accept/Reject, and partial acceptance is returned via `updatedInput`.
**"Accept all"** applies the full edit straight from the chat card without opening the editor — it is a plain
`permission.decision allow` (no `updatedInput`), which the MCP bridge echoes back as the original input
(`decision.UpdatedInput ?? originalInput`), i.e. every hunk accepted.

- **Pure core (UI-free, unit-tested) — `Core/EditReview/`:**
  - `LineDiff.Compute(old,new)` → ordered `LineSegment`s (Unchanged/Changed). Trims common prefix/suffix,
    LCS-diffs the middle → **multiple hunks** (unlike the single-block WebUI `buildDiff`). Equality ignores a
    trailing `\r` (CRLF==LF) but segments emit verbatim lines so a **full accept reproduces `new_string`
    exactly**. LCS capped at **1500 lines/side** (a 1500² `int[,]` is already ~9 MB, allocated inside
    devenv). **Over the cap the region is split patience-diff style** (`TrySplitOnUniqueAnchors` +
    `LongestIncreasingChain`): lines occurring **exactly once on both sides** become fixed anchors (longest
    non-crossing chain, patience-sort LIS with back-pointers) and the gaps between them recurse into
    `DiffMiddle`, so each gap normally drops under the cap on the first pass. Only a region with **no**
    line unique to both sides (e.g. thousands of repeats) still falls back to one big hunk.
    - **Why (bug fixed 2026-07-27):** the old code *gave up* over the cap and emitted the whole differing
      middle as one hunk. Because the middle spans first-edit→last-edit, a ~90-line spelling pass over a
      6565-line JSON language file reported **`+5108 -5108`** (verified: `en.json` → 20 hunks/`+92 -90`,
      `de.json` → 18 hunks/`+88 -89` after the fix). Symptom to recognise: **added == removed == roughly the
      file's line count**, one file-sized hunk, editor unscrollable. Regression tests:
      `LineDiff_ScatteredEditsInHugeFile_StayGranular`, `..._HugeFile_SegmentsStillPartitionBothTexts`,
      `..._HugeFileWithNoUniqueLines_FallsBackToOneHunk`, `..._HugeFile_CrlfVsLf_OnlyRealEditsAreHunks`.
  - `EditReviewSession.Build(tool, input, readFile)` → per-edit units (Edit/Write = 1; MultiEdit = one per
    `edits[]`), each diffed; `ReviewHunk { Index, UnitIndex, AnchorLine (1-based, anchored via the same
    CRLF-normalised `FindStartLine`), DeletedLines, AddedLines, mutable State }`. `BuildUpdatedInput()`
    reconstructs from **accepted hunks only**: Edit→`new_string`, Write→`content`, MultiEdit→surviving
    `edits[]` (fully-rejected edits dropped, `replace_all`/order preserved). **Nothing accepted → returns
    null → caller denies** (a null `updatedInput` would re-apply the full original edit). Tests: `EditReviewTests`.
- **Editor adornments (MEF) — `Editor/`:** `EditReviewMef.cs` exports two `AdornmentLayerDefinition`s
  (deletions below text, additions+buttons above) + an `ILineTransformSourceProvider`/`...Source` that
  **reserves bottom space** for phantom added lines by **adding to `line.DefaultLineTransform`** (composition,
  not absolute). `EditReviewViewAdorner.cs` (one per `IWpfTextView`, static `ConditionalWeakTable` registry)
  draws on `LayoutChanged`: red fill on to-be-deleted buffer lines, **green phantom added lines in the
  reserved gap** (buffer NEVER modified, positioned via `ITextViewLine.TextBottom`, **no `ViewportTop`
  subtraction** under `TextRelative`), and per-hunk Accept/Reject WPF buttons. Reserved space is a function of
  the **hunk set only** (not per-hunk decisions) so transforms compute once; `DisplayTextLineContainingBufferPosition`
  forces the relayout. Cancels the review if the buffer changes mid-review. The adorner also draws a **fixed
  Prev/Next nav toolbar** (▲/▼ + "N to review" count, `OwnerControlled` so it stays pinned top-right while
  scrolling) — `Navigate(±1)` jumps to the prev/next hunk anchor relative to the first visible line (wraps at
  the ends) via `ViewScroller.EnsureSpanVisible(AlwaysCenter)`. It raises a **`ReviewChanged`** event on
  attach/clear/decide and exposes **`ReviewHunks`** so the scrollbar margin can repaint.
  - **Viewport culling is mandatory in the draw loops (fix 2026-07-27).** `Draw()` runs on **every**
    `LayoutChanged`, i.e. every scroll tick, and rebuilds all adornments from scratch. Both `DrawHunk` and
    `DrawHunkApplied` therefore: (a) clamp the buffer-line highlight loop to `GetVisibleLineRange()` instead
    of probing every line of the hunk through `VisibleLine`, and (b) skip phantom/ghost rows failing
    **`YVisible(y)`**. Phantom rows live in reserved space and have **no buffer line to cull them by**, so
    without (b) a hunk spanning N lines built ~2N rects + `TextBlock`s per scroll tick — with the giant hunk
    from the `LineDiff` bug above (5108 lines) the editor became unscrollable. Keep both guards if these
    loops are touched; a legitimately large hunk (e.g. a whole-file `Write`) hits the same path.
- **Scrollbar marks (MEF) — `Editor/EditReviewScrollbarMargin.cs`:** an `IWpfTextViewMarginProvider`
  (`[MarginContainer(PredefinedMarginNames.VerticalScrollBarContainer)]`, `[Order(After=…OverviewChangeTracking)]`)
  adds a thin strip next to the vertical scrollbar (like git change / error marks). Gets the
  `IVerticalScrollBar` via `marginContainer.GetTextViewMargin(PredefinedMarginNames.VerticalScrollBar)`, draws
  one coloured tick per hunk at `GetYCoordinateOfBufferPosition(anchorLine.Start)` (green=add, red=delete,
  purple=changed, dim grey=decided). Repaints on the adorner's `ReviewChanged` and the scrollbar's
  `TrackSpanChanged`. **Note `PredefinedMarginNames`, not `PredefinedOverviewMarginNames`** (the latter doesn't
  exist in the 17.14 SDK).
- **Host wiring — `Services/EditReviewController.cs` + `Bridge/WebViewBridge.cs`:** the controller opens the
  doc (`VsShellUtilities.OpenDocument` + `IVsEditorAdaptersFactoryService.GetWpfTextView` via the package's
  new `GetComponentModel()`), hands the shared `EditReviewSession` to the view's adorner, and on **all hunks
  decided** invokes `FinalizeEditReview(requestId)` — the bridge then calls `BuildUpdatedInput()` itself and
  `ResolvePending(allow+updatedInput / deny)`. The edit-review request lives in `_pendingPermissions` like any
  prompt (status stays `waiting-permission`; teardown via `DenyAllPendingPermissions`/ToolResult-while-open/
  Dispose all `Close()` the adorner). **Manifest** now ships a `MefComponent` asset; csproj references
  `System.ComponentModel.Composition`.
- **Contract (web↔host):** host→web `permission.request` gains `editInEditor:true` + `hunkCount` (renders the
  file card); host→web **`permission.finalize {requestId,status}`** stamps the card decided + frees the
  composer (then the usual `permission.result` upgrades approved→applied/failed). web→host
  **`editReview.open {requestId}`** and **`reviewEditsInEditor.set {enabled}`**. "Accept all"/"Reject all"
  reuse the existing `permission.decision` path (allow/deny respectively; allow also `Close()`s any open
  editor review and echoes the original input = full accept). Persistence is unchanged
  (decided cards persist as role `permission` with the diff → historic render shows the read-only diff; the
  `editInEditor` flag is **not** persisted).
- **⚠ Needs manual VS verification (cannot be unit-tested):** that `ILineTransformSource.GetLineTransform`
  re-fires when a review attaches / after a hunk decision (the green text must land in a real reserved gap,
  not over code); button clickability vs. layer order; geometry/positioning. **Also unverifiable offline (added
  2026-06-19):** that the scrollbar-mark margin actually lands in the `VerticalScrollBarContainer` and its
  ticks line up with the scrollbar in both bar- and map-mode (the 6px strip may shift the scrollbar slightly);
  that the Prev/Next nav toolbar stays pinned and `EnsureSpanVisible` centers the target hunk. Fallbacks if the pure-phantom
  path misbehaves (same `EditReviewController` seam): (A) temporary buffer-insert + guaranteed revert,
  (B) `InterLineAdornmentTag` (settable Height), (C) VS diff viewer + per-file Accept/Reject in the chat card.
  An independent API-reflection panel (against the shipped 17.14.249 ref DLLs) confirmed every editor API used
  here exists with the signatures used; this re-fire side-effect is the one thing it could not validate offline.

### Review edits at end of turn (Auto-accept, opt-in, 2026-07-03)
- **What:** In `acceptEdits` mode, edits still apply live during the turn, but at **turn end** a list of every
  changed file appears **above the composer**; clicking one opens the same in-editor red/green per-hunk review,
  and the **next prompt is blocked** until the list is cleared (every file reviewed, or **Keep all**). Rejecting
  a hunk **reverts the already-applied change on disk**. One **cumulative** diff per file (pre-turn baseline →
  turn-end disk). Toggle: `AstrogatorOptions.ReviewEditsAtTurnEnd` (sub-toggle under Auto-accept edits).
- **Baseline is captured via the permission hook, NOT a `tool.use` read.** A `tool.use` stream event and the
  CLI's disk write race across two processes — reading the file then can lose the race (baseline already edited,
  or an empty read → revert-to-empty = **data loss**). So when the toggle is on + mode `acceptEdits`,
  `MapPermissionMode` returns the **explicit** ask-mode value (`manual` on 2.1.2xx+, null on legacy CLIs
  where omission still means ask — see the CLI-version notes at the top; passing nothing on a current CLI
  means `auto`, and Opus 5 then never calls the hook) so `Edit/Write/MultiEdit` reach the blocking hook;
  `ClaudeSessionService.EditsRouteThroughHook` is pinned per-turn. In `HandlePermissionRequestedAsync` a new
  branch (before the "Auto-accept commands" short-circuit) reads the whole file **before** replying (the CLI
  blocks on us ⇒ guaranteed pre-image), auto-`allow`s, and posts the pre-decided green card. The `tool.use`
  green-card path is suppressed for reviewable edits when `EditsRouteThroughHook` (else duplicate cards).
  `LaunchedPermissionMode` stays the user selection (`acceptEdits`) so "Auto-accept commands" is unchanged.
  Guards: Edit/MultiEdit baseline must still contain the first `old_string` (else the write landed → skip);
  a failed read on an existing file → **skip** (never a revert target); a non-existent path → baseline
  `TurnFileContent.Missing` (a file created this turn). `NotebookEdit` isn't modelled by `EditReviewSession` → applied but
  not reviewed.
- **State (all under `_turnReviewLock`):** `_turnEditBaselines` (path→pristine), `_turnBaselineSkip`,
  `_turnReviews` (path→`{Session,Baseline,Current}`). Carried over at **next-turn start** (`RunPrompt`,
  see "No longer a gate" below), reset at `session.new`/`load` + Keep/Discard all — **NOT** `OnTurnCompleted` (it runs *after* `TurnResultEvent` in the same
  turn and would wipe the just-built list).
- **The options are the single source of truth for the popover state (fix 2026-09-10).** The WebUI renders
  mode + sub-toggles from `AstrogatorOptions`, while the turn is driven by `ClaudeSessionService.Settings`.
  Those were only ever aligned in the `WebViewBridge` constructor and in the individual `*.set` handlers:
  `OnOptionsChanged` re-synced the MCP timeout **only**, and nothing re-pushed the popover state to the
  UI (`session.init` would, but it clears the transcript). Any drift therefore showed a control that
  lies — most sharply here: the toggle read **on** while the turn ran with `ReviewEditsAtTurnEnd == false`,
  so `EditsRouteThroughHook` was false, the CLI got `--permission-mode acceptEdits` and applied the edits
  itself, no baseline was captured and **no review appeared** — while the `tool.use` pre-render
  (decision #19) still showed the *same* green auto-approved card, so the UI looked identical to the
  working feature. Now: `SyncSessionSettingsFromOptions()` mirrors model/effort/ultracode/permission
  mode/`ReviewEditsAtTurnEnd`/MCP timeout (**not** `PlanMode` — session-only) and runs in the
  constructor, in `OnOptionsChanged`, and **before every turn** in `RunPrompt`; `SendModeState()` pushes
  the values back to the UI via `mode.update`. `LoadSettings()` also moved to the **top** of
  `InitializeAsync`, so no bridge can be constructed before the persisted options are in `_options`.
- **The feature no longer fails silently.** Every remaining way to end a turn with nothing to review used
  to be a `return` with no user-visible trace. Two dim system notes now cover them: (a) the option is on
  and the process was launched in `acceptEdits`, but the turn was **not armed** (`EditsRouteThroughHook`
  false) → "not armed for this turn … switch it off and on again to re-arm"; (b) `_turnBaselineSkip` is
  non-empty → "N changed file(s) could not be reviewed: pre-edit baseline not readable". Both are posted
  **outside** `_turnReviewLock` (`PostSystemNote` takes the history lock — do not nest the two).
- **Reuses `EditReviewSession`** by modelling each file as a **Write** (`old`=baseline, `content`=current disk);
  `BuildUpdatedInput` reconstructs (accept→disk line, reject→baseline line; all-rejected→null ⇒ host writes the
  original back, or deletes the file if Claude created it).
- **Exact write-back (2026-12-22, `Core/EditReview/TurnFileContent` + `TurnFileRevert`).** Baselines used to be
  `ReadAllText` strings written back with `WriteAllText`: Discard all dropped UTF-8 BOMs, turned UTF-16 into UTF-8 and
  replaced umlauts in ANSI files; an existing **empty** file counted as "created by Claude" and was deleted; a failed
  write was swallowed and the file left the list. Now a baseline keeps the **original bytes**, its encoding and whether
  the file existed. A full revert writes those bytes; a partial one uses the original encoding (the current one only
  if the text cannot be expressed in it). Before writing, the file on disk must be exactly what the review was built
  from — edited since ⇒ nothing is written, the review is rebuilt from the current content and the user decides again
  (`RefreshTurnReviewIfChanged`, also on opening a review). Files that could not be written stay in the list, with the
  reason in a banner.
- **The editor buffer must show the reviewed text (2026-12-22, `EditReviewController.ShowsReviewedText`).** A clean
  buffer that has not picked up Claude's write yet is reloaded before the read-only lock (which would block VS's own
  reload); one with unsaved changes gets no review (auto-attach skips it, the chip click says why) — Finish used to
  replace the whole buffer and save, losing those edits.
- **Applied-mode rendering (NOT a buffer swap).** The edit is already on disk, so the buffer **keeps the new
  content** and the adorner renders in **applied mode** (`SetReview(..., applied:true)`): the added lines are
  highlighted **green in place** (real buffer lines) and the removed old lines are shown as **red ghost text**
  above them (reserved space via the line transform). This required a second anchor per hunk —
  `ReviewHunk.AppliedAnchorLine` (new-text coordinates; the existing `AnchorLine` is old-text coords for the
  proposal flow). `EditReviewViewAdorner.DrawHunkApplied` + `ComputeReservedSpace` branch on `_applied`; the
  scrollbar margin and Prev/Next nav use `EffectiveAnchor`. Buttons read **Keep / Revert** in applied mode.
- **Editor lifecycle (`EditReviewController.OpenForPath/CommitPath/CancelPath`):** open = attach the applied
  review and make the buffer **read-only** (`IReadOnlyRegion` over the whole buffer) so stray typing / Ctrl+S
  can't shift the diff anchors. Commit: `ClearReview` → drop read-only → **only if something was reverted**
  write the reconstruction to the buffer + `SaveDocData` (accept-all writes nothing — buffer already final, no
  EOL churn); a fully-rejected **new** file is deleted (`IVsWindowFrame.CloseFrame(NoSave)` + `File.Delete`).
  Cancel/Keep-all/session-change: just drop read-only (the buffer was never changed → disk stays applied). This
  is much simpler and safer than a baseline buffer-swap (no divergence between buffer and disk). **⚠ Needs
  manual VS verification** (green/red-ghost geometry, read-only region, save path) — not unit-tested; the
  new-coordinate anchoring **is** unit-tested. Save may renormalize EOLs on files with unusual line endings.
- **No longer a gate — the review keeps collecting (2026-10-28, user request).** Until then
  `HandlePromptSend` refused a prompt while `_turnReviews` was non-empty ("Review N changed files before
  continuing"). Now the next prompt runs and `TurnReviews.BeginTurn` (instead of
  clearing everything) keeps the **baselines of the still-pending files** — so a file edited again is still
  compared against its content before Claude **first** touched it — drops the other baselines (decided, or
  edited back to identical; they get a fresh first-touch baseline), clears the skipped files, and closes open
  in-editor reviews (they make the buffer read-only and Claude may edit those files now). At turn end
  `TurnReviews.BuildAndPost` rebuilds the cumulative list; a pending file whose disk content is unchanged
  since its last build (`TurnReview.Current`) **keeps its review object**, decisions included; a carried list
  that ends up empty is cleared (`editReview.turnListClear`). `Commit` drops the file's
  baseline too (a later edit — e.g. a background task's follow-up turn — starts fresh). A follow-up turn
  also closes open in-editor reviews. **While a turn runs** the review actions (open/finish/keep/discard)
  are refused host-side (`ActionBlocked`, note) and greyed out in the WebUI (`.turn-review.locked`).
  Still blocked by a pending review: new chat / session switch / remote control (they would drop it). UI
  title now "N changed files to review" (tooltip explains the accumulation). On WebView reload the list is
  re-posted from `SendInitialSession` (`RepostTurnReviewList`). `turn.stop` also builds the list (a cancelled
  turn emits no `TurnResultEvent`).
- **Contract:** web→host `reviewEditsAtTurnEnd.set {enabled}`, `editReview.openTurnFile {path}`,
  `editReview.finishTurnFile {path}`, `editReview.keepAll`, `editReview.discardAll`; host→web
  `editReview.turnList {files:[{path,name,added,removed,allDecided}]}`, `editReview.turnFileState {path,allDecided}`,
  `editReview.turnFileDone {path}`, `editReview.turnListClear`. `session.init` carries `reviewEditsAtTurnEnd`.
- **Per-file finish (2026-07-09):** applied-mode reviews no longer auto-complete on the last decision — the
  adorner fires its `onCompleted` only via an explicit **Finish** (editor toolbar or chat chip; both route to
  `HandleFinishTurnFile`/`FinalizeTurnFileReview`, guarded by `Session.AllDecided`). The toolbar also has a
  **Reset** (`EditReviewSession.ResetDecisions`). Every decide/reset fires `onStateChanged` → `PostTurnFileState`
  → the chip's Finish button enables/disables. Finish when the tab is closed writes the reconstruction straight
  to disk (`TryWriteBackTurnReview` → `TurnFileRevert.Apply` when `!IsReviewing`). Proposal-mode
  (Ask-permission) reviews still auto-resolve on the last decision (`!_applied` branch in `Decide`).
  **Keep all** clears the list with no disk change; **Discard all** reverts every file to its baseline (deletes
  files created this turn) — open reviews go through `EditReviewController.CommitPath`, the rest via direct disk IO.
- **Turn-end review UX (2026-07-09):** (1) changed files that are **already open** get the inline review
  attached immediately at turn end (`EditReviewController.AttachIfOpen`, via `VsShellUtilities.IsDocumentOpen`;
  works for background tabs too — the adorner redraws on `LayoutChanged` when the tab is shown). Files not open
  are attached on demand on chip click. (2) Closing the review tab is treated like a cancel (`view.Closed` →
  `CancelPathCore`) so the chip can reopen the file (previously the stale `_turnViews` entry made `OpenForPath`
  no-op). (3) The editor tab caption gains a **"+N -M"** suffix while under review (`VSFPROPID_EditorCaption`,
  set in `AttachReview`, restored in Commit/Cancel). **⚠ Needs manual VS verification** (caption rendering).

### Lines deleted at the end of a file (fix 2026-12-22)
- Turn review: when the last lines of a file **without** a final line break were deleted, the hunk was anchored to a line that
  no longer exists — no buttons, and "Finish" stayed disabled forever. `ReviewHunk.IsPastEnd` puts it below the last line.

## "Open in Visual Studio" button on file cards (2026-07-09)
- File-based tool cards (Read/Edit/Write/MultiEdit/Notebook*) and permission cards now render a small
  open-in-editor icon button in the card head, right after the path. Shown only when a path is present
  (`cardFilePath(name, input, diff)` in `app.js`).
- **Which cards get the button (tightened 2026-07-15):** `cardFilePath` is tool-aware. `diff.path`
  (permission/diff cards) and the unambiguous `file_path`/`notebook_path` fields are honored for any
  tool; the bare `path` field is only treated as a local target for the actual file/folder tools
  (`Grep`, `Glob`, `LS`, `Read`, `NotebookRead`). Everything else — command tools (`Bash`/`PowerShell`,
  which carry `command` not `path`) and MCP/web tools that may use `path` for non-local things — returns
  "" and gets no button. Prevents a false-positive open button on e.g. MCP tools with a `path` arg.
  (Grep/Glob without an explicit `path` search the cwd and show no button — no cwd is in the input.)
- **Contract:** web→host `editor.openFile {path}` → `WebViewBridge.HandleOpenFile` opens the file in VS
  via `VsShellUtilities.OpenDocument` (plain open, **not** the diff review). Missing file → error
  system note. The button's click `stopPropagation()`s so it doesn't toggle the card's collapse state.
- **Non-text / binary files (2026-07-15):** `Read` can target images/PDF/`.ipynb`, and Edit/Write paths
  are arbitrary, so `OpenDocument` uses **`LOGVIEWID_Primary`** (VS picks the right editor per file type —
  notebook editor, …) rather than forcing `LOGVIEWID_TextView` (which rendered a PNG as
  binary garbage). Files VS has no editor for (`.exe`/`.dll`/unregistered binaries) throw on open → we
  fall back to **selecting the file in Explorer** (`explorer /select,"path"`, `RevealInExplorer`) and only
  surface an error if that also fails.
- **Only VS-owned types open in VS (2026-08-26) — `Core/FileOpenRouter.cs`.** `LOGVIEWID_Primary` still
  meant a PNG opened in **VS's** image editor; the user wants the file type's **default program** (image
  viewer, PDF reader, Office) for anything that is not really a VS file. `FileOpenRouter.Decide(path)`
  returns `VisualStudio` / `DefaultProgram` / `Explorer`:
  - directory → `Explorer` (unchanged);
  - extension (or bare name) in the **VS whitelist** → `VisualStudio`. Deliberately broad: source, project
    /build (`csproj`, `props`, `slnx`, `vsixmanifest`, …), config/data-as-text (`json`, `xml`, `yml`,
    `resx`, `jsonl`, …), docs (`md`, `txt`, `log`), plus extensionless names (`Makefile`, `LICENSE`, …).
    A wrong "VS" only opens the file in the IDE, whereas a wrong "default program" could hand a source
    file to an unrelated app — hence the asymmetry;
  - **runnable types → `Explorer`** (`RunnableExtensions`: `exe`, `dll`, `com`, `msi`/`msix`/`appx`,
    `vbs`, `jse`, `wsf`, `hta`, `jar`, `lnk`, `reg`, `inf`, `scr`, `cpl`, …). "Open with the default
    program" would **run** them, and a click in the transcript must never execute what a turn just
    produced or downloaded — they are revealed in Explorer instead. Script types VS edits as *text*
    (`bat`, `cmd`, `ps1`, `js`, …) are in the VS whitelist and open in the IDE, which is safe;
  - otherwise ask the shell whether the extension has a real handler → `DefaultProgram`
    (`Process.Start` + `UseShellExecute`, `OpenWithDefaultProgram`). A handler that resolves to
    `OpenWith.exe`/`rundll32.exe` counts as **none** (we would rather not pop Windows' "How do you want
    to open this file?" chooser), as does an unknown extension → falls back to `VisualStudio`, then
    Explorer. `svg` is treated as an image (default program), not as XML.
  - **Packaged (UWP/MSIX) default apps — the bug the first version shipped with (fixed same day).**
    `HasDefaultProgram` originally asked only for **`ASSOCSTR_EXECUTABLE`**, which is **empty for
    `.png`/`.jpg`/`.gif`/`.mp4`** when a packaged app owns the type: with Photos as the default,
    `AssocQueryString` returns `0x80070483 ERROR_NO_ASSOCIATION` and no exe path exists at all
    (measured on Win10 22H2 — `.pdf`→Acrobat, `.txt`→Notepad++, `.zip`→7-Zip all *do* report a path,
    which is why it looked fine in the unit tests). Images therefore counted as "unassociated" and kept
    opening in VS — exactly the symptom the user reported. The probe now consults **`ASSOCSTR_COMMAND` +
    `ASSOCSTR_EXECUTABLE` first and falls back to `ASSOCSTR_FRIENDLYAPPNAME`** when both are empty
    (a packaged handler still reports one, e.g. "Windows-Fotoanzeige" / "Medienwiedergabe"). Verified on
    this machine: `png`/`jpg`/`gif`/`mp4` → associated, `.qqq`/`.zzz9` (→ `OpenWith.exe`) → not.
    Regression tests: `HasDefaultProgram_PackagedImageHandler_IsRecognized`,
    `HasDefaultProgram_OpenWithPickerCountsAsNone`.
  `HandleOpenFile` switches on `Decide`: `Explorer` → `RevealInExplorer` (error banner only if that
  fails), `DefaultProgram` → shell launch and, if it throws, fall through to the VS/Explorer path — so no
  route is a dead end. Tests: `CodeAstrogator.Tests/FileOpenRouterTests.cs` (injectable
  association probe, so the expectations don't depend on the machine's registry).
- **Composer attachment chips (2026-07-15):** the file chips above the input (`renderAttachments`) reuse
  the same `openFileButton(a.path)` — an open button appears per chip when it has a path, and the chip's
  `title` is the full path. The chip's remove `.chip-x` was made more visible (solid neutral bg, red hover).
- **Sent-message attachment chips (2026-07-15):** `appendMsgAttachments` (chips under a user message, live
  + historic) also get an `openFileButton(path)` right of the name, but only when the file is present
  (`path && exists`) — a missing file would just yield a "File not found" banner. The button's click
  `stopPropagation()`s so it never toggles the inline preview. On preview downgrade (file gone/unreadable,
  `onAttachmentPreview` `m.ok === false`) the chip is cloned to a plain name-only chip and the now-dead
  open button is removed from the clone (`cloneNode` wouldn't carry its listener anyway).
- **Directory targets (2026-07-15):** a Grep/Glob card's `path` can be a folder, so `cardFilePath` may hand
  `HandleOpenFile` a directory. `File.Exists` is false for a dir, which previously produced a spurious
  "File not found" error. `HandleOpenFile` now checks `Directory.Exists` first and reveals the folder in
  Windows Explorer (`Process.Start` with `UseShellExecute`) instead of trying to open it as a document.

- **Scripts never run (2026-12-22):** `Decide` itself never returns `DefaultProgram` for anything in `ScriptExtensions` or
  `RunnableExtensions` (a test covers every entry). `.pyw`/`.pyz` used to be started by "Open" on a `show_path` card.

## Notification stack — incidental errors as banners (2026-07-15)
- **Two distinct error surfaces now.** Genuine turn/streaming failures (host `PostError`, paired with
  `PostStatus("error")` at the turn boundaries) still render inline in the transcript (`errorMessage`,
  `type:"error"`) and are recorded to history — they belong to the conversation. **Incidental UI-action
  failures** (open-file/-folder, clipboard paste, insert-into-editor, open-for-review, remote import) now
  go through **`PostNotify(message, level, autoCloseMs)`** → host→web **`type:"notify"`
  `{level, message, autoClose}`** and render as dismissible banners, **not** recorded to history and **not**
  touching the turn status.
- **UI:** `#notify-stack` (in `index.html`, below the header banners, above `.transcript-wrap`) holds a
  vertical stack of `.notify-item`s (`showNotify`/`dismissNotify` in `app.js`). Level `error|warning|info`
  colors the left border/icon; each has a close button; `autoClose` (ms, 0 = sticky) removes it on a timer.
  Identical `message`+`level` are de-duplicated (existing banner's timer is re-armed) so repeatedly clicking
  a broken open button doesn't stack copies. Open/paste/insert failures (open-file/-folder/-for-review's
  siblings — currently the three `HandleOpenFile` errors plus clipboard-paste and insert-into-editor) pass
  `autoCloseMs: 10000` (10 s); the remaining action errors (open-for-review ×2, remote import) are sticky.
  Mock (`index.html` in a browser): `editor.openFile` replies with a `notify` (`autoClose: 10000`) so the
  stack + auto-close are testable in isolation.
- **When adding a new error:** if it's the result of a user UI action (not a turn), prefer `PostNotify`;
  reserve `PostError` for turn/stream failures that should live in the transcript.

## Windows notifications (toasts) (2026-11-04)
- **What:** Windows toast (on by default, can be switched off) when a turn ends and whenever Claude waits for the user. Settings window →
  Behavior: **"Show a Windows notification …"** (`AstrogatorOptions.ToastNotifications`, default **on** since
  2026-11-04 — user decision; with the second option it only fires while VS is in the background) +
  indented **"Only while Visual Studio is not the active window"** (`ToastOnlyWhenInactive`, default **on**;
  greyed out while the first is off). Host-only — no WebUI / contract change.
- **Triggers (all in `WebViewBridge`, via `NotifyToast(tag, text)`):**
  - **Prompt waiting** — `HandlePermissionRequestedAsync`, right after the card is posted (so not for prompts
    that are auto-approved: patterns, Auto-accept commands, end-of-turn review baselines). Tag = the request id
    (tool_use_id). AskUserQuestion → "Claude has a question" + first question (+N more); ExitPlanMode → "Claude's
    plan is ready for review" + plan start; everything else → "Claude needs your permission" + `Tool: command`
    / `Tool: file name` / `server: tool` for MCP. **`ResolvePending` removes the toast** (answered, expired,
    denied at turn end) — every way a prompt settles goes through it.
  - **Turn end** — `OnTurnCompleted`, **not** for `exit.WasCancelled` (the user pressed Stop and is right
    there). Body = the main `result` text (`_turnResultText`, captured at the top-level `TurnResultEvent`,
    Markdown stripped, ≤ 200 chars) or "Your turn."; with an error "Claude stopped with an error" + message.
    CLI follow-up turns (background tasks) end the same way and notify too. Tag `"turn"` → a new turn-end
    toast replaces the previous one; `RunPrompt` removes it (the user is back).
  - Attribution line (small, grey) = **workspace folder name · chat title** (`ToastContent.Attribution`; the
    title is left out while "Untitled"). The workspace is the turn's `cwd`, kept in `_toastWorkspace` by
    `RunPrompt` — `GetSolutionDirectory()` throws off the UI thread, and the turn-end toast comes from the
    stream thread.
  - **Several VS instances (2026-11-04, user ran two projects whose turns ended almost together):** tags are
    per **AppUserModelID**, which every instance shares — with a bare `"turn"` the second instance's toast
    replaced the first one's, and the next prompt in one instance removed the other's toast. Every tag is
    therefore scoped to the process: `ToastContent.ScopedTag` = `p<pid>-<tag>`, cut to Windows' 64 characters
    from the front of the id (prefix and the unique end of a tool_use_id survive). A click reaches the
    instance that showed the toast (its `Activated` handler), so it brings the right VS to the front.
- **Text/XML:** `Core/ToastContent` (UI-free, `ToastContentTests`): ToastGeneric XML, everything escaped,
  control characters dropped (invalid in XML → `LoadXml` fails), never cuts a surrogate pair. Commands are
  **not** Markdown-cleaned (`**/*.cs` stays).
- **Showing: `Services/WindowsToastNotifier`** — WinRT `Windows.UI.Notifications` through **reflection**
  (`Type.GetType("…, ContentType=WindowsRuntime")`, like Windows PowerShell does), so no
  `Microsoft.Windows.SDK.Contracts` package and no extra DLL in the VSIX.
  - **AppUserModelID without a Start-menu shortcut:** `HKCU\Software\Classes\AppUserModelId\CodeAstrogator.Chat`
    with `DisplayName` = "Code Astrogator" and `IconUri` = `<extension dir>\Resources\icon-90.png` (fallback
    `WebUI\logo.png`) — the mechanism the Windows Community Toolkit uses for unpackaged apps. Rewritten on the
    first toast of each VS session (the extension dir changes with every update). The key stays behind after an
    uninstall (harmless; it only names the app in Windows' notification settings).
  - **Click:** `Activated` is a WinRT event — **`EventInfo.AddEventHandler` throws** "dynamically adding or
    removing event handlers is not supported for WinRT events", so the projected `add_Activated` is invoked
    directly (returns an `EventRegistrationToken`, verified 2026-11-04). The handler calls
    `CodeAstrogatorPackage.ActivateChatWindow` → restore if minimized (`ShowWindow SW_RESTORE`, keeps
    maximized) + `SetForegroundWindow` + `MainWindow.Activate()` + show the chat tool window. The live toast
    objects are kept (by tag) so their handler stays alive while they sit in the Action Center.
  - **Threading (fixed 2026-11-04 before release, user report "RPC_E_WRONG_THREAD 0x8001010E"):** `Show` is
    called from the **UI thread (STA)** for prompts and from the **CLI stream thread (MTA)** at turn end. The
    first version cached the `ToastNotifier` — created in the STA when a prompt toast came first, the turn-end
    toast then called it from the MTA and failed. Now **every WinRT call runs in one serial queue on thread-pool
    (MTA) threads** (`Enqueue` = `ContinueWith` chain, `TaskScheduler.Default`), a notifier is created per toast,
    and `_live` is only touched inside the queue (a `Remove` also stays behind the `Show` of the same tag).
    Re-checked with a C# harness: `Show` from an STA thread, then from an MTA thread, then `Remove` → no error
    (the old DLL failed the same sequence with `CO_E_OBJNOTCONNECTED`). **Rule: never hold a WinRT object across
    threads here — keep all of it inside the queue.**
  - **Foreground test:** `GetForegroundWindow` → owning process == devenv (main window, floating tool windows
    and dialogs all count as "looking at VS").
  - Failures are reported **once** per chat window as a `PostNotify` warning ("Windows notification could not
    be shown: …"); Windows' own switches (Focus Assist / notifications off for the app) are silent.
- **Verified (2026-11-04, Win10 19045):** registry-AUMID toast shown from Windows PowerShell 5.1 (same .NET
  Framework WinRT projection as devenv) with `ToastNotifier.Setting = Enabled`; the built `WindowsToastNotifier`
  driven through reflection: `Show` without error, `add_Activated` registers, `Remove` clears it.
  ✓ **Verified in VS 2026 (2026-11-04, 1.2.0 installed):** the toast appears during real use, and a **click
  brings Visual Studio to the front** (so the in-process `Activated` event does fire for a registry-AUMID
  toast without a COM activator, and `SetForegroundWindow` is granted).

## AskUserQuestion (interactive follow-up questions) — solved 2026-06-05 (real in-turn card via the permission hook)
- **Key finding (CLI 2.1.165, throwaway probes):** `AskUserQuestion` **routes through the
  `--permission-prompt-tool` hook** and **blocks** there like Edit/Write — `tools/call.arguments`
  carries `tool_name="AskUserQuestion"` + the full `input` (`questions`/`options`). So there **is**
  after all a mid-turn back channel (the earlier assumption "no channel" was wrong; it applied only **without**
  a configured hook — then the CLI auto-declines immediately: `-p` "The user did not answer the
  questions", bidirectional `is_error:true` "Answer questions?"). Verified: `behavior:"deny"` +
  `message:"<answer>"` → the CLI passes the `message` to the model as a **tool result**
  (`is_error:true`, but Claude correctly continues, e.g. "You chose **Apple**"). `allow` on the other hand
  lets the tool run → auto-decline; **deny+message is the way**.
- **Solution (implemented):** Reuse of the **`McpPermissionBridge`**. `WebViewBridge.HandlePermissionRequestedAsync`
  recognizes `ToolName=="AskUserQuestion"` and posts, instead of the diff card, a
  **`question.request {requestId, questions}`** (PendingPermission tracking identical). The UI
  (`buildQuestionCard`/`questionRequest`) replaces the previously shown tool card of the same id and
  renders per question `header`+`question`+clickable **`.q-option`** buttons (label+description) **plus
  a free-text field "Other"**. Single-select = radio, multiSelect = multiple. **Answering is always an
  explicit "Submit" click** (or Enter in the free-text field) — never a side effect of picking an option.
  - **No auto-submit (changed 2026-07-27):** a single single-select question used to submit the instant an
    option was clicked (guarded only by "no free text typed *yet*"). That stole the chance to pick an
    option **and then** add a note in the "Other…" field — by the time you reached for it, the answer was
    already gone. Do not reintroduce a one-click fast path here.
  - **Options are clearable toggles (2026-08-26):** clicking the **already selected** option of a
    single-select question **deselects** it (it used to be a no-op — the only escape from a stray click
    was picking a *different* option, so "no option, just my own text" was unreachable once anything was
    clicked). Single-select is therefore a *radio that can be cleared*, multiSelect toggles each label on
    and off as before; both go through `setOptionSelected(btn, on)`, which also maintains
    **`aria-pressed`** (the options are toggle buttons, not links). The per-question hint line states it
    ("Select one · click it again to deselect" / "Select one or more · click a selected option to remove
    it") and is only built for unanswered cards (`.q-card.answered .q-hint` is `display:none` for the
    in-place collapse after Submit).
  - **Empty submit is refused (2026-08-26):** with nothing selected anywhere **and** no free text, Submit
    (or Enter) shows `.q-warn` "Pick an option or type an answer." and focuses the first textarea instead
    of sending — the host would otherwise format `(no selection)` and the model would just ask again.
    Reachable much more easily now that an option can be deselected. Submitting also **disables** the
    textareas (a card built interactively kept them enabled after collapsing; history cards are built
    disabled).
  - **The free-text field is a `<textarea>` (2026-07-27),** not a single-line input — answers are sometimes
    several lines. Key handling **mirrors the composer**: `if (e.key === "Enter" && !e.shiftKey)` →
    **Enter submits, Shift+Enter inserts a newline**, one convention for both multi-line inputs in the UI
    (`ctrlKey` is not checked, so Ctrl+Enter submits as well). The hint line `.q-other-hint` states both.
    Auto-grown from JS (`st.grow`, one row → CSS `max-height:160px`, then it scrolls) with `resize:none`,
    since the inline height set per keystroke would fight a manual drag.
  - **Answered cards must re-measure on expand:** `.q-card.answered .q-body` is `display:none`, so a
    textarea built inside a collapsed history card measures `scrollHeight === 0` and stays one row high.
    The header's click handler therefore calls `s.grow()` for every question when expanding, and CSS lifts
    the cap (`max-height:none`) for answered cards — they are `pointer-events:none`, so a capped box could
    not be scrolled and a long answer would just be clipped. Submit →
  **`question.answer {requestId, answers:[{header,question,selected[],custom}]}`** → host
  `HandleQuestionAnswer` → `FormatQuestionAnswers` (text "The user answered:\n- <header>: …") →
  `ResolvePending(deny, message)`. Persisted as role **`question`** (`questions`+`answers`),
  `RecordQuestionMessage` replaces the redundant `tool` message; `renderHistoricMessage` renders the
  card read-only with the marked answers.
- **Tool-card replacement:** The CLI sends the `tool_use` **before** the hook → briefly a generic
  tool card, which the `question.request` (as in the permission flow) removes via `data-tool-id`.
  - **Race fix (2026-06-24):** "tool_use before the hook" is NOT guaranteed at the UI — the hook
    arrives over the **HTTP MCP server** while `tool_use` arrives over **ndjson stdout**; the two are
    independent and `question.request` can reach the WebView **first**. Then the late `tool.use` built
    a **duplicate** tool card that `questionRequest` could no longer remove — and because the answer is
    returned as an MCP **deny** (answer as the message), the CLI's `tool_result` is **`is_error:true`**,
    so that orphaned card rendered as **"failed"** even though the answer was accepted (exact symptom the
    user hit). Fix: a **race guard** at the top of `toolUse` — if a `.q-card`/`.perm-card` with the same
    `data-request-id` already exists, skip building the tool card (the interactive card already
    represents the call). Covers both orderings and hardens the permission race too. History was already
    correct (`RecordQuestionMessage` replaces the `tool` record by id). Mock now fires `question.request`
    **before** the racing `tool.use` and emits the errored `tool.result` to reproduce/verify.
- **CSS:** `.q-card`/`.q-option`/`.q-other-input`/`.q-actions`/`.q-warn` (+ `.answered` read-only style)
  in `app.css` (replaces the old `.ask-*`). The mock posts `tool.use`+`question.request` in the demo turn —
  since 2026-08-26 with **two** questions, one single-select and one `multiSelect`, so both paths (toggle
  off, several picks in the summary) can be exercised in `index.html` without VS. Verified there via
  DevTools: pick → repick → click-again-clears for single-select, add/remove for multiSelect, blank submit
  refused, free-text-only answer submits and summarizes ("Framework: own answer only · Suites: —").
- **Paged questions (2026-10-28, user request):** a card with **more than one** question no longer stacks
  them (3-4 questions took over the whole chat) but shows one at a time: a `.q-pager` above the blocks with a
  **tab per question** (`.q-tab`, its `header` or "Question n"; `✓` once it has a pick or text; click jumps
  there) and **‹ n / m ›** (`.q-nav-btn`, `.q-counter`). The action button reads **"Next"** until the last
  page, then **"Submit"**; Enter in a page's "Other…" field moves to the next question (and focuses its
  field), only on the last one it submits — the hint under the field says which. Selecting an option never
  auto-advances (same reasoning as "no auto-submit": the free-text field must stay reachable). A blank
  submit jumps back to page 1 with the warning. Answered/history cards keep the pager when expanded (tabs
  stay clickable; the head click only toggles collapse). Single-question cards are unchanged. Verified in
  `index.html` via DevTools (tabs, counter, Next→Submit, ✓ marking, expanded history card paging).
- **✕ cancels the question (2.0.2, user request):** `.q-cancel` in the card's header → **`question.cancel {requestId}`** →
  `HandleQuestionCancel`: denies the prompt with "The user cancelled the question…", records the card with
  `status: "cancelled"` and empty `answers` (history: "Cancelled — no answer") and then stops the turn exactly like
  `turn.stop` (`StopTurnByUser`, so background commands of the turn end, too). Only denying is not enough: Claude would
  carry on without the answer and the composer would stay in "queue" mode. The page focuses the input; a queued prompt
  stays there, as after Stop. Ctrl+. focuses the first control of the card's body, never the ✕.
- **Modes:** works in **"Ask", "Auto-accept" AND "Plan"** — the hook is wired for all modes except
  `bypass` (`ClaudeSessionService`, `PermissionMode != "bypass"`); AskUserQuestion is
  not an edit, so it prompts even with acceptEdits, and in Plan empirically confirmed (CLI 2.1.165: the hook
  fires, deny+message comes back). Only in "Bypass" there is no hook → auto-decline (accepted).
- **Removed old:** the former `askCard`/`sendText` "new message" fallback incl. `.ask-*` CSS.
- **Prompt timeout too short (fix 2026-06-16; precedence corrected 2026-06-17):** Questions/permission
  prompts timed out **well before** the assumed 10 min. **Cause:** the CLI's **default MCP tool-call
  timeout** is short (≈ 1 min). **The deliverer changed between CLI versions — verified empirically:**
  - **2.1.16x:** the config `timeout` field was **not** applied to tool calls; the **`MCP_TOOL_TIMEOUT`
    env var** was the only lever.
  - **2.1.178 (re-tested):** the config **`timeout` field IS applied to tool calls and TAKES PRECEDENCE
    over the env var** (probe: env=6 s + config=20 s → the CLI gives up after **20 s**; env=6 s + no config
    → 6 s; both in **ms**). So the env var alone no longer honoured the user's setting when a (fixed 1 h)
    config timeout was also present → the "Prompt timeout" setting was effectively pinned to 1 h.
  - **Fix:** the user's timeout now lives in the **config `timeout` field** (`McpPermissionBridge.ToolTimeoutMs`
    instance prop, seeded in the `WebViewBridge` ctor from `PromptTimeoutMs(opt)`, rewritten on
    `OnOptionsChanged` via `UpdateToolTimeout` → the `--mcp-config` file is re-written). `ClaudeSessionService`
    still sets `MCP_TOOL_TIMEOUT`/`MCP_TIMEOUT` as a **fallback** (in case a future CLI flips precedence back).
    `BuildMcpConfig(port, auth, timeoutMs)` now takes the value explicitly; the const is
    `McpPermissionBridge.DefaultToolTimeoutMs` (1 h).
  - **Configurable in the settings window** ("Prompt timeout", minutes): `AstrogatorOptions.PromptTimeoutMinutes`
    (default 60, clamped `Min/MaxPromptTimeoutMinutes` = 1–240). Flow: SettingsWindow → `AstrogatorOptions`
    (persisted via `SetInt32`) → `WebViewBridge` (ctor + `OnOptionsChanged`) → config file **and**
    `SessionSettings.McpToolTimeoutMs` (env fallback). Takes effect on the next turn (the file is
    re-read per turn, and every turn is its own process). **Re-test on CLI update** (the deliverer + env var names are version-dependent — see above).
  - **Transport-level timeout (fix 2026-06-30 — the *real* "expires after ~5 min" cause):** the MCP
    `timeout` field is an **application-layer** limit; the CLI's HTTP client (Node/undici) ALSO enforces a
    **transport timeout** (~5 min of header/body inactivity — undici `headersTimeout`/`bodyTimeout` ≈ 300 s)
    that the `timeout` field does **not** lift. Our old server held the `tools/call` HTTP response open with
    **zero bytes** until the user decided → at ~5 min the client aborted **and retried** the call (a fresh
    permission/AskUserQuestion prompt), regardless of a 60 min `timeout`. **Both** permission prompts and
    AskUserQuestion ride the same `tools/call` path, so both were affected. **Fix:** `tools/call` is now
    streamed as **SSE** — `WriteToolsCallSseAsync` writes the `text/event-stream` headers immediately, emits a
    `: keep-alive` comment every `KeepAliveIntervalMs` (25 s, « 5 min) while the user decides, then the
    JSON-RPC result as one `data:` event and closes the connection (`Connection: close`). The periodic bytes
    reset the client's inactivity timer, so only the MCP `timeout` field bounds the wait. The client advertises
    `text/event-stream` (it opens a GET SSE stream — we still 405 that), so an SSE POST response is legitimate.
    Other methods (initialize/tools/list/notifications) stay plain `application/json`. **Re-verify on CLI
    update** that the CLI accepts the SSE-delivered tool result.
- **Timeout/abort cleanup (fix 2026-06-16):** If the CLI ends an open prompt itself (MCP tool
  timeout) **or** the turn ends while a card is still
  open, the card was previously still clickable **and** the "Working" indicator (rocket) did not come back
  (status hung on `waiting-permission`). Now: (1) `OnSessionEvent` `ToolResultEvent` checks whether the
  `tool_use_id` is still in `_pendingPermissions` (= the CLI resolved the prompt itself) →
  `ResolvePending(deny)` + host→web **`permission.expire {requestId}`** + status restored inline
  (`working`, if no further prompts are open). (2) `DenyAllPendingPermissions` (turn end/Stop/Dispose)
  also posts `permission.expire` per card. UI: new dispatcher case `permission.expire` →
  `expirePermissionCard`, which now **also handles `.q-card`** (`expireQuestionCard`: marks
  `answered expired`, collapses + read-only, "Expired — no answer"). `.q-card.expired` = warn-tinted.
- **0-B — editor adornment feasibility: PLANNED** (smallest MEF prototype: additions as
  "phantom" lines + deletions red + WPF buttons per hunk; `IWpfTextViewCreationListener` +
  AdornmentLayer + possibly `ILineTransformSource`, alternatively "temporarily in buffer +
  decorate + revert"). **The riskiest part**; it decides inline vs. fallback (VS diff viewer).
- **2 — Extended: file list + open + inline display (PLANNED):** Setting `AstrogatorOptions.ReviewEditsInEditor`
  (default off) + toggle in the Appearance popover; contract: web→host `editReview.setEnabled`,
  host→web `editReview.state`; edit-review card host→web `permission.fileEdit {requestId,path,
  status}` + `permission.fileEdit.update`; web→host `editReview.open {requestId}`. NEW
  `Services/EditReviewController` opens the doc, computes hunks (line-based, like `WebUI buildDiff`
  host-ported), shows inline adornments; initially Accept/Reject **per file**.
- **3 — Per-hunk + updatedInput (PLANNED):** Per-hunk buttons in the editor; on completion
  reconstruct `new_string`/`content`/MultiEdit from **only the accepted hunks** →
  `allow + UpdatedInput` (all rejected → deny). Pure merge logic → unit-testable (redeems #3).

**Out of scope (v1):** Diff for non-edit tools (JSON in the standard card), batch review across several
blocking calls, additional side-by-side.

**Contract additions:** **Phase 1 (implemented):** `permission.request`/`permission.decision`
(§3, existing) + new host→web **`permission.result {requestId, status:"applied"|"failed"}`**
(the edit execution result on the card); the persisted `role:"permission"` message carries
`status` (approved/rejected/applied/failed) + `diff.startLine`. **Phase 2/3 (planned):**
`editReview.setEnabled {enabled}` (web→host), `editReview.state {enabled}` (host→web),
`editReview.open {requestId}` (web→host), `permission.fileEdit {requestId,path,status}` +
`permission.fileEdit.update {requestId,status}` (host→web).

**Critical Files:** NEW `Core/McpPermissionBridge.cs`, NEW `Services/EditReviewController.cs`
(+ MEF adornments, possibly `Editor/`); `Core/ClaudeSessionService.cs`, `Bridge/WebViewBridge.cs`,
`Options/AstrogatorOptions.cs`, `Services/AstrogatorSettingsStore.cs`, `CodeAstrogatorPackage.cs`,
`WebUI/app.js`+`app.css`; NEW tests `PermissionBridgeTests.cs` + `EditReviewTests.cs`.

**Risks:** Editor adornments (phantom lines + in-editor buttons) = the most involved/riskiest
part, verifiable only via build + manual VS test (several iterations expected); MCP timeout
on a long review; correct updatedInput merge semantics vs. CLI write.

**Recommended order:** Phase 1 fully finished first (independently valuable, closes the #1 base),
then spike 0-B, then phases 2/3 with intermediate verification.

## Marketplace listing / naming (2026-09-23)
- **`<DisplayName>` = `Code Astrogator — Claude Code Chat`** plus a `<Tags>` element (claude,
  claude code, anthropic, ai, chat, assistant, agent, llm, copilot alternative, cli, …) in
  `source.extension.vsixmanifest`. Reason: the Marketplace indexes name + description + tags, and a
  search for "claude" did not surface the extension at all.
- **In-product strings are separate and stay plain "Code Astrogator":** `CodeAstrogatorPackage.vsct`
  (`ButtonText`, View → Other Windows, editor context menu), the tool-window caption and the WebUI
  wordmark. Only the store listing and the row in the Extensions manager carry the long name —
  those two cannot diverge, the Marketplace name *is* the manifest `DisplayName`.
- `marketplace-overview.md` (the store overview page) carries the same heading.

## Logo / icons (2026-06-04, logo+accent new 2026-06-05)
- **2026-06-05:** New logo (purple **astronaut robot**) brought in + accent color switched from
  orange (Claude clay) to **dark purple**. `Resources\codeastrogator.png` +
  `WebUI\logo.png` replaced by the new 256-px master; all 6 sizes (16/20/24/32/90/200)
  re-rendered via System.Drawing. CSS tokens `--accent`/`--accent-hover`/`--accent-faint`
  in `WebUI\app.css` changed: **dark** `#8d5fc7`/`#a079d4`/`rgba(141,95,199,0.16)`, **light**
  `#6a3fa0`/`#583488`/`rgba(106,63,160,0.12)`. The entire UI uses `var(--accent)` → one place
  per theme is enough. `ThemeService` does not overwrite `--accent` (the brand color stays fixed, the comment
  "clay" → "purple brand" updated).
- **Master:** `Resources\codeastrogator.png` (astronaut robot, 256×256, transparent). The
  Marketplace sizes (`icon-90`, `preview-200`) and the WebUI empty-state logo are generated
  from it via System.Drawing (HighQualityBicubic) — for a new logo just replace the master
  and re-render.
- **Head-only master (2026-06-18):** `Resources\codeastrogator-head.png` (256×256, transparent) —
  the helmet/face only, **no shoulders, no waving hand**, centered. The **small** sizes
  `icon-16/20/24/32` are generated from it (the full body is an unreadable blob at 16–32 px —
  menu entry + tool-window tab via the ImageMoniker).
  Re-render recipe (System.Drawing, HighQualityBicubic, all on a 32bpp ARGB copy):
  1. **Erase the raised hand** from a copy of the full master — it overlaps the helmet's lower-left,
     so a plain rectangular crop can't avoid it. Clear to transparent: `x≤92 & y≥84` (glove/forearm)
     **plus** `x≤72 & y≥55` (the fingertips poking up left of the left ear knob). Leaves the helmet
     outline (x>92 there) and the left ear knob (x 78–95, y 55–88) intact.
  2. **Crop the head box** `x76,y14,w117,h105` (left ear knob → antenna ball; dome top → collar).
  3. **Center aspect-correct** on a 256 canvas (margin 10 → drawn 236×212 at 10,22).
  4. **Downscale** to 16/20/24/32.
  Both masters are source-only (`<None Remove="Resources\**">` in csproj), not shipped in the VSIX.
- **VSIX manifest** (`source.extension.vsixmanifest`): `<Icon>Resources\icon-90.png` +
  `<PreviewImage>Resources\preview-200.png` (Extensions Manager / Marketplace) and
  `<Asset Type="Microsoft.VisualStudio.ImageManifest" Path="Resources\CodeAstrogator.imagemanifest"/>`.
- **Menu command + tool-window tab:** a shared **ImageMoniker** instead of two mechanisms.
  `Resources\CodeAstrogator.imagemanifest` defines Guid `854bf90d-…07c7` / ID `1` (`AstrogatorLogo`)
  with 16/20/24/32 sources via **pack URI** (`/CodeAstrogator;component/Resources/icon-NN.png`).
  - **`AllowColorInversion="false"` on the `<Image>` (0.5.3, important!):** VS defaults this to *true* and
    applies dark-theme colour inversion/adaptation to moniker images. On this full-colour logo that
    washed the blue suit out to a muddy green in the menu/command icons (looked "off" vs the raw PNG;
    a cache refresh did **not** help because it's a render-time transform, and it hit *every* use of
    the moniker — menus, the View→Other Windows entry, the tool-window tab). `false` = render as
    authored. Set this on any new full-colour moniker.
  - `.vsct`: `guidCodeAstrogatorIcons` symbol + `<Icon guid="guidCodeAstrogatorIcons" id="AstrogatorLogo"/>` +
    `<CommandFlag>IconIsMoniker</CommandFlag>` on the show-window button.
  - `ClaudeChatWindow`: `BitmapImageMoniker = new ImageMoniker { Guid = …07c7, Id = 1 }`.
- **csproj:** `icon-16/20/24/32.png` as **`Resource`** (embedded into the DLL → pack URI;
  verified: they live as `resources/icon-NN.png` in `*.g.resources`). `icon-90`, `preview-200`
  and the `.imagemanifest` as `Content` + `IncludeInVSIX`. `<None Remove="Resources\**">` before it,
  otherwise a duplicate item (the SDK default-None glob). Changing the GUID ⇒ keep it in sync at three places:
  imagemanifest, .vsct symbol, `ClaudeChatWindow.AstrogatorIconsGuid`.
- **⏳ Still to be checked visually in VS 2026:** the icon in the Extensions Manager, on the menu entry
  "View → Other Windows → Code Astrogator" and on the tool-window tab (16 px is small —
  possibly draw a higher-contrast mini variant).
- **Empty state (deviation from plan §5.2):** The former inline-SVG pixel robot
  (`buildRobot`) was replaced by the logo (`buildLogo` → `<img class="robot logo-img"
  src="logo.png">`, `WebUI\logo.png` = a copy of the 256-px master, loaded via virtual host/`file://`).
  Wordmark "✳ Claude Code" → **"Code Astrogator"** (sparkle glyph removed);
  tagline "// TODO:
  Everything…" → **"// pre-flight check complete. where to, captain?"**. The class `robot` stays
  (still hooks into `.h-short .robot { display:none }` at low height). The
  sign-in hint "Not signed in to Claude Code" stays deliberately (nominative = the CLI product).
  Note Light theme: the logo body is light — on white the dark outlines carry the
  contrast; if too pale, a light variant later.

## Settings and several VS windows (2026-12-22)
Every VS instance keeps its own `AstrogatorOptions` copy. `AstrogatorSettingsStore.Write` used to save all of it, so any
change in one window took back what another had changed. It now writes only the values that differ from what this
instance last read or wrote (`_known`, `Changes`); the lists (patterns, fonts, extensions) are merged: stored list + added
here − removed here. `_known` stays this window's own view, not the merged one — otherwise the next save would take the
other window's entries for removed. Same value changed in both = last writer wins. Other windows' changes are taken over within two seconds (2.0.3), when the
settings window opens (`ReloadOptions`) and, for the auto-approve patterns, before every turn, so a removed pattern stops
working everywhere. Unused font files are only deleted if no window lists them (`FontsInUse`). The merge is unit-tested
(`SettingsMergeTests`). Since 2.0.3 the values are in `settings.json`, for the app's windows as well.

## Miscellaneous
- **Session history: persisted** as JSON per workspace under
  `%LocalAppData%\CodeAstrogator\history\<sha1(solution-dir)>.json` — loaded when opening
  the tool window, saved after each turn / session change / on close.
  400 messages per session; no cap on the number of chats since 2.0.0 (old ones are in the archive, one file each). CLI sessions remain
  resumable via `--resume` also across VS restarts (the CLI keeps the conversations itself).
  Several windows on the same folder: see "One data folder".
- Browser test of the UI: open `WebUI/index.html` directly (mock adapter active, simulates a
  complete turn incl. tool card and permission/diff card).
- Build: VS-2026-MSBuild (`…\18\Community\MSBuild\Current\Bin\MSBuild.exe`),
  Tests: `vstest.console.exe` from VS 2026.
