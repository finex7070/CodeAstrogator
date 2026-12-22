using System;
using System.Collections.Generic;
using System.Linq;

namespace CodeAstrogator.Core
{
    /// <summary>
    /// The order of the chats in the header. New and loaded chats go to the far left, everything else moves one to the right,
    /// and what no longer fits falls into the history. Nothing else reorders by itself.
    /// </summary>
    internal static class ChatStrip
    {
        /// <summary>At most this many chats are in the strip (fewer are visible in a narrow panel).</summary>
        public const int Max = 10;

        /// <summary>At most this many chats run Remote Control at once: each is a CLI process that also outlives VS.</summary>
        public const int MaxRemote = 3;

        /// <summary>Moves (or inserts) a chat in front of <paramref name="before"/>; null = to the far right.</summary>
        public static void Move<T>(List<T> strip, T chat, T? before) where T : class
        {
            if (ReferenceEquals(chat, before))
                return;
            strip.Remove(chat);
            var at = before == null ? -1 : strip.IndexOf(before);
            strip.Insert(at < 0 ? strip.Count : at, chat);
        }

        public static void MoveToLeft<T>(List<T> strip, T chat) where T : class
        {
            strip.Remove(chat);
            strip.Insert(0, chat);
        }

        /// <summary>The chats that have to go so that <paramref name="max"/> remain: from the right, skipping the pinned
        /// ones (busy, waiting, on screen, …). Fewer when too many are pinned — the strip is longer then.</summary>
        public static IReadOnlyList<T> PushedOut<T>(IReadOnlyList<T> strip, Func<T, bool> isPinned, int max = Max) =>
            strip.Reverse().Where(chat => !isPinned(chat)).Take(Math.Max(0, strip.Count - max)).ToList();
    }
}
