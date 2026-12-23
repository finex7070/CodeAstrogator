using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CodeAstrogator.Core;

namespace CodeAstrogator.Services
{
    /// <summary>
    /// Tidies up a workspace's chats: old ones into the archive, gone what the CLI has deleted, the archive in step with the
    /// CLI's (rules: <see cref="ChatLifetime"/>). Runs when a history is loaded, when a panel opens and once a day.
    /// </summary>
    internal static class ChatHousekeeping
    {
        internal sealed class Result
        {
            public int Archived { get; set; }
            public int Unarchived { get; set; }
            /// <summary>The deleted chats: their checkpoints can go, too.</summary>
            public List<SessionRecord> Deleted { get; } = new List<SessionRecord>();
            /// <summary>Chats of the strip that should go to the archive / be deleted. The panel does it — it knows whether
            /// one is in use.</summary>
            public List<(string Id, ChatFate Fate)> InStrip { get; } = new List<(string, ChatFate)>();
            public bool Changed => Archived + Unarchived + Deleted.Count > 0;
        }

        /// <summary>Tidies up <paramref name="history"/> and saves it when something changed. Reads files — off the UI thread,
        /// under the store lock.</summary>
        /// <param name="projectDirectory">The workspace's folder in the CLI's projects; null = unknown.</param>
        /// <param name="knownElsewhere">Whether the CLI has any chat of another workspace (see
        /// <see cref="ChatLifetime.CliIsReliable"/>).</param>
        public static Result Run(SessionHistoryStore history, CliTranscripts? cli, string? projectDirectory,
            int archiveAfterDays, int deleteAfterDays, DateTime nowUtc, bool knownElsewhere = false)
        {
            using var moves = DataLock.Take(); // moving and saving at once — other windows use the same files
            history.TakeOver();
            var result = new Result();
            var chats = history.Enumerate().ToList();
            var archived = history.Archive?.List() ?? Array.Empty<ArchivedChat>();
            var lifetime = new ChatLifetime(cli, projectDirectory, archiveAfterDays, deleteAfterDays)
            {
                CliIsReliable = cli != null && (knownElsewhere
                    || chats.Any(chat => cli.Has(chat.Id)) || archived.Any(chat => cli.Has(chat.Id))),
            };

            foreach (var chat in chats)
            {
                var open = history.IsOpen(chat.Id);
                var fate = lifetime.Decide(chat.Id, chat.UpdatedAtUtc, chat.HasCliSession, archived: false, open, nowUtc);
                if (fate == ChatFate.Keep)
                    continue;
                if (open)
                {
                    result.InStrip.Add((chat.Id, fate));
                }
                else if (fate == ChatFate.Delete)
                {
                    history.Delete(chat.Id);
                    result.Deleted.Add(chat);
                }
                else if (history.MoveToArchive(chat.Id))
                {
                    Mark(cli, chat.Id, archived: true);
                    result.Archived++;
                }
            }

            foreach (var chat in archived)
            {
                var fate = lifetime.Decide(chat.Id, chat.UpdatedAtUtc, chat.HasCliSession, archived: true, inStrip: false, nowUtc);
                if (fate == ChatFate.Delete)
                {
                    var record = history.Archive!.Read(chat.Id) ?? new SessionRecord { Id = chat.Id };
                    if (history.Archive.Remove(chat.Id))
                        result.Deleted.Add(record);
                }
                else if (fate == ChatFate.Unarchive && history.TakeFromArchive(chat.Id) != null)
                {
                    result.Unarchived++;
                }
            }

            if (result.Changed)
                history.Save();
            return result;
        }

        /// <summary>Tells the CLI that a chat was archived / taken out again. No-op for a chat it does not have.</summary>
        public static void Mark(CliTranscripts? cli, string id, bool archived)
        {
            if (cli?.Find(id) is { } transcript)
                CliTranscripts.WriteArchiveMark(transcript, archived);
        }

        /// <summary>Deletes an archived chat for good: the CLI's transcript, then our copy (in this order — if the CLI's is in
        /// use, nothing is gone yet). Null = done, else what went wrong. The caller deletes the checkpoints.</summary>
        public static string? DeleteArchived(ArchiveStore archive, CliTranscripts? cli, string id, out SessionRecord? deleted)
        {
            deleted = null;
            var record = archive.Read(id);
            try
            {
                cli?.Delete(id);
            }
            catch (Exception ex)
            {
                return "Claude Code's copy of this chat could not be deleted: " + ex.Message;
            }
            if (!archive.Remove(id))
                return "The chat could not be deleted — its file is in use.";
            deleted = record ?? new SessionRecord { Id = id };
            return null;
        }

        /// <summary>The same for every workspace that is not open: only what is gone goes (archiving waits until the workspace
        /// is opened). True when the CLI has at least one of our chats. Background thread.</summary>
        public static bool SweepAll(string historyDirectory, CliTranscripts? cli, int deleteAfterDays, DateTime nowUtc)
        {
            if (!Directory.Exists(historyDirectory))
                return false;
            var paths = Directory.GetFiles(historyDirectory, "*.json")
                .Concat(Directory.GetDirectories(historyDirectory, "*.archive").Select(dir => Path.ChangeExtension(dir, ".json")))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            // one chat the CLI has is enough to know that we are looking at the right folder
            var known = cli != null && paths.Any(path =>
            {
                try
                {
                    var history = SessionHistoryStore.LoadFrom(path);
                    return history.Enumerate().Any(chat => cli.Has(chat.Id)) || history.Archive!.List().Any(chat => cli.Has(chat.Id));
                }
                catch
                {
                    return false;
                }
            });

            foreach (var path in paths)
            {
                try
                {
                    // the panel may be loading or saving this very file
                    using (DataLock.Take())
                    {
                        var history = SessionHistoryStore.LoadFrom(path);
                        if (history.IsFromOlderVersion)
                            continue; // opening it tidies up, and says so
                        var changed = Run(history, cli, projectDirectory: null, archiveAfterDays: 0, deleteAfterDays, nowUtc, known).Changed;
                        if (changed && !history.Enumerate().Any())
                            File.Delete(path);
                    }
                }
                catch
                {
                    // locked — next time
                }
            }
            return known;
        }
    }
}
