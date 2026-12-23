using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CodeAstrogator.Core;
using CodeAstrogator.Options;
using CodeAstrogator.Services;
using CodeAstrogator.Standalone;
using Xunit;

namespace CodeAstrogator.Tests
{
    /// <summary>The standalone app's settings file and its "open in your editor" command.</summary>
    public sealed class StandaloneTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "ca-standalone-" + Guid.NewGuid().ToString("n"));
        private string SettingsFile => Path.Combine(_dir, "settings.json");

        public void Dispose()
        {
            if (Directory.Exists(_dir))
                Directory.Delete(_dir, recursive: true);
        }

        // ── settings ─────────────────────────────────────────────────────────

        [Fact]
        public void Settings_SurviveARestart()
        {
            var store = new AstrogatorSettingsStore(new JsonSettingsBackend(SettingsFile));
            var options = store.Read();
            options.EditorCommand = "\"C:\\Tools\\ed.exe\" \"{file}\"";
            options.ToastNotifications = !options.ToastNotifications;
            options.PromptTimeoutMinutes = 42;
            options.AutoApprovePatterns = new List<string> { "Bash(git status)", "Bash(ls *)" };
            store.Write(options);

            var again = new AstrogatorSettingsStore(new JsonSettingsBackend(SettingsFile)).Read();
            Assert.Equal(AstrogatorSettingsStore.ToValues(options), AstrogatorSettingsStore.ToValues(again));
        }

        [Fact]
        public void TwoWindows_DontTakeBackEachOthersChanges()
        {
            var first = new AstrogatorSettingsStore(new JsonSettingsBackend(SettingsFile));
            var second = new AstrogatorSettingsStore(new JsonSettingsBackend(SettingsFile));
            AstrogatorOptions a = first.Read(), b = second.Read();

            a.AccentColor = "#112233";
            a.AutoApprovePatterns = new List<string> { "Bash(one)" };
            first.Write(a);
            b.PromptTimeoutMinutes = 7;
            b.AutoApprovePatterns = new List<string> { "Bash(two)" };
            second.Write(b);

            var saved = first.Read();
            Assert.Equal("#112233", saved.AccentColor);
            Assert.Equal(7, saved.PromptTimeoutMinutes);
            Assert.Equal(new[] { "Bash(one)", "Bash(two)" }, saved.AutoApprovePatterns.OrderBy(p => p));
        }

        [Fact]
        public void ARemovedPattern_IsGoneInTheOtherWindow()
        {
            var first = new AstrogatorSettingsStore(new JsonSettingsBackend(SettingsFile));
            var options = first.Read();
            options.AutoApprovePatterns = new List<string> { "Bash(rm *)" };
            first.Write(options);
            var second = new AstrogatorSettingsStore(new JsonSettingsBackend(SettingsFile));
            Assert.Single(second.Read().AutoApprovePatterns);

            options.AutoApprovePatterns = new List<string>();
            first.Write(options);
            Assert.Empty(second.RefreshAutoApprovePatterns());
        }

        [Fact]
        public void ADamagedFile_IsReportedOnce_KeptAside_AndReplaced()
        {
            Directory.CreateDirectory(_dir);
            File.WriteAllText(SettingsFile, "{ \"AccentColor\": \"#1");
            var store = new AstrogatorSettingsStore(new JsonSettingsBackend(SettingsFile));
            Assert.Throws<InvalidDataException>(() => store.Read());
            Assert.True(File.Exists(SettingsFile + ".damaged"));

            var options = store.Read();
            options.AccentColor = "#445566";
            store.Write(options);
            Assert.Equal("#445566", new AstrogatorSettingsStore(new JsonSettingsBackend(SettingsFile)).Read().AccentColor);
        }

        [Fact]
        public void AValueOfTheWrongType_FallsBackToTheDefault()
        {
            Directory.CreateDirectory(_dir);
            File.WriteAllText(SettingsFile, "{ \"PromptTimeoutMinutes\": \"soon\", \"ToastNotifications\": 3, \"AccentColor\": false }");
            var read = new AstrogatorSettingsStore(new JsonSettingsBackend(SettingsFile)).Read();
            Assert.Equal(AstrogatorSettingsStore.ToValues(new AstrogatorOptions()), AstrogatorSettingsStore.ToValues(read));
        }

        [Theory]
        [InlineData(@"C:\Repo\SampleShop", @"c:\repo\sampleshop\", true)]
        [InlineData(@"C:\Repo\SampleShop", @"C:\Repo\SampleShop2", false)]
        public void FolderHash_IgnoresCaseAndTrailingSlash(string a, string b, bool same) =>
            Assert.Equal(same, StableHash.Of(a) == StableHash.Of(b));

        // ── editor command ───────────────────────────────────────────────────

        private const string Source = @"C:\My Repo\Cart {line}.cs";

        [Fact]
        public void Editor_FillsInFileLineAndColumn()
        {
            var (exe, arguments) = EditorCommand.Build("\"C:\\Program Files\\Ed\\ed.exe\" -g \"{file}:{line}:{column}\" --wait",
                Source, 12, 3, _ => true);
            Assert.Equal(@"C:\Program Files\Ed\ed.exe", exe);
            Assert.Equal(new[] { "-g", Source + ":12:3", "--wait" }, arguments); // a "{line}" in the path stays
        }

        [Fact]
        public void Editor_WithoutAPlaceholder_GetsTheFileLast()
        {
            var (_, arguments) = EditorCommand.Build("notepad.exe /A", Source, 0, 0, _ => true);
            Assert.Equal(new[] { "/A", Source }, arguments);
        }

        [Fact]
        public void Editor_NoLine_MeansTheFirstOne()
        {
            var (_, arguments) = EditorCommand.Build("ed.exe {file} {line} {column}", Source, 0, 0, _ => true);
            Assert.Equal(new[] { Source, "1", "1" }, arguments);
        }

        [Theory]
        [InlineData("code.cmd \"{file}\"")] // cmd.exe would interpret a file name like "a&calc.cs"
        [InlineData("open.bat")]
        [InlineData("code")]
        public void Editor_OnlyRealPrograms(string setting) =>
            Assert.Throws<InvalidOperationException>(() => EditorCommand.Build(setting, Source, 1, 1, _ => true));

        [Fact]
        public void Editor_ThatIsGone_IsNamed()
        {
            var error = Assert.Throws<InvalidOperationException>(() => EditorCommand.Build(@"C:\gone\ed.exe", Source, 1, 1, _ => false));
            Assert.Contains(@"C:\gone\ed.exe", error.Message);
        }

        [Fact]
        public void Editor_Default_IsVsCode_ElseNotepad()
        {
            var (code, arguments) = EditorCommand.Build("", Source, 5, 2, path => path.EndsWith("Code.exe"));
            Assert.EndsWith(@"Microsoft VS Code\Code.exe", code);
            Assert.Equal(new[] { "--goto", Source + ":5:2" }, arguments);

            var (notepad, plain) = EditorCommand.Build(null, Source, 5, 2, path => path.EndsWith("notepad.exe"));
            Assert.EndsWith("notepad.exe", notepad);
            Assert.Equal(new[] { Source }, plain);
        }
    }
}
