using System;
using System.IO;
using CodeAstrogator.Core;
using Xunit;

namespace CodeAstrogator.Tests
{
    public class FileReferenceResolverTests : IDisposable
    {
        private readonly string _root;
        private readonly FileReferenceResolver _resolver;
        private int _listed;

        public FileReferenceResolverTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "frr-test-" + Guid.NewGuid().ToString("n"));
            foreach (var dir in new[] { "src", "docs", @"src\Deep", @"src\Other", "Mein Ordner" })
                Directory.CreateDirectory(Path.Combine(_root, dir));
            foreach (var file in new[] { "README.md", @"src\Program.cs", @"src\Deep\Unique.cs", @"src\Deep\Twice.cs",
                @"src\Other\Twice.cs", @"Mein Ordner\Größe.txt" })
                File.WriteAllText(Path.Combine(_root, file), "");
            _resolver = new FileReferenceResolver(_root, () => { _listed++; return WorkspaceFileLister.List(_root); });
        }

        public void Dispose() => Directory.Delete(_root, recursive: true);

        [Theory]
        [InlineData("src/Program.cs", @"src\Program.cs", 0, 0)]
        [InlineData(@"src\Program.cs", @"src\Program.cs", 0, 0)]
        [InlineData("./src/Program.cs:42", @"src\Program.cs", 42, 0)]
        [InlineData("/src/Program.cs:42:7", @"src\Program.cs", 42, 7)]
        [InlineData("src/Program.cs:42-58", @"src\Program.cs", 42, 0)]
        [InlineData("src/Program.cs#L12", @"src\Program.cs", 12, 0)]
        [InlineData("src/Program.cs#L12-L20", @"src\Program.cs", 12, 0)]
        [InlineData("src/Program.cs(12,5)", @"src\Program.cs", 12, 5)]
        [InlineData("README.md", "README.md", 0, 0)]
        [InlineData("Unique.cs:3", @"src\Deep\Unique.cs", 3, 0)]
        [InlineData("Other/Twice.cs", @"src\Other\Twice.cs", 0, 0)]
        [InlineData("Mein Ordner/Größe.txt", @"Mein Ordner\Größe.txt", 0, 0)]
        public void Resolve_FindsTheFileAndTheLine(string reference, string expected, int line, int column)
        {
            var hit = _resolver.Resolve(reference);
            Assert.NotNull(hit);
            Assert.Equal(Path.Combine(_root, expected), hit!.Path, ignoreCase: true);
            Assert.Equal((line, column, false), (hit.Line, hit.Column, hit.IsDir));
        }

        [Fact]
        public void Resolve_AcceptsAbsoluteFileUrlAndGitBashPaths()
        {
            var file = Path.Combine(_root, "src", "Program.cs");
            foreach (var reference in new[]
            {
                file + ":9",
                "file:///" + file.Replace('\\', '/') + "#L9",
                "/" + char.ToLowerInvariant(file[0]) + file.Substring(2).Replace('\\', '/') + ":9",
            })
            {
                var hit = _resolver.Resolve(reference);
                Assert.Equal(file, hit?.Path, ignoreCase: true);
                Assert.Equal(9, hit!.Line);
            }
        }

        [Fact]
        public void Resolve_FoldersOnlyWhenWrittenLikeAPath()
        {
            Assert.True(_resolver.Resolve("src/Deep")!.IsDir);
            Assert.True(_resolver.Resolve("docs/")!.IsDir);
            Assert.Null(_resolver.Resolve("docs"));
        }

        [Theory]
        [InlineData("Twice.cs")]                    // two files with that name
        [InlineData("src/Missing.cs")]
        [InlineData("System.IO")]
        [InlineData("and/or")]
        [InlineData("https://example.com/a.cs")]
        [InlineData("javascript:alert(1)")]
        [InlineData("README.md:stream")]            // alternate data stream
        [InlineData("src/*.cs")]
        [InlineData("a\"b.cs")]
        [InlineData("")]
        [InlineData(null)]
        [InlineData(":12")]
        [InlineData("/")]
        [InlineData("..")]
        public void Resolve_AnythingElseIsNoLink(string? reference) => Assert.Null(_resolver.Resolve(reference));

        [Theory]
        [InlineData(@"\\127.0.0.1\c$\Windows\win.ini")]
        [InlineData("//127.0.0.1/c$/Windows/win.ini")]
        [InlineData("file://127.0.0.1/c$/Windows/win.ini")]
        [InlineData("file:////127.0.0.1/c$/Windows/win.ini")]
        [InlineData("file://///127.0.0.1/c$/Windows/win.ini")]
        [InlineData(@"\\?\C:\Windows\win.ini")]
        [InlineData(@"\\.\C:\Windows\win.ini")]
        [InlineData(@"src\..\\\127.0.0.1\c$\Windows\win.ini")]
        public void Resolve_NeverTouchesTheNetwork(string reference)
        {
            Assert.Null(_resolver.Resolve(reference));
        }

        [Fact]
        public void Resolve_ListsTheWorkspaceOnlyWhenNeeded_AndOnce()
        {
            _resolver.Resolve("src/Program.cs");
            _resolver.Resolve("C:/nope/x.cs");
            Assert.Equal(0, _listed);
            _resolver.Resolve("Unique.cs");
            _resolver.Resolve("Nope.cs");
            Assert.Equal(1, _listed);
        }
    }
}
