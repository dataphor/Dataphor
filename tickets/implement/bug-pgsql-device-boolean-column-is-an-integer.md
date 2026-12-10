description: A table that already exists in a PostgreSQL database and has a true/false column can be listed from Dataphor and nothing more - every attempt to write to that column, search on it, join on it or total it fails against the database. Stop taking the column at all and report that it was left out, which is what this support already does for the other column types it cannot handle.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/DeviceColumnTypeMappingTests.cs, docs/architecture/devices.md, docs/migration-notes/devices-and-connections/adopting-an-existing-schema.md, docs/modernization-plan.md
repro: verified
difficulty: medium
----
## What is wrong

The PostgreSQL device's two answers about a server's `boolean` column disagree.

Asked whether to take a column a PostgreSQL server reports as `boolean`, the device says yes and maps it to the D4 type `System.Boolean` (`ShouldIncludeColumn` and `FindScalarType` in `PostgreSQLDevice.cs`). But `System.Boolean` on this device is registered as `SQLDevice.SQLBoolean` (`libraries/PGSQLDevice/Source/SystemCatalog.d4`, first entry), whose native type is `integer`. So the device adopts a `boolean` column and then writes and compares it as an integer, and PostgreSQL has no implicit conversion between the two.

**Measured, not inferred.** A local PostgreSQL 16.2 cluster, a device created in-process over it (`mode = { command }`, master = device), and the table created on the server directly rather than through the device:

```sql
create table flags (id integer not null primary key, ok boolean not null);
insert into flags values (1, true), (2, false);
```

`Reconcile('<device>', 'flags')` reports no error and produces `table { id : System.Integer, ok : System.Boolean }`, `key { .id }`. Twelve operations through D4 against that table variable, each in its own process:

| Operation | Result today |
|---|---|
| read the table | works - `row { 1 id, true ok }`, `row { 2 id, false ok }` |
| `order by { ok }` | works |
| `where ok` | `42883: operator does not exist: boolean = integer` |
| `where ok = true` | same |
| `where not(ok)` | same |
| `add { ok.ToString() }` | same |
| `add { ok.ToShort() }` | same |
| `add { ok.ToInteger() }` | same |
| join on the column | same |
| `group add { Any(ok), All(ok) }` | `42883: function max(boolean) does not exist` |
| insert a row | `42804: column "ok" is of type boolean but expression is of type integer` |
| update the column | same |

Ten of the twelve fail. The read works because `SQLBoolean.ToScalar` calls `Convert.ToBoolean` and takes a real boolean happily, and the order-by works because the column reference goes into the `order by` clause unwrapped.

The generated SQL says exactly where it comes from. For `where ok`:

```sql
select "T1"."id" as "id", "T1"."ok" as "ok" from "public"."flags" as "T1" where ("T1"."ok" = 1)
```

That `= 1` is not written by this device. The shared SQL device layer (`libraries/SQLDevice/Source/SQLDevice.cs`) represents a D4 `Boolean` as the integer 0 or 1 in the SQL it generates, in both directions and at about a dozen places, and a D4 `Boolean` used as a truth value becomes `<value> = 1`. Every one of the eight read-path failures above is that one expression; the two write failures are the integer parameter the same representation binds.

This is reconciliation-only. A table the device **creates** for a D4 `Boolean` column gets an `integer` column - `tests/goldens/devices/PGSQL/Table.AllTypes.sql` has `"Flag" integer not null` - and everything about such a column works. All twelve operations above were re-run against a device-created `{ K : Integer, Flag : Boolean }` table on the same server and all twelve passed. That is why the device-coverage corpus, whose tables the device creates itself, passes its Boolean cases while this defect sits beside it unseen. It bites only a deployment that points a device at a schema it did not create.

## Why this is the fix, and not the other one

The fix ticket recommended registering the device's own `PostgreSQLDevice.PostgreSQLBoolean` class, which declares the native type `boolean` and sits commented out in `SystemCatalog.d4` right below the live registration. Two things rule that out for this ticket.

**It is already a settled decision that the column stays `integer`.** `docs/architecture/devices.md` records it: *"The PostgreSQL catalog store declares its own boolean columns `boolean`, which looks like a disagreement and is not: a store's catalog is created by the store and a device's tables are an application's, so the device's column type is a compatibility surface and the `integer` column stays. `PostgreSQLBoolean` is therefore unreachable code kept for a deployment that maps `System.Boolean` to it by hand."* That decision is right about the column the device creates and simply silent about the column the device adopts, which is the half this defect lives in. Closing the gap the recorded decision left open is this ticket; revisiting the decision is not.

**And on its own it makes the device worse, which was measured.** The swap was built and run: `git worktree` at HEAD, the one type class changed to `PostgreSQLDevice.PostgreSQLBoolean`, `libraries/PGSQLDevice/Source/DAEDevicePGSQL.csproj` rebuilt, the single assembly dropped into a copied library folder with its own instance directory and its own database on the same cluster. Result:

- Of the ten failures above, **two** are fixed - the insert and the update, which now bind a real boolean parameter.
- The **eight read-path failures are unchanged**, character for character, because `"T1"."ok" = 1` comes from the shared layer and not from the type class.
- A **device-created** `Boolean` column, which passes all twelve operations today, regresses: its column is created `boolean` instead of `integer`, and restriction, `Any`/`All` and `ToString` on it then fail the same way.

So the one-line registration trades two failures on adopted tables for three new failures on every table the device makes. Making it actually work needs a device seam in the shared layer plus four translation arms in this device's catalog; that is filed as `tickets/backlog/feat-pgsql-device-native-boolean-columns`, which carries the whole site list and the verified replacement SQL.

## What to do instead

Stop taking the column. `boolean` comes out of `ShouldIncludeColumn` and its arm comes out of `FindScalarType`, and the device then does with a `boolean` column exactly what it already does with `timestamp with time zone` and `time with time zone`: leaves it out, logs it, and records it on the reconciled table variable.

**That mechanism was measured too**, on the unpatched device, so the fix's premise is not an assumption. A server-side `create table tz (id integer not null primary key, "when" timestamp with time zone, note varchar(10))` reconciles with no error reported, and `Script` on the result gives a working table variable without the excluded column and with the exclusion recorded on it:

```
create table .PGSQLDevice.public.tz in PGSQLDevice.LivePG { id : System.Integer ..., note : System.String nil ... }
	static Storage.ExcludedColumns = "when timestamp with time zone"
```

Reading it returns `row { 1 id, 'x' note }`. So after this change a table with a `boolean` column adopts, its other columns work, and the column that cannot be written is named in a tag and in the server log instead of becoming a column that fails the first time a user filters on it.

**What this costs, stated plainly.** Today such a column can be *read*. After this change it cannot be read either - it is not there. That is the deliberate trade: a column that supports one of twelve operations is a trap in a platform whose Frontend derives forms from the schema and whose engine pushes restrictions down, and the device's established answer for a type it cannot fully support is to exclude and report. A deployment that needs the flag has the remedy the migration notes already give for an unmapped type: expose the column through a PostgreSQL view that casts it (`select id, ok::integer as ok from flags`) and point the device at the view. Say this in the migration-notes entry, because it is the one thing a deployment hitting it needs to know.

## Tests

The project's testing rule buys the reproduction. `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs` already has everything needed: `ReconcileOneTable`, `FindReconciledTableVar`, `DropTheTable`, and the `SQLDevice.SQLExecute` route for creating a table on the server rather than through the device - `TheDeviceReconcilesAColumnWithNoDeclaredLength` is the worked example to copy.

One case: a table created on the server with an `integer` key and a `boolean` column reconciles with no error reported, the table variable exists, it does **not** have the boolean column, its other columns do adopt, and `Storage.ExcludedColumns` names the column and its native type. Assert on the tag's content, not just its presence - the tag is what tells a deployment which column went missing and why, and an exclusion that reports the wrong name is the defect this case is really guarding.

`tests/DAE.Server.Tests/DeviceColumnTypeMappingTests.cs` records today's answer deliberately, so this ticket has to change it deliberately: the PGSQL row `ColumnTypeCase.Mapped("boolean", "System.Boolean")` becomes an excluded case, and the `<para>` in its `<remarks>` that currently explains the defect and names this ticket is rewritten to say what the device now does and why - the created column is `integer` by the recorded decision in `docs/architecture/devices.md`, a server's `boolean` cannot be written or compared through an integer map, so the column is excluded, and `feat-pgsql-device-native-boolean-columns` is where taking it would come from. Check how the fixture spells an excluded case before writing it; the two `with time zone` types are already in there as the pattern.

No golden moves: `ShouldIncludeColumn` and `FindScalarType` are reconciliation, and the translation goldens come from tables the test fixtures declare in D4.

Targeted test commands for this stage, per the project rules - the fixtures this ticket touches and the PostgreSQL neighbours a device-library change could disturb, and nothing wider:

```
dotnet build Dataphor.slnx
DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=15432;Username=postgres;Password=' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LivePGSQLDeviceTest|FullyQualifiedName~DeviceColumnTypeMappingTests"
```

A PostgreSQL server is reachable on this machine without Docker: `initdb` a trust-authentication cluster from the binaries in `C:\Program Files\PostgreSQL\16\bin` on a spare port, which takes about ten seconds. Do not skip the live half - it is the only pass that reaches this code.

## Documentation

Three places, in the same commit.

- **`docs/migration-notes/devices-and-connections/adopting-an-existing-schema.md`** - an entry for the behaviour change, with a `Look for` cell naming what an application would contain if it is affected. A deployment cannot grep for this in its own files, so this is a `nothing literal - <how to tell instead>` cell: the way to tell is a PostgreSQL table with a `boolean` column that a Dataphor device adopts. Give the view remedy here. Run `python tools/docs-migration-notes/check_notes.py` afterwards.
- **`docs/architecture/devices.md`** - the sentence quoted above says `PostgreSQLBoolean` is unreachable code and stops there. Extend it to say that the adopted column is excluded for the same reason the created column is `integer`, and that `feat-pgsql-device-native-boolean-columns` is where a native `boolean` representation would come from. The page is under the 1,500-word cap with room; run `python tools/docs-size-check/check_size.py` after editing it.
- **`docs/modernization-plan.md#ws7-devices-and-libraries`** - this is the ticket's anchor and the document an agent reads first. If its WS7 text lists this as an open question about the device's representation, settle it there in the same commit. The review of `bug-pgsql-device-time-is-timestamp` had to fix exactly this omission after the fact; do not repeat it.

## TODO

- Remove the `case "boolean":` arm from `ShouldIncludeColumn` in `libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs`, and fold it into the deliberately-absent comment that already explains the two `with time zone` exclusions: say that the device's `System.Boolean` is `SQLDevice.SQLBoolean` with native type `integer`, that PostgreSQL will not convert between `boolean` and `integer`, and name `feat-pgsql-device-native-boolean-columns`.
- Remove the `case "boolean": return plan.DataTypes.SystemBoolean;` arm from `FindScalarType` in the same file. Check whether that method has its own comment about absent arms and keep the two consistent.
- Re-read the comment's last paragraph, which lists which of the names in `ShouldIncludeColumn` a PostgreSQL server can actually report and names `boolean` first; correct that list.
- Add the reconciliation case to `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs`, modelled on `TheDeviceReconcilesAColumnWithNoDeclaredLength`, asserting the exclusion tag's content.
- Change the `boolean` row in `PGSQLCases` in `tests/DAE.Server.Tests/DeviceColumnTypeMappingTests.cs` to an excluded case and rewrite the `<para>` that names this ticket.
- Build, then run the two filters above against a live cluster, and name them in the handoff.
- Add the migration-notes entry; update `docs/architecture/devices.md` and the WS7 section of `docs/modernization-plan.md`; run `check_notes.py` and `check_size.py`.
- Preserve each touched file's line endings and byte-order-mark state. `PostgreSQLDevice.cs` and `LivePGSQLDeviceTest.cs` have a byte-order mark.
