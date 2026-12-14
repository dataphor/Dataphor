description: Two operators that report how the server planned a query used to stop with an internal error naming nothing whenever the query was one a storage device answered for itself - the ordinary case for a plain query against a stored table - and the same way for an expression that does not compile or has no restriction or join in it. All three now get an answer or an error a reader can act on.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/SystemNodes.cs, src/engine/DAE/Runtime.Instructions/PlanNode.cs, src/engine/DAE/Server/ServerException.cs, src/engine/DAE/Server/ServerException.resx, tests/libraries/TestFramework.Coverage.Base/Documents/DiagnosticsLogic.d4, tests/libraries/TestFramework.Coverage.Scripts/Documents/NodeOptimization.d4, tests/DAE.Server.Tests/DeviceSupportedAlgorithmTest.cs, docs/migration-notes/d4-language.md, docs/modernization-plan/known-defects.md, tools/docs-migration-notes/pages.tsv
difficulty: medium
----
## What changed

`System.Diagnostics.GetRestrictionAlgorithm` and `System.Diagnostics.GetJoinAlgorithm` answer the name of the access-path algorithm the engine chose. Each used to compile its argument, walk down to the node of the kind it reports on, and read `.Name` off the algorithm field with no check that the compile succeeded, that there was a node of that kind, or that the field held anything. All three failures came back as a .NET error naming an internal C# class or nothing at all. The three arms resolve in the same two `InternalExecute` methods and are fixed together.

**The shared work moved into one place.** `internal static class AccessPathAlgorithm` in `SystemNodes.cs` (just above the two node classes) compiles the expression, raises for each of the two no-node-to-report-on cases, and turns a possibly-null algorithm into a name. Each operator then reads only the field it owns - `RestrictionAlgorithm` or `JoinAlgorithm` - and the two `InternalExecute` bodies are three lines each. This follows the two siblings in the same file, `SystemShowPlanNode` and `SystemIsSupportedNode`, which already made all three checks.

**Arm one - the device answered it.** Both operators answer the reserved name `DeviceSupported` where the node's algorithm field is null, which is exactly the device-answered case: both `DetermineAccessPath` overrides choose an algorithm only on the branch taken when the device did **not** claim the node. The name is the plan's own vocabulary (`PlanNode.WritePlanAttributes` writes `DeviceSupported="True"`) and no algorithm class in the engine carries it. Naming *which* device is deliberately not the answer - a device name is deployment-dependent, so no script could assert one portably - and the operators' remarks say so and point at `ShowPlan` and `Diagnostics.IsSupported` for that question.

**Arm two - it did not compile.** `ServerException.Codes.UncompiledPlan` (106174) with `plan.Messages.ToString(CompilerErrorLevel.NonFatal)`, which is what `SystemShowPlanNode` raises for the same argument. `Compiler.Compile` answers a `NoOpNode` for an expression that failed to compile and records the reason in the plan's messages, which these two operators never read - the same unread messages K61 records `GetRestrictionAlgorithm` answering `SeekTable` over.

**Arm three - it is not a restriction, or not a join.** New error code **106215**, in all three places a code lives (the enum member, its `/// <summary>` comment, and the `<data name="106215">` entry in `ServerException.resx`), parameterized on the expression text and the kind so one code serves both operators: *The expression "{0}" is not a {1}, so there is no {1} algorithm to report.*

**`PlanNode` gained `TryExtractNode<T>()`**, the null-answering sibling of the existing `ExtractNode<T>()`, which casts. The walk itself now lives in one private `WalkToNode<T>()` that both call, so `ExtractNode`'s behaviour for its five existing callers is unchanged byte for byte.

### A wording call a reviewer may want to re-make

The ticket proposed *"contains no {1}"* for 106215. That is wrong for a branching plan - asked for the restriction algorithm of a join of two restrictions, the walk stops at the join and the expression does contain two restrictions - so the message says *"is not a {1}"* instead, which is accurate in every case that reaches it: the walk descends through single-child wrappers, so reaching the error means the expression, with those wrappers taken off, is a node of some other kind. The migration-notes entry and the K62 row are worded to match. If a reviewer prefers the ticket's wording, the three places to change are the resx value, the `///` comment above the enum member, and those two documents (the migration-notes entry's key in `tools/docs-migration-notes/pages.tsv` is a hash of its `Change` cell, so editing that cell means re-keying it - `check_notes.py` prints the new key).

## How it was verified by hand

Measured through `artifacts/layout/debug/bin/dataphor.exe d4 eval|run --in-process` over a copy of `artifacts/layout/debug/Libraries` with a fresh instance directory, no database server. Transcripts, not inferences:

| Expression | Answer |
|---|---|
| `Diagnostics.GetRestrictionAlgorithm('TableVars where Name = ''System.TableVars''')` | `DeviceSupported` |
| `Diagnostics.GetRestrictionAlgorithm('(TableVars add { 1 X }) where Name = ''System.TableVars''')` | `SeekTable` (unchanged) |
| `Diagnostics.GetJoinAlgorithm('(TableVars add { 1 X }) join (TableDee add { 1 X })')` | `RightUniqueSearchedJoinTable` (unchanged) |
| `Diagnostics.GetRestrictionAlgorithm('NoSuchTable where A = 1')` | *Unable to execute the plan because it was not successfully compiled. Unknown identifier "NoSuchTable".* |
| `Diagnostics.GetRestrictionAlgorithm('TableDee')` | *The expression "TableDee" is not a restriction, so there is no restriction algorithm to report.* |
| `Diagnostics.GetJoinAlgorithm('TableDee')` | *The expression "TableDee" is not a join, so there is no join algorithm to report.* |

And over a SQL device, same route, with `TestFramework.SQLRecorder` registered, `SetLibrary('MSSQLDevice')`, a device created with `"ConnectionClass" = "SQLRecorder.RecordingConnection"` and all three connect-on-start settings `"False"`, holding `RT1 { A, B, key { A } }` and `RT2 { A, C, key { A } }`: `GetRestrictionAlgorithm('RT1 where A = 1')` and `GetJoinAlgorithm('RT1 join RT2')` both answer `DeviceSupported`, and `IsSupported` over the same join answers `true` - the premise the fixture rests on.

## Tests added

| Test | What it verifies |
|---|---|
| `NodeOptimization.d4`, `CheckRestrictionAlgorithm('TableVars where Name = ''System.TableVars''', 'DeviceSupported')` | arm one for the restriction operator, over the catalog device, which claims its own restrictions - no device configuration needed. Before the fix this raised *A nil was encountered where a value was expected*. |
| `NodeOptimization.d4`, two `CheckErrorCode(..., 106174)` lines | arm two for both operators - an argument naming a table that does not exist |
| `NodeOptimization.d4`, two `CheckErrorCode(..., 106215)` lines | arm three for both operators - `TableDee`, which is neither a restriction nor a join |
| `DeviceSupportedAlgorithmTest.AJoinTheDeviceAnsweredNamesNoEngineAlgorithm` | arm one for the **join** operator, the one case no coverage script can reach: no device a coverage script has claims a join (the catalog device does not; the in-memory device claims neither). Needs the recording SQL device, which only a C# fixture sets up. |
| `DeviceSupportedAlgorithmTest.ARestrictionTheDeviceAnsweredNamesNoEngineAlgorithm` | the device-backed restriction beside it - the shape an application actually has, the device already being there |

`CheckErrorCode(const AStatement : String, const ACode : Integer)` is new in the harness library `TestFramework.Coverage.Base`, beside `CheckSupported` and the `NegativeTest` pair. It runs a statement that must fail with a given code, finding the code in `E.GetDetailedErrorDescription()` - the pattern `LibraryAdministration.d4` documents and uses, factored out because four of the new cases wanted it. Its two raises mean a vacuous pass is not possible: nothing thrown raises, and a wrong code raises.

**Tests not written, deliberately.** Nothing pins `AccessPathAlgorithm.Name`'s two branches separately or `TryExtractNode` on its own - both are exercised through the five cases above, and a unit test of either would be a test of a two-line method the cases already cover. Nothing tests that the two operators still answer their ordinary algorithm names either; `NodeOptimization`, `Orders`, `ScanTable` and `Cursors` already assert those and were run.

## What I ran

`dotnet build Dataphor.slnx` (0 errors), then the targeted set only, per the project's stage rule:

```
dotnet test tests/DAE.Server.Tests/DAE.Server.Tests.csproj --no-build --filter "FullyQualifiedName~DeviceSupportedAlgorithmTest|Name=NodeOptimization|Name=Cursors|Name=Orders|Name=ScanTable"
```

8 passed, 0 failed, 31 s. `Name=NodeOptimization` is the script the new D4 cases are in; `Name=Cursors` is the other coverage script that calls these two operators; `Name=Orders` and `Name=ScanTable` are the restriction-algorithm neighbours. Also run and green: `python tools/docs-migration-notes/check_notes.py` (361 entries, 0 errors), `python tools/docs-size-check/check_size.py` (0 over the limit; `d4-language.md` is 3,895 of its 4,000 words with the new entry, up from 3,684), `python tools/docs-link-check/check_links.py` (0 errors) and `python tools/path-hygiene-check/check_paths.py` (0 findings).

No pre-existing failures met; `tickets/.pre-existing-error.md` was not written.

## Known gaps, for the reviewer

- **Nothing automatically checks that 106215's resource string resolves.** The coverage script that would - `Exceptions`, which runs `TestExceptions` over `ServerException` - is a `known-failure` in `coverage-manifest.json` for an unrelated reason (`TestFramework.Coverage.Base` has its `create operator TestExceptions` commented out, tracked by `test-pre-3-1-scripts-policy`). The string was confirmed by hand instead: the CLI transcripts above render it, which only happens if the resx entry is found. A reviewer wanting a mechanical check has none to run short of that ticket.
- **A tripwire is parked at the extraction site, as a `NOTE:`** in `AccessPathAlgorithm.ExtractNode` (`SystemNodes.cs`): the walk stops at the first node with more than one child, so these operators answer about the expression's outermost node and cannot be asked about a node inside a branch of it. That is pre-existing - before the fix the same input threw an `InvalidCastException` - and the new message states it accurately rather than claiming the expression contains no such node. If a caller ever needs the algorithm of a node inside a branch, that wants an operator that can say *which* node; `ShowPlan` already writes every node's attributes, so the plan text answers it today.
- **`PlanNode.TryExtractNode<T>()` is a new public member of an engine type a custom C# extension can build against.** It is purely additive and breaks nothing, so it took no migration-notes entry of its own; a reviewer who reads the project's rule more strictly than I did would add a line to `docs/migration-notes/extensions-engine.md` (which has 105 words of room on `d4-language.md`'s neighbour page, and far more of its own). The five existing `ExtractNode<T>()` callers were checked: each compiles an expression the engine built itself (a table-var identifier, a cursor definition, a generated validate expression), so none can reach the cast failure and none needed changing.
- **The D4 arm-one case rests on the catalog device claiming restrictions.** If it ever stopped, that line fails with an algorithm name instead of `DeviceSupported`; `CheckRestrictionAlgorithm`'s message names both, so the failure is diagnosable, but the premise is not asserted separately. The two fixture cases carry their premise in their assertion messages instead.
- **`CheckErrorCode` lands in a shared harness library**, so every coverage script's library now carries it. Additive, and it mirrors `NegativeTest` next door, but it is a judgement a reviewer may want to re-make - the alternative was four ten-line `try ... except` blocks inline in `NodeOptimization.d4`.
- **No regression-wide run.** Per the project's stage rule, implement ran targeted tests only; widening it is review's call. The diff touches `PlanNode.ExtractNode` (five callers across the engine, one device library) and `ServerException`, so the neighbouring fixtures worth a look are the ones over application transactions, quotas and `SimpleDevice`.
