using System;
using System.IO;
using System.Linq;
using System.Threading;
using Stickies.Core.Models;
using Stickies.Core.Persistence;
using Stickies.Core.Store;
using Xunit;

namespace Stickies.Core.Tests
{
    public class StoreTests
    {
        [Fact]
        public void Initialize_creates_the_layout_and_keeps_an_existing_project_file()
        {
            using (var dir = new TempDir())
            {
                var folder = new MarkupFolder(Path.Combine(dir.Path, "_stickies"));
                var store = new IssueStore(folder);

                store.Initialize(new MarkupProject { ModelGuid = "first", ProjectName = "P1" });
                store.Initialize(new MarkupProject { ModelGuid = "second", ProjectName = "P2" });

                Assert.True(Directory.Exists(folder.ActiveDir));
                Assert.True(Directory.Exists(folder.ArchiveDir));
                Assert.Equal("first", store.ReadProject().ModelGuid);
            }
        }

        [Fact]
        public void Saved_issue_loads_back_identical()
        {
            using (var dir = new TempDir())
            {
                var store = new IssueStore(new MarkupFolder(dir.Path));
                var issue = SerializationTests.FullIssue();

                Assert.Equal(SaveOutcome.Saved, store.Save(issue));
                var loaded = store.LoadActive();

                Assert.Empty(loaded.Skipped);
                Assert.Equal(MarkupJson.Serialize(issue), MarkupJson.Serialize(Assert.Single(loaded.Issues)));
                Assert.True(File.Exists(Path.Combine(dir.Path, "active", issue.Id + ".json")));
            }
        }

        [Fact]
        public void Conflict_copies_temp_files_and_broken_files_are_skipped_not_fatal()
        {
            using (var dir = new TempDir())
            {
                var folder = new MarkupFolder(dir.Path);
                var store = new IssueStore(folder);
                var issue = SerializationTests.FullIssue();
                store.Save(issue);

                File.WriteAllText(Path.Combine(folder.ActiveDir, issue.Id + " (Joonas's conflicted copy 2026-10-14).json"), "{}");
                File.WriteAllText(Path.Combine(folder.ActiveDir, "20261014-093012-a3f9c1.json.1a2b3c4d.tmp"), "{ half");
                File.WriteAllText(Path.Combine(folder.ActiveDir, "20261015-120000-bbbbbb.json"), "{ not json");
                File.WriteAllText(Path.Combine(folder.ActiveDir, "20261015-120000-cccccc.json"),
                    MarkupJson.Serialize(new Issue { Id = "20261015-120000-dddddd", Title = "wrong file" }));
                File.WriteAllText(Path.Combine(folder.ActiveDir, "desktop.ini"), "");

                var loaded = store.LoadActive();

                Assert.Equal(issue.Id, Assert.Single(loaded.Issues).Id);
                Assert.Equal(4, loaded.Skipped.Count); // conflict copy, broken json, id mismatch, desktop.ini (tmp is silent)
                Assert.Contains("conflicted copy", Assert.Single(loaded.Skipped, s => s.IsCopy).Path);
            }
        }

        [Fact]
        public void Save_refuses_to_overwrite_a_newer_edit()
        {
            using (var dir = new TempDir())
            {
                var store = new IssueStore(new MarkupFolder(dir.Path));
                var issue = SerializationTests.FullIssue();
                store.Save(issue);
                var loadedModified = issue.Modified;

                // A colleague resolves it meanwhile.
                var theirs = store.Load(issue.Id);
                theirs.Status = IssueStatus.Resolved;
                theirs.Modified = loadedModified.AddMinutes(5);
                store.Save(theirs);

                // My stale edit is refused …
                issue.Title = "My edit";
                issue.Modified = loadedModified.AddMinutes(6);
                Assert.Equal(SaveOutcome.Conflict, store.Save(issue, loadedModified));
                Assert.Equal(IssueStatus.Resolved, store.Load(issue.Id).Status);

                // … and accepted when based on their version.
                Assert.Equal(SaveOutcome.Saved, store.Save(issue, theirs.Modified));
                Assert.Equal("My edit", store.Load(issue.Id).Title);
            }
        }

        [Fact]
        public void Follow_up_save_is_not_a_conflict_with_sub_second_times()
        {
            using (var dir = new TempDir())
            {
                var store = new IssueStore(new MarkupFolder(dir.Path));
                var issue = SerializationTests.FullIssue();
                issue.Modified = issue.Modified.AddMilliseconds(437); // the file keeps whole seconds
                store.Save(issue);
                issue.Title = "Second edit";
                Assert.Equal(SaveOutcome.Saved, store.Save(issue, issue.Modified));
            }
        }

        [Fact]
        public void Save_rejects_invalid_ids_and_newer_schemas()
        {
            using (var dir = new TempDir())
            {
                var store = new IssueStore(new MarkupFolder(dir.Path));
                Assert.Throws<ArgumentException>(() => store.Save(new Issue { Id = "../evil" }));
                var newer = SerializationTests.FullIssue();
                newer.SchemaVersion = Issue.CurrentSchemaVersion + 1;
                Assert.Throws<InvalidOperationException>(() => store.Save(newer));
            }
        }

        [Fact]
        public void Delete_removes_only_the_version_the_user_saw_and_saving_brings_it_back()
        {
            using (var dir = new TempDir())
            {
                var store = new IssueStore(new MarkupFolder(dir.Path));
                var issue = SerializationTests.FullIssue();
                store.Save(issue);

                Assert.Equal(SaveOutcome.Conflict, store.Delete(issue.Id, issue.Modified.AddMinutes(-1)));
                Assert.NotNull(store.Load(issue.Id));
                Assert.Equal(SaveOutcome.Saved, store.Delete(issue.Id, issue.Modified));
                Assert.Null(store.Load(issue.Id));
                Assert.Equal(SaveOutcome.Saved, store.Delete(issue.Id, issue.Modified)); // gone already

                store.Save(issue);
                Assert.Equal(issue.Title, store.Load(issue.Id).Title);
                Assert.Throws<ArgumentException>(() => store.Delete("../project", issue.Modified));
            }
        }

        [Fact]
        public void A_note_with_a_copy_in_the_archive_is_not_deleted()
        {
            using (var dir = new TempDir())
            {
                var folder = new MarkupFolder(dir.Path);
                var store = new IssueStore(folder);
                var issue = SerializationTests.FullIssue();
                store.Save(issue);
                Directory.CreateDirectory(folder.ArchiveDir);
                AtomicFile.WriteAllText(folder.ArchivePath(2026, 10), MarkupJson.Serialize(new[] { issue }));

                Assert.Throws<InvalidOperationException>(() => store.Delete(issue.Id, issue.Modified));
                Assert.NotNull(store.Load(issue.Id));
            }
        }

        [Fact]
        public void People_register_themselves_once_and_keep_a_known_name()
        {
            using (var dir = new TempDir())
            {
                var folder = new MarkupFolder(dir.Path);
                var people = new PeopleStore(folder);
                Assert.Empty(people.Load());

                Assert.True(people.Register("Joonas", "Joonas Tamm"));
                Assert.False(people.Register("joonas", "Joonas Tamm"));
                Assert.False(people.Register("joonas", null)); // Windows did not know the name this time
                Assert.True(people.Register("mari", "MARI")); // the user name again is no name
                Assert.False(people.Register("  ", "Nobody"));
                Assert.True(people.Register("mari", "Mari Mets"));
                File.WriteAllText(Path.Combine(folder.PeopleDir, "mari (Joonas's conflicted copy).json"), MarkupJson.Serialize(new Person { User = "mari", Name = "Old" }));
                File.WriteAllText(Path.Combine(folder.PeopleDir, "broken.json"), "{");

                Assert.Equal(new[] { "Joonas Tamm", "Mari Mets" }, people.Load().Select(p => p.Name));
            }
        }

        [Fact]
        public void Names_stand_for_users_both_ways()
        {
            var book = new PeopleBook(new[]
            {
                new Person { User = "jtamm", Name = "Joonas Tamm" }, new Person { User = "mari" },
                new Person { User = "raul", Name = "Raul K" }, new Person { User = "raul-laptop", Name = "Raul K" }
            });
            Assert.Equal("Joonas Tamm", book.NameOf("JTamm"));
            Assert.Equal("mari", book.NameOf("mari"));
            Assert.Equal("somebody", book.NameOf("somebody"));
            Assert.Null(book.NameOf(null));
            Assert.Equal("Raul K (raul-laptop)", book.NameOf("raul-laptop"));

            Assert.Equal("jtamm", book.UserOf(" joonas tamm "));
            Assert.Equal("mari", book.UserOf("mari"));
            Assert.Equal("somebody", book.UserOf("somebody"));
            Assert.Null(book.UserOf(" "));
        }

        [Fact]
        public void Reading_waits_for_a_briefly_locked_file()
        {
            using (var dir = new TempDir())
            {
                var store = new IssueStore(new MarkupFolder(dir.Path));
                var issue = SerializationTests.FullIssue();
                store.Save(issue);
                var path = Path.Combine(dir.Path, "active", issue.Id + ".json");

                using (var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    var release = new Thread(() => { Thread.Sleep(150); locked.Dispose(); });
                    release.Start();
                    Assert.Equal(issue.Title, store.Load(issue.Id).Title); // succeeds once the lock goes
                    release.Join();
                }
            }
        }

        [Fact]
        public void Atomic_write_replaces_and_leaves_no_temp_files()
        {
            using (var dir = new TempDir())
            {
                var path = Path.Combine(dir.Path, "sub", "file.json");
                AtomicFile.WriteAllText(path, "one");
                AtomicFile.WriteAllText(path, "two");

                Assert.Equal("two", File.ReadAllText(path));
                Assert.Equal(new[] { "file.json" }, Directory.GetFiles(Path.GetDirectoryName(path)).Select(Path.GetFileName).ToArray());
            }
        }

        [Fact]
        public void Folder_resolution_prefers_the_remembered_folder_then_next_to_the_model()
        {
            using (var dir = new TempDir())
            {
                var model = Path.Combine(dir.Path, "Project", "Model.rvt");
                var nextTo = Path.Combine(dir.Path, "Project", "_stickies");
                var chosen = Path.Combine(dir.Path, "Elsewhere", "_stickies");

                Assert.Null(MarkupFolder.Resolve(null, model));            // nothing yet: ask the user
                Directory.CreateDirectory(nextTo);
                Assert.Equal(nextTo, MarkupFolder.Resolve(null, model));
                Assert.Equal(nextTo, MarkupFolder.Resolve(chosen, model)); // remembered folder gone: fall back
                Directory.CreateDirectory(chosen);
                Assert.Equal(chosen, MarkupFolder.Resolve(chosen, model));

                Assert.Null(MarkupFolder.NextToModel(""));
                Assert.Null(MarkupFolder.NextToModel("Model.rvt"));
                Assert.Equal(chosen, MarkupFolder.FromPickedFolder(chosen));
                Assert.Equal(chosen, MarkupFolder.FromPickedFolder(Path.Combine(dir.Path, "Elsewhere")));
            }
        }

        [Fact]
        public void Old_markup_folder_next_to_the_model_is_renamed_to_stickies()
        {
            using (var dir = new TempDir())
            {
                var model = Path.Combine(dir.Path, "Project", "Model.rvt");
                var legacy = Path.Combine(dir.Path, "Project", "_markup");
                var store = new IssueStore(new MarkupFolder(legacy));
                store.Initialize(new MarkupProject { ModelGuid = "m" });
                store.Save(SerializationTests.FullIssue());

                var root = MarkupFolder.Resolve(null, model);

                Assert.Equal(Path.Combine(dir.Path, "Project", "_stickies"), root);
                Assert.False(Directory.Exists(legacy));
                Assert.Single(new IssueStore(new MarkupFolder(root)).LoadActive().Issues);
            }
        }

        [Fact]
        public void A_remembered_or_picked_markup_folder_is_renamed_too_and_unrelated_markup_folders_are_left_alone()
        {
            using (var dir = new TempDir())
            {
                var remembered = Path.Combine(dir.Path, "A", "_markup");
                new IssueStore(new MarkupFolder(remembered)).Initialize(new MarkupProject { ModelGuid = "m" });
                Assert.Equal(Path.Combine(dir.Path, "A", "_stickies"), MarkupFolder.Resolve(remembered, null));
                Assert.Equal(Path.Combine(dir.Path, "A", "_stickies"), MarkupFolder.Resolve(remembered, null)); // already renamed

                var picked = Path.Combine(dir.Path, "B");
                new IssueStore(new MarkupFolder(Path.Combine(picked, "_markup"))).Initialize(new MarkupProject { ModelGuid = "m" });
                Assert.Equal(Path.Combine(picked, "_stickies"), MarkupFolder.FromPickedFolder(picked));
                Assert.True(Directory.Exists(Path.Combine(picked, "_stickies")));

                // A folder that merely happens to be called _markup (no project.json) is not touched.
                var foreign = Path.Combine(dir.Path, "C", "_markup");
                Directory.CreateDirectory(foreign);
                Assert.Null(MarkupFolder.Resolve(null, Path.Combine(dir.Path, "C", "Model.rvt")));
                Assert.True(Directory.Exists(foreign));
            }
        }

        [Fact]
        public void Local_settings_store_defaults_and_round_trips()
        {
            using (var dir = new TempDir())
            {
                var store = new LocalSettingsStore(dir.Path);
                Assert.True(store.Load("guid-1").OverlayVisible);

                store.Save("guid-1", new LocalSettings { OverlayVisible = false, MarkupFolder = @"D:\x\_stickies" });
                Assert.False(store.Load("guid-1").OverlayVisible);
                Assert.True(store.Load("guid-2").OverlayVisible);

                File.WriteAllText(store.PathFor("guid-3"), "{ broken");
                Assert.NotNull(store.Load("guid-3"));
            }
        }

        [Fact]
        public void Projects_from_one_template_have_their_own_settings()
        {
            const string guid = "guid-of-the-template";
            var a = LocalSettingsStore.KeyFor(guid, @"D:\Dropbox\P123\P123_EN.rvt");
            Assert.NotEqual(a, LocalSettingsStore.KeyFor(guid, @"D:\Dropbox\P124\P124_EN.rvt"));
            Assert.Equal(a, LocalSettingsStore.KeyFor(guid, "d:/dropbox/p123/p123_en.rvt")); // Windows paths ignore case
            Assert.NotEqual(a, LocalSettingsStore.KeyFor("another-guid", @"D:\Dropbox\P123\P123_EN.rvt"));
            Assert.NotEqual(a, LocalSettingsStore.KeyFor(guid, null)); // never saved

            using (var dir = new TempDir())
            {
                var store = new LocalSettingsStore(dir.Path);
                Assert.False(store.Exists(a));
                store.Save(a, new LocalSettings { MarkupFolder = @"D:\x\_stickies", ShowOtherModels = true });
                Assert.True(store.Exists(a));
                Assert.True(store.Load(a).ShowOtherModels);
            }
        }

        [Fact]
        public void Watcher_reports_a_burst_of_changes_once()
        {
            using (var dir = new TempDir())
            {
                var folder = new MarkupFolder(dir.Path);
                var store = new IssueStore(folder);
                var count = 0;
                using (var watcher = new MarkupWatcher(folder, TimeSpan.FromMilliseconds(300)))
                using (var signal = new ManualResetEventSlim())
                {
                    watcher.Changed += (s, e) => { Interlocked.Increment(ref count); signal.Set(); };

                    for (var i = 0; i < 5; i++)
                    {
                        var issue = SerializationTests.FullIssue();
                        issue.Id = "20261014-0930" + i.ToString("00") + "-abcdef";
                        store.Save(issue);
                    }

                    Assert.True(signal.Wait(TimeSpan.FromSeconds(10)), "no change event");
                    Thread.Sleep(800);
                    Assert.Equal(1, count);
                }
            }
        }
    }
}
