description: The documentation no longer tells readers to visit or download anything from the website of the company that used to sell this product, and the documentation link checker now rejects links to that website so the next one fails the build.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/developers-guide/devices.md, docs/users-guide/tutorial-movie-rental.md, tools/editor-support/bbedit/README.md, tools/docs-link-check/check_links.py, tools/docs-link-check/test_check_links.py, tools/docs-link-check/README.md, tests/UI.Tests/RetiredDomainTest.cs
----
# Review: the vendor's website is gone from the documentation, and a rule keeps it that way

Three prose links to the retired vendor website were replaced or removed, and the documentation link checker gained a denylist that turns a link to such a host into an error instead of counting it as an uncounted external link. All seven files landed in one commit, as the ticket required - the guard alone would turn the two surviving links into CI errors, and the edits alone would leave the class open.

## What changed

**`docs/developers-guide/devices.md`, lines 30 and 32.** Both one-line paragraphs replaced verbatim with the ticket's text. Line 30 now points at `https://github.com/dataphor/Dataphor`; line 32 points at the [Storage Integration Architecture](../../docs/developers-guide/storage-integration-architecture.md) chapter of the same guide and states plainly that the *Device Development Kit* is not available and nothing in this project replaces it.

**`docs/users-guide/tutorial-movie-rental.md`, line 72.** The closing sentence only was replaced (the curly apostrophe in *Developer's Kit* matched), leaving the rest of that long paragraph - which `bug-reference-prose-names-unshipped-devices` had already edited - untouched. It now links to the two Developer's Guide chapters.

**`tools/editor-support/bbedit/README.md`.** The blank line and the bare hyperlink under the copyright notice were deleted. The copyright line is now the file's last line, with its CRLF; line 48 (the holder, years and reservation of rights) is byte-identical.

**`tools/docs-link-check/check_links.py`.** `RETIRED_HOSTS`, the `retired_host(dest)` helper and the one branch in `_Checker.check_destination`, as the ticket specified. The `NOTE:` above `RETIRED_HOSTS` records that the rule only sees destinations under the roots the checker is given (CI gives `docs/` alone), and says to widen the CI step's roots if a second dead link turns up elsewhere in the tree.

**`tools/docs-link-check/README.md`.** The `--list-external` bullet's "never fail the check" sentence now carries the exception, and a new *For each external link* paragraph sits before the UTF-8 paragraph in *What is checked*, describing the host match, the two near-misses and why `mailto:` is never examined.

**`tests/UI.Tests/RetiredDomainTest.cs`.** XML doc comment only - the `_sourceRoots` summary's last clause now says that prose naming the address is still allowed (the migration notes tell application owners to search for it) while a prose *link* is an error raised by `tools/docs-link-check/check_links.py`. The namespace warning in the `<remarks>` is unchanged, and no code changed.

## Tests

One new test, in `tools/docs-link-check/test_check_links.py`:

| Test | What it verifies |
|---|---|
| `FixtureTreeTest.test_a_link_to_a_retired_host_is_an_error` | End to end, that a `http://www.alphora.com/...` link in a scanned page is reported as `error` naming the retired host, and that the `mailto:` at the same host beside it is still counted external. Then, as subTests over `retired_host` directly: exact host, subdomain, userinfo plus a port, a trailing dot and mixed case all match; `notalphora.com`, `alphora.com.example.org`, a `mailto:` and a relative path do not. |

The branching logic (taking the authority apart rather than searching the string) is the one place in this change with real branching, and that is what the test covers. The two links live in a **new** fixture file `docs/retired.md`, not in `index.md`, so no existing line-number assertion shifted.

`test_external`'s expected counts moved from 6 errors / 1 external to **7 errors / 2 external** - the new fixture file contributes one of each. The ticket predicted only the error count; the external count also moves because the fixture carries the `mailto:` whose "still external" behaviour the ticket asked to be asserted. Worth a reviewer's glance: if you would rather the `mailto:` claim were made only against `retired_host` and not end to end, dropping that fixture line returns external to 1.

No other test. The prose edits' reproduction is the checker run itself; the BBEdit and doc-comment edits are text with no behaviour behind them.

## Validation - actual numbers

All four commands from the ticket, run from the repository root:

```
dotnet build Dataphor.slnx                                                      0 Error(s), 203 Warning(s), 36.9s
python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt
                                                                                571 files scanned, 4302 links checked,
                                                                                0 errors, 0 pending, 17 external; exit 0
python -m unittest discover -s tools/docs-link-check                            Ran 20 tests, OK
dotnet test tests/UI.Tests --no-build --filter FullyQualifiedName~RetiredDomainTest
                                                                                Passed 2, Failed 0, 397 ms
```

Against the ticket's baseline of `4300 links checked, 0 errors, 0 pending, 18 external`: **17 external** and **0 errors** are exactly what was predicted, and the tool's suite went 19 → 20 tests. The *links checked* count rose by two, which the ticket did not predict but which is arithmetic rather than a surprise: two vendor autolinks went, one `github.com` autolink arrived, and three internal links arrived (one in `devices.md`, two in the tutorial). `--list-external` now shows no `alphora.com` destination at all, and `devices.md:30` appears as the new `github.com` link.

Filters used, per the project's targeted-test rule: `--filter FullyQualifiedName~RetiredDomainTest` for the only C# fixture whose file this diff touches. No other C# file changed and no D4 script or engine area is involved, so no coverage script was run. No test project was run whole.

## What a reviewer should look at

- **The `mailto:` fixture line and the external count change**, described under *Tests* above - the one place this implementation went past the ticket's literal instruction, and the only judgement call in the change.
- **Both new anchors.** `#summary` exists on `devices.md` and on `storage-integration-architecture.md` (both have `## Summary` at line 3); the checker verifies fragments against real heading slugs, so the 0-error run is the proof.
- **The installed set.** Both edited pages are shipped (`users-guide/`, `developers-guide/`), and every new link targets a shipped page - the `--installed-set` run, which is the invocation `.github/workflows/docs.yml` uses, is what confirms it.
- **The four XML namespace names containing the retired address are untouched** - `RetiredDomainTest`'s two passes are green and the checker reports 0 errors, which together mean the new rule reaches no namespace name (under `docs/` every occurrence sits in a code fence or an inline code span, which the link extractor does not read).

## Tripwire

**`tools/editor-support/bbedit/README.md` is outside the checker's roots, so nothing guards it after this change.** That is accepted, not overlooked. It is recorded as a `NOTE:` beside `RETIRED_HOSTS` in `tools/docs-link-check/check_links.py`, which says what the rule can see and tells the next person to widen the CI step's roots rather than grow a separate scan if a second dead link appears in Markdown outside `docs/`.

## Neighbouring tickets - no collision

`debt-memory-device-transaction-isolation` (backlog) names `devices.md` but owns the memory-device isolation paragraph at line 33, which this change does not touch. `debt-doc-d4-examples-are-unchecked` (plan) names `check_links.py` but wants its code-fence parsing, not its destination check. Checked by inspection; the reviewer need not re-check.

## No migration note, no size check

Nothing here changes a class name, an operator, a setting, an error code, a file name or an assembly name, and no application, deployment script or C# extension can observe a sentence in the documentation or a rule in a repository-internal checker - the same reading `0-bug-security-guide-links-to-an-uninstalled-page` recorded. The two existing entries covering the retired address (`docs/migration-notes/extensions-user-interface.md`, `docs/migration-notes/forms-and-the-windows-client.md`) are about the product's own links and were not extended. `tools/docs-size-check` caps only `docs/architecture/`, which this does not touch.

## File hygiene

Re-checked after writing. `docs/developers-guide/devices.md`, `docs/users-guide/tutorial-movie-rental.md`, `tools/editor-support/bbedit/README.md` and the three files under `tools/docs-link-check/` are all CRLF with no byte-order mark; `tests/UI.Tests/RetiredDomainTest.cs` is CRLF with a byte-order mark and tabs. Every file has zero bare LF.
