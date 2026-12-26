using System;

namespace Stickies.UI
{
    /// <summary>Where the list and the open issue go.</summary>
    public enum PaneArrangement
    {
        /// <summary>The issue under the list: docked at the side, the usual window.</summary>
        Stacked,

        /// <summary>The issue beside the list: docked at the bottom, a wide window.</summary>
        SideBySide,

        /// <summary>No room for both: the open issue takes the list's place.</summary>
        OneAtATime
    }

    /// <summary>The pane's layout rules, by its size in DIPs (divided by the Windows text size).</summary>
    public static class PaneLayout
    {
        public const double MinListWidth = 280, MinIssueWidth = 320;
        public const double MinListHeight = 180, MinIssueHeight = 200;

        /// <summary>From this list width the status buttons fit beside the search.</summary>
        public const double ToolbarInOneRow = 540;

        /// <summary>From this list width the status buttons have room for their counts.</summary>
        public const double CountsFit = 290;

        /// <summary>From this pane width the header says in words what the views show.</summary>
        public const double HeaderTextFits = 330;

        /// <summary>From this issue width "Go to view" is written out.</summary>
        public const double ButtonTextFits = 290;

        public static PaneArrangement Choose(double width, double height) =>
            width >= 700 ? PaneArrangement.SideBySide :
            height < 500 ? PaneArrangement.OneAtATime :
            PaneArrangement.Stacked;

        /// <summary>Little height (docked at the bottom): the header is lower and keeps to one line.</summary>
        public static bool IsLow(double height) => height < 420;

        /// <summary>The list's share of the room, kept to where both parts stay usable.</summary>
        public static double Share(double share) => double.IsNaN(share) ? 0.4 : Math.Max(0.2, Math.Min(0.8, share));
    }
}
