description: Dataphor stores a true/false value in a PostgreSQL database as the number 1 or 0 rather than as PostgreSQL's own true/false type, which means it cannot use a true/false column in a database it did not create. Teach it to use the real type, which needs a small change to the shared database support so that each kind of database can say how it spells true and false.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/SQLDevice/Source/SQLDevice.cs, libraries/SQLDevice/Source/SQLOperators.cs, libraries/PGSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLTypes.cs, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs, tests/goldens/devices/PGSQL/, tests/DAE.Server.Tests/DeviceColumnTypeMappingTests.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/architecture/devices.md, docs/migration-notes/devices-and-connections/column-types-a-device-declares.md
difficulty: hard
tradeoffs: It changes the column type a PostgreSQL device creates for every D4 Boolean from `integer` to `boolean`, which no existing PostgreSQL deployment's tables have and which `docs/architecture/devices.md` already records a deliberate decision not to do; it edits shared code that the SQL Server device also runs, for a gain only the PostgreSQL device sees; and a deployment that needs a true/false column from a database it did not create can already get one through a PostgreSQL view that casts the column, so a maintainer may reasonably decide the view is the answer and leave both the shared layer and the column type alone.
----
## What this is

Dataphor's shared SQL database support represents a D4 `Boolean` as the integer 0 or 1 in every piece of SQL it generates. That is a reasonable choice for SQL Server, whose `bit` and `int` convert to each other without being asked, and it is the reason the PostgreSQL device declares a `Boolean` column `integer` rather than `boolean`. PostgreSQL converts between `boolean` and `integer` only when told to, so the consequence there is that the device cannot use a `boolean` column at all: `bug-pgsql-device-boolean-column-is-an-integer` closed that hole by having the device refuse such a column and say so, which is honest and loses the column.

This ticket is the other answer: let a device choose its own spelling of true and false, and point the PostgreSQL device at PostgreSQL's own `boolean`. Then a `boolean` column in a database the device did not create becomes an ordinary D4 `Boolean` column that can be written, restricted, joined, converted and aggregated, and a `Boolean` column the device creates becomes a `boolean` column that a person reading the database with `psql` can understand.

## Why it is not a small change, measured

The obvious move - swap the one registration in `libraries/PGSQLDevice/Source/SystemCatalog.d4` from `SQLDevice.SQLBoolean` to the `PostgreSQLDevice.PostgreSQLBoolean` class that already sits commented out below it - was built and run against a live PostgreSQL 16.2 server on 2026-12-09, as a `git worktree` at commit `c92dd714` with only that line changed, the one library project rebuilt, and the single assembly dropped into a copied library folder with its own instance directory and database.

It fixes two things and breaks three. Of the ten operations that fail today on an adopted `boolean` column, the insert and the update start working, because the device then binds a real boolean parameter. The other eight - restriction, restriction against a literal, negation, `ToString`, `ToShort`, `ToInteger`, a join on the column, and `Any`/`All` - fail identically, because the `= 1` in

```sql
select "T1"."id", "T1"."ok" from "public"."flags" as "T1" where ("T1"."ok" = 1)
```

is written by the shared layer, not by the type class. And a `Boolean` column the device *creates*, which passes every one of those operations today because it is an `integer` column, regresses: restriction, `Any`/`All` and `ToString` on it then fail too, and the column is created `boolean` where the goldens say `integer`.

So the registration is the last step of this work, not the first.

## The seam

Two decisions are hard-coded in `libraries/SQLDevice/Source/SQLDevice.cs`, at commit `c92dd714`, and both belong to the device:

- **A stored Boolean value used as a truth value.** Today `<value> = 1`. For a device whose native type is already a SQL boolean, the value *is* the condition and needs no wrapping.
- **A SQL condition used as a Boolean value.** Today `case when <condition> then 1 else 0 end`. For such a device the condition is already the value.

Two virtual methods on `SQLDevice` whose defaults are exactly the text above, so that the SQL Server device's generated SQL does not move by one character, and two overrides on `PostgreSQLDevice` that return their argument unchanged. The sites to route through them, with their line numbers at `c92dd714` - re-find them by shape rather than trusting the numbers:

Value used as a condition (`<value> = 1`): `SQLDevice.cs` 873 and 897 (a Boolean literal and a Boolean parameter in truth context, written `1 = <value>` - note the operand order, which no golden covers), 948 (`TranslateStackColumnReference`, the one all eight read-path failures above come from), 988 and 1021 (`TranslateExtractColumnNode`, its stack path and its sub-select path), 1829 and 1846 (the result of a non-truth-valued operator map and of an aggregate), and 1914, 1927 and 1940 (a condition node and the two conditioned-case nodes).

Condition used as a value (`case when <condition> then 1 else 0 end`): `SQLDevice.cs` 572 (the whole statement, when the plan itself is Boolean-valued), 1015 (`TranslateExtractColumnNode`), 1125 (`TranslateExpression`, the general wrap), and `SQLOperators.cs` 1035 - the `rowexists` column of an outer join, which is a D4 `Boolean` column of the result and today is `case when <key> is null then 0 else 1 end`; pass the negated condition, which moves no golden because no golden has an outer join with a `rowexists` column.

Four other 0/1 pairs in the same two files are **not** this: `SQLDevice.cs` 1078 (the `DAE_TooManyRows` guard), 1222 and `SQLOperators.cs` 261 (constant columns of a dummy table), `SQLOperators.cs` 1480 (`SQLCompare`'s `-1`/`0`/`1`, which is a D4 `Integer`), and `SQLDevice.cs` 4865 (the device cursor's internal deferred-column null flag, read as an int and never a D4 `Boolean`). `SQLOperators.cs` 1160 (`SQLScalarIsSpecialOperator`, which emits `1 = 0`) is already a condition and its operator is marked truth-valued, so the general wrap handles it.

## The PostgreSQL arms

With the seam in place, five entries in `libraries/PGSQLDevice/Source/SystemCatalog.d4` are written for an integer and have to be rewritten for a boolean. Each replacement below was run against PostgreSQL 16.2 and returns what the engine returns:

| Entry | Today | For a boolean |
|---|---|---|
| `System.ToShort(System.Boolean)` | `({0})::smallint` | `({0})::int::smallint` - PostgreSQL has no `boolean` to `smallint` cast at all |
| `System.ToByte(System.Boolean)` | `({0})::smallint` | `({0})::int::smallint` |
| `System.All(System.Boolean)` | `SQLAggregateOperator` with `Min` | `bool_and` - `min(boolean)` does not exist |
| `System.Any(System.Boolean)` | `SQLAggregateOperator` with `Max` | `bool_or` - `max(boolean)` does not exist |
| `System.ToBoolean(System.String)` | `case when (({0})::bool) then 1 else 0 end` | `({0})::bool` |

`System.ToInteger(System.Boolean)` is already `({0})::int` and works for either representation, so it does not move.

`System.ToString(System.Boolean)` is the sixth and is a code class, `SQLDevice.SQLBooleanToString`, which emits `case when (<value> = 0) then 'False' else 'True' end`. Rather than put a third hook in shared code for one operator, give this device a translation string of its own - `(case when {0} then 'True' else 'False' end)`, measured as returning `True` and `False` to match the engine's `Boolean.ToString()` - and leave the shared class to the SQL Server device, whose text then does not move.

Then the registration: `create type System.Boolean class "PostgreSQLDevice.PostgreSQLBoolean"`. The class is written and needs no change - it declares the native type `boolean`, returns `SQLBooleanType`, accepts either a boolean or an integer on the way in, and `PostgreSQLCommand` already binds `SQLBooleanType`. The three commented-out `AsString` lines beside it in the script are T-SQL (`Convert(BigInt, {0})`) and must not be carried over; the live Boolean has no `AsString` mapping today and does not need one. The four commented-out `System.ToBoolean` operators pointing at `PostgreSQLDevice.PostgreSQLToBit` further down the same script are a separate question - nothing uses that class and the `System.ToBoolean(System.Integer)` family is unmapped either way.

## What it costs

**The column type a PostgreSQL device creates for a D4 `Boolean` moves from `integer` to `boolean`.** Measured on the same cluster: the same `create table T in <device> { K : Integer, Flag : Boolean, key { K } }` produces `Flag integer not null` today and `Flag boolean not null` after. No existing PostgreSQL deployment's tables have that column, and `tests/goldens/devices/PGSQL/Table.AllTypes.sql` and `tests/goldens/devices/PGSQL/DML.Insert.sql` both move. An adopted `integer` column still becomes a D4 `Integer`, as it does today, so a deployment whose tables the device made keeps reading them - but the device's own `create table` no longer agrees with the schema it created itself, which is the cost the same change on the same device absorbed once already for `Money` (`bug-pgsql-device-money-loses-precision`).

**`docs/architecture/devices/postgresql-device.md` records a deliberate decision not to do this**: *"a store's catalog is created by the store and a device's tables are an application's, so the device's column type is a compatibility surface and the `integer` column stays."* That decision has no revisit condition written next to it, so it is a standing one. What it did not weigh is the adopted-column half - it was written when `PostgreSQLBoolean` looked like dead code rather than like the missing half of a feature. This ticket is the proposal to revisit it; a maintainer who declines should record that at the registration site as an accepted tradeoff so the next reader does not re-open it.

**It edits shared code the SQL Server device also runs.** The seam's defaults make that a no-op by construction, and the check is mechanical: no file under `tests/goldens/devices/MSSQL/` may move. Two shapes to watch, because no golden covers either - the reversed `1 = <parameter>` at `SQLDevice.cs` 873 and 897, and the `rowexists` column of an outer join.

## What would prove it

The device-coverage corpus against a live PostgreSQL server (`TheDeviceCoverageCorpusRunsAgainstTheServer` in `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs`) is the general test for this whole class, because its tables are device-created and its cases include the Boolean operators. It passes today and must pass after. Beside it, a case in the same fixture for a `boolean` column adopted from a server-side `create table` - written, restricted, joined and aggregated through D4, not merely read - is the reproduction of the defect this ticket removes, and `bug-pgsql-device-boolean-column-is-an-integer` leaves behind a case asserting the opposite (that the column is excluded) which this ticket would replace.

`tests/DAE.Server.Tests/DeviceColumnTypeMappingTests.cs` records what a `boolean` column becomes, and this ticket moves it back from excluded to `System.Boolean`.

A PostgreSQL server is reachable on this machine without Docker: `initdb` a trust-authentication cluster from the binaries in `C:\Program Files\PostgreSQL\16\bin` on a spare port.

## Appended 2026-12-14, from the fix stage of bug-a-device-boolean-map-answers-false-over-a-nil-value

**The default text of one of your two hooks is about to change, and the seam you want is being half-built for you.** That ticket - now in `implement/` - makes the condition-to-value conversion three-valued, because the two-arm `case when <condition> then 1 else 0 end` turns SQL's unknown into D4 `false`: measured on PostgreSQL 16.2 and SQL Server 2016, `where IsNil(<a nilable Boolean column>)` over a device-held table finds no rows, and eleven PostgreSQL and seven SQL Server operator maps answer `false` where the engine answers absent. The fix emits `case when <condition> then 1 when not (<condition>) then 0 else null end` instead, from a new `protected virtual` helper on `SQLDevice` that the three `SQLDevice.cs` sites and `SQLBooleanToString` all call.

Two consequences for this ticket. The "condition used as a value" hook it asks for is then already a single overridable method rather than four copies, so that half of the seam is mostly done - re-find the sites by shape, since the line numbers in the section above move again. And the default whose no-op-ness this ticket's mechanical check rests on ("no file under `tests/goldens/devices/MSSQL/` may move") is the *three-arm* text after that lands, so re-read the goldens before using that check. The `<value> = 1` direction, which is the other hook, is untouched by that ticket and its sites are as listed above.

## Appended 2026-12-14, from the implement stage of bug-a-device-boolean-map-answers-false-over-a-nil-value

That ticket has landed and the section above needs two corrections. **The condition-to-value hook exists**, as `protected virtual Expression SQLDevice.ConditionAsValue(SQLDevicePlan, Expression)`, and the three `SQLDevice.cs` sites listed above all route through it - so overriding that one method is the whole of that half of the seam. It is *not* what `SQLBooleanToString` calls: that operator builds its own three-armed case over the condition, so the `ToString(Boolean)` arm of this ticket stands exactly as written above, including the translation string this ticket proposes giving the PostgreSQL device instead. The `rowexists` column of an outer join (`SQLOperators.cs`) is also still its own site and was not touched.

**The default is no longer one shape but two**, and the mechanical check above has to read differently. `ConditionAsValue` emits `case when <condition> then 1 when not (<condition>) then 0 else null end` for a condition that could be unknown, and the old two-arm `case when <condition> then 1 else 0 end` where a second method, `protected virtual bool SQLDevice.ConditionIsNeverUnknown(Expression)`, can prove it cannot be - `exists`, `is null`, `is not null`, and `not` of one of those. That gate is what keeps the key check of every insert from sending its locking subquery twice; a device override that returns the condition unchanged makes both arms moot, but if this ticket changes the gate as well, the insert goldens are what to watch. Six device goldens moved for that ticket (`Table.AllTypes`, `Query.Extend.Time` and `Query.Extend.OperatorTranslation` on each device) and the three insert and create goldens did not, so "no file under `tests/goldens/devices/MSSQL/` may move" is still the right check - against the current files, which are the three-arm ones.

## Appended 2026-12-14, from the review stage of bug-a-device-boolean-map-answers-false-over-a-nil-value

**One site in the "condition used as a value" list above is in the wrong list, and it is no longer a site at all.** `TranslateExtractColumnNode`'s sub-select path - the entry reading `SQLDevice.cs` 1015 - does not hold a condition. What it holds there is a scalar sub-select of the column as the device stores it, so in a value position it already *is* the value, and the conversion that stood there read it as a condition: `case when (select "Flag" from ...) then 1 ...`, which asks either server for a truth value where an integer stands and which neither accepts. The review of that ticket removed the conversion rather than converting it differently, so the method now has three call sites and not four, and the branch that held the fourth was unreachable anyway (a Boolean plan node enters truth context before `Translate` at every entry point, so that path's sibling - the `= 1` the same `if` already had - is the one taken). Move that entry to the "value used as a condition" list, where its stack path already sits, and expect no fourth override.

**And the inherited default now has a third thing to say.** Besides the two shapes the section above records, `ConditionAsValue` consults `ConditionIsNeverUnknown` to decide between them; a device whose native type is a SQL boolean returns its argument unchanged from both and so never asks. That is the simplification this ticket was already expecting, not a new obstacle.
