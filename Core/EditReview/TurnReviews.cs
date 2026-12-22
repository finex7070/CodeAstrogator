using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace CodeAstrogator.Core.EditReview
{
    /// <summary>What <see cref="TurnReviews"/> needs from its chat tab.</summary>
    internal interface ITurnReviewHost : IChatTab
    {
        /// <summary>Another tab already has this file in its review list. Any thread.</summary>
        bool IsReviewedElsewhere(string path);
    }

    /// <summary>The in-editor side of the review (<c>Services/EditReviewController</c>). UI thread, unless noted.</summary>
    internal interface ITurnReviewEditor
    {
        /// <summary>The file is open in a review: its result goes through the editor buffer, not straight to disk.</summary>
        bool IsReviewing(string path);

        /// <summary>Opens the file with the inline review. Throws when no editor view can be had.</summary>
        void OpenForPath(string path, EditReviewSession review, string reviewedText, Action onDecided, Action onStateChanged);

        /// <summary>Attaches the inline review when the file is open already. Any thread.</summary>
        void AttachIfOpen(string path, EditReviewSession review, string reviewedText, Action onDecided, Action onStateChanged);

        /// <summary>Writes the result through the buffer and ends the review; <paramref name="finalText"/> null = the
        /// exact original. False + <paramref name="error"/> when the result is not on disk.</summary>
        bool CommitPath(string path, string? finalText, TurnFileContent baseline, out string? error);

        /// <summary>Cancels the open reviews of these paths. Any thread.</summary>
        void CloseTurnReviews(IEnumerable<string> paths);
    }

    /// <summary>
    /// "Review edits at end of turn" (opt-in, acceptEdits) of one chat tab: remembers each file's content before Claude
    /// first touches it, builds the changed-files list when the turn ends, and writes back what the user decided.
    /// Free of UI and VS types; the tab and the editor come in through <see cref="ITurnReviewHost"/> and
    /// <see cref="ITurnReviewEditor"/>. The actions run on the UI thread, <see cref="Capture"/> on the MCP thread,
    /// <see cref="BuildAndPost"/> on either.
    /// </summary>
    internal sealed class TurnReviews
    {
        private sealed class TurnReview
        {
            public EditReviewSession Session = null!;
            public TurnFileContent Baseline = TurnFileContent.Missing; // before Claude first touched it (revert target)
            public TurnFileContent Current = TurnFileContent.Missing;  // what the review was built from — unchanged ⇒ reuse it
        }

        private readonly ITurnReviewHost _host;
        private readonly ITurnReviewEditor _editor;

        // All three are guarded by _lock (written from the MCP/stream background threads,
        // read/mutated on the UI thread). Baselines accumulate during a turn; the reviews are built at
        // turn end and persist until every file is decided or "Keep all"/"Discard all". Further prompts
        // are allowed meanwhile: the baselines of still-pending files are kept, so the next turn's edits
        // join the same list, each file still compared against its content before Claude first touched it.
        private readonly object _lock = new object();
        // path → pre-turn file content (Missing = a file created this turn). First-touch capture only.
        private readonly Dictionary<string, TurnFileContent> _baselines
            = new Dictionary<string, TurnFileContent>(StringComparer.OrdinalIgnoreCase);
        // paths whose pristine content couldn't be snapshotted reliably (read failed / lost the write
        // race) — never reviewed, so a bad read can't become a revert-to-empty target.
        private readonly HashSet<string> _skipped
            = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // path → the cumulative review built at turn end (present ⇒ the next prompt is gated).
        private readonly Dictionary<string, TurnReview> _pending
            = new Dictionary<string, TurnReview>(StringComparer.OrdinalIgnoreCase);

        public TurnReviews(ITurnReviewHost host, ITurnReviewEditor editor)
        {
            _host = host;
            _editor = editor;
        }

        /// <summary>Files wait for the user's decision.</summary>
        public bool HasPending
        {
            get
            {
                lock (_lock)
                    return _pending.Count > 0;
            }
        }

        /// <summary>Snapshots a file's pristine (pre-turn) content the FIRST time it is edited this turn.
        /// Runs on the MCP background thread while the CLI is blocked on our reply, so the read is
        /// guaranteed to happen before the write lands. A file we can't snapshot reliably (unreadable, or
        /// an Edit/MultiEdit whose old_string isn't in the read content ⇒ the write already landed) is
        /// recorded as "skip" and never reviewed — so a bad read can't become a revert-to-empty target.</summary>
        public void Capture(string toolName, JObject input)
        {
            var path = input.Value<string>("file_path");
            if (string.IsNullOrEmpty(path))
                return;
            lock (_lock)
            {
                if (_baselines.ContainsKey(path!) || _skipped.Contains(path!))
                    return; // first-touch only
                try
                {
                    var content = TurnFileContent.Read(path!); // Missing = a file created this turn
                    if (content.Exists && !BaselineMatchesEdit(toolName, input, content.Text))
                    {
                        _skipped.Add(path!); // lost the write race → don't trust this as pristine
                        return;
                    }
                    _baselines[path!] = content;
                }
                catch { _skipped.Add(path!); }
            }
        }

        /// <summary>For Edit/MultiEdit the pristine file must still contain the first old_string; if not,
        /// the write already landed and the read is post-edit. Write replaces the whole file → always ok.</summary>
        private static bool BaselineMatchesEdit(string toolName, JObject input, string content)
        {
            string Norm(string s) => s.Replace("\r\n", "\n").Replace("\r", "\n");
            var c = Norm(content);
            if (toolName == "Edit")
            {
                var os = input.Value<string>("old_string") ?? "";
                return os.Length == 0 || c.IndexOf(Norm(os), StringComparison.Ordinal) >= 0;
            }
            if (toolName == "MultiEdit")
            {
                var first = (input["edits"] as JArray)?.FirstOrDefault() as JObject;
                var os = first?.Value<string>("old_string") ?? "";
                return os.Length == 0 || c.IndexOf(Norm(os), StringComparison.Ordinal) >= 0;
            }
            return true; // Write
        }

        /// <summary>Builds the cumulative per-file review from the captured baselines vs. the current disk content and
        /// posts the changed-files list above the composer. Called at turn end (and on stop). Idempotent. Any thread:
        /// it reads files and posts; the editor marshals itself.</summary>
        public void BuildAndPost()
        {
            // Snapshot the state under the lock; the notes are posted outside it (the host takes the
            // history lock, and nesting the two in one order only would be a trap for later edits).
            Dictionary<string, TurnFileContent>? baselines = null;
            int skipped;
            lock (_lock)
            {
                skipped = _skipped.Count;
                if (_baselines.Count > 0)
                    baselines = new Dictionary<string, TurnFileContent>(_baselines, StringComparer.OrdinalIgnoreCase);
            }
            if (skipped > 0)
                PostBaselineSkipNote(skipped);
            if (baselines == null)
                return;

            var files = new JArray();
            var built = new Dictionary<string, TurnReview>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, TurnReview> previous;
            lock (_lock)
                previous = new Dictionary<string, TurnReview>(_pending, StringComparer.OrdinalIgnoreCase);
            var otherTabs = 0;
            foreach (var kv in baselines)
            {
                var path = kv.Key;
                var baseline = kv.Value;
                // Another tab already reviews this file (both changed it): one review per file — a second one
                // would revert to ITS baseline and wipe the other tab's edits. It stays in that tab's list.
                if (_host.IsReviewedElsewhere(path))
                {
                    otherTabs++;
                    continue;
                }
                TurnFileContent current;
                try { current = TurnFileContent.Read(path); }
                catch { continue; } // unreadable now → skip

                // Still pending from an earlier turn and untouched since: keep that review as it is (with
                // the decisions already made in the editor).
                if (previous.TryGetValue(path, out var earlier) && earlier.Current.SameBytes(current))
                {
                    built[path] = earlier;
                    files.Add(FileEntry(path, earlier.Session));
                    continue;
                }

                var review = BuildReview(path, baseline, current);
                if (review == null) continue; // deleted again, or edited back to identical → drop

                built[path] = review;
                files.Add(FileEntry(path, review.Session));
            }

            lock (_lock)
            {
                _pending.Clear();
                foreach (var kv in built)
                    _pending[kv.Key] = kv.Value;
            }
            if (otherTabs > 0)
                _host.Note(otherTabs == 1
                    ? "1 changed file is already in another tab's review list — review it there."
                    : otherTabs + " changed files are already in another tab's review list — review them there.");
            if (files.Count == 0)
            {
                // a carried-over list whose files all ended up unchanged (edited back) → empty it
                if (previous.Count > 0)
                    _host.Post(new JObject { ["type"] = "editReview.turnListClear" });
                return;
            }
            _host.Post(new JObject { ["type"] = "editReview.turnList", ["files"] = files });

            // Any changed file that's ALREADY open gets its inline review attached immediately, so the
            // green/red diff shows without the user having to click the chip first (files not open are
            // attached on demand when their chip is clicked). AttachIfOpen marshals to the UI thread
            // internally, so this is safe from the session-event background thread; the callbacks come on the UI thread.
            foreach (var kv in built)
                _editor.AttachIfOpen(kv.Key, kv.Value.Session, kv.Value.Current.Text, () => Commit(kv.Key), () => PostFileState(kv.Key));
        }

        /// <summary>Models a file's change as a Write (old = baseline, new = current disk content). Null when there is
        /// nothing to review: the file is gone, or its text is the baseline's again.</summary>
        private static TurnReview? BuildReview(string path, TurnFileContent baseline, TurnFileContent current)
        {
            if (!current.Exists)
                return null;
            try
            {
                var input = new JObject { ["file_path"] = path, ["content"] = current.Text };
                var session = EditReviewSession.Build("Write", input, () => baseline.Text);
                return session.HasHunks
                    ? new TurnReview { Session = session, Baseline = baseline, Current = current }
                    : null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>The file was edited after the turn: rebuilds its pending review from what is on disk now (decisions
        /// made so far are void), or drops it when nothing is left to review. Returns the review to use; null =
        /// dropped or unreadable. No-op while the file is unchanged. UI thread.</summary>
        private TurnReview? RefreshIfChanged(string path, out bool changed)
        {
            changed = false;
            TurnReview? review;
            lock (_lock)
                _pending.TryGetValue(path, out review);
            if (review == null)
                return null;
            TurnFileContent current;
            try { current = TurnFileContent.Read(path); }
            catch { return review; } // unreadable right now — writing it back reports that
            if (current.SameBytes(review.Current))
                return review;
            changed = true;
            var fresh = BuildReview(path, review.Baseline, current);
            lock (_lock)
            {
                if (fresh != null)
                {
                    _pending[path] = fresh;
                }
                else
                {
                    _pending.Remove(path);
                    _baselines.Remove(path);
                }
            }
            return fresh;
        }

        /// <summary>Posts the changed-files list as it is now — or its removal when no file is left. UI thread.</summary>
        private void PostListState()
        {
            if (HasPending)
                Repost();
            else
                _host.Post(new JObject { ["type"] = "editReview.turnListClear" });
        }

        /// <summary>Writes one reviewed file's result: through the editor buffer when its review is open, else straight
        /// to disk. <paramref name="finalText"/> null = everything rejected, the exact original. False (and a line in
        /// <paramref name="problems"/>) when nothing was written — the file must stay in the list then. UI thread.</summary>
        private bool TryWriteBack(string path, TurnReview review, string? finalText, List<string> problems)
        {
            var name = Path.GetFileName(path);
            string? error;
            if (_editor.IsReviewing(path))
            {
                if (_editor.CommitPath(path, finalText, review.Baseline, out error))
                    return true;
                problems.Add(name + ": " + error);
                return false;
            }
            switch (TurnFileRevert.Apply(path, review.Baseline, review.Current, finalText, out error))
            {
                case TurnRevertOutcome.Done:
                    return true;
                case TurnRevertOutcome.ChangedSince:
                    // never overwrite what was edited since — show it, and let the user decide again
                    if (RefreshIfChanged(path, out _) == null)
                        return true; // gone, or back to the original already
                    problems.Add(name + " was changed after the turn, so nothing was written. Its review now shows the current content — check it and try again.");
                    return false;
                default:
                    problems.Add(name + ": " + error);
                    return false;
            }
        }

        /// <summary>Re-posts the pending changed-files list after a WebView reload so the UI (and the gate)
        /// survive the reload. No-op when nothing is pending.</summary>
        public void Repost()
        {
            JArray files;
            lock (_lock)
            {
                if (_pending.Count == 0)
                    return;
                files = new JArray();
                foreach (var kv in _pending)
                    files.Add(FileEntry(kv.Key, kv.Value.Session));
            }
            _host.Post(new JObject { ["type"] = "editReview.turnList", ["files"] = files });
        }

        /// <summary>Builds a changed-files list entry with the still-open added/removed line counts (a file
        /// leaves the list only when fully reviewed, so every listed file's hunks are still pending).</summary>
        private static JObject FileEntry(string path, EditReviewSession session)
        {
            int added = 0, removed = 0;
            foreach (var h in session.Hunks)
            {
                added += h.AddedLines.Count;
                removed += h.DeletedLines.Count;
            }
            return new JObject
            {
                ["path"] = path,
                ["name"] = Path.GetFileName(path),
                ["added"] = added,
                ["removed"] = removed,
                ["allDecided"] = session.AllDecided, // chip's Finish button is enabled only when true
            };
        }

        /// <summary>Reports files whose pristine content could not be captured (the write had already
        /// landed, or the read failed). Those are deliberately never reviewed — reverting against an
        /// untrustworthy baseline would destroy content — but staying quiet about it made the feature
        /// look broken instead of partial.</summary>
        private void PostBaselineSkipNote(int skipped) =>
            _host.Note(skipped == 1
                ? "1 changed file could not be reviewed: its pre-edit baseline was not readable."
                : skipped + " changed files could not be reviewed: their pre-edit baselines were not readable.");

        /// <summary>A new prompt starts. Without a pending review everything starts fresh (as before). With one,
        /// the pending files keep their baselines — this turn's edits are captured first-touch for the other
        /// files and the list is rebuilt cumulatively at turn end. Open in-editor reviews are closed first:
        /// they lock the buffer read-only, and Claude may edit those very files now (the reviews themselves
        /// stay, with their decisions, and are re-attached at turn end). UI thread.</summary>
        public void BeginTurn()
        {
            bool pending;
            lock (_lock)
            {
                pending = _pending.Count > 0;
                _skipped.Clear();
                if (!pending)
                {
                    _baselines.Clear();
                }
                else
                {
                    // only the still-pending files carry their baseline over; anything else (decided,
                    // edited back to identical) gets a fresh first-touch baseline if Claude edits it again
                    foreach (var path in _baselines.Keys.Where(p => !_pending.ContainsKey(p)).ToList())
                        _baselines.Remove(path);
                }
            }
            if (pending)
                CloseEditors();
        }

        /// <summary>The review actions (open/finish/keep/discard) rewrite files — not while a turn may be
        /// editing them. The WebUI greys them out meanwhile; this is the authoritative half.</summary>
        private bool ActionBlocked()
        {
            if (!_host.IsTurnRunning)
                return false;
            _host.Note("Wait until the turn has finished before reviewing the changed files.");
            return true;
        }

        /// <summary>Clears all captured baselines and pending reviews (session change, Keep/Discard all).</summary>
        public void Clear()
        {
            lock (_lock)
            {
                _baselines.Clear();
                _skipped.Clear();
                _pending.Clear();
            }
        }

        /// <summary>web→host editReview.openTurnFile: open the changed file in the in-editor review with the
        /// pre-turn baseline swapped in (read-only) and per-hunk Accept/Reject. UI thread.</summary>
        public void Open(string path)
        {
            if (ActionBlocked())
                return;
            // a file open in the review is locked; any other may have been edited since the turn
            var changed = false;
            TurnReview? review;
            if (_editor.IsReviewing(path!))
            {
                lock (_lock)
                    _pending.TryGetValue(path ?? "", out review);
            }
            else
            {
                review = RefreshIfChanged(path ?? "", out changed);
            }
            if (changed)
                PostListState();
            if (review == null)
                return; // stale (already decided / cleared), or edited back to the original
            try { _editor.OpenForPath(path!, review.Session, review.Current.Text, () => Commit(path!), () => PostFileState(path!)); }
            catch (Exception ex) { _host.Error("Could not open the changed file for review: " + ex.Message); }
        }

        /// <summary>web→host editReview.finishTurnFile: the user pressed Finish (editor toolbar or the chat
        /// chip) to complete a file whose every change is decided → commit it and drop it from the list.
        /// Ignored unless every hunk is decided (the chip's button is disabled until then anyway). UI thread.</summary>
        public void Finish(string path)
        {
            if (ActionBlocked())
                return;
            TurnReview? review;
            lock (_lock)
                _pending.TryGetValue(path ?? "", out review);
            if (review == null || !review.Session.AllDecided)
                return;
            Commit(path!);
        }

        /// <summary>Re-posts one file's "all changes decided?" flag so the chat chip can enable/disable its
        /// Finish button. Fired by the adorner on every decide/reset (via the onStateChanged callback).</summary>
        private void PostFileState(string path)
        {
            bool allDecided;
            lock (_lock)
            {
                if (!_pending.TryGetValue(path ?? "", out var review))
                    return;
                allDecided = review.Session.AllDecided;
            }
            _host.Post(new JObject { ["type"] = "editReview.turnFileState", ["path"] = path, ["allDecided"] = allDecided });
        }

        /// <summary>Called by the editor once every hunk of a post-turn file is decided:
        /// writes the accepted/rejected reconstruction to disk (or deletes a fully-rejected new file),
        /// drops the file from the list, and unblocks the composer once the list is empty. UI thread.</summary>
        private void Commit(string path)
        {
            TurnReview? review;
            lock (_lock)
                _pending.TryGetValue(path ?? "", out review);
            if (review == null)
                return;

            var updated = review.Session.BuildUpdatedInput(); // Write → { content }; null = all rejected
            var problems = new List<string>();
            if (!TryWriteBack(path!, review, updated != null ? updated.Value<string>("content") ?? "" : null, problems))
            {
                _host.Error(problems[0]);
                PostListState();
                return; // stays in the list
            }

            lock (_lock)
            {
                _pending.Remove(path!);
                // decided — a later edit (e.g. a follow-up turn) needs a fresh first-touch baseline
                _baselines.Remove(path!);
            }
            _host.Post(new JObject { ["type"] = "editReview.turnFileDone", ["path"] = path });
        }

        /// <summary>web→host editReview.keepAll: accept every changed file as-is (no disk changes), close any
        /// open review, and clear the list + gate.</summary>
        public void KeepAll()
        {
            if (ActionBlocked())
                return;
            CloseEditors(); // restore any open review buffers to the applied content
            Clear();
            _host.Post(new JObject { ["type"] = "editReview.turnListClear" });
        }

        /// <summary>web→host editReview.discardAll: revert every changed file to its pre-turn baseline
        /// (delete files created this turn), then clear the list + gate. Files currently open in a review go
        /// through the controller (buffer + save); the rest are written to disk directly.</summary>
        public void DiscardAll()
        {
            if (ActionBlocked())
                return;
            List<KeyValuePair<string, TurnReview>> items;
            lock (_lock)
                items = _pending.ToList();
            var problems = new List<string>();
            foreach (var kv in items)
            {
                if (!TryWriteBack(kv.Key, kv.Value, null, problems))
                    continue; // not reverted → it stays in the list
                lock (_lock)
                {
                    _pending.Remove(kv.Key);
                    _baselines.Remove(kv.Key);
                }
            }
            if (problems.Count == 0)
                Clear();
            else
                _host.Error((problems.Count == 1 ? "1 file was not reverted — " : problems.Count + " files were not reverted — ")
                    + string.Join(" · ", problems));
            PostListState();
        }

        /// <summary>True when <paramref name="path"/> is in this tab's pending end-of-turn review.</summary>
        public bool Contains(string path)
        {
            lock (_lock)
                return _pending.ContainsKey(path ?? "");
        }

        /// <summary>Cancels this tab's open in-editor end-of-turn reviews (never another tab's).</summary>
        public void CloseEditors()
        {
            List<string> paths;
            lock (_lock)
                paths = _pending.Keys.ToList();
            if (paths.Count > 0)
                _editor.CloseTurnReviews(paths);
        }
    }
}
