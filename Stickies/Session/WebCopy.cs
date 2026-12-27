using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Threading;
using Stickies.Core.Models;
using Stickies.Core.Store;
using Stickies.Core.Web;
using Stickies.Infrastructure;
using Stickies.UI.Mvvm;

namespace Stickies.Session
{
    public enum WebStage
    {
        /// <summary>This computer is not connected: nothing about the web is shown, except in the menu.</summary>
        Off,

        /// <summary>Connected; the folder's project is being looked up (or no folder is open).</summary>
        Looking,

        /// <summary>Connected, but nobody has said yet which project this folder is.</summary>
        ChooseProject,

        Copying,

        /// <summary>The web is away just now; it is tried again by itself.</summary>
        Waiting,

        /// <summary>The computer was disconnected on the web.</summary>
        Refused
    }

    /// <summary>
    /// The copy of the notes on the web, as the pane sees it: this computer's connection, which project the open folder belongs
    /// to, and the background copying (<see cref="WebSync"/>). The folder stays the original: everything here may fail or
    /// be missing without the notes noticing. Used on the UI thread, which never waits for a file or the network.
    /// </summary>
    public sealed class WebCopy : ObservableObject, IDisposable
    {
        private readonly Dispatcher _dispatcher;
        private readonly WebAccountStore _store;
        private readonly Func<string, string, IWebApi> _connect;
        private readonly WebSyncTiming _timing;
        private readonly string _user, _version;

        private WebAccount _account;
        private IWebApi _api;
        private MarkupFolder _folder;
        private IReadOnlyList<Issue> _notes;
        private WebLink _link;
        private WebSync _sync;
        private WebStage _stage;
        private bool _linkKnown, _refused, _disposed;
        private Guid? _linkedNow;

        /// <param name="connect">Makes the client for an address and its public key (replaceable for tests).</param>
        public WebCopy(Dispatcher dispatcher, WebAccountStore store, string user, string version,
            Func<string, string, IWebApi> connect = null, WebSyncTiming timing = null)
        {
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _user = user;
            _version = version;
            _connect = connect ?? ((address, key) => new WebApi(address, key));
            _timing = timing;
            Task.Run(() => _store.Load()).ContinueWith(t => OnUi(() =>
            {
                if (t.Status != TaskStatus.RanToCompletion || t.Result == null || _account != null) return;
                Use(t.Result);
            }));
        }

        public WebStage Stage { get => _stage; private set => Set(ref _stage, value); }

        /// <summary>What people call the place where the notes show up.</summary>
        public string ServiceName => string.IsNullOrWhiteSpace(_account?.ServiceName) ? "the web" : _account.ServiceName;
        public string Person => _account?.Person;
        public string FolderPath => _folder?.Root;
        public string ProjectName => _sync?.Project?.Name ?? _link?.Project?.Name;
        public DateTimeOffset? LastCopied => _sync?.LastSuccess;

        /// <summary>The project named in the folder before it was copied or renamed: the likely answer when asked again.</summary>
        public string EarlierProjectId => _link?.Project?.Id;

        private void OnUi(Action action) => _dispatcher.BeginInvoke(new Action(() => { if (!_disposed) action(); }));

        private void Use(WebAccount account)
        {
            _account = account;
            _api = account == null ? null : _connect(account.Address, account.PublicKey);
            _refused = false;
            Restart();
        }

        // ------------------------------------------------------------------ from the session

        /// <summary>The folder's notes are on the screen (again). <paramref name="savedHere"/>: the one this user just saved or deleted.</summary>
        public void NotesShown(MarkupFolder folder, IReadOnlyList<Issue> notes, string savedHere = null)
        {
            if (!string.Equals(_folder?.Root, folder.Root, StringComparison.OrdinalIgnoreCase)) FolderClosed();
            _folder = folder;
            _notes = notes;
            if (_account == null) return;
            if (savedHere != null) _sync?.Show(notes, savedHere);
            else LookForLink();
        }

        public void FolderClosed()
        {
            StopSync();
            _folder = null;
            _notes = null;
            _link = null;
            _linkedNow = null;
            _linkKnown = false;
            Refresh();
        }

        private void Restart()
        {
            StopSync();
            _link = null;
            _linkKnown = false;
            if (_account != null && _folder != null) LookForLink();
            Refresh();
        }

        /// <summary>Reads web.json off the UI thread: a colleague may have chosen the project, now or before.</summary>
        private void LookForLink()
        {
            var folder = _folder;
            var account = _account;
            Task.Run(() => WebLink.Load(folder)).ContinueWith(t => OnUi(() =>
            {
                if (!ReferenceEquals(folder, _folder) || !ReferenceEquals(account, _account) || t.Status != TaskStatus.RanToCompletion) return;
                Follow(t.Result);
            }));
        }

        private void Follow(WebLink link)
        {
            if (link != null && _linkedNow.HasValue && link.FolderId != _linkedNow) TakeBack(_linkedNow.Value);
            var same = _sync != null && link != null && link.FolderId == _link?.FolderId && link.Project.Id == _link.Project.Id;
            _link = link;
            _linkKnown = true;
            if (!same)
            {
                StopSync();
                if (link != null && link.IsOf(_folder)) StartSync(link.FolderId);
            }
            _sync?.Show(_notes);
            Refresh();
        }

        /// <summary>
        /// Two people chose the project at the same moment, and the shared folder kept the other one's answer: the cards made
        /// for ours would stand there twice.
        /// </summary>
        private void TakeBack(Guid folderId)
        {
            var api = _api;
            var key = _account.Key;
            _linkedNow = null;
            Task.Run(async () =>
            {
                try { await api.UnlinkAsync(key, folderId).ConfigureAwait(false); }
                catch (WebCopyException ex) { AppLog.Warn("Taking back a doubled web copy failed: " + ex.Message); }
            });
        }

        private void StartSync(Guid folderId)
        {
            var sync = new WebSync(_api, _account.Key, folderId, _folder, _version, _timing, null, AppLog.Warn);
            sync.Changed += OnSyncChanged;
            _sync = sync;
        }

        private void StopSync()
        {
            if (_sync == null) return;
            _sync.Changed -= OnSyncChanged;
            _sync.Dispose();
            _sync = null;
        }

        private void OnSyncChanged(object sender, EventArgs e) => OnUi(() => { if (ReferenceEquals(sender, _sync)) Refresh(); });

        private void Refresh()
        {
            Stage = _account == null ? WebStage.Off :
                _refused || _sync?.State == WebSyncState.Refused ? WebStage.Refused :
                _folder == null || !_linkKnown ? WebStage.Looking :
                _sync == null || _sync.State == WebSyncState.NotLinked ? WebStage.ChooseProject :
                _sync.State == WebSyncState.Waiting ? WebStage.Waiting : WebStage.Copying;
            RefreshAll();
        }

        // ------------------------------------------------------------------ what the user asks for (each may throw WebCopyException)

        /// <summary>Connects this computer with a pasted code.</summary>
        public async Task ConnectAsync(ConnectCode code)
        {
            var api = _connect(code.Address, code.PublicKey);
            var account = await Task.Run(async () =>
            {
                var made = await api.ConnectAsync(code.Code, Environment.MachineName, _user, _version).ConfigureAwait(false);
                var result = new WebAccount { Address = code.Address, PublicKey = code.PublicKey, ServiceName = code.ServiceName, Person = made.Person, Key = made.Key };
                _store.Save(result);
                return result;
            });
            if (!_disposed) Use(account);
        }

        /// <summary>Forgets the connection here, and tells the web when it can be reached.</summary>
        public async Task DisconnectAsync()
        {
            var account = _account;
            var api = _api;
            if (account == null) return;
            Use(null);
            await Task.Run(async () =>
            {
                _store.Delete();
                try { await api.DisconnectAsync(account.Key).ConfigureAwait(false); }
                catch (WebCopyException ex) { AppLog.Warn("Telling the web that this computer is disconnected failed: " + ex.Message); }
            });
        }

        public async Task<List<WebProject>> ProjectsAsync()
        {
            var api = _api;
            var account = _account;
            try
            {
                return await Task.Run(() => api.ProjectsAsync(account.Key));
            }
            catch (WebCopyException ex) when (ex.Fault == WebFault.Refused)
            {
                if (ReferenceEquals(account, _account)) { _refused = true; Refresh(); }
                throw;
            }
        }

        /// <summary>
        /// Says which project this folder's notes belong to, for everybody who uses the folder. Another choice for the same
        /// folder moves its cards; a folder that was copied from another project becomes one of its own.
        /// </summary>
        public async Task LinkAsync(WebProject project)
        {
            var folder = _folder;
            var api = _api;
            var account = _account;
            var known = _link;
            if (folder == null || account == null) return;
            var link = await Task.Run(async () =>
            {
                var before = WebLink.Load(folder) ?? known; // a colleague may have been faster
                var keep = before != null && (before.IsOf(folder) || before.Project.Id == project.Id);
                var made = new WebLink
                {
                    FolderId = keep ? before.FolderId : Guid.NewGuid(), FolderName = WebLink.NameOf(folder),
                    Project = new WebProject { Id = project.Id, Name = project.Name }, LinkedBy = _user, LinkedAt = Timestamp.ToSecond(DateTimeOffset.Now)
                };
                await api.LinkAsync(account.Key, made.FolderId, project.Id, made.FolderName).ConfigureAwait(false);
                made.Save(folder);
                return made;
            });
            if (_disposed || !ReferenceEquals(folder, _folder) || !ReferenceEquals(account, _account)) return;
            StopSync();
            _linkedNow = link.FolderId;
            Follow(link);
        }

        /// <summary>Takes this folder's cards off the web again. The notes stay in the folder.</summary>
        public async Task UnlinkAsync()
        {
            var folder = _folder;
            var api = _api;
            var key = _account?.Key;
            var link = _link;
            if (folder == null || link == null || key == null) return;
            StopSync(); // or it would find out by itself, and complain
            _linkedNow = null;
            try
            {
                await Task.Run(async () =>
                {
                    try { await api.UnlinkAsync(key, link.FolderId).ConfigureAwait(false); }
                    catch (WebCopyException ex) when (ex.Fault == WebFault.NotLinked) { } // gone already
                    WebLink.Delete(folder);
                });
            }
            finally
            {
                if (!_disposed && ReferenceEquals(folder, _folder)) Restart();
            }
        }

        public void Dispose()
        {
            _disposed = true;
            StopSync();
        }
    }
}
