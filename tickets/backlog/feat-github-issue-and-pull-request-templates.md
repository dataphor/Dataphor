description: People who report a bug or send a change on GitHub get no guidance on what to include, and they never see the project's contributing guide when it would help. Add issue and pull request templates and a short contributing pointer, written for this project.
architecture: docs/modernization-plan.md#ws12-repository-hygiene
files: .github/, docs/contributing/README.md, README.md, AGENTS.md
tradeoffs: Outside contributions are rare, and the recent ones (GitHub issues #104 and #106, pull requests #105 and #107) were excellent without any template. The templates also have no effect until they reach the branch GitHub reads them from, which forces a decision about `master`.
----
## Where this comes from

GitHub pull request #22 (2016, unmerged) proposed `.github/contributing.md` and issue and pull request templates. It was closed because its content is generic, copied from Bitcoin Core's contributing guide, and stale:
- it refers to Mono, Linux and Mac;
- it links a `doc/developer-notes.md` that does not exist;
- it names no target branch;
- its file is not valid UTF-8.

The need it addressed is real, though. `.github/` holds only `workflows/`: no templates, no contributing file, no `CODEOWNERS`. The guide under `docs/contributing/` is good, and the root `README.md` links it, but GitHub only shows a contributing file or a pre-filled body on its new-issue and new-pull-request pages.

## What to add

- **A short contributing file** (`.github/CONTRIBUTING.md`). A few lines that point to `docs/contributing/README.md` and `AGENTS.md` rather than repeating them, and say:
  - pull requests target `modernization`;
  - the compatibility surfaces listed in `AGENTS.md` change only with a ticket that says so;
  - whether an outside pull request needs a `tickets/` record. Both #105 and #107 asked this; the answer in practice was no, because the maintainer records it.
- **A bug-report template** (`.github/ISSUE_TEMPLATE/`), modelled on #104 and #106, asking for:
  - a summary and how it was found;
  - a `repro: verified` line naming the commit or build, and whether 3.1 behaves the same;
  - a minimal reproduction: library folder, `.d4l`, D4 script, and the exact `dataphor` command;
  - expected and actual output as exact text;
  - variants tried, and which database server is needed (none, SQL Server or PostgreSQL);
  - the root cause with file and line, if known.
- **A pull-request template**, modelled on #105 and #107, asking for:
  - `Fixes #`;
  - what changed, and whether any public surface or D4 behaviour changes;
  - a table of each test's result without the change and with it;
  - the test filters run, with their counts, and whether the full suite ran;
  - whether a migration note was added, with its `Look for` cell;
  - what was left out on purpose.

## The decision this needs

GitHub reads community files and templates only from the **default branch**, which is `master`. Committed to `modernization` alone, these files show nobody anything. Either land them on `master` as well, or make `modernization` the default branch. The second also changes what a visitor sees first on the repository page. This is the owner's call; if it is not settled when the ticket is promoted, route it to `blocked/`.

## Checks to know about

- `tools/docs-link-check` covers only `docs/`, so a broken link in `.github/` goes unreported. Keep links few and relative to the repository root.
- `tools/path-hygiene-check` scans these files for network share paths. Placeholders should use angle-bracket forms such as `<scratch>`, never a real local path.
