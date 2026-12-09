description: When Dataphor keeps a table in a SQL Server or PostgreSQL database, it hands comparisons and sorting to that database, which follows its own rules - so whether two pieces of text count as equal, and what order rows come back in, can differ from the answer Dataphor itself would give. Someone has to decide whether Dataphor promises its own answer here, and the decision changes what an existing application sees.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLDevice/Source/SystemCatalog.d4, libraries/SQLDevice/Source/SQLDevice.cs, libraries/SQLDevice/Source/SQLTypes.cs, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLDevice.cs, tests/libraries/TestFramework.Coverage.Devices, docs/users-guide/dataphor-service.md, docs/architecture/devices.md
----
**Blocked category: the specification is silent, and the user's guide already says so.** What unblocks it is one ruling, in one sentence: **does D4 promise that a comparison or an order evaluated inside a database server gives the same answer the Dataphor engine would give?** Everything below is the evidence and a proposed answer; nothing here needs more investigation first.

The user's guide names the ordering half of this today, under "What still fails, and what is not yet proved" for PostgreSQL: *"A device sorts by the database's rules; whether a D4 `order` is promised to give the same sequence either way is an open question rather than a settled defect."* This ticket is that question, with the comparison half beside it and the measurements that make it concrete.

## What was measured

Dataphor pushes work into the database that holds the table: a restriction, a key check, a join or an order on a device table is translated into SQL and answered by the server. That is the point of a device. But the server answers with *its* comparison and *its* sort order, and three measured cases show those are not D4's.

**Text compares case-insensitively on SQL Server, where D4 says it should not.** Measured against SQL Server 2016 LocalDB with its default collation `SQL_Latin1_General_CP1_CI_AS`, on every run of four: two cases of the device-coverage corpus (sequence 761 and 762) put `"TEST CASE"` in a `System.String` column of a table on the device, read it back and assert it does **not** equal `"test case"`. The device answers that it does - `Device Case 761 failed: System.String compared insensitively.` D4's `System.String` is case-sensitive; that is what those assertions record. The corpus carries the parallel cases for `SQLDevice.SQLIText`, which is *meant* to compare insensitively, right beside them, so the distinction the device has to keep is already written down.

**Text compares case-sensitively on PostgreSQL, where D4 says it should not.** The exact mirror, measured by `device-pgsql-port` against PostgreSQL 13.23, 14.25, 16.16 and 18.7: `Device Case <n> failed: System.UserID compared sensitively.` `System.UserID` is a D4 type whose comparison *is* case-insensitive; the PostgreSQL device creates the column as `character varying` and the comparison is answered by the database collation, case-sensitive on a stock `en_US.utf8` database, so two spellings D4 says are the same user come back different.

Those two are one finding, not two: **whichever collation a database has, a comparison pushed into it is that database's comparison and not D4's.** Each server happens to get a different D4 type wrong, which is why it took two platforms to see it.

One measurement that narrows the text half usefully. The corpus's `System.String` *ordering* pair (sequence 300 and 301 - the values `.`, `A`, `T`, `Z`) **passed** in all four SQL Server runs: that collation happens to sort those four as the engine does. So the text question is about *comparison*, which is wrong on every server whose collation disagrees with the D4 type, rather than about sort position, which depends on the collation a deployment chose.

**A `Guid` order pushed into SQL Server is not D4's order either**, and this one has nothing to do with collation. Measured 2026-12-08 on `modernization` at `4dada84f` against SQL Server 2016 LocalDB: the corpus's two `System.Guid` ordering cases (sequence 300 and 301) fail on **every** run of four. D4 orders a `Guid` by its value as written; SQL Server compares a `uniqueidentifier` from its last six bytes first and its first four bytes last. The corpus's four values, ordered ascending:

| | Order |
|---|---|
| D4, in the engine | `1d00f663-...`, `38166b83-...`, `68def521-...`, `d5fca099-...` |
| SQL Server, `order by` a `uniqueidentifier` column | `68def521-...`, `d5fca099-...`, `1d00f663-...`, `38166b83-...` |

So a D4 `order` on a `Guid` column that the device pushes down comes back in an order no D4 program asked for, and a key lookup or a range restriction on such a column is answered by a different comparison from the one the engine would use.

## Where the decision lives in the code

Each device's `SystemCatalog.d4` maps D4's comparison operators onto the shared pushdown classes - for SQL Server, `create operator System.iEqual(System.String, System.String) class "SQLDevice.SQLEqual"` and its siblings `SQLCompare`, `SQLLess`, `SQLGreater` (around lines 590-597), and the same block for `System.UserID` (line 332); the PostgreSQL device has the matching lines at 257 and 310. Order translation is `SQLDevice.TranslateOrder` in `libraries/SQLDevice/Source/SQLDevice.cs`. A change to any of those moves both devices' translation goldens (`tests/goldens/devices/MSSQL/` and `tests/goldens/devices/PGSQL/`), which is the right place for the diff to show up.

Two facts about the code that bear on the decision, both read out of the tree on 2026-12-08:

**The device already has an `IsCaseSensitive` attribute, and it does nothing.** `SQLDevice.IsCaseSensitive` is a settable device property. `MSSQLDevice.RegisterSystemObjectMaps` substitutes its value into the `SystemCatalog.d4` it runs - but the only place that value lands is line 30, `//var LIsCaseSensitive : Boolean := {1};`, which is commented out, and the `if LIsCaseSensitive then` that used to guard the `System.String` type and comparison block (lines 579-582) is commented out too, so that block runs unconditionally. The `FindScalarType` arms that would read the property are behind `#if USEISTRING`, which is compiled out. The one `CoverageDevice` definition kept in the test tree has `//"IsCaseSensitive" = "true"` commented out as well. So the question was already open in 2008, somebody wired an attribute for it, and nothing in the tree answers it.

**On SQL Server, D4's `String` and `IString` are indistinguishable.** Both map to `SQLDevice.SQLString` with the same comparison operators (`SystemCatalog.d4` lines 585 and 679), so a device table cannot tell the two types apart - which is the sharpest form of the problem: D4 offers a case-sensitive and a case-insensitive string type and this device gives them the same behaviour, whichever one that happens to be.

## The proposed answer

**Recommended: say that a comparison or an order a device evaluates follows that database's rules, write it down, and change no comparison semantics - but fix the `Guid` order, where the server can be made to agree exactly and for nothing.**

Concretely, the proposed text for `docs/architecture/devices.md` (the page that owns the subject; note it is at 1,336 of its 1,500-word cap, so something there has to give or the page has to split):

> **A device answers with its own comparison and its own order.** An expression Dataphor pushes into a database server is evaluated by that server, so the equality, the ordering and the collation are the database's and not D4's. Where the two disagree - a D4 `String` column on a case-insensitive SQL Server collation, a D4 `UserID` column on a case-sensitive PostgreSQL one - the device's answer is the database's. Dataphor does not promise otherwise, and a comparison whose answer must be D4's belongs in the engine rather than in a device.

...with the matching limitation stated in `docs/users-guide/dataphor-service.md` beside each device's existing list, replacing the two entries that call it an open question, and a migration-notes entry under `docs/migration-notes/devices-and-connections.md` whose `Look for` cell names `System.String`, `System.IString`, `System.UserID` and `collate`.

Why this way round. **The behaviour is release 3.1's**, and this repository's rule is that the behaviour of the working system is the specification - the `IsCaseSensitive` branch has been commented out since 2008, so every existing application was written against the database's comparison. Changing it silently changes which rows a restriction returns, which key checks pass and which joins match, on a running application, with nothing to see until it produces a wrong business answer. That is a far more dangerous change than a documented inconsistency. And the cost of the correct-by-construction alternatives has **not been measured** - see below - so there is no number yet that would justify paying it.

The `Guid` order is the exception because it costs nothing to get right: SQL Server's `cast(g as binary(16))` compares as the plain byte string, which **is** D4's order, so the device can emit that wherever it pushes an order or a comparison on a `Guid` column - no column type change, no collation, no loss of the pushdown. There is no equivalent trick for the text arms, which is why that half reads as a three-way choice and this one does not. It is a behaviour change relative to 3.1 in the same formal sense as the rest, but the only thing it changes is a sequence D4 itself defines and nothing in SQL does.

If this is accepted, the follow-on work is small: the documentation above, the `Guid` cast with its corpus cases flipped from failing to passing in the fixtures' recorded families, and a `NOTE:` at each comparison-map site saying the call was made and pointing here.

## The alternatives, and why they are not the recommendation

**Stop pushing a comparison or an order the device cannot reproduce.** Correct by construction, and the cleanest thing to say. Rejected as the default because its cost is unmeasured and plausibly large: a restriction the device can no longer evaluate is evaluated in the engine instead, over the rows the device returns, so an indexed seek on a text column can become a full table read. Nobody has measured that on a table of realistic size, and the measurement is the thing that would change this recommendation. If the owner wants this route, the number to get first is the wall clock and logical reads for a single-row restriction on an indexed `varchar` column of a 200,000-row table, pushed down and not pushed down - the same table the parameter-precedence tradeoff was measured on.

**Make the server agree.** Two shapes, and neither is clean. Wrapping both sides in `lower(...)` for a case-insensitive D4 type makes the server give D4's answer, but it defeats the index unless the deployment has a matching computed-column index, so it trades a wrong answer for an unmeasured slowdown. Naming a collation on the column the device creates (`collate Latin1_General_CS_AS` for a `String` column, a `_CI_AS` one for `UserID`) is exact and keeps the pushdown and the index - but it only reaches tables the device created, not the adopted schema that is the whole point of reconciliation, and the device does not read a column's collation today (`sys.columns.collation_name` would have to join the reconciliation query), so it cannot even tell when its assumption is wrong. If the owner prefers this route, the column-type class it lands in is the `MSSQLString` that `bug-mssql-device-text-columns-lose-characters` creates in `implement/`, which is why that ticket leaves a `NOTE:` pointing here.

**Make `IsCaseSensitive` work, as an opt-in.** A middle path worth stating: keep today's behaviour as the default, and make the dead attribute do what its name says, so a deployment that wants D4's semantics on a new schema asks for them per device. Additive, reversible, and it answers the 2008 question rather than deleting it. Not folded into the recommendation because it is a feature with a design of its own - which of the three mechanisms above it would use is exactly the question this ticket asks - and because an attribute that only works for tables the device created is a half-promise that needs its own wording. Worth a `feat-` ticket once the ruling is in, if the ruling is "the database's rules, with an opt-in".

## If nothing is decided

Five cases of the 1,180-case device-coverage corpus stay recorded as expected failures on both live device fixtures, and the two documents keep calling the question open. Nothing gets worse, and nothing a deployment meets is silent: a wrong comparison shows up as rows that should not have matched, which an application's own tests can see, unlike the text-truncation defect beside it. That is why this is a ruling to make deliberately rather than an outage.

## How reversible

The recommendation is a documentation change plus one translation (`cast(g as binary(16))`), so reversing it costs a revert and a goldens regeneration. The alternatives are not symmetric: once a device stops pushing text comparison down, or starts naming a collation on the columns it creates, every table created from then on has a different shape or a different plan, and going back leaves a deployment with a mixture. That asymmetry is itself an argument for the recommendation - it is the option that keeps the decision cheap to change its mind about.
