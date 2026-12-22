using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using CodeAstrogator.Core;
using Xunit;

namespace CodeAstrogator.Tests
{
    /// <summary>
    /// End-to-end tests for the shadow-repo checkpoints against a real <c>git</c> in a temp workspace.
    /// When git isn't on PATH the tests return early (the feature is disabled in that case anyway).
    /// </summary>
    public class GitCheckpointServiceTests : IDisposable
    {
        private readonly string _root;
        private string _outside => _root + "-outside"; // a junction target
        private readonly GitCheckpointService _svc = new GitCheckpointService();
        private static readonly bool HasGit = GitCheckpointService.IsGitAvailable();

        // never the user's real checkpoints under %LocalAppData%
        static GitCheckpointServiceTests()
        {
            GitCheckpointService.ReposRoot = Path.Combine(Path.GetTempPath(), "cp-test-repos-" + Process.GetCurrentProcess().Id);
            // The test host has a console, and a git started in it can leave that on UTF-8. .NET Framework then puts a BOM in
            // front of every redirected stdin ("malformed index info", exit 128). Visual Studio has no console.
            try { Console.InputEncoding = new System.Text.UTF8Encoding(false); }
            catch (IOException) { /* no console either */ }
        }

        public GitCheckpointServiceTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "cp-test-" + Guid.NewGuid().ToString("n"));
            Directory.CreateDirectory(Path.Combine(_root, "src"));
            Write("src/Program.cs", "one\ntwo\nthree\n");
            Write("README.md", "readme\n");
        }

        public void Dispose()
        {
            try { _svc.DeleteRepo(_root); } catch { }
            try { Directory.Delete(_root, recursive: true); } catch { }
            try { Directory.Delete(_outside, recursive: true); } catch { }
            try { Directory.Delete(GitCheckpointService.ReposRoot); } catch { /* the next test's repos are in it */ }
        }

        // ── helpers ─────────────────────────────────────────────────────────

        private string Full(string rel) => Path.Combine(_root, rel.Replace('/', Path.DirectorySeparatorChar));

        private void Write(string rel, string content)
        {
            var path = Full(rel);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }

        private string Read(string rel) => File.ReadAllText(Full(rel));

        private static string Ref(string name) => GitCheckpointService.BuildRefName("session1", name);

        private Task<CheckpointInfo?> SnapshotAsync(string name) =>
            _svc.SnapshotAsync(_root, Ref(name), "test " + name);

        /// <summary>Runs git against the shadow repo directly (used to forge a backdated snapshot).</summary>
        private string Git(string arguments, IDictionary<string, string>? env = null)
        {
            var psi = new ProcessStartInfo
            {
                FileName = "git",
                Arguments = "--git-dir=\"" + Path.Combine(GitCheckpointService.GetRepoDir(_root), ".git") + "\" " + arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = _root,
            };
            if (env != null)
                foreach (var kv in env)
                    psi.EnvironmentVariables[kv.Key] = kv.Value;
            using (var p = Process.Start(psi)!)
            {
                var stdout = p.StandardOutput.ReadToEnd();
                p.StandardError.ReadToEnd();
                p.WaitForExit();
                return stdout.Trim();
            }
        }

        private static string GitDir(string root) => Path.Combine(GitCheckpointService.GetRepoDir(root), ".git");

        private string IndexLock => Path.Combine(GitDir(_root), "ca-index.lock");

        /// <summary>A git that has taken the lock on our private index and waits for its input.</summary>
        private Process StartGitHoldingTheIndex()
        {
            var psi = new ProcessStartInfo
            {
                FileName = "git",
                Arguments = "--git-dir=\"" + GitDir(_root) + "\" --work-tree=\"" + _root + "\" update-index --index-info",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                WorkingDirectory = _root,
            };
            psi.EnvironmentVariables["GIT_INDEX_FILE"] = Path.Combine(GitDir(_root), "ca-index");
            var git = Process.Start(psi)!;
            for (var i = 0; i < 100 && !File.Exists(IndexLock); i++)
                System.Threading.Thread.Sleep(50);
            Assert.True(File.Exists(IndexLock));
            return git;
        }

        /// <summary>Points a ref at a commit from 2001 (the tree of <paramref name="sha"/>) for the prune sweep.</summary>
        private void ForgeOldSnapshot(string sha)
        {
            var env = new Dictionary<string, string>();
            foreach (var who in new[] { "COMMITTER", "AUTHOR" })
            {
                env["GIT_" + who + "_DATE"] = "2001-02-03T04:05:06Z";
                env["GIT_" + who + "_NAME"] = "t";
                env["GIT_" + who + "_EMAIL"] = "t@t";
            }
            var old = Git("commit-tree " + Git("rev-parse " + sha + "^{tree}") + " -m backdated", env);
            Git("update-ref " + Ref("0-old") + " " + old);
        }

        private static void Junction(string link, string target)
        {
            Directory.CreateDirectory(target);
            using (var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + target + "\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
            })!)
            {
                p.StandardOutput.ReadToEnd();
                p.WaitForExit();
            }
            Assert.True((File.GetAttributes(link) & FileAttributes.ReparsePoint) != 0);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateHardLink(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);

        // ── tests ───────────────────────────────────────────────────────────

        [Fact]
        public async Task ParallelSnapshots_OfOneWorkspace_AllSucceed()
        {
            // two chat tabs on one workspace snapshot at the same time — they share the private index (ca-index),
            // so without the per-repo lock one of them fails on ca-index.lock
            if (!HasGit) return;
            Assert.NotNull(await SnapshotAsync("warmup")); // the first (initializing) snapshot
            Write("src/Program.cs", "one\ntwo\nthree\nfour\n");
            var other = new GitCheckpointService(); // another instance: the lock is per repo, not per instance
            var all = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => i % 2 == 0
                ? SnapshotAsync("p" + i)
                : other.SnapshotAsync(_root, Ref("p" + i), "test p" + i)));
            Assert.All(all, Assert.NotNull);
        }

        [Fact]
        public async Task Restore_WritesTheOldContentBack()
        {
            if (!HasGit)
                return;
            var before = await SnapshotAsync("1-pre");
            Assert.NotNull(before);

            Write("src/Program.cs", "one\nCHANGED\nthree\nfour\n");
            var result = await _svc.RestoreAsync(_root, before!.Sha, null, Ref("safety-1"));

            Assert.Null(result.Error);
            Assert.Equal("one\ntwo\nthree\n", Read("src/Program.cs"));
            Assert.Equal(1, result.RestoredCount);
        }

        [Fact]
        public async Task Restore_DeletesFilesCreatedAfterTheSnapshot()
        {
            if (!HasGit)
                return;
            var before = await SnapshotAsync("1-pre");
            Write("src/Generated.cs", "// generated by a script\n");

            var result = await _svc.RestoreAsync(_root, before!.Sha, null, Ref("safety-1"));

            Assert.Null(result.Error);
            Assert.False(File.Exists(Full("src/Generated.cs")));
            Assert.Equal(1, result.DeletedCount);
        }

        [Fact]
        public async Task Restore_WithPathFilter_LeavesUnselectedFilesAlone()
        {
            if (!HasGit)
                return;
            var before = await SnapshotAsync("1-pre");
            Write("src/Program.cs", "rewritten\n");
            Write("README.md", "also rewritten\n");

            var result = await _svc.RestoreAsync(_root, before!.Sha,
                new List<string> { "src/Program.cs" }, Ref("safety-1"));

            Assert.Null(result.Error);
            Assert.Equal("one\ntwo\nthree\n", Read("src/Program.cs")); // selected → back to the snapshot
            Assert.Equal("also rewritten\n", Read("README.md"));       // not selected → untouched
        }

        [Fact]
        public async Task Restore_IsUndoable_ViaTheSafetySnapshot()
        {
            if (!HasGit)
                return;
            var before = await SnapshotAsync("1-pre");
            Write("src/Program.cs", "the state we rewind away from\n");

            var result = await _svc.RestoreAsync(_root, before!.Sha, null, Ref("safety-1"));
            Assert.NotNull(result.SafetySha);
            Assert.Equal("one\ntwo\nthree\n", Read("src/Program.cs"));

            // "Redo": restoring the safety snapshot brings the discarded state back.
            var redo = await _svc.RestoreAsync(_root, result.SafetySha!, null, Ref("safety-2"));
            Assert.Null(redo.Error);
            Assert.Equal("the state we rewind away from\n", Read("src/Program.cs"));
        }

        /// <summary>The "Undo rewind" button: exactly the files the rewind touched go back, also right after it (a file
        /// the rewind brought back keeps its old creation time — NTFS tunneling — and must still be removed again).</summary>
        [Fact]
        public async Task Restore_Exact_UndoesARewind_AndLeavesOtherFilesAlone()
        {
            Write("edited.cs", "old\n");
            Write("deleted.cs", "gone\n");
            var before = await SnapshotAsync("turn-1");
            Write("edited.cs", "new\n");
            Write("created.cs", "created\n");
            File.Delete(Full("deleted.cs"));

            var rewind = await _svc.RestoreAsync(_root, before!.Sha, null, Ref("safety-1"));
            Assert.Null(rewind.Error);
            Assert.True(File.Exists(Full("deleted.cs")));
            Write("mine.cs", "written after the rewind\n");

            var undo = await _svc.RestoreAsync(_root, rewind.SafetySha!, rewind.Touched.ToList(), Ref("safety-2"), exact: true);

            Assert.Null(undo.Error);
            Assert.Empty(undo.Skipped);
            Assert.Equal("new\n", Read("edited.cs").Replace("\r\n", "\n"));
            Assert.Equal("created\n", Read("created.cs").Replace("\r\n", "\n"));
            Assert.False(File.Exists(Full("deleted.cs")));
            Assert.True(File.Exists(Full("mine.cs")));
        }

        [Fact]
        public async Task Diff_ReportsCountsAndStatuses_ForChangesNoEditToolMade()
        {
            if (!HasGit)
                return;
            // Writing straight to disk stands in for a bash command or a script Claude ran: the
            // pre..post diff has to see it, which is exactly what the edit-tool tracking couldn't.
            var pre = await SnapshotAsync("1-pre");
            Write("src/Program.cs", "one\ntwo\nthree\nfour\nfive\n");
            Write("src/New.cs", "brand new\n");
            File.Delete(Full("README.md"));
            var post = await SnapshotAsync("1-post");

            var changes = await _svc.DiffAsync(_root, pre!.Sha, post!.Sha, null);
            var byPath = changes.ToDictionary(c => c.Path, c => c);

            Assert.Equal(2, byPath["src/Program.cs"].Added);
            Assert.Equal(0, byPath["src/Program.cs"].Removed);
            Assert.Equal("M", byPath["src/Program.cs"].Status);
            Assert.Equal("A", byPath["src/New.cs"].Status);
            Assert.Equal("D", byPath["README.md"].Status);
        }

        [Fact]
        public async Task Diff_AgainstTheWorkTree_NeedsNoSecondSnapshot()
        {
            if (!HasGit)
                return;
            var pre = await SnapshotAsync("1-pre");
            Write("src/Program.cs", "one\ntwo\nthree\nfour\n");

            var changes = await _svc.DiffAsync(_root, pre!.Sha, null, null);

            Assert.Single(changes);
            Assert.Equal("src/Program.cs", changes[0].Path);
            Assert.Equal(1, changes[0].Added);
        }

        [Fact]
        public async Task Snapshot_NeverIncludesTheProjectsOwnGitDirectory()
        {
            if (!HasGit)
                return;
            // A real repo in the workspace: its .git must stay out of every snapshot AND on disk.
            Directory.CreateDirectory(Path.Combine(_root, ".git"));
            Write(".git/HEAD", "ref: refs/heads/main\n");

            var pre = await SnapshotAsync("1-pre");
            Write(".git/HEAD", "ref: refs/heads/other\n");
            var changes = await _svc.DiffAsync(_root, pre!.Sha, null, null);

            Assert.DoesNotContain(changes, c => c.Path.StartsWith(".git", StringComparison.OrdinalIgnoreCase));
            Assert.True(File.Exists(Full(".git/HEAD")));
        }

        [Fact]
        public async Task Snapshot_HonoursGitignore()
        {
            if (!HasGit)
                return;
            Write(".gitignore", "ignored/\n");
            Write("ignored/big.bin", "junk\n");

            var pre = await SnapshotAsync("1-pre");
            Write("ignored/big.bin", "different junk\n");
            var changes = await _svc.DiffAsync(_root, pre!.Sha, null, null);

            Assert.DoesNotContain(changes, c => c.Path.StartsWith("ignored/", StringComparison.Ordinal));
        }

        [Fact]
        public async Task Snapshot_LeavesOversizedFilesOut()
        {
            if (!HasGit)
                return;
            // A checkpoint is for source recovery — a single big binary can otherwise cost more than
            // the whole rest of the workspace (see CheckpointFilter.MaxFileBytes).
            _svc.Filter = new CheckpointFilter { MaxFileBytes = 1024 * 1024 };
            var huge = new byte[_svc.Filter.MaxFileBytes + 4096];
            File.WriteAllBytes(Full("huge.bin"), huge);
            var pre = await SnapshotAsync("1-pre");
            Assert.NotNull(pre);

            Write("src/Program.cs", "one\ntwo\nthree\nfour\n");
            File.WriteAllBytes(Full("huge.bin"), new byte[huge.Length + 4096]);
            var changes = await _svc.DiffAsync(_root, pre!.Sha, null, null);

            Assert.Contains(changes, c => c.Path == "src/Program.cs");
            Assert.DoesNotContain(changes, c => c.Path == "huge.bin");
            var exclude = File.ReadAllText(Path.Combine(
                GitCheckpointService.GetRepoDir(_root), ".git", "info", "exclude"));
            Assert.Contains("huge.bin", exclude);
        }

        // ── exact bytes / line endings ──────────────────────────────────────

        private string Attributes => Path.Combine(GitDir(_root), "info", "attributes");

        /// <summary>The user's own git in a folder of the workspace (or the one above it).</summary>
        private static string UserGit(string dir, string arguments)
        {
            using (var p = Process.Start(new ProcessStartInfo("git", "-c user.name=t -c user.email=t@t -c core.autocrlf=false " + arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = dir,
            })!)
            {
                var stderr = p.StandardError.ReadToEndAsync();
                var stdout = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                Assert.True(p.ExitCode == 0, arguments + ": " + stderr.Result);
                return stdout.Trim();
            }
        }

        [Fact]
        public async Task Restore_BringsEveryLineEndingBackAsItWas()
        {
            if (!HasGit)
                return;
            Write(".gitattributes", "* text=auto\n*.c ident\n");
            var files = new Dictionary<string, string>
            {
                ["run.sh"] = "a\nb\n", ["win.txt"] = "a\r\nb\r\n", ["mixed.txt"] = "a\r\nb\nc", ["id.c"] = "/* $Id$ */\n",
            };
            foreach (var file in files)
                Write(file.Key, file.Value);
            var pre = await SnapshotAsync("1-pre");

            foreach (var file in files)
                Write(file.Key, file.Value + "changed\n");
            Write("win.txt", "a\nb\n"); // only the line endings
            var changes = await _svc.DiffAsync(_root, pre!.Sha, null, null);
            Assert.Equal(files.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase), changes.Select(c => c.Path));

            Assert.Null((await _svc.RestoreAsync(_root, pre.Sha, null, Ref("restore"))).Error);
            foreach (var file in files)
                Assert.Equal(file.Value, Read(file.Key));
        }

        /// <summary>Puts the shadow repo back into the state older versions left behind: converted contents in
        /// the index and in a checkpoint without our marker.</summary>
        private string ForgeConvertedSnapshot()
        {
            File.Delete(Attributes);
            Git("config --unset ca.exactBytes");
            var index = Path.Combine(GitDir(_root), "ca-index");
            File.Delete(index);
            var env = new Dictionary<string, string> { ["GIT_INDEX_FILE"] = index };
            Git("--work-tree=\"" + _root + "\" add -A", env);
            var sha = Git("commit-tree " + Git("write-tree", env) + " -m old", env);
            Git("update-ref " + Ref("0-pre") + " " + sha);
            return sha;
        }

        [Fact]
        public async Task Restore_FromACheckpointWithConvertedLineEndings_TouchesOnlyWhatChanged()
        {
            if (!HasGit)
                return;
            Write(".gitattributes", "* text=auto\n");
            Write("same.txt", "a\r\nb\r\n");
            Write("edited.txt", "a\r\nb\r\n");
            await SnapshotAsync("x"); // creates the repo
            var old = ForgeConvertedSnapshot();

            Write("edited.txt", "a\r\nb\r\nc\r\n");
            Write("new.txt", "n\r\n");
            File.SetCreationTimeUtc(Full("new.txt"), DateTime.UtcNow.AddSeconds(5)); // old ones know whole seconds only
            Assert.Equal(new[] { "edited.txt", "new.txt" }, (await _svc.DiffAsync(_root, old, null, null)).Select(c => c.Path));
            var post = await SnapshotAsync("1-post");
            Assert.Equal(new[] { "edited.txt", "new.txt" }, (await _svc.DiffAsync(_root, old, post!.Sha, null)).Select(c => c.Path));

            var restored = await _svc.RestoreAsync(_root, old, null, Ref("restore"));
            Assert.Null(restored.Error);
            Assert.Equal(new[] { "edited.txt" }, restored.Restored);
            Assert.Equal("a\r\nb\r\n", Read("edited.txt"));
            Assert.Equal("a\r\nb\r\n", Read("same.txt"));
            Assert.True(File.Exists(Attributes));

            // the next checkpoint holds the file as it is on disk, not the converted content
            var next = await SnapshotAsync("2-pre");
            Assert.Equal("6", Git("cat-file -s " + next!.Sha + ":edited.txt"));
            Assert.Equal("6", Git("cat-file -s " + next.Sha + ":same.txt"));
        }

        // ── .gitignore above the solution ───────────────────────────────────

        [Theory]
        [InlineData("bin/", "bin/")]
        [InlineData("*.user", "*.user")]
        [InlineData("!keep.user", "!keep.user")]
        [InlineData("# comment", null)]
        [InlineData("/src/App/secrets.json", "/secrets.json")]
        [InlineData("src/App/data/*.db", "/data/*.db")]
        [InlineData("src/*/logs/", "/logs/")]
        [InlineData("SRC/app/Gen", "/Gen")]
        [InlineData("!src/App/data/keep.db", "!/data/keep.db")]
        [InlineData("src/Other/x", null)]
        [InlineData("/x", null)]
        [InlineData("**/cache/", "/**/cache/")]
        [InlineData("src/**/cache", "/**/cache")]
        [InlineData("src/[ab]pp/x", "/x")]
        public void OuterGitignore_IsRewrittenForTheSolutionFolder(string rule, string? expected)
        {
            var ignored = false;
            var rules = EnclosingGitignore.Translate(new[] { rule }, new[] { "src", "App" }, ref ignored);
            Assert.Equal(expected == null ? new string[0] : new[] { expected }, rules);
            Assert.False(ignored);
        }

        [Theory]
        [InlineData(true, "*")]
        [InlineData(true, "src/")]
        [InlineData(true, "/src/App")]
        [InlineData(true, "src/*")]
        [InlineData(true, "**/App")]
        [InlineData(false, "/*", "!/src/")]
        [InlineData(false, "*", "!*/", "!*.cs")]
        public void OuterGitignore_ThatIgnoresTheSolutionItself_IsNoticed(bool expected, params string[] rules)
        {
            var ignored = false;
            EnclosingGitignore.Translate(rules, new[] { "src", "App" }, ref ignored);
            Assert.Equal(expected, ignored);
        }

        [Fact]
        public async Task Snapshot_RespectsTheGitignoreOfTheRepoAbove()
        {
            if (!HasGit)
                return;
            // the workspace of this test is the repo; the solution lies in a folder of it
            UserGit(_root, "init -q");
            Write(".gitignore", "*.local\n/src/App/generated/\n");
            Write("src/App/App.cs", "a\n");
            Write("src/App/packages/Core/Core.cs", "real source\n");
            Write("src/App/db.local", "1\n");
            Write("src/App/generated/x.cs", "1\n");
            var app = Full("src/App");
            try
            {
                var pre = await _svc.SnapshotAsync(app, Ref("1-pre"), "test");
                foreach (var file in new[] { "App.cs", "packages/Core/Core.cs", "db.local", "generated/x.cs" })
                    Write("src/App/" + file, "changed\n");
                Write("src/App/new.local", "2\n");
                var changes = await _svc.DiffAsync(app, pre!.Sha, null, null);
                Assert.Equal(new[] { "App.cs", "packages/Core/Core.cs" }, changes.Select(c => c.Path));
            }
            finally
            {
                _svc.DeleteRepo(app);
            }
        }

        // ── nested repositories ─────────────────────────────────────────────

        private void NestedRepo(string rel)
        {
            Write(rel + "/lib.cs", "one\n");
            Write(rel + "/\u00FC [1].txt", "one\n");
            Write(rel + "/ignored.log", "one\n");
            Write(rel + "/.gitignore", "*.log\n");
            UserGit(Full(rel), "init -q");
            UserGit(Full(rel), "add -A");
            UserGit(Full(rel), "commit -q -m first");
        }

        [Fact]
        public async Task Restore_CoversNestedRepositories()
        {
            if (!HasGit)
                return;
            NestedRepo("libs/dep");
            NestedRepo("libs/dep/deeper");
            Write("unborn/a.txt", "one\n");
            UserGit(Full("unborn"), "init -q"); // no commit yet
            var pre = await SnapshotAsync("1-pre");
            var head = UserGit(Full("libs/dep"), "rev-parse HEAD");

            var edited = new[] { "libs/dep/lib.cs", "libs/dep/\u00FC [1].txt", "libs/dep/deeper/lib.cs", "unborn/a.txt" };
            foreach (var file in edited)
                Write(file, "two\n");
            Write("libs/dep/ignored.log", "two\n");
            Write("libs/dep/new.cs", "new\n");
            UserGit(Full("libs/dep"), "commit -q -a -m second");
            var changes = await _svc.DiffAsync(_root, pre!.Sha, null, null);
            Assert.Equal(edited.Concat(new[] { "libs/dep/new.cs" }).OrderBy(p => p, StringComparer.OrdinalIgnoreCase),
                changes.Select(c => c.Path));

            var restored = await _svc.RestoreAsync(_root, pre.Sha, null, Ref("restore"));
            Assert.Null(restored.Error);
            Assert.Empty(restored.Skipped);
            foreach (var file in edited)
                Assert.Equal("one\n", Read(file));
            Assert.False(File.Exists(Full("libs/dep/new.cs")));
            Assert.Equal("two\n", Read("libs/dep/ignored.log"));
            Assert.NotEqual(head, UserGit(Full("libs/dep"), "rev-parse HEAD")); // its own history is not ours to move
        }

        /// <summary>Older checkpoints only know "there is a repo": its files must not count as created since.</summary>
        [Fact]
        public async Task Restore_FromACheckpointThatOnlyLinksANestedRepo_LeavesItAlone()
        {
            if (!HasGit)
                return;
            NestedRepo("libs/dep");
            await SnapshotAsync("x");
            File.WriteAllText(Path.Combine(GitDir(_root), "info", "exclude"), "");
            var old = ForgeConvertedSnapshot();
            Assert.Contains("160000", Git("ls-tree -r " + old));

            Write("libs/dep/lib.cs", "two\n");
            Write("libs/dep/new.cs", "new\n");
            Write("src/New.cs", "new\n");
            File.SetCreationTimeUtc(Full("src/New.cs"), DateTime.UtcNow.AddSeconds(5));
            File.SetCreationTimeUtc(Full("libs/dep/lib.cs"), DateTime.UtcNow.AddSeconds(5));
            var restored = await _svc.RestoreAsync(_root, old, null, Ref("restore"));
            Assert.Null(restored.Error);
            Assert.Equal(new[] { "src/New.cs" }, restored.Deleted);
            Assert.Empty(restored.Restored);
            Assert.True(File.Exists(Full("libs/dep/new.cs")));
        }

        [Fact]
        public async Task Snapshot_OfANestedRepo_KeepsToTheSizeLimit()
        {
            if (!HasGit)
                return;
            _svc.Filter = new CheckpointFilter { MaxFileBytes = 1000 };
            NestedRepo("dep");
            Write("dep/big.bin", new string('x', 3000));
            var pre = await SnapshotAsync("1-pre");
            var files = Git("ls-tree -r --name-only " + pre!.Sha);
            Assert.Contains("dep/lib.cs", files);
            Assert.DoesNotContain("dep/big.bin", files);
            // stable: a second one without changes is the same tree
            var second = await SnapshotAsync("2-pre");
            Assert.Equal(Git("rev-parse " + pre.Sha + "^{tree}"), Git("rev-parse " + second!.Sha + "^{tree}"));
        }

        /// <summary>Once ignored, git never looks at a path again: a file that was too big one time stayed out of
        /// every later checkpoint.</summary>
        [Theory]
        [InlineData(false)] // the file shrinks
        [InlineData(true)]  // the limit is raised
        public async Task Snapshot_TakesAFileBackInOnceItFits(bool raiseLimit)
        {
            if (!HasGit)
                return;
            _svc.Filter = new CheckpointFilter { MaxFileBytes = 1000 };
            Write("data/\u00FCber [1].json", new string('x', 3000));
            Assert.NotNull(await SnapshotAsync("1-pre"));

            if (raiseLimit)
                _svc.Filter = new CheckpointFilter { MaxFileBytes = 10_000 };
            else
                Write("data/\u00FCber [1].json", "small\n");
            var fits = await SnapshotAsync("2-pre");
            Write("data/\u00FCber [1].json", "changed\n");

            var changes = await _svc.DiffAsync(_root, fits!.Sha, null, null);
            Assert.Equal("M", Assert.Single(changes, c => c.Path == "data/\u00FCber [1].json").Status);
            var restored = await _svc.RestoreAsync(_root, fits.Sha, null, Ref("restore"));
            Assert.Null(restored.Error);
            Assert.Equal(raiseLimit ? new string('x', 3000) : "small\n",
                File.ReadAllText(Full("data/\u00FCber [1].json")));
        }

        /// <summary>The file existed at the checkpoint, only too big for it. Replaced by a small one (new creation
        /// time) it looks created since — a rewind must not delete it.</summary>
        [Fact]
        public async Task Restore_KeepsAFileThatWasTooBigForTheCheckpoint()
        {
            if (!HasGit)
                return;
            _svc.Filter = new CheckpointFilter { MaxFileBytes = 1000 };
            Write("data/big.json", new string('x', 3000));
            var pre = await SnapshotAsync("1-pre");

            Write("data/big.json", "small\n");
            Write("src/New.cs", "created since\n");
            var later = DateTime.UtcNow.AddSeconds(5);
            File.SetCreationTimeUtc(Full("data/big.json"), later);
            File.SetCreationTimeUtc(Full("src/New.cs"), later);
            var post = await SnapshotAsync("1-post");

            Assert.Equal("src/New.cs", Assert.Single(await _svc.DiffAsync(_root, pre!.Sha, post!.Sha, null)).Path);
            Assert.Equal("src/New.cs", Assert.Single(await _svc.DiffAsync(_root, pre.Sha, null, null)).Path);

            var restored = await _svc.RestoreAsync(_root, pre.Sha, null, Ref("restore"));
            Assert.Null(restored.Error);
            Assert.False(File.Exists(Full("src/New.cs")));
            Assert.Equal("small\n", File.ReadAllText(Full("data/big.json")));
        }

        [Fact]
        public async Task Snapshot_SkipsBlacklistedExtensions()
        {
            if (!HasGit)
                return;
            _svc.Filter = new CheckpointFilter { Extensions = new[] { ".exe", ".bin" } };
            Write("build/app.exe", "binary-ish\n");
            Write("src/Program.cs", "one\ntwo\nthree\n");

            var pre = await SnapshotAsync("1-pre");
            Write("build/app.exe", "changed\n");
            Write("src/Program.cs", "one\ntwo\nthree\nfour\n");
            var changes = await _svc.DiffAsync(_root, pre!.Sha, null, null);

            Assert.Contains(changes, c => c.Path == "src/Program.cs");
            Assert.DoesNotContain(changes, c => c.Path == "build/app.exe");
        }

        [Fact]
        public async Task Snapshot_WhitelistKeepsOnlyListedExtensions()
        {
            if (!HasGit)
                return;
            _svc.Filter = new CheckpointFilter { Whitelist = true, Extensions = new[] { ".cs" } };
            Write("notes.md", "text\n");
            Write("src/Program.cs", "one\ntwo\nthree\n");

            var pre = await SnapshotAsync("1-pre");
            Write("notes.md", "changed\n");
            Write("src/Program.cs", "one\ntwo\nthree\nfour\n");
            var changes = await _svc.DiffAsync(_root, pre!.Sha, null, null);

            Assert.Contains(changes, c => c.Path == "src/Program.cs");
            Assert.DoesNotContain(changes, c => c.Path == "notes.md");
        }

        [Fact]
        public async Task Snapshot_StoresLfsFilesAsPlainBlobs_AndARewindLeavesSkippedOnesAlone()
        {
            if (!HasGit)
                return;
            const string v1 = "layered image v1\n";
            Write(".gitattributes", "*.psd filter=lfs diff=lfs merge=lfs -text\n*.cs text\n");
            Write("Art/hero.psd", v1);

            // the project's LFS clean filter must not run: the real content (not a pointer) goes into the tree
            _svc.Filter = new CheckpointFilter();
            var old = await SnapshotAsync("1-pre");
            var entry = Git("ls-tree -l " + old!.Sha + " -- Art/hero.psd");
            Assert.Contains(" " + v1.Length + "\t", entry);
            // also not via `write-tree` re-hashing the just-added, "racily clean" files (it did, now and then)
            Assert.False(Directory.Exists(Path.Combine(GitCheckpointService.GetRepoDir(_root), ".git", "lfs")));

            // later the extension is blacklisted: the tracked path is dropped from the next snapshot
            _svc.Filter = new CheckpointFilter { Extensions = new[] { ".psd" } };
            var now = await SnapshotAsync("2-pre");
            Assert.DoesNotContain("Art/hero.psd", Git("ls-tree -r --name-only " + now!.Sha));
            Assert.Contains("src/Program.cs", Git("ls-tree -r --name-only " + now.Sha));

            // the asset changed since — but the old checkpoint is no reason to rewrite it (nor to call it deleted)
            Write("Art/hero.psd", "layered image v2\n");
            Write("src/Program.cs", "one\nCHANGED\nthree\n");
            var preview = await _svc.DiffAsync(_root, old.Sha, null, null);
            Assert.DoesNotContain(preview, c => c.Path == "Art/hero.psd");
            var result = await _svc.RestoreAsync(_root, old.Sha, null, Ref("safety-1"));

            Assert.Null(result.Error);
            Assert.Contains("src/Program.cs", result.Restored);
            Assert.Equal("layered image v2\n", Read("Art/hero.psd"));
        }

        [Fact]
        public async Task Rewind_DoesNotDeleteAFileTheCheckpointLeftOut()
        {
            if (!HasGit)
                return;
            // notes.md existed but was filtered out when the checkpoint was taken; the filter changed since
            Write("notes.md", "keep me\n");
            File.SetCreationTimeUtc(Full("notes.md"), DateTime.UtcNow.AddMinutes(-5));
            _svc.Filter = new CheckpointFilter { Extensions = new[] { ".md" } };
            var pre = await SnapshotAsync("1-pre");

            _svc.Filter = new CheckpointFilter();
            Write("src/new.cs", "created after the checkpoint\n");
            var result = await _svc.RestoreAsync(_root, pre!.Sha, null, Ref("safety-1"));

            Assert.Null(result.Error);
            Assert.True(File.Exists(Full("notes.md")));       // left out back then → not "created since"
            Assert.False(File.Exists(Full("src/new.cs")));    // really created since → removed
        }

        [Fact]
        public async Task Snapshot_MigratesAnLfsEraIndexOnce()
        {
            if (!HasGit)
                return;
            Assert.NotNull(await SnapshotAsync("1-pre"));
            var gitDir = Path.Combine(GitCheckpointService.GetRepoDir(_root), ".git");
            Directory.CreateDirectory(Path.Combine(gitDir, "lfs", "objects")); // as left by the LFS clean filter

            var after = await SnapshotAsync("2-pre");
            Assert.NotNull(after);
            Assert.Equal("true", Git("config --get ca.lfsMigrated"));
            Assert.Contains("src/Program.cs", Git("ls-tree -r --name-only " + after!.Sha)); // index rebuilt, nothing lost
        }

        [Fact]
        public void UntouchedLegacyExtensionList_IsUpgraded_EditedOnesStay()
        {
            var legacy = new List<string>(Options.AstrogatorOptions.LegacyDefaultCheckpointExtensions);
            Assert.Contains(".tga", Options.AstrogatorOptions.UpgradeDefaultExtensions(legacy, whitelist: false));

            var edited = new List<string>(legacy) { ".foo" };
            Assert.Same(edited, Options.AstrogatorOptions.UpgradeDefaultExtensions(edited, whitelist: false));
            Assert.Same(legacy, Options.AstrogatorOptions.UpgradeDefaultExtensions(legacy, whitelist: true));
        }

        [Fact]
        public async Task PruneLfsStore_DeletesOnlyUnreferencedObjects()
        {
            if (!HasGit)
                return;
            Assert.NotNull(await SnapshotAsync("1-pre"));
            var gitDir = Path.Combine(GitCheckpointService.GetRepoDir(_root), ".git");
            const string kept = "1111111111111111111111111111111111111111111111111111111111111111";
            const string orphan = "2222222222222222222222222222222222222222222222222222222222222222";
            foreach (var oid in new[] { kept, orphan })
            {
                var path = Path.Combine(gitDir, "lfs", "objects", oid.Substring(0, 2), oid.Substring(2, 2), oid);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, "asset bytes");
            }
            // a pointer blob for `kept` (as an older snapshot with the LFS clean filter left behind)
            var pointer = Path.Combine(_root, "pointer.txt");
            File.WriteAllText(pointer, "version https://git-lfs.github.com/spec/v1\noid sha256:" + kept + "\nsize 11\n");
            Git("hash-object -w \"" + pointer + "\"");

            await GitCheckpointService.PruneLfsStoreAsync(gitDir);

            Assert.True(File.Exists(Path.Combine(gitDir, "lfs", "objects", "11", "11", kept)));
            Assert.False(File.Exists(Path.Combine(gitDir, "lfs", "objects", "22", "22", orphan)));
        }

        [Theory]
        [InlineData(false, "a.exe", 10, true)]   // blacklisted extension
        [InlineData(false, "a.cs", 10, false)]
        [InlineData(true, "a.cs", 10, false)]    // whitelisted
        [InlineData(true, "a.exe", 10, true)]    // not on the whitelist
        [InlineData(false, "big.cs", 5000, true)] // over the size limit
        public void Filter_DecidesPerPathAndSize(bool whitelist, string path, long size, bool expected)
        {
            var filter = new CheckpointFilter
            {
                Whitelist = whitelist,
                Extensions = new[] { whitelist ? ".cs" : ".exe" },
                MaxFileBytes = 1000,
            };
            Assert.Equal(expected, filter.ShouldDrop(path, size));
        }

        [Fact]
        public void Filter_WithoutLimitOrExtensions_KeepsEverything()
        {
            var filter = new CheckpointFilter(); // 0 = no limit, no extensions listed
            Assert.False(filter.ShouldDrop("huge.bin", long.MaxValue));
        }

        [Fact]
        public async Task Prune_DropsOldSnapshotsAndKeepsFreshOnes()
        {
            if (!HasGit)
                return;
            var fresh = await SnapshotAsync("2-pre");
            Assert.NotNull(fresh);

            // Forge a backdated snapshot: same tree, committer date years ago.
            var tree = Git("rev-parse " + fresh!.Sha + "^{tree}");
            var oldSha = Git("commit-tree " + tree + " -m backdated", new Dictionary<string, string>
            {
                ["GIT_COMMITTER_DATE"] = "2001-02-03T04:05:06Z",
                ["GIT_AUTHOR_DATE"] = "2001-02-03T04:05:06Z",
                ["GIT_COMMITTER_NAME"] = "t",
                ["GIT_COMMITTER_EMAIL"] = "t@t",
                ["GIT_AUTHOR_NAME"] = "t",
                ["GIT_AUTHOR_EMAIL"] = "t@t",
            });
            Git("update-ref " + Ref("1-pre") + " " + oldSha);

            var removed = await _svc.PruneAsync(_root, 30);
            Assert.Equal(1, removed);

            var alive = await _svc.FilterExistingAsync(_root, new[] { fresh.Sha, oldSha });
            Assert.Contains(fresh.Sha, alive);
            Assert.DoesNotContain(oldSha, alive); // ref gone + gc'd → the UI shows it as expired
        }

        [Fact]
        public async Task Prune_KeepsEverythingWhenRetentionIsNever()
        {
            if (!HasGit)
                return;
            var snapshot = await SnapshotAsync("1-pre");

            Assert.Equal(0, await _svc.PruneAsync(_root, 0));

            var alive = await _svc.FilterExistingAsync(_root, new[] { snapshot!.Sha });
            Assert.Contains(snapshot.Sha, alive);
        }

        [Fact]
        public async Task List_ReturnsTheSessionsSnapshotsNewestFirst()
        {
            if (!HasGit)
                return;
            var first = await SnapshotAsync("1-pre");
            Write("src/Program.cs", "changed\n");
            var second = await SnapshotAsync("2-pre");

            var list = await _svc.ListAsync(_root, "session1");

            Assert.Contains(list, c => c.Sha == first!.Sha);
            Assert.Contains(list, c => c.Sha == second!.Sha);
        }

        // ── self-repair of the private index ────────────────────────────────

        [Fact]
        public async Task Snapshot_RemovesALockLeftBehindByAKilledGit()
        {
            if (!HasGit) return;
            Assert.NotNull(await SnapshotAsync("1-pre"));
            File.WriteAllText(IndexLock, ""); // PC crash / timeout in the middle of an `add`
            File.SetLastWriteTimeUtc(IndexLock, DateTime.UtcNow.AddMinutes(-1));
            Write("src/Program.cs", "after the crash\n");

            var after = await SnapshotAsync("2-pre");

            Assert.NotNull(after);
            Assert.False(File.Exists(IndexLock));
            Assert.Equal("after the crash", Git("show " + after!.Sha + ":src/Program.cs"));
        }

        [Fact]
        public void OrphanedLockCheck_NeverTouchesTheNextGitsLock()
        {
            var path = Path.Combine(_root, "x.lock");
            File.WriteAllText(path, "first git");
            GitCheckpointService.DeleteOrphanedLock(path, opened: () =>
            {
                File.Move(path, Path.Combine(_root, "x")); // git is done: renames it over the index …
                File.WriteAllText(path, "second git");     // … and the next one takes the lock
            });
            Assert.Equal("second git", File.ReadAllText(path));
            Assert.Equal("first git", File.ReadAllText(Path.Combine(_root, "x")));

            // renamed away and nothing in its place: a missing path must not count as "old"
            GitCheckpointService.DeleteOrphanedLock(path, opened: () => File.Move(path, path + "2"));
            Assert.True(File.Exists(path + "2"));

            File.SetLastWriteTimeUtc(path + "2", DateTime.UtcNow.AddMinutes(-1));
            GitCheckpointService.DeleteOrphanedLock(path + "2");
            Assert.False(File.Exists(path + "2"));
        }

        [Fact]
        public async Task Snapshot_WaitsForALiveGit_AndNeverStealsItsLock()
        {
            if (!HasGit) return;
            var pre = await SnapshotAsync("1-pre");
            var blob = Git("rev-parse " + pre!.Sha + ":README.md");
            using (var git = StartGitHoldingTheIndex())
            {
                File.SetLastWriteTimeUtc(IndexLock, DateTime.UtcNow.AddMinutes(-1)); // old, but in use
                var blocked = SnapshotAsync("2-pre");
                await Task.Delay(3000); // longer than the age an orphaned lock is removed at
                Assert.False(blocked.IsCompleted);
                Assert.True(File.Exists(IndexLock));

                // done → git writes the lock file and renames it over the index; taking it away now would fail that
                await git.StandardInput.WriteAsync("100644 " + blob + "\tghost.txt\n");
                git.StandardInput.Close();
                git.WaitForExit();
                Assert.Equal(0, git.ExitCode);
                Assert.NotNull(await blocked);
            }
        }

        [Fact]
        public async Task Snapshot_WaitsForAnotherVisualStudio_AndGivesUpHousekeepingInstead()
        {
            if (!HasGit) return;
            var first = await SnapshotAsync("1-pre");
            ForgeOldSnapshot(first!.Sha);
            Task<CheckpointInfo?> blocked;
            using (new FileStream(GitCheckpointService.GetRepoDir(_root) + ".lock", FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None))
            {
                Assert.Equal(0, await _svc.PruneAsync(_root, 30)); // the other instance is working on the repo
                blocked = SnapshotAsync("2-pre");
                await Task.Delay(500);
                Assert.False(blocked.IsCompleted);
            }
            Assert.NotNull(await blocked);
            Assert.Equal(1, await _svc.PruneAsync(_root, 30));
        }

        [Fact]
        public async Task PreviewedState_SurvivesTheRetentionSweep()
        {
            if (!HasGit) return;
            var pre = await SnapshotAsync("1-pre");
            ForgeOldSnapshot(pre!.Sha);
            Write("src/Program.cs", "only ever staged by a preview\n");
            Assert.Single(await _svc.DiffAsync(_root, pre.Sha, null, null));
            var blob = Git("hash-object src/Program.cs");

            Assert.Equal(1, await _svc.PruneAsync(_root, 30));

            Assert.Equal("blob", Git("cat-file -t " + blob)); // the index still names it, unlike any snapshot
            Assert.DoesNotContain(await _svc.ListAsync(_root, "session1"), c => c.RefName == GitCheckpointService.IndexPinRef);
            Assert.NotNull(await SnapshotAsync("2-pre"));
        }

        [Fact]
        public async Task Snapshot_RebuildsAnIndexThatNamesMissingBlobs()
        {
            if (!HasGit) return;
            var pre = await SnapshotAsync("1-pre");
            Write("src/Program.cs", "staged, then lost\n");
            // not "just written": git hashes such a file again, which would hide the problem
            File.SetLastWriteTimeUtc(Full("src/Program.cs"), DateTime.UtcNow.AddMinutes(-1));
            Assert.Single(await _svc.DiffAsync(_root, pre!.Sha, null, null));
            Git("gc --prune=now --quiet"); // a gc that doesn't know our index (older version of the extension)
            Assert.NotEqual("blob", Git("cat-file -t " + Git("hash-object src/Program.cs")));

            var after = await SnapshotAsync("2-pre");

            Assert.NotNull(after);
            Assert.Equal("staged, then lost", Git("show " + after!.Sha + ":src/Program.cs"));
            var result = await _svc.RestoreAsync(_root, pre.Sha, null, Ref("safety-1"));
            Assert.Null(result.Error);
            Assert.Equal("one\ntwo\nthree\n", Read("src/Program.cs"));
        }

        [Fact]
        public async Task Snapshot_RebuildsADamagedIndex()
        {
            if (!HasGit) return;
            Assert.NotNull(await SnapshotAsync("1-pre"));
            File.WriteAllText(Path.Combine(GitDir(_root), "ca-index"), "not an index");

            var after = await SnapshotAsync("2-pre");

            Assert.NotNull(after);
            Assert.Contains("src/Program.cs", Git("ls-tree -r --name-only " + after!.Sha));
        }

        // ── links ───────────────────────────────────────────────────────────

        [Fact]
        public async Task Restore_NeverWritesThroughAJunction_AtAnyDepth()
        {
            if (!HasGit) return;
            Junction(Full("link"), _outside);
            Write("link/top.txt", "v1\n");
            Write("link/deep/er/changed.txt", "v1\n");
            Write("link/deep/er/removed.txt", "v1\n");
            var pre = await SnapshotAsync("1-pre");
            Write("link/top.txt", "v2\n");
            Write("link/deep/er/changed.txt", "v2\n");
            Write("link/deep/er/added.txt", "new\n");
            File.Delete(Full("link/deep/er/removed.txt"));
            Write("src/Program.cs", "changed\n");

            var result = await _svc.RestoreAsync(_root, pre!.Sha, null, Ref("safety-1"));

            Assert.Null(result.Error);
            Assert.Equal(new[] { "src/Program.cs" }, result.Restored); // only what is really in the workspace
            Assert.Empty(result.Deleted);
            Assert.Equal("v2\n", File.ReadAllText(Path.Combine(_outside, "top.txt")));
            Assert.Equal("v2\n", File.ReadAllText(Path.Combine(_outside, "deep", "er", "changed.txt")));
            Assert.True(File.Exists(Path.Combine(_outside, "deep", "er", "added.txt")));
            Assert.False(File.Exists(Path.Combine(_outside, "deep", "er", "removed.txt")));
            // whether git walks into a junction depends on its version; if it does, every file is reported
            Assert.All(result.Skipped, p => Assert.StartsWith("link", p));
            Directory.Delete(Full("link")); // the junction only
        }

        [Fact]
        public void IsLinkOrIrregular_ChecksEveryFolder_ButNotTheWorkspaceRoot()
        {
            Junction(Full("link"), _outside);
            Write("link/a/b/c.txt", "x");
            Assert.True(GitCheckpointService.IsLinkOrIrregular(Full("link/a/b/c.txt"), _root));
            Assert.True(GitCheckpointService.IsLinkOrIrregular(Full("link/a/b/gone.txt"), _root)); // would be created there
            Assert.False(GitCheckpointService.IsLinkOrIrregular(Full("src/Program.cs"), _root));

            // the solution itself opened through a junction
            Assert.False(GitCheckpointService.IsLinkOrIrregular(Full("link/a/b/c.txt"), Full("link")));
            Directory.Delete(Full("link"));
        }

        [Fact]
        public async Task Restore_SkipsHardLinks_WithAReason()
        {
            if (!HasGit) return;
            var pre = await SnapshotAsync("1-pre");
            Write("src/Program.cs", "changed\n");
            Assert.True(CreateHardLink(Full("src/Linked.cs"), Full("src/Program.cs"), IntPtr.Zero));

            var result = await _svc.RestoreAsync(_root, pre!.Sha, new[] { "src/Program.cs" }, Ref("safety-1"));

            Assert.Equal(new[] { "src/Program.cs" }, result.Skipped);
            Assert.Contains("link", result.SkipReasons["src/Program.cs"]);
            Assert.Equal("changed\n", Read("src/Program.cs"));
        }

        // ── moves and casing ────────────────────────────────────────────────

        [Fact]
        public async Task Restore_UndoesAMove()
        {
            if (!HasGit) return;
            File.SetCreationTimeUtc(Full("src/Program.cs"), DateTime.UtcNow.AddDays(-1));
            var pre = await SnapshotAsync("1-pre");
            File.Move(Full("src/Program.cs"), Full("src/Renamed.cs")); // keeps the creation time

            var preview = await _svc.DiffAsync(_root, pre!.Sha, null, null);
            Assert.Equal("src/Program.cs", preview.Single(c => c.Path == "src/Renamed.cs").MovedFrom);
            var result = await _svc.RestoreAsync(_root, pre.Sha, null, Ref("safety-1"));

            Assert.Null(result.Error);
            Assert.Equal("one\ntwo\nthree\n", Read("src/Program.cs"));
            Assert.False(File.Exists(Full("src/Renamed.cs")));
            Assert.Equal(new[] { "src/Renamed.cs" }, result.Deleted);
        }

        [Fact]
        public async Task Restore_UndoesTheMoveOfAFolder()
        {
            if (!HasGit) return;
            Write("src/Old/sub/A.cs", "class A {}\n");
            File.SetCreationTimeUtc(Full("src/Old/sub/A.cs"), DateTime.UtcNow.AddDays(-1));
            await Task.Delay(50);
            var pre = await SnapshotAsync("1-pre");
            Directory.Move(Full("src/Old"), Full("src/New")); // the files in it are not touched

            var result = await _svc.RestoreAsync(_root, pre!.Sha, null, Ref("safety-1"));

            Assert.Null(result.Error);
            Assert.True(File.Exists(Full("src/Old/sub/A.cs")));
            Assert.False(File.Exists(Full("src/New/sub/A.cs")));
        }

        [Fact]
        public async Task Restore_NeverDeletesAnExcludedAsset_ThatEqualsADeletedFile()
        {
            if (!HasGit) return;
            // copy.md was there all along (excluded) and has the content of a tracked file that is deleted later
            Write("src/tracked.txt", "same content\n");
            Write("copy.md", "same content\n");
            File.SetCreationTimeUtc(Full("copy.md"), DateTime.UtcNow.AddDays(-1));
            await Task.Delay(50);
            _svc.Filter = new CheckpointFilter { Extensions = new[] { ".md" } };
            var pre = await SnapshotAsync("1-pre");
            _svc.Filter = new CheckpointFilter();
            File.Delete(Full("src/tracked.txt"));

            var result = await _svc.RestoreAsync(_root, pre!.Sha, null, Ref("safety-1"));

            Assert.Null(result.Error);
            Assert.True(File.Exists(Full("copy.md")));
            Assert.True(File.Exists(Full("src/tracked.txt")));
            Assert.Empty(result.Deleted);
        }

        [Fact]
        public async Task Restore_KeepsARenamedAndEditedFile_ButNamesIt()
        {
            if (!HasGit) return;
            var lines = string.Concat(Enumerable.Range(0, 40).Select(i => "line " + i + "\n"));
            Write("src/Old.cs", lines);
            File.SetCreationTimeUtc(Full("src/Old.cs"), DateTime.UtcNow.AddDays(-1));
            var pre = await SnapshotAsync("1-pre");
            File.Move(Full("src/Old.cs"), Full("src/New.cs"));
            File.AppendAllText(Full("src/New.cs"), "edited\n");

            var result = await _svc.RestoreAsync(_root, pre!.Sha, null, Ref("safety-1"));

            Assert.Null(result.Error);
            Assert.Equal(lines, Read("src/Old.cs"));
            Assert.True(File.Exists(Full("src/New.cs"))); // may have been there before → never deleted
            Assert.Equal(new[] { "src/New.cs" }, result.LeftInPlace);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("src/Foo.cs")] // a turn's scope names the file by either spelling
        [InlineData("src/foo.cs")]
        public async Task Restore_OfAFileRecreatedWithOtherCasing(string? selected)
        {
            if (!HasGit) return;
            Write("src/Foo.cs", "old\n");
            var pre = await SnapshotAsync("1-pre");
            File.Delete(Full("src/Foo.cs"));
            Assert.NotNull(await SnapshotAsync("1-post")); // one turn deletes it, a later one creates it again
            Write("src/foo.cs", "new\nnew\n");
            var paths = selected == null ? null : new[] { selected };

            var change = Assert.Single(await _svc.DiffAsync(_root, pre!.Sha, null, paths));
            Assert.Equal(("src/Foo.cs", "src/foo.cs", "M", 2, 1),
                (change.Path, change.CurrentPath, change.Status, change.Added, change.Removed));
            var result = await _svc.RestoreAsync(_root, pre.Sha, paths, Ref("safety-1"));

            Assert.Null(result.Error);
            Assert.Equal("old\n", Read("src/Foo.cs"));
            Assert.Equal("Foo.cs", Path.GetFileName(Directory.GetFiles(Full("src"), "foo.cs").Single()));
            Assert.Empty(result.Deleted);
            var after = await SnapshotAsync("2-pre"); // and the index has it once
            Assert.Equal("README.md\nsrc/Foo.cs\nsrc/Program.cs", Git("ls-tree -r --name-only " + after!.Sha).Replace("\r", ""));
        }

        [Fact]
        public async Task Restore_TakesPathsLiterally()
        {
            if (!HasGit) return;
            Write("app/[id]/page.tsx", "v1\n");
            Write("app/i/page.tsx", "v1\n");
            var pre = await SnapshotAsync("1-pre");
            Write("app/[id]/page.tsx", "v2\n");
            Write("app/i/page.tsx", "v2\n");

            var result = await _svc.RestoreAsync(_root, pre!.Sha, new[] { "app/[id]/page.tsx" }, Ref("safety-1"));

            Assert.Equal(new[] { "app/[id]/page.tsx" }, result.Restored);
            Assert.Equal("v2\n", Read("app/i/page.tsx")); // [id] is a folder name, not a pattern
        }

        // ── partial results ─────────────────────────────────────────────────

        [Fact]
        public async Task Restore_ReportsPerFile_WhenOneIsLocked()
        {
            if (!HasGit) return;
            foreach (var name in new[] { "a", "b", "c" })
                Write("src/" + name + ".cs", "v1\n");
            var pre = await SnapshotAsync("1-pre");
            foreach (var name in new[] { "a", "b", "c", "added", "addedLocked" })
                Write("src/" + name + ".cs", "v2\n");

            RestoreResult result;
            using (new FileStream(Full("src/b.cs"), FileMode.Open, FileAccess.Read, FileShare.Read))
            using (new FileStream(Full("src/addedLocked.cs"), FileMode.Open, FileAccess.Read, FileShare.Read))
                result = await _svc.RestoreAsync(_root, pre!.Sha, null, Ref("safety-1"));

            Assert.Null(result.Error); // the others were rewound
            Assert.Equal(new[] { "src/a.cs", "src/c.cs" }, result.Restored);
            Assert.Equal(new[] { "src/added.cs" }, result.Deleted);
            Assert.Equal(new[] { "src/b.cs", "src/addedLocked.cs" }, result.Skipped);
            Assert.All(result.Skipped, p => Assert.NotEqual("", result.SkipReasons[p]));
            Assert.Equal(3, result.Applied.Count);
            Assert.Equal("v1\n", Read("src/a.cs"));
            Assert.Equal("v2\n", Read("src/b.cs"));
            Assert.Equal("v1\n", Read("src/c.cs"));
        }

        [Fact]
        public async Task Restore_HasAnError_WhenNoFileCouldBeRewound()
        {
            if (!HasGit) return;
            var pre = await SnapshotAsync("1-pre");
            Write("src/Program.cs", "changed\n");

            RestoreResult result;
            using (new FileStream(Full("src/Program.cs"), FileMode.Open, FileAccess.Read, FileShare.Read))
                result = await _svc.RestoreAsync(_root, pre!.Sha, null, Ref("safety-1"));

            Assert.NotNull(result.Error);
            Assert.Equal(new[] { "src/Program.cs" }, result.Skipped);
            Assert.Empty(result.Restored);
        }

        [Theory]
        [InlineData("abc123", "abc123")]
        [InlineData("f7e1a0c2-3b4d-4e5f-8a9b-0c1d2e3f4a5b", "f7e1a0c2-3b4d-4e5f-8a9b-0c1d2e3f4a5b")]
        [InlineData("a b/c:d?e*f", "a-b-c-d-e-f")]
        [InlineData("", "s")]
        [InlineData("...", "s")]
        [InlineData("name.lock", "name-lock")]
        public void SanitizeRefPart_ProducesValidRefComponents(string input, string expected) =>
            Assert.Equal(expected, GitCheckpointService.SanitizeRefPart(input));

        [Fact]
        public async Task DeleteSnapshots_RemovesTheChatsOwn_AndLeavesTheOthers()
        {
            if (!GitCheckpointService.IsGitAvailable())
                return;
            Write("a.txt", "1");
            var byId = await _svc.SnapshotAsync(_root, GitCheckpointService.BuildRefName("gone", "one"), "x");
            Write("a.txt", "2");
            var bySha = await _svc.SnapshotAsync(_root, GitCheckpointService.BuildRefName("before-cli-id", "one"), "x");
            Write("a.txt", "3");
            var kept = await _svc.SnapshotAsync(_root, GitCheckpointService.BuildRefName("gone2", "one"), "x"); // not a prefix match

            Assert.Equal(2, await _svc.DeleteSnapshotsAsync(_root, new[] { "gone" }, new[] { bySha!.Sha }));

            var left = await _svc.FilterExistingAsync(_root, new[] { byId!.Sha, bySha.Sha, kept!.Sha });
            Assert.Equal(kept.Sha, Assert.Single(left));
        }
    }
}
