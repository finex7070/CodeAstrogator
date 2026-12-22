using System;
using System.IO;
using System.Linq;
using CodeAstrogator.Core;
using CodeAstrogator.Services;
using Newtonsoft.Json.Linq;
using Xunit;

namespace CodeAstrogator.Tests
{
    /// <summary>Archive, deletion and the rules between them. Everything runs in a temp folder with made-up chats — here
    /// is where data could get lost.</summary>
    public class ChatLifetimeTests : IDisposable
    {
        private static readonly DateTime Now = new DateTime(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc);
        private readonly string _root = Path.Combine(Path.GetTempPath(), "chat-life-" + Guid.NewGuid().ToString("n"));
        private string HistoryFile => Path.Combine(_root, "history", "abc.json");
        private string Projects => Path.Combine(_root, "claude", "projects");
        private string Project => Path.Combine(Projects, "C--SampleShop");

        public ChatLifetimeTests() => Directory.CreateDirectory(Path.GetDirectoryName(HistoryFile)!);

        public void Dispose() => Directory.Delete(_root, recursive: true);

        // ── helpers ──────────────────────────────────────────────────────────

        private static string NewId() => Guid.NewGuid().ToString("D");

        private static SessionRecord Fill(SessionRecord record, string id, int daysOld, string text = "Explain the parser", bool cli = true)
        {
            record.Id = id;
            record.Title = "Chat " + id.Substring(0, 4);
            record.HasCliSession = cli;
            record.UpdatedAtUtc = Now.AddDays(-daysOld);
            record.Messages.Add(new JObject { ["role"] = "user", ["id"] = NewId(), ["text"] = text });
            return record;
        }

        private static string AddClosed(SessionHistoryStore store, int daysOld, string text = "Explain the parser", bool cli = true)
        {
            var record = Fill(store.StartNew(), NewId(), daysOld, text, cli);
            store.Close(record);
            return record.Id;
        }

        /// <summary>The CLI's transcript of a session, last written so many days ago.</summary>
        private string AddTranscript(string id, int daysOld, string? project = null)
        {
            var dir = project ?? Project;
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, id + ".jsonl");
            File.WriteAllText(path, "{\"type\":\"user\"}\n");
            File.SetLastWriteTimeUtc(path, Now.AddDays(-daysOld));
            return path;
        }

        private string MarkFile(string id) => Path.Combine(Project, id, "archived.json");

        private void WriteMark(string id, bool archived)
        {
            Directory.CreateDirectory(Path.Combine(Project, id));
            File.WriteAllText(MarkFile(id), "{\"archived\":" + (archived ? "true" : "false") + ",\"at\":\"2026-12-20T10:00:00.000Z\",\"by\":\"sdk\"}");
        }

        private ChatHousekeeping.Result Run(SessionHistoryStore store, int archiveAfter = 7, int deleteAfter = 90) =>
            ChatHousekeeping.Run(store, CliTranscripts.Scan(Projects), Project, archiveAfter, deleteAfter, Now);

        // ── archive store ────────────────────────────────────────────────────

        [Fact]
        public void Archive_KeepsTheWholeChat_AndGivesItBack()
        {
            var store = SessionHistoryStore.LoadFrom(HistoryFile);
            var id = AddClosed(store, 3, "Where is the invoice total \"rounded\"?");
            store.Find(id)!.ContextTokens = 1234;

            Assert.True(store.MoveToArchive(id));
            store.Save();

            var reloaded = SessionHistoryStore.LoadFrom(HistoryFile);
            Assert.Null(reloaded.Find(id));
            Assert.True(reloaded.Contains(id));
            var listed = Assert.Single(reloaded.Archive!.List());
            Assert.Equal(id, listed.Id);
            Assert.Contains("invoice total", listed.Preview);

            var back = reloaded.TakeFromArchive(id)!;
            Assert.Equal(1234, back.ContextTokens);
            Assert.True(back.HasCliSession);
            Assert.Equal(Now.AddDays(-3), back.UpdatedAtUtc);
            Assert.Empty(reloaded.Archive.List());
            Assert.NotNull(SessionHistoryStore.LoadFrom(HistoryFile).Find(id)); // saved before it left the archive
        }

        [Fact]
        public void Archive_ThatCannotBeWritten_KeepsTheChatInTheHistory()
        {
            var store = SessionHistoryStore.LoadFrom(HistoryFile);
            var id = AddClosed(store, 3);
            File.WriteAllText(ArchiveStore.DirectoryFor(HistoryFile), "in the way");

            Assert.False(store.MoveToArchive(id));
            Assert.NotNull(store.Find(id));
        }

        [Fact]
        public void Archive_RepairsAMissingOrOutdatedIndex()
        {
            var store = SessionHistoryStore.LoadFrom(HistoryFile);
            var a = AddClosed(store, 3);
            var b = AddClosed(store, 4);
            store.MoveToArchive(a);
            store.MoveToArchive(b);
            var dir = ArchiveStore.DirectoryFor(HistoryFile);

            File.WriteAllText(Path.Combine(dir, "index.json"), "{ broken");
            Assert.Equal(new[] { a, b }, ArchiveStore.For(HistoryFile).List().Select(c => c.Id));

            File.Delete(Path.Combine(dir, ArchiveStore.FileNameFor(a))); // another VS window deleted it
            Assert.Equal(b, Assert.Single(ArchiveStore.For(HistoryFile).List()).Id);
        }

        [Fact]
        public void Archive_Search_FindsWhatWasWritten()
        {
            var store = SessionHistoryStore.LoadFrom(HistoryFile);
            var a = AddClosed(store, 3, "The path is C:\\shop\\orders and it says \"sold out\"");
            var b = AddClosed(store, 4, "Größe des Warenkorbs");
            store.MoveToArchive(a);
            store.MoveToArchive(b);
            var archive = store.Archive!;

            Assert.Equal(a, Assert.Single(archive.Search("SOLD OUT")).Id);
            Assert.Equal(a, Assert.Single(archive.Search("says \"sold")).Id);
            Assert.Equal(a, Assert.Single(archive.Search("shop\\orders")).Id);
            Assert.Equal(b, Assert.Single(archive.Search("größe")).Id);
            Assert.Empty(archive.Search("nothing like it"));
            Assert.Empty(archive.Search("o")); // too short
        }

        [Theory]
        [InlineData("..\\..\\evil")]
        [InlineData("a/b")]
        [InlineData("")]
        public void Archive_FileName_NeverLeavesTheFolder(string id)
        {
            var name = ArchiveStore.FileNameFor(id);
            Assert.Equal(name, Path.GetFileName(name));
            Assert.Matches("^x[0-9a-f]{40}\\.json$", name);
        }

        [Fact]
        public void ChatInBothPlaces_TheOneWorkedOnLastWins()
        {
            var store = SessionHistoryStore.LoadFrom(HistoryFile);
            var interrupted = AddClosed(store, 5);
            var continued = AddClosed(store, 5);
            store.Archive!.Put(store.Find(interrupted)!); // written there, but never removed here
            store.Archive.Put(store.Find(continued)!);
            store.Find(continued)!.UpdatedAtUtc = Now;
            store.Save();

            var reloaded = SessionHistoryStore.LoadFrom(HistoryFile);
            Assert.Null(reloaded.Find(interrupted));
            Assert.NotNull(reloaded.Find(continued));
            Assert.Equal(interrupted, Assert.Single(reloaded.Archive!.List()).Id);
        }

        [Fact]
        public void Import_OfAnArchivedChat_TakesItOut()
        {
            var store = SessionHistoryStore.LoadFrom(HistoryFile);
            var id = AddClosed(store, 5);
            store.Find(id)!.Title = "My title";
            store.MoveToArchive(id);

            var record = store.Import(id, "CLI title", new[] { new JObject { ["role"] = "user", ["text"] = "new" } }, Now);

            Assert.Equal("My title", record.Title);
            Assert.Empty(store.Archive!.List());
        }

        // ── saving before the strip is up ────────────────────────────────────

        [Fact]
        public void Save_BeforeTheStripIsRestored_KeepsItAsRead()
        {
            var store = SessionHistoryStore.LoadFrom(HistoryFile);
            var a = Fill(store.StartNew(), NewId(), 1).Id;
            var b = Fill(store.StartNew(), NewId(), 2).Id;
            store.Find(b)!.Mode = new JObject { ["effort"] = "low" };
            store.ActiveOpenId = b;
            store.Save();

            SessionHistoryStore.LoadFrom(HistoryFile).Save(); // the housekeeping, no panel yet

            var again = SessionHistoryStore.LoadFrom(HistoryFile);
            Assert.Equal(new[] { a, b }, again.SavedOpenIds);
            Assert.Equal(b, again.SavedActiveId);
            Assert.NotNull(again.Find(b)!.Mode);

            again.StripRestored = true; // the panel is up and shows nothing of it
            again.Save();
            Assert.Empty(SessionHistoryStore.LoadFrom(HistoryFile).SavedOpenIds);
        }

        [Fact]
        public void FileFromBefore2_IsKeptOnce_AndStaysOldUntilThePanelShowsIt()
        {
            var store = SessionHistoryStore.LoadFrom(HistoryFile);
            AddClosed(store, 1);
            store.Save();
            var root = JObject.Parse(File.ReadAllText(HistoryFile));
            root.Remove("format");
            File.WriteAllText(HistoryFile, root.ToString());

            var old = SessionHistoryStore.LoadFrom(HistoryFile);
            Assert.True(old.IsFromOlderVersion);
            Assert.True(File.Exists(SessionHistoryStore.BackupPath(HistoryFile)));

            old.Save();
            var swept = SessionHistoryStore.LoadFrom(HistoryFile);
            Assert.True(swept.IsFromOlderVersion);
            swept.StripRestored = true;
            swept.Save();
            Assert.False(SessionHistoryStore.LoadFrom(HistoryFile).IsFromOlderVersion);
        }

        // ── archiving by age, in step with the CLI ───────────────────────────

        [Fact]
        public void OldChats_GoToTheArchive_AndTheCliKnows()
        {
            var store = SessionHistoryStore.LoadFrom(HistoryFile);
            var recent = AddClosed(store, 6);
            var old = AddClosed(store, 8);
            AddTranscript(recent, 6);
            AddTranscript(old, 8);

            var result = Run(store);

            Assert.Equal(1, result.Archived);
            Assert.NotNull(store.Find(recent));
            Assert.Equal(old, Assert.Single(store.Archive!.List()).Id);
            Assert.True(JObject.Parse(File.ReadAllText(MarkFile(old))).Value<bool>("archived"));
            Assert.False(File.Exists(MarkFile(recent)));
            Assert.False(Run(store).Changed); // stable
        }

        [Fact]
        public void ChatContinuedInATerminal_IsNotOld()
        {
            var store = SessionHistoryStore.LoadFrom(HistoryFile);
            var id = AddClosed(store, 20);
            AddTranscript(id, 1);

            Assert.False(Run(store).Changed);
        }

        [Fact]
        public void ChatsInTheStrip_StayThere_HoweverOld()
        {
            var store = SessionHistoryStore.LoadFrom(HistoryFile);
            var id = Fill(store.StartNew(), NewId(), 60).Id;
            AddTranscript(id, 60);

            var result = Run(store);
            Assert.False(result.Changed);
            Assert.Empty(result.InStrip);
        }

        [Fact]
        public void ArchivedInTheTerminal_IsArchivedHere_AndTheOtherWayRound()
        {
            var store = SessionHistoryStore.LoadFrom(HistoryFile);
            var archivedThere = AddClosed(store, 1);
            var backThere = AddClosed(store, 1);
            var inStrip = Fill(store.StartNew(), NewId(), 1).Id;
            foreach (var id in new[] { archivedThere, backThere, inStrip })
                AddTranscript(id, 1);
            WriteMark(archivedThere, true);
            WriteMark(inStrip, true);
            store.MoveToArchive(backThere);
            WriteMark(backThere, false);

            var result = Run(store);

            Assert.Equal(1, result.Archived);
            Assert.Equal(1, result.Unarchived);
            Assert.NotNull(store.Find(backThere));
            Assert.Null(store.Find(archivedThere));
            Assert.Equal((inStrip, ChatFate.Archive), Assert.Single(result.InStrip)); // the panel decides
            Assert.NotNull(store.Find(inStrip));
        }

        [Fact]
        public void ArchiveMark_IsNotWrittenForAChatThatNeverWasArchived()
        {
            var id = NewId();
            AddTranscript(id, 1);
            var entry = CliTranscripts.Scan(Projects)!.Find(id)!;

            CliTranscripts.WriteArchiveMark(entry, false);
            Assert.False(Directory.Exists(entry.SessionDirectory));
            CliTranscripts.WriteArchiveMark(entry, true);
            CliTranscripts.WriteArchiveMark(entry, false);
            Assert.False(CliTranscripts.ReadArchiveMark(entry));
        }

        // ── deleting ─────────────────────────────────────────────────────────

        [Fact]
        public void WhatTheCliDeleted_IsDeletedHere_InTheHistoryAndTheArchive()
        {
            var store = SessionHistoryStore.LoadFrom(HistoryFile);
            var kept = AddClosed(store, 2);
            var gone = AddClosed(store, 3);
            var goneArchived = AddClosed(store, 40);
            var inStrip = Fill(store.StartNew(), NewId(), 3).Id;
            store.MoveToArchive(goneArchived);
            AddTranscript(kept, 2);

            var result = Run(store);

            Assert.Equal(new[] { gone, goneArchived }.OrderBy(x => x), result.Deleted.Select(r => r.Id).OrderBy(x => x));
            Assert.NotNull(store.Find(kept));
            Assert.Empty(store.Archive!.List());
            Assert.Equal((inStrip, ChatFate.Delete), Assert.Single(result.InStrip));
        }

        [Fact]
        public void NothingIsDeleted_WithoutEvidence()
        {
            var store = SessionHistoryStore.LoadFrom(HistoryFile);
            var id = AddClosed(store, 200);
            AddClosed(store, 3);

            // no projects folder at all (another CLAUDE_CONFIG_DIR, drive not ready)
            Assert.Empty(Run(store, archiveAfter: 0).Deleted);

            // there is one, but it knows none of our chats: not the one they came from
            AddTranscript(NewId(), 1);
            Assert.Empty(Run(store, archiveAfter: 0).Deleted);

            // it knows one, but the workspace's folder is not there: only what is older than the period goes
            AddTranscript(AddClosed(store, 1), 1, Path.Combine(Projects, "C--Elsewhere"));
            File.Delete(Directory.GetFiles(Project).Single());
            Assert.Equal(id, Assert.Single(Run(store, archiveAfter: 0).Deleted).Id);
        }

        [Fact]
        public void AFreshChat_IsNotDeleted_BecauseItsTranscriptIsNotThereYet()
        {
            var store = SessionHistoryStore.LoadFrom(HistoryFile);
            AddTranscript(AddClosed(store, 1), 1);
            var fresh = AddClosed(store, 0);
            store.Find(fresh)!.UpdatedAtUtc = Now.AddMinutes(-5);

            Assert.Empty(Run(store).Deleted);
        }

        [Fact]
        public void AMovedSession_IsFoundInItsOtherProjectFolder()
        {
            var store = SessionHistoryStore.LoadFrom(HistoryFile);
            AddTranscript(AddClosed(store, 1), 1);
            AddTranscript(AddClosed(store, 3), 3, Path.Combine(Projects, "C--SampleShop-worktree"));

            Assert.Empty(Run(store).Deleted);
        }

        [Fact]
        public void AChatTheCliStillHas_IsKept_EvenPastThePeriod()
        {
            var store = SessionHistoryStore.LoadFrom(HistoryFile);
            AddTranscript(AddClosed(store, 200), 200);
            Assert.Empty(Run(store, archiveAfter: 0).Deleted); // the CLI has not cleaned up yet
        }

        [Fact]
        public void ChatWithoutATurn_GoesByAge_ButNeverMeansNever()
        {
            var store = SessionHistoryStore.LoadFrom(HistoryFile);
            AddClosed(store, 4000, cli: false);
            Assert.Empty(Run(store, archiveAfter: 0, deleteAfter: ChatCleanupSettings.NeverDays).Deleted);
            Assert.Single(Run(store, archiveAfter: 0).Deleted);
        }

        [Fact]
        public void DeleteArchived_RemovesOurCopyAndTheClis()
        {
            var store = SessionHistoryStore.LoadFrom(HistoryFile);
            var id = AddClosed(store, 3);
            var other = AddClosed(store, 3);
            var transcript = AddTranscript(id, 3);
            var otherTranscript = AddTranscript(other, 3);
            WriteMark(id, true);
            store.MoveToArchive(id);

            var cli = CliTranscripts.Scan(Projects);
            using (new FileStream(transcript, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Assert.NotNull(ChatHousekeeping.DeleteArchived(store.Archive!, cli, id, out _));
                Assert.NotNull(store.Archive!.Find(id)); // in use: nothing is gone
            }
            Assert.Null(ChatHousekeeping.DeleteArchived(store.Archive!, cli, id, out var deleted));
            Assert.Equal(id, deleted!.Id);
            Assert.False(File.Exists(transcript));
            Assert.False(Directory.Exists(Path.Combine(Project, id)));
            Assert.True(File.Exists(otherTranscript));
            Assert.Empty(store.Archive!.List());
        }

        [Fact]
        public void CliDelete_IgnoresWhatIsNoSessionId()
        {
            AddTranscript(NewId(), 1);
            CliTranscripts.Scan(Projects)!.Delete("..\\C--SampleShop");
            Assert.Single(Directory.GetFiles(Project));
        }

        [Fact]
        public void Sweep_CleansClosedWorkspaces_ButLeavesTheirStripAndTheirFormat()
        {
            var store = SessionHistoryStore.LoadFrom(HistoryFile);
            var kept = Fill(store.StartNew(), NewId(), 1).Id;
            AddClosed(store, 200); // the CLI deleted it long ago
            var old = AddClosed(store, 60);
            store.ActiveOpenId = kept;
            store.Save();
            AddTranscript(kept, 1);
            AddTranscript(old, 60);
            var onlyArchive = Path.Combine(_root, "history", "def.json");
            var second = SessionHistoryStore.LoadFrom(onlyArchive);
            second.MoveToArchive(AddClosed(second, 300));

            ChatHousekeeping.SweepAll(Path.GetDirectoryName(HistoryFile)!, CliTranscripts.Scan(Projects), 90, Now);

            var swept = SessionHistoryStore.LoadFrom(HistoryFile);
            Assert.Equal(new[] { kept, old }, swept.ToSessionList().Select(s => s.Value<string>("id")));
            Assert.Equal(kept, Assert.Single(swept.SavedOpenIds));
            Assert.Equal(kept, swept.SavedActiveId);
            Assert.False(Directory.Exists(ArchiveStore.DirectoryFor(onlyArchive)));
            Assert.False(File.Exists(onlyArchive));
        }

        [Fact]
        public void Sweep_LeavesAFileFromBefore2_ToThePanelThatExplainsIt()
        {
            var store = SessionHistoryStore.LoadFrom(HistoryFile);
            AddTranscript(AddClosed(store, 1), 1);
            AddClosed(store, 200);
            store.Save();
            var root = JObject.Parse(File.ReadAllText(HistoryFile));
            root.Remove("format");
            File.WriteAllText(HistoryFile, root.ToString());

            Assert.True(ChatHousekeeping.SweepAll(Path.GetDirectoryName(HistoryFile)!, CliTranscripts.Scan(Projects), 90, Now));
            Assert.Equal(2, SessionHistoryStore.LoadFrom(HistoryFile).ToSessionList().Count);
        }

        // ── periods ──────────────────────────────────────────────────────────

        [Theory]
        [InlineData(7, 30, 7)]
        [InlineData(30, 30, 14)]     // must be shorter
        [InlineData(60, 14, 7)]
        [InlineData(0, 90, 60)]      // "never" only together with never deleting
        [InlineData(0, ChatCleanupSettings.NeverDays, 0)]
        [InlineData(180, ChatCleanupSettings.NeverDays, 180)]
        [InlineData(7, 2, 1)]
        [InlineData(7, 1, 0)]
        public void ArchivePeriod_IsAlwaysShorterThanTheDeletePeriod(int chosen, int delete, int expected) =>
            Assert.Equal(expected, ChatCleanupSettings.EffectiveArchiveDays(chosen, delete));

        [Fact]
        public void DeletePeriod_IsClaudeCodesOwnSetting()
        {
            var claude = Path.Combine(_root, "claude");
            var workspace = Path.Combine(_root, "shop");
            var managed = Path.Combine(_root, "managed.json");
            Directory.CreateDirectory(claude);
            Directory.CreateDirectory(Path.Combine(workspace, ".claude"));
            ChatCleanupSettings.State Read() => ChatCleanupSettings.Read(workspace, claude, managed);

            Assert.Equal(30, Read().EffectiveDays); // not set

            File.WriteAllText(Path.Combine(claude, "settings.json"), "{\"model\":\"opus\",\"cleanupPeriodDays\":0}");
            Assert.Equal(30, Read().EffectiveDays); // 0 is invalid for the CLI, too

            Assert.True(ChatCleanupSettings.WriteUser(60, claude));
            Assert.Equal(60, Read().UserDays);
            Assert.Equal("opus", JObject.Parse(File.ReadAllText(Path.Combine(claude, "settings.json"))).Value<string>("model"));

            File.WriteAllText(Path.Combine(workspace, ".claude", "settings.json"), "{\"cleanupPeriodDays\":14}");
            Assert.Equal("project", Read().OverrideScope);
            Assert.Equal(14, Read().EffectiveDays);
            File.WriteAllText(managed, "{\"cleanupPeriodDays\":365}");
            Assert.Equal("managed", Read().OverrideScope);

            File.WriteAllText(Path.Combine(claude, "settings.json"), "{ not json");
            Assert.False(ChatCleanupSettings.WriteUser(7, claude));
        }
    }

    public class ChatStripTests
    {
        private static System.Collections.Generic.List<string> Strip(string chats) => chats.Select(c => c.ToString()).ToList();

        [Fact]
        public void Move_PutsAChatInFrontOfAnother_OrToTheEnd()
        {
            var strip = Strip("abcd");
            ChatStrip.Move(strip, "d", "b");
            Assert.Equal("adbc", string.Concat(strip));
            ChatStrip.Move(strip, "a", null);
            Assert.Equal("dbca", string.Concat(strip));
            ChatStrip.Move(strip, "b", "b");
            Assert.Equal("dbca", string.Concat(strip));
            ChatStrip.MoveToLeft(strip, "a");
            Assert.Equal("adbc", string.Concat(strip));
            ChatStrip.MoveToLeft(strip, "n");
            Assert.Equal("nadbc", string.Concat(strip));
        }

        [Fact]
        public void PushedOut_TakesTheRightmostThatIsNotPinned()
        {
            Assert.Empty(ChatStrip.PushedOut(Strip("abc"), _ => false, 3));
            Assert.Equal(new[] { "d" }, ChatStrip.PushedOut(Strip("abcd"), _ => false, 3));
            Assert.Equal(new[] { "c" }, ChatStrip.PushedOut(Strip("abcd"), c => c == "d", 3));
            Assert.Empty(ChatStrip.PushedOut(Strip("abcd"), _ => true, 3)); // too many in use: the strip is longer
        }
    }
}
