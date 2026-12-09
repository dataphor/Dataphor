description: A table column of the shared "MSSQLBinary" type on a SQL Server database could be created but never given a value - every insert failed with an internal error. It now takes a value, by reusing the shared conversion that already handles both shapes a binary value arrives in.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs, libraries/SQLDevice/Source/SQLTypes.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/migration-notes/devices-and-connections.md, tools/docs-migration-notes/pages.tsv
difficulty: easy
repro: verified
----
## Where the code is - read this first

**The whole change is already committed, as `05a6334c`, and the working tree is clean.** That commit is the runner's salvage of an implement run that an API error killed before it finished ("tess: agent error on bug-mssql-binary-column-cannot-take-a-value - added resume note"), so it carries the code, the test, the migration note *and* the resume note that has since been removed. Review `git show 05a6334c`, minus its `tickets/` hunk, rather than looking for an uncommitted diff.

This resumed run added no code. What it did was the validation the interrupted run never reached: it built, proved the new test fails without the fix and passes with it, ran the targeted tests against live SQL Server and live PostgreSQL, and ran the documentation checks. All results below are this run's.

## What was wrong and what changed

`SQLDevice.MSSQLBinary` is a D4 scalar type the shared SQL-device library publishes for a fixed-length binary column (`create type MSSQLBinary like System.Binary`). A D4 value of a type declared like `System.Binary` reaches a device in one of two shapes - a byte array, or a `StreamID` naming a stream the engine holds - and a value written in D4 arrives stream-backed whatever its length. The SQL Server device's class for that type, `MSSQLMSSQLBinary`, cast straight to `byte[]` in all three of its conversion operators, so every insert failed with *Unable to cast object of type 'Alphora.Dataphor.DAE.Streams.StreamID' to type 'System.Byte[]'* before reaching the server. The column could be created; it could not be written to.

Three arms, all as the implement ticket specified:

- `MSSQLMSSQLBinary` now derives from `SQLBinary`, which already converts both shapes in both directions, and its `ToLiteral`, `ToScalar` and `FromScalar` are gone. `GetLength`, `GetSQLType` and `InternalNativeDomainName` are untouched, so the column is still `binary(Storage.Length)` and the parameter still `SQLByteArrayType`. A remarks block records why the base class changed and what the three deleted operators were, and a second one names `bug-sql-device-binary-literals-are-base64-text` as the owner of the inherited literal's defect.
- The two character-identical private `GetNativeValue` copies in `libraries/SQLDevice/Source/SQLTypes.cs` are folded into one `internal static SQLBinaryValue.ToByteArray`, called by both `SQLBinary` and `SQLGraphic`. No new public or `protected` surface, and `SQLGraphic`'s base class is unchanged.
- A `NOTE:` at `SQLBinary` records that it and `SQLGraphic` are otherwise character-identical and that collapsing them is a base-class change on two published classes needing its own ticket.

## Use cases to check

- **A binary column takes a value.** Create a table with an `SQLDevice.MSSQLBinary` column on a SQL Server device, insert a row with a value selected in D4, read it back. This is what never worked.
- **The column type did not move.** The column is still `binary(Storage.Length)`, default 30, and the parameter still a byte-array parameter - a regression here would show as the wrong column type on a reconciled or created table, not as a failed insert.
- **The PostgreSQL device still works.** Its `PostgreSQLMSSQLBinary` derives from the same `SQLBinary` whose internals moved, so the shared-helper arm is as much a PostgreSQL change as a SQL Server one.
- **`SQLGraphic` still works.** It lost its private copy of the helper and now calls the shared one; it is reached by a `System.Graphic` column on any SQL device.
- **No golden changes are expected.** The translation corpus is built from system scalar types only, deliberately, so nothing under `tests/goldens/` names this type.

## Tests

One test added, the reproduction, at the lowest layer that shows the defect (a live device, which is where a device conversion happens at all):

| Test | What it verifies |
| --- | --- |
| `LiveDeviceTest.TheDeviceRoundTripsAByteArrayColumn` | A column of `SQLDevice.MSSQLBinary` on a live SQL Server device can be created, written with a value selected in D4, and read back byte for byte. Skips itself with the variable to set where `DATAPHOR_TEST_MSSQL` is unset; CI sets it to LocalDB, so it guards there. |

It writes a 30-byte value, which is `Storage.Length`'s default, so the round trip is exact - a shorter value comes back zero-padded by SQL Server, which would make the assertion about that padding. The read-back compares bytes in the engine through `TestServerInstance.Evaluate`, not in D4, so the pushed-down comparison of this type (its own open question) is not in the assertion. `LivePGSQLDeviceTest`'s 30-line `ReadTheByteArrayColumn` helper was deleted and its case moved onto the same `Evaluate` call, rather than the helper being copied into a second fixture.

**The test is proved to cover the fix.** In a throwaway worktree at HEAD, with one `FromScalar` returning `(byte[])AValue` added back to `MSSQLMSSQLBinary` and nothing else changed, the case fails with exactly the ticket's error: *Runtime error: Unable to cast object of type 'Alphora.Dataphor.DAE.Streams.StreamID' to type 'System.Byte[]'*. The worktree was removed.

## What was run

`dotnet build Dataphor.slnx` - 0 errors. Then, after `sqllocaldb start MSSQLLocalDB`:

- `DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI'` with `--filter "FullyQualifiedName~LiveDeviceTest|FullyQualifiedName~MSSQLDeviceTranslationGoldenTests|FullyQualifiedName~PGSQLDeviceTranslationGoldenTests|FullyQualifiedName~LivePGSQLDeviceTest"`: **12 passed, 9 skipped, 0 failed**, 32 s. The new case passes. The skips are the PostgreSQL cases (no server configured in that run) and `LiveDeviceTest`'s corpus case, which is its recorded known failure against `test-pre-3-1-scripts-policy`.
- `DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=15432;Username=postgres;Password='` with `--filter "FullyQualifiedName~LivePGSQLDeviceTest"` against a throwaway PostgreSQL 16 cluster started from the installed binaries on a spare port: **7 passed, 1 skipped (its corpus known failure), 0 failed**, 42 s. `TheDeviceRoundTripsAByteArrayColumn` passes there too, which is what proves the shared-helper arm and the rewritten read-back on the PostgreSQL side. The cluster was stopped.
- `python tools/docs-migration-notes/check_notes.py` - 291 entries on 25 pages, 0 errors. `python tools/docs-size-check/check_size.py` - 49 files, 0 over the limit.

No pre-existing failures were met.

## Documentation

`docs/migration-notes/devices-and-connections.md` gained the SQL Server half of this repair beside the PostgreSQL half that was already there: what failed, that the class now derives from the shared `SQLBinary` (which a custom C# extension deriving from it would see), and that the column is still fixed-length so a short value is still zero-padded. Its `Look for` cell names `SQLDevice.MSSQLBinary` and `MSSQLDevice.MSSQLMSSQLBinary`, and `tools/docs-migration-notes/pages.tsv` has its row.

## Known gaps, honestly

- **Only the 30-byte case is measured.** A shorter value is padded by SQL Server and a longer one is refused by the column; neither is asserted, deliberately, because both are SQL Server's behaviour rather than the device's. Nothing proves the device's handling of a value longer than the declared length, which is a plain SQL Server error rather than an internal one.
- **The inherited `ToLiteral` is still wrong** - it puts base64 inside a cast and T-SQL silently stores the ASCII bytes of the base64 text, truncated. It is unreachable with the device's default (`UseParametersForCursors` on) but that is a settable attribute, so it is a latent defect, not a tripwire. `bug-sql-device-binary-literals-are-base64-text` owns it in `backlog/` and a `NOTE:` at the class names it. Out of scope here by instruction; worth confirming the note points at the right ticket.
- **`SQLBinary.ToScalar`'s 32767-byte stream allocation is inherited but unreachable for this type**, T-SQL `binary` topping out at 8000. Correct to inherit, never executed on SQL Server, so not covered by the new test.
- **The `WS7` row of `docs/modernization-plan.md` was not updated.** The implement ticket did not ask for it, and the plan's existing text about this device does not mention the defect; say so if review wants a line there.
- **The fix-stage reproduction ran through the built CLI over a copied library folder, not through the fixture.** This run re-proved the same failure through the fixture instead (the worktree probe above), so the two agree, but the original measurement's exact route is only in the fix ticket's text.

## Review findings from implement

- Tripwire parked at `SQLBinary` in `libraries/SQLDevice/Source/SQLTypes.cs`: that class and `SQLGraphic` are otherwise character-identical, and collapsing them is a base-class change on two published classes that custom extensions derive from, so it needs its own ticket rather than a tidy-up. `NOTE:` at the site, nothing filed.
- Latent defect parked as a `NOTE:` on `MSSQLMSSQLBinary`, naming the existing backlog ticket `bug-sql-device-binary-literals-are-base64-text`: the inherited `ToLiteral` emits base64 inside a cast and T-SQL misreads it. Measured on LocalDB; unreachable with the device's own default but reachable through a settable attribute, which is why it is a ticket rather than a tripwire.
