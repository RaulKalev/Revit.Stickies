using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Threading;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.DB.ExternalService;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using Stickies.Core.Overlay;
using Stickies.Infrastructure;
using Stickies.Overlay;
using Stickies.Session;

namespace Stickies.Revit.Overlay
{
    /// <summary>
    /// Puts the pane's markers on Revit views. On Revit's main thread (API context) it works out which markers each open
    /// view shows and where each view sits on screen, and hands an immutable snapshot to <see cref="MarkerServer"/>,
    /// which draws it. A marker shows in the view its issue was created in. Issues created in a 3D view also show in other views
    /// that show their point: 3D views (inside the section box), plans (inside the view range and crop) and
    /// sections/elevations (inside the crop box). Clicking a marker in a plan, section, elevation or orthographic 3D view selects its issue in the pane.
    /// Clicks meant for something else are left alone: in a dialog or palette over the view, or while a Revit tool runs.
    ///
    /// Revit redraws a view only when its markers really changed: in a big model a redraw is slow, and this class hears
    /// about every change to the model.
    ///
    /// Printing and exporting never draw markers: DirectContext3D graphics are not part of the model, and drawing is
    /// also switched off from the start to the end of every print and export, in case a print path renders views.
    /// </summary>
    internal sealed class MarkerOverlay : IMarkerSink, IDisposable
    {
        private const double FeetPerMetre = 1 / 0.3048;

        private readonly UIControlledApplication _app;
        private readonly RevitRequests _requests;
        private readonly OverlayState _overlay;
        private readonly Dispatcher _dispatcher;
        private readonly MarkerServer _server = new MarkerServer();
        private readonly MouseHook _hook;
        private readonly CardOverlay _cards;
        private readonly ToolGuess _tool = new ToolGuess();
        private readonly IntPtr _mainWindow;
        private bool _registered, _dirty = true;
        private string _lastSummary;

        private IReadOnlyList<MarkerInfo> _markers = new MarkerInfo[0];
        private volatile IReadOnlyList<ViewMapping> _mappings = new ViewMapping[0];

        public MarkerOverlay(UIControlledApplication app, RevitRequests requests, OverlayState overlay)
        {
            _app = app;
            _requests = requests;
            _overlay = overlay;
            _dispatcher = Dispatcher.CurrentDispatcher;
            _server.Visible = overlay.IsVisible;

            Register();
            _overlay.Changed += OnOverlayChanged;
            _app.ViewActivated += OnViewActivated;
            _app.Idling += OnIdling;
            var c = _app.ControlledApplication;
            c.DocumentChanged += OnDocumentChanged;
            c.DocumentPrinting += OnOutputStarting;
            c.DocumentPrinted += OnOutputFinished;
            c.FileExporting += OnOutputStarting;
            c.FileExported += OnOutputFinished;
            _mainWindow = app.MainWindowHandle;
            _cards = new CardOverlay(BuildCardFrame, _mainWindow);
            _hook = new MouseHook(HitTest, OnClick, () => _tool.MouseMoved(Environment.TickCount));
        }

        public event Action<string> MarkerClicked;

        public event Action<string> MarkerDoubleClicked;

        // ------------------------------------------------------------------ registration

        private void Register()
        {
            try
            {
                var service = (MultiServerService)ExternalServiceRegistry.GetService(ExternalServices.BuiltInExternalServices.DirectContext3DService);
                if (service.IsRegisteredServerId(MarkerServer.ServerId)) service.RemoveServer(MarkerServer.ServerId); // left by an earlier load (hot reload)
                service.AddServer(_server);
                var active = service.GetActiveServerIds();
                if (!active.Contains(MarkerServer.ServerId)) active.Add(MarkerServer.ServerId);
                service.SetActiveServers(active);
                _registered = true;
                AppLog.Info("Markers: overlay registered (" + active.Count + " active DirectContext3D servers).");
            }
            catch (Exception ex)
            {
                AppLog.Error("Registering the marker overlay failed", ex);
            }
        }

        private void Unregister()
        {
            if (!_registered) return;
            try
            {
                var service = (MultiServerService)ExternalServiceRegistry.GetService(ExternalServices.BuiltInExternalServices.DirectContext3DService);
                var active = service.GetActiveServerIds().Where(id => id != MarkerServer.ServerId).ToList();
                service.SetActiveServers(active);
                if (service.IsRegisteredServerId(MarkerServer.ServerId)) service.RemoveServer(MarkerServer.ServerId);
            }
            catch (Exception ex)
            {
                AppLog.Warn("Unregistering the marker overlay failed: " + ex.Message);
            }
            _registered = false;
        }

        // ------------------------------------------------------------------ inputs

        /// <summary>From the pane (UI thread, not API context): rebuild in API context, then redraw if needed.</summary>
        public void Publish(IReadOnlyList<MarkerInfo> markers)
        {
            _markers = markers ?? new MarkerInfo[0];
            _dirty = true;
            _requests.Post(Refresh);
        }

        private void OnOverlayChanged(object sender, EventArgs e)
        {
            var toggled = _server.Visible != _overlay.IsVisible;
            _server.Visible = _overlay.IsVisible;
            _cards.Retry();
            UpdateCards();
            if (toggled) _requests.Post(Redraw); // cards are not part of the view: they need no redraw
        }

        private void OnViewActivated(object sender, ViewActivatedEventArgs e)
        {
            _dirty = true;
            if (sender is UIApplication app) Rebuild(app);
        }

        // View range, crop or section box edits change which markers a view shows. Without markers nothing can change.
        private void OnDocumentChanged(object sender, DocumentChangedEventArgs e)
        {
            if (_markers.Count > 0) _dirty = true;
        }

        private void OnIdling(object sender, IdlingEventArgs e)
        {
            _tool.Idle();
            if (!(sender is UIApplication app)) return;
            try
            {
                if (_dirty) Refresh(app);
                else if (_markers.Count > 0) UpdateMappings(app.ActiveUIDocument); // pan and zoom move markers on screen
            }
            catch (Exception ex)
            {
                AppLog.Warn("Marker overlay update failed: " + ex.Message);
            }
        }

        private void OnOutputStarting(object sender, EventArgs e) => _server.Suspend();
        private void OnOutputFinished(object sender, EventArgs e) => _server.Resume();

        // ------------------------------------------------------------------ scenes (API context)

        /// <summary>Works out the markers again, and redraws the active view only when it would look different.</summary>
        private void Refresh(UIApplication app)
        {
            var before = _server.Scenes;
            Rebuild(app);
            var active = app?.ActiveUIDocument?.ActiveGraphicalView;
            if (active != null && _overlay.IsVisible && !MarkerScenes.LookSame(before, _server.Scenes, active.Id.Value)) Redraw(app);
        }

        private void Rebuild(UIApplication app)
        {
            _dirty = false;
            var uidoc = app?.ActiveUIDocument;
            var scenes = new Dictionary<long, IReadOnlyList<PlacedMarker>>();
            if (uidoc != null && !uidoc.Document.IsFamilyDocument && _markers.Count > 0)
            {
                var doc = uidoc.Document;
                foreach (var uiView in uidoc.GetOpenUIViews())
                {
                    if (!(doc.GetElement(uiView.ViewId) is View view)) continue;
                    var placed = new List<PlacedMarker>();
                    foreach (var m in _markers)
                    {
                        var p = Feet(m.PointMetres);
                        if (!ShowsIn(doc, view, m, p)) continue;
                        placed.Add(new PlacedMarker(m.IssueId, m.Number, new V3(p.X, p.Y, p.Z), MarkerInfo.StatusColor(m.Status), m.IsSelected, m));
                    }
                    // Selected last, so it is drawn over its neighbours.
                    scenes[view.Id.Value] = placed.OrderBy(x => x.Selected).ToList();
                }
            }
            _server.Scenes = scenes;
            UpdateMappings(uidoc);

            var summary = "Markers: " + _markers.Count + " to draw; open views: " +
                          (scenes.Count == 0 ? "none" : string.Join(", ", scenes.Select(s => s.Key + "=" + s.Value.Count)));
            if (summary != _lastSummary) AppLog.Info(summary);
            _lastSummary = summary;
        }

        private static void Redraw(UIApplication app)
        {
            try { app?.ActiveUIDocument?.RefreshActiveView(); }
            catch (Exception ex) { AppLog.Warn("Redraw failed: " + ex.Message); }
        }

        /// <summary>Whether a view shows the marker's point (it always shows in the view the issue was created in).</summary>
        private static bool ShowsIn(Document doc, View view, MarkerInfo marker, XYZ p)
        {
            if (view.IsTemplate) return false;
            if (!string.IsNullOrEmpty(marker.ViewUniqueId) && marker.ViewUniqueId == view.UniqueId) return true;
            if (!marker.ShowsBeyondOwnView) return false; // only issues created in a 3D view show elsewhere

            switch (view)
            {
                case View3D view3D:
                    return !view3D.IsSectionBoxActive || Inside(view3D.GetSectionBox(), p, checkDepth: true);
                case ViewPlan plan:
                    return InViewRange(doc, plan, p) && (!plan.CropBoxActive || Inside(plan.CropBox, p, checkDepth: false));
                case ViewSection section: // sections, elevations, detail views
                    return section.CropBoxActive && Inside(section.CropBox, p, checkDepth: true);
                default:
                    return false; // drafting views, sheets, schedules: only the issue's own view
            }
        }

        private static bool Inside(BoundingBoxXYZ box, XYZ p, bool checkDepth)
        {
            if (box == null) return true;
            const double tol = 0.5; // feet
            var local = box.Transform.Inverse.OfPoint(p);
            return local.X >= box.Min.X - tol && local.X <= box.Max.X + tol &&
                   local.Y >= box.Min.Y - tol && local.Y <= box.Max.Y + tol &&
                   (!checkDepth || (local.Z >= box.Min.Z - tol && local.Z <= box.Max.Z + tol));
        }

        /// <summary>Between the plan's view depth and top clip (either way round, for ceiling plans).</summary>
        private static bool InViewRange(Document doc, ViewPlan plan, XYZ p)
        {
            try
            {
                var range = plan.GetViewRange();
                var top = Elevation(doc, range, PlanViewPlane.TopClipPlane);
                var depth = Elevation(doc, range, PlanViewPlane.ViewDepthPlane);
                if (double.IsNaN(depth)) depth = Elevation(doc, range, PlanViewPlane.BottomClipPlane);
                const double tol = 0.5; // feet
                if (double.IsNaN(top) && double.IsNaN(depth)) return true;
                if (double.IsNaN(top)) return p.Z >= depth - tol;   // unlimited upwards
                if (double.IsNaN(depth)) return p.Z <= top + tol;   // unlimited downwards
                return p.Z >= Math.Min(top, depth) - tol && p.Z <= Math.Max(top, depth) + tol;
            }
            catch (Exception)
            {
                return true;
            }
        }

        /// <summary>Elevation of a view range plane, or NaN when it is unlimited.</summary>
        private static double Elevation(Document doc, PlanViewRange range, PlanViewPlane plane)
        {
            var levelId = range.GetLevelId(plane);
            if (levelId == null || levelId == ElementId.InvalidElementId || levelId == PlanViewRange.Unlimited) return double.NaN;
            return doc.GetElement(levelId) is Level level ? level.ProjectElevation + range.GetOffset(plane) : double.NaN;
        }

        // ------------------------------------------------------------------ clicks

        /// <summary>
        /// Where each open view sits on screen: window rectangles (for the cards) and, for parallel projections, the
        /// model-to-screen mapping (for clicks). Also notes the active view, the one cards are shown over.
        /// </summary>
        private void UpdateMappings(UIDocument uidoc)
        {
            var mappings = new List<ViewMapping>();
            var windows = new Dictionary<long, System.Drawing.Rectangle>();
            ActiveViewInfo active = null;
            if (uidoc != null && _markers.Count > 0)
            {
                var activeId = uidoc.ActiveGraphicalView?.Id;
                var user = uidoc.Application.Application.Username;
                foreach (var uiView in uidoc.GetOpenUIViews())
                {
                    try
                    {
                        if (!(uidoc.Document.GetElement(uiView.ViewId) is View view)) continue;
                        var r = uiView.GetWindowRectangle();
                        windows[view.Id.Value] = new System.Drawing.Rectangle(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
                        var isActive = activeId != null && view.Id == activeId;
                        if (isActive) active = new ActiveViewInfo(view.Id.Value, view.UniqueId, ReviewView.IsReviewView(view, user));
                        if (view is View3D v3 && v3.IsPerspective) continue;
                        var corners = uiView.GetZoomCorners();
                        if (corners == null || corners.Count < 2) continue;
                        // The active view first: views in other tabs can report the same place on screen.
                        mappings.Insert(isActive ? 0 : mappings.Count, new ViewMapping(view.Id.Value, r.Left, r.Top, r.Right, r.Bottom,
                            V(corners[0]), V(corners[1]), V(view.RightDirection), V(view.UpDirection)));
                    }
                    catch (Exception)
                    {
                        // a view that is closing; skip it
                    }
                }
            }
            _mappings = mappings;
            _windows = windows;
            _active = active;
            UpdateCards();
        }

        // ------------------------------------------------------------------ cards

        private sealed class ActiveViewInfo
        {
            public ActiveViewInfo(long id, string uniqueId, bool isReviewView)
            {
                Id = id;
                UniqueId = uniqueId;
                IsReviewView = isReviewView;
            }

            public long Id { get; }
            public string UniqueId { get; }

            /// <summary>The user's own view for issues made in someone else's 3D view (see <see cref="ReviewView"/>).</summary>
            public bool IsReviewView { get; }
        }

        private volatile IReadOnlyDictionary<long, System.Drawing.Rectangle> _windows = new Dictionary<long, System.Drawing.Rectangle>();
        private volatile ActiveViewInfo _active;
        private bool _preferMapping, _loggedCardCheck;

        /// <summary>
        /// Whether an issue's card shows in the active view. In the view it was created in: always with the Cards setting,
        /// without it only while the issue is open (clicking a marker opens its card). In the user's review view: the open
        /// issue's card.
        /// </summary>
        private bool HasCard(MarkerInfo m, ActiveViewInfo active) =>
            m.ViewUniqueId == active.UniqueId ? _overlay.ShowCards || m.IsSelected : active.IsReviewView && m.IsSelected;

        /// <summary>Follows the markers on screen only while the active view has a card to show.</summary>
        private void UpdateCards()
        {
            var active = _active;
            _cards.Enabled = _overlay.IsVisible && active != null && _markers.Any(m => HasCard(m, active));
        }

        /// <summary>
        /// The cards for the active view (see <see cref="HasCard"/>), at their markers' screen positions.
        /// Positions come from the marker drawing (they follow pan and zoom); for plans, sections and orthographic 3D
        /// they are checked once against Revit's zoom corners, and the corners win if the two disagree.
        /// </summary>
        private CardFrame BuildCardFrame()
        {
            var active = _active;
            if (active == null || !_windows.TryGetValue(active.Id, out var window)) return null;
            if (!_server.Scenes.TryGetValue(active.Id, out var markers)) return null;
            var projection = _server.ProjectionOf(active.Id);
            var mapping = _mappings.FirstOrDefault(m => m.ViewId == active.Id);

            var cards = new List<CardItem>();
            foreach (var m in markers)
            {
                if (m.Info == null || !HasCard(m.Info, active)) continue;

                double? mx = null, my = null;
                if (mapping != null && mapping.TryToScreen(m.PointFeet, out var ax, out var ay))
                {
                    var offset = MarkerMesh.DiscOffset(m.Number);
                    mx = ax + offset;
                    my = ay - offset;
                }

                double x, y;
                if (projection != null && !_preferMapping && projection.Points.TryGetValue(m.IssueId, out var p))
                {
                    var sx = projection.Width > 0 ? window.Width / projection.Width : 1;
                    var sy = projection.Height > 0 ? window.Height / projection.Height : 1;
                    x = window.Left + p.X * sx;
                    y = window.Top + p.Y * sy;
                    if (mx.HasValue && !_loggedCardCheck)
                    {
                        _loggedCardCheck = true;
                        var off = Math.Sqrt((x - mx.Value) * (x - mx.Value) + (y - my.Value) * (y - my.Value));
                        AppLog.Info("Cards: drawing position (" + x.ToString("0") + ", " + y.ToString("0") + ") vs zoom corners (" +
                                    mx.Value.ToString("0") + ", " + my.Value.ToString("0") + "), " + off.ToString("0") + " px apart; view window " +
                                    window + ", drawn area " + projection.Width + " x " + projection.Height);
                        if (off > 24)
                        {
                            _preferMapping = true;
                            AppLog.Warn("Cards: positions follow the zoom corners from now on (updated when Revit is idle).");
                        }
                    }
                }
                else if (mx.HasValue)
                {
                    x = mx.Value;
                    y = my.Value;
                }
                else continue;

                cards.Add(new CardItem(m.Info, x, y));
            }
            return new CardFrame(window.Left, window.Top, window.Width, window.Height, cards);
        }

        // ------------------------------------------------------------------ clicks

        private string _lastClickedId;
        private int _lastClickTick;

        /// <summary>
        /// The issue whose card or marker is at a screen point, or null. Called from the mouse hook (UI thread, not API
        /// context), so it uses only the cached snapshots. Nothing is a target when the click is not on the view itself
        /// (a dialog or palette lies over it), while the user picks a spot for a new issue, or while a Revit tool runs:
        /// those clicks are never taken away.
        /// </summary>
        private string HitTest(int x, int y, IntPtr window)
        {
            if (!_server.Visible || PickState.Active || _tool.IsToolRunning(Environment.TickCount)) return null;
            if (!IsWindowEnabled(_mainWindow)) return null; // a dialog is open and waits for an answer
            var active = _active;
            if (active != null && _windows.TryGetValue(active.Id, out var area) && IsViewWindow(window, area))
            {
                var card = _cards.HitTest(x, y);
                if (card != null) return card;
            }
            var scenes = _server.Scenes;
            foreach (var mapping in _mappings)
            {
                if (!mapping.Contains(x, y) || !scenes.TryGetValue(mapping.ViewId, out var markers)) continue;
                if (!IsViewWindow(window, System.Drawing.Rectangle.FromLTRB(mapping.Left, mapping.Top, mapping.Right, mapping.Bottom))) continue;
                return MarkerPicker.Hit(mapping, markers.Select(m => new PickCandidate(m.IssueId, m.PointFeet,
                    MarkerMesh.RadiusFor(m.Number, m.Selected), MarkerMesh.DiscOffset(m.Number))), x, y);
            }
            return null;
        }

        /// <summary>
        /// Whether the window under the mouse belongs to Revit's main window, or to a view dragged out of it (a window that
        /// holds the whole drawing area). Dialogs, floating palettes and other add-ins' windows are neither.
        /// </summary>
        private bool IsViewWindow(IntPtr window, System.Drawing.Rectangle drawingArea)
        {
            var top = GetAncestor(window, GA_ROOT);
            if (top == _mainWindow) return true;
            return GetWindowRect(top, out var r) &&
                   r.Left <= drawingArea.Left && r.Top <= drawingArea.Top && r.Right >= drawingArea.Right && r.Bottom >= drawingArea.Bottom;
        }

        /// <summary>A click on a marker or card: a second click on the same one within the double-click time is a double click.</summary>
        private void OnClick(string hit)
        {
            var now = Environment.TickCount;
            var isDouble = hit == _lastClickedId && unchecked(now - _lastClickTick) <= GetDoubleClickTime();
            _lastClickedId = isDouble ? null : hit;
            _lastClickTick = now;
            _dispatcher.BeginInvoke(new Action(() =>
            {
                MarkerClicked?.Invoke(hit);
                if (isDouble) MarkerDoubleClicked?.Invoke(hit);
            }));
        }

        private const uint GA_ROOT = 2;

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int GetDoubleClickTime();

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool IsWindowEnabled(IntPtr hWnd);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        // ------------------------------------------------------------------ helpers

        private static XYZ Feet(double[] m) => new XYZ(m[0], m[1], m[2]) * FeetPerMetre;
        private static V3 V(XYZ p) => new V3(p.X, p.Y, p.Z);

        public void Dispose()
        {
            _hook.Dispose();
            _cards.Dispose();
            _overlay.Changed -= OnOverlayChanged;
            _app.ViewActivated -= OnViewActivated;
            _app.Idling -= OnIdling;
            var c = _app.ControlledApplication;
            c.DocumentChanged -= OnDocumentChanged;
            c.DocumentPrinting -= OnOutputStarting;
            c.DocumentPrinted -= OnOutputFinished;
            c.FileExporting -= OnOutputStarting;
            c.FileExported -= OnOutputFinished;
            _server.Scenes = null;
            Unregister();
        }
    }
}
