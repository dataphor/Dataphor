description: The single oversized test file that records how the engine decides who owns a value is now three files, one per rule it covers, with the parts they share in a common base. No test changed; the same thirty-five tests run and pass. The review corrected three case descriptions that had gone stale before the split and moved one helper to the only file that uses it.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/DAE.Server.Tests/AssignmentValueOwnershipTestBase.cs, tests/DAE.Server.Tests/AssignmentValueOwnershipSlotTest.cs, tests/DAE.Server.Tests/AssignmentValueOwnershipOperandTest.cs, tests/DAE.Server.Tests/AssignmentValueOwnershipScopeTest.cs, tests/DAE.Server.Tests/CompiledScalarExpressionTest.cs
----
## What landed

`tests/DAE.Server.Tests/AssignmentValueOwnershipTest.cs` (1,857 lines, 35 cases) is gone, replaced by four files along the partition its own head `NOTE:` already named - a slot, a call's operands, a scope:

| File | Lines | Cases |
| --- | --- | --- |
| `AssignmentValueOwnershipTestBase.cs` | 87 | none - abstract, no `[TestFixture]` |
| `AssignmentValueOwnershipSlotTest.cs` | 408 | 7 |
| `AssignmentValueOwnershipOperandTest.cs` | 1,241 | 21 |
| `AssignmentValueOwnershipScopeTest.cs` | 216 | 7 |

- **Implement stage** (`ticket(implement): split-the-assignment-ownership-fixture`) - moved every member by script, rewrote the one sixty-line class summary as four summaries that each state their own rule, and left a `NOTE:` on the operand file naming the next partition if it grows past roughly 1,500 lines. `CompiledScalarExpressionTest.cs:45` had its list of the suite's ownership guards repointed at the three new names. The sibling implement ticket `bug-a-cursor-loop-variable-stays-stale-once-written` had its `files:` header repointed at the slot fixture.
- **Review stage** - verified the move member by member rather than taking the handoff's word for it, then fixed four things it had missed: three stale case descriptions it transplanted verbatim, a single-user helper left in the shared base, a second board ticket still naming the deleted file, and one ambiguous ordinal introduced by the split. Details below.

The three fixtures each start their own server, where there was one before. That costs nothing measurable: the handoff measured 14.0 s before and 12.3 s after, best of several runs on the same machine, because `InProcessTestFixture` starts its server with no libraries to copy. The figure that did move is the duration `dotnet test` prints (0.7 s to 6 s) with no change in real time; the mechanism was not chased down, so the wall clock is the number to read.

Nothing about the D4 language, an operator signature, a registered class name, a file format, an error code or a contract shape changed - the whole change is inside one test assembly, so there is no migration note and no architecture text to add.

## Review findings

The implement diff was read before the handoff summary. The mechanical half of the claim was then checked by script rather than by eye: a member-level comparison of all four new files against `789c171b:tests/DAE.Server.Tests/AssignmentValueOwnershipTest.cs` reports 42 members on each side, the same 42 names, and no difference in any test body, assertion or script. The only differences are the base's seven members going `private` to `protected`. So the handoff's "mechanically guaranteed" claim holds independently, and the review's attention went where the handoff asked for it - the new prose - plus the places a file deletion leaves stale.

### Found and fixed in this pass

**Three case descriptions in the operand summary were stale, and one ordinal pointed at the wrong test.** The summary said "the two IfNil cases" where there are three, and "the three row-equality cases" where there are four; and because the extra row-equality case sits third in file order, the clause "the third is the equality the compiler generates for a compound scalar type" pointed at `RowEqualityWithAnImplicitConversionLeavesTheCallersRowsAlone` rather than at `CompoundScalarEqualityReleasesTheValuesItCompares`. The root is not the split: `bug-row-equality-change-breaks-implicitconversions` inserted one case into each group and never renumbered the summary, and the split transplanted the stale text. Both counts are corrected, both implicit-conversion cases now have a sentence of their own, and that ticket is cited where it belongs - a tenth slug beside the nine the handoff preserved. Verified against the two cases' own doc comments, which already described themselves correctly.

**The convention that let that go stale is now stated once, at the base.** All three summaries enumerate their cases, partly by ordinal, so inserting a case silently invalidates every count after it - and three copies of a warning is not the place to say so. A `NOTE:` on `AssignmentValueOwnershipTestBase` says it once, for all three fixtures, and cites the instance above as the evidence. Preferred over a ticket: there is nothing to build, only a thing the next case-adder has to know at the moment they add it.

**`AssertForEachSeesBothRows` was in the shared base with both of its call sites in one fixture.** The tell was in the diff: it is the one member whose doc comment the implementer had to rewrite, from "runs one of the loop forms above" to "runs one of the loop forms of the slot fixture's foreach cases", because in the base there is nothing above it. It is now back in the slot fixture, at the end of the class where the original kept its helpers, `private` again and with its original one-line doc restored byte-for-byte; the base is 87 lines and every member left in it has at least two fixtures using it, which is what its own summary claims. Re-ran the member comparison afterwards: the helper is byte-identical to the original.

**A second board ticket still named the deleted file.** The deleted `NOTE:` named two tickets with cases in flight against the fixture; the implement stage repointed one of them. `tickets/fix/bug-a-loop-over-a-read-only-parameter-orphans-a-computed-argument.md` named `AssignmentValueOwnershipTest.cs` in its `files:` header and again in its body, beside the case it cites - `AForEachOverAnOperandLeavesTheCallersValueAlone`, which is in the operand fixture. Both are repointed there. Nothing else in that ticket was touched.

**One ordinal the split made ambiguous.** The scope summary enumerates six exit cases and ends "and - the last two - the one variable such a release can miss"; the fixture's actual last two cases are the aggregate case and the cursor case. Now "the last two of those six", which is what the undivided summary said before the rewrite dropped the qualifier.

### Checked and left alone, with the reason

**No `// Not [Parallelizable]:` comment on the three fixtures**, which the handoff flagged as its own judgement call. Agreed, and for a sharper reason than the handoff gave: none of the four sibling ownership fixtures carries one either (`ContainerValueOwnershipTest`, `BufferedOperatorColumnOwnershipTest`, `OperandOwnershipShapeTest`, `StreamBackedRepresentationWriteTest`), nor does `InProcessTestFixture` itself. The fixtures in this assembly that carry the comment are the ones that start servers some other way or touch process-wide statics; `InProcessTestFixture` derivatives leave it off. And NUnit runs fixtures sequentially unless one opts in, so nothing about the hazard changed by going from one fixture to three.

**`AssertRaisingScriptLeavesNoStreams` also has exactly one user** - the scope fixture, four call sites - and was left in the base anyway. It is the raising twin of `AssertScriptLeavesNoStreams`, which all three fixtures use and which sits directly above it, and its doc comment opens "The same, for a script that must raise"; the base's `<remarks>` state the rule it exists for ("every case whose script raises also asserts on the error") for all three fixtures. Splitting the pair to satisfy a single-user rule would cost the reader more than it buys. The asymmetry with `AssertForEachSeesBothRows` is deliberate: that one is paired with nothing and had to point outward to describe itself.

**The suite part is unaffected**, read off the partition rather than only re-run: all three class names begin with `A`, so all 35 cases stay in the `[ABD-N]` fixture part, and the abstract base reports no class to NUnit at all - the same thing `AGENTS.md` already notes about `ClientStackTestFixture`. No `AGENTS.md` edit.

**No tracked file is left pointing at the deleted fixture** after the repoint above, except `tickets/complete/*.md` and `tickets/.garden-report.md`, which are records of what was true when they were written and are not rewritten. No document under `docs/` ever named the fixture - `docs/architecture/operand-ownership.md` and `docs/architecture/value-lifetime.md` name the engine sites, not the tests - so no documentation was falsified by the rename.

**Source hygiene**: all four files are UTF-8 with a byte-order mark, CRLF, tab-indented, one trailing newline, matching the original. The operand file's tripwire `NOTE:` is kept and its measured figure updated, 1,237 to 1,241 lines after this pass's edits.

### Nothing filed, and why

No ticket. All four findings were minor and fixed in place, and the one class-level observation behind them - that an enumerated summary goes stale when a case is inserted - is knowledge for the next case-adder rather than work, so it is a `NOTE:` at the base and not a queue entry. No tripwire was added beyond that: the operand file's size tripwire already covers the only conditional concern here, which is that file growing again.

## Tests

**No test added, and none owed.** Neither the implement stage nor this pass changed any behaviour: the implement diff moves tests between files, and the review's edits are comments plus one private helper changing file. The project rule that a ticket changing a subsystem's behaviour owes a characterization test has nothing to attach to. The gate is that the same 35 names run and pass, which they do.

Build then one run, one ring wider than the implement stage's filter, after the review's own fixes:

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~AssignmentValueOwnership|FullyQualifiedName~ContainerValueOwnershipTest|FullyQualifiedName~BufferedOperatorColumnOwnershipTest|FullyQualifiedName~OperandOwnershipShapeTest|FullyQualifiedName~StreamBackedRepresentationWriteTest|FullyQualifiedName~CompiledScalarExpressionTest"
```

68 passed, 0 failed, 1 skipped, 55 s. The ring is the four sibling ownership fixtures - where a regression in the shared `InProcessTestFixture` plumbing would show - plus `CompiledScalarExpressionTest`, whose class summary this change edited. No coverage script and no part command: the diff touches no engine source and no build or test infrastructure, so there is no engine area for a script to cover.

The one skip is `CompiledScalarExpressionTest`'s `Exceptions` script, which `tests/DAE.Server.Tests/coverage-manifest.json` records as a known failure against `test-pre-3-1-scripts-policy` - pre-existing, documented, and outside this diff.

Build is clean, 0 errors, and no warning names any of the four files. The ticket's own narrower filter, re-run to confirm the count:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~AssignmentValueOwnership"
```

35 passed, 0 failed, 8 s. CI runs the whole suite in Debug and Release on the push that lands this.
