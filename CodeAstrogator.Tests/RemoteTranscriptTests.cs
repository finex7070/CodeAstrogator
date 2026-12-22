using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using CodeAstrogator.Core;
using Newtonsoft.Json.Linq;
using Xunit;

namespace CodeAstrogator.Tests
{
    /// <summary>The live mirror of a remote session's transcript: only what changed reaches the page.</summary>
    public sealed class RemoteTranscriptMirrorTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "ca-mirror-" + Guid.NewGuid().ToString("n"));
        private readonly List<JObject> _posted = new List<JObject>();
        private readonly RemoteTranscriptMirror _mirror;

        public RemoteTranscriptMirrorTests()
        {
            Directory.CreateDirectory(_dir);
            _mirror = new RemoteTranscriptMirror(m => { lock (_posted) _posted.Add(m); });
        }

        public void Dispose()
        {
            _mirror.Dispose();
            Directory.Delete(_dir, recursive: true);
        }

        private void Append(string text, string id = "s") => File.AppendAllText(Path.Combine(_dir, id + ".jsonl"), new JObject
        {
            ["type"] = "user",
            ["uuid"] = "u-" + text,
            ["message"] = new JObject { ["role"] = "user", ["content"] = text },
        }.ToString(Newtonsoft.Json.Formatting.None) + "\n");

        private static string[] Texts(JObject message) => message["messages"]!.Select(m => m.Value<string>("text")!).ToArray();

        [Fact]
        public void What_the_panel_shows_already_is_not_posted_again()
        {
            Append("one");
            _mirror.Begin(_dir, fromStart: false);
            _mirror.Update("s");
            Assert.Empty(_posted);

            Append("two");
            _mirror.Update("s"); // first mirror: the page shows the record, not this import → rebuild
            Append("three");
            _mirror.Update("s");
            _mirror.Update("s");

            Assert.Equal(2, _posted.Count);
            Assert.True(_posted[0].Value<bool>("reset"));
            Assert.Equal(new[] { "one", "two" }, Texts(_posted[0]));
            Assert.False(_posted[1].Value<bool>("reset"));
            Assert.Equal(2, _posted[1].Value<int>("from"));
            Assert.Equal(new[] { "three" }, Texts(_posted[1]));
        }

        [Fact]
        public void An_adopted_session_is_mirrored_from_the_start()
        {
            Append("one");
            _mirror.Begin(_dir, fromStart: true);
            _mirror.Update("s");
            Assert.Equal(new[] { "one" }, Texts(Assert.Single(_posted)));
        }

        [Fact]
        public void After_the_page_showed_the_record_the_view_is_rebuilt()
        {
            Append("one");
            _mirror.Begin(_dir, fromStart: true);
            _mirror.Update("s");
            _mirror.PageReplaced();
            Append("two");
            _mirror.Update("s");
            Assert.True(_posted[1].Value<bool>("reset"));
            Assert.Equal(new[] { "one", "two" }, Texts(_posted[1]));
        }

        [Fact]
        public void Nothing_is_posted_after_the_end()
        {
            Append("one");
            _mirror.Begin(_dir, fromStart: true);
            _mirror.Stop();
            _mirror.Update("s");
            _mirror.Follow("s");
            Assert.Empty(_posted);
        }

        [Fact]
        public void A_write_shows_up_without_a_poll()
        {
            Append("one");
            _mirror.Begin(_dir, fromStart: false);
            _mirror.Follow("s");
            Append("two");
            Assert.True(SpinWait.SpinUntil(() => { lock (_posted) return _posted.Count > 0; }, 10000));
        }
    }

    /// <summary>The one prompt on its way from the panel to the remote session.</summary>
    public sealed class RemotePromptQueueTests
    {
        private readonly List<JObject> _posted = new List<JObject>();
        private readonly List<string> _sent = new List<string>();
        private readonly RemotePromptQueue _queue;

        public RemotePromptQueueTests() => _queue = new RemotePromptQueue(_posted.Add, _sent.Add);

        private string[] Steps => _posted.Select(m => m.Value<string>("state") ?? m.Value<string>("text")!).ToArray();

        [Fact]
        public void One_prompt_at_a_time()
        {
            _queue.Submit("a", held: false, canPrompt: true, busy: false);
            _queue.Submit("b", held: false, canPrompt: true, busy: false);
            Assert.Equal(new[] { "a" }, _sent);
            _queue.Sent(null);
            _queue.Submit("c", held: false, canPrompt: true, busy: false);
            Assert.Equal(new[] { "sending", "error", "sent", "sending" }, Steps);
            Assert.Equal(new[] { "a", "c" }, _sent);
        }

        [Fact]
        public void A_held_prompt_that_cannot_go_out_returns_to_the_input()
        {
            _queue.Submit("text", held: true, canPrompt: true, busy: true);
            _queue.SessionEnded();
            Assert.Equal(new[] { "queued", "error", "text" }, Steps);
            _queue.OnIdle();
            Assert.Empty(_sent);
        }

        [Fact]
        public void A_second_prompt_does_not_cost_the_waiting_one_its_text()
        {
            _queue.Submit("first", held: true, canPrompt: true, busy: true);
            _queue.Submit("second", held: false, canPrompt: true, busy: true);
            _queue.Cancel();
            Assert.Equal(new[] { "queued", "error", "cancelled", "first" }, Steps);
        }

        [Fact]
        public void A_prompt_still_in_the_input_is_not_put_there_twice()
        {
            _queue.Submit("text", held: false, canPrompt: true, busy: true);
            _queue.Cancel();
            _queue.Submit("text", held: false, canPrompt: false, busy: false);
            Assert.Equal(new[] { "queued", "cancelled", "error" }, Steps);
        }
    }
}
