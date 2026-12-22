using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CodeAstrogator.Core;
using Newtonsoft.Json.Linq;
using Xunit;

namespace CodeAstrogator.Tests
{
    public class NdjsonParserTests
    {
        private static List<ClaudeEvent> ParseFixture(string name)
        {
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Fixtures", name);
            var parser = new NdjsonParser();
            return File.ReadAllLines(path)
                .SelectMany(parser.ParseLine)
                .ToList();
        }

        [Fact]
        public void SubagentHandBack_ShowsTheCleanReport_AndCarriesItsStats()
        {
            // Real line, CLI 2.1.287: the tool_result text is a model-facing frame ("[Subagent hand-back] The
            // text below is the final report …", indented report, agentId, <usage>), tool_use_result holds
            // the clean report + stats. No result event exists for the subagent any more.
            var result = ParseFixture("subagent-handback.ndjson").OfType<ToolResultEvent>().Single();

            Assert.Equal("pong", result.Summary);
            Assert.NotNull(result.Agent);
            Assert.Equal("completed", result.Agent!.Status);
            Assert.Equal(704, result.Agent.DurationMs);
            Assert.Equal(24043, result.Agent.TotalTokens);
            Assert.Equal(0, result.Agent.ToolUses);
            Assert.Equal("claude-haiku-5-5", result.Agent.Model);
        }

        [Fact]
        public void OrdinaryToolResult_HasNoAgentStats()
        {
            var parser = new NdjsonParser();
            var result = parser.ParseLine("{\"type\":\"user\",\"message\":{\"role\":\"user\",\"content\":[{\"type\":\"tool_result\",\"tool_use_id\":\"t1\",\"content\":\"ok\"}]},\"tool_use_result\":{\"stdout\":\"ok\"}}")
                .OfType<ToolResultEvent>().Single();

            Assert.Equal("ok", result.Summary);
            Assert.Null(result.Agent);
        }

        [Fact]
        public void FullTurn_ProducesExpectedEventSequence()
        {
            var events = ParseFixture("turn-success.ndjson");

            var kinds = events.Select(e => e.GetType().Name).ToArray();
            Assert.Equal(new[]
            {
                nameof(SessionInitEvent),
                nameof(AssistantStartEvent),
                nameof(AssistantDeltaEvent),
                nameof(AssistantDeltaEvent),
                nameof(AssistantEndEvent),
                nameof(ToolUseEvent),
                nameof(ToolResultEvent),
                nameof(TurnResultEvent),
            }, kinds);
        }

        [Fact]
        public void Init_CarriesSessionIdAndModel()
        {
            var init = ParseFixture("turn-success.ndjson").OfType<SessionInitEvent>().Single();
            Assert.Equal("sess-123", init.SessionId);
            Assert.Equal("claude-opus-4-8", init.Model);
            Assert.Equal("C:\\repo", init.Cwd);
        }

        [Fact]
        public void Init_CarriesSlashCommands()
        {
            var parser = new NdjsonParser();
            var events = parser.ParseLine(
                "{\"type\":\"system\",\"subtype\":\"init\",\"session_id\":\"s1\",\"slash_commands\":[\"clear\",\"compact\",\"usage\"]}");
            var init = Assert.IsType<SessionInitEvent>(Assert.Single(events));
            Assert.Equal(new[] { "clear", "compact", "usage" }, init.SlashCommands);
        }

        [Fact]
        public void Init_CarriesSkillNames()
        {
            // CLI 2.1.319: "skills" is a plain string array; older CLIs have no field at all
            var init = Assert.IsType<SessionInitEvent>(Assert.Single(new NdjsonParser().ParseLine(
                "{\"type\":\"system\",\"subtype\":\"init\",\"session_id\":\"s1\",\"skills\":[\"release-notes\",\"commit-commands:commit\",\"\"]}")));
            Assert.Equal(new[] { "release-notes", "commit-commands:commit" }, init.Skills);
            Assert.Empty(ParseFixture("turn-success.ndjson").OfType<SessionInitEvent>().Single().Skills);
        }

        [Fact]
        public void Init_WithoutSlashCommands_YieldsEmptyList()
        {
            var init = ParseFixture("turn-success.ndjson").OfType<SessionInitEvent>().Single();
            Assert.Empty(init.SlashCommands);
        }

        [Fact]
        public void CompactBoundary_CarriesPreAndPostTokens()
        {
            var parser = new NdjsonParser();
            var events = parser.ParseLine(
                "{\"type\":\"system\",\"subtype\":\"compact_boundary\",\"compact_metadata\":{\"trigger\":\"manual\",\"pre_tokens\":39480,\"post_tokens\":2934}}");
            var ev = Assert.IsType<CompactBoundaryEvent>(Assert.Single(events));
            Assert.Equal(39480, ev.PreTokens);
            Assert.Equal(2934, ev.PostTokens);
        }

        [Fact]
        public void SystemStatus_YieldsStatusEvent()
        {
            var parser = new NdjsonParser();
            var events = parser.ParseLine("{\"type\":\"system\",\"subtype\":\"status\",\"status\":\"compacting\"}");
            var ev = Assert.IsType<StatusEvent>(Assert.Single(events));
            Assert.Equal("compacting", ev.Status);
        }

        [Fact]
        public void Deltas_ComeFromStreamEvents_NotFromCompleteAssistantMessage()
        {
            var events = ParseFixture("turn-success.ndjson");
            var text = string.Concat(events.OfType<AssistantDeltaEvent>().Select(d => d.Text));
            // The complete "assistant" line repeats the text; it must not be duplicated.
            Assert.Equal("Hello world.", text);
        }

        [Fact]
        public void ToolUse_ExtractedFromCompleteAssistantMessage()
        {
            var tool = ParseFixture("turn-success.ndjson").OfType<ToolUseEvent>().Single();
            Assert.Equal("toolu_01", tool.ToolUseId);
            Assert.Equal("Read", tool.Name);
            Assert.Equal("C:\\repo\\Program.cs", tool.Input.Value<string>("file_path"));
        }

        [Fact]
        public void ToolResult_CarriesSummaryText()
        {
            var result = ParseFixture("turn-success.ndjson").OfType<ToolResultEvent>().Single();
            Assert.Equal("toolu_01", result.ToolUseId);
            Assert.False(result.IsError);
            Assert.Contains("class Program", result.Summary);
        }

        [Fact]
        public void PromptSuggestion_FollowsTheResult()
        {
            // Shape measured against CLI 2.1.287 (--input-format stream-json --prompt-suggestions true):
            // the suggestion arrives a few seconds AFTER the result, as its own top-level line.
            var events = ParseFixture("turn-prompt-suggestion.ndjson");

            var suggestion = events.OfType<PromptSuggestionEvent>().Single();
            Assert.Equal("python calc.py", suggestion.Suggestion);
            Assert.Equal("sess-sug", suggestion.SessionId);

            var kinds = events.Select(e => e.GetType().Name).ToList();
            Assert.Equal(nameof(PromptSuggestionEvent), kinds.Last());
            Assert.Equal(kinds.Count - 2, kinds.IndexOf(nameof(TurnResultEvent)));
        }

        [Fact]
        public void PromptSuggestion_EmptyText_IsDropped()
        {
            var events = new NdjsonParser().ParseLine("{\"type\":\"prompt_suggestion\",\"suggestion\":\"  \",\"session_id\":\"s\"}");
            Assert.Empty(events);
        }

        // Shape measured against CLI 2.1.294 (control_request {"subtype":"get_context_usage"}), trimmed.
        private const string ContextUsageResponse =
            "{\"type\":\"control_response\",\"response\":{\"subtype\":\"success\",\"request_id\":\"astrogator-context-1\",\"response\":{"
            + "\"categories\":["
            + "{\"name\":\"System prompt\",\"tokens\":2173,\"color\":\"promptBorder\",\"kind\":\"used\"},"
            + "{\"name\":\"MCP tools (deferred)\",\"tokens\":1429,\"color\":\"inactive\",\"kind\":\"deferred\"},"
            + "{\"name\":\"Messages\",\"tokens\":1361,\"color\":\"purple_FOR_SUBAGENTS_ONLY\",\"kind\":\"used\"},"
            + "{\"name\":\"Autocompact buffer\",\"tokens\":33000,\"color\":\"inactive\",\"kind\":\"buffer\"},"
            + "{\"name\":\"Free space\",\"tokens\":939714,\"color\":\"promptBorder\",\"kind\":\"free\"}],"
            + "\"totalTokens\":27286,\"maxTokens\":1000000,\"rawMaxTokens\":1000000,\"percentage\":3,\"gridRows\":[],"
            + "\"model\":\"claude-opus-5-5[1m]\","
            + "\"memoryFiles\":[{\"path\":\"C:\\\\Users\\\\Jan\\\\CodeAstrogator\\\\CLAUDE.md\",\"type\":\"Project\",\"tokens\":5717}],"
            + "\"mcpTools\":["
            + "{\"name\":\"mcp__docs__batch\",\"serverName\":\"docs\",\"tokens\":165,\"isLoaded\":true},"
            + "{\"name\":\"mcp__docs__create\",\"serverName\":\"docs\",\"tokens\":256,\"isLoaded\":false},"
            + "{\"name\":\"mcp__unity__grep\",\"serverName\":\"unity\",\"tokens\":300,\"isLoaded\":true}],"
            + "\"agents\":[{\"agentType\":\"caveman:cavecrew-builder\",\"source\":\"plugin\",\"tokens\":136}],"
            + "\"skills\":{\"totalSkills\":2,\"includedSkills\":2,\"tokens\":309,\"skillFrontmatter\":["
            + "{\"name\":\"unity-docs\",\"source\":\"userSettings\",\"tokens\":289},"
            + "{\"name\":\"caveman:caveman\",\"source\":\"plugin\",\"pluginName\":\"caveman\",\"tokens\":20}]},"
            + "\"autoCompactThreshold\":967000,\"isAutoCompactEnabled\":true,\"apiUsage\":null}}}";

        [Fact]
        public void ContextUsageResponse_YieldsTheBreakdown()
        {
            var usage = Assert.IsType<ContextUsageEvent>(new NdjsonParser().ParseLine(ContextUsageResponse).Single());

            Assert.Equal(27286, usage.TotalTokens);
            Assert.Equal(1000000, usage.MaxTokens);
            Assert.Equal(3, usage.Percentage);
            Assert.Equal(967000, usage.AutoCompactThreshold);
            Assert.True(usage.AutoCompactEnabled);
            Assert.Equal("claude-opus-5-5[1m]", usage.Model);
            Assert.Equal(new[] { "used", "deferred", "used", "buffer", "free" }, usage.Categories.Select(c => c.Kind));
            Assert.Equal(1361, usage.Categories.Single(c => c.Name == "Messages").Tokens);

            var memory = usage.MemoryFiles.Single();
            Assert.Equal("CLAUDE.md", memory.Name);
            Assert.Equal(@"Project · C:\Users\Jan\CodeAstrogator\CLAUDE.md", memory.Detail);

            // one line per server: all tools counted, only the loaded ones' tokens
            var docs = usage.McpServers.Single(s => s.Name == "docs");
            Assert.Equal(2, docs.Count);
            Assert.Equal(165, docs.Tokens);
            Assert.Equal(300, usage.McpServers.Single(s => s.Name == "unity").Tokens);

            Assert.Equal("plugin", usage.Agents.Single().Detail);
            Assert.Equal(new[] { "userSettings", "caveman" }, usage.Skills.Select(s => s.Detail));
        }

        [Theory]
        // an older CLI without the subtype
        [InlineData("{\"type\":\"control_response\",\"response\":{\"subtype\":\"error\",\"request_id\":\"astrogator-context-1\",\"error\":\"Unsupported control request subtype: get_context_usage\"}}")]
        // somebody else's request
        [InlineData("{\"type\":\"control_response\",\"response\":{\"subtype\":\"success\",\"request_id\":\"other-1\",\"response\":{\"totalTokens\":1}}}")]
        public void OtherControlResponses_AreDropped(string line)
        {
            Assert.Empty(new NdjsonParser().ParseLine(line));
        }

        [Fact]
        public void Result_CarriesTheMainModelsContextWindow()
        {
            // the subagent's Haiku read less than the main loop's Opus — Opus's window counts
            var result = (TurnResultEvent)new NdjsonParser().ParseLine(
                "{\"type\":\"result\",\"num_turns\":2,\"session_id\":\"s\",\"usage\":{\"input_tokens\":1,\"output_tokens\":1},\"modelUsage\":{"
                + "\"claude-haiku-5-5\":{\"inputTokens\":900,\"cacheReadInputTokens\":0,\"cacheCreationInputTokens\":0,\"contextWindow\":200000},"
                + "\"claude-opus-5-5[1m]\":{\"inputTokens\":2,\"cacheReadInputTokens\":16003,\"cacheCreationInputTokens\":22480,\"contextWindow\":1000000}}}").Single();
            Assert.Equal(1000000, result.ContextWindow);

            var local = (TurnResultEvent)new NdjsonParser().ParseLine(
                "{\"type\":\"result\",\"num_turns\":0,\"session_id\":\"s\",\"modelUsage\":{}}").Single();
            Assert.Equal(0, local.ContextWindow);
        }

        [Fact]
        public void BackgroundTasksChanged_CarriesTheRunningCount()
        {
            var events = ParseFixture("turn-background-task.ndjson").OfType<BackgroundTasksChangedEvent>().ToList();
            Assert.Equal(new[] { 1, 0 }, events.Select(e => e.Count));
        }

        [Fact]
        public void BackgroundTasksChanged_TellsAgentsFromCommands()
        {
            // line shape measured against CLI 2.1.355
            var tasks = new NdjsonParser().ParseLine("""{"type":"system","subtype":"background_tasks_changed","tasks":[{"task_id":"a1","run_id":"r","task_type":"local_agent","subagent_type":"general-purpose","description":"Read the docs","start_time":1,"accepts_messages":true},{"task_id":"b1","run_id":"r","task_type":"local_bash","description":"Tail the log","start_time":1}]}""")
                .OfType<BackgroundTasksChangedEvent>().Single().Tasks;
            Assert.Equal(new[] { true, false }, tasks.Select(t => t.IsAgent));
        }

        [Fact]
        public void RefusedStopRequest_NamesTheTask_AGrantedOneIsSilent()
        {
            var parser = new NdjsonParser();
            var failed = parser.ParseLine("""{"type":"control_response","response":{"subtype":"error","request_id":"astrogator-stop-a1","error":"No task found"}}""")
                .OfType<TaskStopFailedEvent>().Single();
            Assert.Equal("a1", failed.TaskId);
            Assert.Equal("No task found", failed.Error);
            Assert.Empty(parser.ParseLine("""{"type":"control_response","response":{"subtype":"success","request_id":"astrogator-stop-a1","response":{}}}"""));
        }

        [Fact]
        public void QueuedTaskNotification_ResultIsNotTheTurnEnd()
        {
            // Shape measured against CLI 2.1.280 (2026-09-23): a background task from the previous
            // turn reported back, so the run opens with task_notification → init → a zero-turn result
            // for the notification, and only then runs the user's prompt behind a second init.
            var events = ParseFixture("turn-task-notification.ndjson");

            var notification = events.OfType<NotificationTurnResultEvent>().Single();
            Assert.Equal("sess-bg", notification.SessionId);
            Assert.Equal(59, notification.DurationMs);

            // exactly one real turn end — the user's prompt, not the notification
            var result = events.OfType<TurnResultEvent>().Single();
            Assert.Equal(1, result.NumTurns);
            Assert.Equal(7906, result.DurationMs);
            Assert.Equal("Not yet.", result.ResultText);

            // and it comes after the streamed answer, i.e. at the real end of the turn
            var kinds = events.Select(e => e.GetType().Name).ToList();
            Assert.True(kinds.IndexOf(nameof(NotificationTurnResultEvent)) < kinds.IndexOf(nameof(AssistantStartEvent)));
            Assert.Equal(nameof(TurnResultEvent), kinds.Last());
        }

        [Fact]
        public void ForegroundCommand_EmitsTaskStartedAndNotification_WithoutDivertingTheResult()
        {
            // Measured against CLI 2.1.280: every foreground Bash/PowerShell command is announced as a
            // task (the live-output hook) and closed with a task_notification mid-turn.
            var parser = new NdjsonParser();
            var events = new[]
            {
                "{\"type\":\"system\",\"subtype\":\"task_started\",\"task_id\":\"brchlhc2o\",\"tool_use_id\":\"toolu_ps\",\"description\":\"Run loop\",\"is_backgrounded\":false,\"task_type\":\"local_bash\",\"session_id\":\"s\"}",
                "{\"type\":\"system\",\"subtype\":\"task_notification\",\"task_id\":\"brchlhc2o\",\"tool_use_id\":\"toolu_ps\",\"status\":\"completed\",\"output_file\":\"\",\"session_id\":\"s\"}",
                "{\"type\":\"result\",\"subtype\":\"success\",\"num_turns\":2,\"result\":\"done\",\"session_id\":\"s\",\"duration_ms\":14000}",
            }.SelectMany(parser.ParseLine).ToList();

            var started = events.OfType<TaskStartedEvent>().Single();
            Assert.Equal("brchlhc2o", started.TaskId);
            Assert.Equal("toolu_ps", started.ToolUseId);
            Assert.Equal("local_bash", started.TaskType);
            Assert.False(started.IsBackgrounded);
            Assert.Equal("s", started.SessionId);

            var done = events.OfType<TaskNotificationEvent>().Single();
            Assert.Equal("brchlhc2o", done.TaskId);
            Assert.Equal("completed", done.Status);

            // the mid-turn notification must not swallow the real turn end
            Assert.Empty(events.OfType<NotificationTurnResultEvent>());
            Assert.Equal(2, events.OfType<TurnResultEvent>().Single().NumTurns);
        }

        [Fact]
        public void ZeroTurnResult_WithoutNotification_StillEndsTheTurn()
        {
            // Local slash commands (/help, /usage …) legitimately end with num_turns 0 — only a result
            // that answers a queued task notification may be diverted.
            var events = ParseFixture("turn-local-slash.ndjson");
            Assert.Empty(events.OfType<NotificationTurnResultEvent>());
            Assert.Equal(0, events.OfType<TurnResultEvent>().Single().NumTurns);
        }

        [Fact]
        public void Notification_OnlyDivertsTheNextResult()
        {
            // A notification must not swallow a later real result that happens to report 0 turns.
            var parser = new NdjsonParser();
            var events = new[]
            {
                "{\"type\":\"system\",\"subtype\":\"task_notification\",\"task_id\":\"t1\",\"status\":\"completed\"}",
                "{\"type\":\"result\",\"subtype\":\"success\",\"num_turns\":0,\"result\":\"\",\"session_id\":\"s\",\"duration_ms\":10}",
                "{\"type\":\"result\",\"subtype\":\"success\",\"num_turns\":0,\"result\":\"local\",\"session_id\":\"s\",\"duration_ms\":20}",
            }.SelectMany(parser.ParseLine).ToList();

            Assert.Single(events.OfType<NotificationTurnResultEvent>());
            Assert.Equal("local", events.OfType<TurnResultEvent>().Single().ResultText);
        }

        [Fact]
        public void Result_AggregatesUsageIncludingCacheTokens()
        {
            var result = ParseFixture("turn-success.ndjson").OfType<TurnResultEvent>().Single();
            Assert.Equal("sess-123", result.SessionId);
            Assert.False(result.IsError);
            Assert.Equal(0.0123, result.CostUsd, 6);
            Assert.Equal(4321, result.DurationMs);
            Assert.Equal(12 + 100 + 900, result.InputTokens);
            Assert.Equal(45, result.OutputTokens);
        }

        [Fact]
        public void ContextTokens_ComeFromLastAssistantMessage_NotAggregatedResult()
        {
            // A multi-round-trip turn: each assistant message re-reads the cached context, so the
            // result-event usage AGGREGATES cache reads (over-counts the real context window). The
            // real context size is the LAST assistant message's own usage.
            var parser = new NdjsonParser();
            parser.ParseLine("{\"type\":\"assistant\",\"message\":{\"content\":[],\"usage\":" +
                "{\"input_tokens\":2,\"cache_creation_input_tokens\":100,\"cache_read_input_tokens\":40000,\"output_tokens\":50}}}");
            parser.ParseLine("{\"type\":\"assistant\",\"message\":{\"content\":[],\"usage\":" +
                "{\"input_tokens\":2,\"cache_creation_input_tokens\":120,\"cache_read_input_tokens\":42000,\"output_tokens\":80}}}");
            var events = parser.ParseLine("{\"type\":\"result\",\"subtype\":\"success\",\"session_id\":\"s\"," +
                "\"num_turns\":2,\"usage\":{\"input_tokens\":4,\"cache_creation_input_tokens\":220," +
                "\"cache_read_input_tokens\":82000,\"output_tokens\":130}}");

            var result = events.OfType<TurnResultEvent>().Single();
            // aggregate (cost/round-trips) — re-counts cache reads
            Assert.Equal(4 + 220 + 82000, result.InputTokens);
            Assert.Equal(130, result.OutputTokens);
            // context = last message only
            Assert.Equal(2 + 120 + 42000, result.ContextInputTokens);
            Assert.Equal(80, result.ContextOutputTokens);
        }

        [Fact]
        public void Result_CarriesParentToolUseId_ForSubagentResults()
        {
            var parser = new NdjsonParser();
            // a subagent (Task tool) result is tagged with parent_tool_use_id …
            var sub = parser.ParseLine("{\"type\":\"result\",\"subtype\":\"success\",\"session_id\":\"s\"," +
                "\"num_turns\":1,\"parent_tool_use_id\":\"toolu_abc\",\"total_cost_usd\":0.5," +
                "\"usage\":{\"input_tokens\":10,\"output_tokens\":20}}").OfType<TurnResultEvent>().Single();
            Assert.Equal("toolu_abc", sub.ParentToolUseId);

            // … while the main turn result has none.
            var main = parser.ParseLine("{\"type\":\"result\",\"subtype\":\"success\",\"session_id\":\"s\"," +
                "\"num_turns\":1,\"total_cost_usd\":1.0,\"usage\":{\"input_tokens\":10,\"output_tokens\":20}}")
                .OfType<TurnResultEvent>().Single();
            Assert.Null(main.ParentToolUseId);
        }

        [Fact]
        public void DeltaWithoutContentBlockStart_StillEmitsAssistantStart()
        {
            var parser = new NdjsonParser();
            parser.ParseLine("{\"type\":\"stream_event\",\"event\":{\"type\":\"message_start\",\"message\":{\"id\":\"m1\"}}}");
            var events = parser.ParseLine(
                "{\"type\":\"stream_event\",\"event\":{\"type\":\"content_block_delta\",\"delta\":{\"type\":\"text_delta\",\"text\":\"hi\"}}}");

            Assert.Collection(events,
                e => Assert.IsType<AssistantStartEvent>(e),
                e => Assert.Equal("hi", Assert.IsType<AssistantDeltaEvent>(e).Text));
        }

        [Fact]
        public void ToolResult_ContentBlocks_AreJoined()
        {
            var parser = new NdjsonParser();
            var events = parser.ParseLine(
                "{\"type\":\"user\",\"message\":{\"content\":[{\"type\":\"tool_result\",\"tool_use_id\":\"t1\",\"is_error\":true," +
                "\"content\":[{\"type\":\"text\",\"text\":\"line1\"},{\"type\":\"text\",\"text\":\"line2\"}]}]}}");

            var result = Assert.IsType<ToolResultEvent>(Assert.Single(events));
            Assert.True(result.IsError);
            Assert.Equal("line1\nline2", result.Summary);
        }

        [Fact]
        public void LongToolResult_IsTruncated()
        {
            var parser = new NdjsonParser { MaxSummaryLength = 10 };
            var events = parser.ParseLine(
                "{\"type\":\"user\",\"message\":{\"content\":[{\"type\":\"tool_result\",\"tool_use_id\":\"t1\",\"content\":\"0123456789ABCDEF\"}]}}");

            var result = Assert.IsType<ToolResultEvent>(Assert.Single(events));
            Assert.StartsWith("0123456789", result.Summary);
            Assert.EndsWith("(truncated)", result.Summary);
        }

        [Fact]
        public void ThinkingBlock_ProducesStartDeltaEnd()
        {
            var parser = new NdjsonParser();
            var events = new List<ClaudeEvent>();
            events.AddRange(parser.ParseLine("{\"type\":\"stream_event\",\"event\":{\"type\":\"message_start\",\"message\":{\"id\":\"m1\"}}}"));
            events.AddRange(parser.ParseLine("{\"type\":\"stream_event\",\"event\":{\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"thinking\",\"thinking\":\"\"}}}"));
            events.AddRange(parser.ParseLine("{\"type\":\"stream_event\",\"event\":{\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"thinking_delta\",\"thinking\":\"hmm \",\"estimated_tokens\":50}}}"));
            events.AddRange(parser.ParseLine("{\"type\":\"stream_event\",\"event\":{\"type\":\"content_block_stop\",\"index\":0}}"));
            events.AddRange(parser.ParseLine("{\"type\":\"stream_event\",\"event\":{\"type\":\"content_block_start\",\"index\":1,\"content_block\":{\"type\":\"text\",\"text\":\"\"}}}"));
            events.AddRange(parser.ParseLine("{\"type\":\"stream_event\",\"event\":{\"type\":\"content_block_delta\",\"index\":1,\"delta\":{\"type\":\"text_delta\",\"text\":\"answer\"}}}"));

            Assert.Collection(events,
                e => Assert.Equal("m1:t0", Assert.IsType<ThinkingStartEvent>(e).BlockId),
                e =>
                {
                    var d = Assert.IsType<ThinkingDeltaEvent>(e);
                    Assert.Equal("hmm ", d.Text);
                    Assert.Equal(50, d.EstimatedTokens);
                },
                e => Assert.Equal("m1:t0", Assert.IsType<ThinkingEndEvent>(e).BlockId),
                e => Assert.IsType<AssistantStartEvent>(e),
                e => Assert.Equal("answer", Assert.IsType<AssistantDeltaEvent>(e).Text));
        }

        [Fact]
        public void TextBlockStop_DoesNotEmitThinkingEnd()
        {
            var parser = new NdjsonParser();
            parser.ParseLine("{\"type\":\"stream_event\",\"event\":{\"type\":\"message_start\",\"message\":{\"id\":\"m1\"}}}");
            parser.ParseLine("{\"type\":\"stream_event\",\"event\":{\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"text\",\"text\":\"\"}}}");
            var events = parser.ParseLine("{\"type\":\"stream_event\",\"event\":{\"type\":\"content_block_stop\",\"index\":0}}");

            Assert.Empty(events);
        }

        [Fact]
        public void CompactBoundary_IsSurfaced()
        {
            var events = new NdjsonParser().ParseLine("{\"type\":\"system\",\"subtype\":\"compact_boundary\",\"session_id\":\"s1\"}");
            Assert.IsType<CompactBoundaryEvent>(Assert.Single(events));
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("not json at all")]
        public void GarbageLines_AreIgnored(string line)
        {
            Assert.Empty(new NdjsonParser().ParseLine(line));
        }

        [Fact]
        public void UnknownType_IsSurfacedAsUnknownEvent()
        {
            var events = new NdjsonParser().ParseLine("{\"type\":\"somethingNew\",\"x\":1}");
            var unknown = Assert.IsType<UnknownEvent>(Assert.Single(events));
            Assert.Equal("somethingNew", unknown.RawType);
        }

        [Fact]
        public void ErrorLine_BecomesStreamError()
        {
            var events = new NdjsonParser().ParseLine("{\"type\":\"error\",\"message\":\"boom\"}");
            Assert.Equal("boom", Assert.IsType<StreamErrorEvent>(Assert.Single(events)).Message);
        }

        // ── unexpected shapes ────────────────────────────────────────────────────

        [Fact]
        public void ErrorLine_WithAPlainString_BecomesStreamError()
        {
            var events = new NdjsonParser().ParseLine("{\"type\":\"error\",\"error\":\"overloaded\"}");
            Assert.Equal("overloaded", Assert.IsType<StreamErrorEvent>(Assert.Single(events)).Message);
        }

        [Fact]
        public void SlashCommands_AsObjects_AreReadByName()
        {
            var events = new NdjsonParser().ParseLine(
                """{"type":"system","subtype":"init","session_id":"s1","slash_commands":[{"name":"a"},"b",null,[]]}""");
            Assert.Equal(new[] { "a", "b" }, Assert.IsType<SessionInitEvent>(Assert.Single(events)).SlashCommands);
        }

        [Fact]
        public void Result_WithOddFields_StillEndsTheTurn()
        {
            // the end of the turn must not get lost over a statistic
            var events = new NdjsonParser().ParseLine(
                """{"type":"result","num_turns":"n/a","usage":[],"modelUsage":3,"duration_ms":{},"session_id":"s1","result":["x"]}""");
            Assert.Equal("s1", Assert.IsType<TurnResultEvent>(Assert.Single(events)).SessionId);
        }

        /// <summary>One line of every kind the parser reads, with the fields it reads.</summary>
        private static readonly string[] KnownLines =
        {
            """{"type":"system","subtype":"init","session_id":"s","model":"m","cwd":"c","slash_commands":["a"],"skills":["a"]}""",
            """{"type":"system","subtype":"api_retry","message":"m"}""",
            """{"type":"system","subtype":"status","status":"s"}""",
            """{"type":"system","subtype":"compact_boundary","compact_metadata":{"pre_tokens":1,"post_tokens":2}}""",
            """{"type":"system","subtype":"task_started","task_id":"t","tool_use_id":"u","task_type":"x","is_backgrounded":true}""",
            """{"type":"system","subtype":"background_tasks_changed","tasks":[{"task_id":"t","description":"d"}]}""",
            """{"type":"system","subtype":"task_notification","task_id":"t","status":"s"}""",
            """{"type":"stream_event","event":{"type":"message_start","message":{"id":"m"}}}""",
            """{"type":"stream_event","event":{"type":"content_block_start","index":0,"content_block":{"type":"text"}}}""",
            """{"type":"stream_event","event":{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"x"}}}""",
            """{"type":"stream_event","event":{"type":"content_block_delta","index":0,"delta":{"type":"thinking_delta","thinking":"x","estimated_tokens":1}}}""",
            """{"type":"stream_event","event":{"type":"content_block_stop","index":0}}""",
            """{"type":"assistant","error":"e","message":{"usage":{"input_tokens":1,"output_tokens":2},"content":[{"type":"tool_use","id":"i","name":"n","input":{}}]}}""",
            """{"type":"user","isReplay":false,"tool_use_result":{"agentId":"a","content":[{"type":"text","text":"x"}],"totalTokens":1},"message":{"content":[{"type":"tool_result","tool_use_id":"i","is_error":false,"content":[{"type":"text","text":"x"}]}]}}""",
            """{"type":"result","num_turns":1,"is_error":true,"result":"r","total_cost_usd":0.1,"duration_ms":1,"usage":{"input_tokens":1},"modelUsage":{"m":{"contextWindow":1,"inputTokens":1}}}""",
            """{"type":"prompt_suggestion","suggestion":"s","session_id":"s"}""",
            """{"type":"control_response","response":{"subtype":"success","request_id":"astrogator-context-1","response":{"totalTokens":1,"percentage":1,"categories":[{"name":"n","tokens":1}],"memoryFiles":[{"path":"p","type":"t","tokens":1}],"mcpTools":[{"serverName":"s","tokens":1,"isLoaded":true}],"agents":[{"agentType":"a"}],"skills":{"skillFrontmatter":[{"name":"n"}]}}}}""",
            """{"type":"error","message":"m","error":{"message":"m"}}""",
        };

        [Fact]
        public void AnyFieldOfAnyType_NeverThrows()
        {
            var values = new[]
            {
                "null", "true", "7", "1.5", "123456789012345678901234567890", "\"text\"", "\"a<b|c\"", "\"2026-12-22T10:00:00Z\"",
                "[]", "[1,null,\"a\",{}]", "{}", "{\"a\":{\"b\":1}}",
            };
            var tried = 0;
            foreach (var line in KnownLines)
            {
                var paths = JObject.Parse(line).Descendants().Where(t => t is not JProperty).Select(t => t.Path).ToList();
                foreach (var path in paths)
                {
                    foreach (var value in values)
                    {
                        var odd = JObject.Parse(line);
                        odd.SelectToken(path)!.Replace(JToken.Parse(value));
                        var parser = new NdjsonParser();
                        parser.ParseLine("""{"type":"stream_event","event":{"type":"message_start","message":{"id":"m"}}}""");
                        IReadOnlyList<ClaudeEvent> events = new ClaudeEvent[0];
                        var ex = Record.Exception(() => events = parser.ParseLine(odd.ToString(Newtonsoft.Json.Formatting.None)));
                        Assert.True(ex == null, path + " = " + value + " in " + line + ": " + ex);
                        if (path != "type") // … and is read field by field, without needing the safety net
                            Assert.DoesNotContain(events, e => e is UnknownEvent);
                        tried++;
                    }
                }
            }
            Assert.True(tried > 1000, "only " + tried + " variants");
        }

        [Fact]
        public void DateLikeText_StaysAsWritten()
        {
            var parser = new NdjsonParser();
            // `git log -1 --format=%cI` used to show as "12/22/2026 16:00:00"
            var result = Assert.IsType<ToolResultEvent>(Assert.Single(parser.ParseLine(
                """{"type":"user","message":{"content":[{"type":"tool_result","tool_use_id":"t1","content":"2026-12-22T10:00:00-05:00"}]}}""")));
            Assert.Equal("2026-12-22T10:00:00-05:00", result.Summary);

            var use = Assert.IsType<ToolUseEvent>(Assert.Single(parser.ParseLine(
                """{"type":"assistant","message":{"content":[{"type":"tool_use","id":"t2","name":"Edit","input":{"old_string":"2026-12-22T10:00:00.120Z"}}]}}""")));
            Assert.Equal("""{"old_string":"2026-12-22T10:00:00.120Z"}""", use.Input.ToString(Newtonsoft.Json.Formatting.None));
        }
    }
}
