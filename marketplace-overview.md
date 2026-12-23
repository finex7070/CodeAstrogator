<div align="center">

<img src="https://raw.githubusercontent.com/finex7070/CodeAstrogator/main/Resources/preview-200.png" alt="Code Astrogator" width="120" />

# Code Astrogator - Claude Code for Visual Studio

**Claude Code for Visual Studio, with a real chat UI, inline code review and a safety net**

Not a terminal in a tool window: a full chat panel for the Claude Code CLI. Review Claude's edits right in
the code editor, approve commands with one click, rewind any prompt, and keep going from your phone.

<br />

<img src="https://raw.githubusercontent.com/finex7070/CodeAstrogator/main/Screenshots/streaming-turn.png" alt="Code Astrogator running a build with live console output inside Visual Studio" width="400" />

</div>

---

## Why Code Astrogator

Claude Code is great in a terminal. Inside an IDE you want more than a terminal: see what Claude changes,
decide what stays, and undo it when it goes wrong. That is what Code Astrogator is built around.

- **A real chat, not a console.** Rendered Markdown with tables and code blocks, tool cards with live
  console output, approval cards with a diff, clickable question cards. Everything Claude does is readable
  and clickable, nothing scrolls by as raw terminal text.
- **Review Claude's edits where you code.** Proposed edits show up *inline in the code editor*: deletions
  in red, additions as green lines, **accept or reject each hunk**. Or let Claude work uninterrupted and
  review every changed file at the end of the turn, while you already write the next prompt.
- **Rewind anything.** A checkpoint before every prompt. Roll back code, conversation or both, file by
  file, **including changes made by bash commands and scripts**. Your own git repository is never touched.
- **You stay in control.** Approve commands and MCP tools with one click, trust recurring ones with
  auto-approve patterns, stop a single runaway command without ending the turn. Background tasks such as
  a log capture keep running while you answer.
- **Continue on your phone.** Start Remote Control, scan the QR code, and continue the same chat from
  claude.ai or the Claude app. The panel updates live.
- **Your setup, unchanged.** Runs the official Claude Code CLI with your subscription or API key. Your
  CLAUDE.md, MCP servers, skills and permissions apply as usual, and plugins, skills and MCP servers can be
  managed right in the panel. The extension never touches your credentials.

### Compared to Claude Code in a terminal

| | Claude Code in a terminal | Code Astrogator |
|---|---|---|
| Answers | Plain terminal text | Rendered Markdown, tables, code blocks with copy and insert-into-editor |
| An edit needs approval | A yes/no prompt | A diff card, or inline in the editor with accept/reject per hunk |
| After the turn | Run `git diff` yourself | A list of every changed file, keep or revert each change |
| Undo | Edits made by commands and scripts are not covered | Rewind file by file, commands and scripts included |
| A command hangs | Interrupting it interrupts the turn | A stop button on the command, the turn goes on |
| Where you look | A terminal next to your code | Your code: open files from any card, edits marked in the editor |

## Screenshots

### Review edits inline in the editor

Accept or reject each hunk where the code lives, with scrollbar marks and a jump-to-change toolbar.

<p align="center">
  <img src="https://raw.githubusercontent.com/finex7070/CodeAstrogator/main/Screenshots/inline-edit-review.png" alt="Inline edit review shown directly in the Visual Studio code editor" width="760" />
</p>

### Approve with a diff, or review everything at the end of the turn

<p align="center">
  <img src="https://raw.githubusercontent.com/finex7070/CodeAstrogator/main/Screenshots/permission-diff.png" alt="Permission card with an inline diff and Approve/Reject buttons" width="370" />
  <img src="https://raw.githubusercontent.com/finex7070/CodeAstrogator/main/Screenshots/turn-review.png" alt="List of changed files to review at the end of the turn" width="370" />
</p>

### Rewind and keep an eye on the context

Every prompt is a checkpoint: pick which files to roll back. The context meter shows how full the context
window is and what fills it, with a Compact button.

<p align="center">
  <img src="https://raw.githubusercontent.com/finex7070/CodeAstrogator/main/Screenshots/rewind.png" alt="Rewind dialog with the files changed since this message" width="370" />
  <img src="https://raw.githubusercontent.com/finex7070/CodeAstrogator/main/Screenshots/context-popover.png" alt="Context breakdown popover with categories and a Compact button" width="370" />
</p>

### Watch Claude work, and keep going while it runs

Commands stream their output live into the card (■ stops just that command). Long-running work like a log
capture keeps running in the background while you answer; tasks, background tasks and subagents are listed
above the input, and the footer shows duration, tokens and the cost of the turn. The Code Astrogator flies along: he takes
off with your prompt, looks puzzled when Claude needs an answer, and lands when the turn is done.

<p align="center">
  <img src="https://raw.githubusercontent.com/finex7070/CodeAstrogator/main/Screenshots/streaming-turn.png" alt="PowerShell card with live console output and a stop button" width="370" />
  <img src="https://raw.githubusercontent.com/finex7070/CodeAstrogator/main/Screenshots/background-tasks.png" alt="Finished turn with the task list, a background task and a background agent above the input, the rocket has landed" width="370" />
</p>

### Answer questions with a click

Claude's questions are clickable cards. Several at once are paged, with a ✓ on every answered tab.

<p align="center">
  <img src="https://raw.githubusercontent.com/finex7070/CodeAstrogator/main/Screenshots/interactive-question.png" alt="Paged question card with tabs and multi-select options" width="370" />
</p>

### Your chats stay at hand

The latest chats sit in the header, older ones move to the history and later to the archive. Drag them where you want
them; both lists can be searched, also by what was written.

<p align="center">
  <img src="https://raw.githubusercontent.com/finex7070/CodeAstrogator/main/Screenshots/chat-history.png" alt="Chat history with a search box, opened from the header" width="370" />
  <img src="https://raw.githubusercontent.com/finex7070/CodeAstrogator/main/Screenshots/chat-archive.png" alt="Chat archive with older chats and its own search box" width="370" />
</p>

### Remote Control

Scan the code with your phone (or open the link at claude.ai/code) and continue the chat there. What
happens remotely shows up live in the panel. Up to three chats can have their own remote session at the same time.

<p align="center">
  <img src="https://raw.githubusercontent.com/finex7070/CodeAstrogator/main/Screenshots/remote-control.png" alt="Remote Control bar with QR code and link above the live conversation" width="370" />
</p>

### Plugins, skills and MCP servers

Gear → **Plugins, skills & MCP…**: install and switch plugins (and see the context each one costs), decide what
each skill may do, and add, check or reject MCP servers, all through the official CLI.

<p align="center">
  <img src="https://raw.githubusercontent.com/finex7070/CodeAstrogator/main/Screenshots/plugins-panel.png" alt="Plugins tab with an installed plugin's skills, context cost and Update/Remove buttons" width="370" />
  <img src="https://raw.githubusercontent.com/finex7070/CodeAstrogator/main/Screenshots/mcp-servers.png" alt="MCP servers tab with connection status, Approve/Reject buttons and a failed server's reason" width="370" />
</p>

### Model, effort and permission mode

<p align="center">
  <img src="https://raw.githubusercontent.com/finex7070/CodeAstrogator/main/Screenshots/model-mode-popover.png" alt="Model and mode popover with the Claude 5 models, effort and Ask before edits" width="370" />
  <img src="https://raw.githubusercontent.com/finex7070/CodeAstrogator/main/Screenshots/permission-modes.png" alt="Auto-accept edits with the Auto-accept commands and Review all edits at end of turn toggles" width="370" />
</p>

### Attach context and tune the look

<p align="center">
  <img src="https://raw.githubusercontent.com/finex7070/CodeAstrogator/main/Screenshots/attach-menu.png" alt="Attachment menu: Add file, Add context, Browse the web" width="370" />
  <img src="https://raw.githubusercontent.com/finex7070/CodeAstrogator/main/Screenshots/appearance-popover.png" alt="Appearance popover with theme, verbosity and accent color" width="370" />
</p>

## All features

**Chat & tools**
- **Streaming chat** with Markdown (headings, nested lists, tables), code blocks with copy / insert-into-editor,
  "Copy as Markdown", and extended-thinking cards. Files Claude names, like `OrderService.cs:42`, open in the editor at
  that line.
- **Your latest chats in the header**: up to 10, each its own Claude session. One works on a task while you write or
  review in another; markers show who is working, waiting for you or done. Each chat has its own model and permission
  mode. Sort them by drag & drop; they come back after a restart.
- **History and archive**: older chats move to the history and, after a week without activity, to the archive. Both
  can be searched, also by what was written. The archive is shared with `claude --resume`.
- **Files and images in the chat**: Claude can show you a build output, a report or a folder as a card with an
  **Open** button, and screenshots, charts or textures embedded in the chat (click to zoom).
- **Tool cards** for Read / Grep / Bash / PowerShell / Edit / Write / MCP tools, with an open-in-VS button
  and success/error tinting. Subagents show their report and an "Agent finished · time · tokens" line.
- **Live console**: Bash and PowerShell commands stream their output into the card while they run,
  progress bars included. A **■ stop button** ends just that command; **Stop** ends the turn and every
  command it started.
- **Background tasks don't block you**: when Claude starts a log capture or a dev server in the
  background, the turn is done as soon as Claude has answered. A bar above the input lists what still
  runs (with a stop button each); your next message goes to the same session, so the task keeps running.
- **Prompt suggestions**: after a turn Claude Code predicts your likely next prompt; press **Tab** to take
  it over.
- **Interactive questions**: Claude's questions appear as cards with clickable options and a free-text
  "Other"; several questions are paged one at a time.

**Approvals & review**
- **Permission cards**: approve or reject file edits and commands inline, with a syntax-highlighted diff.
  An "Always" button and an **auto-approve pattern list** let trusted commands / MCP tools run silently. Reject with a
  reason to tell Claude what to do instead, or answer without the mouse: **Ctrl+.** jumps to the open approval.
- **Inline edit review in the editor (opt-in)**: review proposed edits *directly in the code editor*: red
  for deletions, green phantom lines for additions, **Accept / Reject per hunk**, scrollbar marks and a
  jump-to-change toolbar.
- **Review all edits at end of turn (opt-in)**: in Auto-accept mode Claude works without interruptions;
  afterwards the changed files are listed for review (Keep / Revert per change, or Keep all / Discard all).
  You can keep prompting meanwhile; further changes join the same list.
- **Permission modes**: Ask / Auto-accept edits (optionally auto-accept commands too) / Plan / Bypass.

**Safety net**
- **Checkpoints**: a snapshot before every prompt; hover any message to **rewind** code, conversation or
  both, file by file. Changes made by bash commands and scripts are covered too; your own git repository is
  never touched. Large binaries and media are left out, so checkpoints stay small even in game projects. A rewind can
  be undone until the next prompt.

**Remote Control**
- Continue the current chat **from your phone or claude.ai/code**: a QR code and link appear at the top of
  the panel, the conversation below updates live, and "End remote session" brings it back. No console
  window: you can keep prompting from the panel meanwhile. Claude Code runs the session in the background, so it keeps running even if you close Visual
  Studio, and the chat picks up everything on the next start.
- Works in **up to three chats at once**, each with its own code.

**Context & usage**
- **Context meter** with a breakdown like the Context panel in the Claude app (messages, tools, MCP,
  memory files, skills, …), a **Compact** button and the autocompact window (how full it may get before Claude compacts).
- **Usage meters**: session and weekly limits with reset times and a plan badge.
- **Turn footer**: duration, tokens and the cost of that turn.

**Plugins, skills & MCP servers**
- **One panel for what Claude Code loads** (gear → *Plugins, skills & MCP…*): **plugins** from your marketplaces
  (install for you, the project or only this computer; switch on/off, update, remove; see what each brings and the
  tokens it adds to every session), **skills** (on, name only, only via `/`, or off; create and delete your own),
  **MCP servers** (live status with the failure reason; add local or remote servers; approve or reject a project's
  servers) and **marketplaces**. API keys and other secret values are never shown. Everything runs through the
  official CLI and applies from the next prompt.

**Everything else**
- **Model · Mode popover**: model (newest of each family first, older ones under "More models"),
  effort (Low … Max), ultracode and permission mode; your choices persist. New Claude models appear without
  an extension update.
- **Find in chat**: Ctrl+F searches the open chat; Enter and Shift+Enter jump between the matches
- **Context attachments**: `@`-mention search over the whole workspace, drag-and-drop from Explorer, clipboard image/file
  paste (a screenshot alone is a valid prompt; several attachments sit side by side), web browsing, the
  active editor file with the selected lines, and editor right-click → "Add file / selection to prompt".
- **Sign in and out in the panel**: open the sign-in page or scan the QR code, no terminal needed. When a login has
  expired, the panel offers to sign in again.
- **Toolbar button and Alt+C** open the chat and put the cursor into the prompt field.
- **Session history** per workspace; conversations resume across VS restarts.
- **Windows notifications** when a turn finishes or Claude needs you (an approval, a question, a plan) while
  Visual Studio is in the background; a click brings that Visual Studio window and its chat back.
- **Queue the next prompt** while Claude still works: it is sent as soon as the turn ends (✕ or Esc takes it
  back into the input).
- **Theming**: Dark / Light / Auto (follows VS), an accent color, syntax themes for code (Visual Studio, GitHub, Monokai, Solarized), the color of your own messages and how strongly messages are tinted, color-blind friendly diffs (blue/orange), three verbosity levels, and the font and size for the UI and for code separately (Cascadia Code, Roboto, Arial, Times New Roman, or your own font files).
- **Automatic updates** (opt-in) from the GitHub releases, plus announcement banners.

## Requirements

- **Visual Studio 2026** or **Visual Studio 2022 (17.14 or later)**, Community, Professional or Enterprise.
  Developed and tested on Visual Studio 2026.
- The **[Claude Code CLI](https://docs.claude.com/en/docs/claude-code)** installed and on your `PATH`
  (or point to it in settings) and signed in:
  - **Subscription:** **Sign in** in the panel, or run `claude /login` in a terminal.
  - **API key:** sign in with your Anthropic API key.
- A recent CLI is recommended. A few features need a newer one and simply stay off with an older CLI:
  prompt suggestions (2.1.28x+) and Remote Control without a console window (2.1.29x+; older versions open
  a console instead).

## Installation

1. In Visual Studio, open **Extensions → Manage Extensions**, search for **Code Astrogator**, and
   click **Install** (or install this page's download and double-click the `.vsix`).
2. **Restart Visual Studio** to complete the installation.
3. Show the panel via **View → Other Windows → Code Astrogator**.

### Also without Visual Studio

Code Astrogator is also available as a **standalone Windows app**: the same chat in its own window, for any project
folder. Get the installer or the portable version from the
[latest release](https://github.com/finex7070/CodeAstrogator/releases/latest). Inline review in the code editor is only
part of the extension. You can use both side by side: they share your chats and settings.

## Getting started

1. If the Claude Code CLI is not signed in yet, the panel shows a **Sign in** button (see
   **Requirements**).
2. Type a prompt and press **Enter** (**Shift+Enter** for a new line). Attachments alone, e.g. a pasted
   screenshot, can be sent too.
3. When Claude wants to edit a file or run a command, an approval card appears: **Approve** or
   **Reject** (or switch to Auto-accept in **Model · Mode**).
4. Want to review edits in the editor instead? Turn on **inline edit review** or **Review all edits at
   end of turn** in the settings.
5. Use the toolbar to attach files (`+`), run slash commands (`/`), or change model and permission mode
   (**Model · Mode**). The broadcast icon on the active chat in the header (hover over it) starts Remote Control, the clock opens the history, the box the archive.

The working directory of each turn is your open solution/folder, so Claude has your project context.

## Settings

Open settings via the **gear icon → "Advanced options…"**. Among others:

- The Claude CLI path (if it isn't on `PATH`), default model / effort, theme, and verbosity.
- Permission mode, the auto-approve pattern list, inline edit review and "Review all edits at end of turn".
- Checkpoints (on/off, what goes into a snapshot, retention) and when chats are archived and deleted.
- Prompt suggestions, prompt timeout, restore-last-session, auto-add active file / selected lines.
- Announcements, update notifications and automatic updates, and keeping the model list up to date from
  the project's GitHub, each with a "Check now" button.

Quick appearance options (theme, verbosity, accent color) are also available directly in the gear popover.

## Release notes

See the [changelog](https://github.com/finex7070/CodeAstrogator/blob/main/CHANGELOG.md) for the version history.

## License

GNU Affero General Public License v3.0 (AGPLv3). This project is open-source.

- ✅ **Commercial use**: free to use in a paid development environment or for client projects.
- ✅ **Modification**: free to modify the code to suit your needs.
- 🔄 **Copyleft**: if you distribute a modified version, you must release your modifications under the
  same AGPLv3 license. Closed-source proprietary forks are not allowed.

See the [project repository](https://github.com/finex7070/CodeAstrogator) for full details.

---

The bundled Roboto font is licensed under the SIL Open Font License 1.1 (`WebUI/fonts/Roboto-OFL.txt`).

> "Claude" and "Claude Code" are products of Anthropic; this extension integrates the Claude Code CLI
> but is not affiliated with or endorsed by Anthropic.
