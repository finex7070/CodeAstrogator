using Newtonsoft.Json.Linq;

namespace CodeAstrogator.Core
{
    /// <summary>What the Model·Mode popover sets for one chat tab. Kept with the open tab and brought back with it after a
    /// restart — but not with a chat from the history: an old chat must not silently return in Bypass.</summary>
    public sealed class ChatModeSettings
    {
        public string Model { get; set; } = "";   // "" = the CLI's default
        public string Effort { get; set; } = "high";
        public bool Ultracode { get; set; }
        public string PermissionMode { get; set; } = "ask";

        // CLI 2.1.x accepts exactly these
        public static bool IsEffort(string? value) => value is "low" or "medium" or "high" or "xhigh" or "max";
        public static bool IsPermissionMode(string? value) => value is "ask" or "acceptEdits" or "plan" or "bypass";

        public JObject ToJson() => new JObject
        {
            ["model"] = Model,
            ["effort"] = Effort,
            ["ultracode"] = Ultracode,
            ["permissionMode"] = PermissionMode,
        };

        /// <summary>Takes over what <paramref name="saved"/> holds; anything missing or unknown stays as it is.</summary>
        public void Apply(JObject? saved)
        {
            if (saved == null)
                return;
            if (saved["model"] is JValue { Type: JTokenType.String } model)
                Model = (string)model!;
            if (saved["effort"] is JValue { Type: JTokenType.String } effort && IsEffort((string)effort!))
                Effort = (string)effort!;
            if (saved["ultracode"] is JValue { Type: JTokenType.Boolean } ultracode)
                Ultracode = (bool)ultracode;
            if (saved["permissionMode"] is JValue { Type: JTokenType.String } mode && IsPermissionMode((string)mode!))
                PermissionMode = (string)mode!;
        }
    }
}
