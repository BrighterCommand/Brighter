# Spec 0039 — `/refactor:modules`

**Created:** 2026-10-27

## Feature

A `/refactor:modules` flow for improving Brighter's modularity one refactoring at a time, without
breaking existing consumers (no namespace changes; public API fixed between versions except for
types marked `[EditorBrowsable(EditorBrowsableState.Never)]`).

The flow is `suggestion → evaluate → ✋ approve → ADR → tasks → /spec:implement → smells`. It keeps
its state in `specs/NNNN-…/` like any other spec and differs from `/spec:*` only up to `tasks.md`.
Evaluate and smells both rerun the coupling (Ca/Ce/I from `ProjectReference`) and visibility
(% public types) measurements, so each refactoring records its before and after.

Originated in [GitHub issue #4659](https://github.com/BrighterCommand/Brighter/issues/4659): the
modularity analysis and the decisions recorded in its comments.

## Paused

Paused after the first requirements review (NEEDS WORK, 6 findings at threshold 60). This spec is
blocked on a prerequisite spec for **routing slips**. That spec introduces a `.flow` file naming the
route a spec takes to an approved `tasks.md`, defines today's route as the default `feature` flow,
and makes the `/spec:*` commands follow the slip instead of a fixed route. Once it lands, this spec
declares a `modules` slip and builds the `/modules:*` commands. Review finding 2 (`/spec:*` guidance
sends a modules spec to `/spec:design` and `/spec:tasks`) is resolved by that spec. The remaining
findings are worked against the slip design. NFR-4's "no `/spec:*` command is modified" will be
rewritten accordingly.

## Status

- [ ] Requirements (`/spec:requirements`)
- [ ] Design / ADR (`/spec:design`)
- [ ] Adversarial review rounds
- [ ] Task breakdown (`/spec:tasks`)
- [ ] Implementation (`/spec:implement`)

## Next steps

Run `/spec:requirements` to draft `requirements.md` for this spec.
