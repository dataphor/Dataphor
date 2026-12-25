description: Filtering a right join by the column it joins on lost the rows that had no match, when the join was run by SQL Server or PostgreSQL. Other uses of that column, including joining the result to a third table, went wrong the same way; all are corrected and need a review.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: libraries/SQLDevice/Source/SQLOperators.cs, libraries/SQLDevice/Source/SQLDevice.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/goldens/devices/MSSQL/Query.Join.Right.Restrict.sql, tests/goldens/devices/MSSQL/Query.Join.Right.Join.sql, tests/goldens/devices/PGSQL/Query.Join.Right.Restrict.sql, tests/goldens/devices/PGSQL/Query.Join.Right.Join.sql, docs/modernization-plan/known-defects.md, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md, tools/docs-migration-notes/pages.tsv, AGENTS.md
difficulty: easy
repro: verified
----
# A SQL device read the joined column of a right join from the wrong table

A natural right join has one column for the value both tables share, and its value comes from the right table. `SQLJoin.Translate` merged the two sides' query contexts left first, so the merged context held that column twice and any operator on top of the join found the left table's copy, which is null in a row with no match.

## What changed

- `SQLOperators.cs`, under *Merge the query contexts*: for a `RightOuterJoinNode` the left range variables are copied without any column whose name the right operand also has. They are copies because the join condition and the `include rowexists` column still read the left column through `leftContext`. Inner, left, `having` and `without` joins merge as before.
- K80 in the known-defects record, a migration-notes entry on *Operators pushed into a device* with its `pages.tsv` line, and the golden corpus count in `AGENTS.md` (46 to 48, re-measured with the command there).

## Tests added

Two cases in the shared corpus of `DeviceTranslationGoldenTests`, so one golden for each on each device:

- `Query.Join.Right.Restrict` - a condition on the shared column. The `where` names the right side's alias.
- `Query.Join.Right.Join` - a left join on top of the right join. Its `on` clause and the select list name the right side's alias.

Both were generated before the correction as well and showed `"T1"."Department_ID"`, the left table, in those places on both devices; after it they show `"T3"."Department_ID"`. No existing golden changed, `Query.Join.Right` included.

## What was run

- `dotnet build Dataphor.slnx` (Debug): no errors.
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~DeviceTranslationGoldenTests|Name=AnEngineAlgorithmOverADeviceSequenceAnswersWhatTheEngineAnswers|Name~Query.Join.Right"` with `DATAPHOR_TEST_MSSQL` on LocalDB 2016 and `DATAPHOR_TEST_PGSQL` on a throwaway PostgreSQL 16 cluster: 18 passed, exit code 0. That is 16 golden tests and the live case on each server. (The last filter term matches nothing: the golden cases are not separate tests.)
- `check_notes.py`, `check_size.py`, `check_paths.py` and the documentation link check: no findings.

## Known gaps

- The comparison of 26 expressions with the engine on both servers was made in the fix stage, with a prototype of this correction. It was not repeated against the built code; what was checked here is the generated statement for the two shapes above.
- No golden holds a right join whose left operand is nested, a right join on top of a right join, or `include rowexists` with a condition on the shared column. The ticket's measurements covered a condition over `include rowexists` and found it right before and after.
- `FindKey` in a searchable cursor over a right join was in the original report. It is sent as a condition on the same column and was not tried separately.
