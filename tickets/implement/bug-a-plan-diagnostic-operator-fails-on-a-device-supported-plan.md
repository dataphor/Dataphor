description: Two operators that report how the server planned a query stop with an internal error naming nothing whenever the query was one a storage device answered for itself - which is the ordinary case for a plain query against a stored table - so a test script cannot ask about such a query at all. They fail the same unhelpful way when asked about an expression that does not compile, or one that has no restriction or join in it.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/SystemNodes.cs, src/engine/DAE/Server/ServerException.cs, src/engine/DAE/Server/ServerException.resx, tests/libraries/TestFramework.Coverage.Scripts/Documents/NodeOptimization.d4, tests/DAE.Server.Tests/DeviceColumnTypeMappingTests.cs, docs/migration-notes/d4-language.md, docs/modernization-plan/known-defects.md
difficulty: medium
repro: verified
----
## What happens

`System.Diagnostics.GetRestrictionAlgorithm(expression)` answers the name of the algorithm the engine chose for a restriction - `SeekTable`, `ScanTable` or `FilterTable` - and `System.Diagnostics.GetJoinAlgorithm(expression)` does the same for a join. Both are declared in `src/engine/DAE/Schema/SystemCatalog.d4:815-816` and implemented by `SystemGetRestrictionAlgorithmNode` and `SystemGetJoinAlgorithmNode`, three lines apart in `src/engine/DAE/Runtime.Instructions/SystemNodes.cs:1158-1198`. Each one compiles its argument, walks down to the node of the kind it reports on, and reads `.Name` off the algorithm field - with no check that the compile succeeded, that there is a node of that kind, or that the field holds anything.

So there are three ways to ask these operators a question they cannot answer, and all three come back as a .NET failure that names a C# class or nothing at all rather than the question. **Measured 2026-12-14 at `2b2a2378`** through `dataphor d4 eval --in-process` with no database server, over a copy of `artifacts/layout/debug/Libraries` and a fresh instance directory - every line below is a transcript, not an inference:

**One - the expression was answered by a storage device.** This is the reported defect and the one that matters: a stored table's plain restriction is the ordinary case.

```
Diagnostics.GetRestrictionAlgorithm('TableVars where Name = ''System.TableVars''')
  A nil was encountered where a value was expected.
    caused by: Object reference not set to an instance of an object.
```

The same shape on a SQL device, which is where an application's tables actually live, fails identically for **both** operators. Over a SQL Server device whose connection class is the recording one from `TestFramework.SQLRecorder` (no server involved - the recipe is in `tests/DAE.Server.Tests/DeviceColumnTypeMappingTests.cs:518`), with two tables `RT1 { A, B, key { A } }` and `RT2 { A, C, key { A } }` created in it:

```
Diagnostics.GetRestrictionAlgorithm('RT1 where A = 1')   -> A nil was encountered where a value was expected.
Diagnostics.GetJoinAlgorithm('RT1 join RT2')             -> A nil was encountered where a value was expected.
```

Taking the device out of the picture, both answer normally: `GetRestrictionAlgorithm('(TableVars add { 1 X }) where Name = ''System.TableVars''')` is `SeekTable` and `GetJoinAlgorithm('(TableVars add { 1 X }) join (TableDee add { 1 X })')` is `RightUniqueSearchedJoinTable`.

**Two - the expression did not compile.** The compiler's own message is thrown away and the caller is handed a cast error over an internal node class:

```
Diagnostics.GetRestrictionAlgorithm('NoSuchTable where A = 1')
  Unable to cast object of type '...Instructions.NoOpNode' to type '...Instructions.RestrictNode'.
```

`ShowPlan` on the same argument says `Unable to execute the plan because it was not successfully compiled.` followed by `Unknown identifier "NoSuchTable".`, which is the message the reader needs.

**Three - the expression has no restriction (or no join) in it at all.** Same kind of failure, different internal class:

```
Diagnostics.GetRestrictionAlgorithm('TableDee')
  Unable to cast object of type '...Instructions.BaseTableVarNode' to type '...Instructions.RestrictNode'.
Diagnostics.GetJoinAlgorithm('TableDee')
  Unable to cast object of type '...Instructions.BaseTableVarNode' to type '...Instructions.JoinNode'.
```

All three are the same shape - the operator reads what the compiler handed back without checking what it got - and all three resolve in the same two `InternalExecute` methods, which is why they are one ticket with three arms rather than three tickets.

## Why

`RestrictNode.RestrictionAlgorithm` and `JoinNode.JoinAlgorithm` are set while the node determines its access path, and only on the branch taken when the device did **not** claim the node. `RestrictNode.DetermineAccessPath` (`src/engine/DAE/Runtime.Instructions/RestrictNode.cs:828`) and `JoinNode.DetermineAccessPath` (`src/engine/DAE/Runtime.Instructions/JoinNodes.cs:2037`) both read `if (!DeviceSupported) Determine<X>Algorithm(plan);`, so a node the device answers never gets an algorithm and the field stays null. That is correct: there is no engine-side algorithm to name, because the engine did not plan the access - the device did. The defect is entirely on the reading side.

Which devices claim what, measured the same way by reading the `DeviceSupported` and `Device` attributes `ShowPlan` writes on each node: the **catalog** device (`System.Catalog`) claims restrictions but not joins; the **in-memory** device (`System.Temp`) claims neither, so a restriction or join over a memory table still has an engine algorithm; a **SQL** device claims both. So arm one is reachable with no device configuration at all for the restriction operator, and needs a SQL device for the join operator.

For arms two and three the mechanism is `PlanNode.ExtractNode<T>` (`src/engine/DAE/Runtime.Instructions/PlanNode.cs:850`): it walks down while the node is not a `T` and has exactly one child, then casts. Where the plan holds no `T` the cast throws `InvalidCastException`, and `Compiler.Compile` answers a `NoOpNode` for an expression that failed to compile - recording the reason in `plan.Messages`, which these two operators never read.

**The two siblings in the same file already do all three checks.** `SystemShowPlanNode` (`SystemNodes.cs:1126`) and `SystemIsSupportedNode` (`SystemNodes.cs:990`) both throw `ServerException.Codes.UncompiledPlan` when `plan.Messages.HasErrors`, and `SystemIsSupportedNode` additionally unwraps `FrameNode`, `ExpressionStatementNode` and `CursorNode` by name and reads `node.DeviceSupported` and `node.Device` - which is exactly the question arm one has to answer. These two operators are the odd ones out of the diagnostics set, not a new problem to solve: the fix is to make them do what their neighbours do.

## What it should answer

The requirement is that each of the three questions gets an answer or an error a reader can act on, instead of a .NET failure naming an internal class. The calls are judgment, so they are written down here with the reasoning; a reviewer can disagree on the wording but the shape is settled.

**Arm one - answer the reserved name `DeviceSupported`.** The operator stays total, and a coverage script can assert it with the harness operator that already exists: `CheckRestrictionAlgorithm(<expr>, 'DeviceSupported')` in `tests/libraries/TestFramework.Coverage.Base/Documents/DiagnosticsLogic.d4:39` compares the answer to a string and raises on a mismatch, so no new operator and no new harness is needed. It is also the vocabulary the plan already uses: `PlanNode.WritePlanAttributes` writes `DeviceSupported="True"` and `Device="<name>"` on every node. No class in the engine is named `DeviceSupported`, so it cannot collide with a real algorithm name.

Naming **which** device took it was the other candidate and is rejected as the *return value*: a device name is deployment-dependent (`System.Catalog` for the catalog, whatever the application called its SQL device otherwise), so a script asserting one could not be written portably, and it would put two vocabularies in one column. The device is already discoverable, on the same node, through `ShowPlan`, which prints it - and `Diagnostics.IsSupported(<device>, <statement>)` already answers "did *this* device take it". Say so in the operator's remarks comment so the next reader does not re-open the question.

**Arm two - throw what `ShowPlan` throws.** `ServerException.Codes.UncompiledPlan` with `plan.Messages.ToString(CompilerErrorLevel.NonFatal)`, copied from `SystemNodes.cs:1142`. No new error code, and the caller gets the compiler's own message.

**Arm three - a new named error.** There is no existing code for "the expression contains no node of the kind this operator reports on". Add one to `ServerException` (the next free code is **106215**; `RecompiledPlanResultChanged = 106214` is the current last, and that one was added during this port, so the convention is live), parameterized so one code serves both operators - something of the form *The expression "{0}" contains no {1}, so there is no {1} algorithm to report.* with `{1}` as `restriction` or `join`. Keep the expression text in the message: the operator is handed a string and the reader's first question is which string. Remember the three places a code lives: the enum member, the `/// <summary>Error code 106215: "..."</summary>` comment above it, and the matching `<data name="106215">` entry in `ServerException.resx`.

## Compatibility

Arm one changes what the operator **answers** for input that used to fail, and arms two and three change which error it raises. These are diagnostic operators that only a coverage script or someone inspecting a plan calls, and the old behaviour was an internal failure rather than a documented answer, so nothing can reasonably have depended on it - but it is still a change an application could notice, so it owes a migration-notes entry. Not changed by any of this: the two operator signatures, their D4 class names (`System.SystemGetRestrictionAlgorithmNode`, `System.SystemGetJoinAlgorithmNode`), what they answer for every expression that answered before, and the `DeviceSupported` flag or the algorithm fields themselves.

## Tests

The project's rule is that a bug fix owes its reproduction at the lowest layer that shows the behaviour. There are two code copies and three arms, and the D4 layer reaches everything except one combination.

`tests/libraries/TestFramework.Coverage.Scripts/Documents/NodeOptimization.d4` is the home for the D4 half: it already calls `CheckRestrictionAlgorithm` (lines 77 and 80) and its manifest entry is `{"script": "NodeOptimization", "status": "pass"}` in `tests/DAE.Server.Tests/coverage-manifest.json`. It reaches arm one for the restriction operator over the catalog device, and arms two and three for **both** operators, because neither of those needs a device. What it cannot reach is arm one for the **join** operator: no device available to a coverage script claims a join - the catalog device does not and the in-memory device does not (both measured above) - so that one case needs the recording SQL device, which only a C# fixture sets up. One small NUnit case over `InProcessTestFixture`, following `DeviceColumnTypeMappingTests` (its `CreateDeviceStatement` at line 518 is the device definition to copy, and `TestFramework.SQLRecorder` plus `MSSQLDevice` are the libraries to register), covers it; put the device-backed restriction case beside it in the same fixture, since the device is already there and it is the shape an application actually has.

Remember that a coverage script runs from `artifacts/layout/`, not from `tests/libraries/`, so `dotnet build Dataphor.slnx` has to run before `dotnet test` or the previous copy of the `.d4` is what executes.

## TODO

### Phase 1 - the fix

- Read `SystemIsSupportedNode` (`SystemNodes.cs:990`) and `SystemShowPlanNode` (`SystemNodes.cs:1126`) first; both already do what the two nodes below are missing, and following them keeps the file consistent.
- Add error code 106215 to `src/engine/DAE/Server/ServerException.cs` - enum member, `/// <summary>` comment, and the matching `<data name="106215">` entry in `ServerException.resx` - for an expression that contains no restriction or join, parameterized on the expression text and the kind.
- In `SystemGetRestrictionAlgorithmNode.InternalExecute` and `SystemGetJoinAlgorithmNode.InternalExecute` (`SystemNodes.cs:1158-1198`): throw `ServerException.Codes.UncompiledPlan` when `plan.Messages.HasErrors`; raise 106215 where the plan holds no `RestrictNode` / `JoinNode` (which means not using the bare `ExtractNode<T>` cast, or testing the result before reading it); and answer the literal `DeviceSupported` where the node's algorithm field is null, which is exactly the device-answered case.
- Update each node's `/// <remarks>` line to say what it answers for a device-supported expression and to point at `ShowPlan` and `Diagnostics.IsSupported` for the device's name.

### Phase 2 - reproduction

- Add to `NodeOptimization.d4`: the device-answered restriction (`CheckRestrictionAlgorithm('TableVars where Name = ''System.TableVars''', 'DeviceSupported')`), and, for both operators, an argument that does not compile and an argument with no restriction / no join - each of the last four asserted by catching the error and checking the code, not the message text.
- Add one NUnit fixture over `InProcessTestFixture` with a recording SQL device holding two small tables, asserting `DeviceSupported` from `GetJoinAlgorithm` over a join of them and from `GetRestrictionAlgorithm` over a restriction of one of them.
- Build (`dotnet build Dataphor.slnx`), then run the targeted set only: the new fixture by name and `--filter Name=NodeOptimization`, plus `Name=Cursors` (the other coverage script that calls these operators) and `Name=Orders` and `Name=ScanTable` (the restriction-algorithm neighbours). Name the filters used in the handoff.

### Phase 3 - records, in the same commit as the code

- Add the entry to `docs/migration-notes/d4-language.md` covering all three arms, with `Look for` naming `GetRestrictionAlgorithm`, `GetJoinAlgorithm`, `CheckRestrictionAlgorithm`, `CheckJoinAlgorithm`, `DeviceSupported` and `106215`. That page was 3,684 words of its 4,000-word cap on 2026-12-14, so run `python tools/docs-size-check/check_size.py` afterwards and keep the entry tight; a split is a separate ticket, not something to do here.
- Run `python tools/docs-migration-notes/check_notes.py`.
- Add the row to `docs/modernization-plan/known-defects.md` as **K62** (K61 is the current last), status `fixed`, fix in `WS2 bug-a-plan-diagnostic-operator-fails-on-a-device-supported-plan`.
