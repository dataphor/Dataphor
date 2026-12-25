description: Joining two tables on a column whose type was given its own sort order no longer drops matching rows; the join now compares rows by the same order it walks them in.
architecture: docs/architecture/devices/whose-answer-a-device-gives.md#what-the-engine-may-assume
files: src/engine/DAE/Runtime.Instructions/JoinNodes.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Sorts.d4, tests/DAE.Server.Tests/DeviceSequenceProbe.cs, tests/DAE.Server.Tests/DeviceBrowseProbe.cs, docs/architecture/devices/whose-answer-a-device-gives.md, docs/migration-notes/d4-language/comparing-and-ordering-values.md, docs/modernization-plan/known-defects.md, tools/docs-migration-notes/pages.tsv
difficulty: easy
repro: verified
severity: wrong-result
likelihood: unusual
----
# A merge join compares by the order its inputs are in

A D4 type has a default sort, which an application can replace with `create sort`, and a *unique* sort, which the engine derives from the type's `?=` operator. Keys are kept in the unique sort. A merge join stepped through its inputs in that order but compared them by the default sort, so where the two differ it stepped past rows it had not matched.

## What changed

The three `DetermineJoinAlgorithm` methods in `JoinNodes.cs` (inner, left, right) each replaced the sorts of the order `Compiler.OrderFromKey` gave them. Those loops are gone, and all three call one new method, `JoinNode.DetermineJoinOrder`, whose comment says why it has to give the order `IsJoinOrder` approves. Which algorithm is chosen does not change.

Behaviour to know about:

- Two values that only the default sort calls equal (`apple` and `APPLE` under a sort that ignores case) no longer join by a merge. A searched join never matched them, and `=` says they differ.
- An engine join matches by `?=`. This differs from `=` only where an application replaced one of the two generated operators, and it was so before.
- A plan holding a join no longer records a dependency on the type's default sort, only on its unique one. No test covers this.

## Tests

- `Sorts.d4`, two groups of blocks added at the end, existing blocks untouched. `SortReversed` (an Integer sorted in reverse): inner, left and right merge each find 2 rows. `SortName` (text sorted without regard to case): inner, left and right merge and a searched inner join each find 3 rows, and then `apple` against `APPLE` finds 0 by all four. Each count sits beside a `CheckJoinAlgorithm`.
- `DeviceSequenceProbe`, a device table keyed by a type with a replaced default sort: one left join question, and a check that its algorithm is `RightUniqueSearchedLeftJoinTable`, which holds `SQLDevice.OrdersAsEngine` answering false for such a type. `Removal` now takes the device's name, because the type cannot be dropped until `alter device ... { drop type ... }` removes the map the device made for it.

Proved to fail without the change:

- On the unfixed engine, `Sorts` failed at the first `SortReversed` count. With the earlier blocks cut from the layout's copy, it also failed at the `SortName` left join count, and at the `apple`/`APPLE` inner join count.
- With the fix in place and the default-sort test in `SQLDevice.OrdersAsEngine` replaced by `true`, the probe failed on both servers on the algorithm check alone. The row count agreed, as the original ticket predicted. The line is restored.

## What was run

`dotnet build Dataphor.slnx` (Debug), no errors. Then in `tests/DAE.Server.Tests`, all passing:

- `Name=Sorts|Name=NodeOptimization|Name=JoinKeyInference|Name=Orders|FullyQualifiedName~DeviceSupportedAlgorithmTest`
- `Name=DML|Name=SemiTables|Name=Exists|Name=ViewUpdatability|Name=SerializationViews`
- `AnEngineAlgorithmOverADeviceSequenceAnswersWhatTheEngineAnswers` and `ABrowseOverADeviceSequenceKeepsOneSequence` in both `LiveDeviceTest` (SQL Server 2016 LocalDB) and `LivePGSQLDeviceTest` (PostgreSQL 16).

`check_notes.py`, `check_size.py`, `check_links.py` and `check_paths.py` pass. The rest of the live device fixtures, the device translation goldens and Release were not run.

## Documentation

K77 in the known defects, a migration note (its suggested replacement, joining on an added `Upper` column, was run and finds the row), and a paragraph under *What the engine may assume*.

## Not in this ticket

Three defects found beside this one have their own tickets in `fix/`: `bug-a-join-between-columns-of-two-types-compares-as-one-of-them`, `bug-an-order-that-names-a-column-twice-fails` and `bug-dropping-a-types-generated-comparison-stops-the-server-opening`. The new tests keep clear of all three.
