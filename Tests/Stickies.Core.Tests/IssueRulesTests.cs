using System;
using System.Collections.Generic;
using System.Linq;
using Stickies.Core.Issues;
using Stickies.Core.Models;
using Xunit;

namespace Stickies.Core.Tests
{
    public class IssueRulesTests
    {
        private static readonly DateTimeOffset T0 = new DateTimeOffset(2026, 10, 14, 9, 0, 0, TimeSpan.FromHours(3));

        private static Issue Make(string title, IssueStatus status = IssueStatus.Open, IssuePriority priority = IssuePriority.Normal,
            string author = "raul", string assignee = null, int minutes = 0)
        {
            var issue = IssueWorkflow.Create(author, T0.AddMinutes(minutes), null, new IssueView { Name = "EN_2_korrus" });
            issue.Title = title;
            issue.Status = status;
            issue.Priority = priority;
            issue.Assignee = assignee;
            return issue;
        }

        private static List<Issue> Sample() => new List<Issue>
        {
            Make("Camera too close to door", IssueStatus.Open, IssuePriority.High, "raul", "joonas", 1),
            Make("Missing card reader", IssueStatus.InProgress, IssuePriority.Normal, "raul", null, 2),
            Make("Wrong cable tray height", IssueStatus.Resolved, IssuePriority.Low, "joonas", "raul", 3),
            Make("Duplicate smoke detector", IssueStatus.Closed, IssuePriority.High, "mari", "joonas", 4)
        };

        [Fact]
        public void Empty_filter_returns_everything_newest_change_first()
        {
            var result = IssueQuery.Apply(Sample(), new IssueFilter(), new IssueSort());
            Assert.Equal(new[] { "Duplicate smoke detector", "Wrong cable tray height", "Missing card reader", "Camera too close to door" },
                result.Select(i => i.Title));
        }

        [Fact]
        public void Filters_combine()
        {
            var filter = new IssueFilter { Statuses = { IssueStatus.Open, IssueStatus.Closed }, Priorities = { IssuePriority.High } };
            Assert.Equal(2, IssueQuery.Apply(Sample(), filter, null).Count);

            filter.Assignee = "JOONAS";
            Assert.Equal(2, IssueQuery.Apply(Sample(), filter, null).Count);

            filter.Author = "mari";
            Assert.Equal("Duplicate smoke detector", Assert.Single(IssueQuery.Apply(Sample(), filter, null)).Title);
        }

        [Fact]
        public void Text_search_covers_title_body_comments_view_and_people()
        {
            var issues = Sample();
            issues[1].Body = "Reader at the staff entrance";
            IssueWorkflow.AddComment(issues[2], "raul", "Tray moved to +2850", T0);

            Assert.Equal("Missing card reader", Assert.Single(IssueQuery.Apply(issues, new IssueFilter { Text = "staff ENTRANCE" }, null)).Title);
            Assert.Equal("Wrong cable tray height", Assert.Single(IssueQuery.Apply(issues, new IssueFilter { Text = "2850" }, null)).Title);
            Assert.Equal(4, IssueQuery.Apply(issues, new IssueFilter { Text = "korrus" }, null).Count);
            Assert.Single(IssueQuery.Apply(issues, new IssueFilter { Text = "mari" }, null));
        }

        [Theory]
        [InlineData(IssueQuery.SortPriority, true, "Duplicate smoke detector")] // tie on High: most recently changed first
        [InlineData(IssueQuery.SortPriority, false, "Wrong cable tray height")]
        [InlineData(IssueQuery.SortTitle, false, "Camera too close to door")]
        [InlineData(IssueQuery.SortStatus, true, "Duplicate smoke detector")]
        [InlineData(IssueQuery.SortCreated, false, "Camera too close to door")]
        [InlineData(IssueQuery.SortAssignee, false, "Duplicate smoke detector")] // tie on joonas
        public void Sorts_by_column(string column, bool descending, string first)
        {
            var result = IssueQuery.Apply(Sample(), null, new IssueSort { Column = column, Descending = descending });
            Assert.Equal(first, result[0].Title);
        }

        [Fact]
        public void Unassigned_sorts_last_by_assignee_in_both_directions()
        {
            Assert.Equal("Missing card reader", IssueQuery.Apply(Sample(), null, new IssueSort { Column = "assignee", Descending = false }).Last().Title);
            Assert.Equal("Missing card reader", IssueQuery.Apply(Sample(), null, new IssueSort { Column = "assignee", Descending = true }).Last().Title);
        }

        [Fact]
        public void Resolving_records_who_and_when_and_reopening_clears_it()
        {
            var issue = Make("x", author: "raul");
            IssueWorkflow.SetStatus(issue, IssueStatus.Resolved, "joonas", T0.AddHours(1));
            Assert.Equal("joonas", issue.ResolvedBy);
            Assert.Equal(T0.AddHours(1), issue.ResolvedAt);
            Assert.Equal(T0.AddHours(1), issue.Modified);

            IssueWorkflow.SetStatus(issue, IssueStatus.Open, "joonas", T0.AddHours(2));
            Assert.Null(issue.ResolvedBy);
            Assert.Null(issue.ResolvedAt);
        }

        [Fact]
        public void Only_the_author_can_close()
        {
            var issue = Make("x", IssueStatus.Resolved, author: "raul");
            Assert.DoesNotContain(IssueStatus.Closed, IssueWorkflow.NextStatuses(issue, "joonas"));
            Assert.Throws<InvalidOperationException>(() => IssueWorkflow.SetStatus(issue, IssueStatus.Closed, "joonas", T0));

            Assert.Contains(IssueStatus.Closed, IssueWorkflow.NextStatuses(issue, "RAUL"));
            IssueWorkflow.SetStatus(issue, IssueStatus.Closed, "raul", T0);
            Assert.Equal(IssueStatus.Closed, issue.Status);
        }

        [Fact]
        public void The_author_closes_at_once_where_others_resolve()
        {
            foreach (var status in new[] { IssueStatus.Open, IssueStatus.InProgress })
            {
                var issue = Make("x", status, author: "raul");
                Assert.Contains(IssueStatus.Closed, IssueWorkflow.NextStatuses(issue, "raul"));
                Assert.DoesNotContain(IssueStatus.Resolved, IssueWorkflow.NextStatuses(issue, "raul"));
                Assert.Contains(IssueStatus.Resolved, IssueWorkflow.NextStatuses(issue, "joonas"));
                Assert.DoesNotContain(IssueStatus.Closed, IssueWorkflow.NextStatuses(issue, "joonas"));
            }
        }

        [Theory]
        [InlineData(IssueStatus.InProgress)]
        [InlineData(IssueStatus.Resolved)]
        public void Whoever_takes_up_an_unassigned_issue_has_it(IssueStatus status)
        {
            var issue = Make("x", author: "raul");
            IssueWorkflow.SetStatus(issue, status, "joonas", T0);
            Assert.Equal("joonas", issue.Assignee);

            issue = Make("x", author: "raul", assignee: "mari");
            IssueWorkflow.SetStatus(issue, status, "joonas", T0);
            Assert.Equal("mari", issue.Assignee);
        }

        [Fact]
        public void Closing_leaves_an_unassigned_issue_unassigned()
        {
            var issue = Make("x", author: "raul");
            IssueWorkflow.SetStatus(issue, IssueStatus.Closed, "raul", T0);
            Assert.Null(issue.Assignee);
        }

        [Fact]
        public void An_issue_needs_who_is_to_fix_it_and_then_its_author()
        {
            var issue = Make("x", author: "raul", assignee: "joonas");
            Assert.True(IssueQuery.NeedsUser(issue, "Joonas"));
            Assert.False(IssueQuery.NeedsUser(issue, "raul"));

            IssueWorkflow.SetStatus(issue, IssueStatus.Resolved, "joonas", T0);
            Assert.False(IssueQuery.NeedsUser(issue, "joonas"));
            Assert.True(IssueQuery.NeedsUser(issue, "raul"));
            issue.IsArchived = true; // resolved and untouched for a week
            Assert.False(IssueQuery.NeedsUser(issue, "raul"));
            issue.IsArchived = false;

            IssueWorkflow.SetStatus(issue, IssueStatus.Closed, "raul", T0);
            Assert.False(IssueQuery.NeedsUser(issue, "raul"));
            Assert.False(IssueQuery.NeedsUser(issue, "joonas"));
        }

        [Fact]
        public void Nobody_is_asked_to_check_their_own_fix()
        {
            var issue = Make("x", author: "raul");
            IssueWorkflow.SetStatus(issue, IssueStatus.Resolved, "raul", T0);
            Assert.False(IssueQuery.NeedsUser(issue, "raul"));
        }

        [Fact]
        public void Only_a_note_nobody_else_has_worked_on_can_be_deleted()
        {
            Assert.True(IssueWorkflow.CanDelete(Make("x", author: "raul", assignee: "joonas"), "RAUL"));
            Assert.False(IssueWorkflow.CanDelete(Make("x", author: "raul"), "joonas"));

            var issue = Make("x", author: "raul");
            IssueWorkflow.AddComment(issue, "raul", "Never mind", T0);
            Assert.True(IssueWorkflow.CanDelete(issue, "raul"));
            IssueWorkflow.AddComment(issue, "joonas", "On it", T0);
            Assert.False(IssueWorkflow.CanDelete(issue, "raul"));

            issue = Make("x", author: "raul");
            IssueWorkflow.SetStatus(issue, IssueStatus.InProgress, "joonas", T0);
            Assert.False(IssueWorkflow.CanDelete(issue, "raul"));
            IssueWorkflow.SetStatus(issue, IssueStatus.Resolved, "joonas", T0);
            Assert.False(IssueWorkflow.CanDelete(issue, "raul"));

            issue = Make("x", author: "raul");
            issue.IsArchived = true;
            Assert.False(IssueWorkflow.CanDelete(issue, "raul"));
        }

        [Fact]
        public void Scopes_show_what_their_buttons_say()
        {
            string[] In(string scope) => Sample().Where(i => NoteScope.Includes(scope, i, "joonas")).Select(i => i.Title).ToArray();
            Assert.Equal(new[] { "Camera too close to door", "Wrong cable tray height" }, In(NoteScope.ForYou)); // to fix, and to check
            Assert.Equal(new[] { "Camera too close to door", "Missing card reader" }, In(NoteScope.Active));
            Assert.Equal(new[] { "Wrong cable tray height", "Duplicate smoke detector" }, In(NoteScope.Done));
            Assert.Equal(4, In(NoteScope.All).Length);
        }

        [Fact]
        public void The_list_starts_with_active_notes_also_after_an_update()
        {
            LocalSettings Old(params IssueStatus[] statuses)
            {
                var settings = new LocalSettings();
                settings.Filter.Statuses.AddRange(statuses);
                return settings;
            }
            Assert.Equal(NoteScope.Active, NoteScope.Of(null));
            Assert.Equal(NoteScope.Active, NoteScope.Of(Old()));
            Assert.Equal(NoteScope.Active, NoteScope.Of(Old(IssueStatus.Open, IssueStatus.InProgress)));
            Assert.Equal(NoteScope.Done, NoteScope.Of(Old(IssueStatus.Resolved)));
            Assert.Equal(NoteScope.Done, NoteScope.Of(Old(IssueStatus.Closed)));
            Assert.Equal(NoteScope.All, NoteScope.Of(new LocalSettings { Scope = "all" }));
            Assert.Equal(NoteScope.Active, NoteScope.Of(new LocalSettings { Scope = "something newer" }));
        }

        [Fact]
        public void Search_and_sort_go_by_the_names_on_the_screen()
        {
            string NameOf(string user) => user == "joonas" ? "Zacharias Tamm" : user;
            var issues = Sample();
            Assert.Equal(3, IssueQuery.Apply(issues, new IssueFilter { Text = "tamm" }, null, NameOf).Count);
            Assert.Equal(3, IssueQuery.Apply(issues, new IssueFilter { Text = "joonas" }, null, NameOf).Count);
            Assert.Equal("Wrong cable tray height", IssueQuery.Apply(issues, null, new IssueSort { Column = "assignee", Descending = false }, NameOf)[0].Title);
        }

        [Fact]
        public void Closing_an_unresolved_issue_records_who_closed_it()
        {
            var issue = Make("x", IssueStatus.Open, author: "raul");
            IssueWorkflow.SetStatus(issue, IssueStatus.Closed, "raul", T0);
            Assert.Equal("raul", issue.ResolvedBy);
        }

        [Fact]
        public void Edit_trims_and_clears_empty_fields_and_requires_a_title()
        {
            var issue = Make("x");
            IssueWorkflow.Edit(issue, "  Camera  ", "  ", IssuePriority.High, " ", T0.AddDays(1));
            Assert.Equal("Camera", issue.Title);
            Assert.Null(issue.Body);
            Assert.Null(issue.Assignee);
            Assert.Equal(IssuePriority.High, issue.Priority);
            Assert.Equal(T0.AddDays(1), issue.Modified);
            Assert.Throws<ArgumentException>(() => IssueWorkflow.Edit(issue, " ", null, IssuePriority.Low, null, T0));
        }

        [Theory]
        [InlineData("Title", "Details", "Title", "Details")]
        [InlineData(" ", "Only details", "Only details", null)]
        [InlineData(null, "First line\r\nand more", "First line", "and more")]
        [InlineData(null, null, null, null)]
        public void The_first_line_of_the_details_stands_in_for_a_title(string title, string body, string savedTitle, string savedBody)
        {
            IssueWorkflow.SplitTitle(ref title, ref body);
            Assert.Equal(savedTitle, title);
            Assert.Equal(savedBody, body);
        }

        [Fact]
        public void A_long_first_line_is_cut_at_a_word_and_stays_in_the_details()
        {
            string title = null, body = string.Join(" ", Enumerable.Repeat("detector", 20));
            var text = body;
            IssueWorkflow.SplitTitle(ref title, ref body);
            Assert.Equal(text, body);
            Assert.EndsWith("detector…", title);
            Assert.True(title.Length <= 81);
        }

        [Fact]
        public void Comments_append_and_stamp_modified()
        {
            var issue = Make("x");
            IssueWorkflow.AddComment(issue, "joonas", " Fixed ", T0.AddHours(3));
            Assert.Equal("Fixed", Assert.Single(issue.Comments).Text);
            Assert.Equal(T0.AddHours(3), issue.Modified);
            Assert.Throws<ArgumentException>(() => IssueWorkflow.AddComment(issue, "joonas", "  ", T0));
        }

        [Fact]
        public void Workflow_stamps_whole_seconds_like_the_file()
        {
            var at = T0.AddMilliseconds(789);
            var issue = IssueWorkflow.Create("raul", at, null, null);
            Assert.Equal(T0, issue.Created);
            IssueWorkflow.SetStatus(issue, IssueStatus.Resolved, "raul", at);
            Assert.Equal(T0, issue.ResolvedAt);
            Assert.Equal(T0, IssueWorkflow.AddComment(issue, "raul", "x", at).At);
            IssueWorkflow.Edit(issue, "t", null, IssuePriority.Low, null, at);
            Assert.Equal(T0, issue.Modified);
        }

        [Fact]
        public void Clone_is_deep()
        {
            var issue = Make("x");
            IssueWorkflow.AddComment(issue, "a", "b", T0);
            var copy = IssueWorkflow.Clone(issue);
            copy.Comments[0].Text = "changed";
            copy.View.Name = "other";
            Assert.Equal("b", issue.Comments[0].Text);
            Assert.Equal("EN_2_korrus", issue.View.Name);
        }
    }
}
