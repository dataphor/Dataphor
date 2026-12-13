description: When a database connection had to be taken back from a query that was still reading, and reading the rest of that query failed, the failure was reported against the statement that wanted the connection - which had done nothing wrong and had not even reached the database. The failure is now reported against the abandoned query instead, where the next read of it finds it.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/SQLDevice/Source/SQLDevice.cs, libraries/SQLDevice/Source/SQLDeviceCursor.cs, tests/libraries/TestFramework.SQLRecorder/Source/Recorder.cs, tests/libraries/TestFramework.SQLRecorder/Source/RecordingConnection.cs, tests/libraries/TestFramework.SQLRecorder/Source/RecorderNodes.cs, tests/libraries/TestFramework.SQLRecorder/Documents/Register.d4, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, docs/modernization-plan/known-defects.md, docs/migration-notes/devices-and-connections.md, tools/docs-migration-notes/pages.tsv
difficulty: medium
----
## What the defect was, in one paragraph

A device session holds one connection for the statements of the transaction it is in. A statement issued while a query on that session is still reading makes the session take the connection back - the **cursor switch**, at `SQLDeviceSession.RequestConnection` in `libraries/SQLDevice/Source/SQLDevice.cs`. Where the query being set aside was read through a *static* cursor, the device first buffers the whole rest of the result so the query can be resumed (`SQLDeviceCursor.EnsureStatic`), and that read reaches the database like any other and can fail. The failure came out of the switch and landed on the statement that had asked for the connection - before that statement had reached the database at all, not even for the key check the engine makes before an insert. `bug-a-failed-device-query-breaks-the-next-statement` (K53) closed the other way of failing, where the query holding the connection had already been refused; this closes the static-buffering way, and K53's row in the known-defects register is updated to say so.

## What changed

**Two arms, both in `SQLDeviceSession.RequestConnection` (`libraries/SQLDevice/Source/SQLDevice.cs`).**

- The failed release of the query being set aside is withheld, rethrown only when the device session's `TransactionFailure` is set. The comment at the site carries the whole argument: why withholding leaves nothing believing it read a whole table (the failed fetch flags the cursor out of service, so its own next read raises error 126127; a failure in the cursor's *teardown* instead leaves every piece of the cursor's state cleared, so its next read resumes the query, which is what a cursor switch is for), why a doomed transaction is not withheld, and that a process abort raised inside the buffering is withheld deliberately because the abort state is sticky.
- The connection-validity check after the switch now tolerates a header whose connection has already gone - a null check, and `SafeRemove` instead of `Remove`, because `BaseList.Remove` is `RemoveAt(IndexOf(value))` and removes at -1 for an item the pool has already dropped. This arm is a guard the withholding makes reachable, not a measured failure: it matters for a device defined `UseTransactions = "False"`, where a failing fetch's own cleanup disposes the pooled header.

**The recorder gained a refusing cursor** (`tests/libraries/TestFramework.SQLRecorder/`). `CannedCursor` now carries a row count and whether the fetch after those rows is refused; `Recorder.ArmRefusingCursor(fragment, columnName, rowCount)`, `SQLRecorderArmRefusingCursorNode` and the D4 operator `SQLRecorderArmRefusingCursor` sit beside the one-row `ArmCursor` set. A refusing arming answers `rowCount` rows, each holding its own ordinal, and then throws a message beginning `REFUSED FETCH`. The recorder's bargain is unchanged: it answers nothing it has not been told to answer, and the caller still owns the knowledge of what the engine asks for. The `NOTE` at `RecordingCommand.InternalOpen` about multi-*column* typed rows being a database rather than a recorder is untouched and still stands.

**The remarks on `SQLDeviceCursor.ReleaseConnection`** no longer say that this ticket owns an open half; they say what is now true - the release can still raise, and the caller decides what that means.

**Docs**: K57 in `docs/modernization-plan/known-defects.md`, K53's "still reaches" sentence closed with *fixed since*, an entry on `docs/migration-notes/devices-and-connections.md` with its `pages.tsv` line.

## How to validate

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~DeviceTranslationGoldenTests|FullyQualifiedName~DeviceColumnTypeMappingTests" --logger "console;verbosity=normal"
python tools/docs-migration-notes/check_notes.py
python tools/docs-size-check/check_size.py
```

That was the implement stage's run: **82 of 82 passed** (both golden-device subclasses, 20 s), the notes check reported 330 entries on 30 pages and 0 errors, and the size check 0 files over the limit. No part commands: this is device and test-library code, not build or test infrastructure, and `src/engine` is untouched by the diff.

**The before-and-after was measured, not assumed.** Forcing the rethrow back on (`if (true || TransactionFailure) throw;`) and rebuilding made the new case fail on **both** devices, with the message naming exactly the defect: *The insert's key check never reached the connection*, and the recording holding the table's read and nothing else. Reverted and reconfirmed green, byte-identical to the fixed file.

**One ring wider, for this stage.** The fixtures that exercise the SQL device with no database server are `DeviceTranslationGoldenTests` (both subclasses), `DeviceColumnTypeMappingTests` (also over the recording connection), `SQLTextEmitterTest`, `MetadataTagNameTest` and `EngineResourceTest` (the device's embedded scripts). That is the suggested review set. There are **no coverage scripts to add**: the diff touches no engine code and the scripts run on the in-memory device.

**Not run here, and it should be said plainly: nothing was run against a live database server.** `DATAPHOR_TEST_MSSQL`, `DATAPHOR_TEST_PGSQL` and `DATAPHOR_TEST_ODBC` are all unset on this machine, so `LiveDeviceTest` and `LivePGSQLDeviceTest` - and with them the device-coverage corpus - were skipped. If review has a server configured, `--filter "FullyQualifiedName~LiveDeviceTest|FullyQualifiedName~LivePGSQLDeviceTest"` is the run that would re-measure the corpus; the corpus figures K53 and K54 record are not expected to move, because what this defect needs is the *rest* of a static read to fail, which no corpus check arranges.

## The test, and what it verifies

One `[Test]` was added, `DeviceTranslationGoldenTests.TakingAConnectionBackFromAFailingReadDoesNotFailTheStatementThatWantedIt`, which both subclasses run - so the shared device change is held to this behaviour on the SQL Server and the PostgreSQL device. No other test was added or changed.

It creates a one-Integer-column table in the device under test, arms the key check the engine makes before an insert, arms a refusing cursor over the table's read with twelve rows against the device cursor's buffer of ten, and runs one statement:

```
foreach var LRow in CursorSwitchRepro capabilities { navigable } isolation none type static do
	insert table { row { LRow.ID + 100 ID } } into CursorSwitchRepro;
```

| It asserts | Which says |
|---|---|
| the recording carries the insert's key check | the statement that wanted the connection reached the connection at all - before the change it reached it with nothing whatever, which is the sharpest statement of the defect |
| the recording carries `insert into "CursorSwitchRepro"` | the insert itself was issued, so the key check was answered and the inner statement ran to completion |
| the script's failure carries error **126127** (`FindError`, by code - error codes are a compatibility surface) | the refused fetch is reported against the query that was set aside, on the loop's own next read past the buffered rows, which is where it belongs |

`type static` is written out deliberately: a cursor definition that does not say which type it wants is dynamic, and `EnsureStatic` then does nothing. Ordinary use needs no one to write it - `InsertNode`, `UpdateNode`, `DeleteNode` and a `var` operand each push a static cursor context over their target - but the test cannot rely on that for the cursor it drives by hand.

## What review should look at

- **The armings the test leaves behind.** The recorder has no un-arm operator and this fixture clears the recording only in its set-up, so an arming outlives the case that made it. The key check is therefore armed on `where ("T1"."ID" = @P1)` rather than on the `case when not(exists(` shape the corpus's cases use, so that it cannot answer another case's key check - `TheDeviceRefusesWhatItCannotTranslate` arms the same shape to answer **0** and runs *after* this case in NUnit's alphabetical order. It passes, and the ordering is covered by the choice of fragment rather than by the order; but this is the fragile seam of the test and worth a second read. The cost of the choice is that the fragment couples the test to the device's emitted quoting and parameter marker; if either changes, the first assertion fails with a message that says so in as many words.
- **The second arm has no test**, by the ticket's own instruction: a `UseTransactions = "False"` device is a device definition this fixture does not have, and the arm is two lines against a dereference. Review may disagree and decide it is worth a case; that is a judgement, not a gap left by accident.
- **A process abort inside the static buffering is now swallowed** by the new `catch`. `FetchNext` yields to `ServerProcess.CheckAborted` inside the same `try`, so an abort raised there is withheld like any other failure. That is the deliberate choice the ticket asked to be made rather than inherited, and the reason is at the site: the abort state is sticky, so the statement being served is aborted at its own next yield rather than never. Nothing tests it. If review thinks an abort should be rethrown alongside the transaction failure, that is a one-line change and a stronger position than the one taken - the argument for the choice as made is that an abort reaching the *wrong* statement is the same category of misreport this ticket is about.
- **`docs/migration-notes/devices-and-connections.md` is now at 3,996 of its 4,000-word cap** (measured with `tools/docs-size-check`). The gate passes, but the next entry on that page will have to split it, by the method `tools/docs-migration-notes/README.md` records and the page has already been split twice. Nothing to do in this ticket; worth knowing before the next device entry is written.
- **K57's prose carries numbers from the ticket's own hand measurement** (twelve rows, the thirteenth fetch refused, eleven further iterations succeeding, the constraint error four levels deep). The implement stage reproduced the shape of it through the new test rather than re-running the hand measurement, so the row's "measured in process on 2026-12-13" is the ticket's measurement, which the test's before-and-after agrees with on both devices.

## Pre-existing failures

None met. `tickets/.pre-existing-error.md` was not written.
