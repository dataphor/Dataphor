description: Reading the result of an outer join through a cursor that can move backwards or search leaves out the rows that had no match, although the same expression read only forwards returns them.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/OrderNodes.cs, src/engine/DAE/Runtime.Instructions/RestrictNode.cs, src/engine/DAE/Runtime.Data/RestrictTables.cs, src/engine/DAE/Device.Memory/MemoryDevice.cs, tests/DAE.Server.Tests/CursorTest.cs, tests/DAE.Server.Tests/DeviceBrowseProbe.cs, tests/DAE.Server.Tests/DeviceSequenceProbe.cs, tests/DAE.Server.Tests/OutOfProcessClientTest.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/ScanTable.d4, docs/modernization-plan/known-defects.md
difficulty: medium
repro: verified
severity: wrong-result
likelihood: normal-use
----
# Only a `browse by` an application wrote leaves out rows with no value

A browse (`BrowseNode`) leaves out every row with no value in a column of its order, unless the column says `include nil`. The engine adds browses of its own where a source cannot go backwards or search, and those used to leave the rows out too. Now every order the engine makes includes them, and only a `browse by` that an application wrote leaves them out.

- `BaseOrderNode.DetermineOrder` sets `IncludeNils` on every column, except for a written `browse by` and the copy a static or countable cursor makes of one.
- A range the engine evaluates (`ScanTable`) starts after the rows with no value, and does not use an order that is descending in the column of the range.
- The browse added for a range still leaves out rows with no value in the columns that have a condition, for speed.

Known defects K78 and K79 record what was wrong. Three migration notes say what an application may notice, and the Developer's Guide says that only `browse by` leaves rows out.

## Review findings

**Checked:** the implement diff (`ticket(implement): bug-a-cursor-over-an-outer-join-leaves-out-the-rows-with-no-match`) before its handoff; every place in the engine and the SQL device that builds an order or reads `IncludeNils`; how the client keeps an order between two openings; and by hand 62 range, `order by` and `browse by` expressions on `System.Temp`, SQL Server 2016 LocalDB and PostgreSQL 16.2, each read forwards only and then both ways.

**Found and fixed here:**

- **A range over another range on the same nilable column returned no rows on either database.** The implement stage caused this: `(T where I < K[9].K) where I < K[4].K` was right on the engine before it. The outer range searched its source for a nil in order to start after the nils, and the browse under the inner range, which leaves nils out, found nothing at or after one. A range over a renamed range failed in the same way. `ScanTable.InternalFindNearest` now answers such a search with its own first row. A question in `DeviceSequenceProbe` reproduces it on both servers.
- **A client view with an `order by` lost rows on its second opening, where a table in memory declares that order.** `MemoryDevice` restates the order it serves and did not say that it includes nils. It does now. A case in `OutOfProcessClientTest.AViewOpenedAgainShowsTheSameRows` reproduces it. K78 mentions it.

Both tests failed before the fixes and pass now.

**Filed:** `bug-two-conditions-on-one-column-return-rows-that-meet-only-one`, in `fix/`. Two conditions on one column that are not a lower and an upper bound give wrong rows (`I = 2 and I < 4` returns every row below 4), and a missing value in one of two conditions raises an error. 28 of 75 pairs were wrong. It is older than this work, which had 32 of the 75 wrong before it, and its fix rewrites how `ScanTable` combines bounds. It was not made here for that reason.

**Tripwires:** none new. The `NOTE:` in `ScanTable.ResolveKeys`, on stepping over rows with no value one at a time, is still right.

**Looked at and left alone:**

- `SQLDevice` appends key columns to an order without `include nil`. It does so only for an order that contains no key, and `DetermineOrder` has already completed every order that reaches it by way of an `order by`. No case that reaches it was found.
- The speed of ranges was not measured again. The added check compares no values and runs once for each search.
- Tests: none cut. Each one fails on the engine as it was, except the `browse by` case of the view test, which guards the exception for a copy.

## What was run

`dotnet build Dataphor.slnx`: 0 errors. Then one regression set, in parallel parts, with both database servers. Nothing failed.

- **Fixtures, 193 passed:** `LiveDeviceTest`, `LivePGSQLDeviceTest`, `DeviceSupportedAlgorithmTest`, both `*DeviceTranslationGoldenTests`, `FrontendDerivationGoldenTest`, `OutOfProcessClientTest`, `CursorTest`, `TableOpenFailureTest`, `RemoteValidateTest`, `RemoteStreamValueTest`, `MemoryDeviceConcurrencyTest`, `QuotaDeleteCostTest`, `AlteredKeyEnforcementTest`, `CopiedKeyEnforcementTest`, `TableAssignmentEvaluationTest`, `ApplicationTransactionTest`, `BufferedOperatorColumnOwnershipTest`, `DeviceColumnTypeMappingTests`. The whole of both live fixtures ran, device corpus included, which the implement stage had not done. The corpus case reports itself as Skipped, as it always does.
- **Coverage scripts, 35 passed:** the implement stage's list, and `TestSargabilityWithConversion`, `TestProject`, `Explode`, `Exists`, `Aggregates`, `DML`, `DetailLookupTest`, `References`, `ApplicationTransactions`, `CreateTableFrom`, `_3VLProofs`, `DeferredConstraintsWithKeys`, `SessionAndProcessScopedTables`, `Derivation`, `SystemCatalog`. `MaximumRowCount` and `ForeignSuperKeysAndConstantReferences` were Skipped, as known failures of `test-pre-3-1-scripts-policy`.
- The migration-notes, docs size and path hygiene checks. `tests/UI.Tests` was not run.
