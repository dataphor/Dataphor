description: Several pages of the guides still show mistakes left behind when the documentation was converted out of its old format - three data types are buried inside other entries instead of having entries of their own, a screenshot shows up as a line of raw code, link labels print stray backslashes, and three tables have an empty header row.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/developers-guide/d4-language-elements.md, docs/users-guide/aliases.md, docs/images/dataphor-server-login.png (new), docs/developers-guide/d4-catalog.md, docs/developers-guide/d4-data-manipulation.md, docs/developers-guide/d4-imperative-statements.md, docs/developers-guide/d4-table-operators.md, docs/reference/system-library/operators/System.iXor.md
repro: verified
----
# What this is about

The documentation under `docs/` was converted once, by a script, from an AsciiDoc tree (and, before that, from a help file). Where the old source was malformed the converter reproduced the malformation. Every arm below was re-read in the tree on 2026-12-18 and traced to the old source. Nothing here is code: every fix is a hand edit to a Markdown page, plus one new image. No application, deployment script or extension can see any of it, so no migration note is owed. No new test (prose pages; nothing executes them).

The old AsciiDoc is the authority for what a mangled passage should say. It was deleted in commit `9496c736`, so read it as `git show 9496c736^:Documentation/<Book>/<Page>.adoc` (for example `Documentation/DevelopersGuide/D4LanguageElements.adoc`, `Documentation/UsersGuide/Aliases.adoc`, `Documentation/DevelopersGuide/D4Catalog.adoc`). The conversion tool itself (`tools/docs-convert/`) has also been deleted; its rules are readable at `git show 69433e8c:tools/docs-convert/README.md`.

Line numbers below were measured on 2026-12-18; find each site by its text if they have moved.

# The arms

## Three data types have no entry of their own

`docs/developers-guide/d4-language-elements.md`, the *System Data Types* list. Every type there is an entry of this shape - a bold linked term, two trailing spaces, a line break, then the body:

```
**[System.String](../reference/system-library/types/System.String.md)**  
System.String is the set of all character strings. ...
```

In the AsciiDoc source (`D4LanguageElements.adoc` lines 111, 122, 136) the items for `System.Guid`, `System.DateTime` and `System.Date` had no space after the `::` that separates term from body, so the converter took them as more of the preceding paragraph. Today:

- Line 70, the `System.String` entry, ends `... defined case-sensitively. [System.Guid](../reference/system-library/types/System.Guid.md)::System.Guid is the set of all possible Globally Unique Identifiers ... generates a new globally unique identifier.`
- Line 73, the `System.TimeSpan` entry, ends `... is one tick. [System.DateTime](...)::System.DateTime is the set of all possible dates, with a time component ... is 1 second. [^1] [System.Date](...)::System.Date is the set of all possible dates from a fixed point ... to December 31, 9999 C.E.`

Split each run-on into its own entry in the shape above: cut at the space before `[System.X](...)::`, make the term `**[System.X](<same link>)**` followed by two spaces and a line break, drop the `::`, and start the body with `System.X is ...`. Separate entries with a blank line, as the others are. Order stays as the source has it: String, Guid, TimeSpan, DateTime, Date, Time. The footnote marker `[^1]` belongs to the `System.DateTime` entry (in the source the footnote follows the DateTime body; its text at the bottom of the page is about date and time ranges) - keep it at the end of the DateTime body, with no trailing space after it. Do not change any wording.

## A screenshot shows up as raw code

`docs/users-guide/aliases.md` line 18 ends `... using the Connect To Server dialog: image::../Images/DataphorServerLogin.bmp\[Dataphoria Server Login\]`. In the source the `image::` line directly followed the paragraph, so AsciiDoc read it as text. The picture was never converted, because the converter only converted images a page actually used.

- Convert the image. It is `Documentation/Images/DataphorServerLogin.bmp` in `9496c736^` (406 × 357, RGB; it is the 3.x *Connect to Server* dialog with a remote and an in-process alias - verified by looking at it). The converter's rule was: kebab-case name, BMP to PNG through Pillow with `optimize=True`, written flat into `docs/images/`. So: `git show "9496c736^:Documentation/Images/DataphorServerLogin.bmp" > <scratch>/login.bmp`, then `Image.open(...).save("docs/images/dataphor-server-login.png", "PNG", optimize=True)` (Pillow 13 is installed on the machine that measured this). Write the `.bmp` to the scratchpad, not the tree.
- Rewrite the page: the paragraph ends at `... Connect To Server dialog:`, then a blank line, then `![Dataphoria Server Login](../images/dataphor-server-login.png)` on its own line, then a blank line before `This interface provides ...`. That matches the shape of the next image on the same page (`![Dataphoria Server Alias Edit](../images/dataphor-server-alias-edit.png)`).

`docs/images/` is installed (`installer/image/installed-docs.txt` lists `images/`), so the install image gains one file. AGENTS.md's figure of 590 files under the image's `docs/` is dated "Measured 2026-12-12" and does not need to change.

While on this page, two defects that came from the help-file conversion before the AsciiDoc (they are in `Aliases.adoc` too) and are equally visible to a reader:

- Line 8 begins `ll connections to a Dataphor Server` - the `A` is lost. Make it `All connections`.
- Lines 10 and 12 begin `In-processIn-process aliases ...` and `Out-of-processOut-of-process aliases ...`: a definition term run into its body. Write them as the two-item definition list they were, in the bold-term shape used elsewhere in the guides: `**In-process**  ` (two trailing spaces), line break, `In-process aliases allow ...`; the same for `**Out-of-process**`. Body wording unchanged.

## Link labels with the closing `>` outside, three of them with stray backslashes

The AsciiDoc cross-reference `<<Orders, <order definition>>>` - a link whose label is a grammar symbol in angle brackets - came out with the closing `>` after the link instead of inside its label: `[\<order definition](#orders)\>`. On the page the `>` sits outside the underlined link text. Where the source had escaped the label's own brackets (`<<Select_Statement, \<order clause\>>>`), the escaping compounded and the label prints backslashes: `[\\\<order clause\\](...)\>` renders as `\<order clause\` followed by `>`.

21 sites, all in the Developer's Guide, found by `grep -rnoE '\]\([^)]*\)\\>' docs` (that command reports exactly these 21, and every match is one of them):

- `d4-catalog.md` lines 381, 424 (four links), 430, 491, 513, 1934 (two links) - the three with stray backslashes are 491 (`[read \\\<accessor block\\](#properties)\>`), 513 (`[write \\\<accessor block\\](#properties)\>`) and 1934's second link (`[\\\<order clause\\](d4-data-manipulation.md#select-statement)\>`).
- `d4-data-manipulation.md` lines 390, 417.
- `d4-imperative-statements.md` lines 50, 64, 152 (two), 334, 533.
- `d4-table-operators.md` lines 107, 702, 969.

The fix is one rule: move the `\>` inside the label and reduce the label's escaping to a single backslash before each angle bracket - `[\<order definition](#orders)\>` becomes `[\<order definition\>](#orders)`, and `[read \\\<accessor block\\](#properties)\>` becomes `[read \<accessor block\>](#properties)`. Link targets do not change. Do it with a small script that counts its replacements (21) and then re-run the grep above (0 hits), rather than 21 hand edits.

## Three tables with an empty header row

A Markdown table must have a header row. These three were declared header-less in the source, so the converter emitted an empty header and pushed the real one into the body, where it renders as an ordinary data row under a blank one:

- `docs/developers-guide/d4-language-elements.md` line 93 - the type-conversion matrix, 14 columns (`From\To | Boolean | Byte | ...`).
- `docs/developers-guide/d4-catalog.md` line 547 - the native representations (`[Native Accessor](...) | Native (.NET) Type | [Metadata Tag Name](#metadata)`).
- `docs/reference/system-library/operators/System.iXor.md` line 7 - the truth table (`Left Side | Right Side | Result`).

Fix each by deleting the empty row and moving the real header row above the delimiter row (`|----|...`), so the table reads header, delimiter, data. Keep the delimiter row as it is (iXor's is space-padded to the column widths; leave its widths alone).

Detector, worth keeping in the handoff: `grep -rn --include=*.md -E '^\|(\s*\|)+\s*$' docs`. Today it reports these three plus eight rows on three hand-written pages - `docs/coverage-report.md`, `docs/perf-baseline.md`, `docs/precompilation-research.md` - whose label/value tables deliberately have no header. Leave those three pages alone; after the fix the detector should report only them.

## Not in scope

The conversion record also listed 23 links into `d4-catalog.md` whose `#security`, `#references` and `#metadata` fragments matched two headings each and went to the first. Whether each link was meant for the chapter or the same-named subsection can only be settled by reading the sentence around it; that is a separate piece of reading work and is deliberately not an arm here.

# Done when

Each arm reads correctly on the page, the detector greps above report what they should, and the four documentation gates of `.github/workflows/docs.yml` pass:

```
python tools/docs-size-check/check_size.py
python tools/docs-migration-notes/check_notes.py
python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt
python tools/docs-d4-check/check_d4.py docs --classes tests/goldens/registered-classes.txt
```

No build or test run is needed: nothing outside `docs/` changes. Preserve each page's line endings and byte-order-mark state (check with `file` before editing; the converter wrote LF and no BOM, but the checkout may differ).

# TODO

- Split the `System.Guid`, `System.DateTime` and `System.Date` entries out of the `System.String` and `System.TimeSpan` entries in `d4-language-elements.md`, keeping `[^1]` with DateTime.
- Convert `DataphorServerLogin.bmp` from `9496c736^` to `docs/images/dataphor-server-login.png` and replace the raw `image::` text in `aliases.md` with an image line.
- Fix `ll connections` and the two run-together `In-process` / `Out-of-process` terms in `aliases.md`.
- Script the 21 link-label repairs; confirm 21 replacements and a zero-hit re-grep.
- Promote the real header row in the three tables.
- Run the four documentation gates and the two detector greps; record their output in the review handoff.
