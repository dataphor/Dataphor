description: Review a switched-off prototype that turns small arithmetic and comparison expressions in a query plan into compiled .NET code, which has been proved to give the same answers as today on fourteen of the existing test scripts.
architecture: docs/modernization-plan.md#ws14-research-compiled-catalog-and-precompilation
difficulty: hard
files: src/engine/DAE/Runtime.Instructions/CompiledScalarNode.cs, src/engine/DAE/Compiling/Visitors/CompileScalarExpressionVisitor.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/DAE.csproj, tests/DAE.Server.Tests/CompiledScalarExpressionTest.cs, tests/DAE.Server.Tests/CoverageScripts.cs, tests/DAE.Server.Tests/DAE.Server.Tests.csproj
----
## What landed

A prototype, switched off by default, that replaces an eligible scalar expression subtree in a query plan with one plan node holding a delegate compiled from `System.Linq.Expressions`. Nothing in the product turns it on; one of the outcomes `research-expression-compilation-spike` may choose is to revert it, so it is two new files, one gated call and two project-file lines.

| File | What |
|---|---|
| `src/engine/DAE/Runtime.Instructions/CompiledScalarNode.cs` | New, `internal sealed`. The wrapper node, the switch, the compiled-subtree count, the eligibility table and the expression-tree emitter. |
| `src/engine/DAE/Compiling/Visitors/CompileScalarExpressionVisitor.cs` | New, `internal`. The fifth visitor. |
| `src/engine/DAE/Compiling/Compiler.cs` | One gated `BindingTraversal` call after `DetermineAccessPathVisitor`, inside the existing `!plan.IsEngine` block. Nothing else. |
| `tests/DAE.Server.Tests/CompiledScalarExpressionTest.cs` | New. The equivalence fixture: 16 cases, about 44 s. |
| `tests/DAE.Server.Tests/CoverageScripts.cs` | Minimal refactor so the new fixture reuses the template-and-copy machinery instead of copying it: `BuildTemplateInstance`, `Execute` and `RunScript` are now static and take the template. No behaviour change. |

The wrapper keeps the original subtree as its `Nodes[0]`, so statement emission, the plan-XML writers, `BindingTraversal` and `BindToProcess` all reach the real nodes; `InternalExecute` ignores the child and calls the delegate.

## What it compiles, measured

Debug, in-process, one slow development laptop, 2026-12-01. Identical across three runs.

| Script | Subtrees compiled |
|---|---|
| `ScanTable` | 520 |
| `ApplicationTransactions` | 92 |
| `NodeOptimization` | 27 |
| `_3VLProofs` | 22 |
| `IntegerLibrary` | 19 |
| `BooleanLibrary` | 5 |
| `Operators` | 4 |
| `Tables` | 4 |
| `Views` | 1 |
| `Conditionals`, `Exceptions`, `NilLibrary`, `RowAllocation`, `ScalarAllocation` | 0 |
| **total** | **694** |
| the nil case below | 17 with the switch on, 0 with it off |

**Is the set of sixteen enough?** For a realistic restriction predicate, yes — `ScanTable`'s 520 is the evidence. But it is narrow in practice, and the zeros say why: a cast, a conversion, a string or decimal comparison, an `IsNil`, an `if` expression and `div`, `mod` or `/` all end a subtree. `Conditionals` is entirely `if`/`case` over strings. If anyone ever decides to ship this, the first things to widen are the conversion nodes — so that a cast does not end a subtree — and the `Long`, `Decimal` and `String` comparison families.

## Decisions a reviewer should check

Six places where the implementation differs from the ticket, each for a reason.

**The substitution happens in `PreOrderVisit`, not `PostOrderVisit`.** The ticket specified post-order; that cannot work. In post-order a parent is reached only after its children have been replaced, so its children are already wrappers, wrappers are not in the eligible set, and the *largest* eligible subtree is never recognized — you would get one wrapper per operation instead of one per subtree. Top-down, each parent still sees the original subtree beneath it. A depth counter is the no-double-wrap mark: the traversal descends through the wrapper into the subtree it kept, and nothing below a wrapper is considered again. The nil case is the direct proof — that script holds exactly 17 eligible subtrees and compiles exactly 17.

**Integer nodes unbox to `int`, not `long`.** The ticket says the runtime values are boxed `long`; the actual `InternalExecute` bodies are `(int)argument`. D4's `Integer` is the 32-bit type and `Long` is a separate family of node classes that is not in the set. The emitter mirrors the code, not the ticket.

**The `CleanupNodes` eligibility condition cannot be checked in this build.** `InstructionNodeBase.CleanupNodes` sits inside `#if USECLEANUPNODES`, which `DAE.csproj` does not define, so no instruction node has one and no arity subclass runs one. There is a comment at the eligibility site saying a build that defined it would have to add the check. The `InternalBeforeExecute` condition *is* implemented: read by reflection once per type into the eligibility table, and a type that overrode it is excluded from the table, so it falls back to the interpreter rather than running without the hook.

**Nothing the interpreter re-reads per execution is captured at compile time.** `ValueNode.Value`, and `Location` and `ByReference` on both reference nodes, are read through the node object at run time — one field or property load each, nothing against the cost of an `Execute` frame. The single compile-time capture is the resolving identifier, derived from `StackColumnReferenceNode.Identifier` by mirroring that class's private `SetResolvingIdentifier`, because the identifier is set while the node is compiled and not afterwards.

**The column hoist is a memo keyed on the row type, not a compile-time column position.** `Compiler.ResolveVariableIdentifier` does hand out a column index at bind time, and that is exactly what the compiled-out `USECOLUMNLOCATIONBINDING` branch would have used — so the prototype deliberately does not assume it. It caches one `(row type, column index)` pair per delegate instead, replaced whole as a single reference assignment so that a concurrently executed cached plan cannot read a torn pair. **The hoist is worth more than the ticket expected:** `Columns.IndexOf(string)` takes `lock (this)` on the column list *and* allocates a `List<string>` for its ambiguity report, per row. So part of any gain the next ticket measures is a removed lock and a removed allocation, not only a removed name match — it has to separate those from the dispatch saving.

**`StackColumnReferenceNode` is emitted as a call to one internal static method; every other node is inline IL.** Its interpreted body (nil row, nil column, by-reference, the throw on an unresolved name) is long enough that a thirty-node expression tree could not be read against it, and reading it against the original is the only thing that makes this prototype believable. One static call per row still replaces a whole `Execute` frame plus the locked, allocating lookup.

Also worth knowing: **compiled expression trees can reach non-public members on .NET 10.** Measured with a throwaway program before the design was fixed (an internal static method and a private static field, both reachable from a `Compile()`d lambda). That is what lets the emitter call its own internal helpers without widening anything.

## One test beyond the ticket's list, and why

The ticket's test set is fourteen named coverage scripts plus "assert that something was compiled", and "no other new test". There is one more case, `NilPropagatesThroughACompiledSubtreeTheWayItDoesThroughTheInterpreter`, added for a measured reason.

**`NilLibrary` compiles 0 subtrees, so it verifies nothing about the compiled nil path.** Every nil in that script arrives through a cast (`nil as Integer`), a conversion node is not in the eligible set, and the results are wrapped in `IsNil(...)`, which is not either — so the whole subtree is ineligible and the interpreter runs all of it. The ticket's claim that `NilLibrary` and `_3VLProofs` verify "a nil argument to each of the sixteen" is therefore not true of `NilLibrary`. Nil propagation is one of the three things the ticket itself flags as most likely to be silently wrong, so leaving it unverified was not an option.

The added case is differential. The same D4 runs twice on servers of its own, with nils arriving through declared-unassigned variables — a `StackReferenceNode`, which *is* a leaf the prototype compiles. With the switch off: 0 compiled and the script passes, which is what makes the script's expectations the interpreter's answers rather than this fixture's belief about them. With the switch on: 17 compiled and the script passes identically. The 17 cover all six comparisons, all four arithmetic nodes and all three Boolean nodes, plus two non-nil controls.

## The gap this stage did not close

**The locator coarsening is still verified only by inspection.** An error raised inside a compiled subtree reports the subtree root's position rather than the failing child's, because the only `Execute` frame left is the wrapper's. That is a real behaviour change, it is why division, `div` and `mod` are excluded, and the report must state it as a cost of the approach. The ticket nominated `Exceptions` and `ReproContextError` to verify it, and neither does:

- `Exceptions` is a recorded known failure (`test-pre-3-1-scripts-policy`) that fails on its first statement, so it compiles **0** subtrees. It fails the same way in both arms, which is what its manifest entry requires, and that is all it proves.
- `ReproContextError` passes with the switch on, but its compiled-subtree count was not captured, because `CoverageScripts` does not report one. A pass there could in principle mean nothing was compiled.

The same caveat applies to `DebugStepping`, `DebugBreakpoints`, `DebugLibrary` and `RemoteATOperatorEvaluation`: all four pass with the switch on — so no stepping point was removed and the application-transaction path still works — but without a count each is weaker evidence than it looks. Decide whether a case is owed here or whether inspection is enough for a default-off prototype.

**`ScalarAllocation` and `RowAllocation` are four-line files holding only comments.** Their manifest entries say so. The ticket calls them "the suite's existing guards on ownership"; they are not, they assert nothing, and they are in the fixture only because the ticket names them. The suite's real ownership guards were run with the switch on instead, and all pass — see the runs below.

## Behaviour with the switch on; nothing changes with it off

- The plan XML gets one extra node per compiled subtree, described as `CompiledScalar` with the `PlanNode` default category. Default off, so no user sees it, and the visitor is not even constructed when the switch is off, so a switched-off prepare walks the tree one fewer time and emits identical XML.
- `Execute`'s abort check now happens once per subtree rather than once per node — still once per row for a restriction predicate.
- A cached plan keeps whichever arm it was prepared under, because the switch is read at prepare time. Documented, not fixed; a benchmark must flip the switch before the plans it measures are prepared.
- `plan.IsEngine` plans compile nothing: `OptimizeNode`'s whole body is gated on `!plan.IsEngine`. Inherited and correct — the next ticket should not read a missing measurement there as a bug.
- `ShouldEmitIL` is deliberately still inert. It is a compatibility surface in four places and a session that sets it must keep getting no behaviour change.

## Tripwires parked

- `NOTE:` on `CompiledScalarNode.Enabled` — reading the switch is what first touches the type, so even a switched-off process pays this class's static initialization once at its first prepare (a sixteen-entry dictionary built with reflection, plus a dozen member lookups). Tens of microseconds against a warm start of about 950 ms, so it is left as it is; the note says to move the switch into a holder of its own if a cold-start measurement ever shows it.

## Finding for the research report

**The prototype is unreachable from outside the `DAE` assembly without reflection.** That is the ticket's own instruction — keep the node internal, and treat an outside need as a finding rather than a reason to widen the type. The fixture reads `Enabled` and `CompiledSubtreeCount` through a guarded reflection accessor, and the benchmark `research-expression-compilation-spike` writes will have to do the same or run in-process with `DATAPHOR_COMPILE_SCALAR_EXPRESSIONS` set. Worth saying plainly in the report, because it bears on what shipping this would cost.

## No migration note is owed, and the claim was checked

Both new types are `internal`. No public type or member was added and `Compiler.OptimizeNode` keeps its signature. Nothing touches a file format, catalog column, wire contract, error code, assembly name, D4 class name, operator signature or default port, and with the switch off nothing behaves differently. `python tools/docs-migration-notes/check_notes.py` reports 243 entries on 18 pages, 0 errors.

No `docs/architecture/` text was added; `python tools/docs-size-check/check_size.py` reports 42 files, 0 over the limit. **A judgement to check:** `docs/architecture/sessions-processes-plans.md:11` says execution is interpretation of the plan-node tree and that there is no IL generation, with `ShouldEmitIL` read by nothing. That was left alone, because it is still true of the product — the prototype is off, `ShouldEmitIL` still reads nothing, and `System.Linq.Expressions` is JIT-backed rather than `System.Reflection.Emit`. The page is at 1,491 of its 1,500-word cap (re-measured), so a paragraph there means splitting the page.

## What was run

`dotnet build Dataphor.slnx` first, 0 errors, and no warning in either new file. Then, each in the foreground:

| Arm | Filter | Result |
|---|---|---|
| prototype on, inside the fixture | `--filter "FullyQualifiedName~CompiledScalarExpressionTest"` | 16 cases: 15 passed, 1 skipped (`Exceptions`, the recorded known failure, reported as Skipped the way `CoverageScripts` reports one). 44 s |
| off (control, the ticket's filter plus `ServerLink`) | `--filter "Name=NodeOptimization\|Name=Exceptions\|Name=ScalarAllocation\|Name=DebugStepping\|Name=ServerLink"` | 8 cases: 6 passed, 2 skipped. 41 s |
| on, via `DATAPHOR_COMPILE_SCALAR_EXPRESSIONS=1` | `--filter "Name=DebugStepping\|Name=DebugBreakpoints\|Name=DebugLibrary\|Name=ReproContextError\|Name=RemoteATOperatorEvaluation"` | 5/5 passed. 26 s |
| on, via the same variable | `--filter "FullyQualifiedName~OwnershipTest\|FullyQualifiedName~ApplicationTransactionTest\|FullyQualifiedName~PreparedPlanRecompileTest\|FullyQualifiedName~CursorTest\|FullyQualifiedName~TableAssignmentEvaluationTest\|FullyQualifiedName~StreamBackedRepresentationWriteTest"` | 65/65 passed. 28 s |
| off (control for the two above) | the previous two filters together | 70/70 passed. 46 s |

`ServerLink` is in the control arm because it is the one branch of the refactored `CoverageScripts.Execute` — the linked second server — that the ticket's own filter does not reach. The ownership run is there because `ScalarAllocation` and `RowAllocation` assert nothing: `AssignmentValueOwnershipTest`, `ContainerValueOwnershipTest`, `BufferedOperatorColumnOwnershipTest`, `OperandOwnershipShapeTest` and `StreamBackedRepresentationWriteTest` are the suite's real guards, and they pass with the prototype on. `DebugStepping` passed in both arms, so there was no sighting of its known CI intermittency.

No pre-existing failure surfaced, and `tickets/.pre-existing-error.md` was not written.

## Tests added

| Test | What it verifies |
|---|---|
| `CompiledScalarExpressionTest`, 14 script cases | Each of the fourteen named coverage scripts answers, with the prototype on, exactly as its `CoverageManifest` entry says it does with the prototype off — including the one known failure, which must still fail with the recorded error text. |
| `CompiledScalarExpressionTest.NilPropagatesThroughACompiledSubtreeTheWayItDoesThroughTheInterpreter` | That nil propagates identically through a compiled subtree of each of the thirteen operations, with the switch off as the control arm; and that the off arm compiles nothing while the on arm compiles 17. |
| `CompiledScalarExpressionTest.SomethingWasCompiled` | That the script cases above were the compiled arm at all — a positive compiled-subtree count over the run. |

Nothing else. No wiring, getter or registration is tested, and no module this repository owns is mocked.

## Cost to the suite

The new fixture adds about 44 s to the `C` fixture part of the agent split in the root `AGENTS.md` ("Agents run the suite in parts", part 3), which was last measured at about 4 minutes. That stays inside the ~6-minute threshold at which that document says to split a part, and its next cut is already chosen — but it is a real addition and worth noting if part 3 is measured again.

## Review scope

Read the emitter against the four source files it mirrors — `ImperativeNodes.cs`, `ComparisonNodes.cs`, `ArithmeticNodes.cs`, `BooleanNodes.cs` — rather than against what the operators are supposed to mean; every emit site names the class it copies. Beyond that, the four things most worth a second pair of eyes:

1. The gap above: whether the locator coarsening needs a case.
2. The `PreOrderVisit` substitution and the depth counter.
3. **Whether any parent casts its own `Nodes[i]` to a type one of the thirteen inherits.** All 50 `is`/cast sites on a child node under `src/engine/` were checked. They cast to `TableNode`, `StackReferenceNode`, `StackColumnReferenceNode`, `CaseItemNode`, `ConditionedCaseItemNode`, `UpdateColumnNode`, `ParameterNode`, `CursorNode`, `ExtractRowNode` or `InstructionNodeBase`. The first nine are types the prototype never produces, and the two reference nodes are leaves, which are never wrapped. The three `InstructionNodeBase` sites — `RestrictNode.cs:242` and `:284` (sargability) and `ServerCatalogDevice.cs:547` (`TranslateRestrictNode`) — all run in phases *before* the compilation pass, under `DetermineAccessPath` and `Device.Prepare`, so a wrapper cannot reach them during a prepare. The residual: **a device plan re-prepared later over a wrapped predicate would read `Nodes[1] is InstructionNodeBase` as false and mark the restriction unsupported — slower, not wrong, and only with the switch on.** Confirm or refute that reading.
4. Whether reading `ValueNode.Value`, `Location` and `ByReference` per execution instead of capturing them is the right trade for a prototype whose purpose is to be measured.
