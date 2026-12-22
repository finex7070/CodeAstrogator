using System;
using System.IO;
using System.Linq;
using System.Text;
using CodeAstrogator.Core.EditReview;
using Xunit;

namespace CodeAstrogator.Tests
{
    /// <summary>Discarding / finishing an end-of-turn review must bring back the exact file, and never write over
    /// something the review was not built from.</summary>
    public sealed class TurnFileContentTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "ca-turnfile-" + Guid.NewGuid().ToString("n"));
        private string PathOf(string name) => Path.Combine(_dir, name);

        public TurnFileContentTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            foreach (var f in Directory.GetFiles(_dir))
                File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(_dir, true);
        }

        public static readonly object[][] Encodings =
        {
            new object[] { "utf8", new UTF8Encoding(false) },
            new object[] { "utf8-bom", new UTF8Encoding(true) },
            new object[] { "utf16le", new UnicodeEncoding(false, true) },
            new object[] { "utf16be", new UnicodeEncoding(true, true) },
            new object[] { "ansi", Encoding.GetEncoding(Encoding.Default.CodePage) },
        };

        [Theory]
        [MemberData(nameof(Encodings))]
        public void FullRevert_RestoresTheOriginalBytes(string name, Encoding encoding)
        {
            var path = PathOf(name + ".cs");
            File.WriteAllText(path, "// Prüfung\r\nint a;\r\n", encoding);
            var original = File.ReadAllBytes(path);
            var baseline = TurnFileContent.Read(path);
            Assert.Equal("// Prüfung\r\nint a;\r\n", baseline.Text);

            File.WriteAllText(path, "// changed\n", new UTF8Encoding(false));
            Assert.Equal(TurnRevertOutcome.Done,
                TurnFileRevert.Apply(path, baseline, TurnFileContent.Read(path), null, out _));
            Assert.Equal(original, File.ReadAllBytes(path));
        }

        [Fact]
        public void PartialResult_KeepsTheOriginalEncoding()
        {
            var path = PathOf("a.cs");
            File.WriteAllText(path, "ü\nold\n", new UTF8Encoding(true));
            var baseline = TurnFileContent.Read(path);
            File.WriteAllText(path, "ü\nnew\nmore\n", new UTF8Encoding(false));
            Assert.Equal(TurnRevertOutcome.Done,
                TurnFileRevert.Apply(path, baseline, TurnFileContent.Read(path), "ü\nold\nmore\n", out _));
            Assert.Equal(new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes("ü\nold\nmore\n")), File.ReadAllBytes(path));
        }

        [Fact]
        public void PartialResult_TextTheOldEncodingCannotExpress_StaysUtf8()
        {
            var path = PathOf("a.txt");
            File.WriteAllBytes(path, new byte[] { 0xFC, (byte)'\n' }); // "ü" in an ANSI file
            var baseline = TurnFileContent.Read(path);
            File.WriteAllText(path, "ü\n→ 漢\n", new UTF8Encoding(false));
            Assert.Equal(TurnRevertOutcome.Done,
                TurnFileRevert.Apply(path, baseline, TurnFileContent.Read(path), "ü\n漢\n", out _));
            Assert.Equal("ü\n漢\n", File.ReadAllText(path, new UTF8Encoding(false, true)));
        }

        [Fact]
        public void EverythingKept_DoesNotTouchTheFile()
        {
            var path = PathOf("a.txt");
            File.WriteAllText(path, "new");
            var stamp = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(path, stamp);
            Assert.Equal(TurnRevertOutcome.Done,
                TurnFileRevert.Apply(path, TurnFileContent.FromBytes(new byte[] { 1 }), TurnFileContent.Read(path), "new", out _));
            Assert.Equal(stamp, File.GetLastWriteTimeUtc(path));
        }

        [Fact]
        public void ExistingEmptyFile_IsEmptiedAgain_ACreatedOneIsDeleted()
        {
            var path = PathOf("__init__.py");
            File.WriteAllBytes(path, new byte[0]);
            var empty = TurnFileContent.Read(path);
            var missing = TurnFileContent.Read(PathOf("nothing.py"));
            Assert.True(empty.Exists);
            Assert.False(missing.Exists);

            File.WriteAllText(path, "x = 1\n");
            TurnFileRevert.Apply(path, empty, TurnFileContent.Read(path), null, out _);
            Assert.True(File.Exists(path));
            Assert.Empty(File.ReadAllBytes(path));

            File.WriteAllText(path, "x = 1\n");
            TurnFileRevert.Apply(path, missing, TurnFileContent.Read(path), null, out _);
            Assert.False(File.Exists(path));
        }

        [Fact]
        public void EditedSince_IsNotOverwritten()
        {
            var path = PathOf("a.txt");
            File.WriteAllText(path, "claude");
            var current = TurnFileContent.Read(path);
            File.WriteAllText(path, "claude + mine");
            Assert.Equal(TurnRevertOutcome.ChangedSince,
                TurnFileRevert.Apply(path, TurnFileContent.Missing, current, null, out _));
            Assert.Equal("claude + mine", File.ReadAllText(path));
        }

        [Fact]
        public void LockedOrReadOnlyFile_ReportsFailure()
        {
            var path = PathOf("a.txt");
            File.WriteAllText(path, "claude");
            var current = TurnFileContent.Read(path);
            var baseline = TurnFileContent.FromBytes(Encoding.UTF8.GetBytes("old"));
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Assert.Equal(TurnRevertOutcome.Failed, TurnFileRevert.Apply(path, baseline, current, null, out var error));
                Assert.False(string.IsNullOrEmpty(error));
            }
            File.SetAttributes(path, FileAttributes.ReadOnly);
            Assert.Equal(TurnRevertOutcome.Failed, TurnFileRevert.Apply(path, baseline, current, null, out _));
            Assert.Equal("claude", File.ReadAllText(path));
        }

        [Fact]
        public void LongFile_WithEditsAtBothEnds_DiffsQuickly()
        {
            var lines = Enumerable.Range(0, 40000).Select(i => "line " + i).ToArray();
            var changed = (string[])lines.Clone();
            changed[0] = "first";
            changed[changed.Length - 1] = "last";
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var segments = LineDiff.Compute(string.Join("\n", lines), string.Join("\n", changed));
            watch.Stop();
            Assert.Equal(3, segments.Count);
            Assert.Equal(lines, segments.SelectMany(s => s.OldLines));
            Assert.Equal(changed, segments.SelectMany(s => s.NewLines));
            Assert.True(watch.ElapsedMilliseconds < 3000, "took " + watch.ElapsedMilliseconds + " ms"); // was > 20 s
        }
    }
}
