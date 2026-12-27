using System;
using System.IO;
using Newtonsoft.Json;
using Stickies.Core.Persistence;
using Stickies.Core.Store;

namespace Stickies.Core.Web
{
    public sealed class WebProject
    {
        public string Id { get; set; }
        public string Name { get; set; }

        /// <summary>The person who connected this computer works on it.</summary>
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public bool Mine { get; set; }
    }

    /// <summary>
    /// <c>_stickies/web.json</c>: which project on the web the notes of this folder belong to. It is in the shared folder, so
    /// one person answers for everybody. Nothing in it opens anything.
    /// </summary>
    public sealed class WebLink
    {
        public const int CurrentSchemaVersion = 1;

        [JsonProperty(Order = -10)] public int SchemaVersion { get; set; } = CurrentSchemaVersion;

        /// <summary>What the web copy knows this folder by, on every computer.</summary>
        public Guid FolderId { get; set; }

        /// <summary>
        /// The project folder's name when it was linked. A folder copied to start another project brings this file along:
        /// its name then differs, and the copy's notes do not go to the old project.
        /// </summary>
        public string FolderName { get; set; }

        public WebProject Project { get; set; }
        public string LinkedBy { get; set; }
        public DateTimeOffset LinkedAt { get; set; }

        /// <summary>The name of the folder that <c>_stickies</c> is in.</summary>
        public static string NameOf(MarkupFolder folder)
        {
            var parent = Path.GetDirectoryName(folder.Root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            var name = string.IsNullOrEmpty(parent) ? null : Path.GetFileName(parent);
            return string.IsNullOrEmpty(name) ? Path.GetFileName(folder.Root) : name;
        }

        public bool IsOf(MarkupFolder folder) => string.Equals(FolderName, NameOf(folder), StringComparison.OrdinalIgnoreCase);

        /// <summary>The folder's link, or null when it has none (or it cannot be read just now).</summary>
        public static WebLink Load(MarkupFolder folder)
        {
            try
            {
                if (!File.Exists(folder.WebFile)) return null;
                var link = MarkupJson.Deserialize<WebLink>(File.ReadAllText(folder.WebFile));
                return link == null || link.FolderId == Guid.Empty || string.IsNullOrWhiteSpace(link.Project?.Id) ? null : link;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public void Save(MarkupFolder folder) => AtomicFile.WriteAllText(folder.WebFile, MarkupJson.Serialize(this));

        public static void Delete(MarkupFolder folder)
        {
            if (File.Exists(folder.WebFile)) File.Delete(folder.WebFile);
        }
    }
}
