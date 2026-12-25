using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace Stickies.Core.Models
{
    public enum IssueStatus { Open, InProgress, Resolved, Closed }

    public enum IssuePriority { Low, Normal, High }

    /// <summary>
    /// One review issue. While open it is stored as <c>_stickies/active/&lt;id&gt;.json</c>; the file name is the id, so two
    /// users never write the same new file. Geometry is in metres, model coordinates; elements and views are referenced
    /// by UniqueId, never ElementId.
    /// </summary>
    public class Issue
    {
        public const int CurrentSchemaVersion = 1;

        [JsonProperty(Order = -10)] public int SchemaVersion { get; set; } = CurrentSchemaVersion;
        [JsonProperty(Order = -9)] public string Id { get; set; }

        /// <summary>The number on the marker and in the list (see IssueNumbers). Optional: older files have none.</summary>
        [JsonProperty(Order = -8)] public int? Number { get; set; }
        public string Title { get; set; }
        public string Body { get; set; }
        public IssueStatus Status { get; set; } = IssueStatus.Open;
        public IssuePriority Priority { get; set; } = IssuePriority.Normal;

        /// <summary>Windows user name of the person who created the issue (no login).</summary>
        public string Author { get; set; }

        /// <summary>Optional Windows user name.</summary>
        public string Assignee { get; set; }

        public DateTimeOffset Created { get; set; }
        public DateTimeOffset Modified { get; set; }
        public string ResolvedBy { get; set; }
        public DateTimeOffset? ResolvedAt { get; set; }

        /// <summary>The model the issue was made in. Null in files written before 0.3.</summary>
        public IssueModel Model { get; set; }

        public IssueLocation Location { get; set; }
        public IssueView View { get; set; }
        public List<IssueComment> Comments { get; set; } = new List<IssueComment>();

        /// <summary>Resolved and closed issues are the only ones the compactor moves to the archive.</summary>
        [JsonIgnore] public bool IsDone => Status == IssueStatus.Resolved || Status == IssueStatus.Closed;

        /// <summary>Read from an archive file (set when loading, never stored). Saving it again puts it back in active/.</summary>
        [JsonIgnore] public bool IsArchived { get; set; }

        /// <summary>Made in another model that keeps its issues in the same folder (set when loading, never stored).</summary>
        [JsonIgnore] public bool IsOtherModel { get; set; }
    }

    /// <summary>
    /// A model, as written in its issues. Several models can share one Stickies folder (P123_EN.rvt and P123_EL.rvt in one
    /// project folder), and models made from one template have the same <see cref="Guid"/>, so the name counts too.
    /// </summary>
    public class IssueModel
    {
        /// <summary>The model's ProjectInformation.UniqueId (as in project.json).</summary>
        public string Guid { get; set; }

        /// <summary>The model's file name without .rvt (the central file for workshared models).</summary>
        public string Name { get; set; }

        /// <summary>
        /// Whether an issue belongs to another model than the open one. When in doubt the answer is no, so issues are
        /// never lost from sight: an issue without a model shows everywhere, and one with the same guid but another name
        /// belongs elsewhere only when a model with that name still exists next to the open one
        /// (<paramref name="siblingExists"/>); otherwise the file was simply renamed.
        /// </summary>
        public static bool IsOther(IssueModel issue, IssueModel open, Func<string, bool> siblingExists)
        {
            if (issue == null || open == null || string.IsNullOrEmpty(issue.Guid) || string.IsNullOrEmpty(open.Guid)) return false;
            if (!string.Equals(issue.Guid, open.Guid, StringComparison.OrdinalIgnoreCase)) return true;
            if (string.IsNullOrEmpty(issue.Name) || string.Equals(issue.Name, open.Name, StringComparison.OrdinalIgnoreCase)) return false;
            return siblingExists != null && siblingExists(issue.Name);
        }
    }

    public class IssueLocation
    {
        /// <summary>[x, y, z] in metres, model coordinates.</summary>
        public double[] Point { get; set; }

        /// <summary>Optional element the issue is about (UniqueId).</summary>
        public string ElementUniqueId { get; set; }

        public string ElementCategory { get; set; }
    }

    /// <summary>The view the issue was created in, enough to open it again as the reviewer saw it.</summary>
    public class IssueView
    {
        /// <summary>View.UniqueId (survives upgrades).</summary>
        public string UniqueId { get; set; }

        /// <summary>Fallback when the UniqueId is gone.</summary>
        public string Name { get; set; }

        /// <summary>Revit ViewType name: FloorPlan, Section, ThreeD, …</summary>
        public string Type { get; set; }

        /// <summary>3D views only, else null.</summary>
        public SectionBox SectionBox { get; set; }

        /// <summary>3D views only, else null.</summary>
        public ViewOrientation Orientation { get; set; }

        /// <summary>
        /// 2D and orthographic 3D views: the two corners of UIView.GetZoomCorners(), [[x, y, z], [x, y, z]] in metres.
        /// </summary>
        public double[][] ZoomCorners { get; set; }
    }

    public class SectionBox
    {
        /// <summary>[x, y, z] in metres, in the box's own coordinates.</summary>
        public double[] Min { get; set; }
        public double[] Max { get; set; }

        /// <summary>Box transform as 12 numbers: origin (metres), basisX, basisY, basisZ.</summary>
        public double[] Transform { get; set; }
    }

    public class ViewOrientation
    {
        /// <summary>Eye position in metres.</summary>
        public double[] Eye { get; set; }

        /// <summary>Unit vectors.</summary>
        public double[] Forward { get; set; }
        public double[] Up { get; set; }
    }

    public class IssueComment
    {
        public string Author { get; set; }
        public DateTimeOffset At { get; set; }
        public string Text { get; set; }
    }
}
