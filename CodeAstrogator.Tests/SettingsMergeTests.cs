using System.Collections.Generic;
using System.Linq;
using CodeAstrogator.Options;
using CodeAstrogator.Services;
using Xunit;

namespace CodeAstrogator.Tests
{
    /// <summary>Two VS windows share one settings store, each with its own copy of the options: saving may only
    /// touch what was changed in that window.</summary>
    public class SettingsMergeTests
    {
        private static Dictionary<string, object> Values(System.Action<AstrogatorOptions>? edit = null)
        {
            var o = new AstrogatorOptions { AutoApprovePatterns = new List<string> { "npm test", "git status" } };
            edit?.Invoke(o);
            return AstrogatorSettingsStore.ToValues(o);
        }

        private static Dictionary<string, object> Changes(Dictionary<string, object> known,
            Dictionary<string, object> current, params string[] stored) =>
            AstrogatorSettingsStore.Changes(known, current, _ => stored.ToList(), _ => true);

        [Fact]
        public void NothingChanged_WritesNothing() => Assert.Empty(Changes(Values(), Values()));

        [Fact]
        public void OnlyTheChangedValueIsWritten()
        {
            var change = Assert.Single(Changes(Values(), Values(o => o.AccentColor = "#112233")));
            Assert.Equal(nameof(AstrogatorOptions.AccentColor), change.Key);
            Assert.Equal("#112233", change.Value);
        }

        [Fact]
        public void EntriesOfAnotherWindowSurviveAnAddition()
        {
            var changes = Changes(Values(), Values(o => o.AutoApprovePatterns.Add("dotnet build")),
                "npm test", "git status", "from the other window");
            Assert.Equal(new[] { "npm test", "git status", "from the other window", "dotnet build" },
                (List<string>)Assert.Single(changes).Value);
        }

        [Fact]
        public void ARemovedEntryIsRemoved_AndOneRemovedElsewhereStaysAway()
        {
            // the other window has removed "git status" and added one; this one removes "npm test"
            var changes = Changes(Values(), Values(o => o.AutoApprovePatterns.Remove("npm test")),
                "npm test", "from the other window");
            Assert.Equal(new[] { "from the other window" }, (List<string>)Assert.Single(changes).Value);
        }

        [Fact]
        public void AnEditedEntryReplacesTheOldOne()
        {
            var changes = Changes(Values(), Values(o => o.AutoApprovePatterns[0] = "npm run *"), "npm test", "git status");
            Assert.Equal(new[] { "git status", "npm run *" }, (List<string>)Assert.Single(changes).Value);
        }

        [Fact]
        public void FirstSave_StartsFromTheDefaults()
        {
            var changes = AstrogatorSettingsStore.Changes(Values(), Values(o => o.CheckpointExtensions.Add(".foo")),
                _ => new List<string>(), _ => false);
            var list = (List<string>)Assert.Single(changes).Value;
            Assert.Contains(".foo", list);
            Assert.Equal(new AstrogatorOptions().CheckpointExtensions.Count + 1, list.Count);
        }
    }
}
