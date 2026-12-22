using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CodeAstrogator.Core.EditReview;
using Newtonsoft.Json.Linq;
using Xunit;

namespace CodeAstrogator.Tests
{
    /// <summary>"Review edits at end of turn": the list of changed files and what the user's decisions do to them.</summary>
    public sealed class TurnReviewsTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "ca-reviews-" + Guid.NewGuid().ToString("n"));
        private readonly FakeHost _host = new FakeHost();
        private readonly FakeEditor _editor = new FakeEditor();
        private readonly TurnReviews _reviews;

        public TurnReviewsTests()
        {
            Directory.CreateDirectory(_dir);
            _reviews = new TurnReviews(_host, _editor);
        }

        public void Dispose() => Directory.Delete(_dir, recursive: true);

        private string PathOf(string name) => Path.Combine(_dir, name);

        /// <summary>Claude writes a file, as the permission hook sees it: asked first, then written.</summary>
        private string Edit(string name, string? before, string after)
        {
            var path = PathOf(name);
            if (before != null)
                File.WriteAllText(path, before);
            _reviews.Capture("Write", new JObject { ["file_path"] = path, ["content"] = after });
            File.WriteAllText(path, after);
            return path;
        }

        private string[] LastList() =>
            _host.Posted.Last(m => m.Value<string>("type") == "editReview.turnList")["files"]!
                .Select(f => f.Value<string>("name")!).OrderBy(n => n).ToArray();

        private int Count(string type) => _host.Posted.Count(m => m.Value<string>("type") == type);

        [Fact]
        public void Turn_end_lists_changed_and_created_files_with_their_line_counts()
        {
            Edit("a.cs", "one\ntwo\n", "one\n2\nthree\n");
            Edit("new.cs", null, "x\n");
            Edit("same.cs", "same\n", "same\n");

            _reviews.BuildAndPost();

            Assert.Equal(new[] { "a.cs", "new.cs" }, LastList());
            var a = _host.Posted.Last()["files"]!.First(f => f.Value<string>("name") == "a.cs");
            Assert.Equal((2, 1), (a.Value<int>("added"), a.Value<int>("removed")));
            Assert.True(_reviews.HasPending);
            Assert.True(_reviews.Contains(PathOf("A.CS"))); // Windows paths
        }

        [Fact]
        public void Discard_all_restores_the_originals_and_deletes_created_files()
        {
            var a = Edit("a.cs", "one\n", "two\n");
            var created = Edit("new.cs", null, "x\n");
            _reviews.BuildAndPost();

            _reviews.DiscardAll();

            Assert.Equal("one\n", File.ReadAllText(a));
            Assert.False(File.Exists(created));
            Assert.False(_reviews.HasPending);
            Assert.Equal(1, Count("editReview.turnListClear"));
            Assert.Empty(_host.Errors);
        }

        [Fact]
        public void Discard_all_never_overwrites_a_file_that_was_edited_since()
        {
            var a = Edit("a.cs", "one\n", "two\n");
            var b = Edit("b.cs", "one\n", "two\n");
            _reviews.BuildAndPost();
            File.WriteAllText(a, "mine\n");

            _reviews.DiscardAll();

            Assert.Equal("mine\n", File.ReadAllText(a));
            Assert.Equal("one\n", File.ReadAllText(b));
            Assert.Equal(new[] { "a.cs" }, LastList()); // stays, with its current content
            Assert.Contains("a.cs was changed after the turn", Assert.Single(_host.Errors));

            _reviews.DiscardAll(); // seen and decided again
            Assert.Equal("one\n", File.ReadAllText(a));
            Assert.False(_reviews.HasPending);
        }

        [Fact]
        public void Keep_all_leaves_the_files_alone()
        {
            var a = Edit("a.cs", "one\n", "two\n");
            _reviews.BuildAndPost();

            _reviews.KeepAll();

            Assert.Equal("two\n", File.ReadAllText(a));
            Assert.False(_reviews.HasPending);
            Assert.Equal(new[] { a }, _editor.Closed);
        }

        [Fact]
        public void Nothing_is_written_while_a_turn_runs()
        {
            var a = Edit("a.cs", "one\n", "two\n");
            _reviews.BuildAndPost();
            _host.IsTurnRunning = true;

            _reviews.DiscardAll();
            _reviews.KeepAll();
            _reviews.Open(a);
            _reviews.Finish(a);

            Assert.Equal("two\n", File.ReadAllText(a));
            Assert.True(_reviews.HasPending);
            Assert.Equal(4, _host.Notes.Count);
            Assert.Empty(_editor.Opened);
        }

        [Fact]
        public void A_pending_file_is_compared_with_its_content_before_the_first_turn()
        {
            var a = Edit("a.cs", "one\n", "two\n");
            _reviews.BuildAndPost();

            _reviews.BeginTurn();
            Assert.Equal(new[] { a }, _editor.Closed); // its editor is read-only during a review
            Edit("a.cs", null, "three\n");
            Edit("b.cs", "b\n", "c\n");
            _reviews.BuildAndPost();
            Assert.Equal(new[] { "a.cs", "b.cs" }, LastList());

            _reviews.DiscardAll();
            Assert.Equal("one\n", File.ReadAllText(a));
        }

        [Fact]
        public void A_decided_file_gets_a_fresh_baseline_in_the_next_turn()
        {
            var a = Edit("a.cs", "one\n", "two\n");
            _reviews.BuildAndPost();
            _reviews.KeepAll();

            _reviews.BeginTurn();
            Edit("a.cs", null, "three\n");
            _reviews.BuildAndPost();
            _reviews.DiscardAll();

            Assert.Equal("two\n", File.ReadAllText(a));
        }

        [Fact]
        public void Finish_waits_until_every_change_is_decided_and_writes_the_accepted_ones()
        {
            var a = Edit("a.cs", "one\nkeep\ntwo\n", "1\nkeep\n2\n");
            _reviews.BuildAndPost();
            _reviews.Open(a);
            var hunks = _editor.Opened[a].Hunks;
            Assert.Equal(2, hunks.Count);

            _reviews.Finish(a);
            Assert.True(_reviews.HasPending); // nothing decided yet

            hunks[0].State = HunkState.Accepted;
            hunks[1].State = HunkState.Rejected;
            _reviews.Finish(a);

            Assert.Equal("1\nkeep\ntwo\n", File.ReadAllText(a));
            Assert.False(_reviews.HasPending);
            Assert.Equal(1, Count("editReview.turnFileDone"));
        }

        [Fact]
        public void A_file_open_in_the_review_is_written_through_the_editor_and_stays_listed_when_that_fails()
        {
            var a = Edit("a.cs", "one\n", "two\n");
            _reviews.BuildAndPost();
            _editor.Reviewing.Add(a);
            _editor.CommitError = "save refused";

            _reviews.DiscardAll();
            Assert.Equal("two\n", File.ReadAllText(a));
            Assert.Contains("save refused", Assert.Single(_host.Errors));
            Assert.True(_reviews.HasPending);

            _editor.CommitError = null;
            _reviews.DiscardAll();
            Assert.Equal(new[] { a, a }, _editor.Committed);
            Assert.False(_reviews.HasPending);
        }

        [Fact]
        public void An_edit_that_already_landed_is_never_reviewed()
        {
            var path = PathOf("a.cs");
            File.WriteAllText(path, "new\n"); // the write won the race against the snapshot
            _reviews.Capture("Edit", new JObject { ["file_path"] = path, ["old_string"] = "old", ["new_string"] = "new" });

            _reviews.BuildAndPost();

            Assert.False(_reviews.HasPending);
            Assert.Contains("baseline was not readable", Assert.Single(_host.Notes));
            _reviews.DiscardAll();
            Assert.Equal("new\n", File.ReadAllText(path));
        }

        [Fact]
        public void A_file_in_another_tabs_list_stays_there()
        {
            var a = Edit("a.cs", "one\n", "two\n");
            _host.Elsewhere.Add(a);

            _reviews.BuildAndPost();

            Assert.False(_reviews.HasPending);
            Assert.Contains("another tab", Assert.Single(_host.Notes));
        }

        [Fact]
        public void A_file_edited_back_to_the_original_leaves_the_list()
        {
            var a = Edit("a.cs", "one\n", "two\n");
            _reviews.BuildAndPost();
            File.WriteAllText(a, "one\n");

            _reviews.Open(a);

            Assert.False(_reviews.HasPending);
            Assert.Empty(_editor.Opened);
            Assert.Equal(1, Count("editReview.turnListClear"));
        }

        private sealed class FakeHost : ITurnReviewHost
        {
            public readonly List<JObject> Posted = new List<JObject>();
            public readonly List<string> Notes = new List<string>();
            public readonly List<string> Errors = new List<string>();
            public readonly HashSet<string> Elsewhere = new HashSet<string>();
            public bool IsTurnRunning { get; set; }
            public bool IsReviewedElsewhere(string path) => Elsewhere.Contains(path);
            public void Post(JObject message) => Posted.Add(message);
            public void Note(string text) => Notes.Add(text);
            public void Error(string text) => Errors.Add(text);
        }

        private sealed class FakeEditor : ITurnReviewEditor
        {
            public readonly HashSet<string> Reviewing = new HashSet<string>();
            public readonly Dictionary<string, EditReviewSession> Opened = new Dictionary<string, EditReviewSession>();
            public readonly List<string> Closed = new List<string>();
            public readonly List<string> Committed = new List<string>();
            public string? CommitError;

            public bool IsReviewing(string path) => Reviewing.Contains(path);
            public void OpenForPath(string path, EditReviewSession review, string text, Action onDecided, Action onStateChanged) =>
                Opened[path] = review;
            public void AttachIfOpen(string path, EditReviewSession review, string text, Action onDecided, Action onStateChanged) { }
            public bool CommitPath(string path, string? finalText, TurnFileContent baseline, out string? error)
            {
                Committed.Add(path);
                error = CommitError;
                return error == null;
            }
            public void CloseTurnReviews(IEnumerable<string> paths) => Closed.AddRange(paths);
        }
    }
}
