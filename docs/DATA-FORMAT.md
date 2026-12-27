# Stickies data format

Stickies keeps a project's notes as plain JSON files in a `_stickies` folder, normally next to the model (the central
file for workshared models). The files are meant to be synced (Dropbox), backed up, and read by other tools, for
example to load statistics into a database.

```
<project folder>/
  _stickies/
    project.json            which model the folder was set up for
    active/                 one file per note: <id>.json
    archive/                done notes, one file per month: YYYY-MM.json (a JSON array of notes)
    people/                 one file per person: <user name>.json
    web.json                only with a copy on the web: the project the notes belong to there
    deleted/                only with a copy on the web: one file per deleted note: <id>.json
    compact.lock            present only while a Stickies session is archiving
```

Personal settings (which notes the list shows, filters, sort, marker and card visibility, a chosen folder) are never stored here. They live on
each computer in `%AppData%\Stickies\projects\<modelGuid>-<hash of the model's path>.json`.

## Conventions

- UTF-8 JSON, camelCase property names.
- Every file starts with `schemaVersion` (currently `1`). Readers ignore properties they don't know, so the format can
  grow. A version of Stickies never overwrites a note written by a newer version.
- Enum values are camelCase strings: status `open` | `inProgress` | `resolved` | `closed`, priority
  `low` | `normal` | `high`.
- Times are ISO 8601 with the local offset, to the second: `2026-10-14T09:30:12+03:00`.
- Lengths and points are in **metres**, in the model's internal coordinates. Directions are unit vectors.
- Views and elements are referenced by Revit **UniqueId**, never ElementId.
- People are Windows user names (no sign-in). `people/` tells their real names.

## project.json

```json
{
  "schemaVersion": 1,
  "modelGuid": "22487c0e-321d-4e8c-be66-04fce934fdb7-00000687",
  "projectName": "P123_EN"
}
```

`modelGuid` is the model's `ProjectInformation.UniqueId`. The central model and its local copies share it, but so do all
projects made from the same template, so it does not identify a project on its own.

## A note: active/&lt;id&gt;.json

```json
{
  "schemaVersion": 1,
  "id": "20261014-093012-a3f9c1",
  "number": 12,
  "title": "Camera too close to door",
  "body": "Move VVS-03 at least 500 mm from the frame",
  "status": "inProgress",
  "priority": "high",
  "author": "raul",
  "assignee": "joonas",
  "created": "2026-10-14T09:30:12+03:00",
  "modified": "2026-10-14T10:02:00+03:00",
  "resolvedBy": null,
  "resolvedAt": null,
  "model": {
    "guid": "22487c0e-321d-4e8c-be66-04fce934fdb7-00000687",
    "name": "P123_EN"
  },
  "location": {
    "point": [12.345, 6.789, 3.0],
    "elementUniqueId": "7a1c0e2b-...-00041f2a",
    "elementCategory": "Communication Devices"
  },
  "view": {
    "uniqueId": "...",
    "name": "EN_2_korrus_VVS",
    "type": "FloorPlan",
    "sectionBox": null,
    "orientation": null,
    "zoomCorners": [[0.0, 0.0, 0.0], [30.0, 20.0, 0.0]]
  },
  "comments": [
    { "author": "joonas", "at": "2026-10-15T08:00:00+03:00", "text": "Moved it 600 mm to the left." }
  ]
}
```

| Field | Meaning |
| --- | --- |
| `id` | `yyyyMMdd-HHmmss-xxxxxx`: creation time plus 6 random hex digits. Also the file name. |
| `number` | The number on the marker: one more than the highest in the folder when the note was made. Optional. |
| `status`, `priority` | See *Conventions*. Anyone may start, resolve or reopen a note; only its `author` closes it. |
| `assignee` | Whom the note is for. Whoever starts or resolves a note that is for nobody becomes its assignee. Optional. |
| `resolvedBy`, `resolvedAt` | Set when the note is resolved (or closed without being resolved); cleared when reopened. |
| `model` | The model the note was made in: its `ProjectInformation.UniqueId` and its file name without `.rvt` (the central file for workshared models). Missing in notes made before version 0.3. |
| `location.point` | Where the marker sits. `elementUniqueId` / `elementCategory` are set when the note is about one element. |
| `view.type` | Revit view type: `FloorPlan`, `CeilingPlan`, `Section`, `Elevation`, `ThreeD`, ... |
| `view.sectionBox` | 3D views: `min`, `max` (metres, in the box's own coordinates) and `transform` (12 numbers: origin, basisX, basisY, basisZ). `null` when the view had no section box. |
| `view.orientation` | 3D views: `eye` (metres), `forward`, `up`. |
| `view.zoomCorners` | 2D and orthographic 3D views: lower-left and upper-right corners of what was on screen. |

## A person: people/&lt;user name&gt;.json

```json
{
  "schemaVersion": 1,
  "user": "joonas",
  "name": "Joonas Tamm"
}
```

Written by that person's own Stickies when they open the project, and again if their name changes. The file name is the user
name in lower case. `name` is the name Windows knows, and missing when it knows none. Notes keep the user name; the real
name is only shown.

## The copy on the web: web.json and deleted/&lt;id&gt;.json

Only in folders whose notes are also shown on a web page ([WEB-COPY.md](WEB-COPY.md)). The files here stay the original.

```json
{
  "schemaVersion": 1,
  "folderId": "6f3c1d0a-5f0e-4d1b-9a53-0c8f6d1f2b77",
  "folderName": "P123 School",
  "project": { "id": "...", "name": "P123 School" },
  "linkedBy": "raul",
  "linkedAt": "2026-12-27T10:00:00+02:00"
}
```

`folderId` is what the web copy knows this folder by. `folderName` is the name of the folder that `_stickies` was in when the project
was chosen. If it no longer fits, the folder was copied or renamed, and Stickies asks for the project again. Nothing in this file
opens anything.

```json
{
  "schemaVersion": 1,
  "id": "20261014-093012-a3f9c1",
  "at": "2026-12-27T10:05:00+02:00"
}
```

Says that somebody deleted the note on purpose, so that it can be told from a file that is only missing. Removed when the
note comes back (*Undo*), or after 180 days.

## How files change

- A note is written atomically: to a temporary `*.tmp` file next to it, then renamed over the old file. Readers skip
  `*.tmp` files.
- A change rewrites only that note's own file. When someone else changed the note after it was
  opened, Stickies makes the change again on their version. If both changed the same field, it asks the user first.
- A note its author added by mistake can be deleted: the file is removed. Stickies offers that only while nobody else has
  commented on, started or resolved the note, and never for an archived one.
- Files that are not named like a note (for example Dropbox *"conflicted copy"* files) are never loaded, only
  reported.
- **Archiving:** a note that is resolved or closed and unchanged for 7 days is merged into
  `archive/<month it was resolved>.json` and then removed from `active/`. Only one session archives at a time (the one
  holding `compact.lock`). A note can be in `active/` and in the archive at once (it was reopened); the `active/` copy
  is the current one.
