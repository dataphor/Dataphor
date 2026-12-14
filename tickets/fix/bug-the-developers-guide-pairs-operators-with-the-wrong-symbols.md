description: A table in the developer documentation that tells you which operator to write when you want to give your own type a meaning for a symbol such as "greater than" pairs most of the symbols with the wrong operator name, so anyone following it writes the wrong one.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/developers-guide/d4-language-elements.md
repro: verified
severity: wrong-result
likelihood: normal-use
tradeoffs: It is documentation rather than code, and anyone who follows the table and writes the wrong operator finds out as soon as they try the symbol and it does not work, so a maintainer may rank it below anything that affects a running server.
----
# What is wrong

`docs/developers-guide/d4-language-elements.md` carries a table under *These operators are system-provided for the system data types where appropriate, but may be overloaded for other types by using the operator name given by the following table* (line 728) that gives, for each operator symbol D4 understands, the name of the operator to declare if you want your own type to answer that symbol. It is one of the few places a developer looks up that mapping.

From its tenth row onwards, every symbol is paired with the operator name of the row above it. The page says, for instance, that `>` is answered by `iGreater`'s neighbour `iInclusiveLess`, and that the three-way comparison `?=` is answered by `iInclusiveGreater`. `iCompare`, which is the operator that actually answers `?=`, has no row at all - although the prose two paragraphs below the table names it correctly.

Measured 2026-12-13 against the engine's own two tables of constants, `src/engine/DAE/Language.D4/Instructions.cs` (the operator names) and `src/engine/DAE/Language.D4/Keywords.cs` (the symbols): the correct pairing is `|`-`iBitwiseOr`, `<<`-`iShiftLeft`, `>>`-`iShiftRight`, `=`-`iEqual`, `<>`-`iNotEqual`, `<`-`iLess`, `>`-`iGreater`, `<=`-`iInclusiveLess`, `>=`-`iInclusiveGreater`, `?=`-`iCompare`.

# Why it is wrong, which is also how to avoid doing it again

The shift starts at a blank row, `|  |  |`, on line 738. A table cell in Markdown ends at a `|`, so the row for the bitwise-or symbol - whose symbol *is* `|` - needed that symbol escaped and did not get it. The unescaped character ended the row early, the row collapsed to two empty cells, and because the conversion wrote the symbol and the name in the surviving cells in the other order from then on, each following row kept the previous row's name beside its own symbol. One unescaped character, every row after it wrong.

This looks like the only table in `docs/` it happened to: a search for the blank-row marker over the whole folder finds this one line and no other (measured the same day).

# Three smaller things in the same few lines, which a fix should take with it

- `<=` is written as the single character `⇐` ("leftwards double arrow") twice - in the table and in the sentence listing the comparison symbols. It is not the operator D4 reads; `<=` is.
- The `in` row's cell still holds a fragment of the old help-file link syntax the page was converted from: `[link:O-System.iIn.html\[iIn](...)\]`.
- The sentence that follows the table begins *Comparison OperatorsResolutionFor the comparison operators ...* - three headings of the original document run together with the paragraph that followed them. Whether those headings should come back as headings or be dropped is the one judgement call here.

# What a reader should be able to do afterwards

Look up any D4 operator symbol in that table and get the name of the operator to declare for it, matching what the engine resolves. Nothing else about the page needs to change: the surrounding prose about how the compiler fills in the rest of the comparison operators from an `iEqual`, an `iLess` or an `iCompare` is correct as written.
