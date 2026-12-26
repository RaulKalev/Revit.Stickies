using System.Collections.Generic;

namespace Stickies.Core.Overlay
{
    /// <summary>A marker as placed in one view: its point in feet and how it looks.</summary>
    public sealed class PlacedMarker
    {
        public PlacedMarker(string issueId, int? number, V3 pointFeet, byte[] rgb, bool selected, MarkerInfo info = null)
        {
            Info = info;
            IssueId = issueId;
            Number = number;
            PointFeet = pointFeet;
            Rgb = rgb;
            Selected = selected;
        }

        public string IssueId { get; }
        public int? Number { get; }
        public V3 PointFeet { get; }
        public byte[] Rgb { get; }
        public bool Selected { get; }

        /// <summary>The issue behind the marker (card text, the view it was created in).</summary>
        public MarkerInfo Info { get; }

        /// <summary>Whether both are drawn the same (the card text does not count: cards are not part of the view).</summary>
        public bool LooksLike(PlacedMarker other) =>
            other != null && IssueId == other.IssueId && Number == other.Number && Selected == other.Selected &&
            PointFeet.X == other.PointFeet.X && PointFeet.Y == other.PointFeet.Y && PointFeet.Z == other.PointFeet.Z &&
            Rgb[0] == other.Rgb[0] && Rgb[1] == other.Rgb[1] && Rgb[2] == other.Rgb[2];
    }

    /// <summary>The markers of every open view, by view id.</summary>
    public static class MarkerScenes
    {
        /// <summary>
        /// Whether a view would look the same with either set of markers. Redrawing a view can take long in a big model,
        /// so it is done only when this says no. A view that is missing counts as one without markers.
        /// </summary>
        public static bool LookSame(IReadOnlyDictionary<long, IReadOnlyList<PlacedMarker>> a, IReadOnlyDictionary<long, IReadOnlyList<PlacedMarker>> b, long viewId)
        {
            var x = In(a, viewId);
            var y = In(b, viewId);
            if (x.Count != y.Count) return false;
            for (var i = 0; i < x.Count; i++)
                if (!x[i].LooksLike(y[i])) return false;
            return true;
        }

        private static IReadOnlyList<PlacedMarker> In(IReadOnlyDictionary<long, IReadOnlyList<PlacedMarker>> scenes, long viewId) =>
            scenes != null && scenes.TryGetValue(viewId, out var markers) && markers != null ? markers : new PlacedMarker[0];
    }
}
