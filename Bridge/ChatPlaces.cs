using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CodeAstrogator.Core;
using CodeAstrogator.Services;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Threading;
using Newtonsoft.Json.Linq;

namespace CodeAstrogator.Bridge
{
    /// <summary>
    /// Where a chat is: in the <b>strip</b> (header, one <see cref="ChatSession"/> each, at most <see cref="ChatStrip.Max"/>), in
    /// the <b>history</b> (<see cref="SessionHistoryStore"/>) or in the <b>archive</b> (<see cref="ArchiveStore"/>) — always exactly
    /// one of them. New and loaded chats go to the far left of the strip, the rightmost falls into the history, old ones move
    /// on to the archive. See docs/NOTES.md ("Chat strip, history and archive").
    /// </summary>
    internal sealed partial class WebViewBridge
    {
        private static readonly TimeSpan TidyUpAtMostEvery = TimeSpan.FromSeconds(30);
        private DateTime _chatsTidiedUtc = DateTime.MinValue;
        private int _tidyingUp;

        /// <summary>The page's messages about chats as a whole. False = something else.</summary>
        private bool HandleChatMessage(JObject msg)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var id = msg.Value<string>("id");
            var sessionId = msg.Value<string>("sessionId") ?? "";
            switch (msg.Value<string>("type"))
            {
                case "tab.select":
                    if (_tabs.FirstOrDefault(tab => tab.Id == id) is { } selected && selected != _active)
                        Select(selected, tellPage: false); // it has switched already
                    return true;
                case "chat.new":
                    HandleChatNew();
                    return true;
                case "chat.move":
                    HandleChatMove(id, msg.Value<string>("before"));
                    return true;
                case "chat.toHistory":
                    if (_tabs.FirstOrDefault(tab => tab.Id == id) is { } leaving && MayLeaveStrip(leaving))
                    {
                        TakeOutOfStrip(leaving);
                        SendSessionList();
                    }
                    return true;
                case "chat.archive": // a chat of the strip (id) or of the history (sessionId)
                    HandleChatArchive(id, sessionId);
                    return true;
                case "session.load": // from the history or the archive
                    HandleChatLoad(sessionId);
                    return true;
                case "session.listRequest":
                    SendSessionList();
                    TidyUpChats(force: false); // archived or deleted in a terminal meanwhile?
                    return true;
                case "session.search":
                    HandleSessionSearch(msg.Value<string>("query") ?? "");
                    return true;
                case "archive.listRequest":
                    SendArchiveList();
                    TidyUpChats(force: false);
                    return true;
                case "archive.search":
                    HandleArchiveSearch(msg.Value<string>("query") ?? "");
                    return true;
                case "archive.delete":
                    HandleArchiveDelete(sessionId);
                    return true;
                default:
                    return false;
            }
        }

        // ── strip ────────────────────────────────────────────────────────────

        /// <summary>Restores the strip the workspace was left with. "Restore last session" decides what is on screen: the chat
        /// that was, or a new one. Once per store; needs the page.</summary>
        private void RestoreOpenTabs()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (_openTabsRestored)
                return;
            _openTabsRestored = true;
            var restoreLast = _package.GetOptions().RestoreLastSession;
            List<string> ids;
            string? activeId;
            lock (_history)
            {
                _history.StripRestored = true;
                if (_tabs.Count != 1 || _tabs[0].IsBusy || _tabs[0].Record.Messages.Count > 0)
                    return;
                ids = _history.SavedOpenIds.ToList();
                activeId = _history.SavedActiveId;
                // from before 2.0.0: the latest chats fill the strip; an empty strip shows at least the last chat
                var fill = _history.IsFromOlderVersion ? ChatStrip.Max : ids.Count == 0 && restoreLast ? 1 : 0;
                foreach (var chat in _history.Enumerate())
                {
                    if (ids.Count >= fill)
                        break;
                    if (!ids.Contains(chat.Id, StringComparer.OrdinalIgnoreCase))
                        ids.Add(chat.Id);
                }
            }

            var blank = _tabs[0];
            foreach (var id in ids.Take(ChatStrip.Max))
            {
                var tab = AddTab();
                if (!tab.OpenChat(id, asItWasLeft: true)) // deleted meanwhile
                {
                    tab.Close();
                    _tabs.Remove(tab);
                }
            }
            if (restoreLast && _tabs.Count > 1)
            {
                blank.Close();
                _tabs.Remove(blank);
                _active = _tabs.FirstOrDefault(tab => string.Equals(tab.Record.Id, activeId, StringComparison.OrdinalIgnoreCase)) ?? _tabs[0];
            }
            else
            {
                _active = blank;
                PushOutOfStrip();
            }
        }

        /// <summary>Sends the strip and its chats: the active one completely, the others when they are selected.</summary>
        private void ShowWholeStrip()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            PostTabsState(); // first: the page creates the tabs the messages below go to
            _active.SendInitialSession(show: true);
            foreach (var tab in _tabs.Where(tab => tab != _active).ToList())
                tab.SendInitialSession(show: false);
        }

        /// <summary>host→web <c>tabs.state</c>: the chats of the strip, left to right, and the active one. Titles, status markers
        /// and contents come with the chats' own messages. How many of them fit is the page's business.</summary>
        private void PostTabsState()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            SyncStripOrder();
            Post(new JObject
            {
                ["type"] = "tabs.state",
                ["tabs"] = new JArray(_tabs.Select(tab => (JToken)new JObject { ["id"] = tab.Id })),
                ["activeId"] = _active.Id,
            });
        }

        /// <summary>The store saves the strip in this order.</summary>
        private void SyncStripOrder()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            lock (_history)
                _history.SetOpenOrder(_tabs.Select(tab => tab.Record));
        }

        private void Select(ChatSession tab, bool tellPage = true)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            _active = tab;
            if (tellPage)
                PostTabsState();
            tab.Show();
            tab.SendActiveFile(); // the active-file toggle is per chat
            SaveHistory();
        }

        /// <summary>web→host <c>chat.new</c>: a new chat at the far left. One that nobody has used yet is taken instead of
        /// lining up another "Untitled".</summary>
        private void HandleChatNew()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var tab = _tabs.FirstOrDefault(x => x.IsUnused);
            if (tab != null)
            {
                ChatStrip.MoveToLeft(_tabs, tab);
                Select(tab);
                return;
            }
            PutIntoStrip(AddTab());
            SendSessionList();
        }

        /// <summary>web→host <c>session.load</c>: a chat of the history or the archive goes to the far left of the strip. Never
        /// twice — two CLI processes must not resume the same session.</summary>
        private void HandleChatLoad(string sessionId)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (TabShowing(sessionId) is { } shown) // in the strip, but it did not fit
            {
                ChatStrip.MoveToLeft(_tabs, shown);
                Select(shown);
                return;
            }

            bool known, fromArchive = false;
            lock (_history)
            {
                known = _history.Find(sessionId) != null;
                if (!known)
                    known = fromArchive = _history.TakeFromArchive(sessionId) != null;
            }
            if (!known)
            {
                PostNotify("This chat no longer exists.", "warning", 6000);
                SendSessionList();
                SendArchiveList();
                return;
            }
            if (fromArchive)
                RunInBackground(() => ChatHousekeeping.Mark(CliTranscripts.Scan(), sessionId, archived: false));

            var unused = _tabs.Where(x => x.IsUnused).ToList();
            var tab = AddTab();
            tab.OpenChat(sessionId, asItWasLeft: false);
            foreach (var blank in unused) // the empty chat you came from — it makes room
            {
                blank.Close();
                _tabs.Remove(blank);
            }
            PutIntoStrip(tab);
            SendSessionList();
            if (fromArchive)
                SendArchiveList();
        }

        /// <summary>A chat that is not in the strip yet goes to its far left and is shown; what no longer fits falls out on
        /// the right.</summary>
        private void PutIntoStrip(ChatSession tab)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            ChatStrip.MoveToLeft(_tabs, tab);
            _active = tab;
            PushOutOfStrip();
            PostTabsState();
            tab.SendInitialSession(show: true);
            tab.SendActiveFile();
            SaveHistory();
        }

        private void PushOutOfStrip()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            foreach (var tab in ChatStrip.PushedOut(_tabs, tab => tab == _active || tab.IsInUse))
            {
                tab.Close();
                _tabs.Remove(tab);
            }
        }

        /// <summary>web→host <c>chat.move</c> (drag &amp; drop): in front of another chat, or to the far right.</summary>
        private void HandleChatMove(string? id, string? before)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var tab = _tabs.FirstOrDefault(x => x.Id == id);
            if (tab == null)
                return;
            ChatStrip.Move(_tabs, tab, _tabs.FirstOrDefault(x => x.Id == before));
            PostTabsState();
            SaveHistory();
        }

        /// <summary>A chat with Remote Control stays: the phone is still working in it. (The page asks before it takes out one that
        /// is working or has a review open.)</summary>
        private bool MayLeaveStrip(ChatSession tab)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!tab.Remote.IsActive)
                return true;
            PostNotify("End remote control first — this chat is still in use.", "warning", 6000);
            PostTabsState();
            return false;
        }

        /// <summary>The chat leaves the strip and is in the history now (an unused one is gone): its turn stops, its neighbor is
        /// shown. The strip never is empty.</summary>
        private void TakeOutOfStrip(ChatSession tab)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var index = _tabs.IndexOf(tab);
            tab.Close();
            _tabs.Remove(tab);
            if (_tabs.Count == 0)
            {
                PutIntoStrip(AddTab());
            }
            else if (tab == _active)
            {
                Select(_tabs[Math.Min(index, _tabs.Count - 1)]);
            }
            else
            {
                PostTabsState();
                SaveHistory();
            }
            CheckWorkspaceSwitch(); // a switch may have waited for this chat's turn
        }

        /// <summary>Why this chat cannot start Remote Control now; null = it can.</summary>
        internal string? RemoteLimitReached(ChatSession asking)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var running = _tabs.Where(tab => tab != asking && tab.Remote.IsActive).ToList();
            if (running.Count < ChatStrip.MaxRemote)
                return null;
            lock (_history)
                return "Remote control already runs in " + running.Count + " chats ("
                    + string.Join(", ", running.Select(tab => "\"" + tab.Record.Title + "\"")) + "). End it in one of them first.";
        }

        // ── history ──────────────────────────────────────────────────────────

        /// <summary>host→web <c>session.list</c>: every chat that is not archived. The page leaves out what the strip shows.</summary>
        private void SendSessionList()
        {
            JArray sessions;
            int archived;
            lock (_history)
            {
                sessions = _history.ToSessionList();
                archived = _history.Archive?.List().Count ?? 0;
            }
            Post(new JObject { ["type"] = "session.list", ["sessions"] = sessions, ["archived"] = archived });
        }

        /// <summary>web→host <c>session.search</c>: which chats contain the text? Off the UI thread — it reads every message.</summary>
        private void HandleSessionSearch(string query) => RunInBackground(() =>
        {
            var hits = new JArray();
            lock (_history)
            {
                foreach (var hit in _history.Search(query))
                    hits.Add(new JObject { ["id"] = hit.Id, ["snippet"] = hit.Snippet });
            }
            Post(new JObject { ["type"] = "session.matches", ["query"] = query, ["hits"] = hits });
        });

        // ── archive ──────────────────────────────────────────────────────────

        private void SendArchiveList()
        {
            JArray items;
            lock (_history)
            {
                items = new JArray((_history.Archive?.List() ?? Array.Empty<ArchivedChat>()).Select(chat => new JObject
                {
                    ["id"] = chat.Id,
                    ["title"] = chat.Title,
                    ["preview"] = chat.Preview,
                    ["updatedAt"] = chat.UpdatedAtUtc.ToString("o"),
                }));
            }
            Post(new JObject { ["type"] = "archive.list", ["sessions"] = items });
        }

        private void HandleArchiveSearch(string query)
        {
            ArchiveStore? archive;
            lock (_history)
                archive = _history.Archive;
            RunInBackground(() => // reads the chats' files — without the store lock, so nothing waits for it
            {
                var hits = new JArray((archive?.Search(query) ?? Array.Empty<(string Id, string Snippet)>())
                    .Select(hit => new JObject { ["id"] = hit.Id, ["snippet"] = hit.Snippet }));
                Post(new JObject { ["type"] = "archive.matches", ["query"] = query, ["hits"] = hits });
            });
        }

        private void HandleChatArchive(string? tabId, string sessionId)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var tab = tabId != null ? _tabs.FirstOrDefault(x => x.Id == tabId) : TabShowing(sessionId);
            if (tab != null)
            {
                if (!MayLeaveStrip(tab))
                    return;
                TakeOutOfStrip(tab);
                sessionId = tab.Record.Id;
            }
            RunInBackground(() =>
            {
                bool moved;
                lock (_history)
                using (DataLock.Take()) // at once: another window must not find it in both places
                {
                    _history.TakeOver();
                    moved = !ChatClaim.IsTakenElsewhere(sessionId) && _history.MoveToArchive(sessionId);
                    if (moved)
                        _history.Save();
                }
                if (moved)
                    ChatHousekeeping.Mark(CliTranscripts.Scan(), sessionId, archived: true);
                else if (tab == null)
                    PostNotify(ChatClaim.IsTakenElsewhere(sessionId)
                        ? "Claude is working in this chat in another window." : "This chat could not be moved to the archive.", "warning");
                SendSessionList();
                SendArchiveList();
            });
        }

        /// <summary>web→host <c>archive.delete</c> (confirmed in the page): the chat is gone everywhere — our copy, its checkpoints
        /// and Claude Code's transcript.</summary>
        private void HandleArchiveDelete(string sessionId)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var directory = _package.GetSolutionDirectory();
            var exe = ClaudeExecutableLocator.Locate(_package.GetOptions().ClaudeExecutablePath);
            RunInBackground(async () =>
            {
                string? problem;
                SessionRecord? deleted = null;
                if (exe != null && (await _remoteCli.ListSessionsAsync(exe, directory, _package.DisposalToken).ConfigureAwait(false))
                    .Any(s => string.Equals(s.SessionId, sessionId, StringComparison.OrdinalIgnoreCase) && !ClaudeBackgroundSessions.HasEnded(s)))
                {
                    problem = "This chat is still running in Claude Code (a terminal or remote control). End it there first.";
                }
                else
                {
                    var cli = CliTranscripts.Scan();
                    lock (_history)
                        problem = _history.Archive == null ? null : ChatHousekeeping.DeleteArchived(_history.Archive, cli, sessionId, out deleted);
                }
                if (problem != null)
                    PostNotify(problem, "warning");
                SendArchiveList();
                if (deleted != null)
                    await DeleteCheckpointsAsync(directory, new[] { deleted }).ConfigureAwait(false);
            });
        }

        private async Task DeleteCheckpointsAsync(string? directory, IReadOnlyCollection<SessionRecord> chats)
        {
            if (string.IsNullOrEmpty(directory) || chats.Count == 0)
                return;
            await _checkpoints.DeleteSnapshotsAsync(directory!, chats.Select(chat => chat.Id),
                chats.SelectMany(chat => chat.Messages).SelectMany(message => new[]
                {
                    message.Value<string>("checkpointSha"), message.Value<string>("checkpointPostSha"),
                }).Where(sha => sha != null).Select(sha => sha!)).ConfigureAwait(false);
        }

        // ── tidying up ───────────────────────────────────────────────────────

        /// <summary>Old chats into the archive, chats Claude Code has deleted out of here (see <see cref="ChatHousekeeping"/>). On
        /// a start, when a panel opens, when the periods change and once a day. Any thread.</summary>
#pragma warning disable VSTHRD010 // switches to the UI thread itself where needed
        private void TidyUpChats(bool force)
        {
            if (_disposed || (!force && DateTime.UtcNow - _chatsTidiedUtc < TidyUpAtMostEvery)
                || System.Threading.Interlocked.CompareExchange(ref _tidyingUp, 1, 0) != 0)
                return;
            _chatsTidiedUtc = DateTime.UtcNow;
            RunInBackground(async () =>
            {
                try
                {
                    await _package.JoinableTaskFactory.SwitchToMainThreadAsync();
                    var directory = _package.GetSolutionDirectory();
                    var archiveAfterDays = _package.GetOptions().ArchiveAfterDays;
                    await TaskScheduler.Default;

                    var deleteAfterDays = ChatCleanupSettings.Read(directory).EffectiveDays;
                    var cli = CliTranscripts.Scan();
                    var project = string.IsNullOrEmpty(directory) ? null : CliSessionReader.GetProjectDirectory(directory!, CliTranscripts.DefaultRoot);
                    ChatHousekeeping.Result result;
                    bool firstTime;
                    lock (_history)
                    {
                        if (!_history.StripRestored
                            || !string.Equals(_history.FilePath, SessionHistoryStore.GetHistoryPath(directory), StringComparison.OrdinalIgnoreCase))
                            return; // not up yet, or another workspace now: it comes again
                        firstTime = _history.IsFromOlderVersion;
                        result = ChatHousekeeping.Run(_history, cli, project,
                            ChatCleanupSettings.EffectiveArchiveDays(archiveAfterDays, deleteAfterDays), deleteAfterDays,
                            DateTime.UtcNow, RetentionService.CliKnowsOurChats);
                        if (firstTime)
                        {
                            _history.Save(); // in the new format, also when nothing was old
                            _history.UpgradeDone();
                        }
                    }

                    await _package.JoinableTaskFactory.SwitchToMainThreadAsync();
                    if (_disposed)
                        return;
                    foreach (var (id, fate) in result.InStrip)
                        ApplyToStrip(id, fate, result);
                    if (result.Changed)
                    {
                        SendSessionList();
                        SendArchiveList();
                    }
                    if (firstTime)
                        PostUpgradeNote(result, archiveAfterDays, deleteAfterDays);
                    await TaskScheduler.Default;
                    await DeleteCheckpointsAsync(directory, result.Deleted).ConfigureAwait(false);
                }
                finally
                {
                    System.Threading.Volatile.Write(ref _tidyingUp, 0);
                }
            });
        }

#pragma warning restore VSTHRD010

        /// <summary>A chat of the strip was archived or deleted in a terminal. The one on screen and those in use stay.</summary>
        private void ApplyToStrip(string sessionId, ChatFate fate, ChatHousekeeping.Result result)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var tab = TabShowing(sessionId);
            if (tab == null || tab == _active || tab.IsInUse)
                return;
            if (fate == ChatFate.Archive)
            {
                HandleChatArchive(tab.Id, sessionId);
                return;
            }
            var record = tab.Record;
            TakeOutOfStrip(tab);
            lock (_history)
                _history.Delete(record.Id);
            result.Deleted.Add(record);
            SaveHistory();
        }

        /// <summary>The first start with the strip: says where the chats went.</summary>
        private void PostUpgradeNote(ChatHousekeeping.Result result, int archiveAfterDays, int deleteAfterDays)
        {
            if (!result.Changed)
                return;
            var text = "New: your latest chats are in the header, older ones in the history.";
            if (result.Archived > 0)
                text += $" {result.Archived} chat{(result.Archived == 1 ? "" : "s")} without activity for more than "
                    + $"{ChatCleanupSettings.EffectiveArchiveDays(archiveAfterDays, deleteAfterDays)} days moved to the archive (the box next to the gear).";
            if (result.Deleted.Count > 0)
                text += $" {result.Deleted.Count} that Claude Code itself had already deleted {(result.Deleted.Count == 1 ? "is" : "are")} gone here, too"
                    + $" (it deletes after {deleteAfterDays} days). A backup of the old history is kept for 30 days: "
                    + SessionHistoryStore.BackupPath(_history.FilePath ?? "");
            PostNotify(text + " Both periods: gear → Advanced options → History & storage.", "info");
        }

        private void RunInBackground(Action work) => RunInBackground(() =>
        {
            work();
            return Task.CompletedTask;
        });

        private void RunInBackground(Func<Task> work)
        {
            _package.JoinableTaskFactory.RunAsync(async () =>
            {
                await TaskScheduler.Default;
                try
                {
                    await work().ConfigureAwait(false);
                }
                catch (Exception ex) when (!(ex is OperationCanceledException))
                {
                    PostNotify("The chats could not be updated: " + ex.Message);
                }
            }).Task.Forget();
        }
    }
}
