description: Two of the project's documentation indexes promise to list every page of a set, and nothing checks that they still do, so a page added to either set silently never gets indexed.
prereq: debt-the-docs-index-omits-nine-architecture-pages
architecture: docs/modernization-plan.md#ws8-documentation
files: tools/docs-link-check/check_links.py, tools/docs-link-check/test_check_links.py, tools/docs-link-check/README.md, tools/docs-migration-notes/check_notes.py, tools/docs-migration-notes/test_check_notes.py, tools/docs-migration-notes/README.md, .github/workflows/docs.yml, docs/contributing/writing-docs.md, AGENTS.md
difficulty: medium
----

## What is wrong

Two sets of documentation pages are promised, in writing, to be listed in full by an index:

- `docs/README.md` opens its architecture entry with "One page per subsystem, under `architecture/`" and then lists them, and `docs/contributing/writing-docs.md` (line 27) states the convention for the whole suite: "`docs/README.md` indexes everything; add a new page to it, and to its folder's own `README.md` where there is one."
- `docs/migration-notes.md` is the migration notes' index, and `docs/README.md` lists those pages too.

Only the second set is checked. `tools/docs-migration-notes/check_notes.py` reports a migration-notes page that `docs/migration-notes.md` does not link (finding kind `unlinked`) and one that `docs/README.md` does not link (`unlisted`), and its README explains why: the link check "reports a link that points at nothing and says nothing about a page that nothing points at". The architecture set has no such rule, and that is how ten of its twenty-eight pages came to be missing from `docs/README.md` for weeks - the gap the prerequisite ticket `debt-the-docs-index-omits-nine-architecture-pages` closes by hand. Nothing stops it reopening the next time a page is added or split.

The rule the architecture set needs is the one `check_notes.py` already implements for its own set, and the right answer is not a third copy of it. `tools/docs-link-check/README.md` says as much, in the `NOTE:` at its foot: the link checker "reports a link that points at nothing and never a page that nothing points at … If the first orphan page turns up, or **a second page set grows its own one-off check**, replace both with one reachability check over `docs/` here." This ticket is that second page set, so the rule belongs in the link checker, declared once for both sets.

Note what the rule is and is not. It is **not** reachability - "does anything link this page" - which the same `NOTE:` anticipates for a different reason and which would not have caught this gap at all: all ten missing pages were reachable from `docs/architecture.md` and from their own parents the whole time. It is **index coverage**: every page of a declared set is linked from the index that claims to list it. Reachability stays what it is today, a concern with nothing behind it yet (no orphan page has ever turned up), and the `NOTE:` should go on saying so.

## What to build

### One option on the link checker

Add `--index-coverage` to `tools/docs-link-check/check_links.py`: a flag, not a file, because what the sets are is a property of this repository's documentation and belongs beside the other declarations in that file rather than in a list a caller passes. Declare them near `RETIRED_HOSTS`, with a comment saying why the architecture set names one index and the migration notes name two:

```python
IndexedSet = collections.namedtuple("IndexedSet", "name page_root indexes")

INDEXED = (
    IndexedSet("architecture pages", "docs/architecture", ("docs/README.md",)),
    IndexedSet("migration notes", "docs/migration-notes", ("docs/migration-notes.md", "docs/README.md")),
)
```

`docs/architecture.md` is deliberately **not** an index of the architecture set: by its own convention it links the parent pages only and never a child, so requiring it would report every child page of every split. `docs/README.md` is the index that promises the whole set, and it is the one declared.

When the flag is given, for each declared set:

- resolve `page_root` and each index against the repository root the checker already finds (`find_repo_root`), and report an error against the declared path when one does not exist or `page_root` is not a folder - a set whose folder was renamed must fail loudly rather than silently check nothing, the same guard `--installed-set` already has for a listed path that is gone;
- collect every `*.md` under `page_root`, recursively; an empty `page_root` is an error, because an empty set makes the rule vacuous;
- for each index, take its links with the existing `extract_links`, keep the internal ones, strip the query and fragment, percent-decode, and resolve each against the index's own folder (a leading `/` from the repository root, as the ordinary link rule already does), giving a set of repository-relative paths;
- report one error per page per index that does not link it: `not indexed: no link to it from docs/README.md`, against the page at line 0.

Resolve the links rather than matching a path prefix as `check_notes.py` does today, so that `./architecture/devices.md`, `/docs/architecture/devices.md` and a link carrying a fragment all count as listed and a wrong-case link does not.

Pass the sets into `check()` as a parameter (`indexed=()`), the way `installed=` is passed, so the tests declare their own sets over a fixture tree instead of the repository.

### The duplicate rule removed

Delete the `unlinked` and `unlisted` findings from `tools/docs-migration-notes/check_notes.py` - the `README` constant, the `readme` parameter of `check()`, the reading of that file, the two findings, the two kinds in `ERROR_KINDS` - and the two rows and the paragraph about them in `tools/docs-migration-notes/README.md`, which should point at the link checker for the rule instead. What stays there is what is specific to that record: the entries, their `Look for` cells, the page taxonomy, the index holding no rows.

Move the coverage they had rather than dropping it: `test_a_page_no_index_links_is_an_error` in `tools/docs-migration-notes/test_check_notes.py` (line 186) goes, and the equivalent lands in `tools/docs-link-check/test_check_links.py` over the new declaration.

### Where it runs

`.github/workflows/docs.yml`'s *Documentation links* step gains `--index-coverage`; its comment gains a sentence saying what the option adds and that `docs/migration-notes.md` and `docs/README.md` are now gated for both sets here rather than in two tools. No new step and no change to the paths filter: both checkers' folders and `docs/**` are already in it.

The *Installed documentation links* step of `.github/workflows/installer.yml` (line 108), which runs the same checker over a built install image, must **not** pass the flag: that image carries neither the architecture pages nor the migration notes, and its `docs/README.md` is the shipped substitute index. Leave that line exactly as it is.

### What else says this

- `tools/docs-link-check/README.md`: the option in the list beside `--pending` and `--installed-set`, the rule in *What is checked*, and the foot `NOTE:` rewritten to record that the "second page set" case arrived and was answered by this rule, leaving reachability as the open conditional concern it was.
- `docs/contributing/writing-docs.md`: line 27 states the convention - add that it is now checked, and name the option in the link-check paragraph (line 54), which lists that tool's options.
- `AGENTS.md` (the `tools/` row, line 34): the `docs-link-check/` description gains the rule and the `docs-migration-notes/` description loses it.

## A neighbouring ticket, deliberately not merged

`debt-the-migration-notes-checker-does-not-check-what-the-guide-promises`, in `backlog/`, is the same theme - a claim about a set of pages, written in prose, that nothing measures - and it edits the same file, `check_notes.py`. It is a separate ticket because it is a different claim at a different site: the list of pages inside a section of `docs/migrating-to-4.0.md` that carry a particular kind of table row, which only a tool that parses those rows can check. This ticket moves the two rules about *which index links a page* out of that checker; that one adds a rule about *what a guide's prose says about the rows*. Neither blocks the other, and whichever lands second should read the other's result before editing `tools/docs-migration-notes/README.md`.

## Edge cases & interactions

- **The flag is off by default, and the checker's existing output is unchanged without it.** The install-image run and any run over a scratch folder must behave exactly as they do today. Verified by a test that leaves an unindexed page in the fixture tree and asserts a clean report with the flag off.
- **A declared folder or index that does not exist, and an empty folder.** Both are errors against the declaration, not silence - this is the failure mode that makes a gate useless. Verified by tests, one per case.
- **A link in a fenced code block is not a link.** `extract_links` already excludes fences, code spans and HTML comments, so a page "listed" only inside an example is reported. Verified by inspection of the existing extraction, which this rule reuses unchanged.
- **A wrong-case link produces two findings** - the ordinary wrong-case error and a not-indexed error - because the resolved path is compared exactly. Acceptable, and the cheaper alternative (matching case-insensitively) would let a link that fails on GitHub count as listing the page. Say so in the README beside the rule.
- **Several roots on one command line.** `--installed-set` is resolved per root; index coverage is repository-relative and runs **once**, not per root, so a second root cannot report the same page twice. Verified by inspection and stated in the README.
- **A page listed twice, or listed under the wrong parent.** Both pass: the rule asks whether a link exists, not where it sits in the list. The nesting convention stays a matter for a reader and a reviewer. Stated in the README so nobody reads the gate as enforcing more than it does.
- **Running outside a repository.** `find_repo_root` falls back to the root itself; with the flag given, the declared repository-relative paths will not exist there and the run fails on the declaration, which is the loud behaviour wanted. Covered by the missing-declaration test.
- **A `README.md` inside a declared folder.** Neither set has one; the rule treats it as an ordinary page, which is right - a folder index is exactly the sort of page a reader needs to find. Verified by inspection.
- **Both checkers read `docs/README.md`.** After this change only the link checker does. Verified by `grep -rn "docs/README" tools/` after the edit.
- **Source hygiene.** `check_links.py` and its test are CRLF with no byte-order mark; `check_notes.py` and its test are LF. Preserve each file's endings - an editor that normalises them will rewrite a whole file this ticket barely touches.
- **No migration note.** Nothing here reaches an application, a deployment script or a custom extension: it is a repository check and the documents that describe it.

## Tests

The new rule is branching logic with a specification to pin, so it gets tests; they belong in `tools/docs-link-check/test_check_links.py`, beside `InstalledSetTest`, whose fixture-tree shape they should follow (a temporary tree built once for the class, the sets declared in the test rather than read from the module). One test per behaviour:

- a page under a declared set that no index links is reported, with `not indexed` in the message, and the report has errors;
- the same page linked from the index is clean - with the link written plainly and, in the same test tree, one carrying a `#fragment`;
- with the flag off, that same unindexed page produces no finding;
- a declared `page_root` or index that does not exist is reported against the declaration;
- a declared `page_root` holding no pages is reported.

Nothing else: the option's wiring, the namedtuple and the README are not test material.

## TODO

- Add the `IndexedSet` declaration, the `indexed=` parameter of `check()`, the coverage rule and the `--index-coverage` option to `tools/docs-link-check/check_links.py`.
- Add the five tests above to `tools/docs-link-check/test_check_links.py`.
- Remove the `unlinked` and `unlisted` rules from `tools/docs-migration-notes/check_notes.py`, with their kinds, the `README` constant and the `readme` parameter, and remove `test_a_page_no_index_links_is_an_error` from its test file.
- Update `tools/docs-link-check/README.md` (option, *What is checked*, the foot `NOTE:`) and `tools/docs-migration-notes/README.md` (the two rows and the paragraph, pointing at the link checker).
- Add `--index-coverage` to the *Documentation links* step of `.github/workflows/docs.yml` and extend its comment; leave `.github/workflows/installer.yml` untouched.
- Update `docs/contributing/writing-docs.md` (lines 27 and 54) and the `tools/` row of `AGENTS.md`.
- Run `python -m unittest discover -s tools/docs-link-check` and `python -m unittest discover -s tools/docs-migration-notes`.
- Run `python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt --index-coverage` - 0 errors - and `python tools/docs-migration-notes/check_notes.py`, which must still pass with its two rules gone.
- Prove the gate bites outside its own tests: remove one architecture bullet from `docs/README.md`, run the command above, see the page reported, and restore the line. Say in the handoff which page you used.
- Run `python tools/docs-size-check/check_size.py` and `python tools/docs-d4-check/check_d4.py docs --classes tests/goldens/registered-classes.txt` once each, since the workflow this edits runs them beside the changed step.
