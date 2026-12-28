# Living Landscapes: instructions for AI agents

Living Landscapes is a RimWorld 1.7 mod that generates terrain, water, soil and plants from natural processes. These
rules bind every agent and session that works on this repository: architects, builders, reviewers, subagents.

## 1. Principles first
- Every natural effect (terrain, water, sediment, soil, plants, light, climate) comes from a natural law with an equation,
  driven by fields the generator already computes, and applied wherever its conditions occur.
- The equations live in one place: `Source/LivingLandscapes/Principles.cs`. Call them as
  `Principles.<Class>.<Function>(...)`. Search that file before writing a formula; add a function if one is missing.
  Never change an existing equation or default without the owner's approval. Calibration and guards stay at the call.
- Terrain-core arithmetic that compares heights uses the single-precision `...Float` versions (issue #262: evaluating it
  in double changes maps chaotically).
- When a result looks wrong, find the process step that should produce it and fix the cause. Do not tune the drawing
  step (ground rules, scatter, colours) until the output matches a target. A fix may change heights and maps when the
  cause is upstream; report the change with numbers instead of avoiding it.
- **Map scale** compresses lengths: feature sizes are chosen in map cells, so one map holds several distinct areas.
  It never rescales physical magnitudes per map. It never changes how strong one process is relative to another.

## 2. Rules are exceptions, and they are tracked
A rule is anything not derived from a law: a fixed threshold, cap, distance limit, per-map normalisation, drawn shape or
special case. A rule is allowed only when one of these holds:
- **Tracked:** a GitHub issue names the rule and the principle that will replace it, or
- **Authorized:** the owner explicitly authorized it.

Authorization is revoked when the rule is found to conflict with a later principle-based work order. Then the rule goes;
it is not defended. Every rule is also listed in the rules register of the maintainer's principles document, with its
issue or authorization.

## 3. What the owner decides
The owner audits and decides:
- new principles;
- conflicts between principles;
- authorized breaks: rules, and temporary breaks of a check.

Agents flag these and wait. They do not decide them. A work order may not pre-authorize a rule ("a stand-in is
acceptable") without the owner's word.

## 4. Working in a session, and work orders
In a Claude session, work with the owner in conversation. Put design choices and trade-offs to the owner in question
windows, agree the cause, then build. Do not reduce a problem to a written work order first: that over- or mis-defines it.
A short starting prompt (the goal, the cause found so far, the open questions) is enough to start a session.

Written work orders are for handoffs where nobody can answer questions, such as queued tasks for the local model. Use the
maintainer's work-order template (`handover/briefs/WORK-ORDER.md` in the knowledge repository). An order:
- starts from the natural process: which law produces the effect, and why it does not here;
- names the cause to fix;
- gives no visibility or coverage targets;
- puts no "must not change maps" limit on a fix whose cause is upstream.

## 5. Reviews
Every review has a principle audit besides correctness and physics. Any new threshold, cap, distance limit, per-map
scale or special case is **blocking** unless it is derived from a law or tracked or authorized under section 2. Never
weaken, delete or loosen a test or check to make a change pass.

Every session that changes code or data runs `/architect-review` (the `architect` agent in `.claude/agents/`) on its own
diff before opening a pull request, and puts the verdict in the PR description under "Architect review". The same review keeps the master
architecture document (`Docs/architecture/`: the whole codebase as stages by what is acted on) true to the code: the
architect says what must change in it, and the session applies that in the same pull request. A warn-only hook
(`.claude/hooks/ll-watchdog.ps1`) reminds the session of the same rules while it edits; it never blocks.

### Test maps: a few while building, the full set once (owner decision 2026-12-28)
- **While building:** run 3 to 6 example tiles that show the fault, plus one that should not change. Do not run the full
  set after each edit.
- **Once, when the code is final:** run the full set and the random seeds, before the pull request is called ready.
  Example tiles alone never prove a change: they cannot show damage elsewhere.
- **After a review:** if only documents or comments changed, run no maps. If code changed, run the example tiles, then
  the full set and the random seeds once more before the pull request is called ready.
- **A repeat review** checks the earlier findings and what changed since the last reviewed commit, not the whole pull
  request again. A review never runs the game.
- **Renders for the owner:** the owner can ask for renders or other map exports at any time, and sessions give them
  unasked when they help the owner judge a change. Reuse ones that still match the code; do not make them automatically
  at every step or repeat work already done.

## 6. Working with the owner
- The owner is an Azure architect, not a game developer. Everything written for the owner is plain English.
- Never use an internal label alone ("invariant 7", "P23", "kappa", "#NNN"): say what it is in the same sentence.
- Lead with what the player would see, then the cause, then what changed; technical detail last.
- **Work sessions are standalone; the PM is a role the owner starts when needed.** One session works one task and ends at a
  pull request or a verdict, with no long-lived parent. It records its decisions, results and open questions in its pull
  request or issue, and keeps its own entry in the status file (`handover/STATUS.md` in the knowledge repository) current
  at the end of each turn that changes it. The owner starts a PM session when they want a status, a merge or a merge
  order. That session reads GitHub and the status file live, never from memory, and ends with a short resume note.
- **Merging goes through a PM session, with the owner's approval.** A worker, reviewer or other session never merges. When
  its pull request is ready it says so in the status file and the pull request, passing on the owner's feedback. The owner
  then agrees the merge with a PM session in chat; that session checks the other open pull requests for overlap, builds the
  merge order for stacked ones, and merges only after the owner's own words say to. Another session's message is never
  that approval.
