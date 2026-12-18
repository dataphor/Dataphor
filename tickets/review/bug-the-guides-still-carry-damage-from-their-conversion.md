description: Several pages of the guides still showed mistakes left behind when the documentation was converted out of its old format - three data types buried inside other entries, a screenshot shown as a line of raw code, link labels with stray backslashes, and three tables with an empty header row. They are repaired; this is the review pass.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/developers-guide/d4-language-elements.md, docs/users-guide/aliases.md, docs/images/dataphor-server-login.png (new), docs/developers-guide/d4-catalog.md, docs/developers-guide/d4-data-manipulation.md, docs/developers-guide/d4-imperative-statements.md, docs/developers-guide/d4-table-operators.md, docs/reference/system-library/operators/System.iXor.md
repro: verified
----
# What was done

Hand-level repairs to seven Markdown pages under `docs/` plus one new image, undoing defects the one-off AsciiDoc conversion reproduced from malformed source. The old AsciiDoc (`git show 9496c736^:Documentation/<Book>/<Page>.adoc`) was the authority for every passage. Nothing outside `docs/` changed: no code, no build, no test. No application or extension can see any of it, so there is no migration note.

All text edits were made by one script that asserted each match count before writing anything (kept out of the tree; its logic is summarised per arm below). Line endings were preserved per line: the touched pages are CRLF in this `core.autocrlf=true` checkout and LF in the index, and the inserted line breaks use the CRLF of the line edited. Two pre-existing working-copy states were left as they were: `aliases.md` was already mixed (lines 66-71 LF-only in the working copy) and `System.iXor.md` is LF in the working copy. Both are LF in the index, so the commit is unaffected. No page has a byte-order mark, and none was added.

## The arms

- **Three data types given their own entries** (`d4-language-elements.md`, *System Data Types*). `System.Guid` was split out of the `System.String` entry, and `System.DateTime` and `System.Date` out of the `System.TimeSpan` entry, into the bold-linked-term, two-space line-break shape the other entries use, with the `::` dropped and no wording changed. Order is String, Guid, TimeSpan, DateTime, Date, Time, as in the source. The footnote marker `[^1]` stays at the end of the DateTime body with no trailing space, and its footnote text at the bottom of the page is about date/time ranges, which matches.
- **Screenshot converted** (`aliases.md`). `Documentation/Images/DataphorServerLogin.bmp` from `9496c736^` (406 × 357, RGB) was converted with Pillow (`optimize=True`) to `docs/images/dataphor-server-login.png` (10,595 bytes). The PNG's pixels were compared with the BMP's and are identical, and the image was looked at: it is the *Connect to Server* dialog with a remote and an in-process alias. The raw `image::...` text became an image line on its own, between blank lines, with the same shape as the alias-edit image further down the page.
- **Two help-file defects on the same page.** `ll connections` became `All connections`. `In-processIn-process aliases ...` and `Out-of-processOut-of-process aliases ...` became bold-term definition entries (`**In-process**` plus two spaces and a line break, then the unchanged body).
- **21 link labels repaired** (d4-catalog 10, d4-data-manipulation 2, d4-imperative-statements 6, d4-table-operators 3). The rule applied by regex `\[([^\]\[]*)\]\(([^)]*)\)\\>` is: reduce `\\\<` to `\<`, drop a trailing `\\` from the label, and move the `\>` inside the label. Targets are unchanged. Two examples: `[\<order definition](#orders)\>` became `[\<order definition\>](#orders)`, and `[read \\\<accessor block\\](#properties)\>` became `[read \<accessor block\>](#properties)`. The script refused to write unless it made exactly 21 replacements, and it made 21.
- **Three tables given a real header.** In the type-conversion matrix (`d4-language-elements.md`), the native-representations table (`d4-catalog.md`) and the truth table (`System.iXor.md`), the empty row was deleted and the real header row moved above the delimiter row. The delimiter rows are unchanged, including iXor's space-padded widths.

# Validation (all run 2026-12-18, after the edits)

- Link-label detector `grep -rnoE '\]\([^)]*\)\\>' docs | wc -l`: 21 before, **0** after.
- Empty-header detector `grep -rn --include=*.md -E '^\|(\s*\|)+\s*$' docs` now reports only the hand-written label/value tables: `docs/coverage-report.md:7`, `docs/perf-baseline.md:11,103,155,211`, `docs/precompilation-research.md:19,148`. That is **seven** rows, not the eight the fix ticket stated. The count was seven before the edits as well (ten hits in all, three of them the tables fixed here), so the ticket's figure was a miscount and no row is missing.
- Run-on detector for the data types, `grep -rnoE '\]\([^)]*\)::[A-Z]' docs`: 0 hits anywhere under `docs/`, so no other definition-list item was swallowed this way.
- Every step of `.github/workflows/docs.yml` was run, and all passed:
  - `check_size.py`: 75 files, 0 over.
  - `check_notes.py`: 391 entries, 0 errors.
  - `check_links.py docs --installed-set installer/image/installed-docs.txt --index-coverage`: 584 files, 4432 links, 0 errors. This covers the new image reference, and `images/` is in the installed set.
  - `check_d4.py docs --classes tests/goldens/registered-classes.txt`: 0 errors.
  - `check_quotes.py`: 6 quoted statements, 0 errors.
- `python tools/path-hygiene-check/check_paths.py`: clean.

No build or test run: nothing outside `docs/` changed. No test was added. These are prose pages that nothing executes, and the detector greps above are the reproduction.

# For the reviewer

- Read the rendered pages for the arms rather than the diff alone: the System Data Types list and the conversion matrix in `d4-language-elements.md`, the top of `aliases.md`, the native-representations table in `d4-catalog.md` (about line 547), and `System.iXor.md`.
- The install image gains one file (`docs/images/dataphor-server-login.png`). AGENTS.md's "590 files under `docs/`" figure is dated 2026-12-12, so it was left alone, as the fix ticket said.
- Known gap, deliberately out of scope (as the fix ticket says): 23 links into `d4-catalog.md` whose `#security`, `#references` and `#metadata` fragments each match two headings and resolve to the first. Settling each one needs the surrounding sentence read, and that was not attempted here.
- No gate was added for these defect shapes. The detectors are one-line greps recorded above, should anyone want to make one permanent.
