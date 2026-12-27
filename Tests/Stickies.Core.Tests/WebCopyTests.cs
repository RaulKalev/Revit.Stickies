using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Stickies.Core.Models;
using Stickies.Core.Persistence;
using Stickies.Core.Store;
using Stickies.Core.Web;
using Xunit;

namespace Stickies.Core.Tests
{
    public class WebCopyTests
    {
        private static readonly DateTimeOffset T0 = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(2));

        private static Issue Note(int n, DateTimeOffset? modified = null, string author = "mari") => new Issue
        {
            Id = "20261201-0900" + (n / 60 % 60).ToString("00") + "-" + n.ToString("x6"), Title = "Note " + n, Number = n,
            Author = author, Created = T0, Modified = modified ?? T0
        };

        private static MarkupFolder Folder(TempDir dir, string project = "Kool")
        {
            var folder = new MarkupFolder(Path.Combine(dir.Path, project, "_stickies"));
            new IssueStore(folder).Initialize(new MarkupProject { ProjectName = project });
            return folder;
        }

        private static WebState Web(params Issue[] notes) => new WebState { Notes = notes.ToDictionary(n => n.Id, n => n.Modified.ToUnixTimeSeconds()) };

        // ------------------------------------------------------------------ the code

        private static ConnectCode Code(string address = "https://web.example/rpc/") =>
            new ConnectCode { Address = address, PublicKey = "public", Code = "once", ServiceName = "Tööd" };

        [Fact]
        public void A_connect_code_survives_copying()
        {
            var text = Code().ToString();
            Assert.StartsWith("stickies1_", text);
            Assert.DoesNotContain("+", text);
            Assert.DoesNotContain("/", text);
            Assert.DoesNotContain("=", text);

            foreach (var pasted in new[] { text, "  " + text + "\r\n", text.Insert(40, "\r\n "), "\"" + text + "\"" })
            {
                var code = ConnectCode.Parse(pasted);
                Assert.Equal("https://web.example/rpc/", code.Address);
                Assert.Equal("public", code.PublicKey);
                Assert.Equal("once", code.Code);
                Assert.Equal("Tööd", code.ServiceName);
            }
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("hello")]
        [InlineData("stickies1_")]
        [InlineData("stickies1_%%%")]
        [InlineData("stickies1_e30")] // {}
        public void What_is_not_a_code_is_not_taken_for_one(string text) => Assert.Null(ConnectCode.Parse(text));

        [Fact]
        public void A_code_that_was_cut_off_is_not_taken()
        {
            var text = Code().ToString();
            Assert.Null(ConnectCode.Parse(text.Substring(0, text.Length - 9)));
        }

        [Theory]
        [InlineData("https://web.example/rpc/", true)]
        [InlineData("http://127.0.0.1:3000/rpc/", true)]
        [InlineData("http://web.example/rpc/", false)] // the key would travel in the open
        [InlineData("https://user:pw@web.example/rpc/", false)]
        [InlineData("file:///c:/x", false)]
        [InlineData("rpc/", false)]
        public void Notes_only_go_over_a_safe_connection(string address, bool taken) =>
            Assert.Equal(taken, ConnectCode.Parse(Code(address).ToString()) != null);

        // ------------------------------------------------------------------ this computer's connection

        [Fact]
        public void The_computers_key_is_never_on_disk_in_the_open()
        {
            using (var dir = new TempDir())
            {
                byte[] Flip(byte[] b) => b.Select(x => (byte)(x ^ 0x5a)).ToArray();
                var path = Path.Combine(dir.Path, "Stickies", "web.json");
                var store = new WebAccountStore(path, Flip, Flip);
                Assert.Null(store.Load());

                store.Save(new WebAccount { Address = "https://web.example/rpc/", PublicKey = "public", ServiceName = "Tööd", Person = "Mari Mets", Key = "stk_secret" });
                var text = File.ReadAllText(path);
                Assert.DoesNotContain("stk_secret", text);
                Assert.DoesNotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes("stk_secret")), text);
                Assert.Equal("stk_secret", store.Load().Key);
                Assert.Equal("Mari Mets", store.Load().Person);

                // Another Windows user, or the file taken to another computer
                Assert.Null(new WebAccountStore(path, Flip, _ => throw new InvalidOperationException()).Load());

                store.Delete();
                Assert.Null(store.Load());
            }
        }

        // ------------------------------------------------------------------ the folder's project

        [Fact]
        public void A_folder_knows_its_project_until_it_is_copied()
        {
            using (var dir = new TempDir())
            {
                var folder = Folder(dir);
                Assert.Null(WebLink.Load(folder));
                new WebLink { FolderId = Guid.NewGuid(), FolderName = WebLink.NameOf(folder), Project = new WebProject { Id = "p1", Name = "Kooli projekt" }, LinkedBy = "mari", LinkedAt = T0 }.Save(folder);

                var link = WebLink.Load(folder);
                Assert.Equal("Kool", link.FolderName);
                Assert.Equal("Kooli projekt", link.Project.Name);
                Assert.True(link.IsOf(folder));

                var copy = Folder(dir, "Lasteaed");
                File.Copy(folder.WebFile, copy.WebFile);
                Assert.False(WebLink.Load(copy).IsOf(copy));

                File.WriteAllText(folder.WebFile, "{ half");
                Assert.Null(WebLink.Load(folder));
                File.WriteAllText(folder.WebFile, "{}");
                Assert.Null(WebLink.Load(folder));
                WebLink.Delete(folder);
                Assert.False(File.Exists(folder.WebFile));
            }
        }

        [Theory]
        [InlineData(@"P:\2026\Rebase 5 koolimaja\Revit\_stickies", "Rebase tn 5 koolimaja")]
        [InlineData(@"P:\2026\EE2302 PAIKESEKIIR\_stickies", "Lasteaed Päikesekiir")]
        [InlineData(@"P:\2026\Rebase 5 koolimaja PP\_stickies", "Rebase tn 5 koolimaja")]
        [InlineData(@"P:\2026\Tartu\_stickies", null)] // two projects in Tartu
        [InlineData(@"P:\2026\Uus\_stickies", null)]
        [InlineData(@"C:\5\_stickies", null)]
        public void The_folders_project_is_guessed_only_when_it_is_clear(string path, string expected)
        {
            var projects = new[] { "Lasteaed Päikesekiir", "Rebase tn 5 koolimaja", "Tartu mnt 80", "Tartu ujula" }.Select(n => new WebProject { Id = n, Name = n }).ToList();
            Assert.Equal(expected, ProjectGuess.Best(projects, path, "EN")?.Name);
        }

        // ------------------------------------------------------------------ deleting

        [Fact]
        public void Deleting_leaves_a_word_only_where_there_is_a_web_copy()
        {
            using (var dir = new TempDir())
            {
                var folder = Folder(dir);
                var store = new IssueStore(folder);
                var note = Note(1);

                store.Save(note);
                Assert.Equal(SaveOutcome.Saved, store.Delete(note.Id, note.Modified));
                Assert.False(Directory.Exists(folder.DeletedDir));
                store.Restore(note, T0.AddMinutes(5));
                Assert.Equal(T0, Assert.Single(store.LoadActive().Issues).Modified); // as it was

                File.WriteAllText(folder.WebFile, "{}");
                Assert.Equal(SaveOutcome.Saved, store.Delete(note.Id, note.Modified, T0.AddMinutes(10)));
                var deleted = Assert.Single(new DeletedNotes(folder).Load());
                Assert.Equal(note.Id, deleted.Id);
                Assert.Equal(T0.AddMinutes(10), deleted.At);
            }
        }

        [Fact]
        public void Undo_wins_over_a_deletion_the_web_has_already_heard_of()
        {
            using (var dir = new TempDir())
            {
                var folder = Folder(dir);
                File.WriteAllText(folder.WebFile, "{}");
                var store = new IssueStore(folder);
                var note = Note(1);
                store.Save(note);
                store.Delete(note.Id, note.Modified, T0.AddMinutes(10));

                store.Restore(note, T0.AddMinutes(10)); // within the same second
                Assert.Empty(new DeletedNotes(folder).Load());
                Assert.Equal(T0.AddMinutes(10).AddSeconds(1), Assert.Single(store.LoadActive().Issues).Modified);

                var web = new WebState { Deleted = { [note.Id] = T0.AddMinutes(10).ToUnixTimeSeconds() } };
                Assert.Single(SyncPlan.Make(store.LoadActive().Issues, new DeletedNote[0], web).Notes);
            }
        }

        [Fact]
        public void A_note_somebody_changed_meanwhile_is_not_said_to_be_deleted()
        {
            using (var dir = new TempDir())
            {
                var folder = Folder(dir);
                File.WriteAllText(folder.WebFile, "{}");
                var store = new IssueStore(folder);
                store.Save(Note(1, T0.AddMinutes(1)));
                Assert.Equal(SaveOutcome.Conflict, store.Delete(Note(1).Id, T0));
                Assert.Empty(new DeletedNotes(folder).Load());
            }
        }

        [Fact]
        public void Old_deletions_and_foreign_files_are_forgotten()
        {
            using (var dir = new TempDir())
            {
                var folder = Folder(dir);
                var deletions = new DeletedNotes(folder);
                deletions.Add(Note(1).Id, T0);
                deletions.Add(Note(2).Id, T0.AddDays(170));
                File.WriteAllText(Path.Combine(folder.DeletedDir, Note(2).Id + " (conflicted copy).json"), "{}");
                File.WriteAllText(Path.Combine(folder.DeletedDir, "x.json"), "{ half");
                deletions.Prune(T0.AddDays(181));
                Assert.Equal(Note(2).Id, Assert.Single(deletions.Load()).Id);
            }
        }

        // ------------------------------------------------------------------ what to send

        [Fact]
        public void Only_what_the_web_lacks_is_sent()
        {
            var same = Note(1);
            var changed = Note(2, T0.AddSeconds(1));
            var added = Note(3);
            var olderHere = Note(4); // Dropbox is behind on this computer
            var newer = Note(5, T0.AddDays(1));
            newer.SchemaVersion = Issue.CurrentSchemaVersion + 1;
            var web = Web(same, Note(2), Note(4, T0.AddHours(1)));

            var plan = SyncPlan.Make(new[] { newer, added, changed, same, olderHere }, new DeletedNote[0], web);
            Assert.Equal(new[] { changed.Id, added.Id }, plan.Notes.Select(n => n.Id));
            Assert.Empty(plan.Deleted);
        }

        [Fact]
        public void A_missing_note_is_never_deleted_on_the_web()
        {
            var web = Web(Note(1), Note(2), Note(3), Note(4, T0.AddHours(5)));
            Assert.True(SyncPlan.Make(new Issue[0], new DeletedNote[0], web).IsEmpty);

            var plan = SyncPlan.Make(new[] { Note(3) }, new[]
            {
                new DeletedNote { Id = Note(2).Id, At = T0.AddHours(1) },
                new DeletedNote { Id = Note(3).Id, At = T0.AddHours(1) }, // it is here: undone, or a colleague brought it back
                new DeletedNote { Id = Note(4).Id, At = T0.AddHours(1) }, // changed elsewhere after it was deleted
                new DeletedNote { Id = Note(9).Id, At = T0.AddHours(1) } // never reached the web
            }, web);
            Assert.Empty(plan.Notes);
            Assert.Equal(Note(2).Id, Assert.Single(plan.Deleted).Id);
        }

        [Fact]
        public void A_deleted_note_stays_deleted_until_it_is_changed_again()
        {
            var web = new WebState { Deleted = { [Note(1).Id] = T0.AddHours(1).ToUnixTimeSeconds() } };
            Assert.Empty(SyncPlan.Make(new[] { Note(1) }, new DeletedNote[0], web).Notes); // a computer whose folder is behind
            Assert.Single(SyncPlan.Make(new[] { Note(1, T0.AddHours(2)) }, new DeletedNote[0], web).Notes);
        }

        // ------------------------------------------------------------------ sending

        private sealed class FakeWeb : IWebApi
        {
            public readonly WebState State = new WebState { Project = new WebProject { Id = "p1", Name = "Kooli projekt" } };
            public readonly List<List<Issue>> Pushes = new List<List<Issue>>();
            public readonly List<string> People = new List<string>();
            public readonly HashSet<string> Bad = new HashSet<string>();
            public WebCopyException Fault;
            public int StateCalls, Left;

            public Task<WebState> StateAsync(string key, Guid folder, string version) => Answer(() =>
            {
                StateCalls++;
                return new WebState { Project = State.Project, Left = Left, Notes = new Dictionary<string, long>(State.Notes), Deleted = new Dictionary<string, long>(State.Deleted) };
            });

            public Task<WebPushResult> PushAsync(string key, Guid folder, IReadOnlyList<Issue> notes, IReadOnlyDictionary<string, string> people, IReadOnlyList<DeletedNote> deleted) => Answer(() =>
            {
                Pushes.Add(notes.ToList());
                People.AddRange(people.Select(p => p.Key + "=" + p.Value));
                var result = new WebPushResult();
                foreach (var note in notes)
                    if (Bad.Contains(note.Id)) result.Failed.Add(new WebFailure { Id = note.Id, Error = "too odd" });
                    else { State.Notes[note.Id] = note.Modified.ToUnixTimeSeconds(); State.Deleted.Remove(note.Id); }
                foreach (var note in deleted) { State.Notes.Remove(note.Id); State.Deleted[note.Id] = note.At.ToUnixTimeSeconds(); }
                result.Left = Left = Math.Max(0, Left - 100);
                return result;
            });

            private async Task<T> Answer<T>(Func<T> make)
            {
                await Task.Delay(5).ConfigureAwait(false);
                lock (this)
                {
                    if (Fault != null) throw Fault;
                    return make();
                }
            }

            public Task<WebConnection> ConnectAsync(string code, string computer, string windowsUser, string version) => throw new NotSupportedException();
            public Task DisconnectAsync(string key) => throw new NotSupportedException();
            public Task<List<WebProject>> ProjectsAsync(string key) => throw new NotSupportedException();
            public Task<WebState> LinkAsync(string key, Guid folder, string project, string name) => throw new NotSupportedException();
            public Task UnlinkAsync(string key, Guid folder) => throw new NotSupportedException();
        }

        private static WebSyncTiming Quick() => new WebSyncTiming
        {
            First = TimeSpan.FromMilliseconds(20), Own = TimeSpan.FromMilliseconds(20), Others = TimeSpan.FromMilliseconds(60), OthersSpread = TimeSpan.Zero,
            Retry = new[] { TimeSpan.FromMilliseconds(80) }
        };

        private static void Until(Func<bool> done, string what)
        {
            Assert.True(SpinWait.SpinUntil(done, TimeSpan.FromSeconds(10)), what);
        }

        private static void Synced(WebSync sync, FakeWeb web, params Issue[] notes) => Until(() =>
        {
            lock (web) return sync.State == WebSyncState.UpToDate && notes.All(n => web.State.Notes.TryGetValue(n.Id, out var m) && m == n.Modified.ToUnixTimeSeconds());
        }, "the web has the notes");

        [Fact]
        public void The_first_time_everything_is_sent_in_portions_and_then_nothing()
        {
            using (var dir = new TempDir())
            {
                var folder = Folder(dir);
                new PeopleStore(folder).Register("mari", "Mari Mets");
                new PeopleStore(folder).Register("noname", null);
                var web = new FakeWeb();
                var notes = Enumerable.Range(1, 120).Select(n => Note(n)).ToArray();
                using (var sync = new WebSync(web, "key", Guid.NewGuid(), folder, "0.6.0", Quick()))
                {
                    sync.Show(notes);
                    Synced(sync, web, notes);
                    Assert.Equal(new[] { 50, 50, 20 }, web.Pushes.Select(p => p.Count));
                    Assert.Equal(new[] { "mari=Mari Mets" }, web.People);
                    Assert.Equal("Kooli projekt", sync.Project.Name);
                    Assert.NotNull(sync.LastSuccess);

                    // Reload without a change: not one more call
                    var changes = 0;
                    sync.Changed += (s, e) => Interlocked.Increment(ref changes);
                    sync.Show(notes);
                    Until(() => changes > 0, "looked again");
                    Assert.Equal(3, web.Pushes.Count);
                    Assert.Equal(1, web.StateCalls);
                }
            }
        }

        [Fact]
        public void A_change_and_a_deletion_go_after_it()
        {
            using (var dir = new TempDir())
            {
                var folder = Folder(dir);
                var web = new FakeWeb();
                using (var sync = new WebSync(web, "key", Guid.NewGuid(), folder, null, Quick()))
                {
                    sync.Show(new[] { Note(1), Note(2) });
                    Synced(sync, web, Note(1), Note(2));

                    var changed = Note(1, T0.AddMinutes(1));
                    sync.Show(new[] { changed, Note(2) }, changed.Id);
                    Synced(sync, web, changed);
                    Assert.Equal(changed.Id, Assert.Single(web.Pushes.Last()).Id);

                    sync.Show(new[] { changed }); // the other one is only missing
                    new DeletedNotes(folder).Add(changed.Id, DateTimeOffset.Now);
                    sync.Show(new Issue[0], changed.Id);
                    Until(() => { lock (web) return web.State.Deleted.ContainsKey(changed.Id); }, "deleted on the web");
                    Assert.True(web.State.Notes.ContainsKey(Note(2).Id));
                }
            }
        }

        [Fact]
        public void A_colleagues_change_is_asked_about_before_it_is_sent()
        {
            using (var dir = new TempDir())
            {
                var now = DateTimeOffset.Now;
                var web = new FakeWeb();
                using (var sync = new WebSync(web, "key", Guid.NewGuid(), Folder(dir), null, Quick(), () => now))
                {
                    sync.Show(new[] { Note(1) });
                    Synced(sync, web, Note(1));
                    var changed = Note(1, T0.AddMinutes(1));
                    lock (web) web.State.Notes[changed.Id] = changed.Modified.ToUnixTimeSeconds(); // their computer was faster
                    now = now.AddMinutes(1);
                    sync.Show(new[] { changed });
                    Until(() => { lock (web) return web.StateCalls == 2; }, "asked");
                    Thread.Sleep(100);
                    Assert.Single(web.Pushes);
                }
            }
        }

        [Fact]
        public void When_the_web_is_away_it_tries_again_by_itself()
        {
            using (var dir = new TempDir())
            {
                var web = new FakeWeb { Fault = new WebCopyException(WebFault.Unreachable, "no network") };
                var log = new List<string>();
                using (var sync = new WebSync(web, "key", Guid.NewGuid(), Folder(dir), null, Quick(), null, s => { lock (log) log.Add(s); }))
                {
                    sync.Show(new[] { Note(1) });
                    Until(() => sync.State == WebSyncState.Waiting, "waits");
                    Assert.Null(sync.LastSuccess);
                    lock (web) web.Fault = null;
                    Synced(sync, web, Note(1));
                    Assert.NotEmpty(log);
                }
            }
        }

        [Theory]
        [InlineData(WebFault.Refused, WebSyncState.Refused)]
        [InlineData(WebFault.NotLinked, WebSyncState.NotLinked)]
        public void When_the_web_says_no_it_stops(WebFault fault, WebSyncState state)
        {
            using (var dir = new TempDir())
            {
                var web = new FakeWeb { Fault = new WebCopyException(fault, "no") };
                using (var sync = new WebSync(web, "key", Guid.NewGuid(), Folder(dir), null, Quick()))
                {
                    sync.Show(new[] { Note(1) });
                    Until(() => sync.State == state, "stops");
                    lock (web) web.Fault = null;
                    sync.Show(new[] { Note(1) }, Note(1).Id);
                    Thread.Sleep(250);
                    Assert.Equal(0, web.StateCalls);
                }
            }
        }

        [Fact]
        public void A_note_the_web_cannot_take_holds_up_nothing()
        {
            using (var dir = new TempDir())
            {
                var web = new FakeWeb();
                web.Bad.Add(Note(1).Id);
                using (var sync = new WebSync(web, "key", Guid.NewGuid(), Folder(dir), null, Quick()))
                {
                    sync.Show(new[] { Note(1), Note(2) });
                    Synced(sync, web, Note(2));
                    sync.Show(new[] { Note(1), Note(2), Note(3) }, Note(3).Id);
                    Synced(sync, web, Note(3));
                    Assert.Equal(Note(3).Id, Assert.Single(web.Pushes.Last()).Id); // not offered again

                    lock (web) web.Bad.Clear();
                    var better = Note(1, T0.AddMinutes(1));
                    sync.Show(new[] { better, Note(2), Note(3) }, better.Id);
                    Synced(sync, web, better);
                }
            }
        }

        [Fact]
        public void Cards_the_web_still_has_to_put_right_are_seen_through()
        {
            using (var dir = new TempDir())
            {
                var web = new FakeWeb { Left = 250 };
                using (var sync = new WebSync(web, "key", Guid.NewGuid(), Folder(dir), null, Quick()))
                {
                    sync.Show(new Issue[0]);
                    Until(() => { lock (web) return web.Left == 0; }, "nothing left");
                    Until(() => sync.State == WebSyncState.UpToDate, "up to date");
                    Assert.Equal(3, web.Pushes.Count);
                }
            }
        }

        [Fact]
        public void A_name_somebody_got_later_is_sent()
        {
            using (var dir = new TempDir())
            {
                var folder = Folder(dir);
                var web = new FakeWeb();
                using (var sync = new WebSync(web, "key", Guid.NewGuid(), folder, null, Quick()))
                {
                    sync.Show(new[] { Note(1) });
                    Synced(sync, web, Note(1));
                    new PeopleStore(folder).Register("mari", "Mari Mets");
                    sync.Show(new[] { Note(1) });
                    Until(() => { lock (web) return web.People.Contains("mari=Mari Mets"); }, "the name is sent");
                }
            }
        }

        [Fact]
        public void Nothing_is_heard_after_the_folder_is_left()
        {
            using (var dir = new TempDir())
            {
                var web = new FakeWeb();
                var heard = 0;
                var sync = new WebSync(web, "key", Guid.NewGuid(), Folder(dir), null, Quick());
                sync.Changed += (s, e) => Interlocked.Increment(ref heard);
                sync.Show(new[] { Note(1) });
                sync.Dispose();
                Thread.Sleep(150);
                Assert.Equal(0, heard);
                Assert.Empty(web.Pushes);
                sync.Show(new[] { Note(1) }); // harmless
            }
        }
    }
}
