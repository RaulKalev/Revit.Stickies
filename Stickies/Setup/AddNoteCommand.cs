using System;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Stickies.Infrastructure;

namespace Stickies
{
    /// <summary>Asks for a spot in the view and opens the form for a new note there. In Revit's Keyboard Shortcuts it can have a key.</summary>
    [Transaction(TransactionMode.ReadOnly)]
    public class AddNoteCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                if (App.Instance == null)
                {
                    message = "Stickies is not loaded.";
                    return Result.Failed;
                }
                App.Instance.AddNote(commandData.Application);
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                AppLog.Error("Adding a note from the ribbon failed", ex);
                message = ex.Message;
                return Result.Failed;
            }
        }
    }
}
