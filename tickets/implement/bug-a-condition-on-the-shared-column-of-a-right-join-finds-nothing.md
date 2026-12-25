description: Filtering a right join by the column it joins on loses the rows that had no match, when the join is run by SQL Server or PostgreSQL. Other uses of that column, including joining the result to a third table, go wrong the same way.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: libraries/SQLDevice/Source/SQLOperators.cs, libraries/SQLDevice/Source/SQLDevice.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/goldens/devices/MSSQL, tests/goldens/devices/PGSQL, docs/modernization-plan/known-defects.md, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md, tools/docs-migration-notes/pages.tsv, AGENTS.md
difficulty: easy
repro: verified
severity: wrong-result
likelihood: normal-use
----
# A SQL device reads the joined column of a right join from the wrong table

A natural right join has one column for the value both tables share, and its value comes from the right table, the one that always has a row. A SQL device selects it from the right table, but any operator put on top of the join reads it from the left one, where it is null in a row with no match.

## Cause

`SQLJoin.Translate` in `SQLOperators.cs` merges the two sides' query contexts (under the comment *Merge the query contexts*) by adding every range variable of the left side and then every one of the right. The merged context therefore holds the shared column twice, and `SQLQueryContext.FindRangeVarColumn` in `SQLDevice.cs` answers the first. That is right for an inner or left join and wrong for a right one.

Two parts of the translation do not use the merged context, which is why a plain right join is correct:

- the select list asks the right side's own context for the columns of a right join's key;
- the join condition finds `left.X` and `right.X` through the `SQLJoinContext`, which holds both sides' contexts.

## Correction

For a `RightOuterJoinNode`, leave the left side's copy of each shared column out of the merged context, so that the only column of that name there is the right table's. A shared column is one whose name the right operand's table variable also has (`rightTableVar.Columns.ContainsName(...)`).

Add **copies** of the left range variables, as the `without`/`having` branch just below already does for the right side. Do not remove columns from the originals: `leftContext` holds the same `SQLRangeVar` objects, and the join condition and the `include rowexists` column still read the left column from it.

The left side's `AddedColumns` need nothing. A natural right join nests its left operand whenever that list is not empty, and nesting empties it.

Leaving the right side's copy out for inner and left joins as well was tried. It changed none of the statements below, so it is not part of the correction.

## Measured

2026-12-25, SQL Server 2016 LocalDB and PostgreSQL 16.2, with a prototype of the correction built out of tree. 26 expressions were each asked of device tables and of in-memory copies. `LD` holds ID 1, `LN` holds IDs 1, 2 and 3, `LE` holds IDs 1 and 3.

Before, 20 of the 26 disagreed with the engine, the same 20 on both servers. After, all 26 agree on both. The values of `ID` (or of the computed column) for some of them:

| Expression | Engine | Device before |
|---|---|---|
| `(LD right join LN) where ID = 2` | 2 | no rows |
| `(LD right join LN) over { ID }` | 1 2 3 | nil 1 |
| `(LD right join LN) add { ID + 100 R }` | 101 102 103 | 101 nil nil |
| `(LD right join LN) group add { Sum(ID) R }` | 6 | 1 |
| `(LD right join LN) group by { ID } add { Count() C }` | 1 2 3 | nil 1 |
| `((LD right join LN) join LE) where ID = 3` | 3 | no rows |
| `((LD right join LN) left join LE) where ID >= 2` | 2 3 | no rows |
| `(LD right join LN) having LE` | 1 3 | 1 |
| `(LD right join LN) without LE` | 2 | nil nil |
| `LN where exists ((LD right join LE) where ID = 3)` | 1 2 3 | no rows |

The rows from `join` down were not in the original report. A join on top of a right join gets the wrong column in its `on` clause, so it matches the wrong rows with no condition written at all.

The other six already agreed: the inner and left joins, a right join with a `by` condition whose columns have different names, and a condition over `include rowexists`, because the computed column makes the device put the whole join in a nested select first, and that select list is right. On SQL Server the text of the inner and left join statements did not change. The existing translation golden tests (both devices, 16 tests) passed unchanged with the prototype in place.

`FindKey` in a searchable cursor over the plain join was in the original report and was not asked again; it is sent as a condition on the same column.

## Tests

The lowest layer that shows this is the translation goldens, which need no server. `Query.Join.Right` has nothing on top of the join, so it did not show the fault, and its file must not change. Two more cases beside it in `DeviceTranslationGoldenTests.cs` pin the two shapes:

- a restriction on the shared column: `(Employee right join (Department rename { ID Department_ID, Name DepartmentName })) where Department_ID = 1`
- a further join on it, for example a left join to `Ledger` with its `ID` renamed to `Department_ID` and its other columns renamed out of the way.

No live case is needed: the answers were compared on both servers above, and what can regress is the statement.

## TODO

- Correct the merge in `SQLJoin.Translate`, with a short comment saying why the left copy is left out. The file is tabs and CRLF.
- Build, add the two golden cases, and confirm they show the left table's alias in the condition before the correction and the right table's after it. Generate the files with `DATAPHOR_UPDATE_DEVICE_GOLDENS=1` (that run fails on purpose) and read the diff: four new files and no changed ones.
- Run `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~DeviceTranslationGoldenTests"`. If a server is at hand, also run `AnEngineAlgorithmOverADeviceSequenceAnswersWhatTheEngineAnswers` in the live fixture for it.
- Add the next free K number to `docs/modernization-plan/known-defects.md` (K79 was the last on 2026-12-25), saying that joins, groupings and `without` over a right join were wrong too, not only conditions.
- Add a migration-notes entry, since an application gets different rows. `operators-pushed-into-a-device.md` looks like the page; `Look for` is `right join`. Follow `tools/docs-migration-notes/README.md`, including `pages.tsv`, and run `check_notes.py` and `tools/docs-size-check/check_size.py`.
- `AGENTS.md` gives the shared golden corpus as 46 cases; re-measure it with the command written there.
