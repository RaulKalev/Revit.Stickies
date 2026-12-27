using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MaterialDesignThemes.Wpf;
using Stickies.Overlay;
using Stickies.Session;
using Stickies.UI.ViewModels;

namespace Stickies.UI
{
    /// <summary>
    /// The pane's UI, placed into the shell's host on every load (see Shell/PaneShell). Everything in here is reloadable.
    /// Bound to <see cref="PaneViewModel"/>; code-behind handles appearance, list gestures, where the list and the issue go
    /// for the pane's size (<see cref="PaneLayout"/>), menus and the folder picker only.
    /// </summary>
    public partial class MarkupPane : UserControl
    {
        private readonly ThemeManager _theme;
        private readonly OverlayState _overlay;

        public MarkupPane(OverlayState overlay, MarkupSession session, IRevitHost host, IMarkerSink markers = null)
        {
            _overlay = overlay ?? throw new ArgumentNullException(nameof(overlay));
            ViewModel = new PaneViewModel(session, host, markers);
            InitializeComponent();
            DataContext = ViewModel;
            _theme = new ThemeManager(this);
            _theme.ApplyTheme();
            ViewModel.ShowTips = !_theme.Preferences.TipsRead;

            UpdateShowButton();
            // Subscribe only while shown, so a pane left behind by a hot reload does not stay subscribed.
            Loaded += (s, e) =>
            {
                _overlay.Changed -= OnOverlayChanged;
                _overlay.Changed += OnOverlayChanged;
                UpdateShowButton();
                ApplyTextSize();
            };
            Unloaded += (s, e) => _overlay.Changed -= OnOverlayChanged;

            ViewModel.PropertyChanged += OnViewModelPropertyChanged;
            ViewModel.Web.PropertyChanged += OnWebCardChanged;
            PreviewKeyDown += OnPreviewKeyDown;
            SizeChanged += (s, e) => ArrangeParts();
            ArrangeParts();
        }

        public PaneViewModel ViewModel { get; }

        public MarkupSession Session => ViewModel.Session;

        public ThemeManager Theme => _theme;

        /// <summary>How the list and the issue are placed for the pane's present size.</summary>
        public PaneArrangement Arrangement { get; private set; } = PaneArrangement.Stacked;

        /// <summary>Where <see cref="PaneWindow"/> puts its window buttons; they take the pane's styles and appearance.</summary>
        internal StackPanel CaptionButtons => WindowButtons;

        /// <summary>Asks for a folder; returns null when cancelled. Replaceable so the harness can answer.</summary>
        public Func<string> PickFolder { get; set; } = ShowFolderDialog;

        // ------------------------------------------------------------------ issue

        private void OnViewModelPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            // Between two issues only the text changes; the places are set when the first one opens and the last one closes.
            if (e.PropertyName == nameof(PaneViewModel.HasEditor)) ArrangeParts();
            if (e.PropertyName == nameof(PaneViewModel.HasRows)) UpdateTips();
            if (e.PropertyName == nameof(PaneViewModel.ShowTips))
            {
                UpdateTips();
                if (_theme.Preferences.TipsRead == ViewModel.ShowTips)
                {
                    _theme.Preferences.TipsRead = !ViewModel.ShowTips;
                    _theme.Save();
                }
            }
            if (e.PropertyName != nameof(PaneViewModel.Editor) || ViewModel.Editor == null) return;

            EditorScroll.ScrollToTop();
            if (ViewModel.Editor.IsNew) FocusTitle();
            // The list may have become lower, or the issue was opened from its marker: keep its row in sight.
            Dispatcher.BeginInvoke(new Action(() => { if (ViewModel.Selected != null) IssueList.ScrollIntoView(ViewModel.Selected); }), DispatcherPriority.Loaded);
        }

        private void OnWebCardChanged(object sender, PropertyChangedEventArgs e)
        {
            if (!string.IsNullOrEmpty(e.PropertyName) || WebCard.Visibility == Visibility.Visible == ShowsWebCard) return;
            ArrangeParts();
            if (ViewModel.Web.ShowsCode) Dispatcher.BeginInvoke(new Action(() => Keyboard.Focus(CodeBox)), DispatcherPriority.Input);
        }

        private void Edit_Click(object sender, RoutedEventArgs e) => FocusTitle();

        private void FocusTitle() =>
            Dispatcher.BeginInvoke(new Action(() => { TitleBox.Focus(); Keyboard.Focus(TitleBox); }), DispatcherPriority.Input);

        // ------------------------------------------------------------------ layout

        /// <summary>Windows "Text size": scales the whole pane, because WPF does not follow that setting on its own.</summary>
        private void ApplyTextSize()
        {
            var scale = ThemeManager.TextScaleFactor;
            if (Math.Abs(scale - _textScale) < 0.001) return;
            _textScale = scale;
            Root.LayoutTransform = Math.Abs(scale - 1) < 0.001 ? Transform.Identity : new ScaleTransform(scale, scale);
            ArrangeParts();
        }

        private double _textScale = 1;

        /// <summary>
        /// Places the list and the issue for the pane's size: one above the other when it is docked at the side, side by side
        /// when it is wide (docked at the bottom, a large window), one at a time when there is no room for both.
        /// </summary>
        private void ArrangeParts()
        {
            // Before the first layout pass there is no size yet: assume the usual tall, narrow pane.
            var width = ActualWidth > 0 ? ActualWidth / _textScale : 380;
            var height = ActualHeight > 0 ? ActualHeight / _textScale : 800;
            Arrangement = PaneLayout.Choose(width, height);
            var hasEditor = ViewModel.HasEditor;
            var wide = Arrangement == PaneArrangement.SideBySide;
            var single = Arrangement == PaneArrangement.OneAtATime;

            var low = PaneLayout.IsLow(height);
            HeaderRow.Height = new GridLength(low ? 40 : 52);
            Identity.Orientation = low ? Orientation.Horizontal : Orientation.Vertical;
            ModelCaption.Margin = new Thickness(low ? 8 : 0, low ? 2 : 0, 0, 0);

            var none = new GridLength(0);
            var all = new GridLength(1, GridUnitType.Star);
            var prefs = _theme.Preferences;

            var stacked = Arrangement == PaneArrangement.Stacked && hasEditor;
            var share = PaneLayout.Share(prefs.ListShareStacked);
            ListRow.Height = single && hasEditor ? none : stacked ? new GridLength(share, GridUnitType.Star) : all;
            ListRow.MinHeight = stacked ? PaneLayout.MinListHeight : 0;
            EditorRow.Height = stacked ? new GridLength(1 - share, GridUnitType.Star) : single && hasEditor ? all : none;
            EditorRow.MinHeight = stacked ? PaneLayout.MinIssueHeight : 0;

            share = PaneLayout.Share(prefs.ListShareWide);
            ListColumn.Width = wide ? new GridLength(share, GridUnitType.Star) : all;
            ListColumn.MinWidth = wide ? PaneLayout.MinListWidth : 0;
            EditorColumn.Width = wide ? new GridLength(1 - share, GridUnitType.Star) : none;
            EditorColumn.MinWidth = wide ? PaneLayout.MinIssueWidth : 0;

            foreach (var part in new FrameworkElement[] { EditorPart, NoIssueOpen })
            {
                Grid.SetRow(part, wide ? 0 : 2);
                Grid.SetColumn(part, wide ? 2 : 0);
                part.Margin = new Thickness(0, wide || single ? 10 : 0, 0, 0);
            }
            ListPart.Visibility = single && hasEditor ? Visibility.Collapsed : Visibility.Visible;
            NoIssueOpen.Visibility = wide && !hasEditor ? Visibility.Visible : Visibility.Collapsed;

            PartsSplitter.Visibility = wide || stacked ? Visibility.Visible : Visibility.Collapsed;
            PartsSplitter.ResizeDirection = wide ? GridResizeDirection.Columns : GridResizeDirection.Rows;
            Grid.SetRow(PartsSplitter, wide ? 0 : 1);
            Grid.SetColumn(PartsSplitter, wide ? 1 : 0);
            PartsSplitter.Width = wide ? 12 : double.NaN;
            PartsSplitter.Height = wide ? double.NaN : 12;
            PartsSplitter.HorizontalAlignment = HorizontalAlignment.Stretch;
            PartsSplitter.VerticalAlignment = VerticalAlignment.Stretch;
            PartsSplitter.Cursor = wide ? Cursors.SizeWE : Cursors.SizeNS;

            // Little height but plenty of width: the next step stands beside the issue instead of under it.
            var beside = low && wide;
            DockPanel.SetDock(ActionBar, beside ? Dock.Right : Dock.Bottom);
            ActionBar.MaxWidth = beside ? Math.Max(150, Math.Min(250, width * 0.2)) : double.PositiveInfinity;
            ActionBar.BorderThickness = beside ? new Thickness(1, 0, 0, 0) : new Thickness(0, 1, 0, 0);
            DockPanel.SetDock(SaveButton, beside ? Dock.Top : Dock.Left);
            DockPanel.SetDock(CancelButton, beside ? Dock.Top : Dock.Left);
            DockPanel.SetDock(DiscardButton, beside ? Dock.Top : Dock.Right);
            DockPanel.SetDock(DeleteButton, beside ? Dock.Top : Dock.Right);

            ShowText.Visibility = width >= PaneLayout.HeaderTextFits ? Visibility.Visible : Visibility.Collapsed;
            TipsCard.MaxHeight = Math.Max(112, height * (single ? 0.25 : 0.4)); // the list stays in sight, and the tips scroll
            WebCard.Visibility = ShowsWebCard ? Visibility.Visible : Visibility.Collapsed;
            WebCard.MaxHeight = Math.Max(140, height * 0.6);
            UpdateTips();

            BackButton.Visibility = single ? Visibility.Visible : Visibility.Collapsed;
            CloseButton.Visibility = single ? Visibility.Collapsed : Visibility.Visible;

            // One filled button at a time: with an issue or the web card open that is its next step.
            AddButton.Style = (Style)FindResource(hasEditor || ShowsWebCard ? "Button.Secondary" : "Button.Primary");
        }

        private bool ShowsWebCard => ViewModel.Web.IsOpen && !ViewModel.HasEditor;

        /// <summary>
        /// "How it works" stands above the list; in a wide pane it takes the empty place beside it (XAML). While a note is
        /// open it waits.
        /// </summary>
        private void UpdateTips() =>
            TipsCard.Visibility = ViewModel.ShowTips && !ViewModel.HasEditor && !ShowsWebCard && Arrangement != PaneArrangement.SideBySide ? Visibility.Visible : Visibility.Collapsed;

        private void PartsSplitter_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
        {
            if (Arrangement == PaneArrangement.SideBySide)
                _theme.Preferences.ListShareWide = PaneLayout.Share(ListColumn.ActualWidth / (ListColumn.ActualWidth + EditorColumn.ActualWidth));
            else
                _theme.Preferences.ListShareStacked = PaneLayout.Share(ListRow.ActualHeight / (ListRow.ActualHeight + EditorRow.ActualHeight));
            _theme.Save();
        }

        /// <summary>A wide list has the statuses next to the search, a narrow one leaves the counts out.</summary>
        private void ListPart_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (!e.WidthChanged) return;
            var width = e.NewSize.Width;
            var oneRow = width >= PaneLayout.ToolbarInOneRow;
            ScopeColumn.Width = new GridLength(oneRow ? 290 : 0);
            Grid.SetRow(ScopeBar, oneRow ? 0 : 1);
            Grid.SetColumn(ScopeBar, oneRow ? 1 : 0);
            Grid.SetColumnSpan(ScopeBar, oneRow ? 1 : 2);
            ScopeBar.Margin = oneRow ? new Thickness(10, 0, 0, 0) : new Thickness(0, 8, 0, 0);

            var counts = width >= PaneLayout.CountsFit ? Visibility.Visible : Visibility.Collapsed;
            ForYouCountText.Visibility = ActiveCountText.Visibility = DoneCountText.Visibility = AllCountText.Visibility = counts;
        }

        private void EditorPart_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (e.WidthChanged) OpenViewText.Visibility = e.NewSize.Width >= PaneLayout.ButtonTextFits ? Visibility.Visible : Visibility.Collapsed;
        }

        // ------------------------------------------------------------------ list

        private void IssueList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            var item = ItemsControl.ContainerFromElement(IssueList, e.OriginalSource as DependencyObject) as ListBoxItem;
            if (item?.DataContext is IssueRowViewModel row)
            {
                ViewModel.OpenView(row);
                e.Handled = true;
            }
        }

        private void IssueList_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && ViewModel.Selected != null)
            {
                ViewModel.OpenView(ViewModel.Selected);
                e.Handled = true;
            }
        }

        // ------------------------------------------------------------------ keyboard

        /// <summary>
        /// Shortcuts while the panel has focus: Ctrl+F search, Ctrl+Enter save the issue (or post the comment being
        /// typed), Esc clear the search / leave the fields / close the issue (unsaved text is kept), F5 reload, Enter open the
        /// issue's view (in the list). Ctrl+S and Ctrl+N are avoided: Revit could also act on them (save the model, new project).
        /// </summary>
        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            var mods = Keyboard.Modifiers;
            var editor = ViewModel.Editor;

            if (e.Key == Key.F && mods == ModifierKeys.Control)
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && mods == ModifierKeys.Control && editor != null)
            {
                var command = CommentBox.IsKeyboardFocusWithin ? editor.AddCommentCommand : editor.SaveCommand;
                if (command.CanExecute(null)) command.Execute(null);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && mods == ModifierKeys.None)
            {
                if (SearchBox.IsKeyboardFocusWithin && !string.IsNullOrEmpty(ViewModel.SearchText)) ViewModel.SearchText = null;
                else if (editor != null) ViewModel.CloseOrKeep();
                else if (ViewModel.Web.IsOpen) ViewModel.Web.CloseCommand.Execute(null);
                else return;
                e.Handled = true;
            }
            else if (e.Key == Key.F5 && mods == ModifierKeys.None)
            {
                Session.Reload();
                e.Handled = true;
            }
        }

        // ------------------------------------------------------------------ header

        private void OnOverlayChanged(object sender, EventArgs e) => UpdateShowButton();

        private void UpdateShowButton()
        {
            var markers = _overlay.IsVisible;
            var cards = markers && _overlay.ShowCards;
            ShowIcon.Kind = cards ? PackIconKind.NoteTextOutline : markers ? PackIconKind.EyeOutline : PackIconKind.EyeOffOutline;
            ShowText.Text = cards ? "Cards" : markers ? "Markers" : "Hidden";
            ShowButton.ToolTip = "What the views show: " +
                (cards ? "markers and the text of the notes" : markers ? "a marker for every note" : "no markers") + ". Click to change it.";
        }

        private void Show_Click(object sender, RoutedEventArgs e) => OpenMenu(ShowButton);

        private void ShowMenu_Opened(object sender, RoutedEventArgs e)
        {
            var markers = _overlay.IsVisible;
            var cards = markers && _overlay.ShowCards;
            void Mark(MenuItem item, PackIcon check, bool chosen)
            {
                check.Visibility = chosen ? Visibility.Visible : Visibility.Hidden;
                System.Windows.Automation.AutomationProperties.SetItemStatus(item, chosen ? "Chosen" : "");
            }
            Mark(ShowMarkersItem, ShowMarkersCheck, markers && !cards);
            Mark(ShowCardsItem, ShowCardsCheck, cards);
            Mark(ShowNothingItem, ShowNothingCheck, !markers);
        }

        private void ShowMarkers_Click(object sender, RoutedEventArgs e) => _overlay.Show(true, false);

        private void ShowCards_Click(object sender, RoutedEventArgs e) => _overlay.Show(true, true);

        private void ShowNothing_Click(object sender, RoutedEventArgs e) => _overlay.Show(false, _overlay.ShowCards);

        private static void OpenMenu(Button button)
        {
            button.ContextMenu.PlacementTarget = button;
            button.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            button.ContextMenu.IsOpen = true;
        }

        private void Menu_Click(object sender, RoutedEventArgs e) => OpenMenu(MenuButton);

        private void Menu_Opened(object sender, RoutedEventArgs e)
        {
            ThemeItem.Header = _theme.IsDarkMode ? "Light appearance" : "Dark appearance";
            ThemeIcon.Kind = _theme.IsDarkMode ? PackIconKind.WhiteBalanceSunny : PackIconKind.WeatherNight;
            OpenFolderItem.IsEnabled = ReloadItem.IsEnabled = Session.IsConnected;
            OpenFolderItem.ToolTip = Session.FolderPath;
            TipsItem.IsEnabled = Session.IsConnected;
            WebItem.Visibility = ViewModel.Web.IsPossible ? Visibility.Visible : Visibility.Collapsed;
            WebItem.Header = ViewModel.Web.MenuText;
            WebItem.IsEnabled = Session.IsConnected;
            ChangeFolderItem.IsEnabled = Session.IsConnected || Session.NeedsFolder || Session.HasError;
        }

        private void Reload_Click(object sender, RoutedEventArgs e) => Session.Reload();

        private void Tips_Click(object sender, RoutedEventArgs e) => ViewModel.OpenTips();

        private void Web_Click(object sender, RoutedEventArgs e) => ViewModel.OpenWeb();

        private void ToggleTheme_Click(object sender, RoutedEventArgs e) => _theme.ToggleTheme();

        // ------------------------------------------------------------------ folder

        private void CreateNextToModel_Click(object sender, RoutedEventArgs e) => Session.CreateNextToModel();

        private void OpenFolder_Click(object sender, RoutedEventArgs e)
        {
            var folder = Session.FolderPath;
            if (string.IsNullOrEmpty(folder)) return;
            try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + folder + "\"") { UseShellExecute = true }); }
            catch (Exception ex) { Infrastructure.AppLog.Warn("Opening the Stickies folder failed: " + ex.Message); }
        }

        private void ChooseFolder_Click(object sender, RoutedEventArgs e)
        {
            var picked = PickFolder?.Invoke();
            if (!string.IsNullOrWhiteSpace(picked)) Session.UseFolder(picked);
        }

        private static string ShowFolderDialog()
        {
            using (var dialog = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = "Choose the project's shared folder. The notes go into a folder named _stickies in it.",
                ShowNewFolderButton = true
            })
            {
                var owner = new RevitWindow(Process.GetCurrentProcess().MainWindowHandle);
                return dialog.ShowDialog(owner) == System.Windows.Forms.DialogResult.OK ? dialog.SelectedPath : null;
            }
        }

        private sealed class RevitWindow : System.Windows.Forms.IWin32Window
        {
            public RevitWindow(IntPtr handle) => Handle = handle;
            public IntPtr Handle { get; }
        }
    }
}
