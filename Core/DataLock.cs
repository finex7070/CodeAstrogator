using System;
using System.Threading;

namespace CodeAstrogator.Core
{
    /// <summary>
    /// One at a time on the chat files (history and archive) — in this process and across all others that share the data
    /// folder. Reentrant. Keep it short: read, merge, write.
    /// </summary>
    internal static class DataLock
    {
        private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
        private static readonly object Gate = new object();
        private static int _depth;
        private static Mutex? _mutex;
        private static string? _name;
        private static bool _owned;

        public static IDisposable Take()
        {
            Monitor.Enter(Gate);
            try
            {
                if (_depth == 0)
                    _owned = WaitForOthers();
                _depth++;
                return new Holder();
            }
            catch
            {
                Monitor.Exit(Gate);
                throw;
            }
        }

        /// <summary>False when it is not to be had: another process hangs. Going on is the smaller evil then — files are
        /// swapped in as a whole, and a save merges with what is there.</summary>
        private static bool WaitForOthers()
        {
            try
            {
                var name = "Data." + StableHash.Of(AppInfo.DataDir);
                if (_mutex == null || _name != name)
                {
                    _mutex?.Dispose();
                    _mutex = SharedHandles.OpenMutex(name);
                    _name = name;
                }
                return _mutex.WaitOne(Patience);
            }
            catch (AbandonedMutexException)
            {
                return true; // the other process died; its files are whole
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        private sealed class Holder : IDisposable
        {
            private bool _done;

            public void Dispose()
            {
                if (_done)
                    return;
                _done = true;
                if (--_depth == 0 && _owned)
                {
                    _owned = false;
                    _mutex!.ReleaseMutex();
                }
                Monitor.Exit(Gate);
            }
        }
    }
}
