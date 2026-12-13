description: A few documentation pages quote code straight out of the product's own source files, and nothing compares the two, so a value in the published copy can drift away from the real one and stay wrong for years.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/developers-guide/d4-programming-topics.md, src/engine/DAE/Schema/DataTypes.d4, docs/reference/libraries/SQLDevice.md, tools/docs-d4-check/check_d4.py
difficulty: medium
tradeoffs: It is a gate for five code blocks on one page, and the drift it would catch has all been corrected already - so a maintainer could reasonably say the five blocks should stop being verbatim copies at all (a link to the source file instead) and close the gap with a deletion rather than a checker.
----
# Nothing compares a documentation block with the source file it was copied from

A handful of code blocks under `docs/` are not examples somebody wrote - they are **verbatim copies of the product's own source**. `docs/developers-guide/d4-programming-topics.md` quotes the `create type` statements of `System.String`, `TimeSpan`, `DateTime`, `Date` and `Time` out of `src/engine/DAE/Schema/DataTypes.d4`, so that a reader learning how a scalar type is put together can see a real one.

Nothing checks that the copy still says what the original says. A copy can drift in a way that no other check can see, because every name in it is spelled correctly and the block parses - so neither the class-name gate (`debt-doc-d4-examples-are-unchecked`) nor a parser would report it.

## What the drift was

Found on 2026-12-09 while reviewing `bug-guide-examples-contradict-the-engine`, by normalizing both sides (tabs expanded, runs of whitespace collapsed, blank and comment lines dropped) and diffing them:

- The `Date` block published `Frontend.Width = "10"` and `Frontend.DateTimeBox.MaxWidth = "10"` where the engine has had `11` for both since the 2008 open-source import.
- The `Date` and `Time` blocks had dropped the `dynamic` qualifier from two and three of their `Frontend.*` tags respectively, which is a real distinction and not formatting.

**All of it is fixed.** So this is a gate to *keep* the pages right rather than a sweep to make them right, which is the cheaper and more durable half of the job - and also the reason it can wait.

## Why it is not the twenty-line job it was first estimated as

That review's note put the check at "about twenty lines - a list of (page, fence index, source file, line range) pairs and one normalized compare". Re-measured on 2026-12-13, it is more than that, in two ways that are worth knowing before anyone starts:

- **A fence is not a statement.** The page has eight ```` ```d4 ```` blocks. The five quoted statements live in two of them: the block at line 9 holds `create type System.String` alone, and the block at line 138 holds all four of `TimeSpan`, `DateTime`, `Date` and `Time` in 185 lines. A comparison therefore has to split a block into statements and match each against the statement of that name in the source file - not compare a fence with a line range, which would also rot the moment anything in `DataTypes.d4` moves.
- **Some differences are deliberate and have to be declared.** The `System.String` block differs from the engine's text in three ways the review weighed and kept: it writes the type name qualified (`create type System.String` against `create type String`), it puts the closing brace and the conveyor clause on one line, and it leaves the statement's `static tags` off. Those are presentation choices consistent with how the page treats its other blocks, so the check needs a declared allowance for them, with the reason, rather than a maintainer loosening the normalizer until it passes.

Matching by statement name rather than by line range is what makes the check survive ordinary edits to the engine source, and it is the design decision this ticket turns on.

## Also wrong on the same subject

Two fences are labelled `d4` and hold something that is not D4: `docs/reference/libraries/SQLDevice.md` lines 405-410 hold the SQL the device emits, and lines 412-416 hold a result table. They should be `sql` and `text`. They are harmless to the class-name gate, which finds no class string in them, and they are the visible tip of the 57 blocks that do not parse - the count and the breakdown are in `tools/docs-d4-check/README.md` once `debt-doc-d4-examples-are-unchecked` lands. Fixing the two is a two-line edit that belongs with this ticket rather than on its own.

## What correct looks like

A block that is a copy of product source is compared with that source on every documentation build, and a difference that is not on the declared list of presentation differences fails with the page, the statement and the first differing line. The natural home is the tool `debt-doc-d4-examples-are-unchecked` creates, as a second check beside the class-name one, because both read the same fences out of the same pages.

The alternative worth weighing first, and cheaply: **stop copying.** Five blocks could become a sentence naming `src/engine/DAE/Schema/DataTypes.d4` and the statement to read, which closes the gap with a deletion and no gate at all. Against that, the page's whole point is to show the reader a real scalar type while explaining it, and a reader of the installed documentation has no source tree to open. Whoever picks this up should decide that question before writing any code.

## Related

- `debt-doc-d4-examples-are-unchecked` builds the tool this would live in, and its README is where the decision not to run a parse gate is recorded.
- `debt-device-settings-tables-are-unchecked` is the same shape for a different artifact - a hand-written reference table against the properties a device class has - and touches `docs/reference/libraries/SQLDevice.md` too, though a different part of it.
- `debt-no-check-that-a-shipped-forms-scripts-still-compile` is the same shape again, for C# snippets inside shipped form documents.
