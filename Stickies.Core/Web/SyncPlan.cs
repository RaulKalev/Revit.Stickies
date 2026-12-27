using System.Collections.Generic;
using System.Linq;
using Stickies.Core.Models;

namespace Stickies.Core.Web
{
    /// <summary>
    /// What has to be sent so that the web has what the folder has. The folder is always right, with one exception: a note
    /// that is not in it is not deleted on the web, because Dropbox may simply not have brought it yet. Only a
    /// <see cref="DeletedNote"/> says that somebody meant it.
    /// </summary>
    public sealed class SyncPlan
    {
        public List<Issue> Notes { get; } = new List<Issue>();
        public List<DeletedNote> Deleted { get; } = new List<DeletedNote>();
        public bool IsEmpty => Notes.Count == 0 && Deleted.Count == 0;

        public static SyncPlan Make(IEnumerable<Issue> notes, IEnumerable<DeletedNote> deleted, WebState web)
        {
            var plan = new SyncPlan();
            var here = new HashSet<string>();
            foreach (var note in notes)
            {
                here.Add(note.Id);
                // Written by a newer Stickies: parts of it would be lost on the way through this one. A newer one sends it.
                if (note.SchemaVersion > Issue.CurrentSchemaVersion) continue;
                var modified = note.Modified.ToUnixTimeSeconds();
                if (web.Notes.TryGetValue(note.Id, out var known) ? modified > known :
                    !web.Deleted.TryGetValue(note.Id, out var gone) || modified > gone) // changed or brought back since
                    plan.Notes.Add(note);
            }
            plan.Notes.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id)); // the order they were made in
            foreach (var note in deleted.OrderBy(d => d.Id, System.StringComparer.Ordinal))
                if (!here.Contains(note.Id) && web.Notes.TryGetValue(note.Id, out var known) && note.At.ToUnixTimeSeconds() >= known)
                    plan.Deleted.Add(note);
            return plan;
        }
    }
}
