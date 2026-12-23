using System;
using System.Threading;
using CodeAstrogator.Core;

namespace CodeAstrogator.Standalone
{
    /// <summary>
    /// One app window per folder: opening a folder that has a window already brings that window to the front. The window that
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

        /// <summary>Null when another window has the folder; that one then comes to the front.</summary>
        /// <param name="onActivate">Someone else wants this folder (thread pool).</param>
        public static FolderClaim? TryTake(string folder, Action onActivate)
        {
#if DEBUG
            if (!AppInfo.IsApp)
                folder += "?vs"; // see Program: Visual Studio does not take part in this
#endif
            var signal = new EventWaitHandle(false, EventResetMode.AutoReset,
                @"Local\CodeAstrogator.Folder." + StableHash.Of(folder), out var isNew);
            if (isNew)
                return new FolderClaim(signal, onActivate);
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
