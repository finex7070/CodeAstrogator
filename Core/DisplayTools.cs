using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;

namespace CodeAstrogator.Core
{
    /// <summary>
    /// Two MCP tools the in-process server (<see cref="McpPermissionBridge"/>, server <c>vsbridge</c>) offers the
    /// model besides the permission hook: <c>show_path</c> (a file/folder card with an Open button) and
    /// <c>show_image</c> (an image embedded in the chat, zoomable). The chat renders the card from the
    /// <c>tool_use</c> in the stream; the server only validates the path and answers the model, so a bad path
    /// comes back as a tool error the model can react to (and the card shows it). UI-free → unit-tested.
    /// </summary>
    public static class DisplayTools
    {
        public const string ShowPath = "show_path";
        public const string ShowImage = "show_image";

        /// <summary>Full tool names as the model / the stream see them (mcp__&lt;server&gt;__&lt;tool&gt;).</summary>
        public const string ShowPathRef = "mcp__" + McpPermissionBridge.ServerName + "__" + ShowPath;
        public const string ShowImageRef = "mcp__" + McpPermissionBridge.ServerName + "__" + ShowImage;

        /// <summary>Same limit as the attachment preview that renders the image (WebViewBridge).</summary>
        public const long ImageMaxBytes = 16 * 1024 * 1024;

        public static readonly HashSet<string> ImageExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".svg", ".ico", ".apng", ".avif" };

        public static bool IsDisplayTool(string? name) => name == ShowPath || name == ShowImage;

        /// <summary>True for the stream/permission name of one of these tools (mcp__vsbridge__show_*).</summary>
        public static bool IsDisplayToolRef(string? toolName) => toolName == ShowPathRef || toolName == ShowImageRef;

        private static string InHost => AppInfo.HostName == "Visual Studio" ? " in Visual Studio" : "";

        /// <summary>The tools/list entries.</summary>
        public static IEnumerable<JObject> ToolDefinitions()
        {
            yield return new JObject
            {
                ["name"] = ShowPath,
                ["description"] =
                    "Show the user a file or folder in the Code Astrogator chat" + InHost + ", as a card with an "
                    + "Open button (a file opens in its default program, a folder in Windows Explorer). Use it when "
                    + "you want to point the user to something on disk they will likely want to open — a build "
                    + "output, a generated report, a log, an export folder. Use an absolute path. Not needed for "
                    + "files you only read or edited.",
                ["inputSchema"] = new JObject
                {
                    ["type"] = "object",
                    ["properties"] = new JObject
                    {
                        ["path"] = new JObject { ["type"] = "string", ["description"] = "Absolute path of the file or folder." },
                        ["caption"] = new JObject { ["type"] = "string", ["description"] = "Optional short note shown on the card (what it is / why it matters)." },
                    },
                    ["required"] = new JArray { "path" },
                },
                ["annotations"] = ReadOnlyAnnotations("Show a file or folder"),
            };
            yield return new JObject
            {
                ["name"] = ShowImage,
                ["description"] =
                    "Show the user an image file embedded in the Code Astrogator chat" + InHost + " (they can "
                    + "click it to zoom). Use it when an image is the result or helps explain something — a "
                    + "screenshot, a rendered chart, a generated texture or diagram. Use an absolute path; "
                    + "PNG, JPEG, GIF, BMP, WebP, SVG, ICO or AVIF up to 16 MB.",
                ["inputSchema"] = new JObject
                {
                    ["type"] = "object",
                    ["properties"] = new JObject
                    {
                        ["path"] = new JObject { ["type"] = "string", ["description"] = "Absolute path of the image file." },
                        ["caption"] = new JObject { ["type"] = "string", ["description"] = "Optional caption shown under the image." },
                    },
                    ["required"] = new JArray { "path" },
                },
                ["annotations"] = ReadOnlyAnnotations("Show an image"),
            };
        }

        // Read-only: the tools change nothing — lets the CLI run them in plan mode too.
        private static JObject ReadOnlyAnnotations(string title) => new JObject
        {
            ["title"] = title,
            ["readOnlyHint"] = true,
            ["destructiveHint"] = false,
            ["openWorldHint"] = false,
        };

        /// <summary>Validates one call and returns the text for the model (isError = the card shows a failure).</summary>
        public static (string text, bool isError) Handle(string name, JObject? arguments,
            Func<string, bool>? fileExists = null, Func<string, bool>? directoryExists = null,
            Func<string, long>? fileLength = null, string? workspace = null)
        {
            fileExists ??= File.Exists;
            directoryExists ??= Directory.Exists;
            fileLength ??= p => new FileInfo(p).Length;

            var path = (arguments?.Value<string>("path") ?? "").Trim().Trim('"');
            if (path.Length == 0)
                return ("Missing \"path\".", true);
            if (!IsAbsolute(path))
                return ("Use an absolute path (got \"" + path + "\").", true);
            // these tools run without asking, so the path must not make Windows sign in to some host
            if (NetworkPaths.IsUncOrDevice(path) && !NetworkPaths.IsOnShareOf(path, workspace))
                return ("Network paths can only be shown from the share the workspace is on. Copy the file into the "
                    + "workspace, or tell the user the path: " + path, true);

            try
            {
                if (name == ShowPath)
                {
                    if (directoryExists(path))
                        return ("Shown to the user as a folder card with an Open button: " + path, false);
                    if (fileExists(path))
                        return ("Shown to the user as a file card with an Open button: " + path, false);
                    return ("Not found: " + path, true);
                }
                if (name == ShowImage)
                {
                    if (!fileExists(path))
                        return (directoryExists(path) ? "That is a folder, not an image file: " + path : "Not found: " + path, true);
                    var ext = Path.GetExtension(path) ?? "";
                    if (!ImageExtensions.Contains(ext))
                        return ("Not a supported image type (" + (ext.Length > 0 ? ext : "no extension")
                            + "). Supported: PNG, JPEG, GIF, BMP, WebP, SVG, ICO, AVIF. For other files use show_path.", true);
                    var size = fileLength(path);
                    if (size > ImageMaxBytes)
                        return ("The image is too large to embed (" + (size / (1024 * 1024)) + " MB, limit 16 MB). Use show_path instead.", true);
                    return ("Shown to the user, embedded in the chat: " + path, false);
                }
            }
            catch (Exception ex)
            {
                return ("Could not check the path: " + ex.Message, true);
            }
            return ("Unknown tool: " + name, true);
        }

        /// <summary>Drive path (<c>C:\…</c> / <c>C:/…</c>) or UNC share (<c>\\server\…</c>). The server does not know
        /// the CLI's working directory, so a relative path could not be resolved reliably.</summary>
        internal static bool IsAbsolute(string path) =>
            (path.Length >= 3 && char.IsLetter(path[0]) && path[1] == ':' && (path[2] == '\\' || path[2] == '/'))
            || path.StartsWith("\\\\", StringComparison.Ordinal);

        /// <summary>A plain MCP tools/call result (one text block).</summary>
        public static JObject BuildResult(JToken? id, string text, bool isError) => new JObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id?.DeepClone(),
            ["result"] = new JObject
            {
                ["content"] = new JArray { new JObject { ["type"] = "text", ["text"] = text } },
                ["isError"] = isError,
            },
        };
    }
}
