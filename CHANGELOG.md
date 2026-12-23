# Changelog

All notable changes to Code Astrogator are documented in this file.

---

## [2.0.3] – 2026-12-23

### Added
- **The same chats in Visual Studio and in the app.** Extension and app now share chats, archive, checkpoints and settings. Open the folder of your solution in the app and go on where you left off, or the other way round. With both open, each shows what the other has done after about two seconds.

### Changed
- **The app always starts with its start page**, where you choose a folder. "Change workspace…" in the gear menu (Ctrl+O) brings you back there; it replaces "Open folder…". Esc or "Back" returns to the chat.
- **One window works in a chat at a time.** While Claude is working in a chat, other windows show it with a note and cannot send. What you write there stays in the input.
- **Your existing chats and settings are taken over.** The app's chats move to the shared folder on its first start; the old folder stays as a backup for 30 days. If a setting differs, the one from Visual Studio counts. Please update both programs: an older version overwrites what the other one saves.

### Fixed
- Two Visual Studio windows with the same solution no longer overwrite each other's chats.

## [2.0.2] – 2026-12-23

### Added
- **Code Astrogator without Visual Studio.** The same chat is now also a Windows app of its own, with an installer and a portable version: start it and open a project folder. Files open in Visual Studio Code or in the editor you enter in the settings. The app keeps its own chats and settings, separate from the extension, and can update itself.
- **Cancel a question.** Questions from Claude have an ✕ at the top right. It closes the question without an answer and stops the turn, so you can write what you want instead.
- **Announcements per program.** An announcement can now be meant for the extension only, for the app only, or have a different text in each.

## [2.0.1] – 2026-12-23

### Added
- **Seasonal events.** On some days the Code Astrogator decorates his launch pad, dresses up, meets special guests in the sky and has matching lines: at Christmas time, New Year, Easter, Halloween and a few other days. The rest of the year everything looks as before. Prefer it plain? Switch it off in the Advanced options under "Appearance".

## [2.0.0] – 2026-12-22

### Added
- **Your latest chats are in the header.** Up to 10 chats, as many as fit, instead of three tabs you opened by hand. New chats and chats you open from the history go to the far left; what no longer fits moves to the history. Drag a chat to sort it, or drop it on the history or archive button. A right-click has the same as a menu.
- **An archive for old chats.** The box next to the gear opens it, with its own search. Chats without activity for 7 days move there by themselves (Advanced options), or you archive them with a button in the history. A click brings a chat back. The archive is shared with Claude Code: what you archive here is hidden in `claude --resume`, and the other way round.
- **Delete a chat completely.** The archive's delete button removes the chat, its checkpoints and Claude Code's own copy.
- **Answers are properly formatted.** Headings, nested lists, task lists, quotes and code inside lists are now displayed instead of showing up as raw text.
- **Files named in an answer are links.** Click `Core/Foo.cs:42` to open the file in the editor at that line. Only files that exist become links.
- **Reject with a reason.** The speech-bubble button next to "Reject" lets you tell Claude what to do instead.
- **Undo a rewind.** Until you send the next prompt, "Undo rewind" brings back the files and the conversation. If you have changed files since then, it asks before overwriting them.
- **Approved commands show what they are doing.** The approval card now shows live output, a stop button and the final output, which also stays in the chat history.
- **Keyboard shortcuts.** Ctrl+. jumps to an open approval or question, also in another chat. There, A approves, R rejects and W rejects with a reason. Ctrl+Page Up/Down and Alt+1…9 switch chats.
- **Search in the chat history.** The search box finds chats by title and by what was written in them.
- **Remote Control in up to three chats at once.** Each chat gets its own QR code, live view and prompts. The Remote Control button moved to the chat itself: hover over the active chat in the header to see it, next to the pencil. While Remote Control is on, it stays visible in the accent color. Claude Code versions before 2.1.29x stay limited to one tab.
- **Warning for risky auto-approve patterns.** Patterns such as `bash -c *`, `python *` or `*` let any code run without asking. The "Always" popover and the settings window now say so. "Always" no longer suggests such a pattern itself: for `python -c "…"` it offers exactly that command.

### Changed
- **Model, effort and permission mode belong to the chat.** Changing them no longer affects the other chats, and the chats in the header keep them after a restart. New chats and chats opened from the history or the archive start with your last choice.
- **`@` searches the whole workspace** instead of only the first 2,000 entries, with the best matches first. Unity's `Library`, `Temp` and `Logs` folders are skipped. The list stays up to date and handles folders and files with spaces in their names.
- **The rocket has a crew.** It now lives right above the input. While nothing runs it stands there with the Code Astrogator beside it. When you send a prompt he jumps in and takes off, and stars pass by while Claude works. If Claude needs an answer, he looks puzzled. Then they land again. What he says is in a speech bubble, and **Stop** is always in view on the right. You can switch the scene off in Advanced options.
- **Agents in the background are listed as agents.** They used to appear as "Background task running" next to commands. The agents list now shows them, marked "in background", and each one has a stop button that stops only that agent.
- **Approval diffs are easier to read.** Long unchanged parts are folded (click to show them), and different line endings no longer mark every line as changed.
- **Auto-approve is stricter with commands.** A pattern such as `npm test` or `npm *` could also approve something else hidden in the same line. Commands with substitutions (`$(…)`), parentheses, script blocks, output written to files or leading variables (`NODE_ENV=test npm …`) now always ask, even if a pattern matches the rest. For commands that can't be taken apart, "Always" remembers exactly that command.
- **Slash commands wait for their turn.** A slash command sent while Claude is working used to vanish; it is now queued and runs when Claude is done. `/clear`, `/help`, `/login` and `/logout` still run at once. While Remote Control is active, slash commands are locked and your text stays in the input.
- **Long chat titles are readable.** Chats use the full width of the header and are only shortened when they don't fit. The settings menu also uses the available height, so it scrolls only when it has to.
- **The status bar adapts to narrow panels** instead of cutting off the plan label.
- **Checkpoints cover more of your workspace.** Git repositories inside the solution folder are now included, and a `.gitignore` above the solution folder is respected.
- **Claude can no longer show files from other network servers.** Merely looking up such a path can send your Windows credentials there. The network share your project is on still works.
- **How long chats are kept is now Claude Code's own setting.** "Delete chats for good after" in Advanced options changes `cleanupPeriodDays`, which also applies to the terminal and to all your projects. Chats that Claude Code has deleted disappear here, too, because they could not be continued anyway. **If you never changed it, that is 30 days** — until now chats stayed here for up to 90. The old history is kept as a backup for 30 days.

### Fixed
- **No chat is dropped silently any more.** Only the latest 50 chats of a solution were saved.
- **Renaming a new chat is saved** also after its first answer.
- **Ctrl+F no longer traps you.** Clicking elsewhere while the search bar was open could leave the panel unusable until Visual Studio was restarted. The panel now has its own search bar: Enter and Shift+Enter jump between the matches, Esc closes it from anywhere.
- **Lines deleted at the end of a file can be reviewed.** If the file had no final line break, the buttons to keep or undo the deletion were missing. Undoing a change at the very end also keeps the line endings of the file.
- **Your prompts keep their line breaks** in the chat.
- **Claude reliably learns about a rewind.** The note for the next prompt could end up in another chat or get lost when Visual Studio was restarted.
- **"Discard all" and "Finish" keep your files intact.** Reverting Claude's edits could change a file's encoding, break umlauts, delete a file that had been empty before, or overwrite changes you made in the meantime. The original is now restored exactly, and a file that has changed since is shown for review again instead of being overwritten.
- **Stop works from the first moment.** Stopping while the checkpoint was still being created said "Turn stopped", but the prompt ran anyway.
- **Chat history survives a crash.** If Visual Studio was closed while the history was being saved, all chats of the solution could be lost. Files are now replaced safely, and a damaged one is kept as a copy.
- **"Ask before edits" no longer turns into "auto".** If Claude Code's options could not be read once, Claude could work without asking until Visual Studio was restarted.
- **Ending Remote Control only brings back its own chat.** Chats in other tabs could be overwritten with it.
- **"Always" no longer expires other open approval cards** when Claude asks for several things at once.
- **Rewind is more reliable.** Moved files and files whose upper/lower case changed are restored properly, a leftover lock or a damaged checkpoint index no longer blocks new checkpoints, and switching the scope in the dialog can no longer rewind the wrong list. Files that could not be rewound, or that were left in place, are listed with the reason.
- **Files that were too big for a checkpoint once are included again** as soon as they fit, or when you raise the size limit. They used to stay out for good, so a rewind did not restore them.
- **A rewind keeps your line endings.** In projects whose `.gitattributes` convert line endings (`* text=auto`), files could come back with different ones. In such projects the first checkpoint after this update takes longer once.
- **The sign-in dialog shows its QR code and "Copy link" again.** They were missing with current Claude Code versions.
- **Remote Control no longer freezes Visual Studio in long chats.** A prompt sent while it is starting goes to the remote session, or runs here if the start fails. If Remote Control can't start, the list of changed files to review is kept.
- **A withdrawn update is no longer installed,** even if it was already downloaded.
- **Claude Code installed through npm handles special characters.** A chat title with `&` or `%` could break the command.
- **Folders with umlauts in their path work fully.** Live command output and the import of Remote Control chats were missing there.
- **The plugins panel keeps its list and position while it reloads.** Plugins without details can be updated and removed, and Esc in a confirmation closes only that dialog.
- **Two Visual Studio windows no longer overwrite each other's settings.** Each window saves only what you changed in it, and lists such as the auto-approve patterns are merged. A pattern you remove also stops working in the other window, from its next prompt on.
- **Approved edits with dates in them no longer fail.** Dates were reformatted on the way back to Claude Code.
- **Unexpected output from Claude Code can no longer crash Visual Studio.**
- **The panel recovers when its browser process crashes,** including a running turn and open approval cards. Dropping a web link onto the panel no longer replaces the chat with that page.
- **Links with underscores work,** and names like `my_var_name` keep their underscores.
- **The chat keeps following the answer** when the prompt field grows or the window is resized.
- **"Open" no longer starts `.pyw` and `.pyz` scripts.**
- **Diffs of very large files are much faster.**

## [1.4.6] – 2026-12-18

### Added
- **Claude Opus 5.6 and Claude Sonnet 5.6 in the model picker.** They are now the top Opus and Sonnet entries; Opus 5.5 and Sonnet 5.5 move to "More models".

### Fixed
- **No more blinking cursor after stopping a turn.** When you stopped Claude while it was writing an answer, the message could keep its blinking cursor and show its raw formatting. It is now finished properly as soon as the turn has stopped.

## [1.4.5] – 2026-12-17

### Added
- **Claude can show you files, folders and images right in the chat.** When Claude wants to point you to something — a build output, a report, a log folder — it shows it as a card with an **Open** button: a file opens in its default program, a folder in Windows Explorer, and **Show in Explorer** selects a file there. Images (screenshots, charts, generated textures …) appear embedded in the chat; click one to view it large and zoom in. Programs and scripts are never started from these buttons — they are shown in Explorer or opened in Visual Studio instead.
- **Open Code Astrogator from the toolbar.** A button with the Astrogator logo at the end of Visual Studio's standard toolbar opens the chat window with one click.
- **Keyboard shortcut Alt+C** opens Code Astrogator, or brings it to the front if it is already open. The toolbar button, the shortcut and View → Other Windows → Code Astrogator now also put the cursor straight into the prompt field, so you can start typing right away. You can change the shortcut under Tools → Options → Environment → Keyboard (command `View.CodeAstrogator`).
- **Set the autocompact window from the context breakdown.** Click the Context meter: the new "Autocompact window" setting decides how full the context may get before Claude Code compacts the conversation — "Auto" (the default for the model) or 100k to 1M tokens. It is saved in your Claude Code settings (`~/.claude/settings.json`), so it applies in the terminal as well, from the next turn on. If an environment variable or the solution's own Claude settings override it, the breakdown says so.

### Changed
- **Clearer command cards.** A PowerShell or Bash card now shows what the command is for ("Show the branch and the changed files") instead of the raw command, plus its timeout on the right. Expanded, it shows the whole command and everything it printed — short output included, which used to be missing. Approval cards for commands show the same: what it is for, the command and its timeout.
- **Other tool cards read better too.** Grep, Glob, Read, web fetches, agents and most MCP tools list their settings as plain rows instead of JSON; Grep shows its file filter and "ignore case" as small badges, and web fetches, searches and skills get a meaningful title.
- **Reopened chats keep tool output and failures.** A chat opened from the history shows what each command printed and marks failed tools with a cross.

### Fixed
- **An approved edit no longer stays on "Approved" with a spinning wheel after it was written.** With "Review all edits at end of turn" on, the card of an edit could miss its result when Visual Studio was busy and keep spinning after the turn had finished. It now turns into "Applied" (or "Failed") reliably, and a finished turn never leaves a spinner behind on an approval card.

## [1.4.0] – 2026-11-18

### Added
- **Up to three chats side by side, as tabs.** The chat title in the header is now a tab strip: click **+** to start another chat next to the current one, click a tab to switch. Each tab is its own Claude session, so one can work on a task while you write or review in another.
  - Each tab shows what is going on in it: a spinner while Claude works, orange when it needs you (an approval, a question or a plan), green when it finished while you were in another tab, red after an error.
  - Everything that belongs to a conversation stays with its tab: the transcript, what you typed but did not send yet, a queued prompt, the task list, background tasks, the changed-files review and plan mode. Model, effort and permission mode stay the same for all tabs.
  - Rename a chat with the pencil on its tab or by double-clicking the title. **✕** closes a tab and asks first if Claude is still working there; the chat stays in the history.
  - The open tabs come back after a restart of Visual Studio, with the same tab selected (when "Restore last session" is on).
  - Clicking a Windows notification opens the tab it is about.
- **Sign in and out of Claude right in the panel — no terminal needed.**
  - **Sign in** opens a small dialog: **Open sign-in page** takes you to the sign-in page in your browser; confirm there and the dialog closes by itself. To sign in on another device, scan the QR code (or copy the link) and paste the code the page shows. A Console account (API billing) works too.
  - The gear menu shows which account you are signed in with (email, organization, plan) and has **Sign out**. `/login` and `/logout` do the same.
  - **When your login runs out,** the turn that failed shows a "Sign in again" card and the sign-in dialog opens right away — after signing in, just send your prompt once more.
- **Keep writing in Visual Studio while Remote Control runs.** Your prompts go straight into the remote session, so you can continue the same conversation from the panel, your phone or claude.ai/code. If Claude is still working there, your prompt waits and goes out as soon as it is done (Esc takes it back). If the remote session is waiting for an approval or an answer, the panel tells you to answer it in the Claude app first.

- **See when a message was written.** Hover over a message in the chat to see its date and time — or turn on "Always show date and time on messages" in the settings window to see it on every message.

### Changed
- **A chat is open in only one tab.** Picking a chat in the history that is already open in another tab switches to that tab; the history marks those chats as "open".
- **Tabs share the workspace.** When a second tab starts working while another one runs, a short hint says that both can change the same files. The rewind dialog warns that rewinding files can also undo changes from another tab, and a file that is already waiting for review in one tab is not reviewed a second time in another.
- **Remote Control runs in one tab at a time;** the other tabs stay usable meanwhile.
- **Turn on Remote Control while Claude is still working.** It starts by itself as soon as the current turn is done; until then a banner says so and lets you cancel. Changed files still waiting for your review no longer stop it — they are kept as they are, like "Keep all".
- **The remote conversation shows up in the panel right away** — within a moment of each new message instead of every few seconds, and without redrawing the whole chat, so it no longer flickers or jumps back to the bottom while you scroll.
- **Opening another solution or folder** waits until no tab is working; then the new workspace's chats and tabs come back.

### Fixed
- **Remote Control no longer ends after every reply.** With newer Claude Code versions the remote session was closed and its conversation loaded back ("Remote session imported") after each turn. It now keeps running until you end it.
- **The live conversation shows up in the panel again during Remote Control.** When it was started right after a turn, newer Claude Code versions continued the chat as a copy the panel did not follow, so nothing appeared until the session ended ("2 sessions imported"). It now continues the same chat, and the panel follows it live.
- **Claude can edit your files again during Remote Control.** Newer Claude Code versions keep background sessions out of your project folder unless they move into a separate git worktree, so a remote session could not change files. The remote session now gets permission to work in your project — only for that session, no settings file is changed.
- **Your prompts are no longer missing after a remote session.** Prompts you had written in the panel disappeared from the chat once the remote session's conversation was loaded back (for example the first prompt of the chat). They now show up again, with their attached files.
- **A queued prompt is now always sent when Claude finishes.** Sometimes it showed up in the chat but never reached Claude, and nothing happened. It now goes out as soon as Claude Code is ready for it.

## [1.3.1] – 2026-11-12

### Fixed
- **Approving a write to a very large file no longer fails.** When Claude wrote or edited a big file (around 1,500 lines), the approval came back to Claude Code as "Permission prompt tool returned an invalid result", so the write failed and Claude retried or split the file. The approval now stays small enough for Claude Code to accept, however large the file is. This also covers accepting only some changes to a big file in the editor review (up to about 500,000 characters).

## [1.3.0] – 2026-11-10

### Added
- **Manage plugins, skills and MCP servers without a terminal.** The gear menu has a new entry, **Plugins, skills & MCP…**, that opens a panel with five tabs:
  - **Installed** lists your plugins with where they are switched on (for you, for this project, or only on this computer). Switch each one on or off, update it or remove it. Click one to see what it brings along (skills, agents, hooks, MCP servers) and how many tokens it adds to every session.
  - **Discover** shows everything the marketplaces you have added offer, with a search box and the number of installs. Install a plugin for yourself, for the project or only on this computer. If a marketplace wants to run a command during the install, you see that command first and decide.
  - **Skills** shows your own skills, the project's, those from plugins and the built-in ones. Set each one to on, name only, only via the `/` menu, or off, switch all built-in skills off at once, create a new skill (it opens in the editor) or delete one of your own. You also see which skills your last prompt actually loaded.
  - **MCP servers** checks every server and shows whether it is connected, failed (with the reason), waiting for approval or needs a sign-in. Add a local server (a command) or a remote one (a URL), remove servers, and approve or reject the servers a project brings along. Secret values such as API keys are never shown, only their names.
  - **Marketplaces** lists the marketplaces you have added; add, update and remove them.

  Changes apply from your next prompt. Everything runs through the official Claude CLI, and the panel warns you before something affects the whole team (project scope) or runs code from a marketplace.
- **See what's new after an update.** The first time the panel opens on a new version, a window shows the changelog of every version since the one you used before, like this entry. It comes from the extension itself, so it works offline. A fresh install skips it.

### Changed
- **Claude Fable 5.2 in the model picker.** It becomes the Fable entry as soon as your Claude Code CLI supports it (update the CLI if it doesn't show yet); Fable 5.1 moves to "More models".

## [1.2.1] – 2026-11-04

### Fixed
- **The Stop button stays put.** It sat right after the "working" line and moved with every step of the animated dots and every new one-liner. It now has a fixed place at the right end of that line.

## [1.2.0] – 2026-11-04

### Added
- **Windows notifications when Claude is done or needs you.** A Windows notification now appears when a turn finishes (with the start of Claude's answer, or the error if it failed) and whenever Claude is waiting for you: a permission prompt (with the command or file), a question, or a plan to approve. By default this only happens while Visual Studio is in the background, so you can switch to something else during a long turn without missing the moment you're needed. Each notification names the project and the chat, so with several Visual Studio windows open you know which one needs you, and clicking it brings that Visual Studio and its chat to the front. Once you answer a prompt, its notification disappears from the Action Center as well. Stopping a turn yourself doesn't notify you, and neither do prompts that are approved automatically. You can turn the notifications off, or have them appear even while Visual Studio is active, in **Advanced options → Behavior**.
- **Write your next prompt while Claude is still working.** Press Enter or the send button during a turn and the prompt is queued: it is sent by itself as soon as the turn is done. While it waits, the input is locked and the send button turns into an **✕**. Click it or press Esc to take the prompt back and keep editing. If you stop the turn or it ends with an error, the queued prompt is not sent and stays in the input.

### Changed
- **The stop button moved next to the "working" line.** While a turn runs, **Stop** sits right after the rocket's one-liner at the bottom of the conversation, so the send button stays free for queuing the next prompt. The line now stays while Claude waits for your approval or answer ("Waiting for your answer"), so you can stop the turn there too. Before, there was no way to do that.

## [1.1.0] – 2026-10-29

### Added
- **Choose your fonts and font sizes.** **Advanced options** has a new **Fonts** section with two rows: **UI** (the whole panel: conversation, prompt box, menus, buttons and status bar) and **Code** (code blocks, inline code, diffs and command output). Each gets its own font and a size factor from 0.7× to 1.5× that scales every text in that area by the same amount. Besides **Default** (the familiar look) you can pick Cascadia Code, Roboto (included with the extension), Arial and Times New Roman. Thanks for the suggestion in the first Marketplace review!
- **Syntax themes for code.** Below the accent color in the gear menu you can now pick the colors of code blocks: Default (based on your accent color, as before), Visual Studio, GitHub, Monokai or Solarized. Each comes in a dark and a light variant that follows the panel theme.
- **More color settings** in **Advanced options → Appearance**: the color of your own messages (a preset or any hex color), how strongly messages are tinted (off, subtle, normal, strong), and **color-blind friendly diffs** — blue for added and orange for removed lines instead of green and red, in the panel and in the inline review in the editor.
- **Use your own fonts.** In the same **Fonts** section you can add `.ttf`, `.otf`, `.woff` or `.woff2` files (and remove them again); they then show up in both font lists. Added fonts are copied into the extension's own folder, so they keep working even if you move or delete the original file.

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- **Advanced options apply right away.** There is no Save button any more: every change takes effect as you make it, so you can try fonts, sizes and colors and watch the chat change while the window is open. Text fields (like the Claude path or the prompt timeout) apply when you press Enter or leave the field. **Done** (or the window's X) keeps the changes, **Cancel** (or Esc) puts everything back the way it was when you opened the window. Shortened retention times only start deleting old chats, images and checkpoints once you close the window, and a removed font is only deleted then, too.
- **Advanced options fit on the screen.** The window now has three columns instead of two, so it no longer needs scrolling on a normal screen. **Theme** and **transcript verbosity** are only in the gear menu now. They used to be in both places.
- **Compact verbosity shows only what needs you.** In Compact mode the conversation now hides every tool card that doesn't need your input: finished commands that ran without asking (Auto-accept commands, auto-approve patterns), file reads and searches, edits that were accepted automatically, subagents and the todo card (the Tasks bar still shows the list). What stays: every approval you were asked for (edits in Ask mode, commands), Claude's questions, and a command while it is running, so you can still watch or stop it.

### Fixed
- **Your chats no longer end up in the wrong workspace after a restart.** When Visual Studio reopened a solution, the chat panel was often ready before the solution had finished loading — and then stayed on the chats that belong to no workspace. Your next prompts quietly continued an old, unrelated chat there (and after the next restart the conversation seemed to be gone). The panel now follows the solution or folder you open or close: it switches to that workspace's chats and restores its last one. If a turn or a remote session is running at that moment, it switches right after.
- **One footer per turn, even while background tasks run.** When a background task (say, a log Claude is watching) reports something, Claude answers it with a short turn of its own — and each of those got its own "time · tokens · cost" line, so the footer appeared after nearly every message. These reactions now fold into the footer of the turn before: it moves below the newest message and adds up their time, tokens and cost (the tooltip says how many follow-ups it includes). A message you send starts a new footer.

## [1.0.2] – 2026-10-29

### Fixed
- **Checkpoints take a fraction of the disk space in projects that use Git LFS.** Snapshots ran the project's Git LFS filter, so every LFS-tracked file — textures, audio, models, in Unity projects also scenes and prefabs — was stored as an uncompressed full copy that was never cleaned up, and the "Skip files larger than" limit never applied to them because it only saw the tiny LFS pointer. One Unity workspace had over 12 GB of checkpoint data this way. Snapshots now store such files like any other file (compressed, size limit applies), leftover LFS copies of deleted checkpoints are removed on the next Visual Studio start, and the rest disappears as older checkpoints expire (or right away with "Delete all checkpoints now"). Rewinding to an older checkpoint keeps working.
- **The first checkpoint of a large project no longer fails.** In a big workspace (tens of thousands of files) the very first snapshot — or the first one after "Delete all checkpoints now" — could run into a time limit, so that turn got no rewind point and the next one had to start over. It now gets the time it needs; hovering "Creating checkpoint…" in the status bar explains that it's a one-time step. Every later checkpoint is quick, and the check for newly excluded files no longer runs on every snapshot.
- **Rewind no longer touches files a checkpoint didn't cover.** If the extension list or size limit changed after a checkpoint was taken, a rewind could write back files that are now excluded, or delete files that had only been left out of the checkpoint. Both are now left alone, as the settings promise.

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- **New store name and description.** The extension is now listed as **"Code Astrogator - Claude Code for Visual Studio"**, with a description and README that lead with what sets it apart: a real chat UI instead of a terminal, reviewing Claude's edits inline in the editor, checkpoints and Remote Control. Visual Studio 2022 (17.14 or later) is now named as supported next to 2026. Inside Visual Studio it is still plain "Code Astrogator".
- **Images, audio, video, 3D models, fonts and native libraries are left out of checkpoints by default** (`.png`, `.tga`, `.psd`, `.exr`, `.hdr`, `.wav`, `.mp3`, `.mp4`, `.fbx`, `.blend`, `.ttf`, `.a`, …). A rewind is meant for code and text — in game projects these assets were almost all of the checkpoint size. If you never edited the extension list, it is extended automatically; an edited list stays as it is.

## [1.0.1] – 2026-10-29

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- **Attachments sit side by side.** The files attached to a message are no longer listed one below the other: they line up next to each other wherever they fit, so a few phone screenshots appear as one row of previews. When there are so many that they would need more than two rows, they start collapsed — click any of them to open its preview.

### Fixed
- **Remote Control: nothing gets lost when the session ends while Visual Studio is closed.** If a remote session ended without Visual Studio watching — for example because the PC was shut down from the phone — the chat only showed the state from before Remote Control was started; everything done on the phone was missing (Claude itself still knew it). On the next start the extension now picks up such a session, loads its whole conversation into the chat ("Remote session imported — it ended while Visual Studio was closed") and cleans up the leftover entry. A remote session that is still running after a restart now also shows what happened on the phone in the meantime right away, and a renamed chat keeps its name when the remote conversation is imported.
- **No more pile of session files from the usage meters.** Checking the usage limits (once a minute) and the available models ran small Claude Code sessions, and each one left a file in `%USERPROFILE%\.claude\projects` — tens of thousands over time, and they cluttered Claude Code's own session list. These checks no longer save anything, and the files already left behind are removed when Visual Studio starts (only files that are nothing but such a check; your conversations are never touched).

## [1.0.0] – 2026-10-28

### Added
- **Stop button for a running command.** A Bash or PowerShell card that is still running now has a small ■ button in its header. It stops just that command — handy when Claude started something with a huge timeout that has obviously already failed. Claude is told the command failed and carries on with the turn; the card shows "stopped" and keeps the output it produced so far.
- **Background tasks no longer block the chat.** When Claude starts something in the background — a log capture, a dev server — and says "tell me when you're done", you can now answer right away instead of having to stop the turn first. The turn is finished as soon as Claude's answer is complete; a bar above the input lists the tasks that are still running, each with a stop button. Your next message goes to the same Claude Code process, so the tasks keep running and Claude can read their output. When a task finishes on its own, Claude's reaction to it appears like a normal turn. Sending a message at the very moment a task finishes is handled too: Claude answers both, nothing is lost. Starting a new chat, switching sessions or changing model, mode or effort ends the background tasks (a note says so).
- **Questions come one at a time.** When Claude asks several questions at once, the card no longer stacks them all: a row of tabs (one per question, ✓ once answered) and ‹ 1 / 3 › arrows let you step through them. The button reads "Next" until the last question, then "Submit"; Enter in the "Other…" field moves on to the next question.
- **Send a screenshot without typing anything.** A message no longer needs text — an attached file or screenshot on its own can be sent.
- **See how full the context is.** The status bar shows "Context 19%" next to the session and weekly meters (yellow from 75 %, red from 90 %). Click it for the breakdown, like the Context panel in the Claude app: used / maximum tokens, a bar, and one line per category (messages, system tools, MCP tools, system prompt, skills, memory files, custom agents, autocompact buffer, free space, plus the tool definitions that are only loaded when needed). Expandable lists show the MCP servers, memory files, custom agents and skills with their size. A "Compact" button runs `/compact` right from there (highlighted from 75 %, unavailable while a turn runs). The figures come from Claude Code itself after every turn, at no extra cost, and use the real context window of the model (e.g. 1M for Opus 5.5). They are kept with the conversation, so they are there again when you switch back to it.

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- **Remote Control without a console window, with a QR code and a live view.** With a current Claude Code CLI (2.1.29x or newer), "Remote Control" no longer opens a PowerShell window. Claude Code runs the session in the background itself, and the chat panel shows a bar at the top with a **QR code** to scan with your phone, the link (plus "Copy link") and whether Claude is working or waiting; click the bar to fold the code away. The conversation below stays visible and **updates live** as you work from the phone or claude.ai/code. "Open in terminal" opens the same session in a console if you want it there too — closing that window leaves the session running. "End remote session" stops it cleanly and brings the chat back to this window. The session also survives closing Visual Studio: if you are still working on it from your phone, the panel picks it up again the next time you open this chat. The same chat always gets the same remote link. With an older CLI, Remote Control works as before (console window).
- **Running work is listed above the input.** The task checklist moved from the top of the panel down to the input, joining the other live lists in a fixed order: tasks, then background tasks, then running subagents.
- **Keep prompting while edits wait for review.** With "Review all edits at end of turn", the list of changed files used to block the next prompt until everything was reviewed. Now you can just continue: the changes of the following turns are added to the same list, each file still compared against how it was before Claude first touched it. Decisions you already made in the editor are kept for files that did not change again. While a turn runs, the review buttons wait; starting a new chat is still blocked while files are listed.
- **The "Tab to use" hint sits right after the suggested prompt**, as a small chip, instead of far right next to the model button, in the same muted tone as the suggestion and the Tab key. "Shift+Enter for a new line" moved out of the input's placeholder into that spot.
- **Subagent results look clean.** The card of a subagent (Agent tool) now shows just its report instead of the frame Claude Code wraps around it for the model ("[Subagent hand-back] The text below is…", agent id, usage block), and an "Agent finished · time · tool uses · tokens" line follows it again — current Claude Code versions stopped sending the separate result that line used to come from.

### Fixed
- **Stop now really stops running commands.** Stopping a turn used to end only the Claude Code process itself: a command it was running (and anything that command had started) kept running in the background, and its card kept spinning on "waiting for output…" forever. Stop now ends the whole process tree, and every card still running when the turn ends is marked "stopped".
- **The cost in the turn footer is now the cost of that turn.** It used to show the running total of the whole conversation — Claude Code reports the session total there, even across restarts — so a 1½-minute prompt in a long session could read "$141.06". The footer now shows only what the turn itself cost; hover it for the session total. (For a conversation started before this update, the first turn leaves the cost out once.) The figure is at API list prices; with a Claude subscription it is not billed.

---

## [0.10.0] – 2026-10-08

### Added
- **Prompt suggestions.** After each turn, Claude Code predicts what you are likely to type next — "run the tests", "python calc.py", "commit this" — and it appears as grey text in the empty input box, with a small "Tab to use" hint next to it. Press **Tab** to take it over into the input, then edit it or send it with Enter; **Esc** dismisses it. It is never sent on its own. The suggestion arrives a few seconds after Claude has finished, and sometimes none comes at all — Claude Code only suggests something when the next step is obvious from the conversation. It costs one small extra request per turn (it mostly reuses the cached conversation); you can switch it off under Settings → Behavior → "Suggest the next prompt". It needs a recent Claude Code CLI — with an older one the option simply does nothing.

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- **Claude Haiku 5.5 joined the model list.** It is the new current Haiku and takes Haiku 4.5's place at the top of the picker; Haiku 4.5 stays selectable under "More models". As with every new model, it only shows up once your Claude Code CLI can run it — until then the picker keeps Haiku 4.5 on top and switches over by itself after you update the CLI.
- **A turn now counts as finished as soon as Claude's answer is complete.** Until now the chat waited for the Claude Code process to exit. With prompt suggestions the process stays alive a few seconds longer to work out the suggestion, and the chat would have shown "Working…" all that time. If Claude started a command in the background, the old behaviour stays: the turn only ends after Claude's follow-up to that command.
- **Attached images now always reach Claude.** Images used to be passed to Claude Code as file references, which it only reads up to 256 KB — anything bigger (almost every pasted screenshot) arrived as a bare file name, so Code Astrogator told Claude to open those files itself. Images in the usual formats (PNG, JPEG, GIF, WebP, BMP) up to 32 MB each and 36 MB per message are now sent along with your message directly, and Claude sees them right away, without an extra step. Tested with screenshots of every size, a 35 MB image, very wide images and five large images in one message. Only images beyond those limits or in other formats (such as TIFF) still use the old route.

---

## [0.9.0] – 2026-10-02

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- **The settings window is easier to scan.** Each group of settings now sits in its own framed box, and the two columns are better balanced: "Permissions" moved to the right above "Checkpoints", "History & storage" to the bottom of the left column.

### Added
- **Automatic updates.** Visual Studio's own extension updater tends to lag behind — in practice it only picks up a new version once you have opened the Extensions dialog. Code Astrogator now updates itself instead. "Install updates automatically" is on by default; the getting-started dialog appears once more so you can see the new option (it is ticked there) and switch it off if you prefer, and nothing is downloaded before you have answered it. You can change it any time in the settings. With it on, Code Astrogator looks for a new release on the project's GitHub every few hours, downloads it and checks that the package really is Code Astrogator in exactly that version. A banner tells you it is ready, and it installs by itself the next time you close Visual Studio — or right away with **Restart now**, which closes Visual Studio (asking about unsaved files as usual), installs the update and starts it again. While it installs, a small window shows the progress and then confirms that the new version is installed (or, if something went wrong, says so and that it will try again next time). After the update the chat confirms the new version. Only the Visual Studio you are using is updated, and it works no matter whether you installed from the Marketplace or from a downloaded file.
- **"Check now" buttons in the settings.** Each of the three options under "Announcements & updates" now has a button that runs the check right away instead of waiting for the next scheduled one, with the result shown right below it: whether there is a current announcement, whether a newer version is out ("Up to date — the latest release is 0.8.2" or "Version … is available — shown at the top of the chat"), and for the model list where it came from, how many models your Claude CLI can run and which ones it does not support yet. Clicking a button counts as permission for that one check, so it works even while the option itself is switched off. The chat window has to be open, because that is where the checks run. (The settings window now also opens a moment after the click on "Advanced options…" instead of from inside the chat window's own message handling — otherwise the chat window could not answer the announcement and update checks while the settings were open, and those two stayed on "Checking…".)

---

## [0.8.2] – 2026-09-23

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- **Claude Sonnet 5.5 joined the model list.** It is the new current Sonnet and takes Sonnet 5's place at the top of the picker; Sonnet 5 stays selectable under "More models". As with every new model, it only shows up once your Claude Code CLI can run it — until then the picker keeps Sonnet 5 on top and switches over by itself after you update the CLI.
- **The chat now uses the full width of the tool window.** In a wide window, messages and cards used to stop at a centred column about 900 px wide, well short of the input box below. They now run the full width, flush with the input box.

### Added
- **Watch shell commands live.** Open a PowerShell or Bash card while the command is still running and you now see its output as it happens — like a small console under the command, with a blinking cursor while it runs. It keeps scrolling along as long as you are at the bottom, leaves you alone if you scroll up to read, strips colour codes, and lets progress bars redraw their line the way a terminal does. When the command finishes, its output simply stays there. Until now nothing appeared before the command was done, and short outputs were not shown in the card at all. The console appears as soon as the command starts and says "waiting for output…" until the first line arrives — worth knowing because Claude often trims long output with `… | Select-Object -Last 8`, and that holds every line back until the command has finished, so such a console stays empty until the end. One more limit: a program that holds back its own output when it is not running in a real console window (for example a nested `powershell -File …`, or Python without `-u`) still shows it in chunks or only at the end.

### Fixed
- **The model picker no longer falls back to an outdated list after restarting Visual Studio.** Once the extension had checked which models your CLI supports, it only sent the model list to the chat window while it was checking — on every later start there was nothing left to check, so the list never arrived and the picker showed its small built-in fallback instead. That fallback does not know Opus 5.5, so Opus 5 sat at the top and an Opus 5.5 you had selected showed up as an extra entry with its raw ID ("claude-opus-5-5"), in the picker and on the button. The picker now always gets the full list, straight from the cache.

---

## [0.8.1] – 2026-09-23

### Fixed
- **A turn no longer shows as finished ("0s") the moment you send a prompt.** If Claude had started a command in the background during the previous turn, the Claude Code CLI now first reports on that command before it gets to your new prompt — and it closes that report with its own "turn finished" message. Code Astrogator took that message for the end of your turn: a "0s · $…" footer appeared immediately while Claude was still thinking, and everything that belongs at the end of a turn ran too early — including the changed-files review of "Review all edits at end of turn" and the usage refresh. That report is now recognised and skipped, so the footer and the end-of-turn steps wait for the real end of your turn. It happened with any model, not just Opus 5.5.

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- **Thinking cards now look like the other cards.** Once Claude's thinking turns into a card, it sits flush with the tool cards instead of being indented, and it is a neutral grey card with a grey border instead of a transparent box with a near-black edge.

---

## [0.8.0] – 2026-09-23

### Added
- **Claude Opus 5.5 appears in the model picker as soon as your Claude Code CLI can run it.** Anthropic released Opus 5.5 on 2026-09-22, but a CLI that predates the model refuses it outright — every turn would end in `unrecognized_model`. Rather than guess, Code Astrogator asks the installed CLI which models it actually resolves (once per CLI version, in the background, no console window): a model the CLI knows is offered, one it does not know is hidden and the next older model of that family takes its place. Update the CLI and the picker switches over on its own. The check costs nothing and talks to nobody — it is a local CLI command with no API request, no billed turn and no access to your login token.
- **The list of models is no longer baked into the extension.** It lives in `models.json`, which is fetched from the project repository the same way the announcement banner is (and is shipped inside the extension as the offline fallback) — so a newly released Claude model can reach installed setups without an update. Everything that is found is cached per machine under `%LocalAppData%\CodeAstrogator\models.json` together with what your CLI accepts; you can open that file and add models of your own, which the extension will check and then offer like the rest. Fetching it has **its own opt-in** — a third checkbox in the getting-started dialog and under "Announcements & updates" in the settings. Because that opt-in is new, the getting-started dialog appears once more after this update so you can answer it; with the box left off, the copy shipped with the extension is used and nothing leaves your machine. The check of what your CLI supports is local either way.
- **Older model generations moved into a "More models" submenu.** The picker now shows one entry per family — the newest Fable, Opus, Sonnet and Haiku your CLI can run — and keeps the rest behind a single row that opens a panel to the left on hover; the picker itself never changes size. The row has its own radio button, so you can see at a glance that your current model is one of the older ones, and the panel shows which one. Selectable models: Opus 5.5, Fable 5.1, Sonnet 5, Haiku 4.5, Opus 5, Fable 5, Opus 4.8, Opus 4.7, Opus 4.6 and Sonnet 4.6, minus whatever your CLI does not know.

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- **Fable 5.1 replaced Fable 5 at the top of the picker**, and Fable 5 moved into the submenu together with the older Opus and Sonnet generations — they stay selectable because they are cheaper and some workflows still run on them. An existing chat that was saved with a model no longer on the list keeps running on that model: it is shown as an extra, selected entry and the pill displays its plain model ID.
- **The extension is easier to find in the Marketplace.** It is now listed as **"Code Astrogator — Claude Code Chat"** and carries search tags (claude, claude code, anthropic, ai, chat, …) — searching for "claude" simply did not turn it up before. This only affects the store listing and the row in the Extensions manager; inside Visual Studio it is still plain "Code Astrogator" (View → Other Windows, the tool-window tab and the editor context menu are unchanged).

### Removed
- **The "Use a persistent CLI session" setting and the mode behind it are gone.** It kept one long-lived CLI process alive across turns instead of starting one per turn. In practice it made no noticeable difference, so all it added was a second way for every single turn to work — with its own interrupt handling, restart rules and process lifecycle to re-check after each CLI update. Every turn now runs the one path that was the default anyway; nothing about how you use the extension changes. An old saved value for the setting is simply ignored.

---

## [0.7.1] – 2026-09-10

### Fixed
- **"Review all edits at end of turn" produced no review at all with Opus 5.** For the feature to work, every file edit has to pass through Code Astrogator's permission hook — that is the only moment at which the file can be snapshotted *before* Claude writes to it, which is what the end-of-turn diff is built from. To get the edits there, Code Astrogator asked the CLI for its "ask before everything" mode by simply not specifying a mode at all. With the current Claude Code CLI that no longer means "ask": it means "auto", and in auto mode the model itself decides whether to ask. Measured in one project with identical settings and only the model swapped: Haiku asked for a one-line edit, Opus 5 applied the very same edit without asking at all. No snapshot was taken, so nothing could be reviewed — and because auto-accepted edits look identical either way, the chat gave no hint that anything had gone wrong. The mode is now requested explicitly instead of being left to the CLI's default. Since the name of that mode changed between CLI versions, Code Astrogator reads the list of modes the installed CLI actually supports (once per CLI, in the background, no console window) and picks the right one, falling back to the previous behaviour on older CLIs. The same problem quietly affected **"Ask before edits"**, which had stopped asking before applying file edits — that works again too.
- **"Review all edits at end of turn" could also be switched on and still do nothing.** The toggle in the Model·Mode popover is drawn from the saved settings, while the running turn was driven by a separate in-memory copy — and the two were only ever brought into line when the chat window was created or when you clicked the toggle itself. If they drifted apart, the popover kept showing the feature as on while the turn ran with it off: the CLI applied the edits on its own, no pre-edit snapshot was taken, and no list of changed files appeared at the end of the turn. The edits still showed the same green "auto-approved" card with a diff, so there was nothing to see that anything was wrong. The saved settings are now the single source of truth: they are mirrored onto the session when the window opens, whenever a setting changes, and once more before every prompt is sent — and any host-side change is pushed straight back into the popover, so a control can no longer show a state the extension is not actually running with. Settings are also loaded earlier during startup, before the chat window can be created.
- **The end-of-turn review no longer fails quietly.** If a turn ends with nothing to review although the option is on, the chat now says why instead of showing nothing: either the turn was not armed (with the "switch it off and on again" remedy), or individual files had to be dropped because their pre-edit state could not be read — those are deliberately never reverted, since reverting against an unreliable snapshot could destroy your work.

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- **Re-verified the permission hook against Claude Code CLI 2.1.263** (the notes were still on 2.1.178). The MCP protocol, the streamed tool result and the guarantee that the CLI waits for our reply before writing a file are all unchanged. The permission modes were renamed, though: the old default/ask mode is now called `manual`, and leaving the flag off no longer means "ask" — see the fix above. One thing to keep in mind: if you set `permissions.defaultMode` in your own `~/.claude/settings.json` to a mode that applies edits without asking (`acceptEdits`, `dontAsk`, `bypassPermissions`), that still takes edits off the hook, and the end-of-turn review then has nothing to build a diff from — which it now reports instead of staying silent.

---

## [0.7.0] – 2026-08-28

### Added
- **Checkpoints: rewind any message.** Before every prompt — and again at the end of every turn — Code Astrogator takes a snapshot of your workspace files. Hover any message you sent and a small ↩ button appears; it opens a dialog listing exactly what a rewind would change, with `+12 −3` line counts and a checkbox per file. From there: **Rewind selected** puts just the ticked files back and leaves the conversation alone, **Rewind all** restores every listed file and rewinds the conversation to that message as well. Either way the chat gets a line summarising what happened; click its ▸ to see exactly which files were restored, removed or skipped, with the same line counts. A rewind can itself be undone — the state you rewound away from is snapshotted first, so rewinding to that snapshot brings it back.
- **Discarded turns stay readable, then get out of the way.** After a "Rewind all", everything that came after the message is kept in the chat but shown as discarded: dimmed and struck through (code and diffs stay legible). The prompt of that message goes back into the composer so you can edit and re-send it. As soon as you send the next prompt, the discarded turns fold into a single collapsed line ("3 discarded turns (rewound)") that you can click open again — and it stays that way across reloads.
- **Changes made by bash commands and scripts are covered too.** Because a snapshot is taken before *and* after each turn, "what Claude changed" is a comparison of the two — so a `sed -i`, an `rm`, a `python fix_all.py` or a formatter that ran as a side effect are all included. The equivalent feature in the Claude desktop app and the VS Code extension can only track Claude's own edit tools and explicitly cannot undo bash changes. Edits *you* make between turns are not preselected, but one switch in the dialog widens the list to every difference in the workspace.
- **Your own git repository is never touched.** Snapshots live in a separate repository under `%LocalAppData%\CodeAstrogator\Checkpoints`, outside your project. `git status` in your project is unchanged, nothing is ever committed to your branches, and your `.gitignore` is respected so build output stays out of the snapshots. The feature needs Git for Windows on PATH; without it, it stays off and says so.
- **You decide what goes into a snapshot.** Big binaries are what makes checkpoints expensive — in a real Unity project five snapshots had grown to 2.1 GB, almost entirely one 1.1 GB profiler capture plus a few hundred megabytes of committed DLLs. Settings → "Checkpoints (rewind)" therefore has a **size limit** (default 10 MB, 0 for no limit) and an **extension filter**: by default a blacklist pre-filled with the usual suspects (`.exe`, `.dll`, `.pdb`, `.zip`, `.iso`, `.msi`, `.apk`, `.dmp`, `.log`, …), which you can extend — or flip into a whitelist, so that only the extensions you list are snapshotted at all. Files excluded this way are never restored by a rewind, and a file that drops below the size limit is picked up again automatically. On top of that, snapshot objects are now packed as they accumulate instead of being left as tens of thousands of individual files.
- **Configurable retention.** Settings → "Checkpoints (rewind)" lets you keep checkpoints for 7 to 365 days or forever ("Never"), shows how much disk they use, and offers a "delete all checkpoints now" button. The default is 30 days — deliberately shorter than the chat history, since snapshots cost disk space and chats barely any. Expired checkpoints are recognised on load, and their rewind button is greyed out with a note instead of failing.
- **On by default, asked once.** The first-run dialog that asks about announcements and update notifications now has a third checkbox for checkpoints, pre-ticked. You can turn them off again in the settings window at any time.
- **After a rewind, Claude is told about it.** The next prompt carries a note saying which point the files were rolled back to, how many files were written back, and that the later turns are to be treated as discarded. Without it Claude would keep reasoning about file contents that no longer exist. Note that the conversation rewind marks those turns rather than deleting them: they still sit in the CLI session's context, so they still cost tokens.

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- **The settings window is now two columns.** With the checkpoint options added, a single column had grown taller than most screens. The window is wider instead, with the sections split left and right; the buttons stay at the bottom across both.

### Fixed
- **"Review all edits at end of turn" no longer switches itself off.** The setting is toggled in the Model·Mode popover, but saving the settings window rebuilt the option set without carrying it over, so every Save silently reset it to off.

---

## [0.6.8] – 2026-08-26

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- **The open button now uses your default program for anything that isn't a Visual Studio file.** Opening a PNG from a card or an attachment chip put it into Visual Studio's own image editor; it now opens in whatever program Windows uses for that file type — your image viewer for pictures, the PDF reader for PDFs, Word/Excel for documents, and so on. Files that belong to Visual Studio (source code, projects and solutions, config and data files read as text, Markdown, plain text, and extensionless files such as `Makefile` or `LICENSE`) still open in the IDE as before. If a file type has no program associated with it, it opens in Visual Studio rather than making Windows ask you which app to use, and folders are still revealed in Explorer. This also works when the default app is one of the Windows Store apps such as Photos or Media Player, which report no program path at all. Executables, installers and script hosts (`.exe`, `.dll`, `.msi`, `.vbs`, `.jar`, `.lnk`, `.reg`, …) are deliberately *not* launched — they are shown in Explorer, so a click in the chat can never run something a turn just produced. Batch/PowerShell/JS files still open as text in the IDE.

### Fixed
- **Large attached images reach Claude again.** Attached files are handed to the CLI as path references, and the CLI turns an image into something Claude can actually see only while the file stays under 256 KiB — anything bigger it drops without a word, which is why Claude sometimes answered that the images had not arrived and it only saw the file names. Pasted screenshots are usually between 0.4 MB and 2.4 MB, so this hit nearly every screenshot. The prompt now tells Claude explicitly to open those files with its Read tool (which does handle them), and lists them by full path. Small images are unaffected and still arrive directly.

### Added
- **Click an image preview in the chat to view it large.** The inline preview under an attached image is small by design, so a screenshot was hard to read. Clicking it now opens the image as a popup over the chat: zoom with the mouse wheel (it zooms towards the cursor), the − / + buttons or the `+`, `-` and `0` keys, double-click to toggle between fit and 200%, and drag the image to pan once it's zoomed in. The bar shows the file name and the current zoom level. Close it with ✕, Escape, or a click next to the image.

---

## [0.6.7] – 2026-08-26

### Fixed
- **You can now un-pick an option on Claude's questions.** On a question that takes a single answer, clicking the option you had already selected did nothing — the only way onwards was picking a *different* option, so once you had clicked anything there was no way back to "no option at all, just my own text in the Other… field". Clicking the selected option now clears it. Questions that take several answers keep toggling each option on and off as before, and both kinds now say so under the question ("click it again to deselect" / "click a selected option to remove it").
- **A completely empty answer is no longer sent.** With nothing selected and nothing typed, Submit (and Enter) used to send a blank answer that told Claude only "(no selection)" — easy to trigger now that an option can be un-picked. The card now says "Pick an option or type an answer." and puts the cursor in the text field instead. Submitting also locks the text fields, which stayed editable on a freshly answered card.

---

## [0.6.6] – 2026-08-17

### Fixed
- **No more console window flashing up while the chat window is open.** The session/weekly usage meters are refreshed by running the CLI's own `/usage` command in the background — once a minute and again after every turn. That call is internally a regular CLI session, so any hooks configured in `~/.claude/settings.json` (`SessionStart`, `UserPromptSubmit`, `Stop`) fired on every single poll, and Claude Code currently launches hook commands on Windows without suppressing their console window. The result was a black window blinking up roughly once a minute and stealing the keyboard focus. The usage poll now runs with hooks disabled, via its own settings file (`%LOCALAPPDATA%\CodeAstrogator\no-hooks-settings.json`, written once). Your own `~/.claude/settings.json` is left untouched — hooks still run normally for real chat turns — and the usage numbers are read exactly as before. If the settings file cannot be written, the poll simply runs as it did previously.

---

## [0.6.5] – 2026-07-27

### Added
- **Claude's messages now have a "Copy as Markdown" button.** It sits in the top-right corner of the message, faint until you hover the message and fully visible then. It copies the message's original Markdown source — tables stay pipe tables, code stays fenced, `**bold**` stays `**bold**` — so the result can be pasted straight back into a prompt instead of arriving as flattened plain text. A green check confirms the copy. User messages are unchanged.
- **The free-text field on Claude's questions now takes several lines.** It became a proper text box that starts one line high and grows as you type (scrolling once it gets tall), so a long custom answer no longer has to be squeezed into a single line. It behaves like the prompt composer: **Enter** sends the answer, **Shift+Enter** starts a new line. Multi-line answers are also shown in full when you reopen an earlier question in the history.

### Fixed
- **Claude's questions no longer answer themselves when you pick an option.** A question card with a single single-select question submitted the moment you clicked an option, so there was no way to choose an option *and* add a remark in the "Other…" field — the card was already answered by the time you got to the text box. Picking an option now only marks it; the answer is sent when you click Submit (or press Enter in the free-text field), which is how cards with several questions or multi-select already behaved.
- **The jump-to-bottom button now appears whenever the transcript isn't scrolled to the bottom.** Previously it only showed up when a new entry arrived while you were scrolled up, and it stayed hidden if you simply scrolled up on your own — so once the turn went quiet there was no way back to the bottom but scrolling. Its visibility now follows the scroll position alone. It also reacts to things that move the view without any scrolling, such as streaming text, a tool card expanding, or resizing the tool window. Its label changed from "Jump to latest" to **"Jump to bottom"**, since it now usually appears with nothing new below.
- **The clipboard fallback works again.** A second, later `copyText` function silently shadowed the first one for every caller (function declarations hoist, and the last one wins), and its fallback path called `document.execCommand("copy")` without putting anything on the clipboard first — so whenever the async Clipboard API was unavailable or rejected, copying did nothing at all. There is now a single `copyText` whose fallback goes through a temporary textarea, which also fixes the Copy button on code blocks in that situation.
- **Inline review no longer marks almost the whole file as changed.** When a turn's edits were spread far apart in a large file, the review reported nearly every line between the first and last edit as changed — a ~90-line spelling pass over a 6565-line JSON language file showed up as `+5108 -5108`, with a single file-sized hunk that could only be kept or reverted as a whole. Cause: the line diff skipped its LCS whenever the differing region exceeded a line cap and fell back to emitting that entire region as one hunk. It now splits oversized regions at lines that occur exactly once on both sides (patience diff) and diffs the gaps between those anchors, so the hunks stay tight regardless of file size. The same two files now report `+92 -90` across 20 hunks and `+88 -89` across 18 hunks, matching the real diff. A region with no line unique to both sides (e.g. thousands of identical lines) still falls back to one hunk.
- **Scrolling a file with a large review no longer lags.** The editor's review adornments were rebuilt on every layout pass — i.e. every scroll tick — and created a rectangle plus a text element for *every* line of *every* hunk, including the ones far outside the visible area. With a hunk spanning thousands of lines this made the file nearly unscrollable. Both the highlighted buffer lines and the phantom/ghost lines are now culled to the viewport before anything is drawn. This also speeds up genuinely large reviews, such as a whole-file write.

---

## [0.6.4] – 2026-07-26

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- **The Model · Mode picker now offers the Claude 5 family.** `Opus 5` (`claude-opus-5`) and `Sonnet 5` (`claude-sonnet-5`) were added, and the superseded `Opus 4.7` and `Sonnet 4.6` were removed. `Fable 5`, `Opus 4.8` and `Haiku 4.5` stay. The list is ordered strongest → lightest: Fable 5 · Opus 5 · Opus 4.8 · Sonnet 5 · Haiku 4.5.

---

## [0.6.3] – 2026-07-15

### Fixed
- **The open button on Grep/Glob tool cards now opens the folder in Explorer.** When a card's path pointed to a directory (as it commonly does for Grep and Glob), clicking the open-in-editor button produced a spurious "File not found" error because a folder can't be opened as a document. The host now detects a directory target and reveals it in Windows Explorer instead; file cards are unchanged and still open in the Visual Studio editor.
- **The open button now handles non-text files.** Opening a card that referred to an image, PDF, or other non-text file (e.g. a Read of a screenshot) previously forced Visual Studio's text editor onto it, showing binary garbage. The file now opens with Visual Studio's appropriate editor for its type (image viewer, notebook editor, …); files Visual Studio can't open at all (like an `.exe`/`.dll`) fall back to being selected in Windows Explorer.

### Added
- **Attached files in the prompt composer now have an open button.** Each file chip above the input (added by drag-drop, the picker, or a paste) now shows the same open-in-editor button as tool cards — click it to open that file (or reveal a folder in Explorer). Hovering a chip also shows its full path. The chip's remove (×) button was made more visible, and turns red on hover so it's clear it removes the attachment.
- **Attached files under a sent message now have an open button too.** The file chips shown beneath a user message (including reopened chats) gained the same open-in-editor button, right of the filename, whenever the file still exists on disk. Clicking it opens the file without toggling the chip's inline preview.
- **Incidental errors now appear as dismissible banners instead of in the chat.** Problems from UI actions — a file that couldn't be opened, a failed clipboard paste, a review that couldn't open, a remote import that failed — used to be inserted into the conversation as an error block that stayed there forever. They now surface as a color-coded, closable banner at the top of the chat (above the transcript), stacking when several occur and supporting optional auto-close, without cluttering the conversation or changing the turn status. Open-in-editor, clipboard-paste, and insert-into-editor failures auto-dismiss after 10 seconds; genuine turn/streaming failures still appear inline in the transcript as before.

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- **The open button now appears only on genuine file/folder cards.** The rule for showing the open-in-editor button was tightened: it still appears for all file tools (Read, Write, Edit, MultiEdit, Notebook edits) and folder/search tools (Grep, Glob), but no longer for command tools (Bash/PowerShell) or for other tools (e.g. MCP tools) that happen to carry a `path` argument pointing at something that isn't a local file or folder. Previously any tool with a bare `path` field could show a button that then failed on click.

---

## [0.6.2] – 2026-07-13

### Added
- **History & pasted-image retention (auto-cleanup).** A new "History & storage" section in the settings window lets old data be cleaned up automatically: chat history sessions (by last activity) and pasted image files can each be set to be deleted after a chosen age (Never / 7 / 14 / 30 / 60 / 90 / 180 / 365 days). Defaults are **90 days** for chat history and **30 days** for pasted images; choose "Never" to keep everything. Cleanup runs on Visual Studio startup and again whenever you save the settings, and is best-effort (it never interferes with the app). Deleting an old pasted image simply turns its chip in an old chat back into a plain, non-expandable name.
- **Attached files in a prompt now show an expandable inline preview.** Files listed under a sent user message are expandable when the file is an image or a text/code file: the chip gains a chevron and, when opened, turns into a single connected card — the filename as the header bar with the preview docked directly beneath it (the image itself, or the file's text in a monospaced panel), width-capped so it stays visibly tied to that filename rather than spanning the whole message. Hovering a chip shows the file's full path. The default open-state follows the verbosity setting — **Compact**: all collapsed; **Normal**: images open, text collapsed; **Detailed**: all open (switching verbosity re-applies this). Previews load lazily and work for chats reopened from history. Files that no longer exist on disk — or that aren't a previewable image/text type — stay as plain, non-expandable name chips, exactly as before.

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- **Announcement and update banners now check GitHub hourly instead of every 3 hours.** The shared fetch throttle (`MIN_INTERVAL`) for both the announcement (`notice.json`) and the GitHub release update-check dropped from ≥3 h to ≥1 h between fetch attempts. Everything else is unchanged — still opt-in, still only on window open, and both success and failure still reset the timer.

---

## [0.6.1] – 2026-07-09

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- **The turn-end review now completes per file only when you say so.** Previously, deciding the last change in a file auto-finished that file — it dropped out of the review and off the chat list immediately. Now the file stays until you explicitly finish it. The editor's floating review toolbar gained a **Finish** button (enabled once every change is decided) and a **Reset** button (clears all decisions in the file so you can start over), and each file's chip in the chat list now has its own **Finish** button that enables as soon as all its changes are decided. (Permission-prompt reviews in Ask mode are unchanged — those still resolve automatically once every change is decided.)

### Added
- **Model list reordered by capability.** The model picker now lists the strongest model first: Fable 5, then Opus 4.8, Opus 4.7, Sonnet 4.6, Haiku 4.5. (The default model is unchanged; only the display order moved.)
- **Clearer inline edit-review state.** The per-change Keep/Revert (and Accept/Reject) buttons in the editor are now colored — green for keep/accept, red for revert/reject — and the chosen one fills solid with bold white text so a decision you've already made stands out. The highlights follow the decision too: the winning side (kept new text, or restored old ghost text) is emphasized while the losing side is dimmed, so it's obvious at a glance what each change will end up as.
- **Review controls got a visual pass.** The editor's floating review toolbar is now uniformly styled — flat neutral Prev/Next arrows, an amber Reset, and a solid-green primary Finish (all with hover/disabled feedback). In the chat review list, "Keep all" highlights yellow and "Discard all" red on hover. The redundant expand chevron was removed from approval cards so every card starts with the same tool icon.
- **Permission/approval cards now carry the same tool icon as tool cards.** Approval cards previously had no icon, so an Edit/Write approval card looked different from its plain tool card. They now show the matching icon (the pencil for Edit/Write/MultiEdit), so every edit card is consistent.
- **Bare Edit/Write tool cards now show an inline diff too.** Edit, Write, and MultiEdit tool cards that didn't go through the approval/diff path (e.g. an edit the CLI ran or rejected without prompting) previously showed their raw JSON input. They now render the same red/green inline diff, built from the tool's own input (Edit/MultiEdit from `old_string`→`new_string`, Write from `content` shown as additions). Line numbers are omitted since the bare tool input carries no file position; cards that still lack a diffable input fall back to JSON as before.
- **The editor tab shows the review's line counts.** While a file is under inline edit review (turn-end review), its Visual Studio document tab caption gains a "(+N -M)" suffix (added/removed lines) — e.g. `GraphicPixelExplosion.cs (+24 -3)` — matching the count on the file's chip. The suffix is removed again when the review is decided, kept, discarded, or the tab is closed.
- **Open a file card's file directly in Visual Studio.** File-based cards — Edit, Write, Read, MultiEdit, Notebook edits, and their permission cards — now show a small open-in-editor button right after the file path in the card header. Click it to open that file in the Visual Studio text editor (a plain open, independent of the inline edit-review). The button only appears when the card refers to a file, and clicking it no longer collapses or expands the card.

### Fixed
- **Usage meters no longer show a misleading 0% before the first `/usage` report.** Right after Visual Studio started, the Session and Weekly meters read a solid 0% (as if nothing had been used) until the first usage fetch completed. A window with no fetched value yet now shows a dimmed "—" instead, so an unknown value is never mistaken for "nothing used"; it fills in as soon as real data arrives (a genuine 0% still shows as 0%).
- **Already-open files now show their inline review immediately at turn end.** With "Review edits at end of turn" on, if a changed file was already open in the editor, its green/red inline diff only appeared after clicking the file's chip. Changed files that are already open now get the inline review attached right away (files that aren't open are still opened on demand when you click their chip).
- **Closing a file from the turn-end review list and reopening it now works.** In the "Review N changed files before continuing" list, opening a file's chip, then closing that editor tab, left the review "stuck open" internally, so clicking the chip again did nothing. Closing the tab is now treated like leaving the review pending — the chip stays in the list and reopens the file cleanly.
- **Inline edit-review Prev/Next buttons now work correctly.** The floating "▲ ▼ N to review" toolbar's arrows jumped to the wrong change and ignored where you'd scrolled. They now navigate relative to the current view: ▼ scrolls to the first change below the visible area and ▲ to the first change above it (skipping changes already on screen), wrapping around at the ends — so they behave correctly even after you scroll manually between presses.

---

## [0.6.0] – 2026-07-03

### Added
- **Running agents now show as a live list at the bottom of the chat.** While a prompt has one or more subagents (the Task tool) running, a small panel appears just above the message box listing each running agent with a spinner and its task label. Each entry disappears as its agent finishes, and the panel clears when the turn ends.
- **New "Review all edits at end of turn" option for Auto-accept edits mode.** Turn it on (under *Auto-accept edits* in the model·mode popover) and Claude still applies every edit automatically as it works — but when the turn finishes, a list of **every file it changed** appears just above the message box, and you can't send the next prompt until you've dealt with it. Click a file to open it in the code editor: because the changes are already saved, the **new lines are highlighted green in place** and any **removed old lines are shown in red as ghost text** above them, with per-change **Keep / Revert** buttons. **Keep** leaves the change; **Revert** undoes just that change back to how the file was before the turn. When every change in a file is decided the file drops off the list; once the list is empty (or you press **Keep all** to accept everything as-is, or **Discard all** to revert every change from the turn — deleting files created this turn), the composer unlocks. It's a way to let Claude run freely and then do one collected review of all its edits at the end, instead of approving each edit up front. Reverting *all* changes to a file Claude *created* this turn deletes the file. The list survives a window reload, and the file is read-only while you review it so an accidental keystroke or Ctrl+S can't disturb the diff. Off by default.
- **Switching to Bypass permission mode now asks for confirmation.** Choosing **Bypass** in the model·mode popover opens a short warning dialog explaining that Claude will apply every file edit and run every command without asking — and to use it only in a workspace you trust. **Enable Bypass** confirms the switch; **Cancel** leaves the current mode untouched. Re-selecting Bypass when it's already active does not prompt, and the other modes still switch instantly.

### Fixed
- **A prompt that spawned subagents no longer shows several turn footers.** When a turn ran one or more Task subagents, each could render its own `time · tok · $` footer at the end, so the turn appeared to "end" several times. Only a single turn footer (the real total) is now shown per turn.

---

## [0.5.4] – 2026-07-02

### Added
- **The Fable 5 model is now selectable** in the Model · Mode picker (between Opus 4.7 and Sonnet 4.6). Picking it runs the session on `claude-fable-5`; the choice sticks across new chats and restarts like the other models.

### Fixed
- **The plan-limit meters no longer drop to 0% when a `/usage` report comes back incomplete.** The meters are fed by running the CLI's `/usage` command, but that command intermittently returns only its "What's contributing to your limits usage?" section and **omits the three `Current session` / `Current week` percentage lines** entirely (an async server-side fetch that quietly times out). Previously such a response could blank out or zero the meters until the next good fetch. Now each `/usage` result is merged into a **per-window last-known-good**: only the windows that actually came back overwrite the displayed value (a genuine "0% used" is still honoured — it's now distinguished from "not reported"), and a completely empty report leaves the meters untouched. A single quick retry is attempted when the whole block is missing. If a window keeps failing to report for more than 5 minutes the extension keeps showing its last value but **dims that meter** and notes in its tooltip when it was last updated (e.g. *"Session usage: 65% · resets 8pm · updated 14:32 (may be out of date)"*) instead of silently showing a stale or wrong number.

---

## [0.5.3] – 2026-07-01

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- **Approved edits/commands now show a spinner while they run.** After you approve a permission prompt, the card shows "✓ Approved" until the action finishes, then flips to "✓ Applied". During that gap the action is actually executing, but nothing indicated it was still working. A small spinner now appears at the far right of the card while it runs (matching the Bash/command tool cards) and disappears once the result ("Applied"/"Failed") arrives.
- **The composer placeholder now hints at Shift+Enter, and the Ctrl+Esc shortcut was removed.** The empty message box used to read *"ctrl esc to focus or unfocus Claude"* — but Windows reserves Ctrl+Esc for the Start menu, so that shortcut couldn't work anyway. The placeholder now reads **"Chart a course for Claude…  ·  Shift+Enter for a new line"**, and the (non-functional) Ctrl+Esc focus toggle has been dropped.
- **"Add selection to prompt" now adds a compact attachment chip instead of pasting a code block.** Right-clicking an editor selection and choosing *Add selection to prompt* used to dump a fenced code block (the file name, then the raw selected lines) straight into the composer text. It now adds a small `@`-reference chip labelled with the file name and line range (e.g. `CLAUDE.md:14-17`) to the composer's attachment strip — the same place and style as attached files and the active-file chip — leaving what you type untouched. Claude reads exactly those lines from the file when the turn is sent.
- **The two editor right-click commands are now named "Add file to prompt" and "Add selection to prompt".** Dropped the redundant "Claude" from the labels (they already live under the Code Astrogator icon).
- **A subagent's result is now shown as its own labelled line, not a confusing second turn footer.** When a prompt runs an extra agent (the Task tool), the CLI reports that agent's own time/tokens/cost separately from the turn total — so you'd see *two* `time · tokens · cost` footers stacked at the bottom, the second one looking like a duplicate turn end. The subagent's figures now render as a distinct, indented **"Agent finished · …"** line with an accent rail (no turn divider), making clear it's work nested inside the turn; the turn's own footer below it still shows the total (which already includes the subagent).
- **The plan-limit meters now refresh every minute, including while a prompt is running.** The session/weekly usage meters in the status bar used to update only when the window opened, after each turn ended, and every 5 minutes while idle — so during a long-running turn they stayed frozen at their pre-turn values. They now refresh once a minute regardless of whether a turn is in flight (the `/usage` query is a separate lightweight process, so it doesn't interfere with the running turn), giving you a live view of how much of your limit a long turn is consuming.

### Fixed
- **The extension icon no longer looks washed-out/greenish in the menus.** The Code Astrogator icon (in the editor right-click menu, under View → Other Windows, and on the tool-window tab) rendered with a muddy green tint instead of its blue astronaut colours on dark themes. Visual Studio was applying its automatic dark-theme colour inversion to the icon; it's now marked to render exactly as authored.

---

## [0.5.2] – 2026-06-30

### Added
- **Each permission mode now has a short description, and its extra toggle is clearly nested under it.** In the model·mode popover's Permission section every mode (Ask before edits, Auto-accept edits, Plan, Bypass) shows a one-line explanation under its name, so it's clear what each does. The mode's extra toggle ("Review edits in the editor" under Ask, "Auto-accept commands" under Auto-accept edits) now sits nested *inside* its mode — indented under the mode's name with an accent rail down the side — so the toggle and its hint read as belonging to that mode instead of looking like a loose row. The whole toggle block (its name, switch *and* description) is clickable, not just the switch.
- **The model·mode popover now grows to use the space above it.** Instead of being capped at a fixed height (which forced scrolling once the mode descriptions were added), the popover expands upward toward the top of the window when there's room, and only scrolls if it would otherwise run off-screen.
- **The turn footer now shows tokens and cost, not just the elapsed time.** The dim divider line below each completed turn now reads e.g. **`9s · 340 tok · $0.012`** — the time taken, the number of tokens Claude *generated* in that turn (its output across all steps), and the turn's cost. (The token figure is the work produced this turn; how full the context window is stays on the separate Ctx meter.) Each value is omitted when it's zero, so trivial local turns stay clean.

### Fixed
- **Approval prompts no longer expire after ~5 minutes.** A permission prompt or an `AskUserQuestion` left open would give up after roughly five minutes and be retried (a fresh prompt appeared), even though the "Prompt timeout" was set to 60. The cause was a transport-level HTTP timeout in the CLI's client that the timeout setting can't lift: while waiting for your decision the bridge held the connection open without sending anything, so the client aborted it. The bridge now streams the approval response and sends a small keep-alive every 25 seconds while you decide, so the only limit that applies is your configured "Prompt timeout". Affected both permission prompts and AskUserQuestion (they share the same path).
- **Plan-mode approval no longer shows the plan twice.** When an `ExitPlanMode` plan needed approval, it appeared *both* as a nicely rendered Markdown plan card *and* again as raw JSON (with literal `\n`s) inside the Approve/Reject card. The approval card now renders the plan as Markdown itself and the duplicate plan card is dropped, so the plan shows once — readable, in the card that also carries the Approve/Reject buttons.
- **Turn failures now show the actual error, not just `claude exited with code 1`.** When the CLI fails, the useful message (e.g. *"API Error…"*, *"Credit balance is too low"*, *"Prompt is too long"*, an invalid model name) usually arrives on stdout as a `result` event while stderr stays empty — so previously that text was discarded and you were left with the bare exit code. The error message now carries the CLI's own error text (`claude exited with code N:` followed by the detail), falling back to the stderr tail, and finally an explicit *"(no error output)"* when the CLI genuinely emitted nothing.
- **Auto-approve wildcards (`*`) now match regardless of quoting.** When you approve a command "from now on", quoted arguments are turned into a `*` so the pattern stays reusable (e.g. `git commit -m "first"` → `git commit -m *`). Previously the quotes were *kept* in the pattern (`git commit -m "*"`), so it only matched commands that used the exact same quote style — a later `git commit -m 'other'` (single quotes) or an unquoted value silently failed to match, which is why the wildcard sometimes seemed not to work. The quotes are now dropped, so the pattern matches whether the next invocation uses double quotes, single quotes or none. (This is safe: a command is still only ever silently re-approved when *every* one of its sub-commands matches a pattern, and the wildcard can never stretch across a command separator.)
- **The "Always" button now detects (splits) commands far more reliably.** When you approve a command "from now on", it's broken into its individual sub-commands so each becomes its own reusable auto-approve pattern (and a command is only ever silently re-approved when *every* one of its parts is already trusted). That splitter was tripped up by quoting and shell syntax. It now correctly handles: **escaped characters** — PowerShell backtick (`` ` ``) and bash `\"` — so an escaped quote or separator no longer corrupts the split (e.g. `echo "a\" ; rm -rf /"` is now kept as a single command instead of leaking ` rm -rf /` out as its own suggested pattern); **doubled quotes** (`""` / `''`, PowerShell's literal-quote escape); and **nested syntax** — separators inside `(…)`, `$(…)`, `@(…)` and `{ … }` script blocks no longer split, so e.g. `foreach ($i in $x) { a; b }` stays whole. Windows paths like `WebUI\app.js` are untouched. The result: the patterns pre-filled into the "Always" popover are clean and accurate instead of garbled half-commands.

---

## [0.5.1] – 2026-06-21

### Added
- **The installed extension version is now shown in the gear popover.** Below the "Changelog…" entry the appearance popover displays "Version x.y.z" (using the version already sent in `session.init`), so you can tell at a glance which build you have installed.
- **"Max" effort now has a special looping effect.** Max is the top effort level, so when it's selected the **Max** segment in the model/mode popover and the **model·mode pill** at the bottom of the composer both light up with a flowing purple gradient and a pulsing glow that loops for as long as Max stays selected — a little reward for going all-in. Honours `prefers-reduced-motion` (keeps the gradient + a steady glow, drops the motion).
- **"Ultracode" now has its own looping effect too.** When Ultracode is on, its toggle switch in the popover and the bottom model·mode pill light up with a flowing multi-hue spectrum (cyan→indigo→purple→pink with a cyan/violet glow) — distinct from Max's purple, to evoke its multi-agent nature. When **both Max and Ultracode** are on, the bottom pill shows the **Ultracode** effect (Ultracode takes priority there). Also honours `prefers-reduced-motion`.
- **Tasks banner.** When Claude works through a multi-step task list (the `TaskCreate`/`TaskUpdate` tools), a collapsible banner appears below the header showing each task with its live status (☐ pending · ◐ in progress · ☑ completed) and a done/total count. It's scoped to the current turn — a new prompt's first task starts a fresh list rather than piling up — and is dismissible with ✕ (a new task re-shows it). It's a live-turn aid only: reopening a chat from the history does not show it.

### Fixed
- **Switching the conversation mid-turn no longer disrupts the running turn.** Starting a new chat, loading or deleting the **active** session, or starting remote control while a turn was running (or waiting for a permission decision) used to detach from the live CLI process — orphaning it and letting its output land on the wrong conversation. These actions are now blocked while a turn is in progress: the **New chat** and **remote-control** buttons are disabled, the history list is read-only (with a hint), and the host also rejects the action with a note ("Stop the current turn first…"). Deleting a *different* (non-active) session mid-turn still works.
- **Dragging files onto the chat works again.** Dropping a file or folder from Explorer showed a "no-drop" cursor and did nothing. The old approach relied on the WebView2 control forwarding OS drops as WPF events, which the current WebView2 runtime simply doesn't do (it rejected the drop outright). Drops are now accepted by the web view and the dropped item's real path is recovered host-side, so files **and folders** can again be dragged in as attachment chips (the CLI reads them by path).
- **Answering one of Claude's questions no longer leaves a "failed" card.** With `AskUserQuestion`, the interactive question card and the underlying tool call arrive over two independent channels; when they raced, answering left a duplicate tool card stuck showing "failed" even though the answer was accepted. The duplicate is now suppressed.

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- **Remote control now opens your *current* chat, interactively.** Clicking the remote-control button used to start a hidden `claude remote-control` server in a **brand-new** session and only loaded the result into the chat after you ended it. It now opens the **current conversation** in an **interactive** Claude Code session with Remote Control enabled — `claude --resume <id> --remote-control` — in a **PowerShell** console, so you continue *this* chat from the Claude app or claude.ai/code (a fresh chat with no session yet starts a new remote session). Open the connection link shown in that console. The chat panel locks while it's running; **closing the console or clicking "End remote session"** re-imports the now-advanced conversation. (It runs in a console rather than the VS integrated terminal, whose API can't be referenced from this project without dragging in incompatible VS-18/.NET-10 assemblies — see `docs/NOTES.md`.)

---

## [0.5.0] – 2026-06-19

### Added
- **Review edits in the editor (opt-in).** A new "Review edits in the editor" toggle (off by default). When it's on and Claude proposes a file edit (Edit/Write/MultiEdit) in a mode that actually asks (Ask/Plan), the chat shows a compact file card with **"Accept all"**, **"Open in editor"** and **"Reject all"** instead of the inline diff card. Clicking **Open in editor** opens the file and shows the proposed change **inline in the code editor** — to-be-deleted lines highlighted red, to-be-added lines as green "phantom" lines (the file itself is never modified during review) — with **Accept/Reject buttons per hunk**. Accepting only some hunks applies exactly those: the tool input is reconstructed from the accepted hunks and handed back to the CLI (rejecting everything denies the edit). This is the inline, Copilot-style review flow from the roadmap (permission hook + per-hunk partial apply). It only takes effect in Ask/Plan mode — in Auto-accept/Bypass the CLI applies edits without prompting. The diff and reconstruction logic is covered by unit tests.
- **"Accept all" on the edit-review file card.** Applies the whole proposed edit straight from the chat card without opening the editor (a plain allow, which the CLI receives as the full original edit). "Open in editor" is now a secondary action next to it.
- **Scrollbar marks for inline reviews.** While a review is open in the editor, each proposed change shows as a coloured tick next to the vertical scrollbar — like git change marks — so you can see at a glance where the changes are (green = additions, red = deletions, purple = changed, grey = already decided).
- **Jump to next/previous change.** A small floating toolbar (pinned to the top-right of the editor) with ▲/▼ buttons that scroll to the previous/next change in the review, plus a "N to review" counter.

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- **The "Review edits in the editor" toggle moved into the Permission menu** (the model/mode popover), nested directly beneath the mode it applies to: it now sits under **"Ask before edits"** and only shows while Ask is selected, mirroring **"Auto-accept commands"** which sits under "Auto-accept edits". A sub-toggle that doesn't apply to the currently selected mode is hidden rather than shown dimmed.

---

## [0.4.3] – 2026-06-18

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- **The "Code Astrogator" wordmark on the welcome screen now uses the accent color.** It was rendered in the default text color; it now picks up `--accent` (so it also follows a custom accent color set in the gear popover).
- **"Detailed" verbosity now actually differs from "Normal."** Verbosity is a transcript display setting with three levels; previously *Normal* and *Detailed* were nearly identical — the only difference was whether thinking cards started expanded, and even that didn't apply to cards already on screen when you switched. Now *Detailed* starts **both thinking and tool cards expanded** (showing each tool call's input and output inline), while *Normal* keeps them collapsed (click to expand) and *Compact* still hides system notes and thinking entirely. Switching the level also re-applies to the cards already in the current transcript, and the gear popover now shows a one-line description of each level.
- **The assistant message avatar is now the Code Astrogator head** instead of the `✳` sparkle glyph. Each of Claude's messages in the transcript is prefixed with the small astronaut-head logo (`WebUI\head.png`, derived from the head master); the user `›` glyph and system notes are unchanged.

### Added
- **"Changelog…" button in the gear popover.** Below "Advanced options…" the appearance popover now has a Changelog entry that opens the project changelog (`https://github.com/finex7070/CodeAstrogator/blob/main/CHANGELOG.md`) in the system browser.
- **Head-only logo for small icons.** Added a head-only master (`Resources\codeastrogator-head.png`) — the astronaut's helmet and face cropped from the full-body logo, with no shoulders and the raised hand removed, centered in the frame. The small icons used where the logo is shown tiny (`icon-16/20/24/32`, i.e. the "View → Other Windows → Code Astrogator" menu entry and the tool-window tab) are now rendered from this head variant, so they stay legible at 16–32 px instead of shrinking the whole body. The Marketplace icon/preview and the large welcome-screen logo keep the full-body figure.
- **New setting: "Reference it by default in new chats."** Controls the starting state of the active-file reference (the file chip in the composer) for each new chat. With it on (the default, unchanged from before), a new chat references the active editor file right away. With it off, a new chat starts with the reference toggled **off** (the chip is shown struck-through) so nothing is sent unless you click the chip to opt in for that chat. It's a sub-option of "Reference the active editor file in each prompt" (greyed out while the master switch is off) and does not change the current chat — only what fresh chats start with.

### Fixed
- **Remote sessions now start on the very first open of a project.** `claude remote-control` refuses to start in an untrusted workspace (`"Error: Workspace not trusted. Please run `claude` … first"`), unlike the headless `claude -p` chat turn which bypasses the workspace-trust check entirely. So opening a project for the first time and immediately starting a remote session failed with that error (you had to drop to a terminal and run `claude` once to accept the trust dialog). The extension now pre-accepts workspace trust for the directory you opened in Visual Studio — it sets the same `hasTrustDialogAccepted` flag in `~/.claude.json` that the interactive dialog writes — right before launching the remote-control server. (Best-effort and non-destructive: an existing project entry is reused and left untouched when already trusted; the global config is written atomically; any failure simply falls back to the CLI's own trust error. Verified against CLI 2.1.178.)

---

## [0.4.2] – 2026-06-17

### Added
- **Delete sessions from the history list.** Each entry in the history popover now has a trash button (revealed on hover) that, after an explicit confirmation dialog, removes the session from the chat history. Deleting the active session starts a fresh chat. (The chat history is already capped at 50 sessions / 400 messages each, persisted on a background thread, so it cannot grow without bound — this just lets you prune it manually.)

---

## [0.4.1] – 2026-06-17

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- **Settings window polish.** Long checkbox labels (under "Announcements & updates") now wrap instead of being clipped at the right edge, and the window's height is capped to the screen — when the content is taller than the display it scrolls instead of growing off-screen (fixes usability on smaller screens).
- **Usage meters now refresh periodically while idle.** Previously they only updated on window open and after each turn. They are now also refreshed every 5 minutes whenever no turn is running, so the session/weekly utilization stays current without sending a prompt (the `/usage` fetch runs locally, `num_turns: 0`, no cost). Skipped while a turn is in progress (the post-turn refresh covers that).

### Fixed
- **Better readability of the hint texts in the Model·Mode popover.** The two helper lines (under "Ultracode" and "Auto-accept commands") used the faintest text color and were hard to read; they now use the standard dimmed color (higher contrast in both dark and light themes).
- **"Prompt timeout" setting works again with the new CLI (2.1.178).** A full re-verification against CLI 2.1.178 found that the CLI now reads the MCP tool-call timeout from the config's `timeout` field and lets it **take precedence over** the `MCP_TOOL_TIMEOUT` environment variable (the reverse of older CLI versions). Because the config field was hardwired to 1 hour, the user-configured prompt timeout (sent only via the env var) had no effect. The configured value is now written into the config field (and rewritten when changed), so the setting takes effect again; the env var stays as a fallback. (Everything else re-verified unchanged: `--effort`/`--permission-mode` values, the MCP permission protocol, AskUserQuestion routing, and the `/usage` parser.)
- **Slash-command menu / autocomplete no longer overflows off-screen.** The CLI now reports 28+ commands (built-ins plus skills), and the popover had no height cap — so the list grew past the window and only the first entry was visible. The popover is now height-capped and scrolls internally (verified against CLI 2.1.178).
- **The "✻ Thinking…" indicator no longer hangs when a turn is stopped while it is showing.** When the prompt was stopped (or the turn ended abnormally) during the thinking phase, the interrupted CLI emits no `thinking.end`, so the transient "✻ Thinking…" line stayed on screen for the rest of the session. The line is now dropped whenever the turn reaches a terminal state (Stop / error / normal end); a streamed thinking card just loses its spinner. No effect on normal turns, where `thinking.end` already cleared it.

---

## [0.4.0] – 2026-06-16

### Added
- **Configurable notice/announcement banner via GitHub** (replaces the hard-wired "discontinuation" notice). A `notice.json` in the repo root is served via GitHub raw — editing it and pushing to `master` shows/changes/hides the banner in **all installed extensions without a new VSIX release**. Schema with exactly 5 values:
  - `enabled` (on/off), `from` / `to` (optional ISO time window controlling when it is shown), `title` (plain text), `content` (**Markdown**, including links).
- **Update banner:** A separate banner (can be shown alongside the announcement) that points to a new version. When update notifications are enabled, the **latest GitHub release** is queried on window open (`/releases/latest`); if its tag version is newer than the installed one, a banner with a link to the release appears. Same cache / 3-hour throttling logic as the announcement. (Publishing a new release = upload the build + tag = version number.)
- **Opt-in with consent popup (announcements + updates):** Since the fetches are network calls, the first time the window opens **one** in-window popup with two checkboxes asks whether announcements and/or update notifications should be active. The choices are persisted and can be toggled at any time in the **settings window** (section "Announcements & updates"). If an option is off, it is **never** fetched or displayed.
- **Local cache + 3-hour throttling:** When an announcement/update is active, the source is fetched on window open and cached in `localStorage` — but at most **every 3 hours** (between fetch attempts). If a fetch fails (offline/404/broken JSON), the last cached version applies; if there is no cache, nothing is shown. Retried on the next open (also 3-hour throttled).
- **Editor right-click → "Add file to Claude prompt" / "Add selection to Claude prompt".** In the code editor the current file can be attached to the prompt as an attachment chip; if text is selected, an additional entry appears that inserts the selection as a code block (with file + line range) into the composer. Opens the chat window if needed and defers the action until the UI is ready.
- **GitHub repo configurable in one place:** The `owner/repo` (and the branch for `notice.json`) for both banners now lives in **`WebUI/config.js`** and can be changed there quickly before building (e.g. for a fork).
- **"Working" phrases moved to `config.js`** (`workingPhrases`) and extended with a few new ones — editable before building.
- **Discontinuation notice disabled:** Anthropic postponed/replanned the subscription change — the banner is empty/off by default (`enabled:false`).

---

## [0.3.9] – 2026-06-16

### Fixed
- **File drag-and-drop did not work** (files could only be attached via copy & paste). The WebView2 control forwards external drops as bubbling WPF events, but the code listened for the `Preview` variants (which never fire in this case). Now correctly attached to `DragOver`/`Drop` → files/folders can again be dragged from Explorer onto the chat panel.
- **Questions/permission prompts timed out far too early** (long before the assumed 10 min). The cause was the CLI's short default tool-call timeout — the `timeout` field of the MCP config does not apply to it. The CLI process is now started with `MCP_TOOL_TIMEOUT` (+ `MCP_TIMEOUT`). The duration is **configurable in the settings window** ("Prompt timeout", in minutes, 1–240; default 60).
- **Timed-out / aborted question and permission cards no longer stay open.** When the CLI ends an AskUserQuestion/permission prompt itself (timeout) or the turn ends while a card is still open, the card is now closed (marked "Expired", no longer interactive) and the status is correctly restored — previously the card stayed clickable and the "working" indicator (rocket) disappeared for the rest of the turn.

---

## [0.3.8] – 2026-06-10

### Added
- **"Auto-accept commands" toggle** in the Model·Mode popover (below the permission selection). When on, in **Auto-accept edits** mode Bash, PowerShell and MCP calls are additionally executed without prompting (the CLI accepts edits itself in this mode anyway). **Questions (AskUserQuestion) remain interactive.** Only applies in Auto-accept edits (otherwise the toggle is greyed out); the setting is sticky (persisted).
- **Discontinuation notice** as a banner at the top of the window (below the header): points out that the extension will receive **no more updates** as of June 15, 2026 due to Anthropic's change to subscription usage of the Agent SDK / `claude -p`, including a link to the [support docs](https://support.claude.com/en/articles/15036540-use-the-claude-agent-sdk-with-your-claude-plan). Closable with ✕; reappears each time the window is opened (after every VS start).

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- **External links (`target="_blank"`) now open in the system browser** instead of in a WebView2 popup window — applies to the banner link **and** links in rendered responses (`NewWindowRequested` handler, http/https only).

---

## [0.3.7] – 2026-06-10

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- **Usage meters now get their data via the CLI's `/usage` slash command** instead of the scraped OAuth token. `ClaudeUsageClient.FetchAsync` runs `claude -p /usage --output-format json` (runs **locally, no API turn, no cost** — `num_turns: 0`) and parses the report text: `Current session: N%` → session meter, `Current week (all models): N%` → weekly meter; the per-model lines (e.g. "Sonnet only") are ignored. Reset times (`resets Jun 10, 1pm`) are parsed as local time for the tooltip (including year-boundary rollover). Works with any CLI auth.

### Fixed
- **Parallel questions: answering one card wrongly set the other to "expired".** When Claude calls multiple tools at once (e.g. Edit + Bash permission, or Bash permission + AskUserQuestion), multiple cards are open. When one was answered, the host immediately posted `working`, causing the UI to expire the still-open card(s). Now the status stays `waiting-permission` as long as prompts remain open (only the last answer switches to `working`), and the UI tracks **all** open cards (`pendingPermissions` set) instead of just one — on real abandonment (turn end/error) all remaining ones expire correctly.
- **Pasted screenshots/files were not passed for user paths with spaces.** Pasted images land under `%LocalAppData%\…\pasted\`; with a space in the Windows username (e.g. "Jan Huels") the CLI's `@`-path parser broke at the space and silently dropped the file. Paths with spaces are now quoted (`@"C:\a b\f.png"`), the optional `#L` line suffix stays outside the quotes. Also affects active-file / manual attachments under paths with spaces.

### Removed
- **Direct access to the OAuth token + the undocumented endpoint `api.anthropic.com/api/oauth/usage`** is gone (no more reading `~/.claude/.credentials.json` for usage). The plan badge still comes from `~/.claude.json`.

---

## [0.3.6] – 2026-06-08

### Fixed
- **Plan approve now leaves plan mode.** After approving an `ExitPlanMode` plan, the permission mode automatically switches from "Plan" to "Auto-accept edits" (`acceptEdits`) — host-side (the next turn correctly sends `--permission-mode acceptEdits` instead of still `plan`, so Claude can actually carry out the approved plan) **and** in the UI (the mode selector at the bottom updates immediately). A rejected plan stays in plan mode.
- **Duplicate permission card / stuck approve buttons on mid-turn mode change fixed.** When the mode was set to "Auto-accept" during a running turn (e.g. before plan approve), two cards were created for the same tool call: a host-side pre-decided "Applied" card **and** a real permission card with buttons (the running process was still in the old mode). Clicking "Approve" did not close the open card. Now (1) the host decides the auto-approve card at the **actual turn-start mode** (`LaunchedPermissionMode`) instead of the live setting — the double card never arises; (2) as a safeguard the UI discards an already-present `perm-card` with the same `requestId` (most recent request wins).

### Added
- **`mode.update` message** (host → web): updates `permissionMode`/`planMode` in the UI selector without clearing the transcript (unlike `session.init`).

---

## [0.3.5] – 2026-06-05

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- **Always popover** is now as wide as the permission card and shows patterns as an editable list (input + ✕ per row, "+ Add pattern") instead of a textarea.
- **`ShellCommandSplitter.ExtractCommands`** splits commands quote- and here-string-aware into real sub-commands (newlines / `;` / `&&` / `||` / `&` / `|`), discarding variable assignments and bare variables. `Wildcardize` turns quote contents into `*`.
- **Stricter matching:** A call is only auto-approved when every sub-command is covered by a pattern.

### Fixed
- 5 new tests (115 total green).

---

## [0.3.4] – 2026-06-05

### Added
- **Configurable accent color:** Gear popover → "Accent color" section with preset swatches, custom color picker and "Default" reset. The choice takes effect immediately and is persisted (`AstrogatorOptions.AccentColor`). `session.init` carries `accent`.
- **`accent.set` message** (web → host): hex validated via `NormalizeHexColor`.

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- **Auto-approve patterns as a JSON array:** `AstrogatorOptions.AutoApprovePatterns` is now `List<string>`; the WritableSettingsStore persists it as a JSON array. Backward compatible: `ParsePatterns` also reads the old newline format.
- **Claude bubble** (background + ✳ icon) in the accent color (from clay orange to purple).
- **Tool cards** get a soft result tint: success → subtle green (`.tool-ok`), error → subtle red (`.tool-err`).
- 5 new tests for `AutoApprovePatternsTests` (110 total green).

---

## [0.3.3] – 2026-06-05

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- **Auto-approve patterns in the settings window** now as a theme-tinted `DataGrid` list (one column, editable cells) with "Add" and "Remove" buttons instead of a multi-line TextBox.

---

## [0.3.2] – 2026-06-05

### Fixed
- **MCP tool icon:** `toolIcon` matched by substring (`…ManageEditor` got the Edit icon); now a uniform plug icon for all `mcp__` tools.
- **Hang on two simultaneous permission requests:** `HttpReadRequestAsync` discarded over-read bytes of the next pipelined request; fixed via a `carry` buffer.
- New test `HttpRead_HandlesTwoPipelinedRequestsOnOneConnection` (105 total green).

---

## [0.3.1] – 2026-06-05

### Added
- **"Always" button on permission cards** opens an editable popover (Cancel / "Add & approve") with suggested patterns.
- **Nested commands** (`a & b && c ; d`) are split into individual patterns (`Core/ShellCommandSplitter`, quote-aware; `2>&1`/pipes stay together).
- New bridge message `permission.approveAlways {requestId, patterns}`.
- 6 new splitter tests (104 total green).

### Fixed
- The "Always" button only appears when a match key exists (Bash/PowerShell command or MCP tool), not for Edit/Write.

---

## [0.3.0] – 2026-06-05

### Added
- **Auto-approve patterns:** Settings field (glob, `*` wildcard) for commands/MCP tools that are allowed without a prompt.
- "Always" button on every Bash/PowerShell/MCP permission card: approves the call and saves the command as a pattern.
- `IsAutoApprovedByPattern` check in `HandlePermissionRequestedAsync`; on a hit, silent `allow`.

---

## [0.2.4] – 2026-06-05

### Added
- **AskUserQuestion = a real in-turn card via the permission hook.** The card shows clickable options + free text ("Other"); the choice goes back via the `deny` `message`, which the CLI feeds to the model as a tool result.
- New bridge message `question.request` / `question.answer`.
- The card collapses after answering (chevron + answer summary, click re-expands).

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- `sendPrompt` always scrolls all the way down after sending (unconditional `scrollToBottom()`).

---

## [0.2.3] – 2026-06-05

### Added
- **MCP tool cards** (`mcp__server__tool`): show only the tool name, no trailing "{" anymore.

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- **Tool card title** now comes from the input instead of the output line: Read shows `File.cs:offset-end`, Edit/Write the file name, Grep the pattern, Bash/PowerShell the command. Applies live and historically.
- **Command preview** in the tool and permission card header for Bash/PowerShell (`input.command`, newlines → spaces, truncated).

---

## [0.2.2] – 2026-06-05

### Added
- **Markdown tables (GFM):** detection of header + delimiter row, alignment, inline-formatted cells in a scrollable `.md-table-wrap`.

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- **Message backgrounds:** user bubbles blue, Claude bubbles orange-tinted (theme-aware vars in dark & light).
- **Auto-approved edits** appear as a green permission card (pre-decided, `autoApproved:true`) instead of a tool card with a system note.

### Fixed
- Attachment chips were built but never attached to the DOM (`appendChild` missing) → now visible in user bubbles, live and historically.

---

## [0.2.1] – 2026-06-05

### Added
- **"Working" indicator:** animated rocket + a random space-astrogator one-liner + animated dots while `status === "working"`. `prefers-reduced-motion` stops the animation.

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- **Turn footer** slimmed down: price and token count removed; footer = `<hr>` + readable duration (`formatDuration`: `130000ms → "2m 10s"`).
- **Ctx % meter** and `/compact` click trigger removed entirely. `contextTokens` stays in the contract but is no longer displayed.
- **Thinking line** now shows only `✻ Thinking…` (no `~n tok` suffix).

### Fixed
- **Auto-scroll bugfix:** `atBottom` is now captured before the DOM mutation; `scrollToBottom` pins via `requestAnimationFrame` afterwards (layout/highlight/reflow race).
- **Ctx token bugfix:** the meter showed 100% due to aggregated `cache_read` values. Fix: context from the usage of the last assistant message.

---

## [0.2.0] – 2026-06-05

### Added
- **File drag-and-drop:** drag files/folders from Windows Explorer onto the chat panel → attachment chips. Host-side via WPF `PreviewDrop` + `WebViewBridge.AddFileAttachments(paths)`.
- **Model·Mode popover is persisted:** model, effort, ultracode and permission mode survive new chats and VS restarts (`AstrogatorOptions.DefaultModel` / `DefaultEffortString` / `UltracodeEnabled` / `PermissionModeString`).

---

## [0.1.2] – 2026-06-04

### Added
- **Active file reference:** the file in the active editor tab as a chip to the right of the slash button. Click = session toggle (strikethrough). Option `autoAddActiveFile` (master switch).
- **Selected lines:** the reference appends the line range (`@<path>#L<top>-<bottom>`), controlled via `includeSelectedLines`.
- Live update via `activeFile.refresh` on composer focus and window focus.
- Bridge message `activeFile { path, name, optionEnabled, enabled, lines }`.

### Fixed
- Settings read pipeline: explicit initial read per setting on package load.

---

## [0.1.1] – 2026-06-04

### Added
- **Extension logo:** Astrogator robot logo (astronaut robot, purple) in all sizes (16/20/24/32/90/200 px). ImageMoniker for the menu command and the tool window tab.
- **Settings window (`AstrogatorSettingsWindow`):** opened via gear → "Advanced options…". VS-themed (dark/light via `VsResourceKeys` styles). Save/Cancel semantics (Cancel/X discards, only Save persists).

### Changed
- **The prompt suggestion survives a restart.** The grey next-prompt suggestion in the empty input box is now kept with the chat, so it is still there after reopening Visual Studio or reloading the solution. It goes away once you send a prompt or dismiss it with Escape.
- **Settings rebuild:** Unified Settings in-proc API removed (service not available in VS 2026). Back to pure VSSDK + `WritableSettingsStore` (`AstrogatorSettingsStore`).
- Empty state: inline SVG robot replaced with the logo; wordmark → "Code Astrogator"; tagline → "// pre-flight check complete. where to, captain?".

---

## [0.1.0] – 2026-06-04

### Added
- **Permission hook phase 1:** in-process MCP server (`Core/McpPermissionBridge`, TcpListener HTTP) for `--permission-prompt-tool`. Interactive permission card in the chat with Allow/Deny. The card replaces the tool card with the same `tool_use_id`. Status transition: running → diff → Applied / Failed / Rejected. Collapsible with line numbers. Persisted as `role:"permission"`.
- **Persistent CLI mode** (opt-in, off by default): `ClaudePersistentProcessHost` — a single long-lived `claude -p --input-format stream-json` process instead of spawning per turn. In-place interrupt via `control_request`. The toggle takes effect live when idle.
- Tests: `PermissionBridgeTests`, `PersistentProcessHostTests`.

---

## [0.0.2] – 2026-06-03

### Added
- **Remote control:** button → QR code/link → Stop → session import. `Core/RemoteControlHost` + `CliSessionReader` (imports CLI sessions after Stop). QR code dependency-free via `WebUI/qr.js`.
- **Ctx meter** (later removed in 0.2.1): context usage of the current session, `/compact` click, near-limit coloring from 75% / 90%.
- **Dynamic slash menu:** command list from `system/init.slash_commands`; `/help` host-side (the CLI rejects it headless).
- **Copy context menu** (custom popover, `AreDefaultContextMenusEnabled=false`).
- **Ctrl+V:** file/image paste via `clipboard.paste` → the host reads the Windows clipboard, PNG under `%LocalAppData%\CodeAstrogator\pasted\`.
- `session.rename` (edit icon, rename modal, persisted via `SessionHistoryStore.Rename`).
- Limits `resets_at` tooltips on the S/W meters.
- `compact_boundary` evaluation (`post_tokens` → system note "Context compacted").

### Fixed
- Theme fix: `applyTheme` clears old inline vars before setting new ones (`removeProperty`).

---

## [0.0.1] – 2026-06-03

### Added
- Initial release: VSIX extension for Visual Studio 2026 with a WebView2-based chat tool window.
- Claude Code CLI integration (`claude -p --output-format stream-json`, prompt via stdin).
- NDJSON stream parser (`Core/NdjsonParser`, `ClaudeSessionService`).
- Session history (JSON, `%LocalAppData%\CodeAstrogator\history\`, 50 sessions, 400 messages per session).
- `--resume` robustness: session ID only when `num_turns > 0`; automatic retry on "No conversation found".
- 5 effort levels (`low` / `medium` / `high` / `xhigh` / `max`), ultracode keyword injection.
- `@` mention autocomplete (workspace file list, BFS, max 2000 entries).
- Extended thinking display (`thinking.start/delta/end`).
- Mock adapter for isolated browser tests (`WebUI/index.html`).
