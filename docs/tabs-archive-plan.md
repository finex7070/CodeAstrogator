# Chat strip, history and archive — plan (released with 2.0.0)

> **Status 2026-12-22: built, not yet verified in real Visual Studio.** The current state is in `docs/NOTES.md` ("Chat strip, history
> and archive"); this document stays as the design rationale. It follows `multi-session-tabs-plan.md` (up to 3 tabs, 1.4.0).
> Deviations:
> - Every chat of the strip has its `ChatSession` from the start; what is lazy is the expensive part (its MCP listener and its
>   transcript on the page, `ChatSession.Show`). The DOM of long-unused chats is not dropped.
> - The page decides how many fit (`fitStrip`); the host only knows the order and the limit of 10. Unsent text is reported to the host
>   (`tab.draft`), so a chat with a draft is not pushed out.
> - "Restore last session" off: the strip comes back all the same, with a new chat in front.
> - Loading a chat replaces an unused "Untitled".
> - The messages are `chat.new`, `chat.move`, `chat.toHistory`, `chat.archive`, `session.load` (history **and** archive), `archive.listRequest`,
>   `archive.search`, `archive.delete`; host→web `archive.list`, `archive.matches`, `session.id`.

## Goal
The header shows the latest chats instead of up to three hand-made tabs. A chat is always in exactly one of three places:

| Place | What | How a chat gets there | How it leaves |
|---|---|---|---|
| **Strip** | the first chats of one ordered list, as many as fit, at most **10** | new chat, or loaded from history / archive → always **far left** | pushed out on the right, or dragged out |
| **History** | everything else that is not archived | pushed out of the strip, dropped on the button | click → strip (far left); archive button; automatically after N days |
| **Archive** | old chats (= archived for the CLI, too) | automatically (default **7 days** without activity), archive button, dropped on the button | click → strip (far left); **delete** button |

Header, left to right: `[chat][chat]…[chat] [history] [new chat]` … free space … `[archive] [gear]`.

## Behaviour
- **Order.** New and loaded chats go to the far left, the others move one to the right. Nothing else reorders by itself —
  not a click, not a prompt. Drag & drop moves a chat; the order is saved per workspace.
- **How many are visible.** As many as fit at a readable width (about 90 px; the active one more), at most 10. The list keeps its
  order when the panel gets narrower: what no longer fits shows up at the top of the history and comes back when there is
  room again.
- **What is never pushed out:** chats that work, wait for an answer, have background tasks, a pending edit review, a queued prompt or
  unsent text, or run Remote Control; and the active chat. The next one to the left goes instead. If more of these exist than
  fit, they shrink to icon + marker rather than disappear.
- **New chat** opens a new chat at the far left. If an empty one exists, that one is used (moved to the left) — no row of
  "Untitled". `/clear` still empties the current chat's place.
- **No ✕.** Drag to the history or archive button (both light up as drop targets), or right-click a chat: Rename, Remote
  Control, Move to history, Archive. The menu is needed for keyboard use and because not everybody finds drag & drop.
  Middle click = move to history. A chat that is busy (see above) asks first, like the ✕ does today; one running Remote Control is refused.
- **History panel:** search on top, rows with an archive button. Lists what the strip does not show. The search also finds chats in the strip
  (marked "open") and offers "Search the archive, too" when there is something.
- **Archive panel:** same layout, own search, rows with **Load** (click) and **Delete** (asks first).
- **Delete is final and complete:** our record, its checkpoints, and the CLI's transcript
  (`~/.claude/projects/<project>/<id>.jsonl` and the folder `<id>/`). The confirmation says that the chat is then gone for
  `claude --resume` in a terminal, too. The history no longer has a delete button: archive first, delete there.

## Findings that shape it (checked 2026-12-22)
- **An idle tab costs no CLI process**, only its loopback listener and its DOM. Ten are fine; ten *rendered transcripts* are not
  needed: load a transcript when the chat is first shown, drop the DOM of long-unused ones.
- **The history silently loses chats today:** `SessionHistoryStore.Save` keeps 50 per workspace and drops the rest. With the archive the
  cap must go, or old chats disappear before they are 7 days old.
- **Every save rewrites the whole workspace file** (measured: 7.8 MB for 47 chats). The archive must not make that worse → own storage.
- **The CLI has an archive (undocumented on the website, but public API of the official Agent SDK).** `archiveSession` / `unarchiveSession` /
  `deleteSession` in `@anthropic-ai/claude-agent-sdk` 0.3.355 (= CLI 2.1.355); `/resume` hides archived sessions and can show them. No CLI
  command or flag. Measured on made-up sessions in a temp `CLAUDE_CONFIG_DIR`: archiving writes one file beside the transcript,
  `projects/<project>/<id>/archived.json` = `{"archived":true,"at":"<ISO time>","by":"sdk"}`; un-archiving writes `false`; the transcript is not
  touched; a file written by hand without `by` is accepted; a later prompt un-archives by itself. `deleteSession` removes `<id>.jsonl` and
  the folder `<id>/`, nothing else. Not verified: whether the desktop app uses the same mark for its archive (it is not
  installed here; its docs say it only lists its own sessions).
- **The CLI deletes its transcripts itself** (`cleanupPeriodDays` in the settings files, default **30**, minimum 1, `0` is invalid, a large number
  = practically never; background sweep after a session starts; archived or not makes no documented difference).
- **Checkpoints expire after 30 days** anyway (own setting); rewind buttons of an old chat are greyed out as today.

## One lifetime for chats: the CLI's (user decision, 2026-12-22)
- **"Delete chats after"** in the advanced options shows and changes **`cleanupPeriodDays` in `~/.claude/settings.json`**, the way the autocompact window
  already works (`ClaudeSettingsFiles.Update`: atomic, other keys untouched, invalid JSON is refused; a project or managed setting that
  wins is shown instead). The label says that it applies to Claude Code in the terminal and to all projects. Choices: 7 · 14 · 30 · 60 · 90 ·
  180 · 365 days · never (= 3650). Our own `HistoryRetentionDays` goes away.
- **What the CLI no longer has, we delete, too** — record, checkpoints, place in the strip. So we never decide by age ourselves for a chat
  with a CLI session. Chats without one (no turn ever ran) go after the same number of days.
- **Only on evidence.** "Gone" means: the projects folder is there, no project folder has `<id>.jsonl` (sessions can be relocated), and either the
  chat is older than the period or its own project folder still holds other transcripts. Else (folder renamed, another
  `CLAUDE_CONFIG_DIR`, drive not ready) nothing is deleted. Never the chat on screen, or one that is pinned.
- **"Archive chats after" is always shorter.** The list only offers values below the delete period (default 7; "never" only while deleting is
  "never", too). Lowering the delete period lowers it along, visibly in the window. If `cleanupPeriodDays` is changed outside, the
  largest allowed value below it counts.
- **First start after the update:** users who never set `cleanupPeriodDays` have 30 days in the CLI but up to 90 in our history, so their chats
  older than 30 days go at once. Before that first deletion each history file is copied once (`.bak`, removed after 30 days), and a note says
  what happened and where the setting is.

## Remote Control: at most 3 at a time
With 10 chats the tab limit no longer implies one. Keep **3** (a constant, not a setting):
each remote session is a permanently running CLI process that also outlives Visual Studio and is polled every 3 s, and its chat is pinned
in the strip — in a narrow panel three already fill it. The fourth start is refused with a hint which chats have it. Sessions adopted
after a restart count, but are never ended because of the limit.

Turns running at the same time are not limited, but share the plan's quota and the workspace (existing hint stays).

## Build
**Archive mark.** The CLI's `archived.json` is the truth: archived in `/resume` = archived here and the other way round (re-read when a panel opens and on
start). Chats without a CLI session keep the mark in our own record. An older CLI ignores the file.

**Storage.** Our copy of an archived chat: one file per chat, `history\<key>.archive\<id>.json`, plus a small index (id, title, preview,
date) for the list. Moving = write there, then remove from the workspace file (in that order: a crash leaves a duplicate, never a
loss; the duplicate is resolved on load). Search reads the files off the UI thread. The workspace file gets the ordered strip list
(`openTabs` already is one).

**Host.** `ChatStrip` (Core, no VS types, tested): order, insert left, move, what is pushed out, what is pinned. `WebViewBridge` creates a
`ChatSession` when a chat is first shown or prompted, not for every entry. `ArchiveStore` (Services): move, list, search, delete.
Auto-archive on load, on a workspace switch and once a day while VS runs; only chats in the history, by last activity.

**Contract (new).** web→host `chat.move { id, before }`, `chat.toHistory { id }`, `chat.archive { id }`, `chat.new`,
`archive.list { query }`, `archive.load { id }`, `archive.delete { id }`; host→web `tabs.state` with order, title and pin state for
chats without a session, `archive.items { items }`. `tab.close` goes away.

**Settings.** "Archive chats after": 1 · 3 · **7** · 14 · 30 · 60 · 90 · 180 days · never; "Delete chats after": see above.

**Migration.** The present tabs become the start of the strip; the rest of the strip is filled with the latest chats. Chats older than the
limit move to the archive on the first start, with a one-time note where they went.

## Phases
1. `ArchiveStore` with the CLI's archive mark, no more 50-chat cap, move/load/delete incl. the CLI transcript, auto-archive, following the CLI's
   deletions, both settings — tests first (this is where data can get lost).
2. `ChatStrip` and lazy sessions; new chat / load at the far left; limit of 3 for Remote Control.
3. Header: fitting by width, history and new-chat button after the last chat, archive button, both panels, context menu.
4. Drag & drop: reorder, drop on history / archive.
5. Migration with backup and note, docs, screenshots.

Tests against copies of real history files, never the originals.

## To check
- Drag & drop inside WebView2 in a VS tool window: use pointer events, not HTML5 drag (the panel already handles file drops).
- Two VS windows on the same workspace: both archive → the archive folder needs the same file lock as the history.
- Deleting while the session runs somewhere (`claude agents --json`) → refuse.
- On CLI updates: `archived.json` and `deleteSession` still behave like this (compare with the SDK of that version).
