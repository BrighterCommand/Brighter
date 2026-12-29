# Crave in this repository

Crave is BrighterCommand's shared library of agentic workflows: specifications (`/spec:*`),
test-first development (`/tdd:test-first`), bugfixes (`/bugfix:*`), ADRs (`/adr`), refactoring
(`/refactor:*`) and merging batches of pull requests (`/pr:merge-train`). It lives in its own repository, <https://github.com/BrighterCommand/Crave>, and
is installed into projects such as this one. This file is installed with it.

To learn the workflows, start with `.claude/commands/README.md`, then the README in each family's
folder (`.claude/commands/spec/README.md` and so on).

## What Crave owns here

| Path | Owner |
|---|---|
| Files under `.claude/commands/` and `.agents/crave/` that `.crave.lock` lists | Crave |
| Text between `<!-- crave:begin … -->` and `<!-- crave:end … -->` in `.agent_instructions/*.md`, `AGENTS.md` and `CLAUDE.md` | Crave |
| `.crave.lock`: which Crave commit is installed, and a hash of each Crave file and section | Crave (written by the installer) |
| Everything else in `.agent_instructions/`, `AGENTS.md` and `CLAUDE.md` | The project |
| Skills of the project's own, in folders `.crave.lock` does not list (for example `.claude/commands/test-infra/`) | The project |

**Project facts go in `.agent_instructions/`, not in the skills.** A skill says "use the test
command in `build_and_development.md`"; the project's file says what that command is. That is how
one set of skills serves every project.

## Do not edit Crave's files here

Change a Crave skill, script, flow or Crave section **in Crave**, then install the new version
here. An edit made only in this repository:

- fails the project check (`dotnet run .agents/crave/check.cs`), because the file no longer matches
  its hash in `.crave.lock`;
- **blocks every later install**: the installer refuses to write anything while a Crave file has
  local edits, and the only way past is `--force`, which overwrites the file and loses the edit.

If you have already edited one, copy the change into a Crave branch, open a PR there, and install
the merged version here; or, if the change is a project fact, move it into `.agent_instructions/`
and revert the Crave file.

A skill that only makes sense for this project belongs in a folder of its own under
`.claude/commands/`, outside `.crave.lock`. Crave never touches it. If it later proves useful
elsewhere, it can be generalised into Crave.

## Updating and checking

With a checkout of Crave (the .NET 10 SDK and git are needed), run its `crave.cs` from any
directory; it installs the Crave it belongs to:

```bash
dotnet run <crave>/crave.cs -- install --target <path to this repository>
dotnet run <crave>/crave.cs -- check --target <path to this repository>   # or, from here: dotnet run .agents/crave/check.cs
```

The installer copies Crave's committed files, so install from a commit on Crave's `main`. It
refuses a `--source` that is not a Crave checkout, and a target that is the source. It
plans every change first and writes nothing if any Crave file or section here has local edits.
Commit the result on a branch, with `.crave.lock`, as its own commit.

## Where to read more

- Crave's `AGENTS.md` and `specs/PLAN.md`: how the library is built and the decisions behind it.
- Crave's `contract/README.md`: what each `.agent_instructions` file must answer, and which skills
  read it.
- Crave's `docs/adr/`: the tooling ADRs.
