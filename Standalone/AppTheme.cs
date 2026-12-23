using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.VisualStudio.Shell;
using Microsoft.Win32;

namespace CodeAstrogator.Standalone
{
    /// <summary>Dark or light for everything around the web page: WPF's Fluent theme plus the brushes and styles the shared
    /// windows ask for by their Visual Studio keys. The colors are the page's own (WebUI/app.css).</summary>
    internal static class AppTheme
    {
        public static readonly object AccentKey = "App.Accent";
        public static readonly object DimTextKey = "App.DimText";
        public static readonly object ElevatedKey = "App.Elevated";

        private static bool? _dark;

        /// <summary>What a theme mode (dark|light|auto) means right now; auto follows Windows.</summary>
        public static bool IsDark(string mode) => mode switch
        {
            "dark" => true,
            "light" => false,
            _ => WindowsUsesDarkApps(),
        };

        private static bool WindowsUsesDarkApps()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return key?.GetValue("AppsUseLightTheme") is not int light || light == 0;
            }
            catch
            {
                return true;
            }
        }

        public static void Apply(bool dark)
        {
            var app = Application.Current;
            if (app == null || _dark == dark)
                return;
            _dark = dark;
            app.ThemeMode = dark ? ThemeMode.Dark : ThemeMode.Light;

            var r = app.Resources;
            void Set(object key, string color)
            {
                var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
                brush.Freeze();
                r[key] = brush;
            }
            Set(VsBrushes.WindowKey, dark ? "#1a1a1c" : "#f3f3f3");
            Set(VsBrushes.WindowTextKey, dark ? "#e6e6e6" : "#1f1f1f");
            Set(VsBrushes.ToolWindowBackgroundKey, dark ? "#0f0f10" : "#ffffff");
            Set(VsBrushes.ToolWindowTextKey, dark ? "#e6e6e6" : "#1f1f1f");
            Set(VsBrushes.ToolWindowBorderKey, dark ? "#2a2a2d" : "#e1e1e3");
            Set(VsBrushes.PanelBorderKey, dark ? "#2a2a2d" : "#e1e1e3");
            Set(VsBrushes.ComboBoxBorderKey, dark ? "#3a3a3e" : "#c8c8cc");
            Set(ElevatedKey, dark ? "#232325" : "#ffffff");
            Set(DimTextKey, dark ? "#8a8a8f" : "#6a6a70");
            Set(AccentKey, dark ? "#8d5fc7" : "#6a3fa0");

            // the shared windows set these styles by key; behind them is the theme's normal look
            void Style(object key, Type type) => r[key] = new Style(type, app.TryFindResource(type) as Style);
            Style(VsResourceKeys.TextBoxStyleKey, typeof(TextBox));
            Style(VsResourceKeys.ComboBoxStyleKey, typeof(ComboBox));
            Style(VsResourceKeys.CheckBoxStyleKey, typeof(CheckBox));
            Style(VsResourceKeys.ButtonStyleKey, typeof(Button));

            foreach (Window window in app.Windows)
                ApplyToTitleBar(window);
        }

        /// <summary>Dark or light title bar (Windows draws it). For new windows call it from OnSourceInitialized.</summary>
        public static void ApplyToTitleBar(Window window)
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero)
                return;
            var dark = _dark == true ? 1 : 0;
            _ = DwmSetWindowAttribute(handle, UseImmersiveDarkMode, ref dark, sizeof(int)); // unknown before Windows 10 2004
            // Windows 10 repaints a visible title bar only when it changes between active and inactive
            var active = window.IsActive ? 1 : 0;
            SendMessage(handle, WmNcActivate, 1 - active, 0);
            SendMessage(handle, WmNcActivate, active, 0);
        }

        private const int UseImmersiveDarkMode = 20;
        private const int WmNcActivate = 0x86;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        [DllImport("user32.dll")]
        private static extern nint SendMessage(IntPtr window, int message, nint wParam, nint lParam);
    }
}
