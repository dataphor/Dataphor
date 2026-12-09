description: A money amount with more than two decimal places is no longer rounded when it is stored in a PostgreSQL database. The column it goes into, and the value sent to the server, both changed to a type that holds it.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLTypes.cs, libraries/PGSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLConnection/Source/PostgreSQLCommand.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/goldens/devices/PGSQL/Table.AllTypes.sql, tests/goldens/devices/PGSQL/Table.Employee.sql, tests/goldens/devices/PGSQL/Table.Ledger.sql, tests/goldens/devices/PGSQL/DML.Insert.sql, docs/migration-notes/devices-and-connections/column-types-a-device-declares.md, docs/migration-notes/devices-and-connections.md, docs/users-guide/dataphor-service.md, docs/modernization-plan.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md
difficulty: medium
repro: verified
----
## What was done

A D4 `Money` column on a PostgreSQL device was PostgreSQL's own `money`, which holds exactly two decimal places, and the value was sent as an `NpgsqlDbType.Money` parameter, which the driver rounds to two. Both ends are `decimal(28, 8)` now - the same PostgreSQL type this device already gives a D4 `Decimal` - so `$0.128` survives being stored and read back.

Two code sites, as the ticket said, and they had to move together:

- **The column.** `PostgreSQLMoney.InternalNativeDomainName` returns `"decimal(28, 8)"`, and the class's summary comment says so. The constructor's comment records what the column used to be, why `money` lost the value, why the parameter had to move with it, and what happens to a column a deployment has not altered.
- **The parameter.** `PostgreSQLMoney.GetSQLType` returns `new SQLNumericType(28, 8)`. `PostgreSQLCommand`'s `SQLMoneyType` branch is untouched and carries a new `NOTE:` saying that nothing in this repository returns `SQLMoneyType` for this device any more and that the branch stays for a custom C# extension whose own scalar type produces one.

`UseParametersForLiterals` was **kept**, and its comment rewritten: the reason it was set - PostgreSQL has no `money`/`numeric` comparison operator, so a `Money` literal written into the generated SQL failed the whole statement - no longer applies over a `decimal` column, and that was measured (a restriction and a key lookup both work with the flag patched out). It stays because this device parameterizes everything else and dropping it would only move `Query.Restrict.Comparison.sql` and `Query.Extend.sql` back to literal text. **Review may prefer the smaller class - no flag where none is needed - and dropping it is safe; those two goldens then move.**

Four of the five `System.Money` translation strings in `SystemCatalog.d4` changed; lines 235 and 530 (`ToInteger(Money)` and `Round(Money)`) are deliberately unchanged and now work on their own. Two comment blocks and one `NOTE:` at those sites say why each cast is the cast it is, because the shape is easy to "fix" wrongly in either direction.

| Operator | Was | Is |
|---|---|---|
| `Money.AsString` (string to money) | `({0})::money` | `({0})::decimal(28, 8)` |
| `Money.ReadAsString` | `({0})::varchar` | `({0})::money::varchar` |
| `Money.WriteAsString` | `({1})::money` | `({1})::decimal(28, 8)` |
| `ToInteger(Money)` | `Round({0}, 0)::int` | unchanged - starts working |
| `Round(Money)` | `Round({0}, 2)` | unchanged - starts working |
| `ToString(Money)` | `({0})::varchar` | `({0})::money::varchar` |

The cast *through* `money` in the two money-to-string maps is the rendering, not the storage: it is what makes the text `lc_monetary`'s, which is exactly what the engine's own conversion produces. Dropping it would give `0.12800000` where the engine gives `0.13`.

## What was measured, and how

Everything below is on a throwaway PostgreSQL 16.2 cluster started from the installed binaries on port 15432, `lc_monetary = English_United States.1252`. The cluster has been stopped.

**At the SQL level**, confirming the ticket's findings rather than taking them on trust:

- `select 0.128::money` is `$0.13`.
- A `money` column accepts a `numeric` insert and goes on rounding; `select ... where "Amount" > 0.1::numeric` over one is `ERROR: operator does not exist: money > numeric`.
- `alter table probe alter column "Amount" type numeric(28,8) using "Amount"::numeric` succeeds and keeps the stored values.
- `round(0.128::money, 2)` and `round(1.5::money, 0)::int` are both *function round(money, integer) does not exist*, which is why the two maps above were broken.
- `((0.128::decimal(28,8))::money)::varchar` is `$0.13`; `(0.128::decimal(28,8))::varchar` is `0.12800000`.
- `('1234.567')::decimal(28, 8)` keeps `1234.56700000`; `('$1,234.57')::decimal(28, 8)` is *invalid input syntax for type numeric*. That is the one thing this change narrows, and the comment at the site says so.

**Through the engine**, with `dataphor d4 run --in-process` against a copied library folder and a table created on a real device (`MoneyProbe { ID : Integer, Amount : Money, Rate : Decimal }`):

- The column really is `numeric(28,8)` on the server, and `$0.128`, `$1000.50`, `-$1234.567` are stored as `0.12800000`, `1000.50000000`, `-1234.56700000` - identical to the `Decimal` column in the same row.
- `MoneyProbe[1].Amount = $0.128` is **true**.
- `ToString` agrees exactly between the engine and the device: `$0.13`, `$1,000.50`, `($1,234.57)` either way.
- Pushed-down `Round(Amount)` is `$0.13` and `ToInteger(Amount)` is `1001`, where both used to fail on the server.
- A restriction (`MoneyProbe where Amount > $0.5`) and key lookups work.
- A column carrying `Storage.DomainName = "money"` is still created `money`: the insert is accepted and rounds to `$0.13`, and a restriction over it fails with *operator does not exist: money > numeric*. That is the same behaviour as an un-altered deployment column, and the migration note says it.

## Tests

One new case, which is the reproduction of this bug at the lowest layer that can see it:

| Test | What it verifies |
|---|---|
| `LivePGSQLDeviceTest.TheDeviceRoundTripsAMoneyValueWithThreeDecimalPlaces` | A `Money` column created on the device takes `$0.128` and reads it back as `$0.128`, with the comparison made **in the engine** rather than pushed into the server. It fails at HEAD, where the value comes back as `$0.13`. |

No corpus case was added or edited, as the ticket directed. The existing `System.Money` case of sequence 102 cannot see this loss - it compares the column with a literal of the same type inside the server, so the literal was rounded by the same cast that rounded the column - and it goes on passing, now honestly. Nothing in the `tests/goldens/devices/` corpus or the coverage scripts registers the PostgreSQL device other than the two golden fixtures, so nothing else could be affected.

**Commands run**, all from the repository root:

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~DeviceTranslationGoldenTests|FullyQualifiedName~DeviceColumnTypeMappingTests"
DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=15432;Username=postgres;Password=' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LivePGSQLDeviceTest"
python tools/docs-migration-notes/check_notes.py
python -m unittest discover -s tools/docs-migration-notes
python tools/docs-size-check/check_size.py
python tools/docs-link-check/check_links.py docs
```

Build: 0 errors. The two golden fixtures plus `DeviceColumnTypeMappingTests`: 75 passed (the mapping fixture still pins `money` and `smallmoney` reconciling to `System.Money`, which this work does not change - an adopted `money` column is still read as a D4 `Money`). The live fixture: 7 passed, 1 skipped, the skip being the corpus roll-up, which is a recorded known failure; its roll-up named only the eight `System.Time` cases and nothing about `Money`. The four documentation gates: 0 errors, and the tooling's own 9 tests pass.

## Goldens

Four files moved, not the three the ticket predicted. The fourth is the parameter half of the change and is the evidence that both sites moved:

```
tests/goldens/devices/PGSQL/Table.AllTypes.sql   "Price" money      -> "Price" decimal(28, 8)
tests/goldens/devices/PGSQL/Table.Employee.sql   "Salary" money     -> "Salary" decimal(28, 8)
tests/goldens/devices/PGSQL/Table.Ledger.sql     "Amount" money     -> "Amount" decimal(28, 8)
tests/goldens/devices/PGSQL/DML.Insert.sql       @P2 : Money        -> @P2 : Numeric(28,8)
```

Regenerated with `DATAPHOR_UPDATE_DEVICE_GOLDENS=1` and read line by line; nothing else in the 28 files changed. `Table.AllTypes.sql` now shows `Amount` (a D4 `Decimal`) and `Price` (a D4 `Money`) with the same declared type, which is the point.

## Documentation

**The migration-notes parent page had no room, so it was cut first.** `docs/migration-notes/devices-and-connections.md` stood at 3,860 of its 4,000-word limit, which no entry of this size fits in, so a child page was cut before the append - the same thing `security-admin-password-warning` and `bug-binary-comparison-needs-the-mssql-device` had to do:

- New child `docs/migration-notes/devices-and-connections/column-types-a-device-declares.md`: the column type each device declares when it **creates** a table, and what a table a deployment already has needs as a result. It is the natural home for this change and for the two sibling tickets below, and it is where a reader altering columns should look to do the alters once rather than once per entry.
- The SQL Server Unicode-column entry (699 words) moved onto it, which is the same shape of change and the model the ticket named. Its two positional back-references to the `nvarchar` *parameter* entry, which stays on the parent, now name that entry and link the parent page.
- The new `Money` entry (549 words) was added to the child, with `Look for` naming `money`, `PostgreSQLDevice.PostgreSQLMoney` and `Storage.DomainName`, the `alter table` statement, and the fact that an un-altered column fails loudly rather than answering wrongly.
- The parent is at 3,207 words now. Both indexes (`docs/migration-notes.md`, `docs/README.md`), `tools/docs-migration-notes/pages.tsv` (the moved entry re-keyed and re-pointed, the new one added, three edited entries re-keyed) and `tools/docs-migration-notes/README.md` (the children table, the narrative, the re-measured figures) were updated with it.

The two entries that advised against a multi-decimal `Money` column - the `PGSQLDevice` ships-again entry and the Npgsql-move entry - were amended in the same commit, each now pointing at the child page for what an existing column needs. `docs/users-guide/dataphor-service.md` no longer lists the rounding under what is not proved; it says what is true now, gives the `alter table` statement and links the migration note. The plan's `PGSQLDevice` row in WS7 was amended for the `Money` half of the two representation decisions it records.

One bug met along the way and fixed: `adopting-an-existing-schema.md` carried *"as the Npgsql entry above says"*, a cross-page positional reference left broken when that child was cut. It names the entry and links the parent page now.

## What review should look at

**Judgement calls made here that review may want to reverse.**

- **`UseParametersForLiterals` kept.** Measured safe to drop; dropping it moves `Query.Restrict.Comparison.sql` and `Query.Extend.sql`. Either answer is defensible; say which in the complete ticket.
- **The two money-to-string maps cast through `money`.** That keeps today's text and so keeps a pushed-down `ToString` agreeing exactly with the engine's. The alternative - a plain `::varchar` - returns the stored `0.12800000`, which agrees with neither.
- **The new entry is 549 words**, longer than the record's average and in line with the two entries beside it on the page. Trim it if review thinks it over-explains; what it must keep is the `alter table` statement and the loud-failure fact.
- **The child page's name and scope.** `column-types-a-device-declares.md` was chosen so that the boolean and time siblings have a home and a reader alters columns once. If review prefers a different cut of the parent, the mechanical cost is the four files listed above plus `pages.tsv`.

**Parked, not fixed.** A pushed-down `AsString` over a `Money` column returns `$0.13` where the engine returns `0.13` - D4's `AsString` accessor being the canonical-text one and `ToString` the display one. It is **pre-existing and unchanged** by this work (the same `$0.13` before the change, measured either way), so it was not fixed here. It is recorded as a `NOTE:` at the translation site and as a third arm on `tickets/blocked/device-pushdown-comparison-and-order-semantics.md`, whose open question - does D4 promise that work a device evaluates gives the engine's answer? - covers a conversion as well as a comparison or an order. Do not re-file it as its own ticket.

**Known gaps.**

- **Only PostgreSQL 16.2 was reachable here.** 13, 14 and 18 were not re-measured; the ticket's figures for those come from `device-pgsql-port`'s container runs, and CI runs the live pass against the image's PostgreSQL 14 service, so the new case will report there.
- **The two sibling tickets collide on one golden.** `bug-pgsql-device-boolean-column-is-an-integer` and `bug-pgsql-device-time-is-timestamp` are the same shape of change on the same device, both move `tests/goldens/devices/PGSQL/Table.AllTypes.sql`, and both belong on the new child page. Regenerate the goldens rather than hand-merging.
- **Tripwire, recorded in `tools/docs-migration-notes/README.md`:** `docs/migration-notes/d4-language.md` is now at 3,963 of 4,000 words - 37 short, which no entry fits in - so the next ticket that owes *that* page an entry has to cut a child first.
- **Not mine to fix, for the gardener:** the plan's `PGSQLDevice` row still lists `bug-pgsql-device-identifier-case` and `bug-pgsql-connection-discards-the-error-code` as open findings although both have landed. That cell reads as a record of what `device-pgsql-port` found rather than a live status board, and no ticket has been updating it, so it was left alone beyond the `Money` clause.

**Suggested exercises for review**, in the order they cost least. A live server is one command: `initdb -D <scratch>/pgdata -U postgres --auth=trust -E UTF8` then `pg_ctl -D <scratch>/pgdata -o "-p 15432 -c listen_addresses=127.0.0.1" -l <scratch>/pg.log start`, from `C:\Program Files\PostgreSQL\16\bin`.

- Read the four golden diffs and satisfy yourself the fourth belongs.
- Run the live fixture and the two golden fixtures with the filters above.
- Against a live server, create a table with a `Money` column and a `Decimal` column, write `$0.128` to both and confirm the two read back the same; then confirm a restriction, a key lookup and `Amount + $1.001` all still answer.
- Create a `money` column by hand, point the device at it (reconciliation) and confirm the comparison failure is the clear server error rather than a wrong answer, then run the `alter table` from the migration note and confirm it recovers.
- Compare a pushed-down `ToString(Amount)` with the engine's for a negative amount and one over a thousand; they should be character for character the same.
