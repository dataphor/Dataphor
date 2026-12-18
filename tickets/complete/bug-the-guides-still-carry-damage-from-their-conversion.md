description: Several pages of the guides still showed mistakes left behind when the documentation was converted out of its old format - three data types buried inside other entries, a screenshot shown as a line of raw code, link labels with stray backslashes, and three tables with an empty header row. They are repaired and reviewed.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/developers-guide/d4-language-elements.md, docs/users-guide/aliases.md, docs/images/dataphor-server-login.png (new), docs/developers-guide/d4-catalog.md, docs/developers-guide/d4-data-manipulation.md, docs/developers-guide/d4-imperative-statements.md, docs/developers-guide/d4-table-operators.md, docs/reference/system-library/operators/System.iXor.md
repro: verified
----
# What was done

Hand-level repairs to seven Markdown pages under `docs/` plus one new image, undoing defects the one-off AsciiDoc conversion reproduced from malformed source (`ticket(implement): bug-the-guides-still-carry-damage-from-their-conversion`). The old AsciiDoc (`git show 9496c736^:Documentation/<Book>/<Page>.adoc`) was the authority for every passage. Nothing outside `docs/` changed, so there is no build, test or migration-note impact.

- **Three data types given their own entries** in *System Data Types* of `d4-language-elements.md`: `System.Guid` split out of `System.String`, and `System.DateTime` and `System.Date` out of `System.TimeSpan`, in the bold-linked-term shape the other entries use. Order String, Guid, TimeSpan, DateTime, Date, Time, as in the source; the date-range footnote stays on DateTime.
- **Screenshot converted**: `Documentation/Images/DataphorServerLogin.bmp` became `docs/images/dataphor-server-login.png` and the raw `image::` text on `aliases.md` became an image line.
- **Two help-file defects on `aliases.md`**: `ll connections` → `All connections`; the doubled `In-processIn-process` / `Out-of-processOut-of-process` openings became bold-term definition entries.
- **21 link labels repaired** across four Developer's Guide pages: `[\<x](#t)\>` → `[\<x\>](#t)`, targets unchanged.
- **Three tables given a real header**: the type-conversion matrix, the native-representations table and the `xor` truth table.

## Review findings

**Read first: the implement diff**, every hunk, against the AsciiDoc source.

- *Data types*: the three new entries match source lines 107-143 of `D4LanguageElements.adoc` word for word, with only the `::` separator gone. The footnote marker sits after a space (`1 second. [^1]`), not with "no trailing space" as the handoff put it; harmless either way. No finding.
- *Aliases*: the source itself carries `ll connections`, the doubled terms and the inline `image::`, so these are conversions of malformed source, and the repairs are the obvious readings. No finding.
- *Image*: re-extracted the BMP from `9496c736^` and compared it with the PNG: same size (406 × 357), pixel difference box empty. Looked at it: the *Connect to Server* dialog. It is distinct from the existing `dataphor-server-login-remote.png` (352 × 353, a different BMP in the source). Nothing outside build output lists `docs/images` file by file; `installer/image/installed-docs.txt` installs `images/` as a folder. No finding.
- *Link labels and tables*: every hunk follows the stated rule, and targets and delimiter rows are unchanged. No finding.

**Swept `docs/` for the same defect shapes** the implement stage might have missed (all after the edits):

- raw AsciiDoc `image::` or `link:...html[` text: 0.
- doubled capitalised words (`grep -rnoE '\b([A-Z][a-z-]{3,})\1\b'`): one hit, `ContactContact` in `preliminaries.md:290`, which is a deliberate example table name. Not a defect.
- broken link labels `\]\([^)]*\)\\>`: 0. The `[\<](...)` and `[\<=](...)` hits in `d4-lexical-elements.md` are operator-symbol links, correct.
- swallowed definition entries `\]\([^)]*\)::`: 0.
- empty table headers: only the seven hand-written label/value tables in `coverage-report.md`, `perf-baseline.md` and `precompilation-research.md`, as the handoff said.

**Line endings and encoding**: the handoff said the touched pages are LF in the index. That is wrong. Every touched page is CRLF in the committed blob on every line, before and after the commit (`git show <rev>:<file> | grep -c $'\r'` equals the line count on both sides for all seven). So line endings were preserved, and only the handoff's description of them was mistaken. No BOMs. No finding against the change.

**Gates run** (the five steps of `.github/workflows/docs.yml` plus the path hygiene check, 2026-12-18): `check_size.py` 75 files, 0 over; `check_notes.py` 391 entries, 0 errors; `check_links.py docs --installed-set installer/image/installed-docs.txt --index-coverage` 584 files, 4432 links, 0 errors; `check_d4.py` 1095 class names, 0 errors; `check_quotes.py` 6 statements, 0 errors; `check_paths.py` 4158 files, 0 findings. No `dotnet build` or test run: the diff touches only `docs/`, which `build.yml` ignores, and no code, project or test reads these pages. **No test was added or cut.** The implement stage added none, the pages are prose nothing executes, and the detector greps above are the reproduction.

**Major / filed**: the links into `d4-catalog.md` whose `#security`, `#metadata` and `#references` fragments match the first of two same-named headings were set aside by the fix stage. Their only record was a ticket that has since been pruned, so nothing on the board tracked them. Re-measured at 45 such links (41 from other pages, 4 within the page), against 58 that already use the `-1` form. A sample of eight looked correct. Filed as `tickets/backlog/bug-catalog-chapter-links-may-open-the-wrong-same-named-section.md`, which also raises renaming the six headings so the class goes away.

**Minor fixed inline**: none needed.

**Tripwires**: none. Nothing here is conditional on later growth.

**Docs that should have changed**: AGENTS.md quotes "590 files" under `docs/` for the install image, measured 2026-12-12 and dated as such. That is now one file more, but the figure carries its date, so it is left alone, as both earlier stages said. No other page names these files or counts.
