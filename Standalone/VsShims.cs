using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;

// The few Visual Studio types the shared code uses by name, rebuilt for the app. With them the shared files stay free of
// #if and the extension keeps the real ones (and their analyzers).

namespace Microsoft.VisualStudio.Shell
{
    internal static class ThreadHelper
    {
        /// <summary>Set by Program before anything else runs.</summary>
        internal static Thread? MainThread;

        public static void ThrowIfNotOnUIThread([CallerMemberName] string caller = "")
        {
            if (Thread.CurrentThread != MainThread)
                throw new InvalidOperationException(caller + " must be called on the UI thread.");
        }
    }

    /// <summary>Resource keys; the brushes behind them are set in Standalone/AppTheme.cs.</summary>
    internal static class VsBrushes
    {
        public static readonly object WindowKey = nameof(VsBrushes) + ".Window";
        public static readonly object WindowTextKey = nameof(VsBrushes) + ".WindowText";
        public static readonly object ToolWindowBackgroundKey = nameof(VsBrushes) + ".ToolWindowBackground";
        public static readonly object ToolWindowBorderKey = nameof(VsBrushes) + ".ToolWindowBorder";
        public static readonly object ToolWindowTextKey = nameof(VsBrushes) + ".ToolWindowText";
        public static readonly object ComboBoxBorderKey = nameof(VsBrushes) + ".ComboBoxBorder";
        public static readonly object PanelBorderKey = nameof(VsBrushes) + ".PanelBorder";
    }

    /// <summary>Resource keys; the styles behind them are set in Standalone/AppTheme.cs.</summary>
    internal static class VsResourceKeys
    {
        public static readonly object TextBoxStyleKey = nameof(VsResourceKeys) + ".TextBox";
        public static readonly object ComboBoxStyleKey = nameof(VsResourceKeys) + ".ComboBox";
        public static readonly object CheckBoxStyleKey = nameof(VsResourceKeys) + ".CheckBox";
        public static readonly object ButtonStyleKey = nameof(VsResourceKeys) + ".Button";
    }
}

namespace Microsoft.VisualStudio.PlatformUI
{
    internal class DialogWindow : Window
    {
        public DialogWindow() => ShowInTaskbar = false;

        // ResizeMode.NoResize already removes both buttons
        public bool HasMaximizeButton { get; set; }
        public bool HasMinimizeButton { get; set; }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            CodeAstrogator.Standalone.AppTheme.ApplyToTitleBar(this);
        }

        public bool? ShowModal()
        {
            if (Application.Current?.MainWindow is { IsVisible: true } main && main != this)
                Owner = main;
            return ShowDialog();
        }
    }
}
