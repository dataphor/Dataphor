description: The documentation no longer tells readers to visit or download anything from the website of the company that used to sell this product, and the documentation link checker now rejects links to that website so the next one fails the build.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/developers-guide/devices.md, docs/users-guide/tutorial-movie-rental.md, tools/editor-support/bbedit/README.md, tools/docs-link-check/check_links.py, tools/docs-link-check/test_check_links.py, tools/docs-link-check/README.md, tests/UI.Tests/RetiredDomainTest.cs
----
# Complete: the vendor's website is gone from the documentation, and a rule keeps it that way

Three prose links to the retired vendor website are replaced or removed, and the documentation link checker has a denylist that turns a link to such a host into an error instead of counting it as an uncounted external link. Edits and guard landed together in `ticket(implement): debt-documentation-still-sends-readers-to-the-vendor`, because the guard alone would have turned the two surviving links into build errors and the edits alone would have left the class open.

## What the work was

**Prose.** `docs/developers-guide/devices.md` no longer says to check the vendor's website for devices added later (it points at this project's repository instead) and no longer refers readers to a *Device Development Kit* that is not available; it points at the *Storage Integration Architecture* chapter and the source of the devices it lists, and says plainly that nothing in this project replaces the kit. `docs/users-guide/tutorial-movie-rental.md` no longer sends a reader to a download page for that kit; it points at the two Developer's Guide chapters. `tools/editor-support/bbedit/README.md` loses the bare hyperlink under its copyright notice; the copyright line itself is untouched.

**Guard.** `tools/docs-link-check/check_links.py` gained `RETIRED_HOSTS`, a `retired_host(dest)` helper that takes a destination's authority apart rather than searching it for a string, and one branch in `_Checker.check_destination` that reports such a link as an error. `tools/docs-link-check/README.md` documents the rule under *What is checked* and in the `--list-external` bullet. `tests/UI.Tests/RetiredDomainTest.cs` — the sibling guard over the product's C# and its form documents — had its summary extended to say where the documentation's half of the rule lives; no code of it changed.

**Why a prose link is an error but prose naming the address is not.** The address is still the identity of the BOP, DILX and node-type XML namespaces that every form document in existence carries, and the migration notes tell an application's owner to search their documents for it. Those occurrences sit in code fences and code spans, which the link extractor does not read, so the rule reaches link destinations and never namespace names.

## Review findings

The implement-stage diff was read before its handoff summary. Everything below was checked by reading and running the code, not by reading the handoff.

**Verified, nothing found.**

- **The three prose claims are true.** The list in `devices.md` is five devices and `libraries/` holds exactly five device libraries plus the engine's own memory device, so "the list above is every device this release ships" holds. `https://github.com/dataphor/Dataphor` is the project's canonical address, the same one `Dataphoria.WebDocumentationUrl` and the About box carry. Both pages the new links target exist and both have a `## Summary`, and `#summary` is the established way this documentation links to a chapter — 83 existing links use it.
- **Both edited pages are shipped and so are their targets.** `installer/image/installed-docs.txt` lists `users-guide/` and `developers-guide/`, so the tutorial's two links across the guides satisfy the installed-set rule. Confirmed by the `--installed-set` run, which is the invocation the Docs workflow uses.
- **Nothing was left behind.** Every occurrence of `alphora.com` and of the company name in tracked Markdown was swept. What remains is file-system paths and registry keys (compatibility surfaces that must not change), Windows service names, copyright notices, D4 example strings, the namespace names inside code fences, and the migration-notes record of all of this. The root `README.md`, `CHANGELOG.md` and the shipped index `installer/image/docs-README.md` carry no such link.
- **The guard reaches more than the handoff claimed.** Probed `extract_links` directly rather than trusting the branch: a reference definition (`[r]: http://docs.alphora.com/x`) is caught, which also exercises the subdomain match end to end. Markdown links, angle autolinks and HTML `href`/`src` are covered as well.
- **Host parsing holds at the edges.** Userinfo, a port, a trailing dot, mixed case and a subdomain all resolve to the retired host; `notalphora.com` and `alphora.com.example.org` do not. An IPv6 literal authority parses oddly (`[::1]:80` yields `[`) but can only ever answer "not retired", which is correct, since every entry on the list is a domain name.
- **The new test fixture disturbs nothing.** `docs/retired.md` is a file of its own, so no line-indexed assertion in `FixtureTreeTest` shifted, and `InstalledSetTest` builds a separate tree. No test asserts a file count.
- **File hygiene re-measured, not taken on trust.** All seven files: CRLF throughout, zero bare line feeds, byte-order mark only on `RetiredDomainTest.cs`.

**Minor findings, fixed in this pass.**

- **The parked tripwire's remedy was incomplete.** The `NOTE:` beside `RETIRED_HOSTS` told the next person to widen the Docs workflow's roots if a dead link turns up in Markdown outside `docs/`. Roots alone would not do it: that workflow's `paths:` filter does not include `tools/editor-support/`, so a change touching only that folder triggers no run at all and a widened root would never see it. The NOTE now says to add the folder both as a root of the link step and to the workflow's paths filter, and says why.
- **A typography inconsistency in the tutorial.** The replacement sentence was the only straight apostrophe in that page's prose; its other 24 prose apostrophes are curly, including the one in the sentence it replaced. Changed to match the page.
- **Grammar in the extended doc comment.** "the roots that checker is given" → "the roots the checker is given" in `RetiredDomainTest`'s summary.

**Tripwire recorded (not a ticket).**

- **An address written bare in prose is not a link to this checker, so the rule never sees one.** `README.md` already documents that bare URLs are not counted; what was missing is the consequence for this particular rule. Recorded as a second `NOTE:` beside `RETIRED_HOSTS`, pointing at that README section and saying that the fix, if the convention ever loosens, is to teach `extract_links` GitHub's bare-address autolinks rather than to special-case these hosts. No page under `docs/` writes an address that way today (measured over all 571 pages).
- **The implementer's own tripwire stands**, now with the corrected remedy above: `tools/editor-support/bbedit/README.md` is outside the checker's roots and nothing guards it. Measured while weighing whether to close the class here instead: `check_links.py tools` reports 16 links and 0 errors, so the widening is free today — but it is a change to what continuous integration gates, needing both a root and a paths-filter entry, which is a decision rather than a review fix. Left parked.

**Considered and not filed.**

- **Two Developer's Guide pages still attribute advice to the defunct company** — "Alphora recommends the use of Pascal-casing" (`d4-lexical-elements.md`) and "Alphora has developed a set of conventions" (`preliminaries.md`). It is a different class from this ticket's: it sends no reader anywhere and misleads nobody into a dead end, so it is editorial tidying for whichever documentation ticket next touches those pages, not worth a ticket of its own.
- **No major findings, and that is a measured statement rather than a shrug:** the change is three sentences of prose, one twelve-line rule with one branch, and documentation of it. The one place it could have been wrong at the architecture level — putting a second, overlapping scanner beside the existing `RetiredDomainTest` instead of extending the checker that already owns documentation links — it got right.

**Tests: none added, none cut.**

The implementer's one new test, `FixtureTreeTest.test_a_link_to_a_retired_host_is_an_error`, covers the only logic in the change with real branching (taking the authority apart) and nothing else, which is the right bar. The handoff asked for a reviewer's judgement on one point: whether the `mailto:` line in the new fixture earns the end-to-end assertion, given that `retired_host` is also asserted on a `mailto:` directly, and given that it is what moved `test_external`'s external count from 1 to 2. It stays. The two assertions are not the same behaviour — the unit case pins the helper, the fixture case pins that `check_destination` reaches the new branch only where intended — and on a port whose behaviour is the specification, that second one is the characterization the project's testing rule asks for. The coupling it introduces is one comment line in `test_external`, which is already there.

**Lint and tests: all green, one ring wider, run once after the fixes above.**

```
dotnet build Dataphor.slnx                                    0 Error(s), 203 Warning(s), 31.7s
python tools/docs-size-check/check_size.py                    63 files checked, 0 over the limit
python tools/docs-migration-notes/check_notes.py              345 entries on 34 pages, 0 errors
python tools/docs-link-check/check_links.py docs \
  --installed-set installer/image/installed-docs.txt          571 files, 4302 links, 0 errors,
                                                              0 pending, 17 external
python -m unittest discover -s tools/docs-link-check          Ran 20 tests, OK
dotnet test tests/UI.Tests --no-build \
  --filter FullyQualifiedName~RetiredDomainTest               Passed 2, Failed 0, 419 ms
```

The ring: the implement stage ran the link checker, its unit suite and `RetiredDomainTest`; review added the other two checks the Docs workflow runs, because the diff edits pages that both of them gate. No part command — the change touches no build or test infrastructure and no code every script goes through. No whole test project. The one C# file in the diff carries a comment change only, which the build settles; `RetiredDomainTest` was run because it is this class's sibling guard, not because the comment could break it.

No migration note: nothing here changes a class name, an operator, a setting, an error code, a file name or an assembly name, and no application, deployment script or C# extension can observe a sentence of documentation or a rule in a repository-internal checker. The two migration-notes entries that already cover the retired address are about the product's own links and need no extension. `tools/docs-size-check` gates `docs/architecture/` and `docs/migration-notes/`, neither of which this touches; both were run anyway and pass.
