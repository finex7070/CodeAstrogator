using Newtonsoft.Json.Linq;

namespace CodeAstrogator.Core
{
    /// <summary>What the parts of a chat tab (end-of-turn review, Remote Control) need from the tab itself.</summary>
    internal interface IChatTab
    {
        /// <summary>A turn runs (or waits for an answer).</summary>
        bool IsTurnRunning { get; }

        /// <summary>Host→web message of this tab. Any thread.</summary>
        void Post(JObject message);

        /// <summary>A system line in the chat. Any thread.</summary>
        void Note(string text);

        /// <summary>An error the user has to notice (notification bar). Any thread.</summary>
        void Error(string text);
    }
}
