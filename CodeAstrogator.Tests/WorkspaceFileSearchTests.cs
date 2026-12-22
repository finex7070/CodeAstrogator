using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using CodeAstrogator.Core;
using Xunit;

namespace CodeAstrogator.Tests
{
    public class WorkspaceFileSearchTests
    {
        private static readonly WorkspaceEntry[] Files = new[]
        {
            "README.md", "Core/", "docs/", "Core/GitCheckpointService.cs", "Core/GitCheckpointService.cs.meta",
            "Core/Session.cs", "Core/EditReview/LineDiff.cs", "Core/EditReview/", "Bridge/ChatSession.cs",
            "Services/SessionHistoryStore.cs", "docs/Release Notes/Spring sale.md", "Tests/SessionTests.cs", "session/other.txt",
        }.Select(p => new WorkspaceEntry { Path = p.TrimEnd('/'), IsDir = p.EndsWith("/") }).ToArray();

        private static string[] Find(string? query, int max = 50) =>
            WorkspaceFileSearch.Find(Files, query, max).Select(f => f.Path).ToArray();

        [Fact]
        public void Find_RanksTheNameFirst()
        {
            Assert.Equal(new[]
            {
                "Core/Session.cs",                 // the whole name
                "Tests/SessionTests.cs", "Services/SessionHistoryStore.cs", // starts with it
                "Bridge/ChatSession.cs",           // a word in it
                "session/other.txt",               // only the folder
            }, Find("session"));
        }

        [Theory]
        [InlineData("gcs", "Core/GitCheckpointService.cs")]
        [InlineData("linedif", "Core/EditReview/LineDiff.cs")]
        [InlineData("chatses.cs", "Bridge/ChatSession.cs")]
        [InlineData("spring s", "docs/Release Notes/Spring sale.md")]
        [InlineData("co/git", "Core/GitCheckpointService.cs")]
        [InlineData(@"core\edit", "Core/EditReview")]
        [InlineData("editreview/li", "Core/EditReview/LineDiff.cs")]
        [InlineData("./README", "README.md")]
        [InlineData(".meta", "Core/GitCheckpointService.cs.meta")]
        public void Find_PutsTheMeantFileFirst(string query, string expected) => Assert.Equal(expected, Find(query).First());

        [Fact]
        public void Find_AFolderListsItsOwnEntriesFirst()
        {
            var hits = Find("Core/");
            Assert.Equal("Core/EditReview", hits[0]);
            Assert.True(Array.IndexOf(hits, "Core/Session.cs") < Array.IndexOf(hits, "Core/EditReview/LineDiff.cs"));
            Assert.Equal("Core/GitCheckpointService.cs.meta", hits.Last());
        }

        [Fact]
        public void Find_NothingTyped_ShowsTheTopOfTheList_AndNoMatchIsEmpty()
        {
            Assert.Equal(new[] { "README.md", "Core", "docs" }, Find("", 3));
            Assert.Empty(Find("zzz"));
            Assert.Empty(Find("nope/zzz"));
            Assert.Equal(2, Find("s", 2).Length);
        }

        [Fact]
        public void Index_ListsOnce_AndRenewsAStaleListInTheBackground()
        {
            var listed = 0;
            var renewed = new ManualResetEventSlim();
            var index = new WorkspaceFileIndex(root =>
            {
                if (Interlocked.Increment(ref listed) == 2) renewed.Set();
                return new[] { new WorkspaceEntry { Path = root + listed } };
            });
            Assert.Equal("a1", index.Get("a", TimeSpan.FromMinutes(1), false)[0].Path);
            Assert.Equal("a1", index.Get("a", TimeSpan.FromMinutes(1), false)[0].Path);
            Assert.Equal("a1", index.Get("a", TimeSpan.FromSeconds(-1), allowStale: true)[0].Path); // at once
            Assert.True(renewed.Wait(5000));
            Assert.Equal("b3", index.Get("b", TimeSpan.FromMinutes(1), allowStale: true)[0].Path);  // never another workspace's list
        }
    }
}
