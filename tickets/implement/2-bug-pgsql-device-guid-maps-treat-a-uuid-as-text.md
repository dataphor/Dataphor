description: The PostgreSQL support stores a Dataphor unique identifier in the database's own identifier type, but the operations that turn one into text were written as though it were stored as a string, so three of them fail outright - two with an error from the database and one with an error from inside Dataphor.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLTypes.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/migration-notes/devices-and-connections.md, tools/docs-migration-notes/pages.tsv
difficulty: medium
repro: verified
----
## What is wrong

A D4 `Guid` column on a PostgreSQL device is a PostgreSQL `uuid`: `PostgreSQLGuid` in `libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLTypes.cs` declares `uuid` as the native domain, hands the driver a `System.Guid` and takes one back. Three of the operator maps registered over that type in `libraries/PGSQLDevice/Source/SystemCatalog.d4` assume the native value is text instead, and each fails. The shared SQL-device `SQLGuid` (in `libraries/SQLDevice/Source/SQLTypes.cs`) is the type they were written for - it declares `char(36)` and converts through `string` - which is where the assumption comes from.

Measured 2026-12-11 against PostgreSQL 16.2 with a live device, one check per statement:

| Map | Today | What happens | Corpus check |
|---|---|---|---|
| `System.Guid.ReadValue(Guid)`, `class "SQLDevice.SQLScalarReadAccessor"` (line 232) | emits the column unchanged, so a `uuid` is returned where the plan's result column is a `String` | *Unable to cast object of type 'System.Guid' to type 'System.String'* - raised inside the engine when the row is read | 227 |
| `System.ToString(System.Guid)`, `Storage.TranslationString = "lower({0})::varchar"` (line 660) | `lower()` is applied to the `uuid` before the cast | *42883: function lower(uuid) does not exist* - raised by the server, which on PostgreSQL also fails the transaction | 993 |
| `System.NameFromGuid(System.Guid)`, `"('Object_' || Replace(Lower({0}), '-', '_'))"` (line 235) | same shape, same `Lower()` over a `uuid` | *42883: function lower(uuid) does not exist* | 717 |

`System.Guid.AsString` (line 234, `"({0})"`) has the same latent defect as `ReadValue` - it emits the column unchanged where a `String` is expected - and no corpus check reaches it today. Fix it in the same pass; it is the same site and the same mistake.

What the engine returns for the same expressions, measured over a literal `Guid("1d00f663-1111-2222-3333-444455556666")`: `ReadValue` and `ToString` both give `1d00f663-1111-2222-3333-444455556666` (lower case, hyphens, no braces), and `NameFromGuid` gives `Object_1d00f663_1111_2222_3333_444455556666`. A PostgreSQL `uuid` already renders in exactly that lower-case hyphenated form when cast to `varchar`, so the corrected maps are casts, with `lower()` either applied after the cast or dropped as redundant - measure which, rather than assuming the server's rendering.

## What will still fail afterwards

Check 717's recorded expectation is `12345678_91ab_cdef_abcd_0123456789ab` - the underscored form **without** the `Object_` prefix - and the engine's `NameFromGuid` prefixes it. So that check stays failing after the map is corrected, because its expectation disagrees with the engine rather than with this device; `tickets/blocked/device-corpus-expectations-the-engine-contradicts` owns that ruling. Correct the map to the engine's answer anyway and do not edit the expectation. Checks 227 and 993 should flip to passing.

## Reproducing it

Same route as `1-bug-pgsql-device-renders-dates-and-amounts-as-wrong-text`: a scratch PostgreSQL cluster from the installed binaries, a copy of `artifacts/layout/debug/Libraries`, and `dataphor.exe d4 run --in-process` over it with a `PostgreSQLDevice.PostgreSQLDevice` device. Then `create table G1 in Probe { I : Integer, G : Guid, key { I } }`, insert one row, and read `ScriptData('G1 add { ReadValue(G) R } over { R }')`, `ScriptData('G1 add { ToString(G) R } over { R }')` and `ScriptData('G1 add { NameFromGuid(G) R } over { R }')` out through a closing `raise Error(...)`. Put each in its own script run or expect the two server-side failures to take the transaction with them, which is `bug-a-nested-transaction-is-not-reflected-at-the-database`'s subject and not this ticket's.

## TODO

- Correct the four maps - `Guid.ReadValue`, `Guid.AsString`, `ToString(Guid)` and `NameFromGuid(Guid)` - so each renders the `uuid` as the text the engine renders, measuring each corrected expression against a live cluster.
- Check the rest of the `System.Guid` block in the same script for the same assumption while you are there: the selector `System.Guid(System.String)` and `Guid.WriteValue`, which go the other way (text in, `uuid` out), and the `iEqual`/`iCompare`/`iLess`/`iGreater` family over `Guid`, which compare `uuid`s and are a different subject - `tickets/blocked/device-pushdown-comparison-and-order-semantics` records that a `Guid` order pushed into a server is not necessarily D4's order, measured on SQL Server. Report what you found; do not widen this ticket into that one.
- Add a case to `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs` that writes a `Guid` column on the device and compares the text the server returns for each of the four maps with the text the engine returns for the same value as a literal - the same shape as the rendering case this ticket's sibling adds, and for the same reason: the expectation is read from the engine rather than asserted in C#.
- Run the corpus against a live cluster, record the new roll-up, and re-point the fixture's record of what is left. There is no `KnownFailureFamilies` entry for the Guid family today, so 717 needs one naming `device-corpus-expectations-the-engine-contradicts`.
- Add a migration-notes entry with `NameFromGuid`, `ToString`, `ReadValue`, `AsString` and `uuid` in its `Look for` cell, plus the catalog-rebuild instruction. The parent page `docs/migration-notes/devices-and-connections.md` is full at exactly 4,000 of 4,000 words (measured 2026-12-11), so a child page has to be cut first - see the same TODO item in the sibling ticket for the mechanics, and coordinate with it rather than cutting twice.
