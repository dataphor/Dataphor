description: Several pages of the guides still show mistakes left behind when the documentation was converted out of its old format - three data types are buried inside the middle of other entries instead of having entries of their own, a screenshot shows up as a line of raw code, and two link labels print stray backslashes.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/developers-guide/d4-language-elements.md, docs/users-guide/aliases.md, docs/developers-guide/d4-catalog.md, docs/reference/system-library/operators/System.iXor.md, tickets/complete/6.3-docs-convert-tooling.md
repro: verified
severity: wrong-result
likelihood: normal-use
tradeoffs: Each instance is a hand edit in a page nobody is otherwise touching, and a maintainer may reasonably say the text is all still *on* the page and that reader-facing polish of a 20-year-old guide is worth less than engine work.
----
# What this is about

The documentation was converted once, from its old format into the Markdown under `docs/`. The conversion was faithful, and that is the problem: where the old source itself was malformed, the converter reproduced the malformation rather than guessing. The agent that built the conversion tool wrote down what it saw, in the *Source defects seen in the output* section of `tickets/complete/6.3-docs-convert-tooling.md`, and closed with "a repair would be a hand edit in `docs/` after landing or a decision to leave it." That decision was never made, and the hand edits were never done.

One of the seven groups on that list has since been repaired - the two operator tables, by `bug-the-developers-guide-pairs-operators-with-the-wrong-symbols`, which also cleaned up the stray exponentiation markup and the lost parentheses in the same section. This ticket is the rest of the list, plus one more group found while reviewing that work.

Each arm below was confirmed present in the tree on 2026-12-14 by reading the page. Nothing here is a code change: every fix is an edit to a Markdown file under `docs/`, and no application, deployment script or extension can observe any of it, so no migration note is owed.

# The arms

**Three data types have no entry of their own.** `docs/developers-guide/d4-language-elements.md`, the *System Data Types* list, lines 70 and 73. The old source wrote these list items with no space after the `::` that separated term from body, so the converter could not see them as items at all. The result is that the descriptions of `System.Guid`, `System.DateTime` and `System.Date` sit buried in the middle of the paragraphs belonging to `System.String` and `System.TimeSpan`, with the literal `::` still showing. A reader scanning the list for the GUID type finds nothing under its own name. This is the arm that makes the ticket a defect rather than a tidy-up: the page tells a reader D4 has no such type.

**A screenshot shows up as raw code.** `docs/users-guide/aliases.md`, line 18, ends with `image::../Images/DataphorServerLogin.bmp\[Dataphoria Server Login\]` printed as text. In the old source that line followed a paragraph directly, which the old format reads as more of the paragraph rather than as a picture. So the page describing how to pick an alias in the Connect To Server dialog never shows the dialog. Note that the image reference is escaped text rather than a link, which is why the link checker does not report it - and why the picture it names needs to be found in `docs/images/` (under its converted name) before the line can be rewritten as an image.

**Two link labels print stray backslashes.** `docs/developers-guide/d4-catalog.md`, line 1932, carries `[\\\<order clause\\](...)` where the label should read `<order clause>`. The old source had literal backslashes in the label and the escaping compounded through the conversion.

**Three tables render with a blank header row and their real header as the first row of data.** `docs/developers-guide/d4-language-elements.md` line 93 (the type-conversion matrix, 14 columns), `docs/developers-guide/d4-catalog.md` line 545 (the native accessors) and `docs/reference/system-library/operators/System.iXor.md` line 7 (the truth table). Markdown requires a table to have a header row; the old source declared these three tables as having none, so the converter emitted an empty one and pushed the real header down into the body. The fix is to promote that first row. Found during the review of the operator-table ticket, not on the conversion tool's own list.

A fifth item on the conversion record - 23 links into `d4-catalog.md` whose `#Security`, `#References` and `#Metadata` fragments matched two headings each and were resolved to the first - is **not** confirmed and is deliberately not an arm. Those anchors now disambiguate (`#security` and `#security-1`, and so on) and the links are split across both forms: 48 point at the main *Security* chapter, 37 at the *Objects* subsection of the same name, 9 at the main *References* chapter and 3 at the *Metadata* subsection. Whether each of the 40 that reach a subsection was meant to reach the chapter can only be settled by reading the sentence each link sits in. That reading is worth doing, but it is a separate piece of work from the four mechanical repairs above and should not be bundled with them.

# What done looks like

Each arm reads correctly on the page, and the four documentation gates in `.github/workflows/docs.yml` still pass: `tools/docs-size-check/check_size.py`, `tools/docs-migration-notes/check_notes.py`, `tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt` and `tools/docs-d4-check/check_d4.py docs --classes tests/goldens/registered-classes.txt`.

The blank-header arm has a one-line detector worth keeping in the handoff, since it is the only arm a machine can find: `grep -rn --include=*.md -E '^\|(\s*\|)+\s*$' docs`. It reports six pages today; three are these tables and three (`docs/coverage-report.md`, `docs/perf-baseline.md`, `docs/precompilation-research.md`) are hand-written label/value tables that deliberately have no header and must be left alone.

No new test. These are prose pages: nothing executes them, and the project's own testing rule asks for a characterization test where behaviour is ported or changed, which is not the case here.
