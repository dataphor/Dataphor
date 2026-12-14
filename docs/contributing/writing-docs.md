# Writing documentation

The documentation is GitHub-flavoured Markdown under `docs/`, and it is checked. This page says what the conventions are, where a new page goes, and how to run the two checks before you push.

It replaces the old *Authoring Documentation* appendix, which described editing AsciiDoc sources through GitBook. Those sources were converted to Markdown and the editing workflow with them: there is no build step and no toolchain to install. A page is a file; you edit it and commit it — except in [one generated folder](#one-folder-is-generated-and-must-not-be-edited-by-hand).

## File conventions

- **GitHub-flavoured Markdown.** It renders on GitHub, which is where it is read. Tables, fenced code blocks and task lists are all available; nothing else is.
- **UTF-8, with no byte-order mark.** Every Markdown file under `docs/` is that way today.
- **LF line endings.** They are LF in the repository. On Windows with `core.autocrlf=true` your working copy shows CRLF and commits back as LF, which is correct and needs nothing from you — and `.gitattributes` deliberately declares no `text` rule for Markdown, so that committing a page cannot renormalize anything else.
- **One paragraph per line; no hard wrapping.** Editors soft-wrap, and diffs stay readable: a reworded sentence shows as one changed line rather than as a reflowed block. Do not wrap a paragraph at 80 or 100 columns.
- **Links are relative, and the letter case has to match.** `../reference/error-codes.md`, not an absolute path and not a GitHub URL. The link check runs on a case-sensitive file system even though a Windows checkout is not, so `Error-Codes.md` is an error there and silently works for you.
- **Images are PNG or SVG, under `docs/images/`.**

## Where a page goes

| Folder | What belongs there |
|---|---|
| `users-guide/`, `developers-guide/`, `reference/` | The three converted books. A page here is part of the product documentation: what Dataphor does and how to use it. `reference/` is the per-subject material — the D4 grammar, tags, error codes, the library references. |
| `architecture/` | How this codebase is built: one page per subsystem. See the rule below. |
| `contributing/` | This folder: how to build, test and document the project. |
| `images/` | Every image, for every page. |

**There is no `admin/` folder.** Installing, configuring and running a deployment is in the User's Guide - [administration.md](../users-guide/administration.md), [installing-dataphor.md](../users-guide/installing-dataphor.md), [dataphor-service.md](../users-guide/dataphor-service.md), [command-line-tools.md](../users-guide/command-line-tools.md) and [troubleshooting.md](../users-guide/troubleshooting.md) - for two reasons WS8 of the plan records: there is no administrator guide in this suite, and the installer takes `users-guide/`, `developers-guide/`, `reference/` and `images/` by folder - `installer/image/installed-docs.txt` is where that is declared, and [the section on it](#what-the-installer-ships-is-a-smaller-set-and-a-stricter-one) has the rule it puts on their links - so a page added to one of those is installed with the product where a new folder under `docs/` would not be.

Some documents sit at the top of `docs/` because they belong to no book: the [modernization plan](../modernization-plan.md) and the records beside it under `modernization-plan/`, [architecture.md](../architecture.md), the [migration notes](../migration-notes.md) and the pages under `migration-notes/` with the [migration guide](../migrating-to-4.0.md) that orders them, the measured [coverage](../coverage-report.md) and [performance](../perf-baseline.md) records, and the books' shared [glossary](../glossary.md) and [bibliography](../bibliography.md). [docs/README.md](../README.md) indexes everything; add a new page to it, and to its folder's own `README.md` where there is one. For the two sets whose index promises to list them in full that is checked rather than trusted: the link check below reports an architecture page or a migration-notes page that `docs/README.md` does not link, and a migration-notes page that [the migration notes' own index](../migration-notes.md) does not link.

## One folder is generated, and must not be edited by hand

`docs/reference/system-library/tables/` is the one exception to the rule that a page under `docs/` is a file you edit. Its 56 pages — one for each table variable the System library defines, plus the section index — are **generated from a running server and compared whole**: `ReferenceSignatureGoldenTest` in `tests/DAE.Server.Tests` fails the test run on any hand edit there, and `DATAPHOR_UPDATE_REFERENCE_GOLDENS=1` reverts one. To change what those pages say, change what that fixture writes. [The index](../reference/system-library/tables/README.md) says why they are generated and [build-and-test.md](build-and-test.md#rewriting-the-checked-in-comparison-files) says how they are written.

Every other page under `docs/` is hand-maintained, the rest of `reference/` included.

## The architecture pages have a shape, and it is enforced

`docs/architecture.md` is a short overview. The detail lives in one page per subsystem under `docs/architecture/`, and **new architecture text goes on the child page that owns the subject, never in the root.**

Every page of that set is capped at 1,500 words. A page that outgrows the cap is **split** — into a parent page beside a folder of the same name holding its children, the shape `architecture.md` already has beside `architecture/`. The cap is not raised, and the page is not added to the checker's exception list, which is empty and meant to stay that way. The number lives in one place, the architecture set's limit in `CHECKED` in `tools/docs-size-check/check_size.py`, and four documents state the rule — `AGENTS.md`, `tickets/rules/10-dataphor.md`, WS8 of the plan and this page — so changing it is a deliberate act in five files rather than an edit in one.

The migration-notes pages are capped too, at 4,000 words, as the checker's second set. The limit differs because the pages differ: those are a lookup table a reader greps rather than prose a reader navigates, and `tools/docs-migration-notes/README.md` works the number out. Nothing else under `docs/` is capped — which is not licence to write a long page anywhere else: two short pages are easier to find things in than one long one.

## The four checks

All four are standard-library Python 3 — no packages, no network — and all four run in about a second:

```
python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt --index-coverage
python tools/docs-size-check/check_size.py
python tools/docs-d4-check/check_d4.py docs --classes tests/goldens/registered-classes.txt
python tools/docs-d4-check/check_quotes.py
```

The first checks every link and image reference under `docs/` and reports the ones that point at nothing: a missing file, a file name with the wrong letter case, a heading anchor that no heading produces, a path that leaves the repository. The expected result is **0 errors**: every link under `docs/` must resolve, with no exemptions. Its [README](../../tools/docs-link-check/README.md) documents the options and exactly what counts as a link. `--installed-set` adds the one rule that is not about whether a link resolves here, and the section after this one explains it. `--index-coverage` adds the one rule that is not about a link at all but about a page an index leaves out: every page under `architecture/` must be linked from `docs/README.md`, and every page under `migration-notes/` from `docs/README.md` and from the migration notes' own index, so a page added to either set and left out of the index is reported instead of being a page a reader never finds.

The second is the word-count cap above. The expected result is **0 over the limit**.

The third reads the plug-in class name out of every D4 example — the `class "…"` strings in a block fenced as `d4` — and reports the ones that name a class the product does not register. The expected result is **0 errors**: an example naming a class the engine does not have fails on that line for anybody who copies it, which is what eight operator pages did from 2007 until this check was written. It resolves a name the way the engine does, so an example may write an unqualified one (`class "MSSQLDevice"` reaches `MSSQLDevice.MSSQLDevice`); its [README](../../tools/docs-d4-check/README.md) has that rule, the inventory of registered classes it reads, and why the parse check that was prototyped beside it is not here. Run it after writing or editing a D4 example.

The fourth compares the handful of blocks that quote one of the product's own source files word for word — two sections of the Developer's Guide show a real scalar type, copied out of the engine's data-type registration script — with the statement each one copies, and reports where they have come apart. The expected result is **0 errors**. Such a copy drifts in a way no other check can see: every name in it is spelled correctly and the block parses, which is how one of them came to publish a display width of 10 where the engine has had 11 since 2008. The same [README](../../tools/docs-d4-check/README.md) carries the list of quoted blocks, the three deliberate differences declared against them, and what makes a block a quote rather than an illustration. Run it after editing one of those blocks — or after changing the source file they quote.

[`.github/workflows/docs.yml`](../../.github/workflows/docs.yml) runs all four on every push and pull request that touches `docs/`, any of the five checkers it runs, the registered-class inventory, the engine data-type script the quoted blocks copy, or the installed-set list below. The fifth is `tools/docs-migration-notes/check_notes.py`, which gates the shape of the migration-notes entries rather than anything about a page's links or length; [its README](../../tools/docs-migration-notes/README.md) is where that rule lives, and it is not one of the four commands above because it checks the entries rather than the pages. It is a separate workflow from the main build, which ignores `docs/**` on purpose.

Run the link check after moving, renaming or linking a page. It is also the completeness test for a documentation change: a page you added but linked from nowhere is not reported, but a link you repointed at the wrong place is.

## What the installer ships is a smaller set, and a stricter one

The MSI installs part of `docs/`: `installer/image/installed-docs.txt` declares which folders and files, and both `installer/image/InstallImage.csproj`, which copies them, and the link check read that one file, so there is no second list to keep in step. Today it names `users-guide/`, `developers-guide/`, `reference/`, `images/`, `glossary.md` and `bibliography.md`.

**A page in that set may link only to pages in that set.** An installed Dataphor has no `architecture/`, no `migration-notes/` and no `AGENTS.md`, so a link from the User’s Guide into one of them resolves for you and leads nowhere for the reader who installed the product. `--installed-set` reports it - `not installed: … is outside the set … declares` - and that is the whole reason to pass the option: without it such a link looks perfectly good, which is how two of them reached a push.

**The fix is not a GitHub URL.** Name the document and its repository-relative path in prose, in a code span, and do not make it a link - the way `docs/reference/call-level-interface.md` cites *Sessions, processes, plans*. A `https://github.com/…` link would point at whatever that branch becomes later, and no check would report it, because external links are counted and never fetched. The shipped index carries the repository’s address once, for a reader who wants the source; the comment above the documentation lists in `installer/image/InstallImage.csproj` has the full reasoning.

## Three conventions that reach outside `docs/`

**`NOTE:` comments.** Two kinds of knowledge belong at the code site rather than in a document, and both are tagged `NOTE:` so that the whole set is one `grep` away:

- *A conditional concern* — something that is fine now and only becomes work if a condition is met later: `// NOTE: re-counts every entity per save; if scenarios get large, keep a running count.`
- *An accepted tradeoff* — a finding that was weighed and declined on purpose. State what was declined, why, and what would make it worth revisiting: `// NOTE: accepted tradeoff — config reload re-parses the whole file on every change; simplicity weighed over incremental parsing; revisit if reload shows up in a profile.`

Both exist so that the next reader meets the decision where they would otherwise re-discover the problem. Where the concern is architectural and has no single code site, it goes as a bullet on the relevant page under `docs/architecture/` instead.

**Migration notes.** A change that an application, a deployment script or a custom C# extension could notice — including any public type or member that an extension builds against — gets an entry **in the same commit** as the change, on the page for the artifact it changes: [docs/migration-notes.md](../migration-notes.md) is the index and lists the pages. That record is what an existing deployment reads to find out what will break; an entry added later is an entry someone has already been surprised by.

**The change log.** [`CHANGELOG.md`](../../CHANGELOG.md) at the repository root is the *short* list — one line per change, grouped by area, newest version first. It is found here because the two conventions have to be read together: where a change affects an application, its change-log line **links the migration-notes page** rather than explaining the change again, so that there is one description of it and not two that drift. The file's own *How to add an entry* has the rule, and [the release checklist](release-checklist.md) has what a release does with it.

**Each entry says what to search for.** The tables are `| Status | Change | Look for | What to do |`, and the `Look for` cell holds the literal strings an application would contain if the change affects it — a D4 operator, type or class name, a `.d4l` attribute, a setting name, an error code, a CLR type or member, a file or assembly name — backtick-quoted and comma-separated, three or four of them. Not a description and not a subsystem name: the cell exists so that checking an application is a `grep` of its D4, its form documents and its extension source instead of a read of the whole record. Where a change has no string an application would contain, the cell says `nothing literal - <how to tell instead>` rather than a plausible-looking symbol — a reader who greps for a wrong term and misses concludes the change does not affect them. [tools/docs-migration-notes/README.md](../../tools/docs-migration-notes/README.md) has the rules in full, and `python tools/docs-migration-notes/check_notes.py` checks the shape of what you wrote.
