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
        public StatusActionViewModel(string text, IssueStatus status, ICommand command)
        {
            Text = text;
            Status = status;
            Command = command;
        }

        public string Text { get; }
        public IssueStatus Status { get; }
        public ICommand Command { get; }

        /// <summary>The step the issue is waiting for (Resolve, and Close for its author): the filled button.</summary>
        public bool IsPrimary => Status == IssueStatus.Resolved || Status == IssueStatus.Closed;

        public PackIconKind Icon =>
            Status == IssueStatus.Resolved ? PackIconKind.Check :
            Status == IssueStatus.Closed ? PackIconKind.CheckAll :
            Status == IssueStatus.InProgress ? PackIconKind.ProgressClock : PackIconKind.Restore;
    }

    public sealed class CommentViewModel
    {
        public CommentViewModel(IssueComment comment, DateTimeOffset now, bool isFirst)
        {
            IsFirst = isFirst;
            Author = comment.Author;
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

    /// <summary>
    /// The selected (or new) issue. It opens for reading, with its status actions and comments; the fields appear when the
    /// user edits it. Every change is applied to a fresh copy of the stored issue and saved with an overwrite guard, so a
    /// colleague's edit is never lost.
    /// </summary>
    public sealed class IssueEditorViewModel : ObservableObject
    {
        private readonly MarkupSession _session;
        private readonly IRevitHost _host;
        private readonly string _me;
        private readonly Func<DateTimeOffset> _clock;
        private readonly Action<IssueEditorViewModel, bool> _saved;
        private readonly Action<IssueEditorViewModel> _discarded;

        private Issue _original;
        private bool _isNew, _editing;
        private string _title, _body, _assignee, _newComment;
        private IssuePriority _priority;
        private bool _isBusy;
        private string _banner;
        private bool _bannerIsError, _hasConflict;
        private TargetState _target;

        /// <param name="saved">After every change that reached the file; true when that added the issue.</param>
        /// <param name="discarded">The user threw a new issue away.</param>
        public IssueEditorViewModel(Issue issue, bool isNew, MarkupSession session, IRevitHost host, string me,
            Func<DateTimeOffset> clock, Action<IssueEditorViewModel, bool> saved, Action<IssueEditorViewModel> discarded)
        {
            _session = session;
            _host = host;
            _me = me;
            _clock = clock;
            _saved = saved;
            _discarded = discarded;
            _original = issue;
            _isNew = isNew;

            SaveCommand = new RelayCommand(() => _ = SaveAsync(), () => CanSave);
            EditCommand = new RelayCommand(Edit, () => !IsEditing && !_isBusy);
            RevertCommand = new RelayCommand(Revert, () => IsEditing && !_isBusy);
            AddCommentCommand = new RelayCommand(() => _ = AddCommentAsync(), () => !_isNew && !_isBusy && !string.IsNullOrWhiteSpace(_newComment));
            OpenViewCommand = new RelayCommand(OpenView, () => _original.View != null && !_isBusy);
            ReloadCommand = new RelayCommand(() => _ = ReloadAsync(), () => !_isNew && !_isBusy);
            SetStatusCommand = new RelayCommand(p => _ = SetStatusAsync((IssueStatus)p), p => p is IssueStatus && !_isNew && !_isBusy);
            LoadFields();
        }

        public ICommand SaveCommand { get; }
        public ICommand EditCommand { get; }
        public ICommand RevertCommand { get; }
        public ICommand AddCommentCommand { get; }
        public ICommand OpenViewCommand { get; }
        public ICommand ReloadCommand { get; }
        public ICommand SetStatusCommand { get; }

        public Issue Original => _original;
        public string Id => _original.Id;
        public bool IsNew => _isNew;

        /// <summary>The number on the issue's marker in the views.</summary>
        public string NumberText => _original.Number?.ToString();

        public string Heading => _isNew ? "New issue" : Display.Status(_original.Status);
        public IssueStatus Status => _original.Status;

        // ------------------------------------------------------------------ fields

        public string Title { get => _title; set { if (Set(ref _title, value)) FieldsChanged(); } }
        public string Body { get => _body; set { if (Set(ref _body, value)) FieldsChanged(); } }
        public string Assignee { get => _assignee; set { if (Set(ref _assignee, value)) FieldsChanged(); } }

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

        public bool CanSave => !_isBusy && IsDirty && !string.IsNullOrWhiteSpace(_title);
        public string SaveText => _isNew ? "Add issue" : "Save";

        /// <summary>The fields show instead of the text: a new issue, one the user edits, or one with unsaved changes.</summary>
        public bool IsEditing => _editing || IsDirty;
        public bool IsReading => !IsEditing;
        public bool IsEditingStored => IsEditing && !_isNew;

        private void Edit()
        {
            _editing = true;
            FieldsChanged();
            CommandManager.InvalidateRequerySuggested();
        }

        public void AssignTo(string person) => Assignee = person;

        // ------------------------------------------------------------------ read-only details

        public string TitleText => string.IsNullOrWhiteSpace(_original.Title) ? "(untitled)" : _original.Title;
        public string BodyText => string.IsNullOrWhiteSpace(_original.Body) ? null : _original.Body.Trim();
        public string AssigneeText => string.IsNullOrWhiteSpace(_original.Assignee) ? "Nobody yet" : Display.You(_original.Assignee, _me);
        public bool IsUnassigned => string.IsNullOrWhiteSpace(_original.Assignee);
        public bool IsHighPriority => _original.Priority == IssuePriority.High;
        public bool IsLowPriority => _original.Priority == IssuePriority.Low;

        public string CreatedText => "By " + Display.You(_original.Author, _me) + " · " + Display.When(_original.Created, _clock());
        public string CreatedExact => Display.Exact(_original.Created);
        public string ResolvedText => _original.ResolvedAt.HasValue
            ? Display.You(_original.ResolvedBy, _me) + " · " + Display.When(_original.ResolvedAt.Value, _clock())
            : null;
        public string ResolvedExact => _original.ResolvedAt.HasValue ? Display.Exact(_original.ResolvedAt.Value) : null;

        public string ArchivedText => _original.IsArchived
            ? "Archived: done and unchanged for over a week. Reopening it or adding a comment brings it back to the active list."
            : null;

        public string ViewText => _original.View?.Name;
        public string ViewTypeText => _original.View == null ? null : Display.ViewType(_original.View.Type);
        public string ElementText => _original.Location?.ElementCategory;

        /// <summary>The model an issue of another model in the folder was added in.</summary>
        public string OtherModelText => !_original.IsOtherModel ? null : string.IsNullOrWhiteSpace(_original.Model?.Name) ? "Another model" : _original.Model.Name;

        public IReadOnlyList<StatusActionViewModel> StatusActions =>
            _isNew ? new List<StatusActionViewModel>() :
            IssueWorkflow.NextStatuses(_original, _me)
                .Select(s => new StatusActionViewModel(Display.StatusAction(_original.Status, s), s, SetStatusCommand))
                .OrderBy(a => a.IsPrimary ? 0 : 1)
                .ToList();

        public string CloseHint => !_isNew && _original.Status == IssueStatus.Resolved && !IssueWorkflow.CanClose(_original, _me)
            ? _original.Author + " closes this issue once the fix is checked."
            : null;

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
            _target.HasFlag(TargetState.ViewMissing) ? "The saved view no longer exists." :
            _target.HasFlag(TargetState.ElementMissing) ? "The element this issue is about no longer exists." : null;

        public bool IsBusy
        {
            get => _isBusy;
            private set { if (Set(ref _isBusy, value)) CommandManager.InvalidateRequerySuggested(); } // the buttons follow at once, not at the next mouse move
        }

        /// <summary>Message above the form (conflict, error or notice).</summary>
        public string Banner { get => _banner; private set => Set(ref _banner, value); }
        public bool BannerIsError { get => _bannerIsError; private set => Set(ref _bannerIsError, value); }
        public bool HasConflict { get => _hasConflict; private set => Set(ref _hasConflict, value); }

        // ------------------------------------------------------------------ actions

        private async Task SaveAsync()
        {
            var wasNew = _isNew;
            // An unfinished issue may have waited a while: someone else can have used its number by now.
            if (wasNew && _session.AllIssues.Any(i => i.Number == _original.Number)) _original.Number = IssueNumbers.Next(_session.AllIssues);
            if (!await CommitAsync(i => IssueWorkflow.Edit(i, _title, _body, _priority, _assignee, _clock()))) return;
            _editing = false;
            FieldsChanged();
            _saved?.Invoke(this, wasNew);
        }

        private async Task SetStatusAsync(IssueStatus status)
        {
            if (await CommitAsync(i => IssueWorkflow.SetStatus(i, status, _me, _clock()))) _saved?.Invoke(this, false);
        }

        private async Task AddCommentAsync()
        {
            var text = _newComment;
            if (!await CommitAsync(i => IssueWorkflow.AddComment(i, _me, text, _clock()))) return;
            if (_newComment == text) NewComment = null;
            _saved?.Invoke(this, false);
        }

        /// <summary>Applies one change to a copy of the stored issue and saves it. Returns true when saved.</summary>
        private async Task<bool> CommitAsync(Action<Issue> change)
        {
            var working = IssueWorkflow.Clone(_original);
            try { change(working); }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException)
            {
                ShowBanner(ex.Message, true);
                return false;
            }

            IsBusy = true;
            try
            {
                var outcome = await _session.SaveAsync(working, _isNew ? (DateTimeOffset?)null : _original.Modified);
                if (outcome == SaveOutcome.Conflict)
                {
                    ShowBanner("Someone else changed this issue after you opened it, so this change was not saved. Reload to see their version.", true);
                    HasConflict = true;
                    return false;
                }

                _original = working;
                _isNew = false;
                ClearBanner();
                if (IsDirty) RefreshDetails(); // field edits that were not part of this save stay in the form
                else LoadFields();
                return true;
            }
            catch (Exception ex)
            {
                AppLog.Error("Saving issue " + working.Id + " failed", ex);
                ShowBanner("Could not save: " + ex.Message, true);
                return false;
            }
            finally
            {
                IsBusy = false;
            }
        }

        private void Revert()
        {
            if (_isNew) { _discarded?.Invoke(this); return; }
            _editing = false;
            LoadFields();
        }

        private async Task ReloadAsync()
        {
            IsBusy = true;
            try
            {
                var latest = await _session.LoadLatestAsync(_original.Id);
                if (latest == null) { ShowBanner("This issue is no longer in the active folder.", true); return; }
                _original = latest;
                _editing = false;
                ClearBanner();
                LoadFields();
            }
            finally
            {
                IsBusy = false;
            }
        }

        private void OpenView()
        {
            _host.OpenView(_original, result =>
            {
                Target = result.Target;
                var message = Display.OpenViewMessage(_original, result);
                if (message != null) ShowBanner(message, !result.Opened);
                else if (Banner != null && !HasConflict) ClearBanner();
            });
        }

        /// <summary>The list was reloaded: follow the stored version unless the user is editing.</summary>
        public void OnStoredChanged(Issue latest)
        {
            if (_isNew || _isBusy) return;
            if (latest == null)
            {
                ShowBanner("This issue is no longer in the active folder.", false);
                return;
            }
            if (Timestamp.SameSecond(latest.Modified, _original.Modified)) return;
            if (IsDirty)
            {
                ShowBanner("Someone else changed this issue while you were editing. Reload to see their version.", false);
                HasConflict = true;
                return;
            }
            _original = latest;
            LoadFields();
        }

        // ------------------------------------------------------------------ helpers

        private void LoadFields()
        {
            _title = _original.Title;
            _body = _original.Body;
            _assignee = _original.Assignee;
            _priority = _original.Priority;
            RefreshDetails();
        }

        private void RefreshDetails()
        {
            Comments.Clear();
            var now = _clock();
            foreach (var c in _original.Comments ?? new List<IssueComment>()) Comments.Add(new CommentViewModel(c, now, Comments.Count == 0));
            RefreshAll();
        }

        private void FieldsChanged()
        {
            OnPropertyChanged(nameof(IsDirty));
            OnPropertyChanged(nameof(CanSave));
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
