description: The index that lists the project's documentation says it covers one page per subsystem, then leaves nine of the architecture pages out, so a reader browsing from the index never finds them.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/README.md, docs/architecture.md, installer/image/installed-docs.txt
difficulty: easy
tradeoffs: Every missing page is reachable from docs/architecture.md and from the pages that cite it, so nothing is unfindable - a maintainer may reasonably say a second index is duplication that will go stale again rather than a thing worth keeping in step.
----

## What is wrong

`docs/README.md` is the documentation suite's index. Its *Project documents* section opens the architecture entry with

> [Architecture](architecture.md): how the parts of Dataphor fit together … **One page per subsystem, under `architecture/`:**

and then lists nineteen of the twenty-eight pages in that set. Nine are missing. Measured 2026-12-13, by matching the `architecture/*.md` links in `docs/README.md` against the files under `docs/architecture/`:

| missing page |
|---|
| `architecture/value-lifetime.md` |
| `architecture/operand-ownership.md` |
| `architecture/command-line-tools.md` |
| `architecture/command-line-tools/connecting.md` |
| `architecture/command-line-tools/command-groups.md` |
| `architecture/command-line-tools/command-groups/catalog-group.md` |
| `architecture/command-line-tools/command-groups/d4-group.md` |
| `architecture/command-line-tools/command-groups/library-group.md` |
| `architecture/command-line-tools/command-groups/server-group.md` |

Three are top-level subsystem pages that the list's own promise covers - value lifetime, operand ownership and the command-line tools - and six are the command-line tools' children. All nine *are* listed in `docs/architecture.md`, the architecture index itself, so nothing is unreachable; it is the suite index that is out of step. Child pages of other parents are listed here, nested one level (the memory device, the PostgreSQL device, the form-layout page, the two third-party-code children, the plan diagram), so the convention the list follows is clear and these nine simply never got added.

## Why it matters enough to be worth filing

Two places depend on this list being what it says it is.

A reader who starts at `docs/README.md` - the suite's front door, and the only index that puts the user's guide, the developer's guide, the reference and the project documents in one place - never learns that value lifetime or operand ownership have pages at all. Those two are among the most cited architecture pages in the engine's own source comments, so the gap is not in a quiet corner.

And `installer/image/installed-docs.txt` has a `NOTE:` resting on the claim, explaining that the repository's `docs/README.md` "indexes every document under `docs/`" and is therefore deliberately not shipped, with a substitute index installed in its place. That reasoning is still sound - the index does point at far more than the installer ships - but the sentence it is written as is not true today.

## What is wanted

The architecture list in `docs/README.md` names every page under `docs/architecture/`, nested under its parent where it has one, each with the one-line summary the existing entries carry. Whoever takes this should also decide whether the claim is worth keeping true mechanically - a few lines in a checker could compare the architecture links in `docs/README.md` with the files on disk and fail when they disagree, which is the same shape as the checks `tools/docs-link-check` and `tools/docs-size-check` already run, and is the only reason the list will not drift again. That decision is deliberately left open here.

## Out of scope

Three other pages under `docs/` are unlisted - `developers-guide/d4-programming-topics.md`, `developers-guide/realsql.md` and `contributing/build-and-test.md` - and the 411 leaf pages under `docs/reference/` are unlisted on purpose, reached through `reference/README.md`, which the index does list. Whether the three belong in the index is a separate question from the architecture set's own promise, and the reference tree is not a gap at all. Note that RealSQL work is not taken in this project.
