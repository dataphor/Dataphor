description: When a text column of a table held in a SQL database is empty - holding no value at all rather than an empty piece of text - the yes/no questions Dataphor can ask about that text come back as "no" instead of "no answer", which is what Dataphor itself answers. A row with nothing in the column then looks like a row that holds something and failed the test.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/SystemCatalog.d4, libraries/MSSQLDevice/Source/SystemCatalog.d4, libraries/SQLDevice/Source/SQLDevice.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs
repro: static
severity: wrong-result
likelihood: unusual
tradeoffs: The difference is between "no" and "no answer", which many applications already treat alike, and closing it means adding a nil test to every one of these translations - longer SQL on both devices for a case a deployment may never have noticed; a maintainer may also hold that the right place for the test is the shared SQL layer rather than the maps, which makes this a bigger change than the symptom warrants.
----
## What Dataphor answers, and what a device answers

D4 has three truth values, not two: an operator handed a value that is absent answers "absent" rather than true or false. Every string operator in the engine does this - `src/engine/DAE/Runtime.Instructions/StringNodes.cs`, where each node begins by returning null if any argument is null, under the `NILPROPOGATION` compiler constant that `src/engine/DAE/DAE.csproj` defines in every configuration.

A SQL device translates these operators into SQL of its own, and the shape it uses throws that third answer away. Every one of them is written

```
case when <some condition> then 1 else 0 end
```

and in both SQL dialects a condition over an absent value is neither true nor false, so it falls to the `else` and the device answers 0 - which the device reads back as `false`. So where Dataphor answers "no answer" for a row whose column holds nothing, the same expression over a table held in a SQL Server or PostgreSQL database answers "no".

## How much of the map is this shape

Eleven translation tags in the PostgreSQL device's operator map and seven in the SQL Server device's are written that way - counted 2026-12-13 with `grep -c "then 1 else 0 end"` over each device's `SystemCatalog.d4`. On the PostgreSQL device they are the maps for `StartsWith`, `EndsWith`, `IsDigit`, `IsLetter`, `IsLetterOrDigit`, `IsUpper`, `IsLower` and `ToBoolean`, several of those having two signatures.

Not all eleven are necessarily wrong, and reading the list is the first part of the work rather than something to assume: `ToBoolean`, for one, is handed a value that is already being converted, and what the engine's own conversion answers for an absent value has to be read before anything about that map is changed.

## Where it shows and where it does not

It shows where the answer is **read out as a value** - `MyTable add { EndsWith(Note, ".") Dotted }` over a table held in a SQL device, where a row with no `Note` gets `false` instead of nothing, and a later `where IsNil(Dotted)` then finds no rows where Dataphor would find those.

It does **not** show where the answer is used as a condition - `MyTable where EndsWith(Note, ".")` - because a condition that is neither true nor false excludes the row either way, in the database and in the engine alike. That asymmetry is why this is filed as unusual rather than as normal use, and it is also what has kept it hidden: the common use of these operators is the one that agrees.

## What is known and what would confirm it

Measured 2026-12-13 against PostgreSQL 16.2, running the `StartsWith` and `EndsWith` translations exactly as that device's map emits them, with an absent value on one side and then on the other: both answer 0. The same reading of the SQL Server device's two maps says they must do the same, T-SQL comparing an absent value the same way, but that half was not run.

What would confirm it end to end is one evaluation through either live device fixture: a one-column table on the device with a row holding nothing in a `String` column, `EndsWith` over it read back as a value, beside what the engine answers for the same expression. Neither `LiveDeviceTest` nor `LivePGSQLDeviceTest` has a row with an absent value in any of its map-comparison cases today, which is why nothing has caught this.

## Why this is one ticket rather than an arm of a map's own ticket

It was found while fixing the PostgreSQL device's `StartsWith` and `EndsWith` (`bug-pgsql-device-prefix-and-suffix-tests-answer-wrongly`), and that fix neither causes it nor cures it - the replacement translation answers 0 for an absent value exactly as the old one did, measured. Two more reasons to keep it separate: it is the same hole in up to eighteen places across two devices, so fixing it one map at a time would file the same finding over and over; and the fix may well belong in the shared SQL layer that builds these expressions rather than in the maps, which is a design question the maps' own tickets are in no position to settle.

A related note already on the board is worth reading first: the appended section of `tickets/blocked/device-corpus-expectations-the-engine-contradicts` records the same hole in the SQL Server device's `Pos` and `IndexOf` maps, where it is one line of a ruling that is already pending rather than a defect of its own. Those two are deliberately out of scope here.

## Appended 2026-12-13, from the fix stage of bug-a-device-text-position-outside-the-value-answers-wrongly

Two measurements that bear on the section above, taken while measuring a different defect in the same two maps.

**Two more of the eleven are confirmed, not inferred.** `IsUpper(System.String, System.Integer)` and `IsLower(System.String, System.Integer)` answer D4 false for an absent value, and for an absent index, on both devices - run as the SQL each map emits, against SQL Server 2016 LocalDB and PostgreSQL 16.2. So the dialect half of this ticket is now measured on SQL Server as well as on PostgreSQL, for these two maps rather than for `StartsWith` and `EndsWith`.

**Writing the reproduction this ticket asks for has an obstacle worth knowing before planning it.** A table variable created the ordinary way on a SQL device - `create table T in <device> { ID : Integer, S : String, key { ID } }` - refuses a row with nothing in the `String` column: the insert fails in the engine with *Value required for column "S"* before any SQL is sent, a D4 column being required unless something says otherwise. So the one-column table described above cannot just be created and half-filled; the case needs a column the compiler will accept an absent value in, and finding the spelling for that is part of the work rather than a detail. Measured through a live `PostgreSQLDevice.PostgreSQLDevice` on PostgreSQL 16.2.

The three ways `IsUpper` and `IsLower` disagree with the engine about a value that is *present* are `bug-a-sql-device-case-test-disagrees-with-the-engine`, filed the same day; that ticket leaves the absent-value arm here.
