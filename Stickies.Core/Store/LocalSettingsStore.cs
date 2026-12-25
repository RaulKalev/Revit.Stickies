using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Stickies.Core.Models;
using Stickies.Core.Persistence;

namespace Stickies.Core.Store
{
    /// <summary>
    /// Per-user, per-project settings on this machine: <c>%AppData%\Stickies\projects\&lt;key&gt;.json</c>.
    /// Never touches the shared folder.
    /// </summary>
    public sealed class LocalSettingsStore
    {
        public LocalSettingsStore(string directory = null)
        {
            Directory = directory ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Stickies", "projects");
        }

        public string Directory { get; }

        /// <summary>
        /// The settings key of a project: the model's guid plus a short hash of where the model is. The guid alone is not
        /// enough: all projects made from one template have the same one, and would share a chosen folder.
        /// </summary>
        public static string KeyFor(string modelGuid, string location)
        {
            if (string.IsNullOrWhiteSpace(location)) return modelGuid + "-unsaved";
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(location.Trim().Replace('/', '\\').ToLowerInvariant()));
                return modelGuid + "-" + BitConverter.ToString(hash, 0, 6).Replace("-", "").ToLowerInvariant();
            }
        }

        public string PathFor(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("A settings key is required.", nameof(key));
            foreach (var c in Path.GetInvalidFileNameChars()) key = key.Replace(c, '_');
            return Path.Combine(Directory, key + ".json");
        }

        public bool Exists(string key) => File.Exists(PathFor(key));

        /// <summary>The saved settings, or defaults when there are none (or they cannot be read).</summary>
        public LocalSettings Load(string key)
        {
            try
            {
                var path = PathFor(key);
                return File.Exists(path) ? MarkupJson.Deserialize<LocalSettings>(File.ReadAllText(path)) ?? new LocalSettings() : new LocalSettings();
            }
            catch (Exception)
            {
                return new LocalSettings();
            }
        }

        public void Save(string key, LocalSettings settings) =>
            AtomicFile.WriteAllText(PathFor(key), MarkupJson.Serialize(settings));
    }
}
