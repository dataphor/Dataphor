description: One of the architecture pages has reached the exact word limit the documentation rules set for it, so the next person who adds a sentence to it has to break it into two pages first. Splitting it now means that work does not land on top of whatever change needs the sentence.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/architecture/operand-ownership.md, docs/architecture.md, docs/architecture/value-lifetime.md, docs/migration-notes/extensions-engine/value-ownership.md, tools/docs-size-check/check_size.py
difficulty: easy
tradeoffs: Nothing is broken today and the checker is green, so a maintainer may reasonably leave the split to whichever ticket next needs the words - at the cost of that ticket paying for a page split it did not ask for, in the same commit as an engine change.
----
## The measurement

`docs/architecture/operand-ownership.md` is at **exactly 1,500 words against the 1,500-word cap** that `tools/docs-size-check` applies to every page under `docs/architecture/`. It is the only page of that set with no headroom at all:

```
python tools/docs-size-check/check_size.py              # 43 files checked, 0 over the limit
python tools/docs-size-check/check_size.py --limit 1400 # operand-ownership.md: 1500 words
```

Measured 2026-12-07, at the commit `ticket(implement): bug-a-loop-over-a-read-only-parameter-orphans-a-computed-argument`, which took the page from 1,491 words to 1,500 and only fitted its two rewritten bullets by trimming them harder than first drafted. The next sentence anyone adds fails the check, and the project's rule for that is to split the page rather than raise the cap.

The value-ownership work that writes to this page is live rather than finished: three ownership fixes have landed in a row, and the page has an open tripwire of its own (the hand-back for `in` and `var` operands, which balances only while every construct that lends such a slot releases what it displaces first). So the sentence that does not fit is likely to be wanted soon.

## The seam

The page is already two substantive sections of near-equal size, each with its own subject, plus a short index:

| section | words |
|---|---|
| intro | 55 |
| *An operand's owner depends on its modifier and on its argument* | 634 |
| *How a node says it is lending* | 769 |
| *Where to look* | 42 |

The first is the rule read off the operand's modifier at the call site - what `CallNode` pushes and what `InstructionNodeBase.CleanupOperand` does with each of `in`, `var` and `const`, and the uncalled-operand path. The second is the other question entirely: how a plan node is asked whether it will lend the value it already holds rather than copy it, which nodes can answer yes, and the engine's own nodes that owe that rule by hand because they override the execute entry point and are never reached by the cleanup.

Two pages along that line come out near 690 and 810 words once each carries its own one-paragraph intro and a link to the other, which is room for several entries on either side. Whether the *Where to look* table is duplicated, split or left on the first page is the splitter's call.

## What a split has to keep working

- **Four inbound links** name the page today and each needs to point at the half that answers it: `docs/architecture.md` (the architecture index, whose one-line summary describes the modifier half), `docs/architecture/value-lifetime.md` (twice - the second is about a `const` operand's slot, so the modifier half), and the row-equality entry in `docs/migration-notes/extensions-engine/value-ownership.md` (which cites the page for the lending rule, so the second half).
- **Fourteen code comments cite the page by path** and each has to be re-pointed in the same commit: eleven mentions across eight files in `src/engine/DAE` (`Runtime/Stack.cs` and, under `Runtime.Instructions/`, `CompiledScalarNode.cs`, `ImperativeNodes.cs`, `InstructionNode.cs`, `PlanNode.cs`, `RowComparisonNodes.cs`, `RowNodes.cs`, `SystemNodes.cs`) and three in `tests/DAE.Server.Tests/OperandOwnershipShapeTest.cs`. Most cite the lending half. Grep for the file name, not for prose.
- `docs/architecture.md` must stay the short root index - a new page of that set is listed there, not described there.
- `python tools/docs-size-check/check_size.py` and `python tools/docs-link-check/check_links.py` (gated by `.github/workflows/docs.yml`) must both pass.

No prose needs rewriting to make the split work; the sections are already self-contained. The one editorial decision is the two page names and the sentence on each that says what the other one covers.
