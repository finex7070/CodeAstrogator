using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CodeAstrogator.Core
{
    /// <summary>
    /// Stateful parser for the NDJSON stream emitted by
    /// <c>claude -p --output-format stream-json --verbose --include-partial-messages</c>.
    ///
    /// One instance per turn. Text streaming is taken from <c>stream_event</c> lines
    /// (message_start / content_block_delta / message_stop); complete <c>assistant</c>
    /// messages are used only to extract tool_use blocks (their text would duplicate
    /// the deltas). <c>user</c> messages carry tool_result blocks.
    /// </summary>
    public sealed class NdjsonParser
    {
        private string? _currentMessageId;
        private bool _assistantStarted;
        private readonly Dictionary<int, string> _blockTypes = new Dictionary<int, string>();

        // Context-window size after the turn = usage of the LAST assistant message (one API call),
        // NOT the result-event usage (which aggregates cache reads across every round-trip).
        private long _lastContextInput;
        private long _lastContextOutput;

        // A system/task_notification opened this run: the next zero-turn result belongs to the queued
        // notification, not to the user's prompt (see NotificationTurnResultEvent).
        private bool _notificationPending;
        private bool _authFailed; // an assistant message of this turn reported "authentication_failed"

        /// <summary>Maximum length of a tool-result summary forwarded to the UI
        /// (the UI collapses long output behind a "Show more" toggle).</summary>
        public int MaxSummaryLength { get; set; } = 10000;

        /// <summary>Parses a single NDJSON line into zero or more domain events.</summary>
        public IReadOnlyList<ClaudeEvent> ParseLine(string line)
        {
            var events = new List<ClaudeEvent>();
            if (string.IsNullOrWhiteSpace(line))
                return events;

            JObject obj;
            try
            {
                obj = ParseJson(line);
            }
            catch (Exception)
            {
                // Non-JSON noise on stdout (should not happen with stream-json) — ignore.
                return events;
            }

            var type = Text(obj, "type") ?? "";
            try
            {
                ParseTyped(type, obj, line, events);
            }
            catch (Exception ex)
            {
                // Fields are read tolerantly (see Text/Number/Flag), so this is only the safety net for a shape
                // nobody thought of: this runs on the process's output callback, where an exception would take
                // Visual Studio down. What was read before the problem stays; the line is reported as unknown.
                Trace.TraceWarning("Code Astrogator: a CLI \"" + type + "\" line has an unexpected shape: "
                    + ex.GetType().Name + ": " + ex.Message);
                events.Add(new UnknownEvent { RawType = type, RawLine = line });
            }
            return events;
        }

        /// <summary>
        /// Parses CLI JSON with every string kept as it is. By default Newtonsoft turns an ISO timestamp into a
        /// date token; reading or writing that again gives another text (other format, local time zone) — an
        /// approved tool call would run with a changed argument, command output would show a rewritten date.
        /// Throws on malformed JSON, like <c>JObject.Parse</c>.
        /// </summary>
        internal static JObject ParseJson(string json)
        {
            using var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None };
            var obj = JObject.Load(reader);
            while (reader.Read())
            {
                if (reader.TokenType != JsonToken.Comment)
                    throw new JsonReaderException("Additional text after the JSON object.");
            }
            return obj;
        }

        // ── tolerant field access ────────────────────────────────────────────────
        // The formats are undocumented and change between CLI versions: a missing field, a field of another type
        // or a parent that is no object all read as null (Newtonsoft's own accessors throw for the latter two).

        private static JToken? Child(JToken? parent, string name) => (parent as JObject)?[name];

        private static string? Text(JToken? parent, string name) => TextOf(Child(parent, name));

        private static string? TextOf(JToken? token) =>
            token is JValue { Value: not null } v ? Convert.ToString(v.Value, CultureInfo.InvariantCulture) : null;

        private static double? Number(JToken? parent, string name)
        {
            var token = Child(parent, name);
            switch (token?.Type)
            {
                case JTokenType.Integer:
                case JTokenType.Float:
                    return token!.ToObject<double>();
                case JTokenType.String when double.TryParse(token!.Value<string>(), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var parsed):
                    return parsed;
                default:
                    return null;
            }
        }

        /// <summary>Whole numbers stay far below 2^53 here (tokens, milliseconds), so the detour over double is exact.</summary>
        private static long? Whole(JToken? parent, string name) =>
            Number(parent, name) is double d && Math.Abs(d) < 9e15 ? (long)Math.Round(d) : (long?)null;

        private static int? Int(JToken? parent, string name) =>
            Whole(parent, name) is long n && n >= int.MinValue && n <= int.MaxValue ? (int)n : (int?)null;

        private static bool? Flag(JToken? parent, string name)
        {
            var token = Child(parent, name);
            return token?.Type == JTokenType.Boolean ? token.Value<bool>()
                : token?.Type == JTokenType.String && bool.TryParse(token.Value<string>(), out var parsed) ? parsed
                : (bool?)null;
        }

        private void ParseTyped(string type, JObject obj, string line, List<ClaudeEvent> events)
        {
            switch (type)
            {
                case "system":
                    ParseSystem(obj, events);
                    break;
                case "stream_event":
                    ParseStreamEvent(obj, events);
                    break;
                case "assistant":
                    ParseAssistantMessage(obj, events);
                    break;
                case "user":
                    ParseUserMessage(obj, events);
                    break;
                case "result":
                    ParseResult(obj, events);
                    break;
                case "prompt_suggestion":
                {
                    var suggestion = Text(obj, "suggestion");
                    if (!string.IsNullOrWhiteSpace(suggestion))
                    {
                        events.Add(new PromptSuggestionEvent
                        {
                            Suggestion = suggestion!.Trim(),
                            SessionId = Text(obj, "session_id"),
                        });
                    }
                    break;
                }
                case "control_response":
                    ParseControlResponse(obj, events);
                    break;
                case "error":
                    events.Add(new StreamErrorEvent
                    {
                        Message = Text(obj, "message")
                                  ?? Text(obj["error"], "message")
                                  ?? Text(obj, "error")
                                  ?? line,
                    });
                    break;
                default:
                    events.Add(new UnknownEvent { RawType = type, RawLine = line });
                    break;
            }
        }

        private void ParseSystem(JObject obj, List<ClaudeEvent> events)
        {
            var subtype = Text(obj, "subtype") ?? "";
            if (subtype == "init")
            {
                var slashCommands = new List<string>();
                if (obj["slash_commands"] is JArray slashArr)
                {
                    foreach (var item in slashArr)
                    {
                        var name = TextOf(item) ?? Text(item, "name");
                        if (!string.IsNullOrEmpty(name))
                            slashCommands.Add(name!);
                    }
                }

                events.Add(new SessionInitEvent
                {
                    SessionId = Text(obj, "session_id") ?? "",
                    Model = Text(obj, "model"),
                    Cwd = Text(obj, "cwd"),
                    SlashCommands = slashCommands,
                    // names of the skills this session loaded (CLI 2.1.319: a plain string array)
                    Skills = (obj["skills"] as JArray)?.Select(t => TextOf(t) ?? Text(t, "name") ?? "")
                        .Where(s => s.Length > 0).ToList() ?? new List<string>(),
                });
            }
            else if (subtype == "api_retry" || subtype == "retry")
            {
                events.Add(new ApiRetryEvent { Message = Text(obj, "message") });
            }
            else if (subtype == "compact_boundary")
            {
                var meta = obj["compact_metadata"] as JObject;
                events.Add(new CompactBoundaryEvent
                {
                    PreTokens = Whole(meta, "pre_tokens") ?? 0,
                    PostTokens = Whole(meta, "post_tokens") ?? 0,
                });
            }
            else if (subtype == "status")
            {
                events.Add(new StatusEvent { Status = Text(obj, "status") });
            }
            else if (subtype == "task_started")
            {
                events.Add(new TaskStartedEvent
                {
                    TaskId = Text(obj, "task_id") ?? "",
                    ToolUseId = Text(obj, "tool_use_id") ?? "",
                    TaskType = Text(obj, "task_type"),
                    IsBackgrounded = Flag(obj, "is_backgrounded") ?? false,
                    SessionId = Text(obj, "session_id"),
                });
            }
            else if (subtype == "background_tasks_changed")
            {
                var tasks = new List<BackgroundTaskInfo>();
                if (obj["tasks"] is JArray arr)
                {
                    foreach (var t in arr.OfType<JObject>())
                    {
                        tasks.Add(new BackgroundTaskInfo
                        {
                            TaskId = Text(t, "task_id") ?? "",
                            TaskType = Text(t, "task_type"),
                            Description = Text(t, "description"),
                        });
                    }
                }
                events.Add(new BackgroundTasksChangedEvent { Count = (obj["tasks"] as JArray)?.Count ?? 0, Tasks = tasks });
            }
            else if (subtype == "task_notification")
            {
                // Also fires after every ordinary foreground command; only a following zero-turn
                // result is diverted (see ParseResult), so arming the flag here is safe.
                _notificationPending = true;
                events.Add(new TaskNotificationEvent
                {
                    TaskId = Text(obj, "task_id") ?? "",
                    ToolUseId = Text(obj, "tool_use_id"),
                    Status = Text(obj, "status"),
                });
            }
        }

        private void ParseStreamEvent(JObject obj, List<ClaudeEvent> events)
        {
            if (obj["event"] is not JObject ev)
                return;

            var evType = Text(ev, "type") ?? "";
            switch (evType)
            {
                case "message_start":
                    _currentMessageId = Text(ev["message"], "id") ?? Guid.NewGuid().ToString("n");
                    _assistantStarted = false;
                    _blockTypes.Clear();
                    break;

                case "content_block_start":
                {
                    var blockType = Text(ev["content_block"], "type") ?? "";
                    var index = Int(ev, "index") ?? 0;
                    _blockTypes[index] = blockType;

                    if (blockType == "text" && !_assistantStarted && _currentMessageId != null)
                    {
                        _assistantStarted = true;
                        events.Add(new AssistantStartEvent { MessageId = _currentMessageId });
                    }
                    else if (blockType == "thinking" && _currentMessageId != null)
                    {
                        events.Add(new ThinkingStartEvent { BlockId = ThinkingBlockId(index) });
                    }
                    break;
                }

                case "content_block_delta":
                {
                    var delta = ev["delta"] as JObject;
                    var deltaType = Text(delta, "type");
                    var index = Int(ev, "index") ?? 0;

                    if (deltaType == "text_delta" && _currentMessageId != null)
                    {
                        if (!_assistantStarted)
                        {
                            _assistantStarted = true;
                            events.Add(new AssistantStartEvent { MessageId = _currentMessageId });
                        }
                        events.Add(new AssistantDeltaEvent
                        {
                            MessageId = _currentMessageId,
                            Text = Text(delta, "text") ?? "",
                        });
                    }
                    else if (deltaType == "thinking_delta" && _currentMessageId != null)
                    {
                        events.Add(new ThinkingDeltaEvent
                        {
                            BlockId = ThinkingBlockId(index),
                            Text = Text(delta, "thinking") ?? "",
                            EstimatedTokens = Whole(delta, "estimated_tokens") ?? 0,
                        });
                    }
                    // signature_delta / input_json_delta: not surfaced (decision #16)
                    break;
                }

                case "content_block_stop":
                {
                    var index = Int(ev, "index") ?? 0;
                    if (_blockTypes.TryGetValue(index, out var t) && t == "thinking" && _currentMessageId != null)
                        events.Add(new ThinkingEndEvent { BlockId = ThinkingBlockId(index) });
                    break;
                }

                case "message_stop":
                    if (_assistantStarted && _currentMessageId != null)
                    {
                        events.Add(new AssistantEndEvent { MessageId = _currentMessageId });
                        _assistantStarted = false;
                    }
                    break;
            }
        }

        private string ThinkingBlockId(int index) => (_currentMessageId ?? "msg") + ":t" + index;

        private void ParseAssistantMessage(JObject obj, List<ClaudeEvent> events)
        {
            // not signed in / login expired: the CLI answers with a synthetic message tagged with this error
            if (string.Equals(Text(obj, "error"), "authentication_failed", StringComparison.Ordinal))
                _authFailed = true;

            // Each assistant message carries the usage of that single API call — the last one's
            // input(+cache)+output is the real context size after the turn (see ParseResult).
            if (Child(obj["message"], "usage") is JObject usage)
            {
                _lastContextInput = (Whole(usage, "input_tokens") ?? 0)
                    + (Whole(usage, "cache_read_input_tokens") ?? 0)
                    + (Whole(usage, "cache_creation_input_tokens") ?? 0);
                _lastContextOutput = Whole(usage, "output_tokens") ?? 0;
            }

            // Complete assistant message: only tool_use blocks are extracted here;
            // text already arrived via stream_event deltas.
            if (Child(obj["message"], "content") is not JArray content)
                return;

            foreach (var block in content)
            {
                if (block is JObject b && Text(b, "type") == "tool_use")
                {
                    events.Add(new ToolUseEvent
                    {
                        ToolUseId = Text(b, "id") ?? "",
                        Name = Text(b, "name") ?? "",
                        Input = b["input"] as JObject ?? new JObject(),
                    });
                }
            }
        }

        private void ParseUserMessage(JObject obj, List<ClaudeEvent> events)
        {
            // --replay-user-messages: one of our stdin messages, echoed when the CLI takes it up
            if (Flag(obj, "isReplay") == true)
            {
                events.Add(new UserMessageReplayedEvent());
                return;
            }
            if (Child(obj["message"], "content") is not JArray content)
                return;

            var results = content.OfType<JObject>().Where(b => Text(b, "type") == "tool_result").ToList();
            // A subagent's hand-back carries a structured tool_use_result next to the framed text (one
            // tool_result per message) — show its clean report and stats instead of the model-facing frame.
            var agent = results.Count == 1 ? ParseSubagent(obj["tool_use_result"] as JObject) : null;
            foreach (var b in results)
            {
                // (a backgrounded agent's launch ack has no report yet → keep the CLI's text)
                var summary = agent is { report.Length: > 0 } a ? a.report : ExtractToolResultText(b["content"]);
                events.Add(new ToolResultEvent
                {
                    ToolUseId = Text(b, "tool_use_id") ?? "",
                    IsError = Flag(b, "is_error") ?? false,
                    Summary = Truncate(summary),
                    Agent = agent?.stats,
                });
            }
        }

        /// <summary>Reads an Agent tool's <c>tool_use_result</c> (recognised by its <c>agentId</c>): the
        /// report text plus duration/tokens/tool uses. Null for every other tool.</summary>
        private static (string report, SubagentStats stats)? ParseSubagent(JObject? r)
        {
            if (r == null || string.IsNullOrEmpty(Text(r, "agentId")))
                return null;
            var report = string.Join("\n", (r["content"] as JArray ?? new JArray())
                .OfType<JObject>()
                .Where(c => Text(c, "type") == "text")
                .Select(c => Text(c, "text") ?? ""));
            return (report, new SubagentStats
            {
                Status = Text(r, "status"),
                DurationMs = Whole(r, "totalDurationMs") ?? 0,
                TotalTokens = Whole(r, "totalTokens") ?? 0,
                ToolUses = Int(r, "totalToolUseCount") ?? 0,
                Model = Text(r, "resolvedModel"),
            });
        }

        private void ParseResult(JObject obj, List<ClaudeEvent> events)
        {
            var numTurns = Int(obj, "num_turns") ?? 0;

            // The queued background-task notification is answered first, as a zero-turn "turn" of its
            // own; the user's prompt follows with a fresh system/init. Only the notification's result is
            // diverted — a zero-turn result WITHOUT a preceding notification is a real local turn
            // (/help, /usage …) and still ends the turn.
            if (_notificationPending && numTurns == 0 && string.IsNullOrEmpty(Text(obj, "parent_tool_use_id")))
            {
                _notificationPending = false;
                events.Add(new NotificationTurnResultEvent
                {
                    SessionId = Text(obj, "session_id") ?? "",
                    DurationMs = Whole(obj, "duration_ms") ?? 0,
                    CostUsd = Number(obj, "total_cost_usd") ?? 0,
                });
                return;
            }
            _notificationPending = false;

            var usage = obj["usage"] as JObject;
            long input = Whole(usage, "input_tokens") ?? 0;
            input += Whole(usage, "cache_read_input_tokens") ?? 0;
            input += Whole(usage, "cache_creation_input_tokens") ?? 0;

            var isError = Flag(obj, "is_error") ?? false;
            var authFailed = _authFailed || (isError && ClaudeAuth.IsAuthFailureText(Text(obj, "result")));
            if (string.IsNullOrEmpty(Text(obj, "parent_tool_use_id")))
                _authFailed = false; // per turn
            events.Add(new TurnResultEvent
            {
                AuthFailed = authFailed,
                SessionId = Text(obj, "session_id") ?? "",
                NumTurns = numTurns,
                IsError = isError,
                CostUsd = Number(obj, "total_cost_usd") ?? 0,
                DurationMs = Whole(obj, "duration_ms") ?? 0,
                InputTokens = input,
                OutputTokens = Whole(usage, "output_tokens") ?? 0,
                ContextInputTokens = _lastContextInput,
                ContextOutputTokens = _lastContextOutput,
                ContextWindow = MainContextWindow(obj["modelUsage"] as JObject),
                ResultText = Text(obj, "result"),
                ParentToolUseId = Text(obj, "parent_tool_use_id"),
            });
        }

        /// <summary><c>modelUsage</c> has one entry per model used in the turn (subagents and the
        /// suggestion model may add more); the main loop is the one that read the most input.</summary>
        private static long MainContextWindow(JObject? modelUsage)
        {
            long window = 0, mostInput = -1;
            foreach (var p in modelUsage?.Properties() ?? Enumerable.Empty<JProperty>())
            {
                if (!(p.Value is JObject m))
                    continue;
                var size = Whole(m, "contextWindow") ?? 0;
                if (size <= 0)
                    continue;
                var input = (Whole(m, "inputTokens") ?? 0)
                            + (Whole(m, "cacheReadInputTokens") ?? 0)
                            + (Whole(m, "cacheCreationInputTokens") ?? 0);
                if (input > mostInput)
                {
                    mostInput = input;
                    window = size;
                }
            }
            return window;
        }

        /// <summary>Answer to one of our <c>get_context_usage</c> requests, or a refused stop request (other control responses
        /// and error answers — an older CLI without the subtype — are dropped).</summary>
        private static void ParseControlResponse(JObject obj, List<ClaudeEvent> events)
        {
            var response = obj["response"] as JObject;
            var requestId = Text(response, "request_id") ?? "";
            if (requestId.StartsWith(StreamJsonInput.StopTaskRequestPrefix, StringComparison.Ordinal))
            {
                if (Text(response, "subtype") == "error")
                {
                    events.Add(new TaskStopFailedEvent
                    {
                        TaskId = requestId.Substring(StreamJsonInput.StopTaskRequestPrefix.Length),
                        Error = Text(response, "error") ?? "",
                    });
                }
                return; // a stopped task is reported by background_tasks_changed
            }
            if (Text(response, "subtype") != "success"
                || !requestId.StartsWith(StreamJsonInput.ContextUsageRequestPrefix, StringComparison.Ordinal)
                || !(response?["response"] is JObject r))
                return;

            var ev = new ContextUsageEvent
            {
                TotalTokens = Whole(r, "totalTokens") ?? 0,
                MaxTokens = Whole(r, "maxTokens") ?? 0,
                Percentage = Int(r, "percentage") ?? 0,
                AutoCompactThreshold = Whole(r, "autoCompactThreshold") ?? 0,
                AutoCompactEnabled = Flag(r, "isAutoCompactEnabled") ?? false,
                Model = Text(r, "model"),
            };
            foreach (var c in (r["categories"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
            {
                ev.Categories.Add(new ContextCategory
                {
                    Name = Text(c, "name") ?? "",
                    Tokens = Whole(c, "tokens") ?? 0,
                    Kind = Text(c, "kind") ?? "used",
                });
            }
            foreach (var f in (r["memoryFiles"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
            {
                var path = Text(f, "path") ?? "";
                ev.MemoryFiles.Add(new ContextItem
                {
                    Name = path.Substring(path.LastIndexOfAny(new[] { '/', '\\' }) + 1),
                    Detail = (Text(f, "type") is string type && type.Length > 0 ? type + " · " : "") + path,
                    Tokens = Whole(f, "tokens") ?? 0,
                });
            }
            // per tool there can be hundreds of entries — the panel shows one line per server
            foreach (var server in ((r["mcpTools"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
                         .GroupBy(t => Text(t, "serverName") ?? ""))
            {
                ev.McpServers.Add(new ContextItem
                {
                    Name = server.Key,
                    Count = server.Count(),
                    Tokens = server.Where(t => Flag(t, "isLoaded") ?? true).Sum(t => Whole(t, "tokens") ?? 0),
                });
            }
            foreach (var a in (r["agents"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
            {
                ev.Agents.Add(new ContextItem
                {
                    Name = Text(a, "agentType") ?? "",
                    Detail = Text(a, "source"),
                    Tokens = Whole(a, "tokens") ?? 0,
                });
            }
            foreach (var s in (Child(r["skills"], "skillFrontmatter") as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
            {
                ev.Skills.Add(new ContextItem
                {
                    Name = Text(s, "name") ?? "",
                    Detail = Text(s, "pluginName") ?? Text(s, "source"),
                    Tokens = Whole(s, "tokens") ?? 0,
                });
            }
            events.Add(ev);
        }

        /// <summary>tool_result content can be a plain string or an array of content blocks.</summary>
        private static string ExtractToolResultText(JToken? content)
        {
            switch (content)
            {
                case null:
                    return "";
                case JValue v:
                    return TextOf(v) ?? "";
                case JArray arr:
                {
                    var parts = new List<string>();
                    foreach (var item in arr)
                    {
                        if (item is JObject o && Text(o, "type") == "text")
                            parts.Add(Text(o, "text") ?? "");
                    }
                    return string.Join("\n", parts);
                }
                default:
                    return content.ToString();
            }
        }

        private string Truncate(string text)
        {
            if (text.Length <= MaxSummaryLength)
                return text;
            return text.Substring(0, MaxSummaryLength) + "\n… (truncated)";
        }
    }
}
