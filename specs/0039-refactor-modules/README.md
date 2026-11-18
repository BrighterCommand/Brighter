# Spec 0039 — `/refactor:modules`

**Created:** 2026-10-27

## Feature

A `/refactor:modules-*` flow for improving Brighter's modularity one refactoring at a time, without
breaking existing consumers (no namespace changes; public API fixed between versions except for
types marked `[EditorBrowsable(EditorBrowsableState.Never)]`).

The flow is `suggestion → evaluate → ✋ approve → ADR → tasks → /spec:implement → check`. It keeps
its state in `specs/NNNN-…/` like any other spec and follows its own routing slip up to `tasks.md`.
Evaluate and smells both rerun the coupling (Ca/Ce/I from `ProjectReference`) and visibility
(% public types) measurements, so each refactoring records its before and after.

Originated in [GitHub issue #4659](https://github.com/BrighterCommand/Brighter/issues/4659): the
modularity analysis and the decisions recorded in its comments.

## Routing

Spec 0040 (routing slips) has landed. This flow declares a `refactor-modules` slip
(`.claude/flows/refactor-modules.flow`): `evaluation → requirements → design → tasks`, with
`/refactor:modules-approve` as the ✋ gate and `/refactor:modules-check` as a detour from the hand-off.
The commands are `/refactor:modules-survey|suggest|evaluate|approve|design|tasks|check`. The first
requirements review's findings are being reworked against that model.

## Status

- [ ] Requirements (`/spec:requirements`)
- [ ] Design / ADR (`/spec:design`)
- [ ] Adversarial review rounds
- [ ] Task breakdown (`/spec:tasks`)
- [ ] Implementation (`/spec:implement`)

## Next steps

Run `/spec:requirements` to draft `requirements.md` for this spec.
