using System;
using System.Collections.Concurrent;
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
    /// The same chats and settings in several windows — Visual Studio and the app share one data folder. Every two seconds
    /// this window looks whether another one has saved something and shows it. A chat in which Claude works belongs to that
    /// window meanwhile (<see cref="ChatClaim"/>); the others show it, but cannot send. See docs/NOTES.md ("One data folder").
    /// </summary>
    internal sealed partial class WebViewBridge
    {
        private const int SharingIntervalMs = 2000;
        private System.Threading.Timer? _sharingTimer;
        private int _sharing;
        private bool _oldVersionTold;

        // chats this window has a claim on (how many: a new one may start while the last one ends): what others have saved
        // never touches them
        private readonly ConcurrentDictionary<SessionRecord, int> _workingChats = new ConcurrentDictionary<SessionRecord, int>();

        private void StartSharing()
        {
            _history.IsWorking = chat => _workingChats.TryGetValue(chat, out var claims) && claims > 0;
#pragma warning disable VSTHRD010 // switches to the UI thread itself
            _sharingTimer = new System.Threading.Timer(_ => LookAround(), null, SharingIntervalMs, SharingIntervalMs);
#pragma warning restore VSTHRD010
        }

        private void LookAround()
        {
            if (_disposed || System.Threading.Interlocked.CompareExchange(ref _sharing, 1, 0) != 0)
                return;
            _package.JoinableTaskFactory.RunAsync(async () =>
            {
                try
                {
                    await TaskScheduler.Default;
                    if (_history.ChangedElsewhere)
                    {
                        lock (_history)
                            _history.TakeOver();
                    }
                    await _package.JoinableTaskFactory.SwitchToMainThreadAsync();
                    if (_disposed)
                        return;
                    _package.ReloadOptionsIfChanged();
                    if (!_uiReady)
                        return;
                    ApplyOutsideChanges();
                    foreach (var tab in _tabs.ToList())
                        tab.UpdateClaim();
                }
                finally
                {
                    System.Threading.Volatile.Write(ref _sharing, 0);
                }
            }).Task.Forget();
        }

        /// <summary>Shows what other windows have changed.</summary>
        private void ApplyOutsideChanges()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            SessionHistoryStore.OutsideChanges changes;
            lock (_history)
                changes = _history.TakeOutsideChanges();
            if (!changes.Any)
                return;
            foreach (var record in changes.Updated)
                _tabs.FirstOrDefault(tab => ReferenceEquals(tab.Record, record))?.ShowSavedElsewhere();
            foreach (var record in changes.Gone)
            {
                var tab = _tabs.FirstOrDefault(x => ReferenceEquals(x.Record, record));
                if (tab != null && tab != _active && !tab.IsInUse) // the one on screen stays there
                    TakeOutOfStrip(tab);
            }
            if (changes.List)
            {
                SendSessionList();
                SendArchiveList();
            }
            if (changes.ByOldVersion && !_oldVersionTold)
            {
                _oldVersionTold = true;
                PostNotify("An older Code Astrogator (2.0.2 or before) has this project open, too. It overwrites what this window saves — "
                    + "please update it or close it there.", "warning");
            }
        }

        internal sealed partial class ChatSession
        {
            private ChatClaim? _claim;
            private SessionRecord? _claimed;  // the record it was taken for
            private bool _wasIdle;            // on the last look
            private bool _elsewhere;          // Claude works on this chat in another window
            private bool _rewinding;          // files are being restored
            private int _reloads;             // how often the view was replaced by what another window has saved

            private bool WorksHere => _session.IsBusy || _rewinding || _deferredPrompt != null || _backgroundTaskList.Count > 0
                || _remote.IsActiveOrPending || _remote.IsStarting;

            /// <summary>This window wants to work in the chat now. First takes over what another one may just have saved in it.
            /// False when Claude is working in it in another window.</summary>
            private bool ClaimChat(bool quiet = false)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (_claim != null && ReferenceEquals(_claimed, _record))
                    return true;
                var claim = ChatClaim.TryTake(_record.Id);
                if (claim == null)
                {
                    SetElsewhere(true);
                    if (!quiet)
                        PostNotify("Claude is working in this chat in another window. You can continue here when it is done.", "warning", 8000);
                    return false;
                }
                lock (_history)
                {
                    if (_history.ChangedElsewhere)
                        _history.TakeOver();
                }
                _host.ApplyOutsideChanges();
                ReleaseClaim();
                _claim = claim;
                _claimed = _record;
                _host._workingChats.AddOrUpdate(_record, 1, (_, claims) => claims + 1);
                _wasIdle = false;
                SetElsewhere(false);
                return true;
            }

            bool IRemoteControlHost.ClaimChat(bool quiet)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                return ClaimChat(quiet);
            }

            /// <summary>Every two seconds: ends a claim that is no longer needed, and finds out about those of others.</summary>
            internal void UpdateClaim()
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (WorksHere)
                {
                    _wasIdle = false;
                    if (_claim == null || !ReferenceEquals(_claimed, _record))
                        ClaimChat(quiet: true);
                    else if (!string.Equals(_claim.ChatId, _record.Id, StringComparison.OrdinalIgnoreCase)
                        && ChatClaim.TryTake(_record.Id) is { } renamed) // Claude Code has given the new chat its id
                    {
                        _claim.Dispose();
                        _claim = renamed;
                    }
                    return;
                }
                if (_claim != null)
                {
                    // one round later: what follows a turn (checkpoint, titles) is saved by then
                    if (_wasIdle)
                        ReleaseClaim();
                    _wasIdle = true;
                    return;
                }
                SetElsewhere(ChatClaim.IsTakenElsewhere(_record.Id));
            }

            /// <summary>Saves the chat, then lets others work in it.</summary>
            private void ReleaseClaim()
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                var claim = _claim;
                var record = _claimed;
                if (claim == null || record == null)
                    return;
                _claim = null;
                _claimed = null;
                var host = _host;
                _package.JoinableTaskFactory.RunAsync(async () =>
                {
                    await TaskScheduler.Default;
                    try
                    {
                        lock (host._history)
                            host._history.Save();
                    }
                    finally
                    {
                        if (host._workingChats.AddOrUpdate(record, 0, (_, claims) => claims - 1) <= 0)
                            ((System.Collections.Generic.ICollection<System.Collections.Generic.KeyValuePair<SessionRecord, int>>)host._workingChats)
                                .Remove(new System.Collections.Generic.KeyValuePair<SessionRecord, int>(record, 0)); // unless it is in use again
                        claim.Dispose();
                    }
                }).Task.Forget();
            }

            private void SetElsewhere(bool elsewhere)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (_elsewhere == elsewhere)
                    return;
                _elsewhere = elsewhere;
                Post(new JObject { ["type"] = "chat.elsewhere", ["on"] = elsewhere });
                if (elsewhere)
                    return;
                _remote.AllowAdopt(); // the other window may have been closed while its remote session goes on
                _remote.TryAdopt();
            }

            /// <summary>Another window went on in this chat: attach to where it is now and show it.</summary>
            internal void ShowSavedElsewhere()
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (_session.IsBusy)
                    return;
                _reloads++;
                AttachToRecord(_record);
                if (this == _host._active)
                {
                    SendWholeSession();
                }
                else
                {
                    _transcriptShown = false;
                    SendSessionInit(transcriptFollows: true);
                }
            }

            /// <summary>Another window was faster: the prompt goes back into the input instead of being lost.</summary>
            private void ReturnPrompt(string text, JArray? attachments)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                SendWholeSession(); // the page has already shown it as sent
                if (text.Length > 0)
                    Post(new JObject { ["type"] = "composer.append", ["text"] = text });
                if (attachments is { Count: > 0 })
                    Post(new JObject { ["type"] = "attach.added", ["attachments"] = attachments.DeepClone() });
            }
        }
    }
}
