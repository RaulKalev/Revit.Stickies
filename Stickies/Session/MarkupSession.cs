using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using Stickies.Core.Issues;
using Stickies.Core.Models;
using Stickies.Core.Store;
using Stickies.Infrastructure;
using Stickies.Overlay;
using Stickies.UI.Mvvm;

namespace Stickies.Session
{
    public enum SessionState
    {
        /// <summary>No project document is active.</summary>
        NoModel,

        /// <summary>A family document is active.</summary>
        Family,

        /// <summary>No <c>_stickies</c> folder found: the user creates or chooses one (asked once, then remembered).</summary>
        NeedsFolder,

        Connected,

        Error
    }

    /// <summary>
    /// The active model's markup: where its folder is, its issues (reloaded when anyone's file changes) and this user's
    /// local settings for it. No Revit API here – <see cref="Revit.DocumentTracker"/> feeds it plain data. File work
    /// runs off the UI thread; results and <see cref="Changed"/> arrive on the UI thread.
    /// </summary>
    public sealed class MarkupSession : ObservableObject, IDisposable
    {
        private readonly Dispatcher _dispatcher;
        private readonly LocalSettingsStore _settingsStore;
        private readonly OverlayState _overlay;
        private readonly Lazy<string> _myName;
        private MarkupWatcher _watcher;
        private System.Threading.Timer _compactTimer;
        private IssueStore _store;
        private int _loadGeneration;
        private bool _applyingSettings;

        private SessionState _state = SessionState.NoModel;
        private ActiveModel _model;
        private LocalSettings _settings;
        private string _settingsKey;
        private IReadOnlyList<Issue> _all = new Issue[0], _issues = new Issue[0];
        private IReadOnlyList<SkippedFile> _skipped = new SkippedFile[0];
        private string _error;
        private bool _modelFolderFound;

        /// <param name="me">The Windows user name notes are written under (default: whoever is signed in).</param>
        /// <param name="myName">Finds this user's real name; called off the UI thread, once.</param>
        /// <param name="web">The copy of the notes on the web, when there may be one.</param>
        public MarkupSession(Dispatcher dispatcher, OverlayState overlay, LocalSettingsStore settingsStore = null,
            string me = null, Func<string> myName = null, WebCopy web = null)
        {
            Web = web;
            Me = me ?? Environment.UserName;
            _myName = new Lazy<string>(myName ?? WindowsUser.RealName);
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            _overlay = overlay ?? throw new ArgumentNullException(nameof(overlay));
            _settingsStore = settingsStore ?? new LocalSettingsStore();
            _overlay.Changed += OnOverlayChanged;
        }

        /// <summary>Raised on the UI thread after the issue list was reloaded.</summary>
        public event EventHandler IssuesChanged;

        public SessionState State { get => _state; private set { if (Set(ref _state, value)) RefreshAll(); } }
        public ActiveModel Model => _model;
        public IssueStore Store => _store;
        public LocalSettings Settings => _settings;

        /// <summary>This user, as written in notes and comments.</summary>
        public string Me { get; }

        /// <summary>The copy of the notes on the web (null when this session has none).</summary>
        public WebCopy Web { get; }

        /// <summary>The project's people and their real names.</summary>
        public PeopleBook People { get; private set; } = PeopleBook.Empty;

        /// <summary>How many of this model's notes wait for this user (also shown on the ribbon).</summary>
        public int ForYouCount { get; private set; }

        /// <summary>The issues to show: this model's, and with <see cref="ShowOtherModels"/> also those of other models in the folder.</summary>
        public IReadOnlyList<Issue> Issues => _issues;

        /// <summary>Every issue in the folder (numbers run through all of them).</summary>
        public IReadOnlyList<Issue> AllIssues => _all;
        public IReadOnlyList<SkippedFile> Skipped => _skipped;

        public string ModelTitle => _model?.Title;
        public string FolderPath => _store?.Folder.Root;
        public string ProposedFolder => MarkupFolder.NextToModel(_model?.ModelPath);

        /// <summary>The model is in a folder this computer can reach (a central model's folder may be on someone else's).</summary>
        public bool CanCreateNextToModel => ProposedFolder != null && _modelFolderFound;

        /// <summary>Why the notes cannot be kept next to the model, or null when they can.</summary>
        public string WhyNotNextToModel =>
            _model == null || CanCreateNextToModel ? null :
            ProposedFolder == null ? "This model is not in a folder: it is not saved yet, or it is a cloud or server model. Choose the project's shared folder, the same one your colleagues use." :
            "The model's folder cannot be reached from this computer:" + Environment.NewLine + Path.GetDirectoryName(ProposedFolder) + Environment.NewLine +
            "Choose the project's shared folder, the same one your colleagues use.";
        public string ErrorMessage => _error;

        public bool IsNoModel => State == SessionState.NoModel;
        public bool IsFamily => State == SessionState.Family;
        public bool NeedsFolder => State == SessionState.NeedsFolder;
        public bool IsConnected => State == SessionState.Connected;
        public bool HasError => State == SessionState.Error;

        public int IssueCount => _issues.Count;
        public bool HasIssues => _issues.Count > 0;

        /// <summary>
        /// What is in the folder but not in the list, in words: second versions made by Dropbox and unreadable files. Files
        /// that are nobody's notes (desktop.ini and the like) are not worth a line.
        /// </summary>
        public string SkippedSummary
        {
            get
            {
                var copies = _skipped.Count(s => s.IsCopy);
                var unreadable = SkippedNotes.Count() - copies;
                var parts = new List<string>();
                if (copies > 0) parts.Add(copies == 1 ? "Two people changed one note at once. One version is not shown." : copies + " second versions of notes are not shown: two people changed them at once.");
                if (unreadable > 0) parts.Add(unreadable == 1 ? "1 note file could not be read." : unreadable + " note files could not be read.");
                return parts.Count == 0 ? null : string.Join(" ", parts);
            }
        }

        public string SkippedDetails => string.Join(Environment.NewLine, SkippedNotes.Select(s => Path.GetFileName(s.Path) + " – " + s.Reason));

        private IEnumerable<SkippedFile> SkippedNotes => _skipped.Where(s => s.IsCopy || s.Path.EndsWith(".json", StringComparison.OrdinalIgnoreCase));

        // ------------------------------------------------------------------ other models in the same folder

        /// <summary>The open model, as written in new issues.</summary>
        public IssueModel CurrentModel => _model == null ? null : new IssueModel { Guid = _model.ModelGuid, Name = _model.Name };

        /// <summary>"2 notes in this folder belong to another model: P123_EL", or null when every note is this model's.</summary>
        public string OtherModelsText
        {
            get
            {
                var others = _all.Where(i => i.IsOtherModel).ToList();
                if (others.Count == 0) return null;
                var names = others.Select(i => i.Model?.Name).Where(n => !string.IsNullOrEmpty(n)).Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
                return (others.Count == 1 ? "1 note in this folder belongs" : others.Count + " notes in this folder belong") + " to " +
                       (names.Count == 1 ? "another model: " + names[0] : names.Count == 0 ? "another model" : "other models: " + string.Join(", ", names));
            }
        }

        public bool ShowOtherModels
        {
            get => _settings?.ShowOtherModels ?? false;
            set
            {
                if (_settings == null || _settings.ShowOtherModels == value) return;
                _settings.ShowOtherModels = value;
                SaveSettings();
                SetIssues(_all);
                RefreshAll();
                IssuesChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        private void SetIssues(IReadOnlyList<Issue> all)
        {
            _all = all;
            _issues = ShowOtherModels ? all : all.Where(i => !i.IsOtherModel).ToList();
            ForYouCount = _issues.Count(i => IssueQuery.NeedsUser(i, Me));
        }

        private static void MarkOtherModels(IEnumerable<Issue> issues, IssueModel open, string modelPath)
        {
            var folder = string.IsNullOrEmpty(modelPath) ? null : Path.GetDirectoryName(modelPath);
            var known = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (var issue in issues)
                issue.IsOtherModel = IssueModel.IsOther(issue.Model, open, name =>
                {
                    if (folder == null) return false;
                    if (!known.TryGetValue(name, out var exists)) known[name] = exists = File.Exists(Path.Combine(folder, Path.GetFileName(name) + ".rvt"));
                    return exists;
                });
        }

        // ------------------------------------------------------------------ model

        /// <summary>The active document changed (null = none).</summary>
        public void SetModel(ActiveModel model)
        {
            Disconnect();
            // The first save of a new model: the folder chosen while it had no file stays its folder.
            var firstSave = model != null && model.SavedAs && _model != null && string.IsNullOrWhiteSpace(_model.Location) ? _settings : null;
            _model = model;
            _settings = null;
            _settingsKey = null;
            _error = null;

            if (model == null) State = SessionState.NoModel;
            else if (model.IsFamily) State = SessionState.Family;
            else if (string.IsNullOrWhiteSpace(model.ModelGuid)) Fail("This model has no project information to identify it.");
            else
            {
                LoadSettings(model, firstSave);
                ApplyOverlaySetting();

                var root = MarkupFolder.Resolve(_settings.MarkupFolder, model.ModelPath);
                if (root != null && _settings.MarkupFolder != null &&
                    !string.Equals(root, Path.GetFullPath(_settings.MarkupFolder), StringComparison.OrdinalIgnoreCase))
                {
                    _settings.MarkupFolder = root; // an old _markup folder was renamed to _stickies
                    SaveSettings();
                }
                _modelFolderFound = root == null && ProposedFolder != null && Directory.Exists(Path.GetDirectoryName(ProposedFolder));
                if (root == null) State = SessionState.NeedsFolder;
                else Connect(root);
            }
            RefreshAll(); // the state may be unchanged while the model and folder are not
        }

        /// <summary>
        /// This user's settings for the project. Up to 0.2 they were kept by the model's guid alone, which every project
        /// made from the same template shares: such settings are still used, but the folder in them only when it is
        /// certainly this project's. Otherwise the user is asked for the folder once more.
        /// </summary>
        private void LoadSettings(ActiveModel model, LocalSettings firstSave)
        {
            _settingsKey = LocalSettingsStore.KeyFor(model.ModelGuid, model.Location);
            if (firstSave != null)
            {
                _settings = firstSave;
                SaveSettings();
            }
            else if (_settingsStore.Exists(_settingsKey)) _settings = _settingsStore.Load(_settingsKey);
            else
            {
                _settings = _settingsStore.Load(model.ModelGuid);
                if (_settings.MarkupFolder != null)
                {
                    if (WasSetUpFor(model, _settings.MarkupFolder)) SaveSettings();
                    else
                    {
                        AppLog.Info("Not using " + _settings.MarkupFolder + ": it may belong to another project from the same template.");
                        _settings.MarkupFolder = null;
                    }
                }
            }
            // A model that was never saved cannot be told apart from the next one made from the same template.
            if (string.IsNullOrWhiteSpace(model.Location)) _settings.MarkupFolder = null;
        }

        private static bool WasSetUpFor(ActiveModel model, string rememberedFolder)
        {
            try
            {
                var root = MarkupFolder.Resolve(rememberedFolder, null);
                var project = root == null ? null : new IssueStore(new MarkupFolder(root)).ReadProject();
                return project != null && project.ModelGuid == model.ModelGuid &&
                       (string.Equals(project.ProjectName, model.Title, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(project.ProjectName, model.Name, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception ex)
            {
                AppLog.Warn("Checking the remembered Stickies folder failed: " + ex.Message);
                return false;
            }
        }

        /// <summary>Creates <c>_stickies</c> next to the model (central) file and uses it.</summary>
        public void CreateNextToModel()
        {
            if (!CanCreateNextToModel) return;
            UseFolder(ProposedFolder, remember: false);
        }

        /// <summary>Uses a folder the user picked (the project folder or a <c>_stickies</c> folder) and remembers it.</summary>
        public void UseFolder(string picked) => UseFolder(MarkupFolder.FromPickedFolder(picked), remember: true);

        private void UseFolder(string root, bool remember)
        {
            if (_model == null || _settings == null) return;
            try
            {
                new IssueStore(new MarkupFolder(root)).Initialize(new MarkupProject { ModelGuid = _model.ModelGuid, ProjectName = _model.Title });
                _settings.MarkupFolder = remember ? root : null;
                SaveSettings();
                Disconnect();
                Connect(root);
                RefreshAll();
            }
            catch (Exception ex)
            {
                AppLog.Error("Setting up the Stickies folder failed: " + root, ex);
                Fail("The folder " + root + " could not be set up: " + ex.Message);
            }
        }

        // ------------------------------------------------------------------ connection

        private void Connect(string root)
        {
            try
            {
                var folder = new MarkupFolder(root);
                _store = new IssueStore(folder);
                var project = _store.ReadProject();
                if (project != null && !string.IsNullOrEmpty(project.ModelGuid) && project.ModelGuid != _model.ModelGuid)
                    AppLog.Warn("Stickies folder " + root + " was set up for another model (" + project.ModelGuid + ").");

                _watcher = new MarkupWatcher(folder);
                StartCompaction(_store);
                _watcher.Changed += (s, e) => _dispatcher.BeginInvoke(new Action(Reload));
                State = SessionState.Connected;
                Reload();
                RegisterMe(_store);
            }
            catch (Exception ex)
            {
                AppLog.Error("Opening the Stickies folder failed: " + root, ex);
                Fail("The folder " + root + " could not be opened: " + ex.Message);
            }
        }

        private void Disconnect()
        {
            _loadGeneration++;
            _compactTimer?.Dispose();
            _compactTimer = null;
            _watcher?.Dispose();
            _watcher = null;
            _store = null;
            SetIssues(new Issue[0]);
            People = PeopleBook.Empty;
            _skipped = new SkippedFile[0];
            Web?.FolderClosed();
        }

        /// <summary>
        /// Adds this user to the project's people, so that colleagues see and can pick their real name. Nothing waits for it.
        /// </summary>
        private void RegisterMe(IssueStore store)
        {
            Task.Run(() =>
            {
                try
                {
                    if (new PeopleStore(store.Folder).Register(Me, _myName.Value))
                        _dispatcher.BeginInvoke(new Action(() => { if (ReferenceEquals(store, _store)) Reload(); }));
                }
                catch (Exception ex)
                {
                    AppLog.Warn("Adding this user to the project's people failed: " + ex.Message);
                }
            });
        }

        /// <summary>Reads <c>active/</c> again (off the UI thread); the newest request wins.</summary>
        public void Reload()
        {
            var store = _store;
            if (store == null) return;
            var generation = ++_loadGeneration;
            var open = CurrentModel;
            var modelPath = _model?.ModelPath;
            Task.Run(() =>
            {
                var loaded = store.LoadAll();
                MarkOtherModels(loaded.Issues, open, modelPath);
                var people = new PeopleBook(new PeopleStore(store.Folder).Load());
                // Someone typed a colleague's real name: the note is that colleague's all the same.
                foreach (var issue in loaded.Issues) issue.Assignee = people.UserOf(issue.Assignee);
                return new { loaded.Issues, loaded.Skipped, People = people };
            }).ContinueWith(t => _dispatcher.BeginInvoke(new Action(() =>
            {
                if (generation != _loadGeneration) return; // a newer load or another model took over
                if (t.IsFaulted)
                {
                    AppLog.Error("Loading issues failed", t.Exception?.GetBaseException());
                    return;
                }
                People = t.Result.People;
                SetIssues(t.Result.Issues);
                _skipped = t.Result.Skipped;
                foreach (var s in _skipped) AppLog.Warn("Skipped " + s.Path + ": " + s.Reason);
                RefreshAll();
                IssuesChanged?.Invoke(this, EventArgs.Empty);
                Web?.NotesShown(store.Folder, _all); // last: the list is on the screen, and nothing waits for the web
            })));
        }

        /// <summary>
        /// Saves an issue off the UI thread. With <paramref name="expectedModified"/> a colleague's newer edit is never
        /// overwritten (<see cref="SaveOutcome.Conflict"/>). The list shows the change at once; the watcher confirms it.
        /// </summary>
        public async Task<SaveOutcome> SaveAsync(Issue issue, DateTimeOffset? expectedModified)
        {
            var store = _store ?? throw new InvalidOperationException("No Stickies folder is connected.");
            var outcome = await Task.Run(() => store.Save(issue, expectedModified));
            if (outcome == SaveOutcome.Saved && ReferenceEquals(store, _store))
            {
                issue.IsOtherModel = _all.Any(i => i.Id == issue.Id && i.IsOtherModel);
                Saved(issue);
            }
            return outcome;
        }

        private void Saved(Issue issue)
        {
            SetIssues(_all.Where(i => i.Id != issue.Id).Concat(new[] { issue }).ToList());
            RefreshAll();
            IssuesChanged?.Invoke(this, EventArgs.Empty);
            Web?.NotesShown(_store.Folder, _all, issue.Id);
        }

        /// <summary>Brings back an issue that was just deleted.</summary>
        public async Task RestoreAsync(Issue issue)
        {
            var store = _store ?? throw new InvalidOperationException("No Stickies folder is connected.");
            await Task.Run(() => store.Restore(issue, DateTimeOffset.Now));
            if (ReferenceEquals(store, _store)) Saved(issue);
        }

        /// <summary>Deletes an issue, unless somebody changed it since (<see cref="SaveOutcome.Conflict"/>).</summary>
        public async Task<SaveOutcome> DeleteAsync(Issue issue)
        {
            var store = _store ?? throw new InvalidOperationException("No Stickies folder is connected.");
            var outcome = await Task.Run(() => store.Delete(issue.Id, issue.Modified));
            if (outcome == SaveOutcome.Saved && ReferenceEquals(store, _store))
            {
                SetIssues(_all.Where(i => i.Id != issue.Id).ToList());
                RefreshAll();
                IssuesChanged?.Invoke(this, EventArgs.Empty);
                Web?.NotesShown(store.Folder, _all, issue.Id);
            }
            return outcome;
        }

        /// <summary>The stored version of an issue, read fresh from its file (null when it is gone).</summary>
        public Task<Issue> LoadLatestAsync(string id)
        {
            var store = _store;
            var isOther = _all.Any(i => i.Id == id && i.IsOtherModel);
            return store == null ? Task.FromResult<Issue>(null) : Task.Run(() =>
            {
                var issue = store.Load(id);
                if (issue != null) issue.IsOtherModel = isOther;
                return issue;
            });
        }

        // ------------------------------------------------------------------ archiving

        /// <summary>How soon after connecting, and how often after that, done issues are archived.</summary>
        public static TimeSpan CompactFirst { get; set; } = TimeSpan.FromMinutes(1);
        public static TimeSpan CompactEvery { get; set; } = TimeSpan.FromHours(1);

        /// <summary>
        /// Archives done issues in the background (file work only, no Revit API): a minute after connecting, then once an
        /// hour. Only one session at a time does it (see <see cref="Compactor"/>).
        /// </summary>
        private void StartCompaction(IssueStore store)
        {
            _compactTimer?.Dispose();
            _compactTimer = new System.Threading.Timer(_ =>
            {
                try
                {
                    var result = new Compactor(store, Environment.UserName).Run();
                    if (!result.Ran) AppLog.Info("Archiving skipped: " + result.SkippedReason);
                    else if (result.Archived > 0)
                    {
                        AppLog.Info("Archived " + result.Archived + " done issue(s) in " + store.Folder.ArchiveDir);
                        _dispatcher.BeginInvoke(new Action(() => { if (ReferenceEquals(store, _store)) Reload(); }));
                    }
                }
                catch (Exception ex)
                {
                    AppLog.Error("Archiving failed", ex);
                }
            }, null, CompactFirst, CompactEvery);
        }

        private void Fail(string message)
        {
            _error = message;
            State = SessionState.Error;
            OnPropertyChanged(nameof(ErrorMessage));
        }

        // ------------------------------------------------------------------ local settings

        private void ApplyOverlaySetting()
        {
            _applyingSettings = true;
            try
            {
                _overlay.IsVisible = _settings.OverlayVisible;
                _overlay.ShowCards = _settings.ShowCards;
            }
            finally { _applyingSettings = false; }
        }

        private void OnOverlayChanged(object sender, EventArgs e)
        {
            if (_applyingSettings || _settings == null) return;
            _settings.OverlayVisible = _overlay.IsVisible;
            _settings.ShowCards = _overlay.ShowCards;
            SaveSettings();
        }

        public void SaveSettings()
        {
            if (_settings == null || _settingsKey == null) return;
            try { _settingsStore.Save(_settingsKey, _settings); }
            catch (Exception ex) { AppLog.Error("Saving local settings failed", ex); }
        }

        public void Dispose()
        {
            _overlay.Changed -= OnOverlayChanged;
            Disconnect();
            Web?.Dispose();
        }
    }
}
