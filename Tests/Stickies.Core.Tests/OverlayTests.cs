using System;
using System.Collections.Generic;
using System.Linq;
using Stickies.Core.Issues;
using Stickies.Core.Models;
using Stickies.Core.Overlay;
using Stickies.Core.Persistence;
using Xunit;

namespace Stickies.Core.Tests
{
    public class OverlayTests
    {
        private static V3 Flat(double x, double y, int layer) => new V3(x, y, layer);

        [Fact]
        public void Numbers_continue_from_the_highest_and_ignore_unnumbered()
        {
            Assert.Equal(1, IssueNumbers.Next(new Issue[0]));
            Assert.Equal(1, IssueNumbers.Next(new[] { new Issue() }));
            Assert.Equal(13, IssueNumbers.Next(new[] { new Issue { Number = 3 }, new Issue { Number = 12 }, new Issue() }));
        }

        [Fact]
        public void Number_is_optional_in_the_file()
        {
            var issue = MarkupJson.Deserialize<Issue>("{\"schemaVersion\":1,\"id\":\"20261014-093012-a3f9c1\"}");
            Assert.Null(issue.Number);
            issue.Number = 7;
            Assert.Equal(7, MarkupJson.Deserialize<Issue>(MarkupJson.Serialize(issue)).Number);
        }

        [Theory]
        [InlineData(1, 1)]          // a narrow one: a single stroke
        [InlineData(8, 7)]
        [InlineData(10, 1 + 6)]
        [InlineData(1234, 1 + 5 + 5 + 4)]
        public void Digits_use_seven_segments(int number, int strokes)
        {
            var mesh = new MarkerMesh();
            mesh.AddMarker(number, new byte[] { 1, 2, 3 }, false, Flat);
            const int discTriangles = 4 * 28; // the dot at the point and the disc, each with its ring
            const int line = 2;               // from the dot to the disc, with its outline
            Assert.Equal(discTriangles + (line + strokes) * 2, mesh.TriangleCount);
            Assert.All(mesh.Indices, i => Assert.InRange(i, 0, mesh.Vertices.Count - 1));
        }

        [Fact]
        public void Layers_and_colours_ring_then_disc_then_white_digits()
        {
            var mesh = new MarkerMesh();
            mesh.AddMarker(4, new byte[] { 0x0A, 0x84, 0xFF }, false, Flat);
            Assert.Contains(mesh.Vertices, v => v.Position.Z == 0 && v.R == 0x1E);
            Assert.All(mesh.Vertices.Where(v => v.Position.Z == 1), v => Assert.Equal(0x84, v.G));
            Assert.All(mesh.Vertices.Where(v => v.Position.Z == 2), v => Assert.Equal(0xFF, v.R & v.G & v.B));
        }

        [Fact]
        public void Digits_stay_inside_the_disc_and_wide_numbers_grow_it()
        {
            foreach (var n in new[] { 1, 88, 888, 8888 })
            {
                var mesh = new MarkerMesh();
                mesh.AddMarker(n, new byte[] { 0, 0, 0 }, false, Flat);
                var r = MarkerMesh.RadiusFor(n, false);
                Assert.All(mesh.Vertices.Where(v => v.Position.Z == 2), v => Assert.True(FromDisc(v.Position, n) < r, n + " overflows"));
            }
            Assert.Equal(MarkerMesh.Radius, MarkerMesh.RadiusFor(7, false));
            Assert.True(MarkerMesh.RadiusFor(8888, false) > MarkerMesh.Radius);
            Assert.Equal(MarkerMesh.SelectedRadius, MarkerMesh.RadiusFor(7, true));
        }

        private static double FromDisc(V3 p, int? number)
        {
            var at = MarkerMesh.DiscOffset(number);
            return Math.Sqrt((p.X - at) * (p.X - at) + (p.Y - at) * (p.Y - at));
        }

        [Fact]
        public void The_disc_leaves_the_point_free_and_stays_put_when_selected()
        {
            foreach (var n in new int?[] { null, 1, 8888 })
            {
                var fromPoint = Math.Sqrt(2) * MarkerMesh.DiscOffset(n);
                Assert.Equal(MarkerMesh.Clearance, fromPoint - MarkerMesh.RadiusFor(n, false), 6);
                Assert.True(fromPoint - MarkerMesh.RadiusFor(n, true) - MarkerPicker.Slop > 5, "a click on the point must miss the disc");

                foreach (var selected in new[] { false, true })
                {
                    var mesh = new MarkerMesh();
                    mesh.AddMarker(n, new byte[] { 9, 9, 9 }, selected, Flat);
                    var far = mesh.Vertices.Where(v => v.Position.Z == 1).Max(v => FromDisc(v.Position, n));
                    Assert.Contains(mesh.Vertices, v => v.Position.Z == 1 && v.Position.X == 0 && v.Position.Y == 0); // the dot
                    Assert.Equal(fromPoint + MarkerMesh.DotRadius, far, 1);
                }
            }
        }

        [Fact]
        public void Only_issues_created_in_3d_show_beyond_their_own_view()
        {
            Assert.True(new MarkerInfo("a", 1, null, "v", IssueStatus.Open, false, viewType: "ThreeD").ShowsBeyondOwnView);
            Assert.False(new MarkerInfo("b", 2, null, "v", IssueStatus.Open, false, viewType: "FloorPlan").ShowsBeyondOwnView);
            Assert.False(new MarkerInfo("c", 3, null, "v", IssueStatus.Open, false, viewType: "Section").ShowsBeyondOwnView);
            Assert.False(new MarkerInfo("d", 4, null, "v", IssueStatus.Open, false).ShowsBeyondOwnView);
        }

        [Fact]
        public void Selected_marker_has_a_white_ring()
        {
            var mesh = new MarkerMesh();
            mesh.AddMarker(null, new byte[] { 1, 1, 1 }, true, Flat);
            Assert.All(mesh.Vertices.Where(v => v.Position.Z == 0), v => Assert.Equal(0xFF, v.R));
            Assert.DoesNotContain(mesh.Vertices, v => v.Position.Z == 2); // no number, no digits
        }

        // A plan view 100 x 50 ft shown in an 1000 x 500 px window at screen (200, 100).
        private static ViewMapping Plan() => new ViewMapping(42, 200, 100, 1200, 600,
            new V3(0, 0, 0), new V3(100, 50, 0), new V3(1, 0, 0), new V3(0, 1, 0));

        [Fact]
        public void Mapping_projects_model_points_to_screen_with_y_down()
        {
            var m = Plan();
            Assert.True(m.TryToScreen(new V3(0, 0, 7), out var x, out var y));
            Assert.Equal(200, x, 6);
            Assert.Equal(600, y, 6);
            m.TryToScreen(new V3(50, 25, 0), out x, out y);
            Assert.Equal(700, x, 6);
            Assert.Equal(350, y, 6);
            m.TryToScreen(new V3(100, 50, 0), out x, out y);
            Assert.Equal(1200, x, 6);
            Assert.Equal(100, y, 6);
        }

        [Fact]
        public void Pick_finds_the_nearest_marker_within_its_radius()
        {
            var m = Plan();
            var candidates = new[]
            {
                new PickCandidate("a", new V3(50, 25, 0), 11),  // at (700, 350)
                new PickCandidate("b", new V3(51.5, 25, 0), 11) // at (715, 350)
            };
            Assert.Equal("a", MarkerPicker.Hit(m, candidates, 702, 352));
            Assert.Equal("b", MarkerPicker.Hit(m, candidates, 712, 350));
            Assert.Equal("b", MarkerPicker.Hit(m, candidates, 715 + 13, 350)); // radius + slop
            Assert.Null(MarkerPicker.Hit(m, candidates, 715 + 15, 350));
            Assert.Null(MarkerPicker.Hit(m, candidates, 150, 350)); // outside the view
        }

        [Fact]
        public void Pick_hits_the_drawn_disc_and_not_the_point_below_it()
        {
            var offset = MarkerMesh.DiscOffset(1);
            var candidates = new[] { new PickCandidate("a", new V3(50, 25, 0), MarkerMesh.RadiusFor(1, false), offset) }; // point at (700, 350)
            Assert.Null(MarkerPicker.Hit(Plan(), candidates, 700, 350));
            Assert.Equal("a", MarkerPicker.Hit(Plan(), candidates, (int)(700 + offset), (int)(350 - offset))); // right and up
            Assert.Null(MarkerPicker.Hit(Plan(), candidates, (int)(700 - offset), (int)(350 + offset)));
        }

        [Fact]
        public void A_mouse_that_rested_without_an_idle_means_a_tool_is_running()
        {
            var guess = new ToolGuess();
            Assert.False(guess.IsToolRunning(1000)); // nothing known: markers take their clicks

            guess.MouseMoved(1000);
            Assert.False(guess.IsToolRunning(1100)); // still moving, Revit had no chance to be idle
            Assert.True(guess.IsToolRunning(1000 + ToolGuess.Rest));

            guess.MouseMoved(1600); // the mouse rested before this move and Revit did not idle
            Assert.True(guess.IsToolRunning(1610));

            guess.Idle(); // the tool has ended
            Assert.False(guess.IsToolRunning(9000));
            guess.MouseMoved(9000);
            guess.Idle();
            Assert.False(guess.IsToolRunning(20000));
        }

        [Fact]
        public void Tool_guess_survives_the_tick_counter_wrapping()
        {
            var guess = new ToolGuess();
            guess.MouseMoved(int.MaxValue - 10);
            Assert.False(guess.IsToolRunning(unchecked(int.MaxValue + 50)));
            Assert.True(guess.IsToolRunning(unchecked(int.MaxValue + 400)));
        }

        [Fact]
        public void A_view_is_redrawn_only_when_its_markers_look_different()
        {
            PlacedMarker Marker(int number, double x = 1, bool selected = false, byte red = 5) =>
                new PlacedMarker("issue-" + number, number, new V3(x, 2, 3), new byte[] { red, 6, 7 }, selected);
            Dictionary<long, IReadOnlyList<PlacedMarker>> Scene(params PlacedMarker[] markers) =>
                new Dictionary<long, IReadOnlyList<PlacedMarker>> { [42] = markers };

            Assert.True(MarkerScenes.LookSame(null, Scene(), 42)); // no markers before and after
            Assert.True(MarkerScenes.LookSame(Scene(Marker(1)), Scene(Marker(1)), 42));
            Assert.True(MarkerScenes.LookSame(Scene(Marker(1)), Scene(Marker(1), Marker(2)), 7)); // another view changed
            Assert.False(MarkerScenes.LookSame(null, Scene(Marker(1)), 42));
            Assert.False(MarkerScenes.LookSame(Scene(Marker(1)), Scene(Marker(1), Marker(2)), 42));
            Assert.False(MarkerScenes.LookSame(Scene(Marker(1)), Scene(Marker(1, x: 1.5)), 42));
            Assert.False(MarkerScenes.LookSame(Scene(Marker(1)), Scene(Marker(1, selected: true)), 42));
            Assert.False(MarkerScenes.LookSame(Scene(Marker(1)), Scene(Marker(1, red: 200)), 42));
        }

        [Fact]
        public void Section_mapping_uses_the_view_directions()
        {
            // A section looking north: right = +X, up = +Z. The point's Y (depth) does not matter.
            var m = new ViewMapping(1, 0, 0, 1000, 1000, new V3(0, 5, 0), new V3(100, 5, 100), new V3(1, 0, 0), new V3(0, 0, 1));
            m.TryToScreen(new V3(25, 999, 75), out var x, out var y);
            Assert.Equal(250, x, 6);
            Assert.Equal(250, y, 6);
        }
    }
}
