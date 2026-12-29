# Known Flaky Tests

> **Stub from Crave.** This file is part of the `.agent_instructions` contract: Crave's skills
> read it for this project's own rules. Crave created it because the project had none, and never
> overwrites it. The text between `crave:begin` and `crave:end` markers is Crave's, because
> `/pr:merge-train` reads the table by its columns: Crave updates that text on install, and the
> project check fails if it is edited. Add a row for each test the project knows to be flaky, then
> delete this note. Keep the headings: skills cite them by name.

<!-- crave:begin about -->
This file lists the tests that fail at random, for reasons that have nothing to do with the change
under test. `/pr:merge-train` reads it when a pull request's CI fails, to decide whether it may
rerun the failed jobs and carry on, or must stop and report. Its script,
`.agents/crave/scripts/pr/merge_train.cs`, does the matching.

A failure counts as a known flake only when all three hold:

1. its test name matches an entry's **Test**;
2. its failure message or stack trace contains that entry's **Signature**;
3. the pull request changes none of the paths in that entry's **Covers**.

Then the train reruns the failed jobs once. A second failure, or any failure that misses one of the
three, stops the train. A failed job that names no failing test (a build or setup failure) is never
a flake.

Listing a test here is a stopgap, not a fix. Each entry names the issue that tracks fixing it, and
the row goes when that issue closes.
<!-- crave:end about -->

## Known flaky tests

<!-- crave:begin flaky-format -->
One row per flaky test. The columns are:

- **Test**: the test's name as the test runner reports it in a failed job. A `*` stands for any run
  of characters, so `Orders.Tests.When_the_sweeper_runs*` covers each case of a parameterised test.
- **Signature**: text that appears in that test's failure message or stack trace when it fails for
  the known reason, for example `Expected 1 but was 0` or `TimeoutException`. A failure without it
  is a different failure. Pick text that is specific to the flake.
- **Covers**: the paths, each in backticks and separated by commas, of the test's own file and the
  code under it. A file matches itself; a path ending in `/` matches everything below it. A pull
  request that changes one of them could be causing the failure, so it cannot be passed off as a
  flake.
- **Issue**: the issue that tracks the flake, as `#123`. A pull request that closes it is ordered
  first in a merge train.

| Test | Signature | Covers | Issue |
|---|---|---|---|
<!-- crave:end flaky-format -->
