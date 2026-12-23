using System;
using System.Threading;

namespace CodeAstrogator.Standalone
{
    /// <summary>
    /// One window per folder: two on the same folder would save the same chat history over each other. The window that
    /// has the folder waits on a named event; whoever wants to open it again signals that event instead.
    /// </summary>
    internal sealed class FolderClaim : IDisposable
    {
        private readonly EventWaitHandle _signal;
        private readonly RegisteredWaitHandle _wait;

        private FolderClaim(EventWaitHandle signal, Action onActivate)
        {
            _signal = signal;
            _wait = ThreadPool.RegisterWaitForSingleObject(signal, (_, _) => onActivate(), null, Timeout.Infinite, executeOnlyOnce: false);
        }

        /// <summary>Null when another window has the folder.</summary>
        /// <param name="callOther">Ask that window to come to the front.</param>
        /// <param name="onActivate">Someone else wants this folder (thread pool).</param>
        public static FolderClaim? TryTake(string folder, bool callOther, Action onActivate)
        {
            var signal = new EventWaitHandle(false, EventResetMode.AutoReset,
                @"Local\CodeAstrogator.Folder." + StableHash.Of(folder), out var isNew);
            if (isNew)
                return new FolderClaim(signal, onActivate);
            if (callOther)
                signal.Set();
            signal.Dispose();
            return null;
        }

        public void Dispose()
        {
            _wait.Unregister(null);
            _signal.Dispose();
        }
    }
}
