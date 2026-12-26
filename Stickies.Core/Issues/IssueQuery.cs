using System;
using System.Collections.Generic;
using System.Linq;
using Stickies.Core.Models;

namespace Stickies.Core.Issues
{
    /// <summary>Filters and sorts issues for the list (the user's filter and sort live in their local settings).</summary>
    public static class IssueQuery
    {
        public const string SortModified = "modified";
        public const string SortCreated = "created";
        public const string SortPriority = "priority";
        public const string SortStatus = "status";
        public const string SortTitle = "title";
        public const string SortAssignee = "assignee";

        public static IReadOnlyList<string> SortColumns { get; } =
            new[] { SortModified, SortCreated, SortPriority, SortStatus, SortTitle, SortAssignee };

        /// <param name="nameOf">The name people see for a user, so that search and sort go by what is on the screen.</param>
        public static List<Issue> Apply(IEnumerable<Issue> issues, IssueFilter filter, IssueSort sort, Func<string, string> nameOf = null)
        {
            filter = filter ?? new IssueFilter();
            nameOf = nameOf ?? (user => user);
            var matching = issues.Where(i => Matches(i, filter, nameOf));
            return Sort(matching, sort ?? new IssueSort(), nameOf).ToList();
        }

        private static bool Matches(Issue issue, IssueFilter filter, Func<string, string> nameOf)
        {
            if (filter.Statuses != null && filter.Statuses.Count > 0 && !filter.Statuses.Contains(issue.Status)) return false;
            if (filter.Priorities != null && filter.Priorities.Count > 0 && !filter.Priorities.Contains(issue.Priority)) return false;
            if (!string.IsNullOrWhiteSpace(filter.Author) && !SameUser(issue.Author, filter.Author)) return false;
            if (!string.IsNullOrWhiteSpace(filter.Assignee) && !SameUser(issue.Assignee, filter.Assignee)) return false;
            return string.IsNullOrWhiteSpace(filter.Text) || ContainsText(issue, filter.Text.Trim(), nameOf);
        }

        public static bool SameUser(string a, string b) =>
            string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Whether an issue waits for this user: it is theirs to fix, or somebody else resolved it and they, its author, are
        /// to check it. What has been done for so long that it is archived does not nag any more.
        /// </summary>
        public static bool NeedsUser(Issue issue, string user) =>
            !issue.IsArchived && (issue.IsDone ? WaitsForCheck(issue) && SameUser(issue.Author, user) : SameUser(issue.Assignee, user));

        /// <summary>Resolved by somebody else than its author, who has not looked at it yet.</summary>
        public static bool WaitsForCheck(Issue issue) =>
            issue.Status == IssueStatus.Resolved && !SameUser(issue.ResolvedBy, issue.Author);

        private static bool ContainsText(Issue issue, string text, Func<string, string> nameOf)
        {
            bool Has(string s) => s != null && s.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;
            bool HasUser(string user) => Has(user) || (user != null && Has(nameOf(user)));
            return Has(issue.Title) || Has(issue.Body) || HasUser(issue.Author) || HasUser(issue.Assignee) ||
                   Has(issue.View?.Name) || Has(issue.Location?.ElementCategory) ||
                   (issue.Comments != null && issue.Comments.Any(c => Has(c.Text) || HasUser(c.Author)));
        }

        private static IEnumerable<Issue> Sort(IEnumerable<Issue> issues, IssueSort sort, Func<string, string> nameOf)
        {
            IOrderedEnumerable<Issue> ordered;
            var desc = sort.Descending;
            switch ((sort.Column ?? SortModified).ToLowerInvariant())
            {
                case SortCreated: ordered = By(issues, i => i.Created, desc); break;
                case SortPriority: ordered = By(issues, i => (int)i.Priority, desc); break;
                case SortStatus: ordered = By(issues, i => (int)i.Status, desc); break;
                case SortTitle: ordered = By(issues, i => i.Title ?? "", desc, StringComparer.CurrentCultureIgnoreCase); break;
                case SortAssignee:
                    // Unassigned issues go last either way.
                    ordered = issues.OrderBy(i => string.IsNullOrWhiteSpace(i.Assignee) ? 1 : 0);
                    string Name(Issue i) => string.IsNullOrWhiteSpace(i.Assignee) ? "" : nameOf(i.Assignee) ?? "";
                    ordered = desc ? ordered.ThenByDescending(Name, StringComparer.CurrentCultureIgnoreCase)
                                   : ordered.ThenBy(Name, StringComparer.CurrentCultureIgnoreCase);
                    break;
                default: ordered = By(issues, i => i.Modified, desc); break;
            }
            // Stable tie-break: most recently changed first, then id.
            return ordered.ThenByDescending(i => i.Modified).ThenBy(i => i.Id, StringComparer.Ordinal);
        }

        private static IOrderedEnumerable<Issue> By<T>(IEnumerable<Issue> issues, Func<Issue, T> key, bool desc, IComparer<T> comparer = null) =>
            desc ? issues.OrderByDescending(key, comparer ?? Comparer<T>.Default) : issues.OrderBy(key, comparer ?? Comparer<T>.Default);
    }
}
