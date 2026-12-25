description: Reading the text of a large-text column of an existing SQL Server or PostgreSQL table failed with an internal error whenever Dataphor, rather than the database, evaluated the expression. It now gives the text, and reading rows no longer leaves streams in the server's memory.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Data/DataValue.cs, src/engine/DAE/Runtime.Instructions/InstructionNode.cs, src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs, src/engine/DAE/Runtime.Instructions/AggregateNodes.cs, src/engine/DAE/Runtime.Instructions/ConversionNodes.cs, src/engine/DAE/Runtime.Instructions/SystemNodes.cs, libraries/SQLDevice/Source/SQLDevice.cs, tests/DAE.Server.Tests/DeferredOperandTest.cs, tests/DAE.Server.Tests/DeviceDeferredReadProbe.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, docs/modernization-plan/known-defects.md, docs/migration-notes/devices-and-connections/adopting-an-existing-schema.md, docs/migration-notes/extensions-engine/value-ownership.md
difficulty: medium
repro: verified
severity: wrong-result
likelihood: normal-use
----
# Read a deferred value where an operator is given it

A column tagged `Storage.Deferred` is not fetched with its row: the device puts a handle (`StreamID`) in the row and reads the value when something opens it. Adopting a table tags every `text` column in PostgreSQL and every `text` and `ntext` column in SQL Server. An operator written in C# casts its argument to the native type, so every one outside the `Binary` family failed when the engine evaluated it over such a column. Recorded as K84.

Reading rows also left one stream registered for each deferred value until the D4 process that read them ended. Recorded as K85. The implement ticket said "until the process ends"; that is the D4 process, not the server program: `ServerProcess` releases what it registered when it is disposed, and the count was 0 after that at the starting commit too.

## What changed

- `DataValue.ReadDeferred` (new, public) reads the value behind a handle. It decides by the *operand's* declared type, so an operand declared `generic`, or of a type whose native form is a byte array, keeps its handle and nothing is fetched.
- The four instruction shapes in `InstructionNode.cs` call it inside the `try` that cleans up, and the cleanup is still given the original handle. The shape that passes an array replaces its elements in place and keeps the displaced handles aside, so an operator's write to a `var` operand is not lost. `var` operands keep the handle.
- `InstructionNodeBase.ReadsOperand(int)` (new, protected virtual) lets a node decline an operand: `CallNode` declines all, the two scalar write accessors decline the old value.
- `AggregateCallNode` reads its columns where the aggregation is a C# class. `ObjectToStringNode` (`GenericToString`) reads by its argument's own type.
- `SQLDeviceUtility.SetRowValue` gives a row a value and releases the device's own handle to it. It is used in `SQLTable.InternalSelect`, and in three places the ticket did not name: a `Binary` or `Graphic` of 32,767 bytes or more is handed over as a stream even when it is not deferred, and leaked in the same way through `InternalSelect`, the single-row read and `SQLQuery`.
- `SQLQuery`'s own row no longer sets `ValuesOwned = false`. The row stores its own copy of what it is given, so with that setting its last value, and any value a null replaced, was never released.
- In `InternalSelect` the statement that will fetch the value is now built before the stream is registered, so a failure there registers nothing.

## Tests

| Test | What it verifies | At the starting commit |
|---|---|---|
| `DeferredOperandTest.AnOperatorIsGivenTheText` (12 cases, no database) | each way the engine calls a C# operator, `GenericToString` and a C# aggregate answer from the text, and leave no stream, also where the call owns the handle (the `IfNil` cases) | all 12 fail |
| `DeferredOperandTest.ATextNothingAsksForIsNotFetched` (3) | `IsNil`, a D4 operator that ignores its parameter, and replacing a property do not fetch the value | all 3 pass; they are controls |
| `DeferredOperandTest.AReadThatFailsLeavesNoStreamBehind` (2) | a handle the call owns is released when reading it fails | both fail, with the cast error |
| `AnExpressionReadsADeferredText` in `LivePGSQLDeviceTest` and in `LiveDeviceTest` | over an adopted table holding 100,000 characters that are not all ASCII, an empty text and a null, seven expressions answer as worked out from the text the server was given, and no stream is left; and a 40,000-byte `Binary` read by a loop, one row at a time and through `SQLQuery` leaves none | fails on both servers: all seven expressions wrong, and 2, 2 and 3 streams left by the `Binary` reads |

The aggregate case reads a computed column on purpose. Filling an in-memory table already reads what its rows hold, so a table selector holding the handle passes without the change.

## What was run

`dotnet build Dataphor.slnx` (Debug, no errors), then `tests/DAE.Server.Tests` with these filters, all exit code 0:

- `DeferredOperandTest`, `AssignmentValueOwnership`, `ServerStreamManagerTest`, `ContainerValueOwnershipTest`, `BufferedOperatorColumnOwnershipTest`, `OperandOwnershipShapeTest`, `StreamBackedRepresentationWriteTest`, `RemoteStreamValueTest`, `DeviceTranslationGoldenTests`: 99 passed.
- `CoverageScripts` with a name containing `Aggregate`, `BinaryComparison`, `String`, `Stream`, `Scalar` or `RowParameter`, or equal to `Browse`: 11 passed, 2 skipped, both recorded known failures (`IStringLibrary`, `StreamAllocation`).
- `LivePGSQLDeviceTest` on PostgreSQL 16: 38 passed and the corpus case, which reports itself as skipped with its recorded failures unchanged.
- `LiveDeviceTest` on SQL Server LocalDB: 29 passed and the corpus case, likewise.

The documentation checks (links, page sizes, migration notes, D4 examples, quoted blocks, path hygiene) pass. Nothing was built or run in Release.

## Gaps and things to look at

- **Two cases still fail**, recorded in the `NOTE:` on `ReadDeferred`: a condition that is nothing but a deferred `Boolean` column, and the operators that evaluate their own arguments, most of which return a table. Both need a column tagged by hand. Neither has a test.
- **SQL Server's `text` type has no test of its own**; the live case uses `ntext`. The implement ticket records it as measured with the prototype.
- **A value is read when an expression needs it, not when the row is read.** If the row is deleted in between, the read fails with *Unable to open deferred read stream for column*, where before it failed with the cast error. The migration note says so. No test holds it.
- **Each value read is a query of its own.** A loop over many rows that uses such a column sends one per value. What that costs was not measured.
- **The cost to ordinary expressions was not measured.** Each argument of each C# operator now has one more type test.
- **Values that outlive the reader** were checked by hand on PostgreSQL and not kept as a test: deferred rows copied to a `System.Temp` table were read, updated and deleted from another process afterwards, with the same results before and after the change.
- The new public and protected members are in the migration notes for extensions.

## Found and filed separately

`bug-an-aggregate-reads-its-own-operand-in-place-of-a-variable-of-that-name` (in `fix/`): a variable named `result`, or named as the aggregate names its operand, is misread inside an aggregate's source, silently. The tests here call their parameter `AText` and not `AValue` to stay clear of it.
