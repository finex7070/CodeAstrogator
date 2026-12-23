using System;
using System.Collections.Generic;
using System.Threading;

namespace CodeAstrogator.Core
{
    /// <summary>
    /// "Claude is working in this chat here." Two CLI processes must not continue the same conversation, and the chat can be
    /// open in several windows (Visual Studio, the app). Held from the prompt until the turn, its background tasks or the
    /// remote session have ended and the chat is saved. Ends with the process at the latest.
    /// </summary>
    internal sealed class ChatClaim : IDisposable
    {
        private sealed class Held
        {
            public EventWaitHandle Handle = null!;
            public int Count;
        }

        // of this process; taking one twice is fine (a chat left the strip and came back before the first claim ended)
        private static readonly Dictionary<string, Held> Mine = new Dictionary<string, Held>();
        private readonly string _name;
        private bool _released;

        private ChatClaim(string chatId, string name)
        {
            ChatId = chatId;
            _name = name;
        }

        public string ChatId { get; }

        /// <summary>Null when another process has the chat.</summary>
        public static ChatClaim? TryTake(string chatId)
        {
            var name = NameOf(chatId);
            lock (Mine)
            {
                if (Mine.TryGetValue(name, out var held))
                {
                    held.Count++;
                    return new ChatClaim(chatId, name);
                }
                for (var attempt = 1; attempt <= 3; attempt++)
                {
                    try
                    {
                        var handle = SharedHandles.OpenEvent(name, out var isNew);
                        if (isNew)
                        {
                            Mine[name] = new Held { Handle = handle, Count = 1 };
                            return new ChatClaim(chatId, name);
                        }
                        handle.Dispose();
                    }
                    catch (UnauthorizedAccessException)
                    {
                        return null;
                    }
                    Thread.Sleep(10); // it may only have been someone's look at it
                }
                return null;
            }
        }

        public static bool IsTakenElsewhere(string chatId)
        {
            var name = NameOf(chatId);
            lock (Mine)
                return !Mine.ContainsKey(name) && SharedHandles.EventExists(name);
        }

        private static string NameOf(string chatId) => "Chat." + StableHash.Of(chatId);

        public void Dispose()
        {
            lock (Mine)
            {
                if (_released)
                    return;
                _released = true;
                var held = Mine[_name];
                if (--held.Count > 0)
                    return;
                Mine.Remove(_name);
                held.Handle.Dispose();
            }
        }
    }
}
