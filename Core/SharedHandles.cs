using System;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;

namespace CodeAstrogator.Core
{
    /// <summary>
    /// Named objects that every Code Astrogator of this user shares: Visual Studio windows and app windows work on the same
    /// data folder. They are open to the user explicitly, because a Visual Studio started as administrator would otherwise
    /// create them for administrators only. The system drops them with the last process that has them, also after a crash.
    /// </summary>
    internal static class SharedHandles
    {
        public static Mutex OpenMutex(string name)
        {
            var security = new MutexSecurity();
            security.AddAccessRule(new MutexAccessRule(Me, MutexRights.FullControl, AccessControlType.Allow));
#if NETFRAMEWORK
            return new Mutex(false, @"Local\CodeAstrogator." + name, out _, security);
#else
            return MutexAcl.Create(false, @"Local\CodeAstrogator." + name, out _, security);
#endif
        }

        public static EventWaitHandle OpenEvent(string name, out bool isNew)
        {
            var security = new EventWaitHandleSecurity();
            security.AddAccessRule(new EventWaitHandleAccessRule(Me, EventWaitHandleRights.FullControl, AccessControlType.Allow));
#if NETFRAMEWORK
            return new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\CodeAstrogator." + name, out isNew, security);
#else
            return EventWaitHandleAcl.Create(false, EventResetMode.ManualReset, @"Local\CodeAstrogator." + name, out isNew, security);
#endif
        }

        public static bool EventExists(string name)
        {
            try
            {
                if (!EventWaitHandle.TryOpenExisting(@"Local\CodeAstrogator." + name, out var found))
                    return false;
                found!.Dispose();
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                return true; // someone has it
            }
        }

        private static SecurityIdentifier Me
        {
            get
            {
                using var identity = WindowsIdentity.GetCurrent();
                return identity.User!;
            }
        }
    }
}
