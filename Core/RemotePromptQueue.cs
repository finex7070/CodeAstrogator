using System;
using Newtonsoft.Json.Linq;

namespace CodeAstrogator.Core
{
    /// <summary>
    /// The one prompt that is on its way from the panel to a running Remote Control session: sent at once, or held while
    /// Claude works there and sent at the next idle poll. Reports each step to the page as
    /// <c>remote.prompt { state: sending|queued|sent|error|cancelled, message?, held? }</c>. UI thread only.
    /// </summary>
    internal sealed class RemotePromptQueue
    {
        private sealed class Prompt
        {
            public string Text = "";
            /// <summary>The page has sent it as a normal prompt already, so it is not in the input any more — what
            /// can't be sent goes back there.</summary>
            public bool Held;
        }

        private readonly Action<JObject> _post;
        private readonly Action<string> _send;
        private Prompt? _waiting;
        private Prompt? _sending;

        /// <param name="post">Host→web message.</param>
        /// <param name="send">Starts sending a text; its end is reported through <see cref="Sent"/>.</param>
        public RemotePromptQueue(Action<JObject> post, Action<string> send)
        {
            _post = post;
            _send = send;
        }

        /// <summary>A prompt from the panel. <paramref name="canPrompt"/>: the session takes prompts from here;
        /// <paramref name="busy"/>: Claude works there right now.</summary>
        public void Submit(string text, bool held, bool canPrompt, bool busy)
        {
            var prompt = new Prompt { Text = text, Held = held };
            if (!canPrompt)
                Report(prompt, "error", "Prompts from the panel need a remote session that runs in the background "
                    + "(Claude Code CLI 2.1.29x or newer). Use the terminal instead.");
            else if (_sending != null || _waiting != null)
                Report(prompt, "error", "A prompt is already on its way to the remote session.");
            else if (busy)
                Report(_waiting = prompt, "queued");
            else
                Send(prompt);
        }

        /// <summary>The session is idle: a waiting prompt goes out.</summary>
        public void OnIdle()
        {
            if (_waiting == null || _sending != null)
                return;
            var prompt = _waiting;
            _waiting = null;
            Send(prompt);
        }

        /// <summary>The text under way arrived (<paramref name="error"/> null) or did not.</summary>
        public void Sent(string? error)
        {
            var prompt = _sending;
            _sending = null;
            if (prompt != null)
                Report(prompt, error == null ? "sent" : "error", error);
        }

        /// <summary>Takes a waiting prompt back.</summary>
        public void Cancel() => DropWaiting("cancelled", null);

        /// <summary>Remote Control ended: a waiting prompt can't go out any more.</summary>
        public void SessionEnded() => DropWaiting("error",
            "Remote control ended — the waiting prompt was not sent. It is still in the input.");

        /// <summary>Another session takes over: nothing waits for it yet.</summary>
        public void Reset() => _waiting = null;

        private void DropWaiting(string state, string? message)
        {
            var prompt = _waiting;
            _waiting = null;
            if (prompt != null)
                Report(prompt, state, message);
        }

        private void Send(Prompt prompt)
        {
            _sending = prompt;
            Report(prompt, "sending");
            _send(prompt.Text);
        }

        private void Report(Prompt prompt, string state, string? message = null)
        {
            var msg = new JObject { ["type"] = "remote.prompt", ["state"] = state };
            if (message != null)
                msg["message"] = message;
            if (prompt.Held)
                msg["held"] = true; // the input holds something else by now → leave it alone
            _post(msg);
            if (prompt.Held && (state == "error" || state == "cancelled"))
                _post(new JObject { ["type"] = "composer.append", ["text"] = prompt.Text });
        }
    }
}
