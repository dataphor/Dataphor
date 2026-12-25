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

The inner, left and right joins in `JoinNodes.cs` each replaced the sorts of the order they compared by. All three now call `JoinNode.DetermineJoinOrder`, which keeps the unique sorts. Which algorithm is chosen does not change.

What an application can notice, all in the migration note:

- The join finds the rows it used to drop.
- Two values that only the default sort calls equal (`apple` and `APPLE` under a sort that ignores case) no longer join by a merge. A searched join never matched them, and `=` says they differ.
- An operator holding such a join no longer depends on the type's default sort, so `drop sort` is allowed where it used to be refused.

The coverage script `Sorts` reproduces the defect for all three joins. `DeviceSequenceProbe` holds, on both live SQL devices, that a device does not claim to order a type whose default sort was replaced as the engine does.

## Review findings

**Checked**

- The implement diff, `ticket(implement): bug-a-merge-join-compares-by-a-sort-its-rows-are-not-in`, against the code it relies on: `IsJoinOrder`, `Compiler.OrderFromKey`, and `CompareKeys` in `JoinTables.cs`, the only reader of `JoinOrder`. `OrderFromKey` attaches the dependency on the sort and marks it default, so the deleted loops did nothing else that is now missing. No join node keeps a loop of its own.
- Every other caller of `Compiler.GetSort`, for the same mistake. Two build an order from key columns with the default sort: `Compiler.EmitBrowseNode` from a key, and the part of `SQLDevice` that completes an order with key columns. Neither gives a merge an order it wrongly accepts, because `IsJoinOrder` requires the unique sort. Nothing filed.
- Tests: the new blocks each pin a different algorithm or a different way for the sorts to differ, and each checks the algorithm it means to test. None cut, none added.
- Docs: the architecture paragraph, K77, the migration note, and the *Sorts* section of the developer's guide, which calls a sort a default for ordering and is still right.

**Found and fixed (minor)**

- The handoff said the lost dependency on the default sort was untested and did not put it in the migration note. It is visible to an application. Measured with the command-line tool on engines built before and after the fix: with an operator holding the join, `drop sort` used to fail with *cannot be altered or dropped because it is referenced by*, naming the operator, and now succeeds. The operator and a view over the same join answer 2 of 2 rows both with the sort in place and after it is dropped. The note now says so and has `drop sort` in its `Look for` cell; its `pages.tsv` key was updated. No regression test: the dependency is a consequence of the order the join uses, which `Sorts` already covers.

**Major findings:** none. The change removes the only place the comparison order could differ from the accepted order. A join between columns of two different types still compares by the left type's sort, which `bug-a-join-between-columns-of-two-types-compares-as-one-of-them` in `fix/` owns.

**Tripwires:** none. No concern came up that depends on a later condition.

**What was run**

`dotnet build Dataphor.slnx` (Debug), no errors. Then one ring wider than implement, run once, no failures. Only documentation changed after it.

- 16 coverage scripts, 14 passed: `Sorts`, `Orders`, `NodeOptimization`, `JoinKeyInference`, `DML`, `SemiTables`, `Exists`, `ViewUpdatability`, `SerializationViews`, `Browse`, `Views`, `ViewDependencies`, `DetailLookupTest`, `ForeignSuperKeysAndConstantReferences`, `KeyAffectingUpdate`, `NilLibrary`. `ViewDependencies` and `ForeignSuperKeysAndConstantReferences` were reported Skipped, as the runner reports a script the manifest does not list as `pass`.
- 701 passed and 19 skipped over `DeviceSupportedAlgorithmTest`, `CursorTest`, the device translation goldens, `FrontendDerivationGoldenTest`, `MetadataTagNameTest` and `ParserRoundTripCorpusTest`.
- `LiveDeviceTest` whole on SQL Server 2016 LocalDB (26 passed) and `LivePGSQLDeviceTest` whole on PostgreSQL 16 (35 passed). In each, the corpus case is reported Skipped with its roll-up, as always.
- `check_notes.py`, `check_size.py`, `check_links.py` and `check_paths.py` pass.

Release was not run; CI covers it.
