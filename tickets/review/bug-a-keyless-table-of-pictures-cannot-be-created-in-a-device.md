description: A table that holds pictures or documents and was written without saying which of its columns identify a row can be created in a SQL Server or PostgreSQL database again. It is now identified by the columns the database itself can compare, which is what it was before the regression.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Schema/Device.cs, src/engine/DAE/Compiling/Compiler.cs, libraries/SQLDevice/Source/SQLDevice.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/DAE.Server.Tests/MSSQLDeviceTranslationGoldenTests.cs, tests/DAE.Server.Tests/PGSQLDeviceTranslationGoldenTests.cs, tests/goldens/devices/MSSQL/Table.KeylessWithBinary.sql, tests/goldens/devices/MSSQL/Table.KeylessBinaryOnly.sql, tests/goldens/devices/PGSQL/Table.KeylessWithBinary.sql, tests/goldens/devices/PGSQL/Table.KeylessBinaryOnly.sql, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, docs/migration-notes/d4-language.md, docs/migration-notes/extensions-engine.md, docs/users-guide/dataphor-service.md, docs/architecture/devices.md, tools/docs-migration-notes/pages.tsv, tools/docs-size-check/README.md
----
## What landed

**The key a base table variable infers is over the columns the device holding it can compare.** That is the whole of the behaviour change, and it restores for device tables exactly what the engine did before `bug-binary-comparison-needs-the-mssql-device` taught it to order `Binary` and `Graphic`. A table in the in-memory device keeps the wider key that ticket gave it, which was that ticket's repair.

Three code changes:

- `Schema.Device` gained `public virtual bool SupportsComparison(Plan plan, IDataType dataType)` returning `true` — a device that stores D4 values natively compares whatever the engine compares. `SQLDevice.SupportsComparison` already had that exact signature and is now an `override` of it.
- The one key-inference loop was factored out of `Compiler.CompileTableVarKeys`'s `ensureKey` arm and `Compiler.EnsureKey` into `Compiler.InferKey`, so the two cannot drift. It takes the columns that pass both `Compiler.SupportsComparison` and, where the table variable is a `Schema.BaseTableVar` and the plan is not in a loading context, its device's. `plan.EnsureDeviceStarted` runs before the first device question, because an unstarted device resolves no operator and would narrow the key to nothing.
- The `NOTE:` the ticket asked for is on `InferKey`, saying what the device arm is for, that it can narrow a key to no columns, and that `feat-let-a-sql-device-key-a-binary-column` owns that case.

An explicit `key` clause is untouched: `SQLDevice.CheckSupported` still refuses it with Dataphor error 113221, which is now the only way to reach that error. Its message was left alone, as the ticket directed — a writer who wrote `key { Payload }` named the column, so a message naming the column and its type is actionable.

## How to see it working

Measured against a real PostgreSQL 16.2 server (a throwaway trust-auth cluster from the installed PostgreSQL 16 binaries on port 15432, stopped again afterwards), through `dataphor d4 run --in-process` over a copied library folder with a live `PostgreSQLDevice`:

| Declaration (no `key` clause unless shown) | Before | After |
|---|---|---|
| `{ ID : Integer, Payload : Binary }` | refused, 113221 | created, `key { .ID }` |
| `{ Payload : Binary }` | refused, 113221 | created, `key {  }` |
| `{ ID : Integer, Doc : Graphic }` | refused, 113221 | created, `key { .ID }` |
| `{ ID : Integer, Payload : Binary, key { ID } }` | created | created, unchanged |
| `{ ID : Integer, Payload : Binary, key { Payload } }` | refused, 113221 | refused, 113221, unchanged |

Two rows of that are worth re-running by hand, because they are what the ticket was filed to restore: the keyless `Binary`-only table takes a row and **reads it back** (the generated select carries no `order by`, so nothing asks the device to sort a column it cannot compare), and the keyless two-column table enforces its narrowed key on the `Integer` column alone — two rows with distinct `ID`s and byte-identical payloads both go in and both come back.

To reproduce the live half: start a cluster, then `RegisterLibrary('PGSQLDevice'); SetLibrary('PGSQLDevice');` **before** the `create device`, then `CreateDeviceUser('Admin', '<device>', 'postgres', '')` — without the device user the start fails with `role "Admin" does not exist`.

## Tests, and what each one verifies

All four additions are in the device translation goldens, whose corpus is shared between the two devices so neither ends up with less of a net than its sibling. No database server is needed or contacted.

| Test | What it verifies |
|---|---|
| `Table.KeylessWithBinary` statement case + `tests/goldens/devices/{MSSQL,PGSQL}/Table.KeylessWithBinary.sql` | A keyless table of an `Integer` and a `Binary` column is created, and the SQL carries a unique index over the `Integer` column alone — the narrowed key's fingerprint in the generated text. **This declaration failed to compile before the fix**, which is the reproduction. |
| `Table.KeylessBinaryOnly` statement case + the two goldens for it | A keyless table of a `Binary` column only is created, with no index at all. Also failed to compile before the fix. |
| `TheInferredKeyIsOverWhatTheDeviceCanCompare` (one test, inherited by both fixtures) | The inferred key itself, which the SQL cannot show: `Script(ObjectName(...))` of the two tables contains `key { .ID }` and `key {  }`. SQL with a column missing from an index cannot say whether the key or the index lost it; SQL with no index at all says nothing about the key. |
| `ExplicitKeyOverBinary` in `SharedUnsupportedCases`, run by `TheDeviceRefusesWhatItCannotTranslate` | An explicit `key { Payload }` still raises 113221. This is the first *statement* a device is asserted to refuse, so `UnsupportedCase` gained a `Kind` (reusing `TranslationCaseKind`) and the test executes a statement case instead of translating it. The list is shared by both devices, beside the per-device expression lists. |

No other new test. The in-memory side of the same principle is already held by the three key-inference probes in `tests/libraries/TestFramework.Coverage.Scripts/Documents/BinaryComparison.d4`, which create their tables in the default in-memory device and must keep passing — they do. A coverage script cannot reach a SQL device at all.

The four goldens were written with `DATAPHOR_UPDATE_DEVICE_GOLDENS=1` and every line of the diff read: **no existing golden changed**, four new files, which is the shape the change should have. They are UTF-8 with no byte-order mark and newline endings, matching their siblings.

## Records updated

- `docs/migration-notes/d4-language.md` — the existing `Binary`/`Graphic` entry said a table in a SQL device "is refused outright where it used to be accepted"; that sentence and the matching sentence of its *What to do* cell are now what the change does. The page was at **3,963** of its 4,000-word cap, so the replacement had to pay for itself: it is now **3,935**.
- `docs/migration-notes/extensions-engine.md` — a new entry for the virtual on `Schema.Device`, `Look for`: `SupportsComparison`, `Schema.Device`. The page is at 2,066 words.
- `tools/docs-migration-notes/pages.tsv` — the d4-language entry's key changed with its text (`1625be93e041` → `b3b4445697d6`) and the new extensions-engine entry has a line. `python tools/docs-migration-notes/check_notes.py`: **300 entries on 25 pages, 0 errors.**
- `docs/users-guide/dataphor-service.md` — the bullet under *What still fails, and what is not yet proved* now describes what corpus case 70 does after the change: created, identified by no column, holds one row, and so refuses the corpus's second distinct value.
- `docs/architecture/devices.md` — the principle, in one paragraph (88 words) beside the other device paragraphs. The page is at **1,485** of 1,500.
- `tools/docs-size-check/README.md` — its `NOTE:` listing the pages nearest their limits was stale (measured 2026-12-01, and naming pages that have since been split). Re-measured, and `devices.md` is now in it. This page is not in the ticket's list of records; it is the one place that tracks headroom, and the paragraph below is why that mattered here.
- `python tools/docs-size-check/check_size.py`: **49 files checked, 0 over the limit.** `python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt`: **4,202 links, 0 errors.** Both docs tools' unit tests pass (9 each).

## Live-fixture records repointed

`tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs` had a known-failure family naming *this* ticket's slug and the message `does not support comparison for the type "System.Binary"`. That message is gone. The family now names `feat-let-a-sql-device-key-a-binary-column` and matches what case 70 fails with instead — and this was **measured, not reasoned**, against PostgreSQL 16.2 on 2026-12-09:

```
Device Case 70 failed: Violation of insert transition for constraint "Key" defined on table
"TestFramework.Coverage.Devices.ListBinaryTestTable". (program:...@1:280)
```

The pattern matches the table name loosely (`[^"]*ListBinaryTestTable`) because the library qualifying it is the corpus library's, not the fixture's. With the cluster configured the fixture is a recorded known failure again (Skipped, 7 passed); with no server it skips, as before.

`tests/DAE.Server.Tests/LiveDeviceTest.cs` stated the same now-wrong message in the prose on its known-failure constant; that prose is corrected and says plainly that the new message was measured in the PostgreSQL sibling's roll-up rather than here. Confirmed why: run against SQL Server LocalDB, this fixture still stops at its own recorded failure (`test-pre-3-1-scripts-policy`, `TestDevice0000018641`) before the corpus runs, so case 70 is not reachable in it at all. The other two cases of that fixture passed against LocalDB.

## Gaps and things to look at hardest

- **The widest blast radius is `plan.EnsureDeviceStarted` in `InferKey`.** It now runs during the compilation of *every* keyless base table variable outside a loading context — including one in the in-memory device, where no device question used to be asked at that point (`Schema.Device.CheckSupported` is empty, so nothing started it there). Compile-time device starts are ordinary in this compiler (`Compiler.cs` does it in four other places, `PlanNode` and `TableNodes` on every base table read), and nothing misbehaved across the runs below or across two whole engine starts driven by hand — but this is the part a one-ring-wider run should cover, and the obvious places are the table, session-table, serialization and catalog-load areas.
- **`docs/architecture/devices.md` now has 15 words of headroom.** `tickets/blocked/device-pushdown-comparison-and-order-semantics.md` also proposes text for that page, so whoever lands next has to split the page per the hierarchy rule rather than squeeze. Parked in the `NOTE:` in `tools/docs-size-check/README.md`, where the headroom list lives; not filed as a ticket, since it is only work if another addition arrives.
- **The user's guide does not name the feat ticket, where the ticket asked it to.** That page — and every page under `docs/users-guide/` — names no ticket slug anywhere, so the bullet says the capability "is tracked separately and is not something any release has had" instead. Overrule that if the slug is wanted; the architecture page, which does name slugs, names it.
- **`Compiler.EnsureKey`'s device arm is unreachable today.** Its four callers all pass `ResultTableVar` (checked: `TableNodes.cs:1375`, `Program.cs:491` via `TableValue.cs:808`, `NativeMarshal.cs:245`, `SQLDevice.cs:5677`), so the `as Schema.BaseTableVar` is always null there. The loop is shared anyway, per the ticket, rather than left to drift.
- A keyless device table of nothing but pictures still holds one row, and corpus case 70 still fails — deliberately. Making it pass is `feat-let-a-sql-device-key-a-binary-column` in `backlog/`, and it needs a column type SQL Server can compare, a device notion of "indexable" distinct from "comparable", and the ruling parked in `tickets/blocked/device-pushdown-comparison-and-order-semantics.md`.

## What was run

`dotnet build Dataphor.slnx` — 0 errors. No test was skipped, disabled or loosened, and no pre-existing failure surfaced (`tickets/.pre-existing-error.md` not written).

- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~DeviceTranslationGoldenTests|Name=BinaryComparison"` — **13 passed**, 23 s (11 at HEAD before this ticket, plus the two new inferred-key cases).
- `dotnet test tests/DAE.Server.Tests --no-build --filter "Name=BinaryComparison|Name=Tables|Name=CreateTableFrom|Name=JoinKeyInference|Name=DeferredConstraintsWithKeys|Name=Devices|Name=SessionTables|Name=SerializationDevices|Name=SerializationTables|Name=KeyAffectingUpdate"` — **11 passed**, 43 s. The coverage scripts over the area `InferKey` sits in.
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LiveDeviceTest|FullyQualifiedName~LivePGSQLDeviceTest"` — 11 skipped with no server configured; with `DATAPHOR_TEST_PGSQL` against the 16.2 cluster, 7 passed and the corpus case a recorded known failure; with `DATAPHOR_TEST_MSSQL` against LocalDB, 2 passed and the corpus case its own recorded known failure.
