description: An operator that walked one of its own read-only parameters with a loop made the server keep a picture or document value for the rest of the session, whenever the caller passed a value it had just computed. The call now stops re-reading that parameter's slot on the way out, since nothing in the body can have changed it.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs, tests/DAE.Server.Tests/AssignmentValueOwnershipOperandTest.cs, docs/architecture/operand-ownership.md, docs/migration-notes/extensions-engine/value-ownership.md, tools/docs-migration-notes/pages.tsv
repro: verified
----
## What changed

One guard, in the hand-back loop of `CallNode.InternalExecute` (`src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs:1434`), before the slot is read:

```csharp
if (Operator.Operands[index].Modifier == Modifier.Const)
	continue;
```

A call used to hand every operand slot's *current* value back to `InstructionNodeBase.CleanupOperand`, so that an assignment in the body is not released twice. A `const` operand's slot cannot be assigned to, so that re-read can only lose information: the slot's final value is either the value pushed or - where a `foreach` lent the slot and nulled it on the way out - nil. The cleanup was then handed nil, released nothing, and the computed value the call owned was left with no owner: one managed stream for the life of the session per call over a `Binary` or a `Graphic`.

The invariant the guard rests on is a compile-time fact in two places, both verified against the tree while implementing: `AssignmentNode.DetermineDataType` raises `ConstantObjectCannotBeAssigned` for a constant symbol (`ImperativeNodes.cs:1644`), and the `var` branch of `InstructionNodeBase.DetermineDataType` raises `ConstantObjectCannotBePassedByReference` (`InstructionNode.cs:169`), so a const parameter cannot reach a nested call's `var` operand either. `StackReferenceNode.ReferencesBorrowedSlot` is set at exactly one site (`InstructionNode.cs:178`, the `var` branch) and nowhere else in `src/`, which is why testing the modifier *before* the borrowed-copy branch is equivalent to testing it inside that branch's `else`: a const operand is never in `borrowedCopies`.

The comment above the branch was rewritten rather than extended - it opened "Every operand, not just the var ones", which the change makes untrue - and a `NOTE:` was added at the site for the half of the class that stays open: the hand-back exists for `in` and `var`, whose slots a body *can* write, and those two balance only because every construct that lends such a slot releases what it displaces first (`ForEachNode.ReleaseTargetBeforeLending` and its two siblings, set by `Compiler.LendForEachTarget`).

Docs: the `const` and `in` bullets of `docs/architecture/operand-ownership.md` were rewritten to state the hand-back once and name `const` as the exception; one entry was added at the end of `docs/migration-notes/extensions-engine/value-ownership.md` with its `pages.tsv` line. No entry on `docs/migration-notes/d4-values.md` - the loop variable is nil after the loop either way, the call returns what it always did, and the value now released was unreachable.

## Validation to re-run

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests/DAE.Server.Tests.csproj --no-build --filter "FullyQualifiedName~AssignmentValueOwnership|FullyQualifiedName~OperandOwnershipShapeTest"
python tools/docs-size-check/check_size.py
python tools/docs-migration-notes/check_notes.py
```

What the implement stage ran, and got:

- Build: 0 errors.
- `FullyQualifiedName~AssignmentValueOwnership|FullyQualifiedName~OperandOwnershipShapeTest` - **38 passed**, 0 failed (37 before the new case, which the ticket predicted). Run once before the fix as well: exactly the three defect shapes failed, one stream each, and the two balancing shapes passed.
- Widened by the project's implement rule to the coverage scripts for the area the diff touches, since every call with a `const` operand goes through this site: the same filter plus `Name=StreamValues|Name=Operators|Name=LanguageConstructs|Name=StreamAllocation|Name=ScalarAllocation|Name=RowAllocation` - **44 passed, 1 skipped**. The skip is `StreamAllocation`, a recorded `known-failure` under `test-pre-3-1-scripts-policy`, which matched its recorded error. No pre-existing failure was met, so `tickets/.pre-existing-error.md` was not written.
- `check_size.py`: 0 over the limit. `check_notes.py`: 255 entries on 19 pages, 0 errors. `python -m unittest discover -s tools/docs-migration-notes`: 9 tests, OK.

## The one test added

`AForEachOverAConstOperandReleasesTheValueComputedForIt` in `tests/DAE.Server.Tests/AssignmentValueOwnershipOperandTest.cs`, beside `AForEachOverAnOperandLeavesTheCallersValueAlone` (which is the same loop with a *lent* argument), in that case's `Assert.Multiple` / `AssertShapeLeavesNoStreams` style. Five shapes, each asserting what the loop saw as well as the stream count, so that a later change which balanced the count by not running the loop would still fail:

| shape | what it verifies |
|---|---|
| an `in` operand, computed argument | the hand-back that remains is untouched. This is the modifier whose slot a body can write, so its hand-back is load-bearing; the shape is what catches a fix that over-reached. Balanced before and after |
| a `const` operand walked by a list `foreach`, computed argument | the defect, in `ForEachNode`'s list branch. Leaked 1 before, 0 after |
| a `const` operand walked by the `foreach` **expression** form, computed argument | the defect in `ListForEachNode`, which is the shape the original report did not reach. Leaked 1 before, 0 after |
| a `const` **row** operand walked by a **cursor** `foreach`, computed `row` argument | the defect in `ForEachNode`'s cursor branch, and the only shape over a row rather than a scalar. Leaked 1 before, 0 after |
| the same cursor shape, the row read out of a variable | the loan. The caller still owns that value, the assertion reads `LR.B.Value` back after the call, and the shape is what catches a fix that started releasing a caller's value. Balanced before and after |

There is deliberately no `var` shape with a computed argument: a `var` argument must be a variable (`ConstantObjectCannotBePassedByReference`), so the shape does not exist. The fix-stage ticket's "the same three with a computed argument" was wrong on that point and the implement ticket had already corrected it.

The fixture's class summary gained a paragraph for the case (that summary indexes every case by name, and its own `NOTE:` warns that ordinals in it go stale), and the line-count `NOTE:` was re-measured: 1,352 lines and 22 cases now, against the roughly 1,500 at which it says to split. No ordinal or group count in the summary was invalidated - the case lands between two individually named cases.

## Known gaps, honestly

- **`docs/architecture/operand-ownership.md` is now at exactly 1,500 words against the 1,500-word cap** (`python tools/docs-size-check/check_size.py --limit 1495` reports it; it was 1,491 before). The rule fitted only after trimming the two bullets harder than first drafted, and **the next entry on that page will not fit.** The ticket anticipated this and said to report it rather than raise the cap: the page has outgrown it and wants splitting along the seam already visible in it - the modifier rule, how a node says it is lending, and the nodes that owe the rule by hand. That split is its own ticket and was not filed here, because filing it is a call about when to spend a page split rather than a defect.
- **`TableForEachNode` is covered by construction, not by measurement.** It lends a loop variable's slot the same way, but nothing compiles to it today (`Compiler.CompileForEachExpression` carries the `TODO` saying so), so no shape reaches it. The guard is on the operand's modifier rather than on any loop, so it covers that node whenever something does compile to it - but no test exercises it, and none can.
- **The `in`/`var` half of the class stays open as a tripwire**, parked as a `NOTE:` at the fix site rather than as a ticket, because it is conditional: those two modifiers' hand-back balances only while every construct that lends such a slot releases what it displaces first. A future construct that lent an `in` or `var` operand's slot *without* that release would orphan the displaced value the same way `const` did. The new case's `in` shape is what would catch it.
- **A defect met along the way was filed rather than fixed**: `tickets/backlog/bug-passing-one-variable-to-two-by-reference-operands-leaks-a-value.md`. Passing one variable to two by-reference operands of a single call leaks one value per call - measured at 1 stream for `F(var LB, var LB)` and for `F(var LB, LB)`, assigning or only reading, with the all-`const` shape balancing. It is **not** caused by this change and is not changed by it: the `const` cleanup consults the argument node rather than the value, so skipping the hand-back cannot alter that shape's outcome either way. It is also not a local fix - it lands on the repeat-operand copy in the push loop and on the `var` write-back's plain `Poke`, both deliberate designs - so it became its own ticket, filed at the representation level with both measured arms as evidence.
- The reasoning that **a lending `foreach` is the only thing that can change a const operand's slot** was re-verified against `src/` while implementing (the two compile-time refusals and the single `ReferencesBorrowedSlot` write site, all cited above), but it remains an argument from inspection rather than something a type or a check enforces. If a reviewer can see a fourth writer of a slot at a resolved variable location, the guard is wrong and the measurement that found none is the thing to distrust.

## Measurements worth re-checking

All from `dataphor d4 run --in-process` over a *copy* of `artifacts/layout/debug/Libraries`, with `DATAPHOR_INSTANCE_DIRECTORY` pointed at a scratch folder so the machine's instance list is untouched, and from the fixture's own `Diagnostics.StreamCount()` assertions. The ticket's seven-shape table reproduced: the three `const` shapes left 1 stream each before the fix and 0 after, and the four balancing shapes left 0 throughout. Nothing was written into the repository tree; the scratch copies were deleted.
