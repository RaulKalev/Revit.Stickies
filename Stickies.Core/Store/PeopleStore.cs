using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Stickies.Core.Issues;
using Stickies.Core.Models;
using Stickies.Core.Persistence;

namespace Stickies.Core.Store
{
    /// <summary>
    /// Who works on the project: one small file per person in <c>people/</c>, written by that person's own Stickies. Each
    /// file has one writer, so they cannot run into sync conflicts. Plain file I/O, safe from any thread.
    /// </summary>
    public sealed class PeopleStore
    {
        private readonly MarkupFolder _folder;

        public PeopleStore(MarkupFolder folder)
        {
            _folder = folder ?? throw new ArgumentNullException(nameof(folder));
        }

        /// <summary>Everybody who has opened the project with Stickies. Unreadable files are left out: names are a nicety.</summary>
        public List<Person> Load()
        {
            var people = new List<Person>();
            if (!Directory.Exists(_folder.PeopleDir)) return people;
            foreach (var path in Directory.EnumerateFiles(_folder.PeopleDir, "*.json").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var person = MarkupJson.Deserialize<Person>(File.ReadAllText(path));
                    if (!string.IsNullOrWhiteSpace(person?.User) && string.Equals(PathOf(person.User), path, StringComparison.OrdinalIgnoreCase)) people.Add(person);
                }
                catch (Exception)
                {
                    // Being synced right now, or damaged: the user name is shown instead.
                }
            }
            return people;
        }

        /// <summary>Writes the person's file when it is missing or says something else. Returns whether it was written.</summary>
        public bool Register(string user, string name)
        {
            if (string.IsNullOrWhiteSpace(user)) return false;
            user = user.Trim();
            name = string.IsNullOrWhiteSpace(name) || IssueQuery.SameUser(name, user) ? null : name.Trim();
            var known = Load().FirstOrDefault(p => IssueQuery.SameUser(p.User, user));
            // No name today (Windows could not reach the domain, say) does not take away the one found earlier.
            if (known != null && (name == null || known.Name == name)) return false;
            if (known != null && known.SchemaVersion > Person.CurrentSchemaVersion) return false;

            Directory.CreateDirectory(_folder.PeopleDir);
            AtomicFile.WriteAllText(PathOf(user), MarkupJson.Serialize(new Person { User = user, Name = name }));
            return true;
        }

        private string PathOf(string user)
        {
            var name = user.Trim().ToLowerInvariant();
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return Path.Combine(_folder.PeopleDir, name + ".json");
        }
    }

    /// <summary>Names by user, from the project's people files. Immutable.</summary>
    public sealed class PeopleBook
    {
        public static readonly PeopleBook Empty = new PeopleBook(new Person[0]);

        private readonly Dictionary<string, string> _names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _users = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public PeopleBook(IEnumerable<Person> people)
        {
            var list = people.Where(p => !string.IsNullOrWhiteSpace(p?.User)).ToList();
            var twice = new HashSet<string>(list.Where(p => !string.IsNullOrWhiteSpace(p.Name)).GroupBy(p => p.Name.Trim(), StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1).Select(g => g.Key), StringComparer.OrdinalIgnoreCase);
            foreach (var person in list)
            {
                var user = person.User.Trim();
                var name = person.Name?.Trim();
                // Two people of one name (or one person with two computers) are told apart by their user names.
                _names[user] = string.IsNullOrEmpty(name) ? user : twice.Contains(name) ? name + " (" + user + ")" : name;
                _users[_names[user]] = user;
            }
        }

        public IEnumerable<string> Users => _names.Keys;

        /// <summary>The person's real name, or the user name when that is all that is known.</summary>
        public string NameOf(string user) =>
            user != null && _names.TryGetValue(user.Trim(), out var name) ? name : user;

        /// <summary>
        /// Who is meant by a text somebody typed: a user name stays as it is, the real name of a known person becomes their
        /// user name, so that the note reaches them.
        /// </summary>
        public string UserOf(string typed)
        {
            if (string.IsNullOrWhiteSpace(typed)) return null;
            typed = typed.Trim();
            return !_names.ContainsKey(typed) && _users.TryGetValue(typed, out var user) ? user : typed;
        }
    }
}
