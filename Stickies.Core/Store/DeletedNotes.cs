using System;
using System.Collections.Generic;
using System.IO;
using Stickies.Core.Models;
using Stickies.Core.Persistence;

namespace Stickies.Core.Store
{
    /// <summary>The notes deleted on purpose (see <see cref="DeletedNote"/>). Plain file I/O, safe from any thread.</summary>
    public sealed class DeletedNotes
    {
        /// <summary>How long a deletion is remembered: every connected computer should have been started in the meantime.</summary>
        public static readonly TimeSpan Keep = TimeSpan.FromDays(180);

        private readonly MarkupFolder _folder;

        public DeletedNotes(MarkupFolder folder) => _folder = folder ?? throw new ArgumentNullException(nameof(folder));

        public List<DeletedNote> Load()
        {
            var notes = new List<DeletedNote>();
            if (!Directory.Exists(_folder.DeletedDir)) return notes;
            foreach (var path in Directory.EnumerateFiles(_folder.DeletedDir, "*.json"))
            {
                var note = Read(path);
                if (note != null && IssueId.IsValid(note.Id) && note.Id == Path.GetFileNameWithoutExtension(path)) notes.Add(note);
            }
            return notes;
        }

        public DeletedNote Find(string id)
        {
            var path = PathOf(id);
            return File.Exists(path) ? Read(path) : null;
        }

        public void Add(string id, DateTimeOffset at)
        {
            Directory.CreateDirectory(_folder.DeletedDir);
            AtomicFile.WriteAllText(PathOf(id), MarkupJson.Serialize(new DeletedNote { Id = id, At = at }));
        }

        public void Remove(string id)
        {
            var path = PathOf(id);
            if (File.Exists(path)) File.Delete(path);
        }

        /// <summary>Forgets what was deleted long ago.</summary>
        public void Prune(DateTimeOffset now)
        {
            foreach (var note in Load())
                if (now - note.At > Keep) Remove(note.Id);
        }

        private string PathOf(string id) => Path.Combine(_folder.DeletedDir, id + ".json");

        private static DeletedNote Read(string path)
        {
            try { return MarkupJson.Deserialize<DeletedNote>(File.ReadAllText(path)); }
            catch (Exception) { return null; } // being synced right now, or damaged
        }
    }
}
