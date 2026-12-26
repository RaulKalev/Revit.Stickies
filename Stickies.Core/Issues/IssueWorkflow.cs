using System;
using System.Collections.Generic;
using Stickies.Core.Models;

namespace Stickies.Core.Issues
{
    /// <summary>
    /// The rules for creating and changing issues. Every change stamps <see cref="Issue.Modified"/>.
    /// Status rule: anyone may start, resolve or reopen an issue; only its author may close it. Whoever starts or resolves an
    /// issue nobody has, has it from then on (so that they hear of it when it is reopened).
    /// </summary>
    public static class IssueWorkflow
    {
        /// <summary>Who may close an issue. The one place to change if closing should be open to everyone.</summary>
        public static bool CanClose(Issue issue, string user) => IssueQuery.SameUser(issue.Author, user);

        /// <summary>
        /// Who may delete an issue: its author, to take back a mistake. Once somebody else has written in it or worked on it,
        /// it is closed instead, so that their part is not lost.
        /// </summary>
        public static bool CanDelete(Issue issue, string user) =>
            IssueQuery.SameUser(issue.Author, user) && !issue.IsArchived &&
            (issue.ResolvedBy == null || IssueQuery.SameUser(issue.ResolvedBy, user)) &&
            (issue.Status != IssueStatus.InProgress || IssueQuery.SameUser(issue.Assignee, user)) &&
            (issue.Comments == null || issue.Comments.TrueForAll(c => IssueQuery.SameUser(c.Author, user)));

        public static Issue Create(string author, DateTimeOffset now, IssueLocation location, IssueView view)
        {
            now = Timestamp.ToSecond(now);
            return new Issue
            {
                Id = IssueId.New(now),
                Author = author,
                Created = now,
                Modified = now,
                Status = IssueStatus.Open,
                Priority = IssuePriority.Normal,
                Location = location,
                View = view
            };
        }

        /// <summary>
        /// The status changes offered for an issue to this user, in display order. The author closes their own issue at once:
        /// resolving asks the author to check, and that would be themselves.
        /// </summary>
        public static IReadOnlyList<IssueStatus> NextStatuses(Issue issue, string user)
        {
            var next = new List<IssueStatus>();
            var done = CanClose(issue, user) ? IssueStatus.Closed : IssueStatus.Resolved;
            switch (issue.Status)
            {
                case IssueStatus.Open:
                    next.Add(IssueStatus.InProgress);
                    next.Add(done);
                    break;
                case IssueStatus.InProgress:
                    next.Add(done);
                    break;
                case IssueStatus.Resolved:
                    if (CanClose(issue, user)) next.Add(IssueStatus.Closed);
                    next.Add(IssueStatus.Open);
                    break;
                case IssueStatus.Closed:
                    next.Add(IssueStatus.Open);
                    break;
            }
            return next;
        }

        public static bool CanSetStatus(Issue issue, IssueStatus status, string user) =>
            status != issue.Status && (status != IssueStatus.Closed || CanClose(issue, user));

        /// <summary>Changes the status. Resolving or closing records who and when; reopening clears it.</summary>
        public static void SetStatus(Issue issue, IssueStatus status, string user, DateTimeOffset now)
        {
            now = Timestamp.ToSecond(now);
            if (!CanSetStatus(issue, status, user))
                throw new InvalidOperationException(status == IssueStatus.Closed
                    ? "Only the person who added this note can close it."
                    : "The note is already " + (status == IssueStatus.InProgress ? "in progress" : status.ToString().ToLowerInvariant()) + ".");

            if (status == IssueStatus.Resolved || (status == IssueStatus.Closed && issue.ResolvedAt == null))
            {
                issue.ResolvedBy = user;
                issue.ResolvedAt = now;
            }
            else if (status == IssueStatus.Open || status == IssueStatus.InProgress)
            {
                issue.ResolvedBy = null;
                issue.ResolvedAt = null;
            }
            if ((status == IssueStatus.InProgress || status == IssueStatus.Resolved) && string.IsNullOrWhiteSpace(issue.Assignee))
                issue.Assignee = user;
            issue.Status = status;
            issue.Modified = now;
        }

        /// <summary>
        /// The title and details to save. Somebody who wrote only details still gets a note: their first line is its title.
        /// </summary>
        public static void SplitTitle(ref string title, ref string body)
        {
            const int longest = 80;
            if (!string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(body)) return;
            var text = body.Trim();
            var end = text.IndexOfAny(new[] { '\r', '\n' });
            title = (end < 0 ? text : text.Substring(0, end)).Trim();
            if (title.Length <= longest)
            {
                body = end < 0 ? null : text.Substring(end).Trim();
                return;
            }
            var space = title.LastIndexOf(' ', longest);
            title = title.Substring(0, space > longest / 2 ? space : longest).TrimEnd() + "…";
        }

        public static void Edit(Issue issue, string title, string body, IssuePriority priority, string assignee, DateTimeOffset now)
        {
            now = Timestamp.ToSecond(now);
            if (string.IsNullOrWhiteSpace(title)) throw new ArgumentException("A note needs a title.", nameof(title));
            issue.Title = title.Trim();
            issue.Body = string.IsNullOrWhiteSpace(body) ? null : body.Trim();
            issue.Priority = priority;
            issue.Assignee = string.IsNullOrWhiteSpace(assignee) ? null : assignee.Trim();
            issue.Modified = now;
        }

        public static IssueComment AddComment(Issue issue, string user, string text, DateTimeOffset now)
        {
            now = Timestamp.ToSecond(now);
            if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("A comment needs text.", nameof(text));
            var comment = new IssueComment { Author = user, At = now, Text = text.Trim() };
            if (issue.Comments == null) issue.Comments = new List<IssueComment>();
            issue.Comments.Add(comment);
            issue.Modified = now;
            return comment;
        }

        /// <summary>A deep copy (through the file format), so an editor can change it without touching the original.</summary>
        public static Issue Clone(Issue issue) =>
            Persistence.MarkupJson.Deserialize<Issue>(Persistence.MarkupJson.Serialize(issue));
    }
}
