using System;
using System.Linq;
using Autodesk.Revit.DB;

namespace Stickies.Revit
{
    /// <summary>
    /// The user's own 3D view for looking at issues ("Stickies - raul"). Restoring an issue's camera and section box
    /// changes the view it is done in, and in a shared model that view is usually a colleague's ("{3D - joonas}") or one
    /// set up for a sheet. So an issue made in someone else's 3D view opens in this one instead, which looks the same.
    /// The view is made the first time it is needed and used again after that; deleting it does no harm.
    /// </summary>
    internal static class ReviewView
    {
        private const string Prefix = "Stickies - ", CameraPrefix = "Stickies camera - ";

        /// <summary>Whether the view may be changed for this user: their review view or their own default 3D view.</summary>
        public static bool IsOwn(View3D view, string user)
        {
            if (IsReviewView(view, user)) return true;
            return view.Name == (view.Document.IsWorkshared ? "{3D - " + user + "}" : "{3D}");
        }

        public static bool IsReviewView(View view, string user) =>
            view is View3D && (view.Name == Prefix + Safe(user) || view.Name == CameraPrefix + Safe(user));

        /// <summary>
        /// The user's review view for an issue made in <paramref name="original"/>; made now, in a transaction of its own,
        /// when there is none yet. Perspective and parallel views cannot turn into each other, so each has its own.
        /// </summary>
        public static View3D For(View3D original, string user, out bool created)
        {
            var doc = original.Document;
            var name = (original.IsPerspective ? CameraPrefix : Prefix) + Safe(user);
            var view = new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View3D>()
                .FirstOrDefault(v => !v.IsTemplate && v.Name == name);
            created = view == null;
            if (!created) return view;

            using (var t = new Transaction(doc, "Stickies: make a 3D view for issues"))
            {
                t.Start();
                var id = original.CanViewBeDuplicated(ViewDuplicateOption.Duplicate)
                    ? original.Duplicate(ViewDuplicateOption.Duplicate)
                    : View3D.CreateIsometric(doc, original.GetTypeId()).Id;
                view = (View3D)doc.GetElement(id);
                view.Name = name;
                if (t.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("Revit did not accept the new view");
            }
            return view;
        }

        /// <summary>
        /// Gives the review view the visibility, detail level and filters of the issue's own view. Needs an open transaction.
        /// </summary>
        public static void MakeLookLike(View3D view, View3D original)
        {
            // A template would keep some settings from being changed here.
            if (view.ViewTemplateId != ElementId.InvalidElementId) view.ViewTemplateId = ElementId.InvalidElementId;
            view.ApplyViewTemplateParameters(original);
            if (view.IsLocked) view.Unlock();
        }

        /// <summary>The user name without the characters Revit does not allow in view names.</summary>
        private static string Safe(string user)
        {
            var name = new string((user ?? "").Select(c => "\\:{}[]|;<>?`~".IndexOf(c) >= 0 || char.IsControl(c) ? '_' : c).ToArray()).Trim();
            return name.Length == 0 ? "me" : name;
        }
    }
}
