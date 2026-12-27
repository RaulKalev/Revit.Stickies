using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Stickies.Core.Web;
using Stickies.Infrastructure;
using Stickies.Session;
using Stickies.UI.Mvvm;

namespace Stickies.UI.ViewModels
{
    /// <summary>
    /// The card about the notes' copy on the web, opened from the menu: connecting this computer, choosing the project, and how
    /// it is going. Below the list only one quiet line of it shows. Nothing here ever stands in the way of the notes.
    /// </summary>
    public sealed class WebCardViewModel : ObservableObject
    {
        private readonly WebCopy _web;
        private readonly Func<string[]> _namesHere;
        private readonly Func<DateTimeOffset> _clock;
        private readonly HashSet<string> _notNow = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private bool _isOpen, _isBusy, _choosing, _stopping;
        private string _code, _error, _askedFor;
        private IReadOnlyList<WebProject> _projects = new WebProject[0];
        private WebProject _project;

        /// <param name="namesHere">The folder's path and the model's name, to guess the project by.</param>
        public WebCardViewModel(WebCopy web, Func<string[]> namesHere, Func<DateTimeOffset> clock)
        {
            _web = web;
            _namesHere = namesHere;
            _clock = clock;
            ConnectCommand = new RelayCommand(() => Do(Connect), () => !_isBusy && !string.IsNullOrWhiteSpace(_code));
            LinkCommand = new RelayCommand(() => Do(Link), () => !_isBusy && _project != null);
            ChooseCommand = new RelayCommand(() => { IsOpen = true; Choosing(true); }, () => !_isBusy);
            StopCommand = new RelayCommand(() => { _stopping = true; RefreshAll(); }, () => !_isBusy);
            KeepCommand = new RelayCommand(() => { _stopping = false; RefreshAll(); });
            ConfirmStopCommand = new RelayCommand(() => Do(Stop), () => !_isBusy);
            DisconnectCommand = new RelayCommand(() => Do(Disconnect), () => !_isBusy);
            CloseCommand = new RelayCommand(() =>
            {
                if (_choosing && _web.Stage != WebStage.ChooseProject) Choosing(false); // back to how it was
                else IsOpen = false;
            });
            OpenCommand = new RelayCommand(() => IsOpen = true);
            NotNowCommand = new RelayCommand(() =>
            {
                _notNow.Add(_web.FolderPath ?? "");
                IsOpen = false;
                RefreshAll();
            });
            if (_web != null) _web.PropertyChanged += OnWebChanged;
        }

        public ICommand ConnectCommand { get; }
        public ICommand LinkCommand { get; }
        public ICommand ChooseCommand { get; }
        public ICommand StopCommand { get; }
        public ICommand KeepCommand { get; }
        public ICommand ConfirmStopCommand { get; }
        public ICommand DisconnectCommand { get; }
        public ICommand CloseCommand { get; }
        public ICommand OpenCommand { get; }
        public ICommand NotNowCommand { get; }

        /// <summary>This Stickies can have a web copy at all.</summary>
        public bool IsPossible => _web != null;

        public bool IsOpen
        {
            get => _isOpen;
            set
            {
                if (_web == null || _isOpen == value) return;
                _isOpen = value;
                _error = null;
                _stopping = false;
                _choosing = value && _web.Stage == WebStage.ChooseProject;
                _askedFor = null;
                if (!value) _code = null;
                AskForProjects();
                RefreshAll();
            }
        }

        // ------------------------------------------------------------------ what the card shows: one of these at a time

        private bool NeedsCode => _web != null && (_web.Stage == WebStage.Off || _web.Stage == WebStage.Refused);
        public bool ShowsCode => _isOpen && NeedsCode;
        public bool ShowsChoice => _isOpen && !NeedsCode && _choosing;
        public bool ShowsStop => _isOpen && !NeedsCode && !_choosing && _stopping;
        public bool ShowsState => _isOpen && !NeedsCode && !_choosing && !_stopping;

        private string Service => _web?.ServiceName ?? "the web";

        public string MenuText => _web == null || _web.Stage == WebStage.Off ? "Show notes on the web…" : "Notes in " + Service + "…";

        public string Title =>
            _web == null ? null :
            _web.Stage == WebStage.Refused ? "Connect to " + Service + " again" :
            _web.Stage == WebStage.Off ? "Show notes on the web" :
            _choosing ? "Which project is this?" : "Notes in " + Service;

        public string Text
        {
            get
            {
                if (_web == null) return null;
                if (_web.Stage == WebStage.Off) return "People without Revit can see these notes on your company's web page. Get a code from your account there and paste it here. This is done once on each computer.";
                if (_web.Stage == WebStage.Refused) return "This computer was disconnected there. Get a new code from your account and paste it here. The notes in the folder are not affected.";
                if (_choosing)
                    return _web.Stage == WebStage.ChooseProject && _web.ProjectName != null
                        ? "The folder was copied or renamed after " + _web.ProjectName + " was chosen. Which project do its notes belong to now?"
                        : "Every note in this folder shows up as a card in that project in " + Service + ". You choose for everyone who uses the folder.";
                if (_stopping) return "The cards disappear from " + Service + " for everyone, with what was added to them there. The notes stay here.";
                return _web.Stage == WebStage.Waiting
                    ? Service + " cannot be reached just now. New notes go there by themselves later."
                    : _web.LastCopied == null ? "Copying the notes…" : "Up to date, checked " + Display.When(_web.LastCopied.Value, _clock()) + ".";
            }
        }

        public string ProjectName => _web?.ProjectName;
        public string ConnectedAs => string.IsNullOrWhiteSpace(_web?.Person) ? null : "Connected as " + _web.Person;

        public string CodeText { get => _code; set { if (Set(ref _code, value)) { Error = null; CommandManager.InvalidateRequerySuggested(); } } }
        public string Error { get => _error; private set => Set(ref _error, value); }

        /// <summary>Waiting for the web: only this card's buttons wait with it.</summary>
        public bool IsBusy
        {
            get => _isBusy;
            private set { if (Set(ref _isBusy, value)) CommandManager.InvalidateRequerySuggested(); }
        }

        public IReadOnlyList<WebProject> Projects { get => _projects; private set => Set(ref _projects, value); }
        public WebProject Project { get => _project; set { if (Set(ref _project, value)) CommandManager.InvalidateRequerySuggested(); } }

        // ------------------------------------------------------------------ the quiet line under the list

        public bool ShowsLine => LineText != null;
        public bool LineIsGood => _web?.Stage == WebStage.Copying;

        public string LineText
        {
            get
            {
                if (_web == null || _isOpen) return null;
                switch (_web.Stage)
                {
                    case WebStage.ChooseProject: return _notNow.Contains(_web.FolderPath ?? "") ? null : "These notes are not in " + Service + " yet.";
                    case WebStage.Copying: return "Also in " + Service;
                    case WebStage.Waiting: return Service + " cannot be reached. New notes go there later.";
                    case WebStage.Refused: return "This computer is no longer connected to " + Service + ".";
                    default: return null;
                }
            }
        }

        public string LineAction =>
            _web?.Stage == WebStage.ChooseProject ? "Choose project" : _web?.Stage == WebStage.Refused ? "Connect" : null;

        public string LineDetails =>
            _web?.ProjectName == null ? null :
            "Project: " + _web.ProjectName + (_web.LastCopied == null ? "" : Environment.NewLine + "Checked " + Display.When(_web.LastCopied.Value, _clock()));

        // ------------------------------------------------------------------ doing it

        private void OnWebChanged(object sender, PropertyChangedEventArgs e)
        {
            if (!string.IsNullOrEmpty(e.PropertyName)) return; // the whole follows
            if (_isOpen && _web.Stage == WebStage.ChooseProject) _choosing = true;
            AskForProjects();
            RefreshAll();
        }

        private void Choosing(bool choosing)
        {
            _choosing = choosing;
            _stopping = false;
            _error = null;
            _askedFor = null;
            AskForProjects();
            RefreshAll();
        }

        /// <summary>Fetches the projects once each time the choice is shown.</summary>
        private void AskForProjects()
        {
            if (!ShowsChoice || _askedFor == _web.FolderPath) return;
            _askedFor = _web.FolderPath;
            Projects = new WebProject[0];
            Project = null;
            Do(async () =>
            {
                var projects = await _web.ProjectsAsync();
                Projects = projects;
                Project = projects.FirstOrDefault(p => _web.Stage != WebStage.ChooseProject && p.Name == _web.ProjectName) ??
                          ProjectGuess.Best(projects, _namesHere()) ?? projects.FirstOrDefault(p => p.Id == _web.EarlierProjectId);
                if (projects.Count == 0) Error = "There are no projects to choose from in " + Service + ".";
            });
        }

        private async Task Connect()
        {
            var code = ConnectCode.Parse(_code);
            if (code == null)
            {
                Error = "This is not a whole code. Copy it again from your account page.";
                return;
            }
            await _web.ConnectAsync(code);
            CodeText = null;
        }

        private async Task Link()
        {
            await _web.LinkAsync(_project);
            Choosing(false);
        }

        private async Task Stop()
        {
            await _web.UnlinkAsync();
            _notNow.Add(_web.FolderPath ?? "");
            IsOpen = false;
        }

        private async Task Disconnect()
        {
            await _web.DisconnectAsync();
            IsOpen = false;
        }

        private async void Do(Func<Task> work)
        {
            Error = null;
            IsBusy = true;
            try
            {
                await work();
            }
            catch (WebCopyException ex)
            {
                AppLog.Warn("Web copy (" + ex.Fault + "): " + ex.Message);
                Error = ex.Fault == WebFault.Unreachable ? (_web.Stage == WebStage.Off ? "The web page" : Service) + " cannot be reached just now. Try again in a moment." :
                    ex.Fault == WebFault.Refused ? (ShowsCode ? "This code has been used already or is too old. Get a new one." : null) :
                    "That did not work: " + ex.Message;
            }
            catch (Exception ex)
            {
                AppLog.Error("Web copy failed", ex);
                Error = "That did not work: " + ex.Message;
            }
            finally
            {
                IsBusy = false;
            }
        }
    }
}
