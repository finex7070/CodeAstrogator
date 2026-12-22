using System;

namespace CodeAstrogator.Core
{
    /// <summary>What happens to a chat when the history is tidied up.</summary>
    internal enum ChatFate
    {
        Keep,
        /// <summary>From the history into the archive.</summary>
        Archive,
        /// <summary>Back into the history: it was taken out of the CLI's archive elsewhere.</summary>
        Unarchive,
        Delete,
    }

    /// <summary>
    /// Decides when a chat moves to the archive and when it is gone. The CLI is the authority: a chat it deleted goes here,
    /// too, and one archived in the terminal is archived here — see docs/NOTES.md ("Chat strip, history and archive").
    /// </summary>
    internal sealed class ChatLifetime
    {
        /// <summary>A transcript missing for a chat this young may just not be written yet.</summary>
        private static readonly TimeSpan MinAgeToDelete = TimeSpan.FromHours(1);

        private readonly CliTranscripts? _cli;
        private readonly bool _projectHasOthers;

        /// <param name="cli">What the CLI has; null = its folder is missing.</param>
        /// <param name="projectDirectory">The workspace's folder there; null = unknown.</param>
        public ChatLifetime(CliTranscripts? cli, string? projectDirectory, int archiveAfterDays, int deleteAfterDays)
        {
            _cli = cli;
            _projectHasOthers = cli?.HasAnyIn(projectDirectory) == true;
            DeleteAfterDays = deleteAfterDays;
            ArchiveAfterDays = archiveAfterDays;
        }

        public int ArchiveAfterDays { get; }
        public int DeleteAfterDays { get; }

        /// <summary>The CLI's folder was read and holds a chat we know. Without that a missing transcript says nothing — the
        /// folder may have moved, or belong to somebody else. Set by the caller, who knows all chats.</summary>
        public bool CliIsReliable { get; set; }

        public ChatFate Decide(string id, DateTime updatedAtUtc, bool hasCliSession, bool archived, bool inStrip, DateTime nowUtc)
        {
            var transcript = hasCliSession ? _cli?.Find(id) : null;
            // continued in a terminal → the transcript is newer than our copy
            var lastActivity = transcript != null && transcript.LastWriteUtc > updatedAtUtc ? transcript.LastWriteUtc : updatedAtUtc;
            var age = nowUtc - lastActivity;
            var expired = !ChatCleanupSettings.IsNever(DeleteAfterDays) && age > TimeSpan.FromDays(DeleteAfterDays);

            if (!hasCliSession)
            {
                if (expired)
                    return ChatFate.Delete; // no turn ever ran: the CLI never had it
            }
            else if (transcript == null && CliIsReliable && _cli!.IsComplete && age > MinAgeToDelete && (expired || _projectHasOthers))
            {
                return ChatFate.Delete;
            }

            var mark = transcript == null ? null : CliTranscripts.ReadArchiveMark(transcript);
            if (archived)
                return mark == false ? ChatFate.Unarchive : ChatFate.Keep;
            if (mark == true)
                return ChatFate.Archive;
            // a chat in the strip stays there, however old
            return !inStrip && ArchiveAfterDays > 0 && age > TimeSpan.FromDays(ArchiveAfterDays) ? ChatFate.Archive : ChatFate.Keep;
        }
    }
}
