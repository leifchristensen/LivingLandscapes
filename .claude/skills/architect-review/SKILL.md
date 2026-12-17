---
name: architect-review
description: "Run before opening any pull request that changes code: the architect agent reviews this session's own diff against the repository's CLAUDE.md vision and reports blocking findings in plain English (unregistered threshold or cap, copied equation, changed existing equation, weakened test, height comparison not in single precision)."
argument-hint: "[base branch, default origin/main]"
user-invocable: true
---

# Architect review (the gate before a pull request)

Every session that changes code under `Source/` or data under `1.7/` runs this on its own work **before** opening or
updating a pull request. It takes one agent run and no build.

## Steps
1. Make sure your work is committed (the review also reads uncommitted changes, but the PR text must match what is pushed).
2. Run `git fetch origin main` (or the base given as the argument).
3. Start the `architect` agent (Agent tool, `subagent_type: "architect"`). Brief: the branch name, the base, the issue or
   principle the change claims to implement, and any owner approval you were given (quote it with its date). Do **not**
   tell it what you expect it to find, and do not hand it your own conclusion.
4. Read its report. Then:
   - **FAIL (any BLOCKING finding):** fix the cause, or if the finding is an owner decision (a new principle, a conflict
     between principles, authorizing a rule or a temporary break of a check), ask the owner in a question window and wait.
     Never weaken, delete or loosen a test or check to make the review pass. Never authorize a rule yourself. Run the
     review again after fixing.
   - **CONCERNS or NOT ASSESSED:** fix what you can; carry the rest into the PR description as written.
   - **PASS:** carry on.
5. Put the final verdict and any open items in the pull request description under the heading `Architect review`, in plain
   English: the verdict, the rules the change adds (with the issue that tracks each), and what was not assessed. A PR with
   an unresolved BLOCKING finding says so in its first paragraph.
6. The owner merges. Do not merge, and do not enable auto-merge.

## When to skip
Documentation-only changes and changes that touch only files outside `Source/` and `1.7/` (for example `.github/`) may skip
the review; say "architect review skipped: no code or data changed" in the PR description. Anything else runs it.
