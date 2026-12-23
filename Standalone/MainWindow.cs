using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using CodeAstrogator.ToolWindows;
using Microsoft.VisualStudio.Shell;
using Microsoft.Win32;

namespace CodeAstrogator.Standalone
{
    /// <summary>The app's window: the chat, or the start page while no folder is open. Folders and new windows are in the
    /// page's gear menu (<c>folder.*</c>, see <see cref="StandaloneHost.HandleFolderMessage"/>).</summary>
    internal sealed class MainWindow : Window
    {
        private const string AppName = "Code Astrogator";

        private readonly StandaloneHost _host;
        private readonly ContentControl _content = new ContentControl { Focusable = false };
        private ClaudeChatWindowControl? _chat;
        private FolderClaim? _claim;

        public MainWindow(StandaloneHost host)
        {
            _host = host;
            Title = AppName;
            Icon = BitmapFrame.Create(new Uri("pack://application:,,,/app.ico"));
            MinWidth = 420;
            MinHeight = 480;
            RestorePlacement();
            SetResourceReference(BackgroundProperty, VsBrushes.WindowKey);
            SetResourceReference(ForegroundProperty, VsBrushes.WindowTextKey);

            Content = _content;

            // only on the start page; the chat page has the same shortcuts and gets the keys first
            AddShortcut(Key.O, ModifierKeys.Control, BrowseForFolder);
            AddShortcut(Key.N, ModifierKeys.Control | ModifierKeys.Shift, StartNewWindow);
            ShowStartPage();
        }

        private void AddShortcut(Key key, ModifierKeys modifiers, Action action)
        {
            var command = new RoutedCommand();
            CommandBindings.Add(new CommandBinding(command, (_, _) => action(), (_, e) => e.CanExecute = _chat == null));
            InputBindings.Add(new KeyBinding(command, key, modifiers));
        }

        // ── folders ──────────────────────────────────────────────────────────

        /// <summary>The folder of the last session; false (start page) when there is none any more or another window has
        /// it.</summary>
        public bool OpenLastFolder()
        {
            var last = AppState.Load().RecentFolders.FirstOrDefault();
            return last != null && Directory.Exists(last) && OpenFolder(last, callOther: false);
        }

        /// <summary>Shows the chats of a folder. False when it doesn't exist or is open in another window (which then
        /// comes to the front, unless <paramref name="callOther"/> is false).</summary>
        public bool OpenFolder(string folder, bool callOther = true)
        {
            try { folder = Path.GetFullPath(folder); }
            catch { /* reported below */ }
            if (!Directory.Exists(folder))
            {
                AppState.Change(s => s.RemoveRecent(folder));
                MessageBox.Show("This folder does not exist:\n\n" + folder, AppName, MessageBoxButton.OK, MessageBoxImage.Warning);
                if (_host.Folder == null)
                    ShowStartPage();
                return false;
            }
            if (Path.GetPathRoot(folder) != folder)
                folder = folder.TrimEnd('\\', '/');
            if (string.Equals(folder, _host.Folder, StringComparison.OrdinalIgnoreCase))
                return true;

            var claim = FolderClaim.TryTake(folder, callOther, _host.ActivateChatWindow);
            if (claim == null)
                return false;
            _claim?.Dispose();
            _claim = claim;

            AppState.Change(s => s.AddRecent(folder));
            Title = AppName + " - " + folder;
            _host.Folder = folder; // an open chat view switches to this folder's chats
            if (_chat == null)
            {
                _chat = new ClaudeChatWindowControl();
                _content.Content = _chat;
                _chat.Initialize(_host);
            }
            return true;
        }

        internal void BrowseForFolder()
        {
            var dialog = new OpenFolderDialog { Title = "Open a project folder" };
            if (_host.Folder != null)
                dialog.InitialDirectory = _host.Folder;
            if (dialog.ShowDialog(this) == true)
                OpenFolder(dialog.FolderName);
        }

        internal void ShowInExplorer()
        {
            if (_host.Folder != null && Directory.Exists(_host.Folder))
                Process.Start(new ProcessStartInfo(_host.Folder) { UseShellExecute = true })?.Dispose();
        }

        /// <summary>Another window, on the start page.</summary>
        internal static void StartNewWindow() =>
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, Program.NewWindowArgument) { UseShellExecute = false })?.Dispose();

        // ── start page ───────────────────────────────────────────────────────

        private void ShowStartPage()
        {
            var page = new StackPanel { MaxWidth = 460, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24) };

            var logo = Path.Combine(AppContext.BaseDirectory, "WebUI", "logo.png");
            if (File.Exists(logo))
                page.Children.Add(new Image { Source = new BitmapImage(new Uri(logo)), Height = 120, Margin = new Thickness(0, 0, 0, 12) });
            page.Children.Add(new TextBlock
            {
                Text = AppName, FontSize = 24, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center,
            });
            var hint = new TextBlock
            {
                Text = "Open a project folder to start. Claude works in it, and each folder has its own chats.",
                TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 6, 0, 18),
            };
            hint.SetResourceReference(TextBlock.ForegroundProperty, AppTheme.DimTextKey);
            page.Children.Add(hint);

            var open = new Button
            {
                Content = "Open folder…", HorizontalAlignment = HorizontalAlignment.Center, Padding = new Thickness(20, 8, 20, 8),
            };
            open.IsDefault = true;
            open.Click += (_, _) => BrowseForFolder();
            page.Children.Add(open);

            var recent = AppState.Load().RecentFolders;
            if (recent.Count > 0)
                page.Children.Add(new TextBlock { Text = "Recent", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 24, 0, 6) });
            foreach (var folder in recent.Take(8))
            {
                var text = new StackPanel();
                text.Children.Add(new TextBlock { Text = new DirectoryInfo(folder).Name });
                var path = new TextBlock { Text = folder, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
                path.SetResourceReference(TextBlock.ForegroundProperty, AppTheme.DimTextKey);
                text.Children.Add(path);
                var row = new Button
                {
                    Content = text, ToolTip = folder, HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 0, 4),
                };
                row.Click += (_, _) => OpenFolder(folder);
                page.Children.Add(row);
            }
            _content.Content = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            AppTheme.ApplyToTitleBar(this);
        }

        // ── size and closing ─────────────────────────────────────────────────

        private void RestorePlacement()
        {
            Width = 900;
            Height = 900;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            var state = AppState.Load();
            if (state.Width < MinWidth || state.Height < MinHeight)
            {
                Height = Math.Min(Height, SystemParameters.WorkArea.Height);
                return;
            }
            Width = state.Width;
            Height = state.Height;
            // only where a monitor still is
            var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            if (screen.Contains(new Point(state.Left + 60, state.Top + 20)))
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = state.Left;
                Top = state.Top;
            }
            if (state.Maximized)
                WindowState = WindowState.Maximized;
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (_chat?.HasRunningTurn == true
                && MessageBox.Show(this, "Claude is still working. Close anyway and stop it?", AppName,
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                e.Cancel = true;
            base.OnClosing(e);
            if (e.Cancel)
                return;
            var bounds = RestoreBounds;
            if (!bounds.IsEmpty)
                AppState.Change(s =>
                {
                    s.Left = bounds.Left;
                    s.Top = bounds.Top;
                    s.Width = bounds.Width;
                    s.Height = bounds.Height;
                    s.Maximized = WindowState == WindowState.Maximized;
                });
        }

        protected override void OnClosed(EventArgs e)
        {
            _chat?.Dispose(); // saves the history, ends running turns
            _claim?.Dispose();
            base.OnClosed(e);
        }
    }
}
