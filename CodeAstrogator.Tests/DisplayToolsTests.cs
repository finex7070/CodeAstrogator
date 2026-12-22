using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CodeAstrogator.Core;
using Newtonsoft.Json.Linq;
using Xunit;

namespace CodeAstrogator.Tests
{
    public class DisplayToolsTests
    {
        private static JObject Args(string path, string? caption = null)
        {
            var o = new JObject { ["path"] = path };
            if (caption != null)
                o["caption"] = caption;
            return o;
        }

        private static (string text, bool isError) Call(string tool, string path,
            bool file = false, bool dir = false, long size = 1000) =>
            DisplayTools.Handle(tool, Args(path), _ => file, _ => dir, _ => size);

        [Fact]
        public void ShowPath_Folder_IsOk_AndSaysFolder()
        {
            var (text, err) = Call(DisplayTools.ShowPath, @"C:\Projects\SampleShop\publish", dir: true);
            Assert.False(err);
            Assert.Contains("as a folder card", text); // the WebUI reads this to pick the folder icon
        }

        [Fact]
        public void ShowPath_File_IsOk_AndSaysFile()
        {
            var (text, err) = Call(DisplayTools.ShowPath, @"C:\Projects\SampleShop\report.html", file: true);
            Assert.False(err);
            Assert.Contains("as a file card", text);
        }

        [Fact]
        public void ShowPath_Missing_IsError()
        {
            var (text, err) = Call(DisplayTools.ShowPath, @"C:\nope\gone.txt");
            Assert.True(err);
            Assert.StartsWith("Not found", text);
        }

        [Theory]
        [InlineData("relative\\file.txt")]
        [InlineData("file.txt")]
        [InlineData("\\rooted\\without\\drive.txt")]
        [InlineData("")]
        public void RelativeOrEmptyPath_IsError(string path)
        {
            var (_, err) = Call(DisplayTools.ShowPath, path, file: true, dir: true);
            Assert.True(err);
        }

        [Theory]
        [InlineData(@"\\evil\x\a.png", @"C:\Projects\App", false)]
        [InlineData(@"\\evil\x\a.png", null, false)]
        [InlineData(@"\\?\UNC\evil\x\a.png", @"C:\Projects\App", false)]
        [InlineData(@"\\?\C:\a.png", @"C:\Projects\App", false)]
        [InlineData(@"\/evil/x/a.png", @"C:\Projects\App", false)]
        [InlineData(@"\\nas\code\App\a.png", @"\\NAS\code\App", true)]
        [InlineData(@"\\nas\code\Other\a.png", @"\\nas\code\App", true)]
        [InlineData(@"\\nas\private\a.png", @"\\nas\code\App", false)]
        [InlineData(@"\\nas\code\..\..\..\evil\a.png", @"\\nas\code\App", true)] // ".." can't leave the share
        [InlineData(@"\\evil\code\a.png", @"\\nas\code\App", false)]
        [InlineData(@"C:\a.png", @"\\nas\code\App", true)]
        public void NetworkPaths_AreOnlyTouchedOnTheWorkspacesOwnShare(string path, string? workspace, bool allowed)
        {
            foreach (var tool in new[] { DisplayTools.ShowPath, DisplayTools.ShowImage })
            {
                var touched = false;
                bool Touch(string _) { touched = true; return true; }
                var (_, isError) = DisplayTools.Handle(tool, new JObject { ["path"] = path }, Touch,
                    _ => { touched = true; return false; }, _ => 10, workspace);
                Assert.Equal(allowed, touched);
                Assert.Equal(!allowed, isError);
            }
        }

        [Theory]
        [InlineData(@"C:\a\b.png", true)]
        [InlineData("C:/a/b.png", true)]
        [InlineData(@"\\server\share\b.png", true)]
        [InlineData(@"C:b.png", false)]
        [InlineData(@"a\b.png", false)]
        public void IsAbsolute(string path, bool expected) => Assert.Equal(expected, DisplayTools.IsAbsolute(path));

        [Fact]
        public void ShowImage_SupportedFile_IsOk()
        {
            var (_, err) = Call(DisplayTools.ShowImage, @"C:\shots\checkout.PNG", file: true);
            Assert.False(err);
        }

        [Fact]
        public void ShowImage_UnsupportedType_IsError_PointsToShowPath()
        {
            var (text, err) = Call(DisplayTools.ShowImage, @"C:\docs\spec.pdf", file: true);
            Assert.True(err);
            Assert.Contains("show_path", text);
        }

        [Fact]
        public void ShowImage_TooLarge_IsError()
        {
            var (text, err) = Call(DisplayTools.ShowImage, @"C:\shots\huge.png", file: true, size: DisplayTools.ImageMaxBytes + 1);
            Assert.True(err);
            Assert.Contains("too large", text);
        }

        [Fact]
        public void ShowImage_Folder_IsError()
        {
            var (text, err) = Call(DisplayTools.ShowImage, @"C:\shots", dir: true);
            Assert.True(err);
            Assert.Contains("folder", text);
        }

        [Fact]
        public void Refs_MatchTheStreamNames()
        {
            Assert.Equal("mcp__vsbridge__show_path", DisplayTools.ShowPathRef);
            Assert.Equal("mcp__vsbridge__show_image", DisplayTools.ShowImageRef);
            Assert.True(DisplayTools.IsDisplayToolRef("mcp__vsbridge__show_image"));
            Assert.False(DisplayTools.IsDisplayToolRef(McpPermissionBridge.PermissionPromptToolRef));
        }

        // ── through the MCP server ──────────────────────────────────────────────

        [Fact]
        public void ToolsList_OffersBothDisplayTools_ReadOnly()
        {
            var tools = (JArray)McpPermissionBridge.BuildToolsListResult(new JValue(1))["result"]!["tools"]!;
            foreach (var name in new[] { DisplayTools.ShowPath, DisplayTools.ShowImage })
            {
                var t = tools.OfType<JObject>().Single(x => x.Value<string>("name") == name);
                Assert.Equal("path", ((JArray)t["inputSchema"]!["required"]!).Single().Value<string>());
                Assert.True(t["annotations"]!.Value<bool>("readOnlyHint"));
            }
        }

        [Fact]
        public async Task Dispatch_ShowPath_AnswersDirectly_WithoutThePermissionHandler()
        {
            var asked = false;
            var b = new McpPermissionBridge
            {
                OnPermissionRequested = (req, ct) =>
                {
                    asked = true;
                    return Task.FromResult(new PermissionDecision { Behavior = "allow" });
                },
            };
            // a path that does not exist → a tool error the model sees (and the card shows)
            var call = "{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"tools/call\",\"params\":{\"name\":\"show_path\","
                + "\"arguments\":{\"path\":\"C:\\\\definitely\\\\not\\\\here-7f3a\\\\x.txt\"}}}";
            var (status, body, _) = await b.DispatchAsync(call, CancellationToken.None);

            Assert.Equal("200 OK", status);
            Assert.False(asked);
            var result = JObject.Parse(body!)["result"]!;
            Assert.True(result.Value<bool>("isError"));
            Assert.StartsWith("Not found", result["content"]![0]!.Value<string>("text"));
        }

        // ── "open with the default program" must never run a script ───────────────

        [Theory]
        [InlineData(@"C:\a\build.bat", true)]
        [InlineData(@"C:\a\deploy.PS1", true)]
        [InlineData(@"C:\a\tool.py", true)]
        [InlineData(@"C:\a\app.js", true)]
        [InlineData(@"C:\a\report.html", false)]
        [InlineData(@"C:\a\shot.png", false)]
        public void IsScriptFile(string path, bool expected) => Assert.Equal(expected, FileOpenRouter.IsScriptFile(path));
    }
}
