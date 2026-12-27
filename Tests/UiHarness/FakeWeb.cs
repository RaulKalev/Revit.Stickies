using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Stickies.Core.Models;
using Stickies.Core.Web;

namespace Stickies.UiHarness
{
    /// <summary>Answers for the web page: remembers what it was sent, can be away, and can take the computer's key back.</summary>
    internal sealed class FakeWeb : IWebApi
    {
        public const string Service = "Taskboard", Code = "one-time";

        public readonly Dictionary<string, Issue> Notes = new Dictionary<string, Issue>();
        public readonly Dictionary<string, long> Deleted = new Dictionary<string, long>();
        public readonly Dictionary<Guid, WebProject> Links = new Dictionary<Guid, WebProject>();
        public readonly List<WebProject> Projects = new List<WebProject>();
        public string Key;
        public bool IsAway;
        public TimeSpan Slow = TimeSpan.FromMilliseconds(20);
        private bool _codeUsed;

        public static string CodeText => new ConnectCode { Address = "https://taskboard.example/rpc/", PublicKey = "public", Code = Code, ServiceName = Service }.ToString();

        private async Task<T> Answer<T>(string key, Func<T> make, bool anyone = false)
        {
            await Task.Delay(Slow).ConfigureAwait(false);
            lock (this)
            {
                if (IsAway) throw new WebCopyException(WebFault.Unreachable, "no network");
                if (!anyone && (Key == null || key != Key)) throw new WebCopyException(WebFault.Refused, "unknown computer");
                return make();
            }
        }

        private T In<T>(Guid folder, Func<T> make) => Links.ContainsKey(folder) ? make() : throw new WebCopyException(WebFault.NotLinked, "not linked");

        public Task<WebConnection> ConnectAsync(string code, string computer, string windowsUser, string version) => Answer(null, () =>
        {
            if (code != Code || _codeUsed) throw new WebCopyException(WebFault.Refused, "used");
            _codeUsed = true;
            Key = "key-of-" + windowsUser;
            return new WebConnection { Key = Key, Person = "Raul Saar" };
        }, true);

        public Task DisconnectAsync(string key) => Answer(key, () => Key = null);
        public Task<List<WebProject>> ProjectsAsync(string key) => Answer(key, () => Projects.ToList());

        public Task<WebState> LinkAsync(string key, Guid folder, string project, string name) => Answer(key, () =>
        {
            Links[folder] = Projects.First(p => p.Id == project);
            return State(folder);
        });

        public Task UnlinkAsync(string key, Guid folder) => Answer(key, () => In(folder, () => { Links.Remove(folder); Notes.Clear(); return true; }));
        public Task<WebState> StateAsync(string key, Guid folder, string version) => Answer(key, () => In(folder, () => State(folder)));

        private WebState State(Guid folder) => new WebState
        {
            Project = Links[folder], Notes = Notes.ToDictionary(n => n.Key, n => n.Value.Modified.ToUnixTimeSeconds()), Deleted = new Dictionary<string, long>(Deleted)
        };

        public Task<WebPushResult> PushAsync(string key, Guid folder, IReadOnlyList<Issue> notes, IReadOnlyDictionary<string, string> people, IReadOnlyList<DeletedNote> deleted) =>
            Answer(key, () => In(folder, () =>
            {
                foreach (var note in notes) { Notes[note.Id] = note; Deleted.Remove(note.Id); }
                foreach (var note in deleted) { Notes.Remove(note.Id); Deleted[note.Id] = note.At.ToUnixTimeSeconds(); }
                return new WebPushResult { Changed = notes.Count + deleted.Count };
            }));
    }
}
