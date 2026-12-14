description: Two documentation indexes promise to list every page of a set, and a check now proves they still do, so a page added to either set can no longer go silently unindexed.
architecture: docs/modernization-plan.md#ws8-documentation
files: tools/docs-link-check/check_links.py, tools/docs-link-check/test_check_links.py, tools/docs-link-check/README.md, tools/docs-migration-notes/check_notes.py, tools/docs-migration-notes/test_check_notes.py, tools/docs-migration-notes/README.md, .github/workflows/docs.yml, docs/contributing/writing-docs.md, AGENTS.md
----

## What landed

The rule "every page of a set is linked from the index that claims to list the whole set" now lives in one place, the link checker, and covers both sets that make that promise. It used to exist only for the migration notes, as a one-off inside their own checker, which is why ten architecture pages could be missing from `docs/README.md` for weeks (the prerequisite ticket `debt-the-docs-index-omits-nine-architecture-pages` added them by hand; it has landed).

`tools/docs-link-check/check_links.py` gained `IndexedSet(name, page_root, indexes)` and the `INDEXED` declaration beside `RETIRED_HOSTS`, naming the architecture pages (`docs/architecture/`, index `docs/README.md`) and the migration notes (`docs/migration-notes/`, indexes `docs/migration-notes.md` and `docs/README.md`); a `--index-coverage` option that turns the rule on, off by default so that the install-image run in `.github/workflows/installer.yml` behaves exactly as before; and `_Checker.check_index_coverage()`, which runs once over the repository, walks each declared folder for `*.md`, and resolves each index's own internal links against the index's folder before comparing. A page no index links is `not indexed: no link to it from docs/README.md` at line 0; a declaration whose folder is missing, holds no page, or whose index cannot be read is an error against the declared path, the same loud-failure guard `--installed-set` has.

`tools/docs-migration-notes/check_notes.py` lost its copy of the rule: the `unlinked` and `unlisted` findings, the `README` constant, the `readme` parameter of `check()`, the `links()` helper and `_LINK`. What stays is what is specific to that record - the entries, their `Look for` cells, the page taxonomy, and the index holding no rows.

`.github/workflows/docs.yml`'s *Documentation links* step passes the option. The option, the rule and a rewritten foot `NOTE:` are in `tools/docs-link-check/README.md`; `tools/docs-migration-notes/README.md`, `docs/contributing/writing-docs.md` (prose and its command block) and two places in `AGENTS.md` say where the rule now lives. Implemented by `ticket(implement): debt-nothing-checks-that-an-index-lists-its-whole-page-set`; the review pass added the three shared destination helpers and one tripwire described below.

## Review findings

**Read first, from the diff rather than the handoff.** The implement commit's eleven files were read as a diff before the handoff summary, then the whole of `check_links.py` around the new method, `check_notes.py` around the removal, and every document the change touches.

**Checked and correct.**

- *The gate bites, outside its own tests, on both halves.* Proved without touching a tracked file: `docs/README.md`, `docs/migration-notes.md`, `docs/architecture/` and `docs/migration-notes/` were copied into a scratch tree with a `.git` marker and checked through `check(..., repo_root=tree, indexed=INDEXED)` - the real declaration against the real indexes. Pristine: 0 index-coverage findings. Then three index links were removed from the copy (one architecture page from `docs/README.md`, one migration-notes page from both its indexes) and a brand-new unindexed page added under `docs/architecture/devices/`: exactly four findings, naming the right pages and the right indexes. The migration-notes half is the one that *lost* its dedicated check, so it was proved separately rather than assumed.
- *The sets are complete.* 28 pages under `docs/architecture/` and 35 under `docs/migration-notes/` (`find`), agreeing with `docs-size-check`'s 29 and 36 (each counts the index page too) and with `check_notes`' "35 pages" - so every page of both sets is covered, nested pages included, and all 63 are listed today.
- *The prose promise the declaration cites is real and quoted accurately*: `docs/README.md:125` says "One page per subsystem, under `architecture/`".
- *Nothing stale was left behind.* No remaining reference anywhere to `unlinked`, `unlisted`, `check_notes.README`, the `readme=` parameter or `links()`; `docs/contributing/writing-docs.md:62` already described `check_notes.py` as gating entry shape "rather than anything about a page's links or length", which is now exactly true. No module imports either checker, and `installer.yml` correctly does not pass `--index-coverage`.
- *The README's four accepted link forms are all real* - plain, `#fragment`, `?query`, percent-encoded, and leading-slash - and after the refactor below they are the same code path the destination checks use, so the claim is pinned by the existing destination tests rather than by the two new ones alone.
- *Resource and error paths*: two folder walks and three file reads, all through `_read_or_none`, which already normalises the byte-order mark and CRLF that `extract_links` requires. No handle is held open.
- *Tests*: the five new cases each pin a distinct contract (the rule itself, the two link forms, the option being off, both halves of the declaration guard, the empty set); none restates the implementation or verifies a mock. The one removed from `test_check_notes.py` went with the rule it covered. Nothing was added or cut.
- Source hygiene held in the implement diff and in this pass: `check_links.py` and its test are still CRLF with no byte-order mark, `check_notes.py` and its test still LF, `docs.yml` still LF, the three Markdown files still CRLF.

**Minor, fixed in this pass.**

- *The destination parser had been copied, and a drift in it would report a page as unindexed although the index links it.* `index_targets()` carried its own copy of three decisions `check_destination()` already makes - the scheme regex, stripping and percent-decoding the fragment and query, and resolving a leading-slash or relative target - so a form one of them learned later (an angle-bracket destination, say) would have become a false `not indexed` from the other. The three are now `link_scheme()`, `split_destination()` and `resolve_target()` beside `retired_host()`, used by both; behaviour is unchanged and the comment above them says why they are shared. `check_links.py` is 14 lines shorter at its two call sites than the sum of the copies.
- *Deleting `links()` from `check_notes.py` left one blank line where that file's every other section separator has two.* Restored.

**Tripwire recorded, not filed.** The handoff names a third unmeasured promise - `docs/contributing/writing-docs.md` also tells an author to add a page "to its folder's own `README.md` where there is one", for `docs/users-guide/` and its three siblings - and left it out of scope, correctly: a book index legitimately leaves pages out (a chapter folder is listed by its own index), and which ones is settled nowhere, so a declaration would report pages that are correctly absent. The handoff recorded that only in the ticket, where the next person to ask "why are the books not declared?" will never see it. It is now a `NOTE:` in the `INDEXED` comment block in `check_links.py`, the site where that question arises, saying what is undecided and that the declaration is one line once it is decided.

**Checked and deliberately not changed.**

- *`os.path.isdir` is case-insensitive on Windows*, so a `page_root` typed in the wrong case passes the existence guard and then reports every page of the set as unindexed. Reachable only by mis-typing the declaration, and loud when it happens - no guard added.
- *A wrong-case index link draws two findings*, and *a page listed twice or under the wrong parent passes*: both are accepted tradeoffs already stated with their reasoning in `tools/docs-link-check/README.md`. Left alone.
- *Reachability - whether anything at all links a page - is still unchecked*, and the rewritten foot `NOTE:` in that README is the right home for it: the ten missing pages were reachable from `docs/architecture.md` the whole time, so a reachability check would have passed them.
- *`IndexedSet` is a `namedtuple` where the analogous `InstalledSet` is a plain class.* A namedtuple suits a declaration written as a tuple literal; not churned.
- *When `find_repo_root` finds no `.git`*, `check_index_coverage` falls back to `roots[0]` and the repository-relative declarations resolve against the wrong base, which the declaration guard reports as "not a folder". Only an export with no `.git` reaches it, and it fails loudly rather than vacuously. No change.

**No ticket filed, and nothing routed to `blocked/`.** Nothing found rose to the filing bar: the one class-level risk (two copies of the destination parser) was fixed here rather than queued, and the one conditional concern is the tripwire above. No compatibility surface, no public type and no file format is touched, so there is **no migration note** and no architecture page - this is a repository check and the documents that describe it.

## How it was validated

`dotnet build Dataphor.slnx` - 0 errors, 203 pre-existing warnings, 47 s. The diff touches no file in the solution, so this only confirms nothing was left for CI.

```
python -m unittest discover -s tools/docs-link-check            # 25 tests, OK
python -m unittest discover -s tools/docs-migration-notes       # 8 tests, OK
python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt --index-coverage
python tools/docs-migration-notes/check_notes.py
python tools/docs-size-check/check_size.py
python tools/docs-d4-check/check_d4.py docs --classes tests/goldens/registered-classes.txt
python tools/docs-d4-check/check_quotes.py
python tools/path-hygiene-check/check_paths.py
```

All clean after the review's own edits: 573 files and 4,324 links with 0 errors; 360 entries on 35 pages, 0 errors; 65 files, 0 over the limit; 1,094 class names, 0 errors; 6 quoted statements, 0 errors; 4,125 files, 0 findings.

One ring wider, as this stage owes: every `tools/*/test_*.py` suite, the set `.github/workflows/hygiene.yml` discovers, because the refactored helpers sit in a file other documentation tools quote the fence rule of - `coverage-report` 15, `docs-d4-check` 27, `docs-link-check` 25, `docs-migration-notes` 8, `docs-size-check` 9, `notices-check` 20, `path-hygiene-check` 15, all OK. No .NET test was run and none is owed: the diff touches no C#, no D4 and no build file.

No pre-existing failure was met.
