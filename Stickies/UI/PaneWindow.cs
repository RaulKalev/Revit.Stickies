using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using MaterialDesignThemes.Wpf;

namespace Stickies.UI
{
    /// <summary>
    /// A floating, modeless window around the Stickies panel, used when Revit's docked pane is not available in this
    /// session (the add-in was loaded after Revit started, e.g. with ricaun AppLoader). Same panel, same behaviour. The
    /// panel's header is the title bar, as in the other RK Tools windows: it moves the window and holds its buttons.
    /// </summary>
    public sealed class PaneWindow : Window
    {
        private readonly MarkupPane _panel;
        private readonly PackIcon _sizeIcon = Glyph(PackIconKind.WindowMaximize);
        private readonly Button _size;

        public PaneWindow(MarkupPane panel, IntPtr owner)
        {
            _panel = panel;
            Title = "Stickies";
            Width = 420;
            Height = 780;
            MinWidth = 320;
            MinHeight = 360;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            if (panel.TryFindResource("Window.Background") is Brush background) Background = background;
            if (owner != IntPtr.Zero) new WindowInteropHelper(this) { Owner = owner };

            WindowChrome.SetWindowChrome(this, new WindowChrome
            {
                CaptionHeight = 40, CornerRadius = new CornerRadius(0), GlassFrameThickness = new Thickness(0, 0, 0, 1),
                NonClientFrameEdges = NonClientFrameEdges.None, ResizeBorderThickness = new Thickness(6), UseAeroCaptionButtons = false
            });
            _size = CaptionButton(_sizeIcon, "CaptionButton", "Maximize");
            _size.Click += (s, e) =>
            {
                if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
                else SystemCommands.MaximizeWindow(this);
            };
            var close = CaptionButton(Glyph(PackIconKind.WindowClose), "CaptionCloseButton", "Close");
            close.Click += (s, e) => Close();
            panel.CaptionButtons.Children.Add(_size);
            panel.CaptionButtons.Children.Add(close);

            StateChanged += (s, e) => OnStateChanged();
            Content = panel;
        }

        /// <summary>Hands the panel back (to be put into the docked pane's host again).</summary>
        public FrameworkElement Release()
        {
            if (Content == null) return null;
            Content = null;
            _panel.CaptionButtons.Children.Clear();
            _panel.Margin = new Thickness(0);
            return _panel;
        }

        private void OnStateChanged()
        {
            if (Content == null) return;
            // A maximized window with its own frame reaches past the work area by the resize frame.
            var maximized = WindowState == WindowState.Maximized;
            var frame = SystemParameters.WindowResizeBorderThickness;
            _panel.Margin = maximized ? new Thickness(frame.Left + 4, frame.Top + 4, frame.Right + 4, frame.Bottom + 4) : new Thickness(0);
            _sizeIcon.Kind = maximized ? PackIconKind.WindowRestore : PackIconKind.WindowMaximize;
            Describe(_size, maximized ? "Restore down" : "Maximize");
        }

        private static PackIcon Glyph(PackIconKind kind) => new PackIcon { Kind = kind, Width = 14, Height = 14 };

        private static Button CaptionButton(PackIcon icon, string style, string name)
        {
            var button = new Button { Content = icon, Height = double.NaN }; // as high as the header, in line with its icons
            button.SetResourceReference(StyleProperty, style);
            Describe(button, name);
            return button;
        }

        private static void Describe(Button button, string name)
        {
            button.ToolTip = name;
            AutomationProperties.SetName(button, name);
        }
    }
}
