using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CodeAstrogator.Core
{
    /// <summary>
    /// Builds the stdin line for <c>claude -p --input-format stream-json</c>: one user message,
    /// terminated by a newline. The process host closes stdin right after it — still one process per
    /// turn (the persistent bidirectional mode stays removed, see docs/NOTES.md).
    /// <para>
    /// Why stream-json instead of a plain-text prompt: the CLI emits <c>prompt_suggestion</c> only in
    /// this mode (plain text: generated but never surfaced — CLI 2.1.287), and it accepts content
    /// blocks such as images directly (<see cref="CliImageAttachments"/>). <c>@path</c> expansion and
    /// slash commands work the same.
    /// </para>
    /// </summary>
    public static class StreamJsonInput
    {
        /// <summary>
        /// Serializes <paramref name="prompt"/> (plus the images in <paramref name="imagePaths"/> as
        /// base64 <c>image</c> blocks after the text) as a user message. Content is an array of blocks
        /// (CLI 2.1.162 rejected a plain-string content). Non-ASCII is escaped as <c>\uXXXX</c>, so the
        /// line survives whatever encoding the redirected stdin uses under .NET Framework. An image that
        /// cannot be read is replaced by a short text note rather than failing the turn.
        /// </summary>
        public static string BuildUserMessage(string prompt, IEnumerable<string>? imagePaths = null)
        {
            var content = new JArray
            {
                new JObject { ["type"] = "text", ["text"] = prompt ?? "" },
            };
            foreach (var path in imagePaths ?? Array.Empty<string>())
            {
                var mediaType = CliImageAttachments.MediaTypeFor(path) ?? "image/png";
                string data;
                try
                {
                    data = Convert.ToBase64String(File.ReadAllBytes(path));
                }
                catch (Exception ex)
                {
                    content.Add(new JObject
                    {
                        ["type"] = "text",
                        ["text"] = $"(The attached image {path} could not be read: {ex.Message})",
                    });
                    continue;
                }
                content.Add(new JObject
                {
                    ["type"] = "image",
                    ["source"] = new JObject
                    {
                        ["type"] = "base64",
                        ["media_type"] = mediaType,
                        ["data"] = data,
                    },
                });
            }

            var message = new JObject
            {
                ["type"] = "user",
                ["message"] = new JObject
                {
                    ["role"] = "user",
                    ["content"] = content,
                },
            };
            return JsonConvert.SerializeObject(message, new JsonSerializerSettings
            {
                StringEscapeHandling = StringEscapeHandling.EscapeNonAscii,
                Formatting = Formatting.None,
            }) + "\n";
        }

        /// <summary>Prefix of the <c>request_id</c> of our context-usage requests; the parser only turns a
        /// <c>control_response</c> carrying it into a <see cref="ContextUsageEvent"/>.</summary>
        public const string ContextUsageRequestPrefix = "astrogator-context-";

        /// <summary>
        /// The undocumented stream-json control request behind the "Context" breakdown
        /// (<c>{"subtype":"get_context_usage"}</c>, CLI 2.1.294). The CLI answers it locally — no model
        /// call, no cost — with a <c>control_response</c> listing the context by category (system prompt,
        /// tools, memory files, skills, messages, free space …). Written right after the turn's
        /// <c>result</c>, before stdin closes; the CLI still answers it then. A CLI that does not know the
        /// subtype answers with an error response, which is ignored.
        /// </summary>
        public static string BuildContextUsageRequest(string requestId) =>
            new JObject
            {
                ["type"] = "control_request",
                ["request_id"] = requestId,
                ["request"] = new JObject { ["subtype"] = "get_context_usage" },
            }.ToString(Formatting.None) + "\n";

        /// <summary>Prefix of the <c>request_id</c> of our stop requests; the task id follows, so an error answer names its task.</summary>
        public const string StopTaskRequestPrefix = "astrogator-stop-";

        /// <summary>
        /// Control request that stops one running task and nothing else: a background agent has no process of its own to kill
        /// (measured 2.1.355: the agent and the commands it runs are reported as stopped, other tasks go on).
        /// </summary>
        public static string BuildStopTaskRequest(string taskId) =>
            new JObject
            {
                ["type"] = "control_request",
                ["request_id"] = StopTaskRequestPrefix + taskId,
                ["request"] = new JObject { ["subtype"] = "stop_task", ["task_id"] = taskId },
            }.ToString(Formatting.None) + "\n";
    }
}
