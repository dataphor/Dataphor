description: Two tables in the developer documentation - one telling you which operator to write to give your own type a meaning for a symbol such as "greater than", the other listing the symbols in the order they bind - paired most entries with the wrong partner. Both are now rebuilt from the engine's own constants.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/developers-guide/d4-language-elements.md
repro: verified
----
# What was done

Documentation only, one file: `docs/developers-guide/d4-language-elements.md`. 21 insertions, 19 deletions, no other file touched.

- **Operator precedence table** (lines 600-611) replaced. It had been four rows of one precedence level's operators paired with the *next* level's description, and the last level's description (`Relational`) was missing entirely. It now reads as ten levels each with its own description. The bitwise-or symbol in the `Bitwise Binary` row is escaped as `\|`, which is what caused the damage when it was not.
- **Symbol-to-operator-name table** (lines 728-747) replaced. From its tenth row on, each symbol had sat beside the previous row's operator name, with the two columns swapped as well, and `iCompare` had no row at all. All 18 rows now pair correctly, columns in the documented order (Symbol, Operator Name). The `in` row's doubly-nested link fragment (`[link:O-System.iIn.html\[iIn](...)\]`) became a plain `[iIn](...)`, and the relational row's `rename \\{}` - which rendered a visible stray backslash - became `rename {}`.
- **`⇐` → `\<=`** on the two lines outside those tables (549 and 749, the prose about nils and the comparison-resolution paragraph). This is an AsciiDoc character substitution that survived the Markdown conversion; it is not an operator D4 reads.
- **`#### Comparison Operator Resolution`** added as its own heading above the paragraph that began *Comparison OperatorsResolutionFor the comparison operators ...* - two help-file headings that had run together with the paragraph following them. The paragraph now begins at *For the comparison operators*.

# How it was verified

No build and no tests: the change is prose and tables, and nothing an application, a deployment script or a C# extension can observe changed. `docs/developers-guide/` is in neither word-limit set, so no size check; no migration note for the same reason.

Both documentation gates from `.github/workflows/docs.yml` that cover this page were run and pass:

```
python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt
  573 files scanned, 4312 links checked, 0 errors, 0 pending, 17 external

python tools/docs-d4-check/check_d4.py docs --classes tests/goldens/registered-classes.txt
  573 files scanned, 1094 class names checked, 0 errors
```

Beyond the gates, three checks against the risk the ticket named - a transcription slip in an 18-row table:

- **Every symbol/operator pair was checked against the engine, mechanically.** `src/engine/DAE/Language.D4/Keywords.cs` and `src/engine/DAE/Language.D4/Instructions.cs` name the same concepts (`BitwiseAnd = "&"` beside `BitwiseAnd = "iBitwiseAnd"`), so joining the two files on the constant name yields the mapping the compiler actually uses. All 18 rows of the fixed table agree with it, including the three the old table got wrong or lost (`\>` → `iGreater`, `\>=` → `iInclusiveGreater`, `?=` → `iCompare`). Each row's link text was also confirmed to match its link target, and all 18 target files exist (the link gate covers that too).
- **Cell counts, escape-aware.** Every row of both tables splits into exactly 2 cells when the split honours `\|`. A naive splitter that ignores the escape reports 3 cells on the bitwise-or row - which is precisely the bug class, and the reason a cell-count check over `docs/` cannot find it: the damaged rows preserved their cell count.
- **Glyph sweep.** `⇐`, `⇒`, `≤` and `≥` no longer appear anywhere in `docs/`.

File is still CRLF with no byte-order mark (1015 CRLF, no lone CR, no BOM) - confirmed after editing.

# What a reviewer should look at

- **The two replacement blocks against the ticket's text**, which is the one place a slip could hide that the checks above would not catch. The ticket's blocks were themselves transcribed from the AsciiDoc source in git history (`9496c736^:Documentation/DevelopersGuide/D4LanguageElements.adoc`, symbol table at its lines 1169-1187, precedence table at 952-974); both were re-read during this stage and the replacements match them, with the two deliberate deviations noted above (the nested `in` link and `rename \{}`).
- **The new heading's depth and extent.** `#### Comparison Operator Resolution` sits under `### Binary Expression` (line 712) and runs to `### Arithmetic Expression` (line 767). The page already uses `####` at that depth nearby (`#### Dot Invocation`, `#### Operator Invocation`). Adding a heading only adds an anchor, so no existing link breaks - the link gate confirms that.
- **How `\|` renders in the published tables.** It is the escape `docs/developers-guide/d4-lexical-elements.md` already uses for the same symbol, so it is the page set's own convention rather than a new choice, but the rendered output was not inspected in a browser during this stage.

# Known gaps

- **The same run-together-headings artifact survives in one other page**, `docs/developers-guide/application-development-concepts.md` line 90. The ticket declared it out of scope and it was left alone.
- **No mechanical guard was added, by design.** The ticket established that a cell-count check cannot detect this damage class, since the spill preserves the count; the five rows such a check reports across `docs/` are all false positives from a literal `|` inside a code span. There is nothing to build here beyond the two tables.
- **Only this page was audited for the mis-pairing class.** Other tables converted from the same AsciiDoc set could in principle carry the same damage from an unescaped `|`, and nothing systematic was run to rule that out - the glyph sweep covered `⇐`-family characters across `docs/`, not pipe-spill mis-pairing.
