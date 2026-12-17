using System;
using System.IO;
using CodeAstrogator.Core;
using Newtonsoft.Json.Linq;
using Xunit;

namespace CodeAstrogator.Tests
{
    /// <summary>Runs against temp folders only — never the real ~/.claude.</summary>
    public sealed class AutoCompactSettingsTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "astro-ac-" + Guid.NewGuid().ToString("n"));
        private string UserDir => Path.Combine(_root, "user", ".claude");
        private string Workspace => Path.Combine(_root, "ws");
        private string UserFile => Path.Combine(UserDir, "settings.json");

        public AutoCompactSettingsTests()
        {
            Directory.CreateDirectory(UserDir);
            Directory.CreateDirectory(Path.Combine(Workspace, ".claude"));
        }

        public void Dispose()
        {
            try { Directory.Delete(_root, true); } catch { }
        }

        private void WriteUser(string json) => File.WriteAllText(UserFile, json);
        private JObject ReadUser() => JObject.Parse(File.ReadAllText(UserFile));
        private AutoCompactSettings.State Read(string model = "claude-opus-5-5[1m]", string? env = null) =>
            AutoCompactSettings.Read(model, Workspace, UserDir, _ => env);

        [Theory]
        [InlineData("claude-opus-5-5[1m]", "claude-opus-5-5")]
        [InlineData("claude-opus-5-5-20261001", "claude-opus-5-5")]
        [InlineData("claude-sonnet-5-5", "claude-sonnet-5-5")]
        [InlineData(null, "")]
        public void CanonicalModel(string? model, string expected) =>
            Assert.Equal(expected, AutoCompactSettings.CanonicalModel(model));

        [Fact]
        public void TryParse_AutoAndNumbers()
        {
            Assert.True(AutoCompactSettings.TryParse("auto", out var w1, out _));
            Assert.Null(w1);
            Assert.True(AutoCompactSettings.TryParse("600000", out var w2, out _));
            Assert.Equal(600000, w2);
            Assert.False(AutoCompactSettings.TryParse("99999", out _, out var err));
            Assert.NotNull(err);
            Assert.False(AutoCompactSettings.TryParse("lots", out _, out _));
        }

        [Fact]
        public void Read_TopLevelUserValue()
        {
            WriteUser("{\"autoCompactWindow\": 600000, \"model\": \"opus\"}");
            var s = Read();
            Assert.Equal(600000, s.UserWindow);
            Assert.False(s.UserPerModel);
            Assert.Null(s.OverrideScope);
            Assert.False(s.EnvSet);
        }

        [Fact]
        public void Read_ModelSettingsReplacesTopLevel_ForThatModelOnly()
        {
            WriteUser("{\"autoCompactWindow\": 600000, \"modelSettings\": {\"claude-opus-5-5\": {\"autoCompactWindow\": 400000}}}");
            Assert.Equal(400000, Read("claude-opus-5-5[1m]").UserWindow);
            Assert.True(Read("claude-opus-5-5[1m]").UserPerModel);
            Assert.Equal(600000, Read("claude-sonnet-5-5").UserWindow);
        }

        [Fact]
        public void Read_ProjectOverride_AndEnv()
        {
            WriteUser("{\"autoCompactWindow\": 600000}");
            File.WriteAllText(Path.Combine(Workspace, ".claude", "settings.json"), "{\"autoCompactWindow\": \"auto\"}");
            var s = Read();
            Assert.Equal("project", s.OverrideScope);
            Assert.Null(s.OverrideWindow); // "auto" there

            Assert.True(Read(env: "300k").EnvSet);
        }

        [Fact]
        public void Read_EnvFromASettingsFile()
        {
            WriteUser("{\"env\": {\"CLAUDE_CODE_AUTO_COMPACT_WINDOW\": \"500000\"}}");
            var s = Read();
            Assert.True(s.EnvSet);
            Assert.Equal("500000", s.EnvValue);
        }

        [Fact]
        public void WriteUser_SetsTopLevel_KeepsOtherKeys_AutoRemovesIt()
        {
            WriteUser("{\"model\": \"opus\", \"skillOverrides\": {\"x\": \"off\"}}");
            Assert.True(AutoCompactSettings.WriteUser("claude-opus-5-5[1m]", 500000, UserDir));
            var j = ReadUser();
            Assert.Equal(500000, j.Value<long>("autoCompactWindow"));
            Assert.Equal("opus", j.Value<string>("model"));
            Assert.Equal("off", j["skillOverrides"]!.Value<string>("x"));

            Assert.True(AutoCompactSettings.WriteUser("claude-opus-5-5[1m]", null, UserDir));
            Assert.Null(ReadUser()["autoCompactWindow"]);
            Assert.Equal("opus", ReadUser().Value<string>("model"));
        }

        [Fact]
        public void WriteUser_UpdatesTheModelEntry_WhenOneExists()
        {
            WriteUser("{\"autoCompactWindow\": 600000, \"modelSettings\": {\"claude-opus-5-5\": {\"autoCompactWindow\": 400000, \"effortLevel\": \"high\"}}}");
            Assert.True(AutoCompactSettings.WriteUser("claude-opus-5-5[1m]", 800000, UserDir));
            var j = ReadUser();
            Assert.Equal(800000, j["modelSettings"]!["claude-opus-5-5"]!.Value<long>("autoCompactWindow"));
            Assert.Equal("high", j["modelSettings"]!["claude-opus-5-5"]!.Value<string>("effortLevel"));
            Assert.Equal(600000, j.Value<long>("autoCompactWindow")); // the top-level value is left alone

            Assert.True(AutoCompactSettings.WriteUser("claude-opus-5-5", null, UserDir));
            Assert.Equal("auto", ReadUser()["modelSettings"]!["claude-opus-5-5"]!.Value<string>("autoCompactWindow"));
        }

        [Fact]
        public void WriteUser_CreatesAMissingFile_RefusesInvalidJson()
        {
            Assert.True(AutoCompactSettings.WriteUser("claude-opus-5-5", 300000, UserDir));
            Assert.Equal(300000, ReadUser().Value<long>("autoCompactWindow"));

            WriteUser("{ not json");
            Assert.False(AutoCompactSettings.WriteUser("claude-opus-5-5", 400000, UserDir));
            Assert.Equal("{ not json", File.ReadAllText(UserFile));
        }
    }
}
