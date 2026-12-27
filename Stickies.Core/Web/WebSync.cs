using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Stickies.Core.Models;
using Stickies.Core.Store;

namespace Stickies.Core.Web
{
    public enum WebSyncState
    {
        /// <summary>Has not talked to the web yet.</summary>
        Starting,

        /// <summary>The web has everything the folder has.</summary>
        UpToDate,

        /// <summary>The web cannot be reached just now; it is tried again by itself.</summary>
        Waiting,

        /// <summary>This computer's key no longer works.</summary>
        Refused,

        /// <summary>The folder's link was removed on the web.</summary>
        NotLinked
    }

    /// <summary>How long things wait. Nobody waits for any of it: it all happens in the background.</summary>
    public sealed class WebSyncTiming
    {
        /// <summary>After the folder's notes are on the screen.</summary>
        public TimeSpan First { get; set; } = TimeSpan.FromSeconds(3);

        /// <summary>After a change made here: several quick ones go together.</summary>
        public TimeSpan Own { get; set; } = TimeSpan.FromSeconds(2);

        /// <summary>After a colleague's change: their own computer probably sends it, so theirs goes first.</summary>
        public TimeSpan Others { get; set; } = TimeSpan.FromSeconds(20);

        /// <summary>Added to <see cref="Others"/> by chance, so that ten computers do not all ask at once.</summary>
        public TimeSpan OthersSpread { get; set; } = TimeSpan.FromSeconds(15);

        /// <summary>After each failure in a row; the last one repeats.</summary>
        public TimeSpan[] Retry { get; set; } =
        {
            TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10)
        };
    }

    /// <summary>
    /// Keeps the web copy of one folder up to date, for as long as the folder is open. It only ever reads the notes it is
    /// given and sends what the web lacks (<see cref="SyncPlan"/>); nothing in Revit waits for it, and when the web is away
    /// it simply tries again. Everything runs on thread-pool threads, one step at a time; <see cref="Changed"/> is raised
    /// there too.
    /// </summary>
    public sealed class WebSync : IDisposable
    {
        public const int BatchSize = 50;

        /// <summary>Older than this, what the web had is asked again before a colleague's change is sent.</summary>
        private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(5);

        private readonly IWebApi _api;
        private readonly string _key, _version;
        private readonly Guid _folderId;
        private readonly MarkupFolder _folder;
        private readonly WebSyncTiming _timing;
        private readonly Func<DateTimeOffset> _clock;
        private readonly Action<string> _log;
        private readonly Timer _timer;
        private readonly object _lock = new object();

        // Guarded by _lock.
        private IReadOnlyList<Issue> _notes;
        private readonly HashSet<string> _savedHere = new HashSet<string>();
        private DateTimeOffset? _due;
        private bool _running, _disposed;
        private int _failures;

        // Only the running step touches these.
        private WebState _web;
        private DateTimeOffset _webAt;
        private Dictionary<string, string> _people = new Dictionary<string, string>();
        private readonly Dictionary<string, long> _failed = new Dictionary<string, long>();

        public WebSync(IWebApi api, string key, Guid folderId, MarkupFolder folder, string version = null,
            WebSyncTiming timing = null, Func<DateTimeOffset> clock = null, Action<string> log = null)
        {
            _api = api ?? throw new ArgumentNullException(nameof(api));
            _folder = folder ?? throw new ArgumentNullException(nameof(folder));
            _key = key;
            _folderId = folderId;
            _version = version;
            _timing = timing ?? new WebSyncTiming();
            _clock = clock ?? (() => DateTimeOffset.Now);
            _log = log ?? (_ => { });
            _timer = new Timer(_ => Step(), null, Timeout.Infinite, Timeout.Infinite);
        }

        /// <summary>Raised on a thread-pool thread when <see cref="State"/> or <see cref="LastSuccess"/> changed.</summary>
        public event EventHandler Changed;

        public WebSyncState State { get; private set; } = WebSyncState.Starting;
        public DateTimeOffset? LastSuccess { get; private set; }

        /// <summary>The project's name as the web has it now.</summary>
        public WebProject Project { get; private set; }

        /// <summary>The folder's notes as they are now. Cheap: called on the UI thread every time the list is loaded.</summary>
        /// <param name="savedHere">The note this user has just saved or deleted, when that is why.</param>
        public void Show(IReadOnlyList<Issue> notes, string savedHere = null)
        {
            lock (_lock)
            {
                if (_disposed || State == WebSyncState.Refused || State == WebSyncState.NotLinked) return;
                var first = _notes == null;
                _notes = notes;
                if (savedHere != null) _savedHere.Add(savedHere);
                Schedule(first ? _timing.First : savedHere != null ? _timing.Own :
                    _failures > 0 ? RetryAfter() : _timing.Others + TimeSpan.FromMilliseconds(Chance(_timing.OthersSpread.TotalMilliseconds)));
            }
        }

        private static readonly Random Random = new Random();

        private static double Chance(double max)
        {
            lock (Random) return Random.NextDouble() * max;
        }

        private TimeSpan RetryAfter() => _timing.Retry[Math.Min(_failures, _timing.Retry.Length) - 1];

        /// <summary>The next step comes after this long, or earlier when it already should. Call inside the lock.</summary>
        private void Schedule(TimeSpan delay)
        {
            var due = _clock() + delay;
            if (_due.HasValue && _due.Value <= due) return;
            _due = due;
            if (!_running) _timer.Change(delay, Timeout.InfiniteTimeSpan);
        }

        private async void Step()
        {
            IReadOnlyList<Issue> notes;
            HashSet<string> savedHere;
            lock (_lock)
            {
                if (_disposed || _running) return;
                _running = true;
                _due = null;
                notes = _notes;
                savedHere = new HashSet<string>(_savedHere);
            }

            var state = WebSyncState.UpToDate;
            try
            {
                await Send(notes, savedHere).ConfigureAwait(false);
            }
            catch (WebCopyException ex)
            {
                state = ex.Fault == WebFault.Refused ? WebSyncState.Refused : ex.Fault == WebFault.NotLinked ? WebSyncState.NotLinked : WebSyncState.Waiting;
                _log("Copying the notes to the web stopped (" + ex.Fault + "): " + ex.Message);
            }
            catch (Exception ex)
            {
                state = WebSyncState.Waiting;
                _log("Copying the notes to the web failed: " + ex.GetType().Name + ": " + ex.Message);
            }

            lock (_lock)
            {
                _running = false;
                if (_disposed) return;
                State = state;
                if (state == WebSyncState.UpToDate)
                {
                    _failures = 0;
                    LastSuccess = _clock();
                    _savedHere.ExceptWith(savedHere);
                }
                else if (state == WebSyncState.Waiting)
                {
                    _web = null; // what arrived is not certain: ask first
                    _failures++;
                    _due = null;
                    Schedule(RetryAfter());
                }
                // Changed while this step ran.
                if (_due.HasValue && state != WebSyncState.Refused && state != WebSyncState.NotLinked)
                {
                    var wait = _due.Value - _clock();
                    _timer.Change(wait > TimeSpan.Zero ? wait : TimeSpan.Zero, Timeout.InfiniteTimeSpan);
                }
            }
            Changed?.Invoke(this, EventArgs.Empty);
        }

        private async Task Send(IReadOnlyList<Issue> notes, ICollection<string> savedHere)
        {
            var deletions = new DeletedNotes(_folder);
            var deleted = deletions.Load();
            if (_web == null) await Ask().ConfigureAwait(false);
            var plan = SyncPlan.Make(notes, deleted, _web);
            // A colleague's own computer has probably sent it by now.
            if ((plan.Notes.Any(n => !savedHere.Contains(n.Id)) || plan.Deleted.Any(d => !savedHere.Contains(d.Id))) && _clock() - _webAt > Fresh)
            {
                await Ask().ConfigureAwait(false);
                plan = SyncPlan.Make(notes, deleted, _web);
            }
            // What the web could not take is not offered again until it has changed.
            plan.Notes.RemoveAll(n => _failed.TryGetValue(n.Id, out var modified) && modified == n.Modified.ToUnixTimeSeconds());

            var people = new PeopleStore(_folder).Load().Where(p => !string.IsNullOrWhiteSpace(p.Name))
                .GroupBy(p => p.User.Trim(), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Name.Trim());
            var newPeople = people.Where(p => !_people.TryGetValue(p.Key, out var name) || name != p.Value).ToDictionary(p => p.Key, p => p.Value);

            var left = _web.Left;
            var none = new Issue[0];
            for (var i = 0; i < plan.Notes.Count || i < plan.Deleted.Count || newPeople.Count > 0; i += BatchSize)
            {
                var some = i < plan.Notes.Count ? plan.Notes.GetRange(i, Math.Min(BatchSize, plan.Notes.Count - i)) : (IReadOnlyList<Issue>)none;
                var gone = plan.Deleted.Skip(i).Take(BatchSize).ToList();
                var result = await _api.PushAsync(_key, _folderId, some, newPeople, gone).ConfigureAwait(false);
                foreach (var note in some)
                {
                    _web.Notes[note.Id] = note.Modified.ToUnixTimeSeconds();
                    _web.Deleted.Remove(note.Id);
                    _failed.Remove(note.Id);
                }
                foreach (var note in gone)
                {
                    _web.Notes.Remove(note.Id);
                    _web.Deleted[note.Id] = note.At.ToUnixTimeSeconds();
                }
                foreach (var failure in result.Failed)
                {
                    _log("The web could not take the note " + failure.Id + ": " + failure.Error);
                    var note = some.FirstOrDefault(n => n.Id == failure.Id);
                    if (note != null) _failed[note.Id] = note.Modified.ToUnixTimeSeconds();
                }
                if (newPeople.Count > 0) _people = people;
                newPeople = new Dictionary<string, string>();
                left = result.Left;
                if (IsDisposed) return;
            }
            // Cards of people the web has come to know since: it does a hundred at a time.
            for (var before = int.MaxValue; left > 0 && left < before && !IsDisposed;)
            {
                before = left;
                left = (await _api.PushAsync(_key, _folderId, none, newPeople, new DeletedNote[0]).ConfigureAwait(false)).Left;
            }
            deletions.Prune(_clock());
        }

        private async Task Ask()
        {
            _web = await _api.StateAsync(_key, _folderId, _version).ConfigureAwait(false);
            _webAt = _clock();
            if (_web.Project != null) Project = _web.Project;
        }

        private bool IsDisposed { get { lock (_lock) return _disposed; } }

        /// <summary>Stops at once; a call under way finishes on its own and nothing hears of it.</summary>
        public void Dispose()
        {
            lock (_lock)
            {
                _disposed = true;
                _timer.Dispose();
            }
        }
    }
}
