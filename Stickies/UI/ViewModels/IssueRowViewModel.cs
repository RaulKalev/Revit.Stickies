using System;
using Stickies.Core.Issues;
using Stickies.Core.Models;
using Stickies.Session;
using Stickies.UI.Mvvm;

namespace Stickies.UI.ViewModels
{
    /// <summary>One row of the issue list.</summary>
    public sealed class IssueRowViewModel : ObservableObject
    {
        private TargetState _target;
        private bool _hasDraft;
        private readonly PeopleViewModel _people;

        public IssueRowViewModel(Issue issue, DateTimeOffset now, PeopleViewModel people)
        {
            _people = people;
            Issue = issue;
            Who = people.Whose(issue);
            IsForMe = IssueQuery.NeedsUser(issue, people.Me);
            When = Display.When(issue.Modified, now);
        }

        public Issue Issue { get; }

        /// <summary>Whose turn it is (see <see cref="PeopleViewModel.Whose"/>): "for you", "for Mari Mets to check", "by you".</summary>
        public string Who { get; }

        /// <summary>Waiting for this user: stands out in the list.</summary>
        public bool IsForMe { get; }

        /// <summary>When it was last changed: "2 h ago".</summary>
        public string When { get; }

        public string Id => Issue.Id;

        /// <summary>The number on the issue's marker in the views.</summary>
        public string NumberText => Issue.Number?.ToString();
        public string Title => string.IsNullOrWhiteSpace(Issue.Title) ? "(untitled)" : Issue.Title;
        public IssueStatus Status => Issue.Status;
        public string StatusText => Display.Status(Issue.Status);
        public IssuePriority Priority => Issue.Priority;
        public bool IsHighPriority => Issue.Priority == IssuePriority.High;
        public bool IsLowPriority => Issue.Priority == IssuePriority.Low;
        public bool IsDone => Issue.IsDone;

        /// <summary>Finished, and nothing left to do for this user: the row steps back.</summary>
        public bool IsFaded => IsDone && !IsForMe;

        public int CommentCount => Issue.Comments?.Count ?? 0;
        public bool HasComments => CommentCount > 0;

        /// <summary>Text was typed into this issue and not saved; opening it brings the text back.</summary>
        public bool HasDraft { get => _hasDraft; set => Set(ref _hasDraft, value); }

        /// <summary>The model this issue was added in, when that is not the open one.</summary>
        public string OtherModelName => !Issue.IsOtherModel ? null : string.IsNullOrWhiteSpace(Issue.Model?.Name) ? "Other model" : Issue.Model.Name;

        public string ToolTip =>
            Title + Environment.NewLine + StatusText + " · " + Display.Priority(Issue.Priority) + " priority" + Environment.NewLine +
            "Added by " + _people.You(Issue.Author) + ", " + Display.Exact(Issue.Created) + Environment.NewLine +
            (string.IsNullOrWhiteSpace(Issue.Assignee) ? "" : "Assigned to " + _people.You(Issue.Assignee) + Environment.NewLine) +
            "Last changed " + Display.Exact(Issue.Modified) + Environment.NewLine +
            (Issue.IsArchived ? "Archived (done and unchanged for over a week)" + Environment.NewLine : "") +
            (Issue.IsOtherModel ? Display.OtherModel(Issue) + Environment.NewLine : "") +
            (Issue.View != null ? "In " + Issue.View.Name + Environment.NewLine : "") +
            "Double-click to go to its view";

        public TargetState Target
        {
            get => _target;
            set { if (Set(ref _target, value)) OnPropertiesChanged(); }
        }

        public bool HasTargetProblem => _target != TargetState.Ok && !Issue.IsOtherModel;

        public string TargetText =>
            _target.HasFlag(TargetState.ViewMissing) ? "View not found" :
            _target.HasFlag(TargetState.ElementMissing) ? "Element not found" : null;

        private void OnPropertiesChanged()
        {
            OnPropertyChanged(nameof(HasTargetProblem));
            OnPropertyChanged(nameof(TargetText));
        }
    }
}
