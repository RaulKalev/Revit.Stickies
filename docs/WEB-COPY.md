# The notes' copy on the web

Stickies can keep a second copy of a project's notes on a web page, so that people without Revit see them too. This page says
how, and what a server has to do for it. Nothing about any particular server is in Stickies: where to send the notes comes with
the code a person pastes.

Three rules come before everything else:

1. **The folder is the original.** Revit shows only what is in `_stickies`. The web copy never changes a note, and a web page that
   is slow, away or gone makes no difference to the notes.
2. **Nobody waits for it.** Copying starts once the list is on the screen and runs in the background. The pane says at most one
   line about it.
3. **Nothing is sent unless somebody asked for it.** Without a connected computer and a chosen project no request leaves Revit.

## What a person does

1. Copies a code from their account on the web page and pastes it in Stickies (**⋯** menu, *Show notes on the web…*). Once per
   computer.
2. Chooses the project the folder belongs to. One person does it for everyone who uses the folder.

One connected computer is enough: it sends all notes of the folder, also those of colleagues who have not connected. With
several, whoever saved a note sends it, and the others only look whether something is missing.

## Files

- `_stickies/web.json` and `_stickies/deleted/`: see [DATA-FORMAT.md](DATA-FORMAT.md).
- `%AppData%\Stickies\web.json`: the connection of this computer. Its key is encrypted by Windows for the signed-in user, so the file
  is of no use to anybody else or on another computer.

## The code

`stickies1_` followed by base64url (no padding) of a JSON object:

| Property | Meaning |
| --- | --- |
| `u` | The address the functions are under, ending with `/`. HTTPS only. |
| `k` | A public key, sent with every call as the header `apikey`. |
| `c` | The one-time code this computer gets its own key for. |
| `n` | What people call the page. Stickies uses it in its texts. |

## Calls

Each is a `POST` to `<u><function>` with a JSON object. PostgREST calls database functions in exactly this way.

| Function | Body | Answer |
| --- | --- | --- |
| `stickies_connect` | `p_code`, `p_computer`, `p_windows_user`, `p_version` | `{ "key", "person" }`: this computer's own key, told only once, and whose account it is |
| `stickies_disconnect` | `p_key` | |
| `stickies_projects` | `p_key` | `[{ "id", "name", "mine" }]`, in the order to show them |
| `stickies_link` | `p_key`, `p_folder`, `p_project`, `p_name` | the state, as below. A folder that is linked already moves to the project. |
| `stickies_unlink` | `p_key`, `p_folder` | |
| `stickies_state` | `p_key`, `p_folder`, `p_version` | `{ "project": { "id", "name" }, "notes": { id: seconds }, "deleted": { id: seconds }, "left" }` |
| `stickies_push` | `p_key`, `p_folder`, `p_notes`, `p_people`, `p_deleted` | `{ "changed", "failed": [{ "id", "error" }], "left" }` |

- `p_folder` is the `folderId` in `web.json`.
- `seconds` is when the note was last changed (or deleted), in Unix time.
- `p_notes` are notes as in their files, at most 50 at a time. `p_people` is `{ "<windows user>": "<real name>" }`, compared
  without regard to case. `p_deleted` is `[{ "id", "at" }]`.
- `left` is how much the server still has to put right by itself. Stickies calls `stickies_push` with nothing until it is 0.
- Errors are JSON with `code` and `message`: `28000` the code or key is not (or no longer) good, `STK01` the server does not know the
  folder. Everything without a `code`, and HTTP 429 and 5xx, counts as "away".

The server must ignore a note that is not newer than the one it has, so that a computer whose folder is behind undoes nothing and
sending twice changes nothing.

## What is sent

`stickies_state` says what the web has. Notes whose `modified` is later go, and so do notes it does not know. **A note that is
missing from the folder is never taken for deleted**: Dropbox may not have brought it yet. Only a file in `deleted/` says that
somebody meant it, and only when the note was not changed later.

| When | How soon |
| --- | --- |
| The folder is opened | after 3 seconds |
| This user saved or deleted a note | after 2 seconds; quick changes go together |
| A colleague's change arrived | after 20 to 35 seconds, asking first: their own computer has probably sent it |
| The web was away | after 30 seconds, then 1, 2, 5 and every 10 minutes |

A note the server could not take is written to the log and offered again only once it has changed.

`folderName` in `web.json` guards against a copied folder. When somebody starts a new project by copying an old one, `web.json`
comes along, but the folder's name no longer fits, so Stickies asks for the project again instead of writing into the old one.
