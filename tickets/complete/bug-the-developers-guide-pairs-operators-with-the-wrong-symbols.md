description: Two tables in the developer documentation - one telling you which operator to write to give your own type a meaning for a symbol such as "greater than", the other listing the symbols in the order they bind - paired most entries with the wrong partner. Both are now rebuilt from the engine's own constants.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/developers-guide/d4-language-elements.md
repro: verified
----
# What was done

Documentation only, one file: `docs/developers-guide/d4-language-elements.md`. No other file touched, no code change, nothing an application, a deployment script or a C# extension can observe.

**In `ticket(implement): bug-the-developers-guide-pairs-operators-with-the-wrong-symbols`** (21 insertions, 19 deletions):

- **Operator precedence table** replaced. It had been four rows of one precedence level's operators paired with the *next* level's description, and the last level's description (`Relational`) was missing entirely. It now reads as ten levels each with its own description. The bitwise-or symbol in the `Bitwise Binary` row is escaped as `\|`, which is what caused the damage when it was not.
- **Symbol-to-operator-name table** replaced. From its tenth row on, each symbol had sat beside the previous row's operator name, with the two columns swapped as well, and `iCompare` had no row at all. All 18 rows now pair correctly, columns in the documented order (Symbol, Operator Name). The `in` row's doubly-nested link fragment became a plain `[iIn](...)`, and the relational row's `rename \\{}` - which rendered a visible stray backslash - became `rename {}`.
- **`⇐` → `\<=`** on the two lines outside those tables (the prose about nils and the comparison-resolution paragraph). This is a character substitution the old documentation format applies; it is not an operator D4 reads.
- **`#### Comparison Operator Resolution`** added as its own heading above the paragraph that began *Comparison OperatorsResolutionFor the comparison operators ...* - two help-file headings that had run together with the paragraph following them.

**In the review stage**, two further remnants of the same conversion damage, in the very paragraph above the precedence table:

- `2 **3** 2 is evaluated as 2 **(3** 2)` → `2 \*\* 3 \*\* 2 is evaluated as 2 \*\* (3 \*\* 2)`. The exponentiation operator had been eaten as bold markup, so the one worked example of right-associativity showed a bold `3` and no operator at all.
- `forced using parentheses and.` → `forced using parentheses (( and )).` The sentence names the two literal bracket tokens; the old source's `((` … `))` had been read as an index term, which printed the word *and* alone and dropped the brackets the sentence is about.

# How it was verified

Build: `dotnet build Dataphor.slnx` - 0 errors, 203 warnings (all pre-existing). No tests: the diff is prose, and nothing in `tests/` or `tools/` reads this page (the only references to the developers guide in the test tree are a comment in `AssignmentValueOwnershipSlotTest.cs` and a path to `d4-catalog.md` in `ReferenceSignatureGoldenTest.cs`, neither touched).

All four documentation gates from `.github/workflows/docs.yml` were run after the review's own edits and pass:

```
python tools/docs-size-check/check_size.py              65 files, 0 over the limit
python tools/docs-migration-notes/check_notes.py        359 entries on 35 pages, 0 errors
python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt
                                                        573 files, 4312 links, 0 errors
python tools/docs-d4-check/check_d4.py docs --classes tests/goldens/registered-classes.txt
                                                        573 files, 1094 class names, 0 errors
```

`docs/developers-guide/` is in neither word-limit set, so the size check does not gate it; no migration note is owed, for the reason above. The file is still CRLF with no byte-order mark (1015 CRLF, no lone CR, no lone LF), confirmed after the review's edits.

# Review findings

Read the `ticket(implement): bug-the-developers-guide-pairs-operators-with-the-wrong-symbols` diff before the handoff, then re-derived both tables from scratch rather than checking the implementer's working.

**Confirmed correct.**

- **All 18 symbol/operator pairs, re-derived independently from the engine.** `src/engine/DAE/Language.D4/Keywords.cs` and `src/engine/DAE/Language.D4/Instructions.cs` name the same concepts (`BitwiseAnd = "&"` beside `BitwiseAnd = "iBitwiseAnd"`), so joining the two files on the constant name gives the mapping the compiler uses. Every row agrees, `?=` → `iCompare` included. All 18 link targets exist and each link's text matches its target file.
- **All 10 precedence rows against the old source** (`9496c736^:Documentation/DevelopersGuide/D4LanguageElements.adoc`, lines 952-974 for the precedence table and 1169-1187 for the symbol table). Row for row, including the two deliberate deviations the handoff declares - the un-nesting of the `in` link and `rename \{}` → `rename {}`, both of which are escaping the old format needed and Markdown does not.
- **The page's other two symbol tables were checked and are intact**: the arithmetic table (7 rows, `+` → `iAddition` through `**` → `iPower`) and the unary table (4 rows, `-` → `iNegate` through `exists` → `iExists`), both verified against the same two engine files. Neither contains a `|` in any cell, which is why neither was damaged - this is the finding that closes "could the same thing be wrong elsewhere on this page".
- **The conversion record's own list of damage to this page is now fully discharged.** `tickets/complete/6.3-docs-convert-tooling.md` line 35 recorded four defects in this table pair when the page was converted: the shifted cells and dropped `iCompare` row, `<=` shown as `⇐`, the following prose run together, and the nested link in the `in` row. All four are addressed - the first three by the implement stage, and the review found no fifth.
- **No table anywhere under `docs/` has a cell-count anomaly.** Wrote an escape-aware splitter (honouring `\|` and skipping pipes inside code spans) and compared every body row of every table on all 573 pages against its header: 0 mismatches. This does not *prove* no pipe-spill survives, for the reason the implement stage gave - a completed spill preserves the count - but it does rule out any table that is still mid-spill, which the naive check could not distinguish from the five false positives it reports.
- **The `\|` escape is the page set's own convention, not a new choice**: `docs/developers-guide/d4-lexical-elements.md` line 411 already writes the bitwise-or symbol as `[\|](...System.iBitwiseOr.md)`. The published rendering was still not inspected in a browser, but the product opens documentation by shell-executing the `.md` file (`Dataphoria.DefaultHelpFileName` is `..\docs\README.md`) or sending the reader to GitHub, and GitHub-flavoured Markdown specifies `\|` as a literal pipe inside a table cell.
- **Glyph sweep across the whole tracked tree**, not just `docs/`: `⇐` appears nowhere outside the tickets that discuss it.
- **The new heading's depth and extent.** `#### Comparison Operator Resolution` sits under `### Binary Expression` and runs to `### Arithmetic Expression`; the page uses `####` at that depth nearby. The old source ran two help-file headings together (*Comparison Operators* and *Resolution*, the same breadcrumb-concatenation artifact visible at `docs/developers-guide/application-development-concepts.md` line 90), so the single merged heading is an editorial synthesis rather than a literal restoration. Accepted: the table immediately above already is the comparison-operator section, so a nested *Resolution* under a second *Comparison Operators* heading would read worse, and adding a heading only adds an anchor, so no existing link moved.

**Fixed in this pass (minor).** Two remnants of the same conversion damage in the *Operator Precedence* paragraph the implement stage rewrote the table of, both described under *What was done* above: the eaten exponentiation operators in the right-associativity example, and the lost `((` / `))` in the sentence naming them. Both were on the conversion tool's recorded list for this page's neighbourhood and both are three-character repairs in the section the ticket owns, so they belong in this pass rather than in a ticket. Checked afterwards that no other page has mangled exponentiation markup (`grep -rnE '\*\*[0-9]+\*\*' docs` reports only legitimate bold emphasis in planning documents).

**Filed (major, class-level).** `tickets/backlog/bug-the-guides-still-carry-damage-from-their-conversion.md`. Reading the conversion tool's completion record to confirm this ticket's scope surfaced that it lists seven groups of damage the conversion faithfully reproduced, of which this ticket repaired one, and that the record's own closing line - "a repair would be a hand edit in `docs/` after landing or a decision to leave it" - was never acted on. Four groups were confirmed still live by reading the pages: three data types with no entry of their own in this very file's *System Data Types* list (`System.Guid`, `System.DateTime` and `System.Date`, buried mid-paragraph in other entries with the literal `::` showing), a screenshot printed as raw code in `docs/users-guide/aliases.md`, mangled link-label backslashes in `docs/developers-guide/d4-catalog.md`, and - found here, not on that record - three tables that render with a blank header row and their real header as the first row of data. Filed as one ticket with four arms rather than four tickets, because every arm resolves at the same place and by the same decision: a hand edit in `docs/`, which is the call the record left open. Site-claim grep over the five working stages found nothing already touching those pages. Deliberately **not** filed as an arm: the record's note about 23 ambiguous `#Security`/`#References`/`#Metadata` links into `d4-catalog.md`, because those anchors now disambiguate and whether each of the 40 links that reach a same-named subsection was meant to reach the chapter can only be settled by reading each link's sentence - investigation, not a verified defect, and the ticket says so.

**Tests.** None added and none removed. The implement stage added none, correctly: the page is prose, and the project's testing rule asks for a characterization test where behaviour is ported or changed. Nothing executes this file, so there is no layer at which a test could pin it; the four documentation gates are what stands in for one, and the escape-aware sweep above is a stronger check than any of them for this particular damage class but is not worth landing as a checker - as the implement stage established and this pass confirmed by running it, it reports nothing today and cannot see the damage once it has settled.

**Tripwires.** None recorded, and deliberately so: there is no "fine now, matters if X" left here. The one thing that looked like a candidate - whether a future non-GitHub Markdown viewer would render `\|` as a literal backslash-pipe - is not conditional knowledge worth a `NOTE:`, because the convention is already established across the page set and would move as one if it ever moved.

**Nothing found** on: the precedence ordering itself (matches the old source row for row, and the symbol groupings match the keyword constants); the file's encoding and line endings (preserved, re-measured after the review's edits); regressions in links or anchors (the link gate covers every anchor on the page and reports none pending or broken); and the remaining two symbol tables on the page, covered above.
