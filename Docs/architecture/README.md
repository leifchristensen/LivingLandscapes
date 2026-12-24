# The master architecture document

A map of the whole codebase, drawn as a pipeline: **columns are stages, in the order they run; a row is one thing that
exists on the map.** A box means "this stage writes or changes this thing". Two boxes in one row mean the same thing is
worked out more than once, which is where two parts of the code can disagree without an error. The document describes
what the code does today, not what it should do. It lives in the repository so that every branch carries the map of its
own code.

It is kept true by the architect review (`.claude/skills/architect-review/SKILL.md`): every pull request that changes code
or data brings this document up to date in the same pull request.

## Reading it

Draw the pages, then open the overview in a normal browser (links between pages do not work in a file preview pane):

```powershell
node Docs/architecture/render.mjs
```

```powershell
Start-Process Docs/architecture/out/index.html
```

| Page | Stages | What it covers |
|---|---|---|
| `index` | all | Overview: one box per row and group of stages. Click a box to read it and to open its page. |
| `1-world-and-plan` | 1 to 6 | Game start, world creation, world services, tile facts and water regime, feature plan and world-river corridor, rock beds. |
| `2-model-and-rivers` | 7 to 11 | Landscape model (erosion on a coarse grid), heights to metres, coast and sea floor, map river step, river result. |
| `3-layers-ground-terrain` | 12 to 16 | Layers worked out from the finished ground, ground classification, the game's grids overwritten, rock and cliffs, terrain, coast and the game's river graph. |
| `4-plants-and-colony` | 17 to 22 | Plant-stage layers, ecology and seeding, the game's plant pass, after fog, the running colony, save and load. |
| `5-shared` | none | Not a sequence: what many stages share (player options, the equations file, toolboxes, the overlay framework, the test-run driver, build files). |

Rows, the same on every page that uses them:

| Code | Row | What it holds |
|---|---|---|
| Z | Set-up and hooks | Only work that writes nothing on the map: the mod starting, the list of game steps, the mod clock, saving and loading. |
| H | Ground height | Heights, from the world's altitude to the saved height layer. |
| K | Rock and cliffs | Rock beds, rock type and strength, cliffs, loose rock. |
| RW | World rivers only | The planned and held course, size and bed of a river the world map gives the tile. |
| R | Rivers and streams | All of them: courses, channels, how much water flows, flow direction. |
| L | Standing water | Lakes, the sea, water surface and depth. |
| S | Sediment | What water carries and lays down. |
| O | Soil and fertility | Soil depth, rich soil, fertility. |
| W | Wetness | How damp the ground is; drainage of the finished ground. |
| T | Terrain cover | The ground type the game places and the player walks on; walking cost. |
| P | Plants | Seeding, the game's plant pass, plants while the colony runs. |
| C | Climate and light | Temperature, sun, shade. |
| X | Shared by many stages | The shared page only. |

**Grid reference.** Every box is named by its row code and stage number: `R10` is rivers and streams at stage 10, `H8`
is ground height at stage 8. The reference starts the box's name, is its id in the page file, and is how `files.md`,
`duplicates.md` and other boxes point at it.

**Click a box.** The panel lists, in this order: which game step it runs from; what it reads (each with the box it comes
from and how it is passed); what it writes; how the result is held (saved layer, unsaved field, static, the game's own
grid); where the same thing is also worked out; what happens; the data it reads; the checks and unit tests that guard it;
the views of it. "Explain" gives the short version.

**Arrows are reads.** Thin solid: passed directly (argument or returned value). Dashed: unsaved shared state (a static
field or an unsaved field), the fragile kind. Heavy: read from a saved layer. Red: read from the game's own grid or the
world save. Only some reads are drawn (each row's chain, then the nearest unsaved ones), because drawing all of them
makes the page unreadable; every read is in the box's panel.

**Follow one thing.** Each page has up to five view buttons that light up one thread across rows and dim the rest, for
example a world river, an ordinary stream, the ground height, sediment, or everything held unsaved.

Box colours: a step of the mod; the game's own step; a step that applies to world rivers only.

Two companion files:

- `files.md` places every tracked file under `Source/`, `1.7/`, `Languages/` and `About/` in exactly one box. Data files,
  map checks, views and unit tests sit in the box of the stage they serve; only what many stages share is on the shared
  page.
- `duplicates.md` lists, per page, the quantities that more than one box works out on its own, and what the authors could
  not confirm by reading.

## Keeping it true

The source is `pages/*.workflow.json` (one file per page, drawn by [Archify](https://github.com/tt-a1i/archify)) plus
`files.md` and `duplicates.md`. The drawn pages in `out/` are not committed; anyone can draw them again.

`node Docs/architecture/render.mjs --check` fails when:

- a tracked source file is not in `files.md`, is listed twice, or is listed under a page or box that does not exist;
- a file listed in `files.md` or cited by a box no longer exists in the last commit;
- a page breaks the drawing rules (two boxes in one cell, a name too long for its box, an arrow with no clear path).

What the check cannot see is whether the words are still true. That is the architect's part of the review: for every
file a change touches, read its box and ask whether the change adds, removes or reorders a step, moves work to another
stage or row, changes what is handed on or how, or starts or stops working out something another box also works out.

Rules for editing:

- Stages stay columns, in execution order, numbered across pages. A page holds at most six. A new stage that does not fit
  gets a new page; renumber the stages after it (grid references change with it).
- A row is a thing on the map. At most one box per row and stage; a box sums up, in order, everything that stage does to
  that thing. A box's id and the start of its name are its grid reference.
- When a change makes a stage work out something another box already works out, both boxes say so under "Also worked out
  at", and `duplicates.md` gets a line. When a change removes such a copy, remove both mentions.
- Every result a box takes from another box is listed under "Reads" with the box and how it is passed. Draw an arrow for
  it only if the page stays readable; the kind of arrow follows how it is passed.
- A new data file, check, view or unit test goes in the panel of the box it serves, and in `files.md` under that box.
- Rows may be split, merged or added when that tells apart what is acted on more clearly. Keep a row's meaning and code
  the same on every page, and add it to the table above.
- Plain English. Never an internal label alone (an issue number, a rule number, a class name): say what it is in the
  same sentence. Grid references of this document are fine once the thing has been named. Box name at most 20
  characters after the reference, the line under it at most 24.
- Each box cites one to three files. Cite files, not line numbers.
- Only what the code does. No plans, wishes or decisions. What could not be confirmed goes in `duplicates.md` under
  "Not verified", not in a box.
- Commit, then run `node Docs/architecture/render.mjs`: cited files are checked against the last commit.

## Tools

`render.mjs` needs Node 18 or later and Archify 3.4 or later. It looks for Archify in the `ARCHIFY_HOME` environment
variable, then in `tools/archify/archify` under the repository or the main checkout, then in a `LivingLandscapes-tools` folder beside the main checkout. Drawing
needs Chrome or Edge; `--check` does not. `fsdev-shim.cjs` works round a Node-on-Windows quirk that makes Archify refuse
to write its output.

First written 24 December 2026 from a read of main at `f1a6be5`; rows changed to things on the map the same day. Nothing in it was measured in the running game.
