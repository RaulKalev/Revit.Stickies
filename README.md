<h1>
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/icon-dark.png">
    <img src="docs/images/icon-light.png" width="40" alt="">
  </picture>
  Stickies
</h1>

Sticky notes for drawing review in Revit.

Put a numbered note on any plan, section, elevation or 3D view: *"Camera too close to the door"*,
*"Missing card reader"*. Everyone working on the project sees it in their own Revit, can comment on it and mark it
done. No sign-in and no server needed: the notes are small files in the project's Dropbox folder.

The notes are drawn on top of the view and never become part of the model. They don't print, don't export, and can
never end up on a client drawing.

<p>
  <img src="docs/images/issue-list.png" width="300" alt="The Stickies pane with a list of notes">
  &nbsp;
  <img src="docs/images/issue-details.png" width="300" alt="A note open in the Stickies pane">
</p>

## Install

Stickies works with **Revit 2024** and **Revit 2026** on Windows.

1. Download `Stickies-<version>.zip` from [Releases](https://github.com/RaulKalev/Revit.Stickies/releases/latest) and unzip it.
2. Close Revit and double-click **Install.cmd**. It sets up Stickies for every supported Revit version on the computer,
   for your Windows user only (no administrator rights needed).
3. Start Revit. Stickies is on the **RK Tools** tab.

To remove it, double-click **Uninstall.cmd**. To update, install the new package the same way.

## Getting started

Click **Stickies** on the ribbon to open the Stickies pane. You can dock it anywhere, like any other Revit panel, and it
arranges itself to fit. At the side of the screen the open note sits under the list, at the bottom it sits next to the
list, and in a small pane it takes the list's place until you go back. Drag the line between the two to give either
one more room. Stickies remembers it.

<img src="docs/images/docked-at-the-bottom.png" width="880" alt="The pane docked at the bottom, with the note beside the list">

The first time you open a project, Stickies asks where to keep its notes. Pick **Keep notes next to the model** and a
`_stickies` folder is made next to the model file. For a workshared model, that's next to the central file. Everyone
who opens the model from the same Dropbox folder then shares the same notes. If the model isn't in a folder this
computer can reach (for example a cloud model), Stickies says so and asks for the project's shared folder instead. It
remembers your choice for this model on your computer. If the model is later moved, or saved under another name, it may
ask once more.

<img src="docs/images/first-time-setup.png" width="300" alt="Choosing where to keep the notes">

A short **How Stickies works** stands above the list until you press **Got it**. The **⋯** menu brings it back.

## Adding a note

1. Open the view where you see the problem.
2. Click **Add** in the pane, or **Add note** on the ribbon. If an element is already selected, the note goes on that
   element. Otherwise the pane asks you to click the spot in the view.
3. Write what needs attention. If you like, add details, a priority and who should fix it. Then click **Add note**.

The form says where the note goes, and its marker is already in the view. If you clicked the wrong spot, **Change** lets
you click again. Colleagues are listed by their real names once they have opened the project with Stickies.

The ribbon's **Add note** can have a key of its own in Revit's *Keyboard Shortcuts* (type `KS`).

Stickies remembers the view as you saw it: its zoom, and for 3D views the camera angle and the section box (or that
there was none). Anyone who
**double-clicks** the note later gets exactly that view back.

You can look at another note, or switch to another project, before you've finished writing. Stickies keeps what you
typed. A new note waits in a line above the list (**Continue** opens it again, the bin throws it away, and **Undo**
brings it back if that was a mistake), and a note with unsaved changes says **Not saved**. Unfinished text is kept until
you close Revit.

<img src="docs/images/new-issue.png" width="300" alt="Adding a new note">

## Working through notes

**For you** lists what is waiting for you: notes you should fix, and your own notes that somebody has fixed and you should
check. The number is on the ribbon button too, so you see it with the pane closed.

- **Click** a note to read it or add a comment. The **pencil** changes its text, its priority or who it is for.
- **Double-click** a note (or press Enter, or **Go to view**) to jump to its place in the model.
- The buttons under the open note move it along, and a line above them says whose turn it is. **Start** shows the others
  that you're working on it. **Resolve** says it's fixed, and the person who added the note is asked to check it. They
  then press **Close note**, or **Reopen** if something is missing. Your own notes you can close straight away.
- A note nobody has yet becomes yours when you press **Start** or **Resolve**.
- Added a note by mistake? Press the pencil and then **Delete note**. That works for your own notes until somebody else has worked
  on them, and **Undo** brings the note back.
- Each line in the list shows the note's number in the colour of its marker, its status, and who it's for.
- A note made in a 3D view opens in a 3D view of your own, named *Stickies - (your Revit user name)*, which looks the
  same. The view it was made in stays as its owner left it. Stickies makes your view the first time it's needed, and
  you can delete it whenever you like.
- A note shows *View not found* or *Element not found* when its view or element has been deleted from the model.

## Markers on views

Each note appears in the view as a numbered marker, in the colour of its status: blue for open, orange for in
progress, green for resolved, grey for closed. The dot is the exact spot, and the number sits beside it so you can
still see and select what's underneath. The note you have open gets a white ring. **Click** a number to open
its note in the Stickies panel (the panel opens if it was closed); **double-click** it to jump to the view exactly as
it was when the note was made. While you're using a Revit tool, such as placing or moving something, markers leave your
clicks alone.

Markers show in the view where the note was made. Notes made in a 3D view also show in any other view that shows
their spot. The button at the top of the pane says what your views show: **Markers**, **Cards** or nothing (**Hidden**).
The **eye** on the ribbon hides and shows the markers too.

<img src="docs/images/markers.png" width="620" alt="Numbered markers in their status colours">

### Notes as cards

Clicking a marker shows its note as a sticky-note card next to it. Choose **Markers and cards** at the top of the pane to
see every note's card at once, next to its marker, with its title, the start of its details and who it is for. Cards show
only in the view the note was made in. Click a card to open its note, double-click it to jump to its view. Like the markers, cards are never printed or
exported.

<img src="docs/images/cards.png" width="620" alt="Sticky-note cards next to their markers">

## Finding notes

Search by any word in a note, its comments, the view name or a person. Switch between **For you**, **Active** (open or in
progress), **Done** (resolved or closed) and **All**; each shows how many notes it holds. The filter button narrows the
list by priority, who added a note or who it is for, and sorts it. While a filter is on, a line above the list says which. The markers in your views follow the same
filter.

<img src="docs/images/filters.png" width="260" alt="Filters and sort">

Your filters, sort order and marker setting are yours: they're saved on your own computer, separately for each
project, and never shared.

## When two people edit the same note

Notes update live: when a colleague adds or changes one, it appears as soon as Dropbox has synced it. If someone else
changes the note you're editing, Stickies keeps both: what they changed appears, and what you typed stays. Only when you
both changed the same field, such as the title, do you have to choose. **Save** keeps yours, **Use theirs** takes
theirs.

<img src="docs/images/someone-else-changed-it.png" width="300" alt="Someone else changed the same title">

## Showing the notes on the web

Stickies can show a project's notes on your company's web page too, if it has one that is set up for it, so that people without
Revit can follow them. The notes in the folder stay the original, and Revit never waits for the web: a copy goes there in the
background.

1. Get a code from your account on the web page.
2. In Stickies, choose **Show notes on the web…** in the **⋯** menu and paste the code. This is done once on each computer.
3. Choose which project the notes belong to. You choose for everyone who uses the folder.

<img src="docs/images/web-project.png" width="300" alt="Choosing the project the notes belong to on the web">

From then on a new or changed note is there in less than a minute, also when a colleague who has not connected made it. A line at the
bottom of the pane says that the notes are also on the web, and when the page cannot be reached. The same menu changes the project,
takes the notes off the web page again or disconnects the computer.

If nobody connects, nothing is sent anywhere.

## Light or dark

Switch between dark and light in the **⋯** menu at the top of the pane. The ribbon icon follows Revit's own theme. The
pane also follows Windows' high contrast, text size and animation settings.

<img src="docs/images/light-appearance.png" width="300" alt="Light appearance">

## Where the notes are kept

```
P123 School/            the project's Dropbox folder, next to the model
  P123_EN.rvt
  _stickies/
    project.json        which model the folder was set up for
    active/             one small file per note
    archive/            done notes, one file per month (2026-10.json, ...)
    people/             the names of the people who use Stickies on this project
    web.json, deleted/  only when the notes are also shown on the web
```

Each note is a plain JSON file, so the folder can be backed up, synced or read by other tools. The format is
described in [docs/DATA-FORMAT.md](docs/DATA-FORMAT.md).

Stickies knows people by their Windows user name. To show real names, it writes yours, as Windows knows it, into the
`people/` folder when you open the project. Only people who can open the project folder can see it.

The **⋯** menu at the top of the pane opens the folder, or switches this model to another one.

**Several models in one folder.** Models next to each other, such as `P123_EN.rvt` and `P123_EL.rvt`, share one
`_stickies` folder. You see the notes made in the model you have open. If the folder has notes from other models, the
bottom of the pane says so, and **Show** lists them too. Use it as well when you've saved the model under a new name and
kept the old file beside it.

**Tidying up.** Once a note is resolved or closed and nobody has touched it for a week, Stickies moves it from
`active/` into that month's archive file. That keeps the active folder small. Archived notes still show in the list
(under **Done** and **All**). Reopening one, or adding a comment, brings it back.

**Sync conflicts.** When two people change the same file before Dropbox has synced, Dropbox keeps both and names one
*"conflicted copy"*. Stickies never loads those copies. It tells you at the bottom of the pane, and **Open folder**
takes you there to compare or delete them.

## Keyboard shortcuts

While the Stickies pane has focus:

| Keys | Does |
| --- | --- |
| Ctrl+F | Search |
| Enter | Go to the selected note's view |
| Ctrl+Enter | Save the open note, or post the comment you are typing |
| Esc | Clear the search, stop editing, or close the open note (what you typed is kept) |
| F5 | Reload the notes |

## Status

Stickies is in early development: the first version for daily use by the team.

---

### For developers

```
dotnet build Stickies.sln -c Release
dotnet test Tests/Stickies.Core.Tests -c Release
```

- `Stickies` is the add-in. It builds `Stickies.dll` for Revit 2024 (`net48`) and Revit 2026 (`net8.0-windows`) as one
  merged DLL each. Local builds go to `%UserProfile%\Desktop\DevDlls\Stickies\`. Set `StickiesUseDefaultOutput=true`
  to use `bin\` instead.
- `Stickies.Core` holds the data format and rules, with no Revit dependency. It is unit tested.
- `Tests/UiHarness` runs the real pane outside Revit, checks it, and writes screenshots to `Tests/UiHarness/out/`.
  Set `STICKIES_HARNESS_SCALE=2` for README screenshots.
- [docs/WEB-COPY.md](docs/WEB-COPY.md) describes the notes' copy on the web and what a server has to do for it.
- [docs/design.md](docs/design.md) describes how the pane looks and arranges itself, and the rules to keep.
- `Tools/Build-Release.ps1` builds both versions and packs `artifacts/Stickies-<version>.zip` with the installer
  (`Deploy/Install.cmd`, `Uninstall.cmd`, `Install-Stickies.ps1`).
- Hot reload (ricaun AppLoader) works for everything except `Stickies/Shell/PaneShell.cs`, which needs a Revit
  restart.
