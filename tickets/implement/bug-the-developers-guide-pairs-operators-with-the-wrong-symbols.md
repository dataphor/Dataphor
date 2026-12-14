description: Two tables in the developer documentation - one telling you which operator to write to give your own type a meaning for a symbol such as "greater than", the other listing the symbols in the order they bind - pair most entries with the wrong partner, so anyone reading either gets the wrong answer.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/developers-guide/d4-language-elements.md
repro: verified
----
# What is wrong

Two tables in `docs/developers-guide/d4-language-elements.md` are damaged in the same way: from one row onwards, every entry is paired with the previous row's partner.

**The symbol-to-operator-name table** (header on line 728, rows 730-747), under *These operators are system-provided for the system data types where appropriate, but may be overloaded for other types by using the operator name given by the following table*. It gives, for each operator symbol D4 understands, the name of the operator to declare if you want your own type to answer that symbol. It is one of the few places a developer looks that mapping up. From its tenth row onwards each symbol sits beside the operator name of the row above it - the page says `>` is answered by `iInclusiveLess` and the three-way comparison `?=` by `iInclusiveGreater` - and `iCompare`, which is what actually answers `?=`, has no row at all. The columns are also swapped from that row on: the operator name is in the Symbol column and the symbol in the Operator Name column.

**The operator precedence table** (header on line 600, rows 602-611), under *The following table lists the built-in operators of D4 in order of precedence from highest to lowest*. The ticket that filed the first table missed this one; it was found while researching the cause, measured 2026-12-13. From the bitwise row onwards it reads as four rows that each pair one precedence level's operators with the *next* level's description: `Bitwise Binary` appears as an operator list whose description is `**and**`, `Logical And` as an operator list whose description is the `in or xor ...` keywords, and so on. The description of the last level, `Relational`, was lost entirely - the table ends with the relational keywords in the Operator(s) column and nothing beside them.

# How we know what the correct content is

Three independent sources, all agreeing:

- The engine's own two tables of constants: `src/engine/DAE/Language.D4/Instructions.cs` (operator names) and `src/engine/DAE/Language.D4/Keywords.cs` (symbols). Measured 2026-12-13.
- `docs/developers-guide/d4-lexical-elements.md` lines 401-421, which carries the same mapping as a list of links rather than a table and is undamaged.
- The AsciiDoc source the page was converted from, still in git history at `9496c736^:Documentation/DevelopersGuide/D4LanguageElements.adoc` - the symbol table at its lines 1169-1187 and the precedence table at its lines 952-974. This is where the lost `Relational` description comes from; nothing in the current tree has it.

# Why it is wrong, which is also how to avoid doing it again

Both tables have a row whose content *is* the bitwise-or symbol, `|`, and in neither was that character escaped. A cell ends at a `|` in AsciiDoc and in Markdown both, so each of those rows ended early and spilled an extra cell into the table; because the converter laid cells out two at a time, every row after the spill kept the previous row's partner. In the symbol table the row collapsed to two empty cells (`|  |  |`, line 738) and the columns ended up swapped as well; in the precedence table the row kept its first cell, so the damage left no blank row to notice.

The damage is older than the Markdown conversion: it is already in the AsciiDoc source above, and the Markdown conversion reproduced it faithfully. One unescaped character, every row after it wrong.

**It is just these two tables.** A check for Markdown table rows whose cell count differs from their header, run over all of `docs/` on 2026-12-14, reports five rows and none of them is in this file - all five are false positives from a literal `|` inside a code span. That is the point worth keeping: a cell-count check cannot find this class, because the damage preserves the cell count. No mechanical guard is available, so there is nothing to build here beyond fixing the two tables.

# What a reader should be able to do afterwards

Look up any D4 operator symbol in the symbol table and get the name of the operator to declare for it, matching what the engine resolves; and read the precedence table as ten levels, each with its own description. Nothing else about the page needs to change: the surrounding prose about how the compiler fills in the rest of the comparison operators from an `iEqual`, an `iLess` or an `iCompare` is correct as written, and names `iCompare` correctly two paragraphs below the table.

# Exact replacement content

Copy these bytes. The file is **CRLF with no byte-order mark** - preserve that. Note `\|` for the bitwise-or symbol, which is the escape `d4-lexical-elements.md` already uses for it.

The precedence table, replacing lines 600-611:

```markdown
| Operator(s) | Description |
|----|----|
| . \[\] | Qualifier or Indexer |
| ~ +(unary) -(unary) **not exists** | Unary |
| \*\* | Exponentiation |
| \* / **div mod** | Multiplicative |
| \+ - | Additive |
| = \<\> \< \> \<= \>= ?= | Comparison |
| ^ & \| \<\< \>\> | Bitwise Binary |
| **and** | Logical And |
| **in or xor like matches between is as** | Logical Binary or Ternary or Type Operator |
| **where over remove add rename {} group return explode adorn redefine union minus intersect join times having without** | Relational |
```

The symbol table, replacing lines 728-747:

```markdown
| Symbol | Operator Name |
|----|----|
| **and** | [iAnd](../reference/system-library/operators/System.iAnd.md) |
| **or** | [iOr](../reference/system-library/operators/System.iOr.md) |
| **xor** | [iXor](../reference/system-library/operators/System.iXor.md) |
| **like** | [iLike](../reference/system-library/operators/System.iLike.md) |
| **matches** | [iMatches](../reference/system-library/operators/System.iMatches.md) |
| **in** | [iIn](../reference/system-library/operators/System.iIn.md) |
| ^ | [iBitwiseXor](../reference/system-library/operators/System.iBitwiseXor.md) |
| & | [iBitwiseAnd](../reference/system-library/operators/System.iBitwiseAnd.md) |
| \| | [iBitwiseOr](../reference/system-library/operators/System.iBitwiseOr.md) |
| \<\< | [iShiftLeft](../reference/system-library/operators/System.iShiftLeft.md) |
| \>\> | [iShiftRight](../reference/system-library/operators/System.iShiftRight.md) |
| = | [iEqual](../reference/system-library/operators/System.iEqual.md) |
| \<\> | [iNotEqual](../reference/system-library/operators/System.iNotEqual.md) |
| \< | [iLess](../reference/system-library/operators/System.iLess.md) |
| \> | [iGreater](../reference/system-library/operators/System.iGreater.md) |
| \<= | [iInclusiveLess](../reference/system-library/operators/System.iInclusiveLess.md) |
| \>= | [iInclusiveGreater](../reference/system-library/operators/System.iInclusiveGreater.md) |
| ?= | [iCompare](../reference/system-library/operators/System.iCompare.md) |
```

Two things that change inside those blocks and are worth calling out so they are not read as transcription slips:

- The `in` row's cell currently holds a fragment of the help-file link syntax the page was converted from, `[link:O-System.iIn.html\[iIn](...)\]`; the AsciiDoc source has the same link nested inside itself. It becomes a plain `[iIn](...)`.
- The relational row currently reads `rename \\{}`, which renders as a visible stray backslash. The AsciiDoc source has `\{}`, which is AsciiDoc's way of writing a literal `{}`; in Markdown that is plain `{}`. Keep the token sequence as it is - do not reinterpret what `{}` means in that list.

# The `⇐` glyph

`\<=` is written as the single character `⇐` ("leftwards double arrow") in four places - lines 549, 607, 745 and 749. It is not the operator D4 reads. Two of the four (607 and 745) are inside the tables above and the replacement blocks already fix them; lines 549 and 749 need the same change by hand, to `\<=`, matching how the other comparison symbols are escaped in the same sentences. This is a conversion artifact and not a typo: AsciiDoc replaces `<=` with `⇐` as a built-in character substitution, and the AsciiDoc source has plain `<=` in all four places. A search for `⇐`, `⇒`, `≤` and `≥` over the whole of `docs/` on 2026-12-14 finds these four lines and nothing else.

# The run-together headings - the one judgement call, already made

Line 749 begins *Comparison OperatorsResolutionFor the comparison operators ...* - two headings of the original help file run together with the paragraph that followed them. (The same artifact survives in one other page, `docs/developers-guide/application-development-concepts.md` line 90, which is out of scope here.)

**Restore it as one heading.** Put `#### Comparison Operator Resolution` on its own line above the paragraph and start the paragraph at *For the comparison operators*. That section then runs to `### Arithmetic Expression`, which is right: the paragraphs between are all about how the compiler resolves the comparison operators from an `iEqual`, an `iLess` or an `iCompare`. The page already uses `####` at that depth (`#### Dot Invocation`, `#### Operator Invocation`), and two headings for one paragraph each would be heavier than the content deserves. Adding a heading only adds an anchor, so no existing link breaks.

# Checks

This is documentation only - no build, no tests, no migration note (nothing an application, a deployment script or a C# extension can observe changes), and `docs/developers-guide/` is in neither word-limit set, so no size check. Run the two gates from `.github/workflows/docs.yml` that cover this page:

```
python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt
python tools/docs-d4-check/check_d4.py docs --classes tests/goldens/registered-classes.txt
```

# TODO

- Replace the operator precedence table at lines 600-611 with the block above.
- Replace the symbol-to-operator-name table at lines 728-747 with the block above.
- Change `⇐` to `\<=` on lines 549 and 749 (the other two occurrences are inside the replaced tables).
- Add `#### Comparison Operator Resolution` above the resolution paragraph and drop the run-together words from the start of it.
- Confirm the file is still CRLF with no byte-order mark after editing.
- Run the two documentation gates above.
- Read the rendered tables back and check each row against `src/engine/DAE/Language.D4/Instructions.cs`, `Keywords.cs` and `docs/developers-guide/d4-lexical-elements.md` lines 401-421 - a transcription slip in an 18-row table is the one real risk here.
