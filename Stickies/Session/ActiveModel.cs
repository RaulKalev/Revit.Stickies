using System.IO;

namespace Stickies.Session
{
    /// <summary>What the session needs to know about the active Revit document, read in API context (no Revit types).</summary>
    public sealed class ActiveModel
    {
        private string _location;

        public string Title { get; set; }

        /// <summary>
        /// ProjectInformation.UniqueId: shared by a central model and its local copies, but also by every project made
        /// from the same template. See <see cref="Location"/>.
        /// </summary>
        public string ModelGuid { get; set; }

        /// <summary>
        /// The model file on disk (the central file for workshared models), or null when it has no folder
        /// (unsaved, cloud or server model).
        /// </summary>
        public string ModelPath { get; set; }

        /// <summary>
        /// Where the model is, also when that is not a folder: the file path, the server path or the cloud model's id.
        /// Together with <see cref="ModelGuid"/> it names one project. Null for a model that was never saved.
        /// </summary>
        public string Location
        {
            get => _location ?? ModelPath;
            set => _location = value;
        }

        /// <summary>The model's name as written in its issues: the (central) file's name, else the title.</summary>
        public string Name => string.IsNullOrEmpty(ModelPath) ? Title : Path.GetFileNameWithoutExtension(ModelPath);

        public bool IsFamily { get; set; }

        /// <summary>The same open document as before, just saved under another name or place (Save As).</summary>
        public bool SavedAs { get; set; }

        /// <summary>One project on this machine; an unsaved model counts by its open document.</summary>
        public string ProjectKey => ModelGuid + "|" + (string.IsNullOrWhiteSpace(Location) ? DocumentKey : Location);

        /// <summary>Distinguishes two open documents of the same project (for example a detached copy).</summary>
        public string DocumentKey { get; set; }
    }
}
