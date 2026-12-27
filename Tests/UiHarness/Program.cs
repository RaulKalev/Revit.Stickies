using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MaterialDesignThemes.Wpf;
using Stickies.Core.Issues;
using Stickies.Core.Models;
using Stickies.Core.Store;
using Stickies.Core.Web;
using Stickies.Infrastructure;
using Stickies.Overlay;
using Stickies.Session;
using Stickies.UI;
using Stickies.UI.ViewModels;

namespace Stickies.UiHarness
{
    /// <summary>
    /// Runs the real Stickies pane, view models and session without Revit (a fake host answers for Revit) against a
    /// temporary "Dropbox" folder, scripts the workflows and writes screenshots + harness-log.txt to out/.
    /// Exit code = number of failed checks.
    /// </summary>
    public static class Program
    {
        private const string Me = "raul", MyName = "Raul Saar";
        private static readonly StringBuilder Log = new StringBuilder();
        private static int _failures;
        private static string _out;
        private static double _scale = 1;

        [STAThread]
        public static int Main(string[] args)
        {
            _out = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "out");
            Directory.CreateDirectory(_out);
            ThemeManager.PrefsPath = Path.Combine(_out, "ui-prefs.json"); // never touch the real user preferences
            MarkupSession.CompactFirst = TimeSpan.FromHours(1); // archiving is run explicitly below, not on a timer
            if (File.Exists(ThemeManager.PrefsPath)) File.Delete(ThemeManager.PrefsPath);

            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Startup += (s, e) =>
            {
                try { Run(); }
                catch (Exception ex) { Check(false, "harness crashed: " + ex); }
                File.WriteAllText(Path.Combine(_out, "harness-log.txt"), Log.ToString());
                app.Shutdown(_failures);
            };
            app.Run();
            return _failures;
        }

        private static void Run()
        {
            // STICKIES_HARNESS_ROOT: an empty folder to work in (README screenshots use a mapped drive so the proposed folder reads well).
            // STICKIES_HARNESS_SCALE: 2 for README screenshots, so the text stays sharp on high-resolution screens.
            var workRoot = Environment.GetEnvironmentVariable("STICKIES_HARNESS_ROOT");
            if (double.TryParse(Environment.GetEnvironmentVariable("STICKIES_HARNESS_SCALE"), out var scale) && scale >= 1) _scale = scale;
            var work = string.IsNullOrWhiteSpace(workRoot) ? Path.Combine(Path.GetTempPath(), "StickiesHarness", Guid.NewGuid().ToString("N")) : workRoot;
            var dropbox = Path.Combine(work, "Dropbox", "P123 School");
            Directory.CreateDirectory(dropbox);
            var settingsStore = new LocalSettingsStore(Path.Combine(work, "AppData", "projects"));
            var dispatcher = Dispatcher.CurrentDispatcher;
            var host = new FakeRevitHost(dispatcher);
            var markers = new FakeMarkerSink();
            var defaultCapture = host.NextCapture;

            // The shell's host: a plain ContentControl, as registered with Revit.
            var shellHost = new ContentControl();
            var window = new Window
            {
                Content = shellHost, Width = 380, Height = 820, Left = 20, Top = 20,
                ShowActivated = false, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize
            };
            window.Show();

            var overlay = new OverlayState();
            var session = new MarkupSession(dispatcher, overlay, settingsStore, Me, () => MyName);
            var pane = new MarkupPane(overlay, session, host, markers);
            shellHost.Content = pane;
            var vm = pane.ViewModel;
            Pump();
            Check(session.IsNoModel, "starts with no model");
            Capture(pane, "01_no_model_dark.png");

            // ================================================================ Phase 2: setup
            var model = new ActiveModel
            {
                Title = "P123_EN", ModelGuid = "11111111-2222-3333-4444-555555555555-0000abcd",
                ModelPath = Path.Combine(dropbox, "P123_EN.rvt"), DocumentKey = "doc-1"
            };
            var settingsKey = LocalSettingsStore.KeyFor(model.ModelGuid, model.Location);
            session.SetModel(model);
            Pump();
            Check(session.NeedsFolder && session.CanCreateNextToModel && Find(pane, "Keep notes next to the model") != null, "no _stickies yet: asks where to keep the notes");
            Capture(pane, "02_needs_folder_dark.png");
            session.SetModel(new ActiveModel { Title = "P123_EN", ModelGuid = model.ModelGuid, ModelPath = Path.Combine(work, "Not here", "P123_EN.rvt"), DocumentKey = "doc-0" });
            Pump();
            Check(!session.CanCreateNextToModel && session.WhyNotNextToModel.Contains("cannot be reached") && Find(pane, "Keep notes next to the model") == null && Find(pane, "Choose the shared folder…") != null,
                "setup: a model folder this computer cannot reach is not offered, and the reason is said");
            Capture(pane, "28_setup_unreachable_dark.png");
            session.SetModel(model);
            Pump();
            Click(pane, "Keep notes next to the model");
            Check(WaitFor(() => session.IsConnected), "create next to the model connects");
            var root = Path.Combine(dropbox, "_stickies");
            var colleague = new IssueStore(new MarkupFolder(root));
            Check(colleague.ReadProject()?.ModelGuid == model.ModelGuid, "project.json names the model");
            Check(vm.ShowNoIssues && vm.Scope == "active", "empty project shows 'No notes yet'");
            Check(Shown(pane, "TipsCard"), "tips: shown the first time");
            Capture(pane, "03_no_issues_dark.png");
            var peopleFile = Path.Combine(root, "people", Me + ".json");
            Check(WaitFor(() => File.Exists(peopleFile)) && File.ReadAllText(peopleFile).Contains(MyName), "people: this user's real name is kept with the project");
            var people = new PeopleStore(new MarkupFolder(root));
            people.Register("joonas", "Joonas Tamm");
            people.Register("mari", "Mari Mets");
            session.Reload();
            Check(WaitFor(() => vm.People.AssigneeChoices.Count == 5) &&
                  vm.People.AssigneeChoices.Select(c => c.Text).SequenceEqual(new[] { "Nobody yet", "Me (Raul Saar)", "Joonas Tamm", "Mari Mets", "Someone else…" }), "people: colleagues can be picked by their real names");

            // ================================================================ add an issue
            host.WaitForClick = true;
            vm.AddIssueCommand.Execute(null);
            Check(vm.IsCapturing && vm.Notice == null, "add: waits for Revit");
            Check(WaitFor(() => vm.Notice != null) && vm.Notice.StartsWith("Click the spot in the view") && Shown(pane, "NoticeBar"), "add: asks for the spot in the view, at the top of the panel");
            Capture(pane, "29_click_the_spot_dark.png");
            host.Continue();
            Check(WaitFor(() => vm.Editor != null && vm.Editor.IsNew) && vm.Notice == null, "add: new note form opens after the click");
            host.WaitForClick = false;
            Check(!Shown(pane, "TipsCard"), "tips: out of the way while a note is open");
            Check(vm.Editor.SpotText == "On Security Devices, in EN_2_korrus_VVS" && Shown(pane, "SpotText"), "add: the form says where the note goes (" + vm.Editor.SpotText + ")");
            Check(markers.Last.Count == 1 && markers.Last[0].IsSelected && markers.Last[0].Title == "New note", "add: the new note's marker is in the view before it is saved");
            host.NextCapture = () => new CaptureResult
            {
                Location = new IssueLocation { Point = new[] { 5.0, 5, 0 } }, View = defaultCapture().View
            };
            vm.Editor.Title = "Typed first";
            vm.Editor.PickSpotCommand.Execute(null);
            Check(WaitFor(() => vm.Editor.SpotText == "Where you clicked, in EN_2_korrus_VVS") && vm.Editor.Title == "Typed first" && markers.Last[0].PointMetres[0] == 5.0, "add: a wrong spot can be clicked again, the text stays");
            host.NextCapture = () => new CaptureResult(); // Esc
            vm.Editor.PickSpotCommand.Execute(null);
            Check(WaitFor(() => !vm.IsCapturing) && markers.Last[0].PointMetres[0] == 5.0, "add: Esc leaves the spot as it was");
            host.NextCapture = defaultCapture;
            vm.Editor.PickSpotCommand.Execute(null);
            Check(WaitFor(() => vm.Editor.SpotText.StartsWith("On Security Devices")), "add: and the first spot again");
            vm.Editor.Title = null;
            Check(!vm.Editor.SaveCommand.CanExecute(null), "add: cannot save with nothing written");
            Check(vm.Editor.IsEditing && Shown(pane, "TitleBox"), "add: a new note starts with its fields");
            Capture(pane, "04_new_issue_dark.png");
            vm.Editor.Title = "Camera too close to door";
            vm.Editor.Body = "Move VVS-03 at least 500 mm from the frame";
            vm.Editor.IsHigh = true;
            Check(vm.Editor.AssigneeChoice == "" && !Shown(pane, "AssigneeBox"), "add: nobody has it yet");
            ((ComboBox)pane.FindName("AssigneeCombo")).SelectedValue = "?";
            Pump();
            Check(vm.Editor.IsTypingAssignee && Shown(pane, "AssigneeBox"), "add: someone else can be typed");
            vm.Editor.Assignee = "Joonas Tamm";
            Pump();
            Check(Shown(pane, "AssigneeBox"), "add: the box stays while typing");
            vm.Editor.SaveCommand.Execute(null);
            Check(WaitFor(() => vm.Editor != null && !vm.Editor.IsNew), "add: saved");
            var first = vm.Editor.Id;
            Check(vm.Editor.IsReading && !Shown(pane, "TitleBox"), "add: once added, the note shows for reading");
            var stored = colleague.Load(first);
            Check(stored != null && stored.Title == "Camera too close to door" && stored.Priority == IssuePriority.High && stored.Assignee == "joonas" && stored.Author == Me,
                "add: file written with title, priority, assignee and author; a typed real name reaches that colleague");
            Check(vm.Editor.AssigneeText == "Joonas Tamm" && vm.Editor.CreatedText.StartsWith("Added by you") && vm.StatusText.StartsWith("Note added"), "add: and shown with real names");
            Check(stored?.View?.Name == "EN_2_korrus_VVS" && stored.Location?.ElementUniqueId == "elem-camera" && stored.View.ZoomCorners != null,
                "add: captured view, zoom and element stored");
            Check(vm.Selected?.Id == first, "add: new issue is selected in the list");
            Check(stored?.Number == 1, "add: first issue gets number 1");
            Check(markers.Last.Count == 1 && markers.Last[0].IssueId == first && markers.Last[0].Number == 1 && markers.Last[0].IsSelected, "markers: new issue drawn, highlighted while open");

            host.NextCapture = () => new CaptureResult(); // Esc
            vm.Selected = null;
            vm.AddIssueCommand.Execute(null);
            Check(WaitFor(() => !vm.IsCapturing) && vm.Editor == null && vm.Notice == null, "add: Esc cancels quietly");
            host.NextCapture = () => new CaptureResult { Error = "Notes cannot be placed in this view. Open a plan, section, elevation, drafting or 3D view first." };
            vm.AddIssueCommand.Execute(null);
            Check(WaitFor(() => !vm.IsCapturing) && vm.Editor == null && vm.Notice != null && vm.Notice.StartsWith("Notes cannot be placed"), "add: unsupported view explains why");
            Pump();
            Capture(pane, "30_not_in_this_view_dark.png");
            Click(pane, "Hide this message");
            Check(vm.Notice == null, "add: and the message can be put away");
            Check(Shown(pane, "TipsCard"), "tips: back when no note is open");
            Click(pane, "Got it");
            Check(!Shown(pane, "TipsCard") && new ThemeManager(pane).Preferences.TipsRead, "tips: put away for good");

            // ================================================================ from the ribbon; Revit busy with another tool
            host.NextCapture = defaultCapture;
            host.HasSelection = true;
            RevitBusy.After = TimeSpan.FromMilliseconds(100);
            host.IsBusy = true;
            vm.AddFromRibbon();
            Check(WaitFor(() => vm.Notice != null && vm.Notice.Contains("busy with another tool")), "busy: the user is told what Revit is waiting for");
            host.IsBusy = false;
            host.Continue();
            Check(vm.Editor != null && vm.Editor.IsNew && vm.Notice == null && vm.Editor.SpotText.StartsWith("On the element that was selected in Revit (Security Devices)"), "ribbon: Add note uses the selected element, and says so");
            vm.AddFromRibbon();
            Check(vm.Editor.IsNew && vm.StatusText.Contains("not finished"), "ribbon: Add note does not lose a note being written");
            Capture(pane, "31_new_from_selection_dark.png");
            vm.Editor.RevertCommand.Execute(null);
            host.HasSelection = false;
            host.IsBusy = true;
            vm.OpenView(vm.Rows[0]);
            Check(WaitFor(() => vm.Notice != null && vm.Notice.Contains("the note's view opens")), "busy: said for going to a view too");
            host.IsBusy = false;
            host.Continue();
            Check(vm.Notice == null, "busy: the message goes when Revit answers");
            RevitBusy.After = TimeSpan.FromSeconds(30);
            vm.CloseEditorCommand.Execute(null);

            // The first line of the details is the title when only they were written.
            vm.AddIssueCommand.Execute(null);
            WaitFor(() => vm.Editor != null && vm.Editor.IsNew);
            vm.Editor.Body = "Pipe crosses the tray\nBetween axes 5 and 6";
            var mistake = vm.Editor;
            mistake.SaveCommand.Execute(null);
            Check(WaitFor(() => !mistake.IsNew && !mistake.IsBusy) && mistake.TitleText == "Pipe crosses the tray" && mistake.BodyText == "Between axes 5 and 6", "add: only the details written: their first line becomes the title");

            // ================================================================ a note added by mistake
            Check(!mistake.IsEditing && Find(pane, "Delete note") == null, "delete: not in the way while reading");
            mistake.EditCommand.Execute(null);
            Pump();
            Check(mistake.CanDelete && Find(pane, "Delete note") != null, "delete: offered while editing one's own note");
            Capture(pane, "32_edit_own_dark.png");
            mistake.DeleteCommand.Execute(null);
            Check(WaitFor(() => vm.Editor == null) && colleague.Load(mistake.Id) == null && vm.Rows.All(r => r.Id != mistake.Id) && vm.CanUndo && vm.StatusText == "Note deleted.", "delete: the note is gone, with Undo");
            vm.UndoCommand.Execute(null);
            Check(WaitFor(() => vm.Editor?.Id == mistake.Id) && colleague.Load(mistake.Id)?.Title == "Pipe crosses the tray", "delete: Undo brings it back");
            var commented = colleague.Load(mistake.Id);
            commented.Comments.Add(new IssueComment { Author = "mari", At = DateTimeOffset.Now, Text = "I saw this too" });
            commented.Modified = commented.Modified.AddSeconds(5);
            colleague.Save(commented);
            Check(WaitFor(() => vm.Editor.Comments.Count == 1) && !vm.Editor.CanDelete, "delete: not once a colleague has answered");
            vm.CloseEditorCommand.Execute(null);
            File.Delete(Directory.EnumerateFiles(root, mistake.Id + ".json", SearchOption.AllDirectories).Single());
            Check(WaitFor(() => session.IssueCount == 1), "the list follows the folder");
            host.NextCapture = () => new CaptureResult { Error = "x" };

            // ================================================================ colleagues' issues
            var now = DateTimeOffset.Now;
            colleague.Save(Issue("Missing card reader", "joonas", IssueStatus.InProgress, IssuePriority.Normal, null, now.AddHours(-3), 3));
            var resolvedByOther = Issue("Wrong cable tray height", "joonas", IssueStatus.Resolved, IssuePriority.Low, Me, now.AddDays(-2), 4);
            resolvedByOther.ResolvedBy = Me;
            resolvedByOther.ResolvedAt = now.AddDays(-1);
            colleague.Save(resolvedByOther);
            var closed = Issue("Duplicate smoke detector", "mari", IssueStatus.Closed, IssuePriority.High, "joonas", now.AddDays(-9), 5);
            colleague.Save(closed);
            var gone = Issue("Socket outlet behind the cabinet", "mari", IssueStatus.Open, IssuePriority.Normal, Me, now.AddMinutes(-20), 2);
            gone.View = new IssueView { UniqueId = "deleted-view", Name = "EN_1_korrus_old", Type = "FloorPlan" };
            colleague.Save(gone);
            host.Targets[gone.Id] = TargetState.ViewMissing;
            host.Targets[resolvedByOther.Id] = TargetState.ElementMissing;
            Check(WaitFor(() => session.IssueCount == 5 && vm.Rows.Count == 3), "colleagues' notes appear live, the active ones first (" + vm.Rows.Count + ")");
            Check(vm.ForYouCount == 1 && vm.ActiveCount == 3 && vm.DoneCount == 2 && vm.AllCount == 5 && session.ForYouCount == 1, "for you: one note is assigned to me (" + vm.ForYouCount + ")");
            vm.Scope = "you";
            Pump();
            Check(vm.Rows.Count == 1 && vm.Rows[0].Id == gone.Id && vm.Rows[0].IsForMe, "for you: shows what waits for me");
            Capture(pane, "33_for_you_dark.png");
            vm.SearchText = "camera";
            Check(vm.ShowNoMatches && vm.EmptyBySearch && vm.EmptyTitle == "Nothing found here" && vm.EmptyActionText == "Look in all notes", "for you: a search with nothing here points to the other notes");
            Pump();
            Click(pane, "Look in all notes");
            Check(vm.Scope == "all" && vm.Rows.Count == 1 && vm.Rows[0].Id == first, "for you: and goes there");
            vm.SearchText = null;
            Check(vm.Rows.Count == 5, "All shows every note");
            Check(WaitFor(() => vm.Rows.Any(r => r.Id == gone.Id && r.TargetText == "View not found")), "missing view shown on the row");
            Check(vm.Rows.Any(r => r.Id == resolvedByOther.Id && r.TargetText == "Element not found"), "missing element shown on the row");
            vm.Selected = vm.Rows[0]; // any new choice clears the last feedback line
            vm.Selected = null;
            Pump();
            Capture(pane, "05_list_dark.png");

            // ================================================================ markers
            Check(WaitFor(() => markers.Last.Count == 5), "markers: every listed issue with a location is drawn (" + markers.Last.Count + ")");
            Check(!markers.Last.Any(m => m.IsSelected), "markers: none highlighted while no issue is open");
            vm.Scope = "active";
            Check(vm.Rows.Any(r => r.Id == first && r.Who == "for Joonas Tamm"), "rows: whose the note is, by real name");
            Check(markers.Last.Count == 3 && markers.Last.All(m => m.Status == IssueStatus.Open || m.Status == IssueStatus.InProgress), "markers follow the filter");
            vm.Scope = "all";
            markers.Click(gone.Id);
            Pump();
            Check(vm.Selected?.Id == gone.Id && vm.Editor?.Id == gone.Id, "clicking a marker selects its issue");
            Check(markers.Last.Single(m => m.IsSelected).IssueId == gone.Id, "the clicked issue's marker is highlighted");
            var openedBefore = host.Opened.Count;
            markers.DoubleClick(first);
            Check(WaitFor(() => host.Opened.Count == openedBefore + 1 && host.Opened.Last() == first) && vm.Selected?.Id == first, "double-clicking a marker opens its issue and its saved view");
            var numbered = colleague.Load(closed.Id);
            numbered.Number = 41;
            numbered.Modified = numbered.Modified.AddSeconds(1);
            colleague.Save(numbered);
            Check(WaitFor(() => session.Issues.Any(i => i.Number == 41)), "colleague's numbered issue arrives");
            vm.Selected = null;
            host.NextCapture = defaultCapture;
            vm.AddIssueCommand.Execute(null);
            Check(WaitFor(() => vm.Editor != null && vm.Editor.IsNew) && vm.Editor.Original.Number == 42, "new issues continue from the highest number");
            vm.Editor.RevertCommand.Execute(null);
            Check(vm.Editor == null, "discarding the new note closes the form");
            SaveImage(FakeMarkerSink.Preview(true), "13_markers_preview_dark.png");
            SaveImage(FakeMarkerSink.Preview(false), "14_markers_preview_light.png");
            SaveImage(FakeMarkerSink.Preview(true, 4), "15_markers_preview_zoom4.png");
            SaveImage(FakeMarkerSink.Preview(true, 2), "16_markers_preview_dark_2x.png");

            // ================================================================ filter, search, sort
            vm.Scope = "active";
            Check(vm.Rows.Count == 3 && vm.Rows.All(r => r.Status == IssueStatus.Open || r.Status == IssueStatus.InProgress), "Active shows open and in-progress");
            vm.Scope = "done";
            Check(vm.Rows.Count == 2 && vm.Rows.All(r => r.Status == IssueStatus.Resolved || r.Status == IssueStatus.Closed), "Done shows resolved and closed");
            vm.Scope = "all";
            vm.SearchText = "cable";
            Check(vm.Rows.Count == 1, "search by title");
            vm.SearchText = "500 mm";
            Check(vm.Rows.Count == 1 && vm.Rows[0].Id == first, "search covers the details");
            vm.SearchText = null;
            vm.PriorityHigh = true;
            Check(vm.Rows.Count == 2 && vm.HasActiveFilters && vm.FilterSummary == "High priority", "priority filter, also said in words");
            Check(vm.ForYouCount == 0 && vm.ActiveCount == 1 && vm.DoneCount == 1 && vm.AllCount == 2, "the scope buttons count what they would show with the filter");
            vm.Author = "mari";
            Check(vm.FilterSummary == "High priority · added by Mari Mets", "several filters in words");
            Check(vm.Rows.Count == 1 && vm.Rows[0].Id == closed.Id, "author filter combines with priority");
            vm.AssigneeFilter = "nobody";
            Check(vm.ShowNoMatches && vm.EmptyTitle == "Nothing found" && vm.EmptyActionText == "Clear search and filters", "no matches state");
            Capture(pane, "06_no_matches_dark.png");
            vm.ClearFiltersCommand.Execute(null);
            Check(vm.Rows.Count == 5 && !vm.HasActiveFilters && vm.FilterSummary == null, "clear filters");
            Check(vm.ActiveCount == 3 && vm.DoneCount == 2 && vm.AllCount == 5, "the scope buttons count all notes again");
            vm.SortColumn = "title";
            vm.SortDescending = false;
            Check(vm.Rows.First().Title == "Camera too close to door" && vm.Rows.Last().Title == "Wrong cable tray height", "sort by title ascending");
            vm.Scope = "active";
            var saved = settingsStore.Load(settingsKey);
            Check(saved.Sort.Column == "title" && !saved.Sort.Descending && saved.Scope == "active", "filter and sort saved in local settings");
            Check(!Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Any(f => File.ReadAllText(f).Contains("\"sort\"")), "nothing personal in the shared folder");
            session.SetModel(null);
            Check(markers.Last.Count == 0, "markers cleared when the model closes");
            session.SetModel(model);
            Check(WaitFor(() => vm.Rows.Count == 3) && vm.Scope == "active" && vm.SortColumn == "title", "filter and sort restored for the project");
            ((ToggleButton)pane.FindName("FiltersButton")).IsChecked = true;
            Pump();
            CapturePopup(pane, "FiltersPopup", "07_filters_popover_dark.png");
            ((ToggleButton)pane.FindName("FiltersButton")).IsChecked = false;
            vm.Scope = "all";
            vm.SortColumn = "modified";
            vm.SortDescending = true;

            // ================================================================ open view (double-click)
            var openRow = vm.Rows.First(r => r.Id == first);
            vm.OpenViewCommand.Execute(openRow);
            Check(WaitFor(() => host.Opened.Contains(first)), "double-click / Enter opens the issue's view");
            var goneRow = vm.Rows.First(r => r.Id == gone.Id);
            vm.OpenView(goneRow);
            Check(WaitFor(() => vm.Feedback != null && vm.Feedback.Contains("no longer exists")), "missing view: explained, not an error dialog");

            // ================================================================ edit, status, comments
            vm.Selected = vm.Rows.First(r => r.Id == first);
            var editor = vm.Editor;
            Check(editor != null && !editor.IsNew && editor.Title == "Camera too close to door", "selecting a row opens the note");
            Pump();
            Check(editor.IsReading && Find(pane, "Start") != null && Find(pane, "Save") == null, "a note opens for reading, with its next step in sight");
            editor.EditCommand.Execute(null);
            Pump();
            Check(editor.IsEditing && Shown(pane, "TitleBox") && Find(pane, "Save") != null && Find(pane, "Start") == null && !editor.SaveCommand.CanExecute(null), "the pencil shows the fields, with Save and Cancel instead");
            vm.CloseOrKeep();
            Check(vm.Editor == editor && editor.IsReading, "Esc leaves the fields when nothing was changed");
            editor.EditCommand.Execute(null);
            editor.Title = "Not this";
            editor.RevertCommand.Execute(null);
            Check(editor.IsReading && editor.TitleText == "Camera too close to door", "Cancel leaves the note as it was");
            editor.EditCommand.Execute(null);
            Capture(pane, "22_edit_dark.png");
            editor.Title = "Camera too close to the door";
            Check(editor.SaveCommand.CanExecute(null), "editing allows Save");
            editor.SaveCommand.Execute(null);
            Check(WaitFor(() => !editor.IsDirty && colleague.Load(first).Title == "Camera too close to the door") && editor.IsReading && editor.TitleText == "Camera too close to the door", "edit saved, and shown for reading");

            Check(editor.StatusActions.Select(a => a.Text).SequenceEqual(new[] { "Close note", "Start" }) && editor.StatusActions.Single(a => a.IsPrimary).Text == "Close note" && editor.NextStep.StartsWith("Waiting for Joonas Tamm"),
                "one's own note: nobody has to check it, so it can be closed at once (" + editor.NextStep + ")");
            editor.SetStatusCommand.Execute(IssueStatus.InProgress);
            Check(WaitFor(() => colleague.Load(first).Status == IssueStatus.InProgress && !editor.IsBusy) && colleague.Load(first).Assignee == "joonas" && editor.NextStep.StartsWith("Joonas Tamm is working on it"), "Start → in progress, still that colleague's");
            editor.NewComment = "It has to stay out of the door's way.";
            editor.AddCommentCommand.Execute(null);
            Check(WaitFor(() => colleague.Load(first).Comments.Count == 1 && editor.NewComment == null), "comment saved and box cleared");
            var fixedByJoonas = colleague.Load(first);
            IssueWorkflow.AddComment(fixedByJoonas, "joonas", "Moved it 600 mm to the left.", DateTimeOffset.Now.AddSeconds(1));
            IssueWorkflow.SetStatus(fixedByJoonas, IssueStatus.Resolved, "joonas", DateTimeOffset.Now.AddSeconds(2));
            colleague.Save(fixedByJoonas);
            Check(WaitFor(() => editor.Status == IssueStatus.Resolved) && editor.NextStep.StartsWith("Joonas Tamm fixed this. Check it"), "a colleague's fix shows in the open note, with what to do now");
            Check(editor.StatusActions.Select(a => a.Text).SequenceEqual(new[] { "Close note", "Reopen" }) && editor.StatusActions[0].IsPrimary, "author may close a resolved note");
            Check(vm.ForYouCount == 2 && session.ForYouCount == 2 && vm.Rows.Single(r => r.Id == first).IsForMe && vm.Rows.Single(r => r.Id == first).Who == "for you to check", "for you: a fix to check counts too (" + vm.ForYouCount + ")");
            vm.Selected = null;
            vm.Selected = vm.Rows.First(r => r.Id == first); // no "just saved" line in the picture
            Capture(pane, "08_issue_dark.png");

            vm.Selected = vm.Rows.First(r => r.Id == resolvedByOther.Id);
            Check(vm.Editor.StatusActions.Select(a => a.Text).SequenceEqual(new[] { "Reopen" }) && vm.Editor.NextStep == "Joonas Tamm checks the fix and then closes this note." && !vm.Editor.StatusActions[0].IsPrimary,
                "only the author closes: others are told so instead");
            Check(vm.Editor.TargetText != null, "note shows the missing element");

            vm.Selected = vm.Rows.First(r => r.Id == gone.Id);
            Check(vm.Editor.StatusActions.Select(a => a.Text).SequenceEqual(new[] { "Resolve", "Start" }) && vm.Editor.NextStep == "Fixed it? Press Resolve, and Mari Mets will check it." && !vm.Editor.CanDelete, "a colleague's note for me: Resolve first");
            vm.Editor.SetStatusCommand.Execute(IssueStatus.Resolved);
            Check(WaitFor(() => colleague.Load(gone.Id).Status == IssueStatus.Resolved && colleague.Load(gone.Id).ResolvedBy == Me) && vm.Feedback == "Resolved. Mari Mets will be asked to check it." && vm.ForYouCount == 1, "Resolve records who did it, says who is next, and it is off my list");
            vm.Editor.SetStatusCommand.Execute(IssueStatus.Open);
            Check(WaitFor(() => colleague.Load(gone.Id).Status == IssueStatus.Open && !vm.Editor.IsBusy) && vm.ForYouCount == 2, "Reopen brings it back to me");

            // ================================================================ colleague edits while I edit
            vm.Selected = vm.Rows.First(r => r.Id == first);
            editor = vm.Editor;
            editor.Body = "My unsaved text";
            var theirs = colleague.Load(first);
            theirs.Title = "Camera moved, please check";
            theirs.Modified = DateTimeOffset.Now.AddSeconds(5);
            colleague.Save(theirs);
            Check(WaitFor(() => editor.Title == "Camera moved, please check") && editor.Body == "My unsaved text" && !editor.HasConflict && editor.Banner != null, "both change different fields: theirs appears, mine stays");
            editor.SaveCommand.Execute(null);
            Check(WaitFor(() => !editor.IsDirty && !editor.IsBusy) && colleague.Load(first).Title == "Camera moved, please check" && colleague.Load(first).Body == "My unsaved text", "and both are saved");
            editor.EditCommand.Execute(null);
            editor.Title = "Camera: my title";
            theirs = colleague.Load(first);
            theirs.Title = "Camera: their title";
            theirs.Modified = DateTimeOffset.Now.AddSeconds(10);
            colleague.Save(theirs);
            Check(WaitFor(() => editor.HasConflict) && editor.Banner.Contains("Camera: their title") && editor.Title == "Camera: my title", "both change the title: it is said, and mine stays in the form");
            Capture(pane, "09_conflict_dark.png");
            editor.UseTheirsCommand.Execute(null);
            Check(editor.Title == "Camera: their title" && !editor.HasConflict && !editor.IsDirty && editor.Banner == null, "Use theirs shows their version");
            editor.EditCommand.Execute(null);
            editor.Title = "Camera: my title";
            theirs = colleague.Load(first);
            theirs.Title = "Camera: their second title";
            theirs.Modified = DateTimeOffset.Now.AddSeconds(15);
            colleague.Save(theirs);
            Check(WaitFor(() => editor.HasConflict), "a second clash is announced");
            editor.SaveCommand.Execute(null);
            Check(WaitFor(() => !editor.IsDirty && !editor.IsBusy) && colleague.Load(first).Title == "Camera: my title" && !editor.HasConflict, "saving after that keeps mine");

            // Not editing: follows colleagues' changes silently.
            theirs = colleague.Load(first);
            theirs.Priority = IssuePriority.Low;
            theirs.Modified = DateTimeOffset.Now.AddSeconds(20);
            colleague.Save(theirs);
            Check(WaitFor(() => editor.IsLow), "open note follows a colleague's change when not editing");

            // ================================================================ archive (Phase 5)
            var oldDone = Issue("Wrong socket height in room 101", "mari", IssueStatus.Resolved, IssuePriority.Normal, null, DateTimeOffset.Now.AddDays(-20));
            oldDone.Number = 50;
            oldDone.ResolvedBy = "joonas";
            oldDone.ResolvedAt = oldDone.Modified;
            colleague.Save(oldDone);
            Check(WaitFor(() => session.Issues.Any(i => i.Id == oldDone.Id)), "old resolved issue listed");
            var compaction = new Compactor(colleague, "joonas").Run();
            Check(compaction.Ran && compaction.Archived >= 1 && colleague.Load(oldDone.Id) == null, "archiving moves the old done issue out of active/ (" + compaction.Archived + ")");
            Check(WaitFor(() => session.Issues.Any(i => i.Id == oldDone.Id && i.IsArchived)), "archived issue still listed, marked archived");
            vm.Scope = "done";
            Check(vm.Rows.Any(r => r.Id == oldDone.Id && r.ToolTip.Contains("rchive")), "archived note under Done, tooltip says archived");
            vm.Selected = vm.Rows.First(r => r.Id == oldDone.Id);
            Check(vm.Editor?.ArchivedText != null, "archived issue explains it is archived");
            vm.Editor.SetStatusCommand.Execute(IssueStatus.Open);
            Check(WaitFor(() => colleague.Load(oldDone.Id)?.Status == IssueStatus.Open), "reopening an archived issue brings it back to active/");
            Check(WaitFor(() => session.Issues.Count(i => i.Id == oldDone.Id) == 1 && !session.Issues.First(i => i.Id == oldDone.Id).IsArchived), "listed once, active again");
            vm.Scope = "all";
            File.WriteAllText(Path.Combine(root, "active", oldDone.Id + " (Joonas's conflicted copy 2026-10-14).json"), "{}");
            Check(WaitFor(() => session.SkippedSummary != null && session.SkippedSummary.StartsWith("Two people changed one note at once")), "sync conflict copies are reported in words");
            vm.Selected = vm.Rows.First(r => r.Id == first);
            Pump();
            pane.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(pane), 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Check(vm.Editor == null, "Esc closes the open note");
            Capture(pane, "18_conflict_notice_dark.png");

            // ================================================================ unfinished text is kept
            void Esc() => pane.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(pane), 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            void StartIssue()
            {
                vm.AddIssueCommand.Execute(null);
                WaitFor(() => vm.Editor != null && vm.Editor.IsNew);
            }

            StartIssue();
            vm.Editor.Title = "Sounder missing in the corridor";
            vm.Editor.Body = "Between axes 3 and 4";
            var unfinished = vm.Editor.Original;
            vm.Selected = vm.Rows.First(r => r.Id == first);
            Check(vm.Editor.Id == first && vm.HasNewDraft && vm.NewDraftText.Contains("Sounder missing"), "drafts: opening another issue keeps the one being added");
            vm.Editor.Body = "Half a sentence about";
            vm.Editor.NewComment = "And half a comm";
            vm.Selected = vm.Rows.First(r => r.Id == closed.Id);
            Check(vm.Rows.Single(r => r.HasDraft).Id == first && vm.Feedback != null && vm.Feedback.Contains("are kept"), "drafts: unsaved changes are kept, marked on the row and announced");
            vm.Selected = null;
            Capture(pane, "19_unfinished_dark.png");
            vm.SearchText = "camera";
            vm.SearchText = null;
            Check(vm.Rows.Single(r => r.HasDraft).Id == first, "drafts: the mark survives filtering");
            markers.Click(first);
            Check(vm.Editor.Body == "Half a sentence about" && vm.Editor.NewComment == "And half a comm" && vm.Editor.IsEditing && !vm.Rows.Any(r => r.HasDraft),
                "drafts: opening the issue again brings text and comment back");

            var other = new ActiveModel
            {
                Title = "P999", ModelGuid = model.ModelGuid, ModelPath = Path.Combine(work, "Dropbox", "P999 Hotel", "P999.rvt"), DocumentKey = "doc-2"
            };
            session.SetModel(other);
            Pump();
            Check(vm.Editor == null && !vm.HasNewDraft, "drafts: they do not show up in another project");
            session.SetModel(model);
            Check(WaitFor(() => vm.Editor?.Id == first) && vm.Editor.Body == "Half a sentence about" && vm.Selected?.Id == first && vm.HasNewDraft,
                "drafts: back in the project, the issue being written is open again");
            theirs = colleague.Load(first);
            vm.Selected = vm.Rows.First(r => r.Id == closed.Id);
            theirs.Title = "Camera moved again";
            theirs.Modified = DateTimeOffset.Now.AddSeconds(30);
            colleague.Save(theirs);
            Check(WaitFor(() => vm.Rows.Any(r => r.Title == "Camera moved again")), "drafts: colleague changes the issue meanwhile");
            vm.Selected = vm.Rows.First(r => r.Id == first);
            Check(vm.Editor.Title == "Camera moved again" && vm.Editor.Body == "Half a sentence about" && vm.Editor.Banner != null && !vm.Editor.HasConflict, "drafts: their change is taken in and the text is still there");
            vm.Editor.RevertCommand.Execute(null);
            Check(vm.Editor.Title == "Camera moved again" && !vm.Editor.IsDirty && vm.Editor.NewComment == "And half a comm", "drafts: Cancel keeps the unposted comment");
            vm.Editor.NewComment = null;
            vm.CloseEditorCommand.Execute(null);
            Check(vm.Editor == null && !vm.Rows.Any(r => r.HasDraft) && vm.Feedback == null, "drafts: nothing typed, nothing kept");

            var usedNumber = Issue("Taken number", "mari", IssueStatus.Open, IssuePriority.Low, null, DateTimeOffset.Now);
            usedNumber.Number = unfinished.Number;
            colleague.Save(usedNumber);
            Check(WaitFor(() => session.Issues.Any(i => i.Id == usedNumber.Id)), "drafts: a colleague uses the number of the unfinished issue");
            StartIssue();
            Check(vm.Editor.Original.Id == unfinished.Id && vm.Editor.Body == "Between axes 3 and 4" && vm.Feedback.Contains("not finished"), "drafts: Add goes back to the unfinished issue first");
            Esc();
            Check(vm.Editor == null && vm.HasNewDraft, "drafts: Esc puts a new issue with text aside");
            vm.ContinueDraftCommand.Execute(null);
            var finished = vm.Editor;
            finished.SaveCommand.Execute(null);
            Check(WaitFor(() => !finished.IsNew && !finished.IsBusy) && !vm.HasNewDraft && vm.Selected?.Id == unfinished.Id, "drafts: the finished issue is added");
            stored = colleague.Load(unfinished.Id);
            Check(stored != null && stored.Number == usedNumber.Number + 1, "drafts: and gets a free number");
            Check(stored?.Model?.Name == "P123_EN" && stored.Model.Guid == model.ModelGuid, "the issue says which model it was added in");
            vm.CloseEditorCommand.Execute(null);
            StartIssue();
            Esc();
            Check(vm.Editor == null && !vm.HasNewDraft, "drafts: Esc drops a new issue with nothing typed");
            StartIssue();
            vm.Editor.Title = "Not wanted";
            vm.Editor.RevertCommand.Execute(null);
            Check(vm.Editor == null && !vm.HasNewDraft && vm.CanUndo && vm.StatusText.Contains("thrown away"), "drafts: Discard discards at once and offers Undo");
            Capture(pane, "23_undo_dark.png");
            vm.UndoCommand.Execute(null);
            Check(vm.Editor?.Title == "Not wanted" && vm.Editor.IsNew && !vm.CanUndo, "drafts: Undo brings the text back");
            vm.Editor.RevertCommand.Execute(null);
            vm.Selected = vm.Rows.First(r => r.Id == closed.Id);
            Check(!vm.CanUndo && !vm.HasNewDraft, "drafts: Undo is gone after the next step");
            vm.CloseEditorCommand.Execute(null);
            StartIssue();
            vm.Editor.Title = "Saved while I look elsewhere";
            var inFlight = vm.Editor;
            inFlight.SaveCommand.Execute(null);
            vm.Selected = vm.Rows.First(r => r.Id == closed.Id);
            Check(WaitFor(() => !inFlight.IsNew && !inFlight.IsBusy) && !vm.HasNewDraft && vm.Editor.Id == closed.Id, "drafts: an issue saved while the user moves on is not kept as unfinished");
            vm.CloseEditorCommand.Execute(null);

            // ================================================================ several models in one folder
            File.WriteAllText(Path.Combine(dropbox, "P123_EL.rvt"), "");
            var shown = session.IssueCount;
            var electrical = Issue("Panel door hits the cable tray", "mari", IssueStatus.Open, IssuePriority.Normal, null, DateTimeOffset.Now);
            electrical.Number = 90;
            electrical.Model = new IssueModel { Guid = model.ModelGuid, Name = "P123_EL" }; // same template, same guid
            colleague.Save(electrical);
            host.Targets[electrical.Id] = TargetState.ViewMissing;
            Check(WaitFor(() => session.OtherModelsText != null) && session.OtherModelsText.EndsWith("another model: P123_EL"), "models: issues of another model in the folder are announced (" + session.OtherModelsText + ")");
            Check(session.IssueCount == shown && vm.Rows.All(r => r.Id != electrical.Id) && markers.Last.All(m => m.IssueId != electrical.Id), "models: and are not listed or drawn here");
            Pump();
            Capture(pane, "20_other_model_dark.png");
            vm.ToggleOtherModelsCommand.Execute(null);
            var elRow = vm.Rows.FirstOrDefault(r => r.Id == electrical.Id);
            Check(elRow?.OtherModelName == "P123_EL" && !elRow.HasTargetProblem && settingsStore.Load(settingsKey).ShowOtherModels, "models: Show lists them with their model's name and is remembered");
            vm.OpenView(elRow);
            Check(WaitFor(() => vm.Feedback != null && vm.Feedback.Contains("P123_EL")) && vm.Editor.OtherModelText != null, "models: opening the view says which model it is in");
            Capture(pane, "21_other_model_shown_dark.png");
            vm.Editor.NewComment = "Seen";
            vm.Editor.AddCommentCommand.Execute(null);
            Check(WaitFor(() => colleague.Load(electrical.Id)?.Comments?.Count == 1 && !vm.Editor.IsBusy) && colleague.Load(electrical.Id)?.Model?.Name == "P123_EL" && vm.Editor.OtherModelText != null, "models: a comment does not change whose issue it is");
            vm.CloseEditorCommand.Execute(null);
            vm.ToggleOtherModelsCommand.Execute(null);
            Check(vm.Rows.All(r => r.Id != electrical.Id), "models: Hide hides them again");
            StartIssue();
            Check(vm.Editor.Original.Number == 91, "models: numbers run through the whole folder");
            vm.Editor.RevertCommand.Execute(null);

            // ================================================================ projects made from one template
            ActiveModel Project(string name, string document) => new ActiveModel
            {
                Title = name, ModelGuid = "template-0001", ModelPath = Path.Combine(work, "Local", name, name + ".rvt"), DocumentKey = document
            };
            var shared = Path.Combine(work, "Dropbox", "A shared");
            Directory.CreateDirectory(shared);
            session.SetModel(Project("ProjectA", "a"));
            session.UseFolder(shared);
            Check(session.IsConnected && session.FolderPath == Path.Combine(shared, "_stickies"), "template: project A uses the folder that was picked");
            session.SetModel(Project("ProjectB", "b"));
            Check(session.NeedsFolder, "template: project B from the same template asks for its own folder");
            session.SetModel(Project("ProjectA", "a"));
            Check(session.IsConnected, "template: project A still knows its folder");
            settingsStore.Save("template-0002", new LocalSettings { MarkupFolder = Path.Combine(shared, "_stickies"), ShowCards = true });
            session.SetModel(new ActiveModel { Title = "ProjectC", ModelGuid = "template-0002", ModelPath = Path.Combine(work, "Local", "ProjectC.rvt"), DocumentKey = "c" });
            Check(session.NeedsFolder && overlay.ShowCards, "template: a folder remembered by 0.2 is not used for a project it may not belong to");
            // As after an update from 0.2: only the settings kept by guid exist.
            settingsStore.Save("template-0003", new LocalSettings { MarkupFolder = Path.Combine(work, "Dropbox", "D shared", "_stickies") });
            new IssueStore(new MarkupFolder(Path.Combine(work, "Dropbox", "D shared", "_stickies"))).Initialize(new MarkupProject { ModelGuid = "template-0003", ProjectName = "ProjectD" });
            session.SetModel(new ActiveModel { Title = "ProjectD", ModelGuid = "template-0003", ModelPath = Path.Combine(work, "Local", "ProjectD.rvt"), DocumentKey = "d" });
            Check(session.IsConnected, "template: the project a 0.2 folder was set up for keeps it");

            session.SetModel(new ActiveModel { Title = "Project1", ModelGuid = "template-0001", DocumentKey = "new" });
            Check(session.NeedsFolder, "unsaved model: asks for a folder");
            var picked = Path.Combine(work, "Dropbox", "New project");
            Directory.CreateDirectory(picked);
            session.UseFolder(picked);
            StartIssue();
            vm.Editor.Title = "Typed before the first save";
            var savedAs = Project("P200", "new-saved");
            savedAs.SavedAs = true;
            session.SetModel(savedAs);
            Check(session.IsConnected && session.FolderPath == Path.Combine(picked, "_stickies") && WaitFor(() => vm.Editor?.Title == "Typed before the first save"),
                "unsaved model: its first save keeps the folder and the unfinished issue");
            vm.Editor?.RevertCommand.Execute(null);
            session.SetModel(new ActiveModel { Title = "Project2", ModelGuid = "template-0001", DocumentKey = "new2" });
            Check(session.NeedsFolder, "unsaved model: the next one does not inherit the folder");
            session.SetModel(model);
            Check(WaitFor(() => session.IssueCount == shown), "back to the first project");

            // ================================================================ local settings, hot reload, themes
            overlay.Toggle();
            Check(!settingsStore.Load(settingsKey).OverlayVisible, "marker visibility saved locally for the project");
            overlay.Toggle();
            Choose(pane, "ShowNothingItem");
            Check(!overlay.IsVisible && ShowText(pane) == "Hidden", "the header says that the markers are hidden");
            Choose(pane, "ShowCardsItem");
            Check(overlay.IsVisible && ShowText(pane) == "Cards", "and that cards show");
            Check(overlay.ShowCards && settingsStore.Load(settingsKey).ShowCards, "cards switched on from the pane and saved locally");
            session.SetModel(null);
            overlay.ShowCards = false;
            session.SetModel(model);
            Check(overlay.ShowCards, "cards setting restored for the project");
            WaitFor(() => session.IssueCount == shown);
            SaveImage(FakeMarkerSink.PreviewWithCards(), "17_cards_preview.png");

            var reloadedSession = new MarkupSession(dispatcher, overlay, settingsStore, Me, () => MyName);
            var reloaded = new MarkupPane(overlay, reloadedSession, host, new FakeMarkerSink());
            session.Dispose();
            shellHost.Content = reloaded;
            reloadedSession.SetModel(model);
            Check(WaitFor(() => reloaded.ViewModel.Rows.Count == reloadedSession.IssueCount && reloadedSession.IssueCount == shown), "hot reload: new pane loads the issues (" + reloaded.ViewModel.Rows.Count + ")");
            overlay.Toggle();
            Pump();
            Check(ShowText(reloaded) == "Hidden" && ShowText(pane) == "Cards", "hot reload: only the new pane listens");
            overlay.Toggle();

            reloaded.ViewModel.Selected = reloaded.ViewModel.Rows.First(r => r.Id == first);
            reloaded.Theme.ToggleTheme();
            Pump();
            Capture(reloaded, "10_issue_light.png");
            Layouts(window, reloaded, first, "light");
            reloaded.Theme.ToggleTheme();
            Layouts(window, reloaded, first, "dark");
            CaptureMenu(reloaded, "MenuButton", "24_menu_dark.png");
            CaptureMenu(reloaded, "ShowButton", "34_show_menu_dark.png");
            reloaded.ViewModel.OpenTips();
            Pump();
            Check(!reloaded.ViewModel.HasEditor && Shown(reloaded, "TipsCard"), "tips: back from the menu");
            Capture(reloaded, "35_tips_dark.png");
            window.Width = 320;
            window.Height = 440;
            Pump();
            Check(Shown(reloaded, "IssueList") && Find(reloaded, "Got it") != null, "tips: the list stays in sight in a short pane");
            Capture(reloaded, "37_tips_short_dark.png");
            window.Width = 1300;
            window.Height = 260;
            Pump();
            Check(!Shown(reloaded, "TipsCard") && Find(reloaded, "Got it") != null, "tips: beside the list in a wide pane");
            Capture(reloaded, "36_tips_bottom_dark.png");
            reloaded.ViewModel.DismissTipsCommand.Execute(null);
            window.Width = 380;
            window.Height = 820;
            Pump();
            reloaded.ViewModel.Selected = reloaded.ViewModel.Rows.First(r => r.Id == first);
            reloaded.Theme.ToggleTheme();
            reloaded.ViewModel.Selected = null;
            Pump();
            Capture(reloaded, "11_list_light.png");
            ThemeManager.ForceHighContrast = true;
            reloaded.Theme.ApplyTheme();
            Pump();
            Capture(reloaded, "12_list_high_contrast.png");
            reloaded.ViewModel.Selected = reloaded.ViewModel.Rows.First(r => r.Id == first);
            Capture(reloaded, "25_issue_high_contrast.png");
            reloaded.ViewModel.Selected = null;
            ThemeManager.ForceHighContrast = null;
            reloaded.Theme.ApplyTheme();

            // ================================================================ floating window (pane not created: AppLoader load)
            shellHost.Content = null;
            var floating = new PaneWindow(reloaded, IntPtr.Zero) { ShowActivated = false, Left = 420, Top = 20 };
            floating.Show();
            Pump();
            Check(reloaded.IsVisible && ReferenceEquals(floating.Content, reloaded), "panel shows in the floating window");
            Capture(reloaded, "26_window_light.png");
            var released = floating.Release();
            floating.Close();
            shellHost.Content = released;
            Pump();
            Check(ReferenceEquals(shellHost.Content, reloaded) && reloaded.IsVisible, "closing the window hands the panel back to the pane");

            CaptureMenuItems(reloaded);
            Measure(dispatcher, work, shellHost);
            reloadedSession.Dispose();
            WebCopy(dispatcher, work, window, shellHost);
            window.Close();

            SaveImage(RibbonPreview(), "ribbon_buttons.png");
            try { Directory.Delete(work, true); } catch { }
        }

        /// <summary>The pane at the sizes Revit gives it: docked at the side (wide, narrow, short) and at the bottom.</summary>
        private static void Layouts(Window window, MarkupPane pane, string issueId, string appearance)
        {
            void Size(double width, double height, PaneArrangement expected, string name)
            {
                window.Width = width;
                window.Height = height;
                Pump();
                pane.ViewModel.Selected = null;
                Pump();
                Check(pane.Arrangement == expected && Shown(pane, "IssueList"), "layout " + width + "x" + height + ": " + expected);
                var overflow = RowsOverflow(pane);
                Check(overflow == null, "layout " + width + "x" + height + ": every row fits the list" + (overflow == null ? "" : " - " + overflow));
                Capture(pane, "layout_" + name + "_list_" + appearance + ".png");
                pane.ViewModel.Selected = pane.ViewModel.Rows.First(r => r.Id == issueId);
                Pump();
                Check(Shown(pane, "EditorPart") && Shown(pane, "IssueList") == (expected != PaneArrangement.OneAtATime) && Find(pane, "Close note") != null,
                    "layout " + width + "x" + height + ": the issue and its next step are in sight");
                Capture(pane, "layout_" + name + "_issue_" + appearance + ".png");
            }

            Size(240, 700, PaneArrangement.Stacked, "narrow");
            Size(320, 440, PaneArrangement.OneAtATime, "short");
            Size(1300, 260, PaneArrangement.SideBySide, "bottom");
            Size(760, 560, PaneArrangement.SideBySide, "window");
            pane.ViewModel.Editor.EditCommand.Execute(null);
            window.Width = 1300;
            window.Height = 260;
            Pump();
            Check(Find(pane, "Save") != null && Shown(pane, "TitleBox"), "layout: Save is in sight while editing in a low, wide pane");
            Capture(pane, "layout_bottom_edit_" + appearance + ".png");
            pane.ViewModel.CloseEditorCommand.Execute(null);

            // Windows "Text size" 150 %: read when the pane is shown; the same width holds less.
            var content = window.Content;
            ThemeManager.ForceTextScale = 1.5;
            window.Content = null;
            window.Content = content;
            Size(760, 900, PaneArrangement.Stacked, "large_text");
            ThemeManager.ForceTextScale = null;
            window.Content = null;
            window.Content = content;

            pane.ViewModel.CloseEditorCommand.Execute(null);
            window.Width = 380;
            window.Height = 820;
            Pump();
        }

        /// <summary>How long the pane takes to appear and to show a long list (compare between versions; no limit checked).</summary>
        private static void Measure(Dispatcher dispatcher, string work, ContentControl host)
        {
            var folder = new MarkupFolder(Path.Combine(work, "Dropbox", "Large", "_stickies"));
            var store = new IssueStore(folder);
            store.Initialize(new MarkupProject { ModelGuid = "large", ProjectName = "Large" });
            var now = DateTimeOffset.Now;
            for (var i = 0; i < 400; i++)
            {
                var words = i % 5 == 0 ? " is behind the cabinet and the door cannot be opened, see the architect's furniture plan" : " is behind the cabinet";
                store.Save(Issue("Socket outlet " + i + words, i % 3 == 0 ? Me : "mari", (IssueStatus)(i % 4), (IssuePriority)(i % 3), i % 2 == 0 ? "joonas" : null, now.AddMinutes(-i), i + 995));
            }
            var overlay = new OverlayState();
            for (var round = 1; round <= 3; round++)
            {
                var session = new MarkupSession(dispatcher, overlay, new LocalSettingsStore(Path.Combine(work, "AppData", "measure")), Me, () => MyName);
                var watch = Stopwatch.StartNew();
                var pane = new MarkupPane(overlay, session, new FakeRevitHost(dispatcher), new FakeMarkerSink());
                var built = watch.ElapsedMilliseconds;
                host.Content = pane;
                Pump();
                var shown = watch.ElapsedMilliseconds;
                session.SetModel(new ActiveModel { Title = "Large", ModelGuid = "large", ModelPath = Path.Combine(work, "Dropbox", "Large", "Large.rvt"), DocumentKey = "large" + round });
                pane.ViewModel.Scope = "all";
                WaitFor(() => pane.ViewModel.Rows.Count == 400);
                var listed = watch.ElapsedMilliseconds;
                pane.ViewModel.Selected = pane.ViewModel.Rows[0];
                Pump();
                var opened = watch.ElapsedMilliseconds;
                pane.ViewModel.SearchText = "outlet 1";
                Pump();
                var searched = watch.ElapsedMilliseconds;
                if (round == 1) Capture(pane, "27_long_list.png");
                pane.ViewModel.SearchText = null; // the filter is remembered for the next round
                Log.AppendLine("TIME round " + round + ": built " + built + " ms, shown " + (shown - built) + " ms, 400 issues listed " + (listed - shown) +
                               " ms, first issue opened " + (opened - listed) + " ms, search " + (searched - opened) + " ms");
                session.Dispose();
            }
        }

        private static void CaptureMenuItems(MarkupPane pane) =>
            Check(((MenuItem)pane.FindName("WebItem")).Visibility == Visibility.Collapsed && !Shown(pane, "WebLine"), "web: without it nothing about it shows");

        /// <summary>The notes' copy on the web, from the first click to the last, with a made-up web page.</summary>
        private static void WebCopy(Dispatcher dispatcher, string work, Window window, ContentControl host)
        {
            var project = Path.Combine(work, "Dropbox", "Rebase 5 koolimaja");
            var folder = new MarkupFolder(Path.Combine(project, "_stickies"));
            var store = new IssueStore(folder);
            store.Initialize(new MarkupProject { ModelGuid = "web", ProjectName = "R5_EN" });
            new PeopleStore(folder).Register("mari", "Mari Mets");
            var now = DateTimeOffset.Now;
            store.Save(Issue("Cable tray crosses the duct", Me, IssueStatus.Open, IssuePriority.High, "mari", now.AddDays(-2), 1));
            store.Save(Issue("Reader on the wrong side of the door", "mari", IssueStatus.InProgress, IssuePriority.Normal, Me, now.AddDays(-1), 2));
            store.Save(Issue("Camera behind the lamp", "mari", IssueStatus.Resolved, IssuePriority.Normal, Me, now.AddHours(-3), 3));

            var web = new FakeWeb();
            web.Projects.AddRange(new[] { "Lasteaed Päikesekiir", "Rebase tn 5 koolimaja", "Tartu mnt 80 büroohoone" }.Select((n, i) => new WebProject { Id = "p" + i, Name = n, Mine = i == 1 }));
            var accounts = new WebAccountStore(Path.Combine(work, "AppData", "web.json"), WindowsSecret.Protect, WindowsSecret.Unprotect);
            var timing = new WebSyncTiming
            {
                First = TimeSpan.FromMilliseconds(100), Own = TimeSpan.FromMilliseconds(100), Others = TimeSpan.FromMilliseconds(300), OthersSpread = TimeSpan.Zero,
                Retry = new[] { TimeSpan.FromMilliseconds(400) }
            };
            var settings = new LocalSettingsStore(Path.Combine(work, "AppData", "web"));
            var model = new ActiveModel { Title = "R5_EN", ModelGuid = "web", ModelPath = Path.Combine(project, "R5_EN.rvt"), DocumentKey = "web" };
            MarkupSession NewSession() => new MarkupSession(dispatcher, new OverlayState(), settings, Me, () => MyName,
                new WebCopy(dispatcher, accounts, Me, "0.6.0", (address, key) => web, timing));
            MarkupPane Open(MarkupSession s)
            {
                var p = new MarkupPane(new OverlayState(), s, new FakeRevitHost(dispatcher), new FakeMarkerSink());
                if (!p.Theme.IsDarkMode) p.Theme.ToggleTheme();
                host.Content = p;
                s.SetModel(model);
                WaitFor(() => p.ViewModel.Rows.Count == s.IssueCount && s.IssueCount > 0);
                return p;
            }
            string Text(MarkupPane p) => p.ViewModel.Web.LineText;

            window.Width = 380;
            window.Height = 820;
            var session = NewSession();
            var pane = Open(session);
            var vm = pane.ViewModel;
            Check(!Shown(pane, "WebLine") && !File.Exists(folder.WebFile), "web: until this computer is connected nothing about it shows");
            CaptureMenu(pane, "MenuButton", "40_web_menu_dark.png");
            Choose(pane, "WebItem");
            Check(Shown(pane, "WebCard") && Shown(pane, "CodeBox") && Shown(pane, "IssueList") && !vm.Web.ConnectCommand.CanExecute(null), "web: the menu opens the card, which asks for the code");
            Capture(pane, "41_web_code_dark.png");
            vm.Web.CodeText = "something else";
            Click(pane, "Connect");
            Check(vm.Web.Error != null && vm.Web.Error.Contains("not a whole code"), "web: a wrong paste is explained");
            Capture(pane, "42_web_wrong_code_dark.png");
            web.IsAway = true;
            vm.Web.CodeText = FakeWeb.CodeText;
            Click(pane, "Connect");
            Check(WaitFor(() => vm.Web.Error != null && !vm.Web.IsBusy) && vm.Web.Error.Contains("cannot be reached") && vm.Web.CodeText != null, "web: no network is explained, and the code stays");
            web.IsAway = false;
            Click(pane, "Connect");
            Check(WaitFor(() => vm.Web.ShowsChoice && vm.Web.Projects.Count == 3 && !vm.Web.IsBusy), "web: connected, and asks for the project");
            Check(vm.Web.Project?.Name == "Rebase tn 5 koolimaja", "web: the project of the folder's name stands ready (" + vm.Web.Project?.Name + ")");
            Check(File.ReadAllText(Path.Combine(work, "AppData", "web.json")).IndexOf(web.Key, StringComparison.Ordinal) < 0, "web: this computer's key is not on disk in the open");
            Check(web.Notes.Count == 0 && !File.Exists(folder.WebFile), "web: nothing is sent before the project is chosen");
            Capture(pane, "43_web_project_dark.png");
            Click(pane, "Not now");
            Check(!Shown(pane, "WebCard") && !Shown(pane, "WebLine"), "web: not now means not now");
            Choose(pane, "WebItem");
            Check(WaitFor(() => vm.Web.Project != null && !vm.Web.IsBusy), "web: the menu brings the question back");
            Click(pane, "Show the notes there");
            Check(WaitFor(() => { lock (web) return web.Notes.Count == 3; }) && WaitFor(() => vm.Web.ShowsState && vm.Web.Text.StartsWith("Up to date")), "web: every note is sent (" + web.Notes.Count + ")");
            Check(WebLink.Load(folder)?.Project.Name == "Rebase tn 5 koolimaja" && WebLink.Load(folder).LinkedBy == Me, "web: the folder knows its project, for everyone");
            Capture(pane, "44_web_state_dark.png");
            pane.Theme.ToggleTheme();
            Capture(pane, "45_web_state_light.png");
            pane.Theme.ToggleTheme();
            Click(pane, "Close");
            Check(!Shown(pane, "WebCard") && Shown(pane, "WebLine") && Text(pane) == "Also in Taskboard", "web: afterwards only a quiet line is left");
            Capture(pane, "46_web_line_dark.png");

            // Work goes on as before; the web follows.
            vm.Selected = vm.Rows.First(r => r.Issue.Number == 2);
            Pump();
            Click(pane, "Resolve");
            var second = vm.Rows.Select(r => r.Issue).Concat(session.Issues).First(i => i.Number == 2).Id;
            Check(WaitFor(() => { lock (web) return web.Notes[second].Status == IssueStatus.Resolved; }), "web: a changed note follows by itself");
            var third = session.Issues.First(i => i.Number == 3);
            session.DeleteAsync(third).Wait(0);
            Check(WaitFor(() => { lock (web) return web.Deleted.ContainsKey(third.Id) && !web.Notes.ContainsKey(third.Id); }), "web: a deleted note goes there too");
            var back = session.RestoreAsync(third);
            Check(WaitFor(() => back.IsCompleted) && WaitFor(() => { lock (web) return web.Notes.ContainsKey(third.Id); }), "web: and comes back with Undo");
            File.Delete(folder.IssuePath(third.Id));
            Check(WaitFor(() => session.IssueCount == 2), "web: a file goes missing");
            Thread.Sleep(600);
            Pump();
            Check(web.Notes.ContainsKey(third.Id), "web: its card stays, because nobody deleted the note");

            // The web is slow, then away: nobody waits.
            web.Slow = TimeSpan.FromSeconds(3);
            var note = Issue("Added while the web sleeps", Me, IssueStatus.Open, IssuePriority.Normal, null, now, 4);
            var watch = Stopwatch.StartNew();
            var saving = session.SaveAsync(note, null);
            Check(WaitFor(() => saving.IsCompleted && vm.Rows.Any(r => r.Id == note.Id)) && watch.ElapsedMilliseconds < 1500, "web: a slow web does not slow down saving (" + watch.ElapsedMilliseconds + " ms)");
            web.IsAway = true;
            web.Slow = TimeSpan.FromMilliseconds(20);
            Check(WaitFor(() => session.Web.Stage == WebStage.Waiting) && Text(pane).StartsWith("Taskboard cannot be reached"), "web: away is said in one line");
            vm.Selected = null;
            Capture(pane, "47_web_away_dark.png");
            web.IsAway = false;
            Check(WaitFor(() => { lock (web) return web.Notes.ContainsKey(note.Id); }) && WaitFor(() => session.Web.Stage == WebStage.Copying), "web: it catches up by itself");
            session.Dispose();

            // The next start of Revit: nothing to type.
            session = NewSession();
            pane = Open(session);
            vm = pane.ViewModel;
            Check(WaitFor(() => Text(pane) == "Also in Taskboard"), "web: after a restart it goes on by itself");

            // A copied folder does not write into the old project.
            var copied = new MarkupFolder(Path.Combine(work, "Dropbox", "Päikesekiir", "_stickies"));
            new IssueStore(copied).Initialize(new MarkupProject { ModelGuid = "web2", ProjectName = "LA_EN" });
            File.Copy(folder.WebFile, copied.WebFile);
            new IssueStore(copied).Save(Issue("Left over from the other project", Me, IssueStatus.Open, IssuePriority.Normal, null, now, 1));
            session.SetModel(new ActiveModel { Title = "LA_EN", ModelGuid = "web2", ModelPath = Path.Combine(work, "Dropbox", "Päikesekiir", "LA_EN.rvt"), DocumentKey = "web2" });
            Check(WaitFor(() => session.Web.Stage == WebStage.ChooseProject) && Text(pane).StartsWith("These notes are not in"), "web: a copied folder is asked about again");
            Check(Find(pane, "Choose project") != null, "web: the line offers the choice");
            Capture(pane, "48_web_not_linked_dark.png");
            Click(pane, "Choose project");
            Check(WaitFor(() => vm.Web.Project?.Name == "Lasteaed Päikesekiir"), "web: its own project stands ready (" + vm.Web.Project?.Name + ")");
            Capture(pane, "49_web_copied_folder_dark.png");
            Click(pane, "Show the notes there");
            Check(WaitFor(() => web.Links.Count == 2) && WebLink.Load(copied).FolderId != WebLink.Load(folder).FolderId, "web: and it becomes a folder of its own");
            vm.Web.IsOpen = false;

            session.SetModel(model);
            Check(WaitFor(() => session.Web.Stage == WebStage.Copying), "web: back to the first project");
            Choose(pane, "WebItem");
            Click(pane, "Another project…");
            Check(WaitFor(() => vm.Web.Project?.Name == "Rebase tn 5 koolimaja"), "web: changing starts from the present project");
            Click(pane, "Close");
            Check(vm.Web.ShowsState, "web: closing the choice goes back");
            Click(pane, "Stop showing these notes…");
            Check(Find(pane, "Remove the cards") != null && Find(pane, "Keep them") != null, "web: taking the cards away is asked about");
            Capture(pane, "50_web_stop_dark.png");
            Click(pane, "Keep them");
            Click(pane, "Stop showing these notes…");
            Click(pane, "Remove the cards");
            Check(WaitFor(() => web.Links.Count == 1 && !File.Exists(folder.WebFile)) && WaitFor(() => !vm.Web.IsOpen) && session.IssueCount == 3, "web: the cards are gone, the notes stay");
            Check(!Shown(pane, "WebLine"), "web: and it does not ask again");

            // Somebody takes the computer's key away.
            Choose(pane, "WebItem");
            WaitFor(() => vm.Web.Project != null && !vm.Web.IsBusy);
            Click(pane, "Show the notes there");
            WaitFor(() => vm.Web.ShowsState && !vm.Web.IsBusy);
            vm.Web.IsOpen = false;
            web.Key = "another";
            session.Reload();
            var any = session.Issues.First();
            any.Modified = DateTimeOffset.Now.AddMinutes(1);
            var changed = session.SaveAsync(any, null);
            Check(WaitFor(() => changed.IsCompleted && session.Web.Stage == WebStage.Refused) && Text(pane).StartsWith("This computer is no longer connected"), "web: a key taken away is said in one line");
            Click(pane, "Connect");
            Check(Shown(pane, "CodeBox"), "web: and can be put right there");
            Capture(pane, "51_web_refused_dark.png");
            window.Width = 320;
            window.Height = 440;
            Pump();
            Check(Shown(pane, "WebCard") && Find(pane, "Connect") != null, "web: the card fits a short pane");
            Capture(pane, "52_web_short_dark.png");
            window.Width = 1300;
            window.Height = 260;
            Pump();
            Check(Shown(pane, "WebCard"), "web: and a wide, low one");
            Capture(pane, "53_web_bottom_dark.png");
            session.Dispose();
        }

        /// <summary>The ribbon as Revit shows it: the Stickies icon, Add note and the Markers eye (on, off), dark and light theme.</summary>
        private static BitmapSource RibbonPreview()
        {
            const int cell = 48;
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                for (var row = 0; row < 2; row++)
                {
                    var dark = row == 0;
                    var y = row * cell;
                    dc.DrawRectangle(new SolidColorBrush(dark ? Color.FromRgb(0x3B, 0x44, 0x53) : Color.FromRgb(0xF5, 0xF5, 0xF5)), null, new Rect(0, y, cell * 6, cell));
                    var icon = new BitmapImage(new Uri(Path.Combine(StickiesRoot(), "Stickies", "Assets", (dark ? "Dark" : "Light") + " - Stickies.tiff")));
                    var colour = dark ? Color.FromRgb(0xF2, 0xF2, 0xF2) : Color.FromRgb(0x3A, 0x3A, 0x3C);
                    dc.DrawImage(icon, new Rect(8, y + 8, 32, 32));
                    dc.DrawImage(RibbonIcons.Eye(true, 32, colour), new Rect(cell + 8, y + 8, 32, 32));
                    dc.DrawImage(RibbonIcons.Eye(false, 32, colour), new Rect(2 * cell + 8, y + 8, 32, 32));
                    dc.DrawImage(RibbonIcons.Eye(true, 16, colour), new Rect(3 * cell + 16, y + 16, 16, 16));
                    dc.DrawImage(RibbonIcons.AddNote(32, colour), new Rect(4 * cell + 8, y + 8, 32, 32));
                    dc.DrawImage(RibbonIcons.AddNote(16, colour), new Rect(5 * cell + 16, y + 16, 16, 16));
                }
            }
            var bitmap = new RenderTargetBitmap(cell * 6, cell * 2, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            return bitmap;
        }

        private static string StickiesRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Stickies.sln"))) dir = dir.Parent;
            return dir?.FullName ?? AppContext.BaseDirectory;
        }

        private static Issue Issue(string title, string author, IssueStatus status, IssuePriority priority, string assignee, DateTimeOffset at, int? number = null)
        {
            return new Issue
            {
                Id = IssueId.New(at), Number = number, Title = title, Author = author, Status = status, Priority = priority, Assignee = assignee,
                Created = at, Modified = at,
                View = new IssueView { UniqueId = "view-plan-2", Name = "EN_2_korrus_VVS", Type = "FloorPlan" },
                Location = new IssueLocation { Point = new[] { 1.0, 2, 3 } }
            };
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>What the header says the views show.</summary>
        private static string ShowText(MarkupPane pane) => ((TextBlock)pane.FindName("ShowText")).Text;

        private static void Choose(MarkupPane pane, string item)
        {
            ((MenuItem)pane.FindName(item)).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Pump();
        }

        /// <summary>Clicks the visible button with this text.</summary>
        private static void Click(DependencyObject root, string text)
        {
            var button = Find(root, text);
            if (button == null) { Check(false, "button '" + text + "' is visible"); return; }
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            if (button.Command != null && button.Command.CanExecute(button.CommandParameter)) button.Command.Execute(button.CommandParameter);
            Pump();
        }

        /// <summary>The first shown row that is laid out wider than the list shows, or taller than its content needs; null if all fit.</summary>
        private static string RowsOverflow(MarkupPane pane)
        {
            var list = (ListBox)pane.FindName("IssueList");
            var viewport = Descendants(list).OfType<ScrollContentPresenter>().First();
            foreach (var row in Descendants(list).OfType<ListBoxItem>())
            {
                if (row.ActualWidth > viewport.ActualWidth + 0.5) return "row " + row.ActualWidth + " wide in a list of " + viewport.ActualWidth;
                foreach (var wrap in Descendants(row).OfType<WrapPanel>())
                {
                    var bottom = wrap.Children.Cast<UIElement>().Where(c => c.IsVisible).Select(c => c.TranslatePoint(new Point(0, c.RenderSize.Height), wrap).Y).DefaultIfEmpty(0).Max();
                    if (wrap.ActualHeight > bottom + 1.5) return "row with a gap of " + (wrap.ActualHeight - bottom);
                }
            }
            return null;
        }

        private static IEnumerable<DependencyObject> Descendants(DependencyObject node)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            {
                var child = VisualTreeHelper.GetChild(node, i);
                yield return child;
                foreach (var below in Descendants(child)) yield return below;
            }
        }

        private static Button Find(DependencyObject node, string text)
        {
            if (node is Button b && b.IsVisible && (Equals(b.Content, text) || AutomationProperties.GetName(b) == text)) return b;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            {
                var found = Find(VisualTreeHelper.GetChild(node, i), text);
                if (found != null) return found;
            }
            return null;
        }

        private static void Check(bool ok, string what)
        {
            Log.AppendLine((ok ? "PASS " : "FAIL ") + what);
            if (!ok) _failures++;
        }

        private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

        /// <summary>Keeps the UI thread running (watcher callbacks, background saves and loads) until the condition holds.</summary>
        private static bool WaitFor(Func<bool> condition, int timeoutMs = 8000)
        {
            var watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < timeoutMs)
            {
                Pump();
                if (condition()) return true;
                Thread.Sleep(25);
            }
            Pump();
            return condition();
        }

        private static bool Shown(MarkupPane pane, string part) => pane.FindName(part) is FrameworkElement e && e.IsVisible && e.ActualHeight > 0 && e.ActualWidth > 0;

        private static void CaptureMenu(MarkupPane pane, string buttonName, string name)
        {
            var button = (Button)pane.FindName(buttonName);
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Pump();
            var menu = button.ContextMenu;
            Check(menu != null && menu.IsOpen && menu.ActualWidth > 0, "the menu of " + buttonName + " opens");
            Capture(menu, name);
            menu.IsOpen = false;
            Pump();
        }

        private static void Capture(FrameworkElement element, string name)
        {
            CommandManager.InvalidateRequerySuggested(); // as the user's next key or mouse move does
            Pump();
            // The issue fades in when it opens.
            if (element is MarkupPane pane && pane.FindName("EditorPart") is UIElement part && part.IsVisible) WaitFor(() => part.Opacity > 0.999);
            element.UpdateLayout();
            var bmp = new RenderTargetBitmap((int)(element.ActualWidth * _scale), (int)(element.ActualHeight * _scale), 96 * _scale, 96 * _scale, PixelFormats.Pbgra32);
            bmp.Render(element);
            SaveImage(bmp, name);
        }

        private static void CapturePopup(FrameworkElement pane, string popupName, string name)
        {
            var popup = (Popup)pane.FindName(popupName);
            if (popup?.Child is FrameworkElement child && child.ActualWidth > 0)
            {
                Capture(child, name);
            }
            else Check(false, popupName + " rendered");
        }

        private static void SaveImage(ImageSource image, string name)
        {
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create((BitmapSource)image));
            using (var f = File.Create(Path.Combine(_out, name))) png.Save(f);
        }
    }
}
