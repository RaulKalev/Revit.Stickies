using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using MaterialDesignThemes.Wpf;
using Stickies.Core.Issues;
using Stickies.Core.Models;
using Stickies.Core.Store;
using Stickies.Infrastructure;
using Stickies.Session;
using Stickies.UI.Mvvm;

namespace Stickies.UI.ViewModels
{
    public sealed class StatusActionViewModel
    {
        public StatusActionViewModel(string text, string toolTip, IssueStatus status, ICommand command)
        {
            Text = text;
            ToolTip = toolTip;
            Status = status;
            Command = command;
        }

        public string Text { get; }
        public string ToolTip { get; }
        public IssueStatus Status { get; }
        public ICommand Command { get; }

        /// <summary>The step the note is waiting for (Resolve, or Close for its author): the filled button.</summary>
        public bool IsPrimary => Status == IssueStatus.Resolved || Status == IssueStatus.Closed;

        public PackIconKind Icon =>
            Status == IssueStatus.Resolved ? PackIconKind.Check :
            Status == IssueStatus.Closed ? PackIconKind.CheckAll :
            Status == IssueStatus.InProgress ? PackIconKind.ProgressClock : PackIconKind.Restore;
    }

    public sealed class CommentViewModel
    {
        public CommentViewModel(IssueComment comment, DateTimeOffset now, bool isFirst, string author)
        {
            IsFirst = isFirst;
            Author = author;
            Text = comment.Text;
            When = Display.When(comment.At, now);
            Exact = Display.Exact(comment.At);
        }

        public bool IsFirst { get; }
        public string Author { get; }
        public string Text { get; }
        public string When { get; }
        public string Exact { get; }
    }

    /// <summary>What a save changed.</summary>
    public enum SavedChange
    {
        Added,
        Edited,
        Status,
        Comment
    }

    /// <summary>The panel around the form (<see cref="PaneViewModel"/>).</summary>
    public interface IEditorOwner
    {
        /// <summary>A change reached the file.</summary>
        void Saved(IssueEditorViewModel editor, SavedChange change);

        /// <summary>The user threw a new note away.</summary>
        void Discarded(IssueEditorViewModel editor);

        /// <summary>The note's file is gone.</summary>
        void Deleted(IssueEditorViewModel editor);

        /// <summary>The user wants to click the spot of a new note again.</summary>
        void PickSpot(IssueEditorViewModel editor);
    }

    /// <summary>
    /// The selected (or new) note. It opens for reading, with its status actions and comments; the fields appear when the
    /// user edits it. Every change is applied to a fresh copy of the stored note and saved with an overwrite guard. When
    /// somebody else changed the note meanwhile, both changes are kept; only a field that both changed needs a decision.
    /// </summary>
    public sealed class IssueEditorViewModel : ObservableObject
    {
        private readonly MarkupSession _session;
        private readonly IRevitHost _host;
        private readonly PeopleViewModel _people;
        private readonly Func<DateTimeOffset> _clock;
        private readonly IEditorOwner _owner;

        private Issue _original;
        private bool _isNew, _editing, _typingAssignee, _spotFromSelection;
        private string _title, _body, _assignee, _newComment;
        private IssuePriority _priority;
        private bool _isBusy;
        private string _banner;
        private bool _bannerIsError, _hasConflict;
        private TargetState _target;

        public IssueEditorViewModel(Issue issue, bool isNew, MarkupSession session, IRevitHost host, PeopleViewModel people,
            Func<DateTimeOffset> clock, IEditorOwner owner)
        {
            _session = session;
            _host = host;
            _people = people;
            _clock = clock;
            _owner = owner;
            _original = issue;
            _isNew = isNew;

            SaveCommand = new RelayCommand(() => _ = SaveAsync(), () => CanSave);
            EditCommand = new RelayCommand(Edit, () => !IsEditing && !_isBusy);
            RevertCommand = new RelayCommand(Revert, () => IsEditing && !_isBusy);
            DeleteCommand = new RelayCommand(() => _ = DeleteAsync(), () => CanDelete && !_isBusy);
            PickSpotCommand = new RelayCommand(() => _owner.PickSpot(this), () => _isNew && !_isBusy);
            AddCommentCommand = new RelayCommand(() => _ = AddCommentAsync(), () => !_isNew && !_isBusy && !string.IsNullOrWhiteSpace(_newComment));
            OpenViewCommand = new RelayCommand(OpenView, () => _original.View != null && !_isBusy);
            UseTheirsCommand = new RelayCommand(UseTheirs, () => !_isNew && !_isBusy);
            SetStatusCommand = new RelayCommand(p => _ = SetStatusAsync((IssueStatus)p), p => p is IssueStatus && !_isNew && !_isBusy);
            LoadFields();
        }

        public ICommand SaveCommand { get; }
        public ICommand EditCommand { get; }
        public ICommand RevertCommand { get; }
        public ICommand DeleteCommand { get; }
        public ICommand PickSpotCommand { get; }
        public ICommand AddCommentCommand { get; }
        public ICommand OpenViewCommand { get; }
        public ICommand UseTheirsCommand { get; }
        public ICommand SetStatusCommand { get; }

        public Issue Original => _original;
        public string Id => _original.Id;
        public bool IsNew => _isNew;

        /// <summary>The number on the note's marker in the views.</summary>
        public string NumberText => _original.Number?.ToString();

        public string Heading => _isNew ? "New note" : Display.Status(_original.Status);
        public IssueStatus Status => _original.Status;

        // ------------------------------------------------------------------ fields

        public string Title { get => _title; set { if (Set(ref _title, value)) FieldsChanged(); } }
        public string Body { get => _body; set { if (Set(ref _body, value)) FieldsChanged(); } }

        /// <summary>Whom the note is for: a user name, or the real name somebody typed.</summary>
        public string Assignee
        {
            get => _assignee;
            set
            {
                if (!Set(ref _assignee, value)) return;
                OnPropertyChanged(nameof(AssigneeChoice));
                FieldsChanged();
            }
        }

        /// <summary>The same as a choice from <see cref="PeopleViewModel.AssigneeChoices"/>, one of which lets the user type a name.</summary>
        public string AssigneeChoice
        {
            get => _typingAssignee ? PeopleViewModel.SomeoneElse : _people.ChoiceFor(_assignee) ?? PeopleViewModel.SomeoneElse;
            set
            {
                if (value == null || value == AssigneeChoice) return; // null: the list is being filled, not a choice
                _typingAssignee = value == PeopleViewModel.SomeoneElse;
                Assignee = _typingAssignee || value.Length == 0 ? null : value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsTypingAssignee));
            }
        }

        public bool IsTypingAssignee => AssigneeChoice == PeopleViewModel.SomeoneElse;

        public IssuePriority Priority
        {
            get => _priority;
            set
            {
                if (!Set(ref _priority, value)) return;
                OnPropertyChanged(nameof(IsLow));
                OnPropertyChanged(nameof(IsNormal));
                OnPropertyChanged(nameof(IsHigh));
                FieldsChanged();
            }
        }

        public bool IsLow { get => _priority == IssuePriority.Low; set { if (value) Priority = IssuePriority.Low; } }
        public bool IsNormal { get => _priority == IssuePriority.Normal; set { if (value) Priority = IssuePriority.Normal; } }
        public bool IsHigh { get => _priority == IssuePriority.High; set { if (value) Priority = IssuePriority.High; } }

        public bool IsDirty => _isNew || FieldsDiffer;

        /// <summary>The user typed or chose something that is not in the file yet, an unposted comment included.</summary>
        public bool HasUnsaved => FieldsDiffer || HasNewComment;

        private bool FieldsDiffer =>
            Norm(_title) != Norm(_original.Title) || Norm(_body) != Norm(_original.Body) ||
            Norm(_assignee) != Norm(_original.Assignee) || _priority != _original.Priority;

        public bool CanSave => !_isBusy && IsDirty && !(string.IsNullOrWhiteSpace(_title) && string.IsNullOrWhiteSpace(_body));
        public string SaveToolTip => CanSave ? "Ctrl+Enter" : IsDirty ? "Write first what needs attention" : "Nothing has been changed yet";
        public string SaveText => _isNew ? "Add note" : "Save";

        /// <summary>The fields show instead of the text: a new note, one the user edits, or one with unsaved changes.</summary>
        public bool IsEditing => _editing || IsDirty;
        public bool IsReading => !IsEditing;
        public bool IsEditingStored => IsEditing && !_isNew;

        /// <summary>Offered while editing one's own note that nobody else has worked on.</summary>
        public bool CanDelete => !_isNew && IssueWorkflow.CanDelete(_original, _people.Me);

        private void Edit()
        {
            _editing = true;
            FieldsChanged();
            CommandManager.InvalidateRequerySuggested();
        }

        // ------------------------------------------------------------------ a new note's spot

        /// <summary>Where a new note sits: "On Security Devices, in EN_2_korrus_VVS".</summary>
        public string SpotText
        {
            get
            {
                var element = _original.Location?.ElementCategory;
                var hasElement = _original.Location?.ElementUniqueId != null;
                var what = _spotFromSelection ? "On the element that was selected in Revit" + (element == null ? "" : " (" + element + ")") :
                    hasElement ? "On " + (element ?? "the element you clicked") : "Where you clicked";
                return what + (_original.View?.Name == null ? "" : ", in " + _original.View.Name);
            }
        }

        /// <summary>The spot the user clicked for this note, the first time or again.</summary>
        public void SetSpot(CaptureResult spot)
        {
            _original.Location = spot.Location;
            _original.View = spot.View;
            _spotFromSelection = spot.FromSelection;
            OnPropertyChanged(nameof(SpotText));
        }

        // ------------------------------------------------------------------ read-only details

        public string TitleText => string.IsNullOrWhiteSpace(_original.Title) ? "(untitled)" : _original.Title;
        public string BodyText => string.IsNullOrWhiteSpace(_original.Body) ? null : _original.Body.Trim();
        public string AssigneeText => IsUnassigned ? "Nobody yet" : _people.YouFirst(_original.Assignee);
        public bool IsUnassigned => string.IsNullOrWhiteSpace(_original.Assignee);
        public bool IsHighPriority => _original.Priority == IssuePriority.High;
        public bool IsLowPriority => _original.Priority == IssuePriority.Low;

        public string CreatedText => "Added by " + _people.You(_original.Author) + " · " + Display.When(_original.Created, _clock());
        public string CreatedExact => Display.Exact(_original.Created);
        public string ResolvedText => _original.ResolvedAt.HasValue
            ? _people.YouFirst(_original.ResolvedBy) + " · " + Display.When(_original.ResolvedAt.Value, _clock())
            : null;
        public string ResolvedExact => _original.ResolvedAt.HasValue ? Display.Exact(_original.ResolvedAt.Value) : null;

        public string ArchivedText => _original.IsArchived
            ? "This note has been done for over a week, so it is in the archive. Reopen it or add a comment to bring it back."
            : null;

        public string ViewText => _original.View?.Name;
        public string ViewTypeText => _original.View == null ? null : Display.ViewType(_original.View.Type);
        public string ElementText => _original.Location?.ElementCategory;

        /// <summary>The model a note of another model in the folder was added in.</summary>
        public string OtherModelText => !_original.IsOtherModel ? null : string.IsNullOrWhiteSpace(_original.Model?.Name) ? "Another model" : _original.Model.Name;

        public IReadOnlyList<StatusActionViewModel> StatusActions =>
            _isNew ? new List<StatusActionViewModel>() :
            IssueWorkflow.NextStatuses(_original, _people.Me)
                .Select(s => new StatusActionViewModel(Display.StatusAction(s), ActionToolTip(s), s, SetStatusCommand))
                .OrderBy(a => a.IsPrimary ? 0 : 1)
                .ToList();

        private string ActionToolTip(IssueStatus status)
        {
            switch (status)
            {
                case IssueStatus.InProgress: return IsUnassigned ? "You take this note: others see that you are working on it" : "Shows others that this is being worked on";
                case IssueStatus.Resolved: return "It is fixed. " + _people.YouFirst(_original.Author) + " will be asked to check it.";
                case IssueStatus.Closed: return "It is done, and nothing more is needed";
                default: return "It needs more work after all";
            }
        }

        /// <summary>Whose turn it is and what the buttons are for, in one line above them.</summary>
        public string NextStep
        {
            get
            {
                if (_isNew || _original.IsArchived) return null;
                var mine = _people.IsMe(_original.Author);
                var author = _people.NameOf(_original.Author);
                switch (_original.Status)
                {
                    case IssueStatus.Resolved:
                        if (!mine) return author + " checks the fix and then closes this note.";
                        return IssueQuery.WaitsForCheck(_original)
                            ? _people.YouFirst(_original.ResolvedBy) + " fixed this. Check it, then close the note, or reopen it if something is missing."
                            : "You resolved this yourself. Close it when you are sure.";
                    case IssueStatus.Closed:
                        return null;
                    default:
                        if (mine)
                            return IsUnassigned ? "Nobody has this note yet. Use the pencil to choose who should fix it."
                                : _people.IsMe(_original.Assignee) ? "This one is yours. Close it when it is done."
                                : (_original.Status == IssueStatus.InProgress ? _people.NameOf(_original.Assignee) + " is working on it" : "Waiting for " + _people.NameOf(_original.Assignee)) +
                                  ". You can close it yourself if it is no longer needed.";
                        return _people.IsMe(_original.Assignee) || IsUnassigned
                            ? "Fixed it? Press Resolve, and " + author + " will check it."
                            : _people.NameOf(_original.Assignee) + " has this note. Once it is fixed, " + author + " checks it.";
                }
            }
        }

        public ObservableCollection<CommentViewModel> Comments { get; } = new ObservableCollection<CommentViewModel>();
        public bool HasComments => Comments.Count > 0;
        public string NewComment { get => _newComment; set { if (Set(ref _newComment, value)) OnPropertyChanged(nameof(HasNewComment)); } }
        public bool HasNewComment => !string.IsNullOrWhiteSpace(_newComment);

        public TargetState Target
        {
            get => _target;
            set
            {
                if (!Set(ref _target, value)) return;
                OnPropertyChanged(nameof(TargetText));
            }
        }

        public string TargetText =>
            _original.IsOtherModel ? null : // its view and element are in the other model
            _target.HasFlag(TargetState.ViewMissing) ? "The view this note was made in no longer exists." :
            _target.HasFlag(TargetState.ElementMissing) ? "The element this note is about no longer exists." : null;

        public bool IsBusy
        {
            get => _isBusy;
            private set { if (Set(ref _isBusy, value)) CommandManager.InvalidateRequerySuggested(); } // the buttons follow at once, not at the next mouse move
        }

        /// <summary>Message above the form (conflict, error or notice).</summary>
        public string Banner { get => _banner; private set => Set(ref _banner, value); }
        public bool BannerIsError { get => _bannerIsError; private set => Set(ref _bannerIsError, value); }

        /// <summary>This user and somebody else changed the same field: the user keeps their own by saving, or takes the other's.</summary>
        public bool HasConflict { get => _hasConflict; private set => Set(ref _hasConflict, value); }

        // ------------------------------------------------------------------ actions

        private async Task SaveAsync()
        {
            var wasNew = _isNew;
            // An unfinished note may have waited a while: someone else can have used its number by now.
            if (wasNew && _session.AllIssues.Any(i => i.Number == _original.Number)) _original.Number = IssueNumbers.Next(_session.AllIssues);
            var typed = Tuple.Create(_title, _body, _assignee, _priority);
            if (!await CommitAsync(SavedChange.Edited, i =>
            {
                string title = _title, body = _body;
                IssueWorkflow.SplitTitle(ref title, ref body);
                IssueWorkflow.Edit(i, title, body, _priority, _people.UserOf(_assignee), _clock());
            })) return;
            _editing = false;
            if (typed.Equals(Tuple.Create(_title, _body, _assignee, _priority))) LoadFields();
            else FieldsChanged(); // typed on while the file was written
            _owner.Saved(this, wasNew ? SavedChange.Added : SavedChange.Edited);
        }

        private async Task SetStatusAsync(IssueStatus status)
        {
            if (await CommitAsync(SavedChange.Status, i => IssueWorkflow.SetStatus(i, status, _people.Me, _clock()))) _owner.Saved(this, SavedChange.Status);
        }

        private async Task AddCommentAsync()
        {
            var text = _newComment;
            if (!await CommitAsync(SavedChange.Comment, i => IssueWorkflow.AddComment(i, _people.Me, text, _clock()))) return;
            if (_newComment == text) NewComment = null;
            _owner.Saved(this, SavedChange.Comment);
        }

        private async Task DeleteAsync()
        {
            IsBusy = true;
            try
            {
                if (await _session.DeleteAsync(_original) == SaveOutcome.Saved)
                {
                    _owner.Deleted(this);
                    return;
                }
                var latest = await _session.LoadLatestAsync(_original.Id);
                if (latest != null) TakeIn(latest);
                ShowBanner("Someone else changed this note a moment ago, so it was not deleted.", true);
            }
            catch (Exception ex)
            {
                if (!(ex is InvalidOperationException)) AppLog.Error("Deleting issue " + _original.Id + " failed", ex);
                ShowBanner(ex is InvalidOperationException ? ex.Message : "The note could not be deleted: " + ex.Message, true);
            }
            finally
            {
                IsBusy = false;
            }
        }

        /// <summary>
        /// Applies one change to a copy of the stored note and saves it. When somebody else saved the note first, the change
        /// is made again on top of theirs, unless the two contradict each other. Returns true when saved.
        /// </summary>
        private async Task<bool> CommitAsync(SavedChange kind, Action<Issue> change)
        {
            var both = new List<string>();
            IsBusy = true;
            try
            {
                for (var attempt = 1; ; attempt++)
                {
                    var working = IssueWorkflow.Clone(_original);
                    try { change(working); }
                    catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException)
                    {
                        ShowBanner(ex.Message, true);
                        return false;
                    }

                    var outcome = await _session.SaveAsync(working, _isNew ? (DateTimeOffset?)null : _original.Modified);
                    if (outcome == SaveOutcome.Saved)
                    {
                        _original = working;
                        _isNew = false;
                        if (kind == SavedChange.Edited || both.Count == 0) ClearBanner();
                        if (IsDirty) RefreshDetails(); // field edits that were not part of this save stay in the form
                        else LoadFields();
                        return true;
                    }

                    var status = _original.Status;
                    var latest = await _session.LoadLatestAsync(_original.Id);
                    if (latest == null || attempt == 4)
                    {
                        ShowBanner("Others are changing this note right now, so this was not saved. Try again in a moment.", true);
                        return false;
                    }
                    both.AddRange(TakeIn(latest));
                    if (both.Count > 0) ShowConflict(both);
                    if (kind == SavedChange.Edited && both.Count > 0) return false;
                    if (kind == SavedChange.Status && latest.Status != status)
                    {
                        ShowBanner("Someone else has changed the status meanwhile. It is now: " + Display.Status(latest.Status).ToLowerInvariant() + ".", false);
                        return false;
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("Saving issue " + _original.Id + " failed", ex);
                ShowBanner("This could not be saved: " + ex.Message, true);
                return false;
            }
            finally
            {
                IsBusy = false;
            }
        }

        private void Revert()
        {
            if (_isNew) { _owner.Discarded(this); return; }
            _editing = false;
            ClearBanner();
            LoadFields();
        }

        private void OpenView()
        {
            var busy = RevitBusy.Watch(() => { if (!HasConflict) ShowBanner(Display.BusyOpening, false); });
            _host.OpenView(_original, result =>
            {
                busy.Stop();
                Target = result.Target;
                var message = Display.OpenViewMessage(_original, result);
                if (message != null) ShowBanner(message, !result.Opened);
                else if (Banner != null && !HasConflict) ClearBanner();
            });
        }

        // ------------------------------------------------------------------ others' changes

        /// <summary>The list was reloaded: follow the stored version. What the user is typing stays.</summary>
        public void OnStoredChanged(Issue latest)
        {
            if (_isNew || _isBusy) return;
            if (latest == null)
            {
                ShowBanner("Someone has deleted this note.", false);
                return;
            }
            if (Timestamp.SameSecond(latest.Modified, _original.Modified)) return;
            if (!IsDirty)
            {
                _original = latest;
                LoadFields();
                return;
            }
            var both = TakeIn(latest);
            if (both.Count > 0) ShowConflict(both);
            else ShowBanner("Someone else changed this note meanwhile. What you typed is still here.", false);
        }

        /// <summary>
        /// Takes in the version somebody else saved. Fields this user has not touched follow it, what they typed stays.
        /// Returns the fields both changed, in words.
        /// </summary>
        private List<string> TakeIn(Issue latest)
        {
            var before = _original;
            var both = new List<string>();
            string Merge(string mine, string old, string theirs, string field)
            {
                if (Norm(mine) == Norm(old)) return theirs;
                if (Norm(theirs) != Norm(old) && Norm(theirs) != Norm(mine)) both.Add(field);
                return mine;
            }

            _title = Merge(_title, before.Title, latest.Title, "the title, to “" + latest.Title + "”");
            _body = Merge(_body, before.Body, latest.Body, "the details");
            if (_priority == before.Priority) _priority = latest.Priority;
            else if (latest.Priority != before.Priority && latest.Priority != _priority) both.Add("the priority, to " + Display.Priority(latest.Priority).ToLowerInvariant());
            _assignee = Merge(_assignee, before.Assignee, latest.Assignee,
                string.IsNullOrWhiteSpace(latest.Assignee) ? "whom it is for, to nobody" : "whom it is for, to " + _people.NameOf(latest.Assignee));
            _original = latest;
            RefreshDetails();
            return both;
        }

        private void ShowConflict(List<string> both)
        {
            ShowBanner("Someone else has changed " + string.Join(" and ", both) + ". Save to keep yours, or use theirs.", true);
            HasConflict = true;
        }

        /// <summary>Drops what this user typed in the fields and shows the stored version.</summary>
        private void UseTheirs()
        {
            _editing = false;
            ClearBanner();
            LoadFields();
        }

        /// <summary>Real names became known.</summary>
        public void PeopleChanged()
        {
            foreach (var name in new[] { nameof(AssigneeText), nameof(CreatedText), nameof(ResolvedText), nameof(NextStep), nameof(AssigneeChoice), nameof(IsTypingAssignee) })
                OnPropertyChanged(name);
        }

        // ------------------------------------------------------------------ helpers

        private void LoadFields()
        {
            _title = _original.Title;
            _body = _original.Body;
            _assignee = _original.Assignee;
            _priority = _original.Priority;
            _typingAssignee = false;
            RefreshDetails();
        }

        private void RefreshDetails()
        {
            Comments.Clear();
            var now = _clock();
            foreach (var c in _original.Comments ?? new List<IssueComment>()) Comments.Add(new CommentViewModel(c, now, Comments.Count == 0, _people.YouFirst(c.Author)));
            RefreshAll();
        }

        private void FieldsChanged()
        {
            OnPropertyChanged(nameof(IsDirty));
            OnPropertyChanged(nameof(CanSave));
            OnPropertyChanged(nameof(SaveToolTip));
            OnPropertyChanged(nameof(IsEditing));
            OnPropertyChanged(nameof(IsReading));
            OnPropertyChanged(nameof(IsEditingStored));
        }

        private void ShowBanner(string message, bool isError)
        {
            Banner = message;
            BannerIsError = isError;
        }

        private void ClearBanner()
        {
            Banner = null;
            BannerIsError = false;
            HasConflict = false;
        }

        private static string Norm(string s) => string.IsNullOrWhiteSpace(s) ? "" : s.Trim();
    }
}
