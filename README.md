<div align="center">

<img src="Resources/preview-200.png" alt="Code Astrogator" width="120" />

# Code Astrogator

**Claude Code with a real chat UI, code review and a safety net: in Visual Studio or as its own Windows app**

Approve edits and commands with one click, review Claude's changes right in the code editor, rewind any prompt,
and keep going from your phone. It runs the official Claude Code CLI with your subscription or API key.

[**Download**](https://github.com/finex7070/CodeAstrogator/releases) · [Changelog](CHANGELOG.md)

<br />

<img src="Screenshots/streaming-turn.png" alt="Code Astrogator running a build with live console output" width="400" />

</div>

## Contents

- [Extension or standalone app?](#extension-or-standalone-app)
- [Installation](#installation)
- [Getting started](#getting-started)
- [Screenshots](#screenshots)
- [Features](#features): [Chat](#chat) · [Approvals and review](#approvals-and-review) · [Checkpoints](#checkpoints) ·
  [Remote Control](#remote-control) · [Models, context and usage](#models-context-and-usage) ·
  [Plugins, skills and MCP](#plugins-skills-and-mcp) · [Look and settings](#look-and-settings)
- [License](#license)

## Extension or standalone app?

Both are the same chat. What differs is what surrounds it:

| | Visual Studio extension | Standalone app |
|---|---|---|
| Runs in | A tool window in Visual Studio | Its own window |
| Works on | The open solution or folder | Any project folder, one window per folder |
| Files from the chat open in | Visual Studio | Visual Studio Code, or an editor of your choice |
| Review edits in the code editor or at the end of the turn | ✓ | – (diff card in the chat) |
| Active file and selection as context, insert code into the editor | ✓ | – |

You can use both side by side. They share chats, archive, checkpoints and settings: open the same folder in the other one and go
on where you left off. Only one of them can work in a chat at a time.

## Installation

Both need the **[Claude Code CLI](https://docs.claude.com/en/docs/claude-code)** on your `PATH` (or set its path in the
settings). Use a recent version: with an old one, a few features such as prompt suggestions stay off.

### Visual Studio extension

For Visual Studio 2026 and 2022 (17.14 or later); developed and tested on 2026.

1. Download **`CodeAstrogator.vsix`** from the [releases](https://github.com/finex7070/CodeAstrogator/releases).
2. Close Visual Studio and double-click the file.
3. Open the chat with **Alt+C** or **View → Other Windows → Code Astrogator**.

### Standalone app

For Windows 10 and 11 (64-bit). No admin rights needed, .NET is included.

1. Download **`CodeAstrogator-Setup.exe`** from the [releases](https://github.com/finex7070/CodeAstrogator/releases) and run
   it, or unpack **`CodeAstrogator-Portable.zip`**.
2. The installer is not signed. If Windows warns about it, choose **More info → Run anyway**.
3. Start Code Astrogator and open a project folder.

**Updates:** both can install new releases by themselves when Visual Studio or the app closes. You are asked on the first
start and can change it in the settings.

## Getting started

1. Click **Sign in** if the chat asks for it (subscription or API key).
2. Type a prompt and press **Enter** (**Shift+Enter** for a new line). Add files with `+`, `@`, drag & drop or **Ctrl+V**.
3. When Claude wants to edit a file or run a command, a card appears: **Approve** or **Reject**.
4. Fewer questions? Switch to **Auto-accept edits** in the **Model · Mode** menu next to the send button.

Everything else is behind the gear: theme, plugins, and all settings under **Advanced options…**.

## Screenshots

**Review edits in the code editor** (Visual Studio): accept or reject each hunk.

<p align="center">
  <img src="Screenshots/inline-edit-review.png" alt="Inline edit review in the Visual Studio code editor" width="760" />
</p>

**Approve with a diff · Rewind file by file**

<p align="center">
  <img src="Screenshots/permission-diff.png" alt="Permission card with a diff and Approve/Reject buttons" width="370" />
  <img src="Screenshots/rewind.png" alt="Rewind dialog with the files changed since a message" width="370" />
</p>

<details>
<summary><b>More screenshots</b></summary>

**Review at the end of the turn · Background tasks**

<p align="center">
  <img src="Screenshots/turn-review.png" alt="List of changed files to review at the end of the turn" width="370" />
  <img src="Screenshots/background-tasks.png" alt="Task list, a background task and a background agent above the input" width="370" />
</p>

**Questions · Remote Control**

<p align="center">
  <img src="Screenshots/interactive-question.png" alt="Question card with several clickable options" width="370" />
  <img src="Screenshots/remote-control.png" alt="Remote Control with QR code and link above the live conversation" width="370" />
</p>

**History · Archive**

<p align="center">
  <img src="Screenshots/chat-history.png" alt="Chat history with a search box" width="370" />
  <img src="Screenshots/chat-archive.png" alt="Archive with older chats and its own search box" width="370" />
</p>

**Plugins · MCP servers**

<p align="center">
  <img src="Screenshots/plugins-panel.png" alt="Installed plugin with its skills and context cost" width="370" />
  <img src="Screenshots/mcp-servers.png" alt="MCP servers with their connection status" width="370" />
</p>

**Model and effort · Permission modes**

<p align="center">
  <img src="Screenshots/model-mode-popover.png" alt="Model, effort and permission mode menu" width="370" />
  <img src="Screenshots/permission-modes.png" alt="Auto-accept edits with its extra options" width="370" />
</p>

**Context · Appearance**

<p align="center">
  <img src="Screenshots/context-popover.png" alt="What fills the context window, with a Compact button" width="370" />
  <img src="Screenshots/appearance-popover.png" alt="Theme, accent color and verbosity" width="370" />
</p>

</details>

## Features

**(VS)** = only in the Visual Studio extension.

### Chat

- **Readable answers:** rendered Markdown, tables and code blocks. File names such as `OrderService.cs:42` are links.
- **Up to 10 chats at hand** in the header, each with its own model and mode. Older ones move to the history and the
  archive; both can be searched by content.
- **Live console:** commands stream their output into the chat. Stop a single command without ending the turn.
- **Background tasks** such as a dev server keep running while you go on chatting.
- **Queue the next prompt** while Claude works, or take over a suggested one with **Tab**.
- **Clickable questions** instead of typing answers, and images or files Claude wants to show you right in the chat.
- **Windows notifications** when a turn is done or Claude needs you.

### Approvals and review

- **Approval cards** with a diff. Reject with a reason to tell Claude what to do instead.
- **Auto-approve patterns** for commands and MCP tools you trust.
- **Four modes:** Ask, Auto-accept edits, Plan and Bypass.
- **Review in the code editor (VS):** changes in red and green, accept or reject each hunk.
- **Review at the end of the turn (VS):** Claude works without interruption, then you keep or revert each change.

### Checkpoints

- A snapshot before every prompt. **Rewind** code, conversation or both, file by file, and undo the rewind.
- Covers changes made by commands and scripts, too. Your own git repository is never touched (Git must be installed).

### Remote Control

- Scan a QR code and continue the chat on your phone or at claude.ai/code. The panel follows live.
- Works in up to three chats at once and keeps running when you close the window.

### Models, context and usage

- Choose model and effort per chat. New Claude models appear without an update.
- See what fills the context window, compact it, and set when Claude compacts by itself.
- Session and weekly limits in the status bar; duration, tokens and cost below each turn.

### Plugins, skills and MCP

- Install, switch and update plugins, skills, MCP servers and marketplaces in one panel, including what each plugin costs in
  context.
- Your CLAUDE.md, permissions and existing MCP servers apply as usual.

### Look and settings

- Dark, light or automatic theme, accent and message colors, syntax themes, your own fonts, color-blind friendly diffs.
- Three levels of detail for the conversation, from compact to everything expanded.

**Useful keys**

| Key | |
|---|---|
| **Ctrl+.** | Go to the open approval, then **A** approve, **R** reject, **W** reject with a reason |
| **Ctrl+Page Up / Down**, **Alt+1…9** | Switch chats |
| **Ctrl+F** | Find in the chat |
| **Alt+C** (VS) | Open the chat |
| **Ctrl+O**, **Ctrl+Shift+N** (app) | Change the workspace, open a new window |

## License

[GNU Affero General Public License v3.0](LICENSE). You may use Code Astrogator for commercial work and modify it. If you
distribute a modified version or make one available to others, it must be under the same license.

The bundled Roboto font is licensed under the SIL Open Font License 1.1 (`WebUI/fonts/Roboto-OFL.txt`).

"Claude" and "Claude Code" are products of Anthropic. Code Astrogator uses the Claude Code CLI but is not affiliated with or
endorsed by Anthropic, and it never touches your credentials.

---

Made with ❤️ by Jan Hüls "finex7070", [StickyStoneStudio GmbH](https://www.stickystonestudio.com)
