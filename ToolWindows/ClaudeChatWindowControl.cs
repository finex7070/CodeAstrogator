using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CodeAstrogator.Bridge;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace CodeAstrogator.ToolWindows
{
    /// <summary>
    /// WPF content of the chat tool window: a WebView2 that serves the embedded
    /// web UI (Teil B) via a virtual-host mapping and connects it to the bridge.
    /// </summary>
    public sealed class ClaudeChatWindowControl : Grid, IDisposable
    {
        private const string VirtualHost = "codeastrogator.local"; // → WebViewBridge.PageOrigin

        /// <summary>More crashes than this within <see cref="CrashWindow"/> → stop restarting, show the retry button.</summary>
        private const int MaxCrashes = 3;
        private static readonly TimeSpan CrashWindow = TimeSpan.FromMinutes(1);

        private WebView2 _webView;
        private WebViewBridge? _bridge;
        private bool _initialized;
        private bool _disposed;
        private readonly System.Collections.Generic.Queue<DateTime> _crashes = new System.Collections.Generic.Queue<DateTime>();

        // Completes once the bridge exists (WebView2 initialized) so editor commands that open the
        // window can await it before adding files/selections to the prompt.
        private TaskCompletionSource<WebViewBridge> _bridgeReady
            = new TaskCompletionSource<WebViewBridge>(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Resolves with the bridge once WebView2 has initialized (faults if init failed).</summary>
        internal Task<WebViewBridge> BridgeReady => _bridgeReady.Task;

        public ClaudeChatWindowControl()
        {
            _webView = CreateWebView();
            Children.Add(_webView);
        }

        private static WebView2 CreateWebView() => new WebView2
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            // matches --bg dark default; avoids a white flash before the page paints
            DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x0f, 0x0f, 0x10),
        };

        /// <summary>Puts the keyboard focus into the chat's prompt field (toolbar button / hotkey): first
        /// into the WebView2 itself, then the page focuses the composer. UI thread.</summary>
        internal void FocusComposer()
        {
            Microsoft.VisualStudio.Shell.ThreadHelper.ThrowIfNotOnUIThread();
            _webView.Focus();
            _bridge?.FocusComposer();
        }

        /// <summary>Called by the tool window pane once the package is available.</summary>
        public void Initialize(CodeAstrogatorPackage package)
        {
            if (_initialized)
                return;
            _initialized = true;
            StartWebView(package);
        }

        private void StartWebView(CodeAstrogatorPackage package)
        {
            package.JoinableTaskFactory.RunAsync(async () =>
            {
                try
                {
                    await InitializeWebViewAsync(package);
                }
                catch (Exception ex)
                {
                    _bridgeReady.TrySetException(ex); // unblock awaiting editor commands
                    await package.JoinableTaskFactory.SwitchToMainThreadAsync();
                    if (!_disposed)
                        ShowFailure(package, "Failed to initialize WebView2:\n" + ex.Message);
                }
            }).Task.Forget();
        }

        /// <summary>Replaces the panel by the reason and a retry button (else only a VS restart would bring it back).</summary>
        private void ShowFailure(CodeAstrogatorPackage package, string message)
        {
            var retry = new Button
            {
                Content = "Try again",
                Margin = new Thickness(0, 12, 0, 0),
                Padding = new Thickness(12, 4, 12, 4),
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            retry.Click += (_, __) => RecreateWebView(package);
            var panel = new StackPanel { Margin = new Thickness(12) };
            var text = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap };
            text.SetResourceReference(TextBlock.ForegroundProperty, VsBrushes.ToolWindowTextKey);
            panel.Children.Add(text);
            panel.Children.Add(retry);
            Children.Clear();
            Children.Add(panel);
        }

        /// <summary>A fresh WebView2 in place of a dead one. The bridge — chat tabs, running turns — stays.</summary>
        private void RecreateWebView(CodeAstrogatorPackage package)
        {
            if (_disposed)
                return;
            if (_bridgeReady.Task.IsFaulted)
                _bridgeReady = new TaskCompletionSource<WebViewBridge>(TaskCreationOptions.RunContinuationsAsynchronously);
            Children.Clear();
            try { _webView.Dispose(); } catch { /* its process is gone */ }
            _webView = CreateWebView();
            Children.Add(_webView);
            StartWebView(package);
        }

        /// <summary>A WebView2 process ended. Without this the panel stays blank until VS restarts, while a turn may be
        /// waiting for an answer in it. GPU/utility processes are restarted by WebView2 itself.</summary>
        private void OnProcessFailed(CodeAstrogatorPackage package, CoreWebView2 core, CoreWebView2ProcessFailedKind kind)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (kind != CoreWebView2ProcessFailedKind.BrowserProcessExited
                && kind != CoreWebView2ProcessFailedKind.RenderProcessExited)
                return;
            _bridge?.OnPageLost();
            var now = DateTime.UtcNow;
            _crashes.Enqueue(now);
            while (now - _crashes.Peek() > CrashWindow)
                _crashes.Dequeue();
            var giveUp = _crashes.Count > MaxCrashes;

            package.JoinableTaskFactory.RunAsync(async () =>
            {
                await package.JoinableTaskFactory.SwitchToMainThreadAsync(alwaysYield: true); // not inside the event handler
                if (_disposed || (kind != CoreWebView2ProcessFailedKind.BrowserProcessExited && core != _webView.CoreWebView2))
                    return;
                if (giveUp)
                {
                    _crashes.Clear();
                    ShowFailure(package, "The chat view crashed several times in a row. Running turns are not affected.");
                }
                else if (kind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
                {
                    RecreateWebView(package);
                }
                else
                {
                    core.Reload();
                }
            }).Task.Forget();
        }

        private async Task InitializeWebViewAsync(CodeAstrogatorPackage package)
        {
            await package.JoinableTaskFactory.SwitchToMainThreadAsync();

            var userDataFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CodeAstrogator", "WebView2");
            Directory.CreateDirectory(userDataFolder);

            TrySetLoaderDllFolderPath();

            var environment = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
            await _webView.EnsureCoreWebView2Async(environment);
            if (_disposed)
                return;

            var core = _webView.CoreWebView2;
            core.ProcessFailed += (_, e) =>
            {
#pragma warning disable VSTHRD010 // CoreWebView2 events are raised on the UI thread
                OnProcessFailed(package, core, e.ProcessFailedKind);
#pragma warning restore VSTHRD010
            };
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDevToolsEnabled = true; // handy while the extension matures

            var webUiDir = Path.Combine(
                Path.GetDirectoryName(typeof(ClaudeChatWindowControl).Assembly.Location) ?? "",
                "WebUI");
            core.SetVirtualHostNameToFolderMapping(
                VirtualHost, webUiDir, CoreWebView2HostResourceAccessKind.Allow);

            // target="_blank" links (banner / rendered markdown) open in the system browser
            // instead of spawning a bare WebView2 popup window. File drops that open in a new
            // window (multi-file drops) are caught here too — see OnNewWindowRequested.
            core.NewWindowRequested += OnNewWindowRequested;

            if (_bridge == null)
                _bridge = new WebViewBridge(core, package);
            else
                _bridge.AttachWebView(core); // restarted after a crash
            _bridgeReady.TrySetResult(_bridge);

            // Drag & drop of files/folders → attachment chips (the CLI reads them by path).
            //
            // History: we used to set AllowExternalDrop=false and try to handle the OS drop via WPF
            // routed events (DragOver/Drop). That forwarding is NOT contractual and simply does not
            // happen in the current WebView2 runtime — AllowExternalDrop=false just makes Chromium
            // REJECT the drop (the "no-drop" cursor the user saw everywhere). No WPF route, tunneling
            // or bubbling, ever fired.
            //
            // Fix: let Chromium ACCEPT the drop (AllowExternalDrop=true). The page has no JS drop
            // handler, so Chromium's default action for a dropped file is to NAVIGATE to its
            // file:// URL. We intercept that navigation (OnNavigationStarting / OnNewWindowRequested),
            // CANCEL it (never let the SPA navigate away), and recover the real local path from the
            // URL → AddFileAttachments. This keeps real paths AND folder support, and relies only on
            // documented CoreWebView2 navigation events instead of fragile drag-event forwarding.
            _webView.AllowExternalDrop = true;
            core.NavigationStarting += OnNavigationStarting;

            core.Navigate($"https://{VirtualHost}/index.html");
        }

        /// <summary>Cancels file:// navigations caused by dropping a file onto the page and turns
        /// them into attachments instead (keeps the SPA from navigating away to the file).</summary>
        private void OnNavigationStarting(object sender, CoreWebView2NavigationStartingEventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread(); // CoreWebView2 events are raised on the UI thread
            if (IsFileUri(e.Uri))
            {
                e.Cancel = true; // do not navigate the app to the dropped file
                AttachDroppedFileUri(e.Uri);
                return;
            }
            // Anything else that is not our page (a web link dropped onto the panel) must not replace it: the chat
            // would be gone, and the site would sit where the bridge listens.
            if (!WebViewBridge.IsOwnPage(e.Uri))
                e.Cancel = true;
        }

        /// <summary>Opens real web links (target="_blank") in the system browser; turns file://
        /// "new window" requests (e.g. a multi-file drop) into attachments.</summary>
        private void OnNewWindowRequested(object sender, CoreWebView2NewWindowRequestedEventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread(); // CoreWebView2 events are raised on the UI thread
            e.Handled = true; // never spawn a bare WebView2 popup
            var uri = e.Uri;
            if (string.IsNullOrEmpty(uri))
                return;
            if (IsFileUri(uri))
            {
                AttachDroppedFileUri(uri);
                return;
            }
            if (WebViewBridge.IsOwnPage(uri))
                return; // a relative link — there is no such page
            // Only follow real web links — never let the page launch arbitrary local schemes.
            if (!uri.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
                && !uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                && !uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                return;
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = uri,
                    UseShellExecute = true,
                });
            }
            catch
            {
                // no browser / blocked — best-effort, nothing to surface
            }
        }

        private static bool IsFileUri(string? uri) =>
            !string.IsNullOrEmpty(uri) && uri!.StartsWith("file:", StringComparison.OrdinalIgnoreCase);

        /// <summary>Converts a dropped file:// URL to a local path and attaches it (UI thread).</summary>
        private void AttachDroppedFileUri(string uri)
        {
            ThreadHelper.ThrowIfNotOnUIThread(); // called from UI-thread navigation events
            string? path = null;
            try { path = new Uri(uri).LocalPath; } // file:///C:/a%20b/f.png → C:\a b\f.png (decodes %20)
            catch { /* malformed URL — ignore */ }
            if (!string.IsNullOrEmpty(path))
                _bridge?.AddFileAttachments(new[] { path! });
        }

        /// <summary>
        /// The VSIX carries WebView2Loader.dll under runtimes\win-{arch}\native;
        /// point the SDK there explicitly so probing never depends on the host process dir.
        /// </summary>
        private static void TrySetLoaderDllFolderPath()
        {
            try
            {
                var baseDir = Path.GetDirectoryName(typeof(ClaudeChatWindowControl).Assembly.Location) ?? "";
                var arch = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture
                    .ToString().ToLowerInvariant();
                var loaderDir = Path.Combine(baseDir, "runtimes", "win-" + arch, "native");
                if (File.Exists(Path.Combine(loaderDir, "WebView2Loader.dll")))
                    CoreWebView2Environment.SetLoaderDllFolderPath(loaderDir);
            }
            catch
            {
                // loader already resolved elsewhere — fine
            }
        }

        public void Dispose()
        {
            ThreadHelper.ThrowIfNotOnUIThread(); // disposed by the tool window on the UI thread
            _disposed = true;
            _bridge?.Dispose();
            _bridge = null;
            try { _webView.Dispose(); } catch { /* its process is gone */ }
        }
    }
}
