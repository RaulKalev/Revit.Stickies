using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Stickies.Core.Issues;
using Stickies.Core.Models;
using Stickies.Core.Store;
using Stickies.UI.Mvvm;

namespace Stickies.UI.ViewModels
{
    /// <summary>A labelled choice for combo boxes.</summary>
    public sealed class Choice : ObservableObject
    {
        private string _text;

        public Choice(string value, string text)
        {
            Value = value;
            _text = text;
        }

        public string Value { get; }
        public string Text { get => _text; set => Set(ref _text, value); }
        public override string ToString() => Text;
    }

    /// <summary>
    /// The project's people as the pane shows them: "you", a real name, or the user name when that is all there is. Holds
    /// the choices for whom a note is for and for the people filters.
    /// </summary>
    public sealed class PeopleViewModel
    {
        public const string Anyone = "", Nobody = "";

        /// <summary>The choice that lets the user type a name nobody has used here yet.</summary>
        public const string SomeoneElse = "?";

        private PeopleBook _book = PeopleBook.Empty;

        public PeopleViewModel(string me)
        {
            Me = me;
        }

        public string Me { get; }

        /// <summary>
        /// The choices only grow until another project is opened, and a name found later changes the choice's text. Replacing
        /// them would make the bound combo boxes write "nothing selected" back, and silently clear the filter or the assignee.
        /// </summary>
        public ObservableCollection<Choice> FilterChoices { get; } = new ObservableCollection<Choice> { new Choice(Anyone, "Anyone") };

        /// <summary>Nobody yet, this user, everybody else by name, someone else.</summary>
        public ObservableCollection<Choice> AssigneeChoices { get; } =
            new ObservableCollection<Choice> { new Choice(Nobody, "Nobody yet"), new Choice(SomeoneElse, "Someone else…") };

        public bool IsMe(string user) => IssueQuery.SameUser(user, Me);

        public string NameOf(string user) => _book.NameOf(user);

        /// <summary>The user a typed name stands for.</summary>
        public string UserOf(string typed) => _book.UserOf(typed);

        /// <summary>"you", or the person's name.</summary>
        public string You(string user) => IsMe(user) ? "you" : NameOf(user);

        /// <summary>The same at the start of a sentence.</summary>
        public string YouFirst(string user) => IsMe(user) ? "You" : NameOf(user);

        /// <summary>The value of the choice for a user (the letter case may differ), or null when there is none yet.</summary>
        public string ChoiceFor(string user) => AssigneeChoices.FirstOrDefault(c => IssueQuery.SameUser(c.Value, user))?.Value;

        /// <summary>
        /// Whose the note is, for its row: "for you", "for Joonas Tamm", "for Mari Mets to check", or "by Mari Mets" when
        /// nobody has to do anything about it.
        /// </summary>
        public string Whose(Issue issue) =>
            IssueQuery.WaitsForCheck(issue) ? "for " + You(issue.Author) + " to check" :
            issue.IsDone || string.IsNullOrWhiteSpace(issue.Assignee) ? "by " + You(issue.Author) :
            "for " + You(issue.Assignee);

        /// <summary>Another project: the choices start again.</summary>
        public void Reset()
        {
            _book = PeopleBook.Empty;
            while (FilterChoices.Count > 1) FilterChoices.RemoveAt(FilterChoices.Count - 1);
            while (AssigneeChoices.Count > 2) AssigneeChoices.RemoveAt(AssigneeChoices.Count - 2);
        }

        /// <summary>Takes in everybody the project's files and notes name.</summary>
        public void Update(PeopleBook book, IEnumerable<Issue> issues)
        {
            _book = book;
            Add(Me);
            foreach (var user in book.Users) Add(user);
            foreach (var issue in issues)
            {
                Add(issue.Author);
                Add(issue.Assignee);
                if (issue.Comments != null) foreach (var comment in issue.Comments) Add(comment.Author);
            }
            foreach (var choice in FilterChoices.Skip(1)) choice.Text = Label(choice.Value);
            foreach (var choice in AssigneeChoices.Skip(1).Take(AssigneeChoices.Count - 2)) choice.Text = Label(choice.Value);
        }

        /// <summary>Makes sure there is a choice for this user, also when no note names them any more (a saved filter does).</summary>
        public void Add(string user)
        {
            if (string.IsNullOrWhiteSpace(user) || FilterChoices.Any(c => IssueQuery.SameUser(c.Value, user))) return;
            user = user.Trim();
            Insert(FilterChoices, user, FilterChoices.Count);
            Insert(AssigneeChoices, user, AssigneeChoices.Count - 1);
        }

        private string Label(string user) => IsMe(user) ? "Me (" + NameOf(user) + ")" : NameOf(user);

        /// <summary>This user first, then by name.</summary>
        private void Insert(ObservableCollection<Choice> choices, string user, int end)
        {
            var index = 1;
            if (!IsMe(user))
                while (index < end && (IsMe(choices[index].Value) || string.Compare(choices[index].Text, NameOf(user), StringComparison.CurrentCultureIgnoreCase) < 0)) index++;
            choices.Insert(index, new Choice(user, Label(user)));
        }
    }
}
