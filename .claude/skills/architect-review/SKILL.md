---
name: architect-review
description: "Run before opening any pull request that changes code: the architect agent reviews this session's own diff against the repository's CLAUDE.md vision and reports blocking findings in plain English (unregistered threshold or cap, copied equation, changed existing equation, weakened test, height comparison not in single precision)."
argument-hint: "[base branch, default origin/main]"
user-invocable: true
---

# Architect review (the gate before a pull request)

Every session that changes code under `Source/` or data under `1.7/` runs this on its own work **before** opening or
updating a pull request. It takes one agent run, no build and no test maps: do not start a battery because a review is
due. Which maps to run, and when, is in `CLAUDE.md` section 5 ("Test maps").

## Steps
1. Make sure your work is committed (the review also reads uncommitted changes, but the PR text must match what is pushed).
2. Run `git fetch origin main` (or the base given as the argument).
3. Start the `architect` agent (Agent tool, `subagent_type: "architect"`). If your session does not list an `architect`
   agent (agents are read when a session starts, from the checkout the session was cut from, so a session cut from an old
   `main` or started before the agent was merged lacks it): first run `git merge origin/main` (or `git fetch origin main`
   and read the file from there), then start a general-purpose agent whose prompt is the full text of
   `.claude/agents/architect.md` (read it from your checkout, or `git show origin/main:.claude/agents/architect.md`),
   followed by the brief below. Say in the PR that the fallback was used. Never skip the review because the agent is not
   registered. Brief: the branch name, the base, the issue or
   principle the change claims to implement, and any owner approval you were given (quote it with its date). Do **not**
   tell it what you expect it to find, and do not hand it your own conclusion.
4. Read its report. Then:
   - **FAIL (any BLOCKING finding):** fix the cause, or if the finding is an owner decision (a new principle, a conflict
     between principles, authorizing a rule or a temporary break of a check), ask the owner in a question window and wait.
     Never weaken, delete or loosen a test or check to make the review pass. Never authorize a rule yourself. Run a
     repeat review after fixing (see "Repeat reviews").
   - **CONCERNS or NOT ASSESSED:** fix what you can; carry the rest into the PR description as written.
   - **PASS:** carry on.
5. **Bring the master architecture document up to date** (`Docs/architecture/`, the map of the whole codebase by stage
   and by what is acted on; how it works is in `Docs/architecture/README.md`). The architect's report lists the edits
   under "Architecture document". Apply them exactly, in plain English, to the page files
   (`Docs/architecture/pages/*.workflow.json`) and to `Docs/architecture/files.md`; commit; then run
   `node Docs/architecture/render.mjs` from the repository root. It must print PASS (it checks that every source file
   has a place and that every file a box cites exists in the last commit, then draws the pages into the git-ignored
   `Docs/architecture/out/`). Run a repeat review if the edits were more than wording. The document changes in the same
   pull request as the code, never in a later one. `UP TO DATE` needs no edit; say so in the PR.
6. Put the final verdict and any open items in the pull request description under the heading `Architect review`, in plain
   English: the verdict, the rules the change adds (with the issue that tracks each), what changed in the master
   architecture document (which boxes, or "up to date"), and what was not assessed. A PR with
   an unresolved BLOCKING finding says so in its first paragraph.
7. The owner merges. Do not merge, and do not enable auto-merge.

## Repeat reviews (owner decision 2026-12-28)
A second or later review of the same branch covers the earlier findings and what changed since, not the whole diff again.
- Add to the brief: the last reviewed commit (full hash) and that review's findings, word for word. Do not say which of
  them you think are fixed.
- Give no last reviewed commit, and so get a full review, when that commit is no longer in the branch's history (a rebase)
  or the earlier review ended `NOT ASSESSED` or was cut off.
- Maps after a review: none if only documents or comments changed. If code changed, the example tiles, then the full set
  and the random seeds once more before the pull request is called ready.
- In the pull request, name the commit of the last full review and of each repeat review.

## Reviewing a pull request from outside (owner decision 2026-12-17)
A review run on someone else's pull request (the PM session, on request or when a PR note arrives) must reach the session
that owns the branch without the owner passing it on. The route is a pull request comment:
1. Run the `architect` agent on the PR's diff (`gh pr diff <n>`; the branch need not be checked out). Same brief rules as
   above.
2. Post the verdict as **one comment** on the PR with `gh pr comment <n> --body-file <file>`, headed `Architect review
   (outside)`. Plain English: the verdict (PASS / CONCERNS / FAIL), each blocking finding with the file and what to do about it,
   the edits the master architecture document needs (page, box, new text), and what was not assessed. The repository is public: no private paths, no text from `tools/ref`, no content of the
   local-only rules register (cite the rule number and its tracking issue only).
3. A session whose PR has Auto-fix on is woken by the desktop app when the comment arrives. It acts on the findings as
   review feedback: fixes the cause, or asks the owner in a question window for anything that is the owner's decision. A
   comment never authorizes a rule or an exception. Run a repeat review after the fix and post the new verdict as a new
   comment.
4. If the session's Auto-fix is off, the comment still stands as the record; the PM session says so to the owner in one line.

## When to skip
Documentation-only changes and changes that touch only files outside `Source/` and `1.7/` (for example `.github/`) may skip
the review; say "architect review skipped: no code or data changed" in the PR description. Anything else runs it. A change to
`Docs/architecture/` alone still runs `node Docs/architecture/render.mjs`, which must print PASS.
