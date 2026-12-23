using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CodeAstrogator.Core;
using CodeAstrogator.Options;
using CodeAstrogator.Services;
using CodeAstrogator.Standalone;
using Newtonsoft.Json.Linq;
using Xunit;

namespace CodeAstrogator.Tests
{
    /// <summary>Several windows (Visual Studio, the app) on the same data folder.</summary>
    public sealed class SharingTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "ca-sharing-" + Guid.NewGuid().ToString("n"));
        private string HistoryFile => Path.Combine(_dir, "history", "shop.json");

        public SharingTests() => Directory.CreateDirectory(Path.Combine(_dir, "history"));

        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private SessionHistoryStore Window()
        {
            var store = SessionHistoryStore.LoadFrom(HistoryFile);
            store.StripRestored = true;
            return store;
        }

        private static JObject Message(string text) => new JObject
        {
            ["role"] = "user", ["id"] = Guid.NewGuid().ToString("n"), ["text"] = text, ["ts"] = DateTime.UtcNow.ToString("o"),
        };

        private static SessionRecord Chat(SessionHistoryStore store, string text)
        {
            var record = store.StartNew();
            Say(record, text);
            record.Title = text;
            return record;
        }

        private static void Say(SessionRecord record, string text)
        {
            record.Messages.Add(Message(text));
            record.UpdatedAtUtc = DateTime.UtcNow;
        }

        private static string[] Titles(SessionHistoryStore store) => store.Enumerate().Select(x => x.Title).OrderBy(x => x).ToArray();
        private string[] Saved() => Titles(SessionHistoryStore.LoadFrom(HistoryFile));

        [Fact]
        public void New_chats_of_both_windows_survive()
        {
            var vs = Window();
            var app = Window();
            Chat(vs, "from vs");
            Assert.True(vs.Save());
            Chat(app, "from app");
            Assert.True(app.Save());
            Assert.Equal(new[] { "from app", "from vs" }, Saved());
            Assert.Equal(new[] { "from app", "from vs" }, Titles(app));
            Assert.True(vs.ChangedElsewhere);
            vs.TakeOver();
            Assert.True(vs.TakeOutsideChanges().List);
            Assert.False(vs.ChangedElsewhere);
            Assert.Equal(new[] { "from app", "from vs" }, Titles(vs));
        }

        [Fact]
        public void Saving_an_older_view_does_not_take_back_what_the_other_window_wrote()
        {
            var vs = Window();
            var chat = Chat(vs, "chat");
            Chat(vs, "other");
            vs.Save();
            var app = Window();
            var shown = app.Open(chat.Id)!;
            Say(chat, "second");
            chat.PromptSuggestion = "third?";
            vs.Save();
            app.Rename(app.Enumerate().Single(x => x.Title == "other").Id, "renamed");
            app.Save();

            var changes = app.TakeOutsideChanges();
            Assert.Same(shown, Assert.Single(changes.Updated)); // the tab's object, filled anew
            Assert.Equal(2, shown.Messages.Count);
            Assert.Equal("third?", shown.PromptSuggestion);
            var saved = SessionHistoryStore.LoadFrom(HistoryFile);
            Assert.Equal(2, saved.Find(chat.Id)!.Messages.Count);
            Assert.Equal(new[] { "chat", "renamed" }, Titles(saved));
        }

        [Fact]
        public void A_rewind_in_the_other_window_shortens_the_chat_here()
        {
            var vs = Window();
            var chat = Chat(vs, "chat");
            Say(chat, "second");
            vs.Save();
            var app = Window();
            chat.Messages.RemoveAt(1);
            vs.Save();
            app.Save();
            Assert.Single(app.Find(chat.Id)!.Messages);
            Assert.Single(SessionHistoryStore.LoadFrom(HistoryFile).Find(chat.Id)!.Messages);
        }

        [Fact]
        public void Changed_in_both_windows_the_later_one_wins()
        {
            var vs = Window();
            var chat = Chat(vs, "chat");
            vs.Save();
            var app = Window();
            Say(chat, "earlier");
            vs.Save();
            Say(app.Find(chat.Id)!, "later");
            app.Find(chat.Id)!.UpdatedAtUtc = DateTime.UtcNow.AddSeconds(5);
            app.Save();
            Assert.Equal("later", SessionHistoryStore.LoadFrom(HistoryFile).Find(chat.Id)!.Messages.Last().Value<string>("text"));
        }

        [Fact]
        public void A_chat_somebody_works_in_is_never_touched()
        {
            var vs = Window();
            var chat = Chat(vs, "chat");
            vs.Save();
            var app = Window();
            var working = app.Open(chat.Id)!;
            app.IsWorking = x => ReferenceEquals(x, working);
            Say(chat, "from vs");
            chat.UpdatedAtUtc = DateTime.UtcNow.AddMinutes(1);
            vs.Save();
            Say(working, "from app");
            app.Save();
            Assert.Empty(app.TakeOutsideChanges().Updated);
            Assert.Equal("from app", SessionHistoryStore.LoadFrom(HistoryFile).Find(chat.Id)!.Messages.Last().Value<string>("text"));
        }

        [Fact]
        public void Archived_in_one_window_it_leaves_the_other_and_does_not_come_back()
        {
            var vs = Window();
            var closed = Chat(vs, "closed");
            var onScreen = Chat(vs, "on screen");
            vs.Save();
            var app = Window();
            app.Open(onScreen.Id);
            Assert.True(vs.MoveToArchive(closed.Id));
            Assert.True(vs.MoveToArchive(onScreen.Id));
            vs.Save();

            app.Save();
            var changes = app.TakeOutsideChanges();
            Assert.Equal("on screen", Assert.Single(changes.Gone).Title);
            Assert.Null(app.Find(closed.Id));
            Assert.Empty(Saved());
            Assert.Equal(2, Window().Archive!.List().Count);

            Chat(app, "new");
            app.Save(); // still nothing new in the one on screen
            Assert.Equal(new[] { "new" }, Saved());
            app.Close(app.Find(onScreen.Id)!);
            Assert.Null(app.Find(onScreen.Id));
            Assert.Equal(2, Window().Archive!.List().Count);
        }

        [Fact]
        public void Archived_there_but_continued_here_it_is_in_the_history_again()
        {
            var vs = Window();
            var chat = Chat(vs, "chat");
            vs.Save();
            var app = Window();
            var shown = app.Open(chat.Id)!;
            vs.MoveToArchive(chat.Id);
            vs.Save();
            app.Save();
            Say(shown, "one more");
            app.Save();
            var saved = Window();
            Assert.Equal(2, saved.Find(chat.Id)!.Messages.Count);
            Assert.Empty(saved.Archive!.List()); // never in both places
        }

        [Fact]
        public void Taken_out_of_the_archive_it_shows_up_in_the_other_window()
        {
            var vs = Window();
            var chat = Chat(vs, "chat");
            vs.Save();
            vs.MoveToArchive(chat.Id);
            vs.Save();
            var app = Window();
            Assert.NotNull(vs.TakeFromArchive(chat.Id));
            app.TakeOver();
            Assert.Equal(new[] { "chat" }, Titles(app));
            app.Save();
            Assert.Equal(new[] { "chat" }, Saved());
        }

        [Fact]
        public void A_new_chat_that_gets_its_real_id_stays_one_chat()
        {
            var vs = Window();
            var chat = Chat(vs, "chat");
            vs.Save();
            var app = Window();
            var shown = app.Open(chat.Id)!;
            chat.Id = Guid.NewGuid().ToString();
            chat.HasCliSession = true;
            Say(chat, "answered");
            vs.Save();
            app.Save();
            Assert.Equal(chat.Id, shown.Id);
            Assert.Equal(2, shown.Messages.Count);
            Assert.Equal(new[] { "chat" }, Saved());
        }

        [Fact]
        public void An_old_version_that_overwrites_the_file_costs_no_chats()
        {
            var app = Window();
            var chat = Chat(app, "chat");
            app.Save();
            var old = JObject.Parse(File.ReadAllText(HistoryFile)); // what an extension 2.0.2 has in memory
            old["format"] = 2;
            Say(chat, "second");
            Chat(app, "newer");
            app.Save();
            Thread.Sleep(20);
            File.WriteAllText(HistoryFile, old.ToString());

            app.TakeOver();
            Assert.True(app.TakeOutsideChanges().ByOldVersion);
            app.Save();
            Assert.Equal(new[] { "chat", "newer" }, Saved());
            Assert.Equal(2, SessionHistoryStore.LoadFrom(HistoryFile).Find(chat.Id)!.Messages.Count);
        }

        [Fact]
        public void Nothing_new_is_not_written_again()
        {
            var vs = Window();
            Chat(vs, "chat");
            vs.Save();
            var before = File.GetLastWriteTimeUtc(HistoryFile);
            Thread.Sleep(30);
            Assert.True(vs.Save());
            Assert.Equal(before, File.GetLastWriteTimeUtc(HistoryFile));
            vs.Enumerate().First().Title = "other title";
            vs.Save();
            Assert.NotEqual(before, File.GetLastWriteTimeUtc(HistoryFile));
        }

        [Fact]
        public async Task Many_windows_at_once_lose_nothing()
        {
            var work = Enumerable.Range(0, 6).Select(window => Task.Run(() =>
            {
                var store = Window();
                for (var i = 0; i < 15; i++)
                {
                    Chat(store, window + "-" + i);
                    Assert.True(store.Save());
                }
            }));
            await Task.WhenAll(work);
            Assert.Equal(90, Saved().Length);
        }

        [Fact]
        public void A_claim_keeps_other_processes_out_until_it_ends()
        {
            var id = Guid.NewGuid().ToString();
            var name = @"Local\CodeAstrogator.Chat." + StableHash.Of(id);
            using (new EventWaitHandle(false, EventResetMode.ManualReset, name)) // another process has it
            {
                Assert.True(ChatClaim.IsTakenElsewhere(id));
                Assert.Null(ChatClaim.TryTake(id));
            }
            Assert.False(ChatClaim.IsTakenElsewhere(id));
            var first = ChatClaim.TryTake(id)!;
            var second = ChatClaim.TryTake(id)!; // the same window: fine
            Assert.False(ChatClaim.IsTakenElsewhere(id));
            first.Dispose();
            first.Dispose();
            Assert.True(EventWaitHandle.TryOpenExisting(name, out var held));
            held!.Dispose();
            second.Dispose();
            Assert.False(EventWaitHandle.TryOpenExisting(name, out _));
        }

        // ── settings ─────────────────────────────────────────────────────────

        private string SettingsFile(string name = "settings.json") => Path.Combine(_dir, name);

        [Fact]
        public void Settings_from_visual_studio_are_brought_over_once()
        {
            var visualStudio = new JsonSettingsBackend(SettingsFile("vs.json")); // stands in for VS's store
            var before = new AstrogatorSettingsStore(visualStudio);
            before.Write(new AstrogatorOptions { AccentColor = "#112233", AutoApprovePatterns = { "npm test" }, ChatFontScale = 120 });
            visualStudio.Refresh();
            var shared = new JsonSettingsBackend(SettingsFile());
            new AstrogatorSettingsStore(shared).Write(new AstrogatorOptions { AccentColor = "#000000", VerbosityString = "compact" }); // by the app

            SettingsImport.Run(visualStudio, shared);
            var options = new AstrogatorSettingsStore(shared).Read();
            Assert.Equal("#112233", options.AccentColor);
            Assert.Equal(120, options.ChatFontScale);
            Assert.Contains("npm test", options.AutoApprovePatterns);
            Assert.Equal("compact", options.VerbosityString);

            var store = new AstrogatorSettingsStore(shared);
            options = store.Read();
            options.AccentColor = "#445566";
            store.Write(options);
            SettingsImport.Run(visualStudio, shared);
            Assert.Equal("#445566", new AstrogatorSettingsStore(shared).Read().AccentColor);
        }

        [Fact]
        public void A_window_notices_settings_saved_by_another_one()
        {
            var vs = new AstrogatorSettingsStore(new JsonSettingsBackend(SettingsFile()));
            var app = new AstrogatorSettingsStore(new JsonSettingsBackend(SettingsFile()));
            var inVs = vs.Read();
            var inApp = app.Read();
            Assert.False(vs.ChangedElsewhere);
            inApp.AccentColor = "#112233";
            app.Write(inApp);
            Assert.False(app.ChangedElsewhere);
            Assert.True(vs.ChangedElsewhere);

            Thread.Sleep(20);
            inVs.VerbosityString = "compact";
            vs.Write(inVs); // an own change in between must not hide the other one
            Assert.True(vs.ChangedElsewhere);
            Assert.Equal("#112233", vs.Read().AccentColor);
            Assert.False(vs.ChangedElsewhere);
        }

        // ── the app's former folder ──────────────────────────────────────────

        [Fact]
        public void The_apps_former_folder_moves_in_and_goes_after_30_days()
        {
            var from = Path.Combine(_dir, "old");
            var to = Path.Combine(_dir, "new");
            foreach (var (folder, chats) in new[] { (from, new[] { "app 1", "app 2" }), (to, new[] { "vs" }) })
            {
                Directory.CreateDirectory(Path.Combine(folder, "history"));
                var store = SessionHistoryStore.LoadFrom(Path.Combine(folder, "history", "both.json"));
                foreach (var chat in chats)
                    Chat(store, chat);
                store.Save();
            }
            var only = SessionHistoryStore.LoadFrom(Path.Combine(from, "history", "only.json"));
            Assert.True(only.MoveToArchive(Chat(only, "archived").Id));
            Chat(only, "kept");
            only.Save();
            File.WriteAllText(Path.Combine(from, "settings.json"), "{}");
            File.WriteAllText(Path.Combine(to, "settings.json"), "{\"AccentColor\":\"#112233\"}");
            Directory.CreateDirectory(Path.Combine(from, "Checkpoints", "abc", ".git"));
            File.WriteAllText(Path.Combine(from, "Checkpoints", "abc", ".git", "HEAD"), "x");

            FormerDataFolder.MoveIn(from, to, DateTime.UtcNow);
            FormerDataFolder.MoveIn(from, to, DateTime.UtcNow); // only once
            Assert.Equal(new[] { "app 1", "app 2", "vs" }, Titles(SessionHistoryStore.LoadFrom(Path.Combine(to, "history", "both.json"))));
            var moved = SessionHistoryStore.LoadFrom(Path.Combine(to, "history", "only.json"));
            Assert.Contains("kept", Titles(moved));
            Assert.Equal("archived", moved.Archive!.List().Single().Title);
            Assert.Contains("#112233", File.ReadAllText(Path.Combine(to, "settings.json")));
            Assert.True(File.Exists(Path.Combine(to, "Checkpoints", "abc", ".git", "HEAD")));
            Assert.True(Directory.Exists(from));

            FormerDataFolder.MoveIn(from, to, DateTime.UtcNow.AddDays(31));
            Assert.False(Directory.Exists(from));
        }
    }
}
