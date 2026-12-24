# The master architecture document

A map of the whole codebase, drawn as a pipeline: **columns are stages, in the order they run; rows are what is acted
on.** One box says what happens to one subject in one stage, and names the files that prove it. It describes what the
code does today, not what it should do. It lives in the repository so that every branch carries the map of its own code.

It is kept true by the architect review (`.claude/skills/architect-review/SKILL.md`): every pull request that changes code
or data brings this document up to date in the same pull request.

## Reading it

Draw the pages, then open the overview:

```powershell
node Docs/architecture/render.mjs
```

```powershell
Start-Process Docs/architecture/out/index.html
```

| Page | Stages | What it covers |
|---|---|---|
| `index` | all | Overview: six groups of stages by six rows. Double-click a box to open its page. |
| `1-world-and-plan` | 1 to 6 | Game start, world creation, world services, tile facts and water regime, feature plan and world-river corridor, rock beds. |
| `2-model-and-rivers` | 7 to 11 | Landscape model (erosion on a coarse grid), heights to metres, coast and sea floor, map river step, river result. |
| `3-layers-ground-terrain` | 12 to 16 | Layers worked out from the finished ground, ground classification, the game's grids overwritten, rock and cliffs, terrain, coast and the game's river graph. |
| `4-plants-and-colony` | 17 to 22 | Plant-stage layers, ecology and seeding, the game's plant pass, after fog, the running colony, save and load. |
| `5-support` | none | Not a sequence: settings and XML data, the equations file, shared toolboxes, overlays, map checks, unit tests and build. |

Rows, the same on every page that uses them:

| Row | What it holds |
|---|---|
| The game and the mod's hooks | The game's own steps and the patches that hang the mod on them. |
| Ground and rock | Heights, rock beds, terrain cover, cliffs. |
| Water | Rivers, lakes, sea, wetness. Page 2 splits this into "world rivers only" and "all rivers and streams". |
| Sediment and soil | What the water carries and lays down, soil depth, fertility. |
| Plants, light and climate | Plants, shade, temperature. |
| What is handed on, and how | Results passed between stages: saved layers, unsaved fields, static fields, returned values. |

Box colours: a step of the mod; the game's own step; a step that applies to world rivers only; saved or stored data; an
unsaved hand-over; XML data or settings; something a person looks at. Click a box for its full text and its files. An
arrow is a hand-over; click it for what is passed and by which mechanism.

Two companion files:

- `files.md` places every tracked file under `Source/`, `1.7/`, `Languages/` and `About/` in exactly one box.
- `duplicates.md` lists, per page, the quantities that more than one box works out on its own (the places where two
  parts of the code can disagree without an error) and what the authors could not confirm by reading.

## Keeping it true

The source is `pages/*.workflow.json` (one file per page, drawn by [Archify](https://github.com/tt-a1i/archify)) plus
`files.md` and `duplicates.md`. The drawn pages in `out/` are not committed; anyone can draw them again.

`node Docs/architecture/render.mjs --check` fails when:

- a tracked source file is not in `files.md`, is listed twice, or is listed under a page or box that does not exist;
- a file listed in `files.md` or cited by a box no longer exists in the last commit;
- a page breaks the drawing rules (two boxes in one cell, a label too long for its box, an arrow with no clear path).

What the check cannot see is whether the words are still true. That is the architect's part of the review: for every
file a change touches, read its box and ask whether the change adds, removes or reorders a step, moves work to another
stage or row, changes what is handed on or how, or starts or stops working out something another box also works out.

Rules for editing:

- Stages stay columns, in execution order, numbered across pages. A page holds at most six. A new stage that does not fit
  gets a new page; renumber the stages after it.
- At most one box per row and stage. A box sums up everything that happens to that row's subject in that stage, in order.
- Rows may be split, merged or added when that tells apart what is acted on, or who is responsible, more clearly. Keep a
  row's meaning the same on every page.
- Plain English. Never an internal label alone (an issue number, a rule number, a class name): say what it is in the
  same sentence. Label at most 20 characters, the line under it at most 24, the full text at most 1,100.
- Each box cites one to three files. Cite files, not line numbers.
- Only what the code does. No plans, wishes or decisions. What could not be confirmed goes in `duplicates.md` under
  "Not verified", not in a box.
- Commit, then run `node Docs/architecture/render.mjs`: cited files are checked against the last commit.

## Tools

`render.mjs` needs Node 18 or later and Archify 3.4 or later. It looks for Archify in the `ARCHIFY_HOME` environment
variable, then in `tools/archify/archify` under the repository or the main checkout, then in a `LivingLandscapes-tools` folder beside the main checkout. Drawing
needs Chrome or Edge; `--check` does not. `fsdev-shim.cjs` works round a Node-on-Windows quirk that makes Archify refuse
to write its output.

First written 24 December 2026 from a read of main at `f1a6be5`. Nothing in it was measured in the running game.
