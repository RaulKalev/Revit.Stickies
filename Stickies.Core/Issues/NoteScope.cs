using System.Collections.Generic;
using Stickies.Core.Models;

namespace Stickies.Core.Issues
{
    /// <summary>Which notes the list shows: the buttons above it. The values are saved in the user's local settings.</summary>
    public static class NoteScope
    {
        /// <summary>What waits for the user (see <see cref="IssueQuery.NeedsUser"/>).</summary>
        public const string ForYou = "you";

        /// <summary>Open and in progress.</summary>
        public const string Active = "active";

        /// <summary>Resolved and closed.</summary>
        public const string Done = "done";

        public const string All = "all";

        public static bool Includes(string scope, Issue issue, string user)
        {
            switch (scope)
            {
                case ForYou: return IssueQuery.NeedsUser(issue, user);
                case Active: return !issue.IsDone;
                case Done: return issue.IsDone;
                default: return true;
            }
        }

        /// <summary>
        /// The saved scope. Before 0.5 the statuses were saved instead, and "all" was what everybody started with: that
        /// becomes "active", because done notes are not what one opens the list for.
        /// </summary>
        public static string Of(LocalSettings settings)
        {
            switch (settings?.Scope)
            {
                case ForYou:
                case Active:
                case Done:
                case All: return settings.Scope;
            }
            var statuses = settings?.Filter?.Statuses ?? new List<IssueStatus>();
            return statuses.Count == 1 && (statuses[0] == IssueStatus.Resolved || statuses[0] == IssueStatus.Closed) ? Done : Active;
        }
    }
}
