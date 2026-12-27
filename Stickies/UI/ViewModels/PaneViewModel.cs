using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows.Input;
using Stickies.Core.Issues;
using Stickies.Core.Models;
using Stickies.Core.Overlay;
using Stickies.Infrastructure;
using Stickies.Session;
using Stickies.UI.Mvvm;

namespace Stickies.UI.ViewModels
{
    /// <summary>
    /// The panel: filter bar, sorted list and the selected note. Filter and sort are this user's local settings
    /// for the project. Talks to Revit only through <see cref="IRevitHost"/>.
    /// </summary>
    public sealed class PaneViewModel : ObservableObject, IEditorOwner
    {
        public const string Anyone = PeopleViewModel.Anyone;

        private readonly IRevitHost _host;
        private readonly IMarkerSink _markers;
        private readonly Func<DateTimeOffset> _clock;
        private IssueRowViewModel _selected;
        private IssueEditorViewModel _editor;
        private IReadOnlyDictionary<string, TargetState> _targets = new Dictionary<string, TargetState>();
        private bool _loadingSettings, _isCapturing, _rebuilding;
        private string _feedback, _notice;

        private string _search, _scope = NoteScope.Active, _author = Anyone, _assignee = Anyone, _sortColumn = IssueQuery.SortModified;
        private bool _sortDescending = true, _high, _normal, _low;

        public PaneViewModel(MarkupSession session, IRevitHost host, IMarkerSink markers = null, Func<DateTimeOffset> clock = null)
        {
            Session = session;
            _host = host;
            _markers = markers;
            People = new PeopleViewModel(session.Me);
            _clock = clock ?? (() => DateTimeOffset.Now);
            Web = new WebCardViewModel(session.Web, () => new[] { Session.FolderPath, Session.ModelTitle }, _clock);

            AddIssueCommand = new RelayCommand(AddIssue, () => Session.IsConnected && !_isCapturing && (_editor == null || !_editor.IsNew));
            OpenViewCommand = new RelayCommand(p => OpenView(p as IssueRowViewModel ?? _selected), p => (p as IssueRowViewModel ?? _selected) != null);
            ClearFiltersCommand = new RelayCommand(ClearFilters, () => ActiveFilterCount > 0 || !string.IsNullOrEmpty(_search));
            CloseEditorCommand = new RelayCommand(() =>
            {
                if (_editor != null && _editor.IsNew && !_editor.HasUnsaved) Discard(_editor); // nothing typed, nothing to keep
                else CloseEditor();
            });
            ContinueDraftCommand = new RelayCommand(ContinueDraft, () => HasNewDraft);
            DiscardDraftCommand = new RelayCommand(() => Discard(_drafts?.New), () => HasNewDraft);
            UndoCommand = new RelayCommand(Undo, () => CanUndo);
            ToggleOtherModelsCommand = new RelayCommand(() => Session.ShowOtherModels = !Session.ShowOtherModels);
            ToggleSortDirectionCommand = new RelayCommand(() => SortDescending = !SortDescending);
            EmptyActionCommand = new RelayCommand(() => _emptyAction?.Invoke());
            DismissTipsCommand = new RelayCommand(() => ShowTips = false);
            DismissNoticeCommand = new RelayCommand(() => { if (!_isCapturing) Notice = null; });

            Session.PropertyChanged += OnSessionPropertyChanged;
            Session.IssuesChanged += (s, e) =>
            {
                People.Update(Session.People, Session.Issues);
                RebuildRows(checkTargets: true);
                _editor?.PeopleChanged();
            };
            if (_markers != null)
            {
                _markers.MarkerClicked += SelectIssue;
                _markers.MarkerDoubleClicked += OpenIssueView;
            }
            LoadSettings();
        }

        public MarkupSession Session { get; }
        public PeopleViewModel People { get; }

        /// <summary>The notes' copy on the web.</summary>
        public WebCardViewModel Web { get; }

        public ICommand AddIssueCommand { get; }
        public ICommand OpenViewCommand { get; }
        public ICommand ClearFiltersCommand { get; }
        public ICommand CloseEditorCommand { get; }
        public ICommand ContinueDraftCommand { get; }
        public ICommand DiscardDraftCommand { get; }
        public ICommand UndoCommand { get; }
        public ICommand ToggleOtherModelsCommand { get; }
        public ICommand ToggleSortDirectionCommand { get; }
        public ICommand EmptyActionCommand { get; }
        public ICommand DismissTipsCommand { get; }
        public ICommand DismissNoticeCommand { get; }

        public ObservableCollection<IssueRowViewModel> Rows { get; } = new ObservableCollection<IssueRowViewModel>();

        // How many notes each scope button would show, with the current search and filters.
        public int ForYouCount { get; private set; }
        public bool HasForYou => ForYouCount > 0;
        public int ActiveCount => AllCount - DoneCount;
        public int DoneCount { get; private set; }
        public int AllCount { get; private set; }

        public bool HasRows => Rows.Count > 0;
        public bool ShowNoIssues => Session.IsConnected && Session.IssueCount == 0;
        public bool ShowNoMatches => Session.IsConnected && Session.IssueCount > 0 && Rows.Count == 0;
        public string CountText => Rows.Count == Session.IssueCount ? Notes(Rows.Count) : Rows.Count + " of " + Notes(Session.IssueCount);

        private static string Notes(int count) => count == 1 ? "1 note" : count + " notes";

        // ------------------------------------------------------------------ nothing to list

        private Action _emptyAction;

        /// <summary>Why the list is empty although the project has notes, and the one step that helps.</summary>
        public string EmptyTitle { get; private set; }
        public string EmptyText { get; private set; }
        public string EmptyActionText { get; private set; }

        /// <summary>The search or a filter left nothing over (otherwise there is just nothing to do).</summary>
        public bool EmptyBySearch { get; private set; }

        private void ExplainEmpty()
        {
            void Say(string title, string text, string actionText = null, Action action = null)
            {
                EmptyTitle = title;
                EmptyText = text;
                EmptyActionText = actionText;
                _emptyAction = action;
            }

            EmptyBySearch = HasActiveFilters || !string.IsNullOrWhiteSpace(_search);
            if (EmptyBySearch && AllCount > 0)
                Say("Nothing found here", AllCount == 1 ? "Another note matches, but it is not in this part of the list." : AllCount + " other notes match, but they are not in this part of the list.",
                    "Look in all notes", () => Scope = NoteScope.All);
            else if (EmptyBySearch)
                Say("Nothing found", "No note matches the search and filters.", "Clear search and filters", ClearFilters);
            else if (_scope == NoteScope.ForYou)
                Say("Nothing is waiting for you", "Notes for you to fix show up here, and your own notes once somebody has fixed them.",
                    ActiveCount > 0 ? "Show active notes" : null, ActiveCount > 0 ? () => Scope = NoteScope.Active : (Action)null);
            else if (_scope == NoteScope.Done)
                Say("Nothing is done yet", "Resolved and closed notes are kept here.");
            else
                Say("All done", "There are no open notes. Finished ones are under Done.");
        }

        // ------------------------------------------------------------------ tips

        private bool _showTips;

        /// <summary>The short "how it works" card, until the user has read it.</summary>
        public bool ShowTips { get => _showTips; set => Set(ref _showTips, value); }

        /// <summary>From the menu: brings the card back, in sight whatever is open.</summary>
        public void OpenTips()
        {
            if (_editor != null) CloseEditorCommand.Execute(null);
            ShowTips = true;
        }

        /// <summary>From the menu or the line under the list: the card about the web copy, in sight whatever is open.</summary>
        public void OpenWeb()
        {
            if (_editor != null) CloseEditorCommand.Execute(null);
            Web.IsOpen = true;
        }

        // ------------------------------------------------------------------ selection and editor

        public IssueRowViewModel Selected
        {
            get => _selected;
            set
            {
                // Rebuilding the list clears it, and the list box then reports "nothing selected": not the user's choice.
                if (_rebuilding) return;
                if (!Set(ref _selected, value)) return;
                Feedback = null; // a new choice: the last message no longer applies
                if (value == null)
                {
                    if (_editor != null && !_editor.IsNew) ShowEditor(null);
                }
                else if (_editor == null || _editor.Id != value.Id)
                {
                    OpenIssue(value.Issue);
                    Editor.Target = value.Target;
                }
            }
        }

        private void OpenIssue(Issue issue)
        {
            if (_drafts != null && _drafts.Edited.TryGetValue(issue.Id, out var kept))
            {
                ShowEditor(kept);
                kept.OnStoredChanged(issue); // a colleague may have changed it meanwhile
            }
            else ShowEditor(NewEditor(issue, false));
        }

        private void CloseEditor()
        {
            Feedback = null;
            ShowEditor(null);
            Deselect();
        }

        private void Deselect()
        {
            _selected = null;
            OnPropertyChanged(nameof(Selected));
        }

        public IssueEditorViewModel Editor
        {
            get => _editor;
            private set
            {
                if (!Set(ref _editor, value)) return;
                OnPropertyChanged(nameof(HasEditor));
                PublishMarkers(); // the open issue's marker is highlighted
            }
        }

        public bool HasEditor => _editor != null;

        /// <summary>
        /// What just happened, for the status line. The next message also ends the chance to undo.
        /// </summary>
        public string Feedback
        {
            get => _feedback;
            private set
            {
                _undo = null;
                if (!_isCapturing) Notice = null;
                if (Set(ref _feedback, value)) OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(CanUndo));
            }
        }

        /// <summary>The status line: the last message, else how many notes the list shows.</summary>
        public string StatusText => _feedback ?? CountText;

        /// <summary>Revit has been asked for a new note's spot and has not answered yet.</summary>
        public bool IsCapturing
        {
            get => _isCapturing;
            private set { if (Set(ref _isCapturing, value)) CommandManager.InvalidateRequerySuggested(); }
        }

        /// <summary>At the top of the panel, where it cannot be missed: what to click now, or why nothing happens.</summary>
        public string Notice { get => _notice; private set => Set(ref _notice, value); }

        private Action _undo;

        /// <summary>The last message can be taken back (a note was thrown away or deleted).</summary>
        public bool CanUndo => _undo != null;

        private void Undo()
        {
            var undo = _undo;
            Feedback = null;
            undo?.Invoke();
        }

        private IssueEditorViewModel NewEditor(Issue issue, bool isNew) =>
            new IssueEditorViewModel(issue, isNew, Session, _host, People, _clock, this);

        void IEditorOwner.Saved(IssueEditorViewModel editor, SavedChange change)
        {
            // The user may have moved on while the file was written: nothing to keep any more.
            foreach (var drafts in _draftsByProject.Values) drafts.Forget(editor);
            DraftsChanged();
            if (!ReferenceEquals(editor, _editor)) return;

            var note = editor.Original;
            if (change == SavedChange.Added)
            {
                // Someone who has just added a note wants to see it in the list, not wonder where it went.
                if (NoteScope.Includes(_scope, note, People.Me)) RebuildRows(checkTargets: false);
                else Scope = NoteScope.Active;
                var row = Rows.FirstOrDefault(r => r.Id == editor.Id);
                _selected = row;
                OnPropertyChanged(nameof(Selected));
                PublishMarkers();
                Feedback = row == null ? "Note added. The search or a filter keeps it out of the list." : "Note added. Everyone who works on this model sees it.";
            }
            else if (change == SavedChange.Status) Feedback = StatusFeedback(note);
        }

        /// <summary>Where the note went and who has it now: it may just have left the list.</summary>
        private string StatusFeedback(Issue note)
        {
            switch (note.Status)
            {
                case IssueStatus.InProgress: return People.IsMe(note.Assignee) ? "In progress. It stays under For you until it is done." : "In progress.";
                case IssueStatus.Resolved: return "Resolved. " + People.YouFirst(note.Author) + " will be asked to check it.";
                case IssueStatus.Closed: return "Closed. You find it under Done.";
                default: return "Open again" + (string.IsNullOrWhiteSpace(note.Assignee) ? "." : ", for " + People.You(note.Assignee) + ".");
            }
        }

        void IEditorOwner.Deleted(IssueEditorViewModel editor)
        {
            foreach (var drafts in _draftsByProject.Values) drafts.Edited.Remove(editor.Id);
            var store = Session.Store;
            if (ReferenceEquals(_editor, editor)) Editor = null; // not ShowEditor: there is nothing to keep
            Deselect();
            DraftsChanged();
            var note = editor.Original;
            Feedback = "Note deleted.";
            _undo = async () =>
            {
                if (!ReferenceEquals(store, Session.Store)) return;
                try { await Session.RestoreAsync(note); }
                catch (Exception ex)
                {
                    AppLog.Error("Bringing a deleted note back failed", ex);
                    Feedback = "The note could not be brought back: " + ex.Message;
                    return;
                }
                if (Rows.FirstOrDefault(r => r.Id == note.Id) is IssueRowViewModel row) Selected = row;
            };
            OnPropertyChanged(nameof(CanUndo));
        }

        // ------------------------------------------------------------------ unfinished text

        /// <summary>Text typed in one project but not saved. Kept until it is saved or discarded, or Revit closes.</summary>
        private sealed class Drafts
        {
            /// <summary>The issue being added, while its form is not on screen.</summary>
            public IssueEditorViewModel New;

            /// <summary>Changed or commented issues whose form is not on screen, by id.</summary>
            public readonly Dictionary<string, IssueEditorViewModel> Edited = new Dictionary<string, IssueEditorViewModel>();

            /// <summary>The issue that was on screen when the user went to another project; shown again on return.</summary>
            public string ReopenId;

            /// <summary>Drops a form with nothing left to keep.</summary>
            public void Forget(IssueEditorViewModel editor)
            {
                if (ReferenceEquals(New, editor) && !editor.IsNew) New = null;
                if (Edited.TryGetValue(editor.Id, out var kept) && ReferenceEquals(kept, editor) && !editor.HasUnsaved) Edited.Remove(editor.Id);
            }
        }

        private readonly Dictionary<string, Drafts> _draftsByProject = new Dictionary<string, Drafts>();
        private Drafts _drafts; // the open project's
        private string _projectKey;

        /// <summary>A new issue was started and its form is not on screen.</summary>
        public bool HasNewDraft => _drafts?.New != null && Session.IsConnected;

        public string NewDraftText
        {
            get
            {
                var draft = _drafts?.New;
                if (draft == null) return null;
                var text = new[] { draft.Title, draft.Body }.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
                return "Unfinished note" + (text == null ? "" : ": " + text.Trim());
            }
        }

        /// <summary>
        /// The one way to change what the form shows. Whatever was typed in the form it replaces is kept: a new issue
        /// gets a line above the list, a changed one a pencil on its row, and opening it brings the text back.
        /// </summary>
        private void ShowEditor(IssueEditorViewModel next)
        {
            var before = _editor;
            if (_drafts != null)
            {
                if (before != null && !ReferenceEquals(before, next))
                {
                    if (before.IsNew) _drafts.New = before;
                    else if (before.HasUnsaved)
                    {
                        _drafts.Edited[before.Id] = before;
                        Feedback = "The unsaved changes in " + (before.Original.Number.HasValue ? "#" + before.Original.Number : "\"" + before.Original.Title + "\"") +
                                   " are kept. Open that note again to save or undo them.";
                    }
                }
                if (next != null)
                {
                    if (ReferenceEquals(_drafts.New, next)) _drafts.New = null;
                    _drafts.Edited.Remove(next.Id);
                    _drafts.ReopenId = null;
                }
            }
            Editor = next;
            DraftsChanged();
        }

        private void DraftsChanged()
        {
            foreach (var row in Rows) row.HasDraft = _drafts != null && _drafts.Edited.ContainsKey(row.Id);
            OnPropertyChanged(nameof(HasNewDraft));
            OnPropertyChanged(nameof(NewDraftText));
        }

        private void ContinueDraft()
        {
            var draft = _drafts?.New;
            if (draft == null) return;
            Feedback = null;
            ShowEditor(draft);
            Deselect();
        }

        void IEditorOwner.Discarded(IssueEditorViewModel editor) => Discard(editor);

        private void Discard(IssueEditorViewModel editor)
        {
            if (editor == null) return;
            foreach (var drafts in _draftsByProject.Values)
                if (ReferenceEquals(drafts.New, editor)) drafts.New = null;
            if (ReferenceEquals(_editor, editor)) Editor = null; // not ShowEditor: the text is not wanted
            DraftsChanged();

            // Nobody is asked first, so text that took some typing can be brought back.
            Feedback = null;
            if (!editor.HasUnsaved || _drafts == null) return;
            Feedback = "Note thrown away.";
            _undo = () =>
            {
                if (_drafts == null || _drafts.New != null) return;
                _drafts.New = editor;
                ContinueDraft();
            };
            OnPropertyChanged(nameof(CanUndo));
        }

        /// <summary>
        /// Esc: leaves the fields when nothing was changed in them, else closes the issue. A new issue with nothing typed is
        /// dropped, anything else is kept.
        /// </summary>
        public void CloseOrKeep()
        {
            if (_editor == null) return;
            if (_editor.IsEditing && !_editor.IsDirty) _editor.RevertCommand.Execute(null);
            else if (_editor.IsNew && !_editor.HasUnsaved) Discard(_editor);
            else CloseEditor();
        }

        /// <summary>Another project, or this one again: puts the open form away and brings back what was open here.</summary>
        private void SwitchDrafts()
        {
            if (_drafts != null && _editor != null && (_editor.IsNew || _editor.HasUnsaved)) _drafts.ReopenId = _editor.Id;
            ShowEditor(null);

            var model = Session.Model;
            var key = model == null || model.IsFamily ? null : model.ProjectKey;
            if (key != _projectKey && key != null && _projectKey != null && model.SavedAs && _drafts != null && !_draftsByProject.ContainsKey(key))
            {
                _draftsByProject.Remove(_projectKey); // Save As: still the same open model
                _draftsByProject[key] = _drafts;
            }
            _projectKey = key;
            if (key == null) _drafts = null;
            else if (!_draftsByProject.TryGetValue(key, out _drafts)) _draftsByProject[key] = _drafts = new Drafts();
        }

        /// <summary>Shows the issue again that was being written when the user left this project.</summary>
        private void ReopenDraft()
        {
            var id = _drafts?.ReopenId;
            if (id == null || _editor != null || !Session.IsConnected) return;
            if (_drafts.New?.Id == id) ShowEditor(_drafts.New);
            else
            {
                var issue = Session.AllIssues.FirstOrDefault(i => i.Id == id);
                if (issue == null && Session.AllIssues.Count == 0) return; // not loaded yet
                _drafts.ReopenId = null;
                if (issue == null) return;
                OpenIssue(issue);
                _selected = Rows.FirstOrDefault(r => r.Id == id);
                OnPropertyChanged(nameof(Selected));
            }
        }

        // ------------------------------------------------------------------ add / open

        private void AddIssue()
        {
            if (HasNewDraft)
            {
                ContinueDraft();
                Feedback = "This note is not finished yet. Add it or throw it away, then start the next one.";
                return;
            }
            CaptureSpot(true, spot =>
            {
                Deselect();
                var issue = IssueWorkflow.Create(People.Me, _clock(), null, null);
                issue.Number = IssueNumbers.Next(Session.AllIssues);
                issue.Model = Session.CurrentModel;
                var editor = NewEditor(issue, true);
                editor.SetSpot(spot);
                ShowEditor(editor);
            });
        }

        /// <summary>From the ribbon: the same as Add, whatever state the panel is in.</summary>
        public void AddFromRibbon()
        {
            if (_editor != null && _editor.IsNew && !_isCapturing) Feedback = "This note is not finished yet. Add it or throw it away, then start the next one.";
            else if (AddIssueCommand.CanExecute(null)) AddIssueCommand.Execute(null);
        }

        void IEditorOwner.PickSpot(IssueEditorViewModel editor)
        {
            if (_isCapturing) return;
            CaptureSpot(false, spot =>
            {
                editor.SetSpot(spot);
                PublishMarkers();
            });
        }

        private void CaptureSpot(bool useSelection, Action<CaptureResult> use)
        {
            Feedback = null;
            IsCapturing = true;
            var busy = RevitBusy.Watch(() => Notice = "Revit is still busy with another tool. Press Esc in the view to leave it, then click the spot for the note.");
            _host.CaptureSpot(useSelection, prompt =>
            {
                busy.Stop();
                Notice = prompt == SpotPrompt.Anywhere
                    ? "Click the spot in the view that the note is about. Esc cancels."
                    : "Click the element in the view that the note is about. Esc cancels.";
            }, result =>
            {
                busy.Stop();
                IsCapturing = false;
                Notice = result.Error;
                if (result.Error == null && !result.Cancelled) use(result);
            });
        }

        // ------------------------------------------------------------------ markers

        /// <summary>
        /// The notes in the list (so the user's filter applies) that have a location, drawn as markers. The open note always
        /// has one too: also while it is being added, so that the user sees where it goes.
        /// </summary>
        private void PublishMarkers()
        {
            if (_markers == null) return;
            var openId = _editor?.Id;
            var markers = new List<MarkerInfo>();
            if (Session.IsConnected)
            {
                markers.AddRange(Rows.Where(r => HasPoint(r.Issue)).Select(r => Marker(r.Issue, r.Id == openId, r.Issue.Title)));
                if (_editor != null && Rows.All(r => r.Id != openId) && HasPoint(_editor.Original) && (!_editor.Original.IsOtherModel || Session.ShowOtherModels))
                    markers.Add(Marker(_editor.Original, true, _editor.IsNew ? "New note" : _editor.Original.Title));
            }
            _markers.Publish(markers);
        }

        private static bool HasPoint(Issue issue) => issue.Location?.Point != null && issue.Location.Point.Length == 3;

        private MarkerInfo Marker(Issue issue, bool isOpen, string title) =>
            new MarkerInfo(issue.Id, issue.Number, issue.Location.Point, issue.View?.UniqueId, issue.Status, isOpen,
                title, issue.Body, string.IsNullOrWhiteSpace(issue.Assignee) ? null : People.NameOf(issue.Assignee), issue.Priority, issue.View?.Type);

        /// <summary>A marker was clicked in a view: select its issue.</summary>
        public void SelectIssue(string id)
        {
            var row = Rows.FirstOrDefault(r => r.Id == id);
            if (row != null) Selected = row;
        }

        /// <summary>A marker was double-clicked: open its view as it was when the issue was added.</summary>
        public void OpenIssueView(string id)
        {
            var row = Rows.FirstOrDefault(r => r.Id == id);
            if (row != null) OpenView(row);
        }

        public void OpenView(IssueRowViewModel row)
        {
            if (row == null) return;
            Selected = row;
            var kept = Feedback; // "the unsaved changes in ... are kept"
            var busy = RevitBusy.Watch(() => { if (!_isCapturing) Notice = Display.BusyOpening; });
            _host.OpenView(row.Issue, result =>
            {
                busy.Stop();
                row.Target = result.Target;
                if (_editor != null && _editor.Id == row.Id) _editor.Target = result.Target;
                Feedback = Display.OpenViewMessage(row.Issue, result) ?? kept;
            });
        }

        // ------------------------------------------------------------------ filter bar

        /// <summary>One of <see cref="NoteScope"/>.</summary>
        public string Scope { get => _scope; set { if (Set(ref _scope, value ?? NoteScope.Active)) FilterChanged(); } }

        public string SearchText { get => _search; set { if (Set(ref _search, value)) FilterChanged(); } }

        public bool PriorityHigh { get => _high; set { if (Set(ref _high, value)) FilterChanged(); } }
        public bool PriorityNormal { get => _normal; set { if (Set(ref _normal, value)) FilterChanged(); } }
        public bool PriorityLow { get => _low; set { if (Set(ref _low, value)) FilterChanged(); } }

        public string Author
        {
            get => _author;
            set
            {
                if ((value ?? Anyone) == _author) return;
                _author = value ?? Anyone;
                People.Add(_author); // the choice must exist before the combo box sees the value
                OnPropertyChanged();
                FilterChanged();
            }
        }

        public string AssigneeFilter
        {
            get => _assignee;
            set
            {
                if ((value ?? Anyone) == _assignee) return;
                _assignee = value ?? Anyone;
                People.Add(_assignee);
                OnPropertyChanged();
                FilterChanged();
            }
        }

        /// <summary>Filters set in the Filters popover (priority, author, assignee); the scope and search are visible.</summary>
        public int ActiveFilterCount =>
            (_high || _normal || _low ? 1 : 0) + (string.IsNullOrEmpty(_author) ? 0 : 1) + (string.IsNullOrEmpty(_assignee) ? 0 : 1);

        public bool HasActiveFilters => ActiveFilterCount > 0;

        /// <summary>The popover's filters in words, for the line under the search: "High priority · added by Mari Mets · for you".</summary>
        public string FilterSummary
        {
            get
            {
                var parts = new List<string>();
                if (_high) parts.Add("High");
                if (_normal) parts.Add("Normal");
                if (_low) parts.Add("Low");
                if (parts.Count > 1) parts = new List<string> { string.Join(" or ", parts) };
                if (parts.Count > 0) parts[0] += " priority";
                if (!string.IsNullOrEmpty(_author)) parts.Add("added by " + People.You(_author));
                if (!string.IsNullOrEmpty(_assignee)) parts.Add("for " + People.You(_assignee));
                return parts.Count == 0 ? null : string.Join(" · ", parts);
            }
        }

        private void FiltersChanged()
        {
            OnPropertyChanged(nameof(ActiveFilterCount));
            OnPropertyChanged(nameof(HasActiveFilters));
            OnPropertyChanged(nameof(FilterSummary));
        }

        public IReadOnlyList<Choice> SortColumns { get; } = new[]
        {
            new Choice(IssueQuery.SortModified, "Last change"), new Choice(IssueQuery.SortCreated, "Date added"),
            new Choice(IssueQuery.SortPriority, "Priority"), new Choice(IssueQuery.SortStatus, "Status"),
            new Choice(IssueQuery.SortTitle, "Title"), new Choice(IssueQuery.SortAssignee, "Who it is for")
        };

        public string SortColumn
        {
            get => _sortColumn;
            set { if (Set(ref _sortColumn, value ?? IssueQuery.SortModified)) { OnPropertyChanged(nameof(SortDirectionText)); FilterChanged(); } }
        }

        public bool SortDescending
        {
            get => _sortDescending;
            set { if (Set(ref _sortDescending, value)) { OnPropertyChanged(nameof(SortDirectionText)); FilterChanged(); } }
        }

        /// <summary>What comes first now, for the button that turns the order round.</summary>
        public string SortDirectionText
        {
            get
            {
                string first, last;
                switch (_sortColumn)
                {
                    case IssueQuery.SortPriority: first = "High priority"; last = "Low priority"; break;
                    case IssueQuery.SortStatus: first = "Closed"; last = "Open"; break;
                    case IssueQuery.SortTitle:
                    case IssueQuery.SortAssignee: first = "Z"; last = "A"; break;
                    default: first = "Newest"; last = "Oldest"; break;
                }
                return (_sortDescending ? first : last) + " first. Click to turn the order round.";
            }
        }

        private void ClearFilters()
        {
            _loadingSettings = true;
            SearchText = null;
            PriorityHigh = PriorityNormal = PriorityLow = false;
            Author = Anyone;
            AssigneeFilter = Anyone;
            _loadingSettings = false;
            FilterChanged();
        }

        private IssueFilter BuildFilter()
        {
            var filter = new IssueFilter { Text = _search, Author = NullIfEmpty(_author), Assignee = NullIfEmpty(_assignee) };
            if (_high) filter.Priorities.Add(IssuePriority.High);
            if (_normal) filter.Priorities.Add(IssuePriority.Normal);
            if (_low) filter.Priorities.Add(IssuePriority.Low);
            return filter;
        }

        private void FilterChanged()
        {
            if (_loadingSettings) return;
            Feedback = null;
            FiltersChanged();
            SaveSettings();
            RebuildRows(checkTargets: false);
        }

        // ------------------------------------------------------------------ list

        private void RebuildRows(bool checkTargets)
        {
            var now = _clock();
            // Search and filters first, then the scope: the scope buttons tell how many notes each would show.
            var matching = IssueQuery.Apply(Session.Issues, BuildFilter(), new IssueSort { Column = _sortColumn, Descending = _sortDescending }, People.NameOf);
            ForYouCount = matching.Count(i => IssueQuery.NeedsUser(i, People.Me));
            DoneCount = matching.Count(i => i.IsDone);
            AllCount = matching.Count;
            var shown = matching.Where(i => NoteScope.Includes(_scope, i, People.Me));
            var selectedId = _selected?.Id;

            _rebuilding = true;
            try
            {
                Rows.Clear();
                foreach (var issue in shown)
                {
                    var row = new IssueRowViewModel(issue, now, People);
                    if (_targets.TryGetValue(issue.Id, out var t)) row.Target = t;
                    Rows.Add(row);
                }
            }
            finally
            {
                _rebuilding = false;
            }

            _selected = selectedId == null ? null : Rows.FirstOrDefault(r => r.Id == selectedId);
            OnPropertyChanged(nameof(Selected));

            if (_editor != null && !_editor.IsNew)
                _editor.OnStoredChanged(Session.AllIssues.FirstOrDefault(i => i.Id == _editor.Id));
            ReopenDraft();
            DraftsChanged();
            ExplainEmpty();

            foreach (var name in new[] { nameof(EmptyTitle), nameof(EmptyText), nameof(EmptyActionText), nameof(EmptyBySearch), nameof(ForYouCount), nameof(HasForYou), nameof(DoneCount) })
                OnPropertyChanged(name);
            OnPropertyChanged(nameof(HasRows));
            OnPropertyChanged(nameof(ShowNoIssues));
            OnPropertyChanged(nameof(ShowNoMatches));
            OnPropertyChanged(nameof(CountText));
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(ActiveCount));
            OnPropertyChanged(nameof(AllCount));
            PublishMarkers();

            if (checkTargets && Session.IsConnected && Session.Issues.Count > 0)
            {
                _host.CheckTargets(Session.Issues, states =>
                {
                    _targets = states;
                    foreach (var row in Rows) row.Target = states.TryGetValue(row.Id, out var s) ? s : TargetState.Ok;
                    if (_editor != null && states.TryGetValue(_editor.Id, out var es)) _editor.Target = es;
                });
            }
        }

        // ------------------------------------------------------------------ settings and session

        private string _context;

        private void OnSessionPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            // Another model, folder or state: start clean with that project's filter and sort.
            var context = Session.State + "|" + Session.Model?.DocumentKey + "|" + Session.FolderPath;
            if (context != _context)
            {
                _context = context;
                SwitchDrafts();
                _selected = null;
                _targets = new Dictionary<string, TargetState>();
                Feedback = null;
                People.Reset();
                People.Update(Session.People, Session.Issues);
                LoadSettings();
                RebuildRows(checkTargets: false);
            }
            OnPropertyChanged(nameof(ShowNoIssues));
            OnPropertyChanged(nameof(ShowNoMatches));
            CommandManager.InvalidateRequerySuggested(); // Add works at once, not at the next mouse move
        }

        private void LoadSettings()
        {
            var settings = Session.Settings;
            _loadingSettings = true;
            try
            {
                var f = settings?.Filter ?? new IssueFilter();
                SearchText = f.Text;
                Scope = NoteScope.Of(settings);
                PriorityHigh = f.Priorities.Contains(IssuePriority.High);
                PriorityNormal = f.Priorities.Contains(IssuePriority.Normal);
                PriorityLow = f.Priorities.Contains(IssuePriority.Low);
                Author = f.Author ?? Anyone;
                AssigneeFilter = f.Assignee ?? Anyone;
                SortColumn = settings?.Sort?.Column ?? IssueQuery.SortModified;
                SortDescending = settings?.Sort?.Descending ?? true;
            }
            finally
            {
                _loadingSettings = false;
            }
            FiltersChanged();
        }

        private void SaveSettings()
        {
            var settings = Session.Settings;
            if (settings == null) return;
            var filter = BuildFilter();
            if (_scope == NoteScope.Done) filter.Statuses.Add(IssueStatus.Resolved); // for a version before 0.5, which has no scopes
            else if (_scope != NoteScope.All) filter.Statuses.AddRange(new[] { IssueStatus.Open, IssueStatus.InProgress });
            settings.Scope = _scope;
            settings.Filter = filter;
            settings.Sort = new IssueSort { Column = _sortColumn, Descending = _sortDescending };
            Session.SaveSettings();
        }

        private static string NullIfEmpty(string s) => string.IsNullOrWhiteSpace(s) ? null : s;
    }
}
