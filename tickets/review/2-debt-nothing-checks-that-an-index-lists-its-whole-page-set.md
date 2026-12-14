description: Two documentation indexes promise to list every page of a set, and now a check proves they still do, so a page added to either set can no longer go silently unindexed.
architecture: docs/modernization-plan.md#ws8-documentation
files: tools/docs-link-check/check_links.py, tools/docs-link-check/test_check_links.py, tools/docs-link-check/README.md, tools/docs-migration-notes/check_notes.py, tools/docs-migration-notes/test_check_notes.py, tools/docs-migration-notes/README.md, .github/workflows/docs.yml, docs/contributing/writing-docs.md, AGENTS.md
----

## What landed

The rule "every page of a set is linked from the index that claims to list the whole set" now lives in one place, the link checker, and covers both sets that make that promise. It used to exist only for the migration notes, as a one-off inside their own checker, which is why ten architecture pages could be missing from `docs/README.md` for weeks (the prerequisite ticket `debt-the-docs-index-omits-nine-architecture-pages` added them by hand; it has landed).

**`tools/docs-link-check/check_links.py`** gained a declaration and an option:

- `IndexedSet(name, page_root, indexes)` and `INDEXED`, declared beside `RETIRED_HOSTS`, naming the architecture pages (`docs/architecture/`, index `docs/README.md`) and the migration notes (`docs/migration-notes/`, indexes `docs/migration-notes.md` and `docs/README.md`). `docs/architecture.md` is deliberately not an index of the architecture set - by its own convention it links parent pages only, so requiring it would report every child page of every split.
- `--index-coverage` turns the rule on; `check(..., indexed=())` is the parameter the tests pass their own sets through, as `installed=` already was. Off by default, so every existing run - the install-image run in `.github/workflows/installer.yml` above all, which was left untouched - behaves exactly as before.
- `_Checker.check_index_coverage()` runs **once** over the repository (not once per root), walks each declared folder for `*.md`, and resolves each index's internal links against the index's own folder before comparing. A page no index links is `not indexed: no link to it from docs/README.md`, at line 0. A declaration whose folder is missing, whose folder holds no page, or whose index cannot be read is an error against the declared path - the same loud-failure guard `--installed-set` has, so a renamed folder cannot empty a set and make the rule pass by checking nothing.

**`tools/docs-migration-notes/check_notes.py`** lost its copy: the `unlinked` and `unlisted` findings, the `README` constant, the `readme` parameter of `check()`, the now-dead `links()` helper and `_LINK` regex, and the two kinds in `ERROR_KINDS`. Its docstring now points at the link checker for that rule. What stays is what is specific to that record: the entries, their `Look for` cells, the page taxonomy, and the index holding no rows.

**Where it runs:** `.github/workflows/docs.yml`'s *Documentation links* step passes `--index-coverage`; its comment says what the option adds and that both sets are gated there now rather than in two tools. No new step, no change to the paths filter (both tool folders and `docs/**` were already in it).

**What else says this:** the option, the rule and a rewritten foot `NOTE:` in `tools/docs-link-check/README.md`; a replacement paragraph and two fewer finding rows in `tools/docs-migration-notes/README.md`; the convention sentence and the link-check paragraph of `docs/contributing/writing-docs.md` (and its command block, which now matches CI); the `tools/` row of `AGENTS.md` and its *Links under `docs/` must resolve* rule bullet, which is the line an agent reads before adding a page.

## How to check it

```
python -m unittest discover -s tools/docs-link-check            # 25 tests, was 20
python -m unittest discover -s tools/docs-migration-notes       # 8 tests, was 9
python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt --index-coverage
python tools/docs-migration-notes/check_notes.py
python tools/docs-size-check/check_size.py
python tools/docs-d4-check/check_d4.py docs --classes tests/goldens/registered-classes.txt
```

All ran clean: 573 files, 4,324 links, 0 errors; 360 entries on 35 pages, 0 errors; 65 files, 0 over the limit; 1,094 class names, 0 errors.

**The gate was proved to bite outside its own tests.** Removing the `docs/README.md` bullet for `docs/architecture/devices/the-memory-device.md` and re-running the command above reported exactly `docs/architecture/devices/the-memory-device.md:0: error: not indexed: no link to it from docs/README.md`, 1 error; the line was restored and `git diff` on that file is empty.

## Tests

In `tools/docs-link-check/test_check_links.py`, class `IndexCoverageTest` over a fixture tree of its own (`COVERED`), with the sets declared in the tests rather than read from the module:

- `test_a_page_no_index_links_is_an_error` - the whole point of the rule: a page that resolves, whose links resolve, and which the index simply does not name, is one error.
- `test_a_page_the_index_links_is_clean` - the two link forms that must count, written plainly and written with a `#fragment`, which is why the links are resolved rather than prefix-matched.
- `test_without_the_option_an_unindexed_page_is_not_reported` - the same tree with no sets gives 0 errors, which is what the install-image run depends on.
- `test_a_declaration_naming_a_missing_folder_or_index_is_an_error` - both halves of the declaration guard, against the declared paths.
- `test_a_declared_folder_holding_no_pages_is_an_error` - an empty set would make the rule vacuous.

Removed: `test_a_page_no_index_links_is_an_error` from `tools/docs-migration-notes/test_check_notes.py`, with the rule it covered - the equivalent is the first test above. Its `tree()` helper no longer seeds `docs/README.md`, and its docstrings no longer claim the reachability case.

Nothing else got a test: the option's wiring, the namedtuple and the documentation are not test material.

## Known gaps and things to look at

- **A third unmeasured promise is still unmeasured, deliberately.** `docs/contributing/writing-docs.md` also says to add a new page "to its folder's own `README.md` where there is one" - `docs/users-guide/README.md` and its siblings. That claim is of exactly this class and nothing checks it; this ticket covered only the two sets whose index promises the *whole* set, which is what `INDEXED` is shaped for. Declaring a book folder would need a decision about pages a book index legitimately does not list, which is not settled anywhere. Left out of scope rather than guessed at; the declaration is three lines if someone decides it should be in.
- **Case on the declaration itself.** `os.path.isdir` is case-insensitive on Windows, so a declared `page_root` written in the wrong case passes the existence guard and then reports every page of the set as unindexed. Loud rather than silent, and only reachable by mis-typing the declaration, so it is not guarded.
- **Wrong-case link draws two findings** - the ordinary wrong-case error and a not-indexed error - because the resolved path is compared exactly. Deliberate and stated in the README: comparing case-insensitively would let a link that fails on GitHub count as listing the page.
- **The rule asks only whether a link exists.** A page listed twice, or listed under the wrong parent, passes. Stated in the README so nobody reads the gate as enforcing the nesting convention.
- **Reachability is still unchecked and is still a tripwire**, recorded in the foot `NOTE:` of `tools/docs-link-check/README.md`, which was rewritten rather than deleted: it now records that the "second page set" case it anticipated arrived and was answered by this rule, and that reachability itself stays open because no orphan page has ever turned up - and would not have caught this gap anyway, since all ten missing pages were reachable from `docs/architecture.md` the whole time.
- **No migration note**, no architecture page: nothing here reaches an application, a deployment script or a custom extension. It is a repository check and the documents that describe it.
- Source hygiene held: `check_links.py` and its test stayed CRLF with no byte-order mark, `check_notes.py` and its test stayed LF, `docs.yml` stayed LF, and the three Markdown files stayed CRLF.
