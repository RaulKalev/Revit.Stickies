# Stickies UI design

Stickies follows the design language of the LightCalcs plugin (`RaulKalev/Revit.LightCalcs`, `docs/design.md`), so the two
look and behave as one family. This page says what is shared and what is Stickies' own, because Stickies lives in a
docked pane and LightCalcs in a large window.

## Shared with LightCalcs

- **Tokens** (`UI/Themes/Tokens.xaml`): Segoe UI Variable. Type sizes: caption 11, secondary 12, body 13, emphasis 14,
  section 15. Controls are 32 DIP (28 compact). Radii: 4 small, 6 control, 10 card, 12 floating.
- **Palettes** (`DarkTheme.xaml`, `LightTheme.xaml`) hold semantic keys only. Both define every key; the pane contains no
  colours. A new key goes in both, and in `ThemeManager`'s high-contrast map. Use them as `DynamicResource`.
- **Styles** (`Styles.xaml`) are LightCalcs' control styles, with the ones Stickies does not use left out, plus a section of
  its own at the end. When a style changes in LightCalcs, copy it over rather than drawing a new one here.
- **Windows settings**: high contrast, "Text size" (the pane scales with it, layout included), "Animation effects" off
  and "Transparency effects" off.
- **Motion** (`UI/Motion.cs`): press feedback is instant, hover fades in over 100 ms and out over 150 ms.
- **One primary button at a time.** *Add* is the filled button while the list is all there is. Once a note is open, its next
  step is (*Resolve*, *Close note*, *Save*, *Add note*) and *Add* turns secondary.
- **Undo instead of a question.** Throwing away an unfinished note or deleting a stored one never asks first. The status line
  offers *Undo*. The one exception is taking the notes' cards off the web: that also removes what others added to them there,
  which Undo could not bring back, so the card asks.

## Easy for everyone

Stickies is used by people who open it once a month and by people who live in it. These rules serve both.

- **One name for a thing.** The window says *note*, never *issue*, *task* or *item* (the code still says `Issue`). A word on a
  button is the word in the text about it.
- **Say what to do, not what the state is.** The open note says whose turn it is and what the buttons are for
  (`IssueEditorViewModel.NextStep`). An empty list says why it is empty and offers the one step that helps
  (`PaneViewModel.ExplainEmpty`).
- **People are people.** Real names everywhere, "you" for the user. The Windows user name shows only when nothing better is known.
- **Never wait in silence.** While Revit waits for a click, the pane says so at the top (`Notice`). When Revit does not answer
  because one of its own tools runs, the pane says that after a moment (`RevitBusy`).
- **Mistakes are cheap.** A wrong spot can be clicked again, one's own note deleted, both undone, and typed text is never lost.
- **Decide only what only the user can.** Changes by two people are put together field by field; the user is asked only when both
  changed the same one.
- **Shortcuts are extra.** Everything has a button with a word or a tooltip; double-click, Enter, Ctrl+F and the ribbon's *Add
  note* (which can have a key in Revit) are the faster way for those who want it.

## The pane, from the top

1. **Header**: the plugin and the model it shows. On the right what views show, in a word (*Markers*, *Cards*, *Hidden*), with a
   menu to change it, and the **⋯** menu for what is rarely needed: how it works, appearance, the notes on the web, their
   folder, reload.
   Below it, only when needed, the notice about what to click.
2. **Search, filter, Add**, then *For you*, *Active*, *Done* and *All* with their counts. When a filter is on, a line says which
   one and clears it. *Active* is what a new user sees; the last choice is remembered.
3. **The list**, on a card. Each row answers three questions in this order: which one (its number, on a disc in its marker's
   colour, and its title), where it stands (status in words with an icon), and whose it is (*for you* in bold). Badges
   appear only for what is out of the ordinary: high or low priority, view not found, not saved.
4. **The open note**, on a card of its own. It opens for reading; the pencil turns the text into fields. The buttons for the next
   step are fixed at the bottom of the card, outside what scrolls, so they never need looking for.
5. **Status line**: how many notes are shown, or what just happened. After it one quiet line about the notes on the web, only on
   computers that are connected, and then notices about the folder.

Everything about the web copy is on one card above the list (`WebCardViewModel`), which opens from the menu or from that line,
never by itself. It asks one thing at a time: the code, then the project. Trouble with the web is never an error message: the notes
are fine, so it is said in the quiet line.

Status is never told by colour alone: there is always an icon and a word too.

## How it fits the dock

`UI/PaneLayout.cs` holds the rules, in DIPs at 100 % text size.

| Room for the pane | Arrangement |
| --- | --- |
| 700 or wider | The note beside the list (docked at the bottom, a wide window) |
| Narrower, and at least 500 high | The note under the list (docked at the side) |
| Narrower, and lower than 500 | One at a time: the open note takes the list's place, with a back button |

- Lower than 420 the header is slimmer, and in a wide pane the action buttons go to the right of the note.
- From a list width of 540 the status buttons sit beside the search. Under 290 they lose their counts, and in a note narrower than
  290 *Go to view* becomes an icon. In a pane narrower than 330 what views show is an icon too.
- The splitter's position is remembered on the computer, separately for the two arrangements that have one.
- The floating window (`PaneWindow`) puts its own buttons in the pane's header instead of adding a second title bar.

## Lists

The list is virtualized: only the rows in sight are built, however many notes there are. Two rules keep the rows tidy
when the pane is resized: the scroll bar lies over the list's padding, and a row takes its width from what the list shows
(`MasterList` and `MasterListItem` in `Styles.xaml`). The harness checks both in every layout.

## Checking a change

Run `Tests/UiHarness` and look at the pictures: every layout in dark and light, the high-contrast ones and the large text. Many
faults (cut edges, gaps, faint text) show only there.
