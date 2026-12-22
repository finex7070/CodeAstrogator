using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CodeAstrogator.Core
{
    /// <summary>
    /// Shows live in the panel what happens in a Remote Control session: follows the CLI's transcript file and posts
    /// what changed as <c>transcript.mirror</c>. Driven by the 3 s status poll and by a file watcher, so an update
    /// arrives within a fraction of a second. Any thread — but <see cref="Update"/> reads and parses the whole file
    /// (it can be a hundred MB), so never call it on the UI thread.
    /// </summary>
    internal sealed class RemoteTranscriptMirror : IDisposable
    {
        private const int DebounceMs = 250;

        private readonly Action<JObject> _post;
        private readonly object _lock = new object();

        // all guarded by _lock
        private string? _projectDir;     // ~\.claude\projects\<munged cwd>; null = nothing to mirror
        private bool _fromStart;         // adopted session: the shown chat may be stale → mirror the first look too
        private DateTime _stamp;         // last-seen write time of the transcript
        private long _size;              // …and its size (several writes within one timestamp tick)
        private int _generation;         // counts up when the mirrored session changes: a result read before that is dropped
        private bool _running, _again;   // one pass at a time, reading outside the lock; a change meanwhile makes it run once more
        private string? _requestedId;    // the session the next pass looks at
        /// <summary>What the page shows of the transcript (one JSON string per message) → only changes are posted.
        /// Null = the page shows something else (rebuild on the next change).</summary>
        private List<string>? _sent;
        private FileSystemWatcher? _watcher;
        private string? _watchedFile;

        public RemoteTranscriptMirror(Action<JObject> post) => _post = post;

        /// <summary>A new remote session. <paramref name="fromStart"/>: the page may be behind already, so the current
        /// state is posted too — otherwise only what changes from now on.</summary>
        public void Begin(string? projectDir, bool fromStart)
        {
            Stop();
            lock (_lock)
            {
                _projectDir = projectDir;
                _fromStart = fromStart;
                _stamp = DateTime.MinValue;
                _size = 0;
            }
        }

        /// <summary>The session ended: nothing is posted from here on.</summary>
        public void Stop()
        {
            lock (_lock)
            {
                _watcher?.Dispose();
                _watcher = null;
                _watchedFile = null;
                _projectDir = null;
                _sent = null;
                _generation++;
            }
        }

        public void Dispose() => Stop();

        /// <summary>The page shows the chat's record now — the next change rebuilds the view from the transcript.</summary>
        public void PageReplaced()
        {
            lock (_lock)
                _sent = null;
        }

        /// <summary>Status poll: watches the session's file (its id may have changed) and brings the panel up to date.</summary>
        public void Follow(string? sessionId)
        {
            Watch(sessionId);
            Update(sessionId);
        }

        private void Watch(string? sessionId)
        {
            lock (_lock)
            {
                if (string.IsNullOrEmpty(sessionId) || _projectDir == null || !Directory.Exists(_projectDir))
                    return;
                var file = sessionId + ".jsonl";
                if (_watchedFile == file && _watcher != null)
                    return;
                _watcher?.Dispose();
                _watchedFile = file;
                try
                {
                    var watcher = new FileSystemWatcher(_projectDir, file)
                    {
                        NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size,
                    };
                    var debounce = new Timer(_ => Update(sessionId), null, Timeout.Infinite, Timeout.Infinite);
                    watcher.Changed += (_, __) =>
                    {
                        // a last event can still be on its way when the watcher goes — unhandled here it ends VS
                        try { debounce.Change(DebounceMs, Timeout.Infinite); }
                        catch (ObjectDisposedException) { }
                    };
                    watcher.Disposed += (_, __) => debounce.Dispose();
                    watcher.EnableRaisingEvents = true;
                    _watcher = watcher;
                }
                catch
                {
                    _watcher = null; // the 3 s poll still mirrors
                }
            }
        }

        /// <summary>Posts what changed in the session's transcript since the last look.</summary>
        public void Update(string? sessionId)
        {
            lock (_lock)
            {
                _requestedId = sessionId;
                _again = _running;
                if (_running)
                    return;
                _running = true;
            }
            while (true)
            {
                try { UpdateOnce(sessionId); }
                catch { /* best-effort; the full import still happens when the session ends */ }
                lock (_lock)
                {
                    if (!_again)
                    {
                        _running = false;
                        return;
                    }
                    _again = false;
                    sessionId = _requestedId;
                }
            }
        }

        private void UpdateOnce(string? sessionId)
        {
            string file;
            int generation;
            lock (_lock)
            {
                if (string.IsNullOrEmpty(sessionId) || _projectDir == null)
                    return;
                file = Path.Combine(_projectDir, sessionId + ".jsonl");
                var info = new FileInfo(file);
                if (!info.Exists)
                    return;
                generation = _generation;
                if (info.LastWriteTimeUtc <= _stamp && info.Length == _size)
                    return;
                var first = _stamp == DateTime.MinValue;
                _stamp = info.LastWriteTimeUtc;
                _size = info.Length;
                if (first && !_fromStart)
                    return; // the panel already shows this state — only mirror what changes from now on
            }
            var imported = CliSessionReader.ImportTranscript(file);
            if (imported == null)
                return;
            // Only what changed: the first message that differs from what the page has, and everything after it
            // (usually just the newest message, or a tool card whose result arrived). The first mirror rebuilds the
            // view — before it the page shows the chat's record, not this import.
            var current = imported.Messages.Select(m => m.ToString(Formatting.None)).ToList();
            lock (_lock)
            {
                if (generation != _generation)
                    return; // ended, or another session by now
                var from = 0;
                if (_sent != null)
                {
                    while (from < _sent.Count && from < current.Count && _sent[from] == current[from])
                        from++;
                    if (from == _sent.Count && from == current.Count)
                        return; // nothing new (e.g. only metadata lines were written)
                }
                var changed = new JArray();
                for (var i = from; i < imported.Messages.Count; i++)
                    changed.Add(imported.Messages[i].DeepClone());
                _post(new JObject
                {
                    ["type"] = "transcript.mirror",
                    ["sessionId"] = imported.SessionId,
                    ["title"] = imported.Title,
                    ["reset"] = _sent == null,
                    ["from"] = from,
                    ["messages"] = changed,
                });
                _sent = current;
            }
        }
    }
}
