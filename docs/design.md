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
  step is (*Resolve*, *Close*, *Save*, *Add issue*) and *Add* turns secondary.
- **Undo instead of a question.** Throwing away an unfinished note never asks first. The status line offers *Undo*.

## The pane, from the top

1. **Header**: the plugin and the model it shows. On the right the two switches for what views show (markers, cards), and
   the **⋯** menu for what is rarely needed: appearance, the issue folder, reload.
2. **Search, filter, Add**, then the status buttons with their counts. When a filter is on, a line says which one and clears it.
3. **The list**, on a card. Each row answers three questions in this order: which one (its number, on a disc in its marker's
   colour, and its title), where it stands (status in words with an icon), and whose it is (*for you* in bold). Badges
   appear only for what is out of the ordinary: high or low priority, view not found, not saved.
4. **The open issue**, on a card of its own. It opens for reading; the pencil turns the text into fields. The buttons for the next
   step are fixed at the bottom of the card, outside what scrolls, so they never need looking for.
5. **Status line**: how many issues are shown, or what just happened. Notices about the folder come after it.

Status is never told by colour alone: there is always an icon and a word too.

## How it fits the dock

`UI/PaneLayout.cs` holds the rules, in DIPs at 100 % text size.

| Room for the pane | Arrangement |
| --- | --- |
| 700 or wider | The issue beside the list (docked at the bottom, a wide window) |
| Narrower, and at least 500 high | The issue under the list (docked at the side) |
| Narrower, and lower than 500 | One at a time: the open issue takes the list's place, with a back button |

- Lower than 420 the header is slimmer, and in a wide pane the action buttons go to the right of the issue.
- From a list width of 540 the status buttons sit beside the search. Under 300 they lose their counts, and in an issue narrower than
  290 *Open view* becomes an icon.
- The splitter's position is remembered on the computer, separately for the two arrangements that have one.
- The floating window (`PaneWindow`) puts its own buttons in the pane's header instead of adding a second title bar.

## Lists

The list is virtualized: only the rows in sight are built, however many issues there are. Two rules keep the rows tidy
when the pane is resized: the scroll bar lies over the list's padding, and a row takes its width from what the list shows
(`MasterList` and `MasterListItem` in `Styles.xaml`). The harness checks both in every layout.

## Checking a change

Run `Tests/UiHarness` and look at the pictures: every layout in dark and light, the high-contrast ones and the large text. Many
faults (cut edges, gaps, faint text) show only there.
