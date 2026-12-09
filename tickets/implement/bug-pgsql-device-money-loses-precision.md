description: A money amount with more than two decimal places - a unit price, a tax rate - is silently rounded when it is stored in a PostgreSQL database, and the rounded amount is what comes back. Store the amount in a column that holds it, and send it to the server without rounding it first.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLTypes.cs, libraries/PGSQLDevice/Source/SystemCatalog.d4, tests/goldens/devices/PGSQL/Table.AllTypes.sql, tests/goldens/devices/PGSQL/Table.Employee.sql, tests/goldens/devices/PGSQL/Table.Ledger.sql, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/migration-notes/devices-and-connections.md, docs/users-guide/dataphor-service.md
difficulty: medium
repro: verified
----
## What is wrong

A D4 `Money` value carries more than two decimal places. On a PostgreSQL device it does not survive being stored: the amount is rounded to two places on the way in, and the rounded amount is what every later read returns. Nothing is reported.

Reproduced end to end through the engine against a live server (PostgreSQL 16.2, `lc_monetary = English_United States.1252`, a throwaway cluster from the installed binaries on port 15432), with a table holding a `Money` column and a `Decimal` column side by side:

```
insert table { row { 1 ID, $0.128 Amount, 0.128 Rate } } into ProbeMoney;
-- read back: money as decimal: 0.13 | equals $0.128: false | decimal column: 0.128
```

and in the database itself:

```
 Amount |    Rate
--------+------------
  $0.13 | 0.12800000
```

So the `Decimal` column in the same row keeps the value and the `Money` column does not.

## Where the rounding happens - two sites, not one

The obvious site is the column type: the device declares a D4 `Money` column as PostgreSQL's `money` (`PostgreSQLMoney.InternalNativeDomainName`), and `money` holds exactly two decimal places, fixed by the server's `lc_monetary`. `select 0.128::money` is `$0.13` on 16.2, and the ticket that filed this measured the same on 13, 14, 16 and 18.

The second site is the parameter, and it is the one that makes a one-line fix fail. `PostgreSQLMoney.GetSQLType` returns `SQLMoneyType`, which `PostgreSQLCommand.PrepareParameters` turns into `NpgsqlDbType.Money`, and the driver rounds a decimal to two places when it writes a money parameter. Measured: with **only** the column type changed to `decimal(28, 8)`, the column really is `numeric(28,8)` in the database and the stored value is still `0.13000000`. Both have to change together.

With both changed - `InternalNativeDomainName` returning `"decimal(28, 8)"` and `GetSQLType` returning `new SQLNumericType(28, 8)` - the same probe gives:

```
read back as decimal: 0.128 | equals $0.128: true
 ID |    Amount
----+---------------
  1 |    0.12800000
  2 | 1000.50000000
```

and a restriction (`FixMoney where Amount > $0.5`), a key lookup (`FixMoney[1]`) and arithmetic (`Amount + $1.001`) all still work. `decimal(28, 8)` is what this device already declares for a D4 `Decimal`, so the two D4 types end up on the same PostgreSQL type, which `tests/goldens/devices/PGSQL/Table.AllTypes.sql` will show.

The measurement route was a patched copy of `AlphoraPGSQLDevice.dll` built in a scratch worktree at HEAD and dropped into a copy of the runtime library layout, driven with `dataphor d4 run --in-process`. Nothing in the tree was changed.

## Why no test catches it today

The device-coverage corpus has a case for exactly this value: the `System.Money` case of sequence 102 inserts `$0.128` into a one-column table and raises unless the value read back equals `$0.128`. Run on its own against a live PostgreSQL server at HEAD it **succeeds**, with `$0.13` sitting in the column (measured; the case is id 694 in a freshly built catalog - the ids are assigned when `InsertDeviceCase` runs and drift from the `/*<n>ID, */` comments in that script).

It succeeds because the comparison is pushed into the server, where both sides are `money`: the literal is rounded by the same cast that rounded the column, and `$0.13 = $0.13`. The corpus can only see a loss that is asymmetric. Pull the value into the engine first and the loss is plain - `var LRow := ProbeMoney[1]; LRow.Amount = $0.128` is false - which is what the new test below has to do.

The whole live fixture at HEAD agrees: `dotnet test tests/DAE.Server.Tests --filter "FullyQualifiedName~LivePGSQLDeviceTest"` against the same server reports only the eight known `System.Time` failures and nothing about `Money`.

## What this costs an existing deployment

Every `Money` column a PostgreSQL device has already created is a `money` column, and after this change the device sends `numeric` parameters for it. Measured at the SQL level against 16.2:

- **Writing still works.** `insert into t values (0.128::numeric)` into a `money` column is accepted - PostgreSQL has an assignment cast - and goes on rounding, as it does today.
- **Comparing fails, loudly.** `select ... where "Amount" > 0.1::numeric` on a `money` column is `ERROR: operator does not exist: money > numeric`. PostgreSQL has no operator between the two types in either direction. So a restriction, a join, a key lookup, and any update or delete keyed on such a column fails outright with a clear server error rather than returning a wrong answer. Nothing goes quiet, and nothing is corrupted.
- **The migration is one statement per column and keeps the data.** `alter table "T" alter column "Amount" type numeric(28,8) using "Amount"::numeric` succeeded and preserved the stored values (already-rounded ones stay rounded, of course - what was lost was lost when it was written).

A per-column escape hatch is possible but not recommended: `GetSQLType` is handed the column's metadata, so it could return `SQLMoneyType` where the column carries `Storage.DomainName = "money"` and keep such a column on the old type in both the DDL and the parameter. It is extra machinery keyed off free text, for a case the one `alter table` above covers; mention it in the migration note only if the note's reviewer asks for it.

The precedent for the shape of this change is the SQL Server device's text columns (`varchar` to `nvarchar`), whose migration-notes entry on `docs/migration-notes/devices-and-connections.md` is the model: the device's own type maps are catalog data, existing tables are untouched, and the new column type arrives with a catalog rebuild from the application's scripts.

## The translation strings in SystemCatalog.d4

Five `Storage.TranslationString` tags over `System.Money` name `money` or depend on it. What each does today, what it would do over a `numeric(28,8)` column, and what the engine itself does - all measured:

| Line | Operator | Today's translation | Today's result for `$0.128` | Over `numeric` | Engine's own answer |
|---|---|---|---|---|---|
| 74 | `Money.AsString(String)` (string to money) | `({0})::money` | rounds; accepts `$1,234.57` | n/a | keeps `1234.567`, also accepts `$1,234.57` |
| 75 | `Money.ReadAsString(Money)` | `({0})::varchar` | `$0.13` | `0.12800000` | `AsString` gives `0.13` |
| 76 | `Money.WriteAsString(Money, String)` | `({1})::money` | rounds | n/a | as line 74 |
| 235 | `ToInteger(Money)` | `Round({0}, 0)::int` | **fails**: `function round(money, integer) does not exist` | works, `2` from `1.5` | works |
| 530 | `Round(Money)` | `Round({0}, 2)` | **fails**, same reason | works | works |
| 610 | `ToString(Money)` | `({0})::varchar` | `$0.13`, `$1,000.50`, `($1,234.57)` | `0.12800000` | identical to today's: `$0.13`, `$1,000.50`, `($1,234.57)` |

Three consequences for the implementer:

- Lines 235 and 530 start working, free. They are broken today for any `Money` expression the device pushes down that uses them.
- Lines 75 and 610 must keep producing the text they produce today, or a pushed-down `ToString` stops agreeing with the engine's - which it agrees with exactly at present, parenthesised negatives and thousands separators included, because that formatting is `lc_monetary`'s. Casting through money for the rendering only does that: `(({0})::money)::varchar` gives `$0.13` from a `numeric(28,8)` (measured). Rounding for a string is what the engine does too, so nothing is lost by it.
- Lines 74 and 76 are the string-to-money direction, and there is no single cast that both keeps the precision and parses `$1,234.57`: `::decimal(28, 8)` keeps `1234.567` and rejects the currency-formatted string, `::money::decimal(28, 8)` keeps the parsing and keeps today's rounding on this one path. Take `::decimal(28, 8)`, because the string this operator is given is normally the engine's own `AsString` output, which is plain digits - and say so in a comment, because it is the one place where this change narrows what the device accepts.

## UseParametersForLiterals

`PostgreSQLMoney` sets `UseParametersForLiterals`, added by `device-pgsql-port` because PostgreSQL has no `money`/`numeric` comparison operator, so a `Money` literal written into the generated SQL made the whole statement fail. On a `numeric` column that reason is gone: with the flag patched out as well, a restriction and a key lookup both work against the patched device and the inserted value still keeps its precision (measured - inserts use parameters regardless of this flag).

Keep the flag, and rewrite the comment to say that the operator-does-not-exist reason no longer applies and the parameter is kept anyway: dropping it would move `tests/goldens/devices/PGSQL/Query.Restrict.Comparison.sql` and `Query.Extend.sql` back to literal text for no behavioural gain, and the device parameterizes everything else. If review prefers the smaller class - no flag where none is needed - dropping it is safe and the two goldens move; say which was done either way.

Leave `PostgreSQLCommand`'s `SQLMoneyType` branch alone. After this change nothing in the repository returns `SQLMoneyType` for a PostgreSQL device, but the branch costs nothing and a custom C# extension deriving its own scalar type can still produce one.

## Tests

One new case in `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs`, beside the cases that already run against a real server there: create a table with a `Money` column on the device, insert a value with three decimal places, read the row back **into the engine** and assert the value equals the one written. It is the reproduction of this bug at the lowest layer that can see it - the corpus cannot, for the reason above - and the fixture already holds this kind of case (`TheDeviceRoundTripsAByteArrayColumn`, `TheDeviceReconcilesAColumnWithNoDeclaredLength`), so it is not a second oracle beside the corpus.

It will run in CI: `.github/workflows/build.yml` starts the image's `postgresql-x64-14` service and sets `DATAPHOR_TEST_PGSQL`, so the live PostgreSQL passes are not skipped there. Locally they need that variable set, and a cluster from the installed PostgreSQL binaries on a spare port answers.

Do not add a corpus case and do not edit one: there is no reference runtime for those scripts, and the existing `Money` case is correct D4 that this device will simply start passing honestly.

The three table goldens move (`money` to `decimal(28, 8)` in `Table.AllTypes.sql`, `Table.Employee.sql`, `Table.Ledger.sql`); regenerate with `DATAPHOR_UPDATE_DEVICE_GOLDENS=1` and read the diff rather than trusting it.

## Documentation

- A migration-notes entry on `docs/migration-notes/devices-and-connections.md`, with a `Look for` cell naming the literal strings an application or a deployment script would contain: `money`, `PostgreSQLDevice.PostgreSQLMoney`, `Storage.DomainName`. Say what changed, that existing tables are untouched and that an existing `money` column must be altered (give the statement), and that the failure before that alter is a clear server error rather than a wrong answer. Run `python tools/docs-migration-notes/check_notes.py` afterwards.
- Two existing entries on that page tell an application to avoid a `Money` column with more than two decimal places on a PostgreSQL device (the `PGSQLDevice` ships-again entry and the Npgsql-move entry). Both need amending in the same commit, or they go on advising against the thing that now works.
- `docs/users-guide/dataphor-service.md` says the same thing in its PostgreSQL section ("a `Money` column holds only two decimal places ... Use a `Decimal` column for those") and lists it under what still fails. Replace that advice with what is true after the change.

## Siblings

`bug-pgsql-device-boolean-column-is-an-integer` and `bug-pgsql-device-time-is-timestamp` are the same shape of change on the same device - a native column type this device has been creating for years - and both move `tests/goldens/devices/PGSQL/Table.AllTypes.sql`. No ordering is implied: the three are separate registrations and separate scalar-type classes. Expect a golden conflict if two of them land close together, and regenerate rather than hand-merging. The boolean ticket's point stands and is worth repeating in the migration note: a deployment would rather absorb one change of column type than three, so word the entry so that a reader altering columns does it once.

## TODO

- Change `PostgreSQLMoney.InternalNativeDomainName` to return `"decimal(28, 8)"` and `PostgreSQLMoney.GetSQLType` to return `new SQLNumericType(28, 8)`, in `libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLTypes.cs`. Replace the class's comment: record that the column was `money`, that `money` holds two decimal places, that the parameter had to move with the column because the driver rounds a money parameter, and what still happens to a column a deployment has not altered.
- Keep `UseParametersForLiterals` and rewrite its comment, or drop it and regenerate `Query.Restrict.Comparison.sql` and `Query.Extend.sql`; say which in the handoff.
- Update the five `System.Money` translation strings in `libraries/PGSQLDevice/Source/SystemCatalog.d4` as the table above says: `::money` to `::decimal(28, 8)` on lines 74 and 76, `::varchar` to `::money::varchar` on lines 75 and 610, lines 235 and 530 unchanged (they come right on their own).
- Add the round-trip case to `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs` and run it against a live server; name the filter used in the handoff.
- Regenerate the PostgreSQL device goldens with `DATAPHOR_UPDATE_DEVICE_GOLDENS=1` and check the diff is only the three `money` columns (plus the two query goldens if the flag was dropped).
- Add the migration-notes entry, amend the two entries that advise against multi-decimal `Money`, and update the user's guide section; run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`.
- Build, then run the targeted tests: the new live case, `PGSQLDeviceTranslationGoldenTests`, and `DeviceColumnTypeMappingTests` (which pins `money` and `smallmoney` reconciling to `System.Money` - unchanged by this work, since an adopted `money` column is still read as a D4 `Money`).
