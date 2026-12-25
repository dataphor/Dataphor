description: Opening a list over a view or a selection of columns now reads the whole underlying table when Dataphor has to work out part of the query itself, so a large list that used to open at once takes seconds.
architecture: docs/architecture/devices/whose-answer-a-device-gives.md#what-the-engine-may-assume
files: src/engine/DAE/Runtime.Instructions/OrderNodes.cs, src/engine/DAE/Runtime.Instructions/TableNodes.cs, src/engine/DAE/Runtime.Instructions/ProjectNode.cs, tests/DAE.Server.Tests/DeviceBrowseProbe.cs, docs/architecture/devices/whose-answer-a-device-gives.md, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md
difficulty: hard
repro: verified
----
# A list over a view or a projection reads its whole source when it opens

A *browse* (`BrowseNode`) serves a cursor that moves both ways and searches, which is what every list in a form uses. It is a set of statements, each reading forward or backward from some row. Where a SQL device sorted the rows by its own rules (text, or a `Guid` on SQL Server) and the engine evaluates part of the source, all of the statements have to use one comparison. `bug-a-browse-over-rows-the-engine-filtered-changes-its-sequence` arranged that in two ways:

- `BrowseNode.InsertBeneathEngine` puts each statement's filter and sort beneath the engine's `where`, `add`, `adorn`, `rename` or left join, so the device does both. This is fast, and the list shows the database's order.
- Anything else is read whole into a copy that the engine sorts (`BrowseCopyTable`). The list shows D4's order.

A view (`DerivedTableVarNode`) and a projection (`over`, `remove`) take the copy.

## Measurement

2026-12-25, SQL Server 2016 LocalDB, Debug, two passes in one process, one-second resolution. `BIG { K : String, V : Integer, key { K } }` holds 200,000 rows on the device. `BigView` is `BIG add { Unsupp(V) B }`, where `Unsupp` is an operator the device does not translate. The cursor is `BigView browse by { K }`, navigable both ways, searchable and updateable.

| | Before that ticket | Now |
|---|---|---|
| Open and read one row | under 1 s | 7 to 8 s |
| Read 19 more | under 1 s | under 1 s |
| Step back one | 10 to 11 s | under 1 s |
| Update the current row | 8 to 9 s | 7 to 8 s |

So opening got slower and stepping back got faster. The cost is paid on every opening, and a detail list is opened again for each row of its master.

This is ordinary use. Applications put unmapped operators in views, and a derived form over a view is `<view> rename Main ... browse by { ... }`.

## Expected behaviour

- A list over a view, or over a projection that keeps a key of its source, opens without reading the whole source, wherever a list over the same expression written out in place would.
- It keeps one sequence in both directions and from any row. The questions *a view*, *over* and the two *over, on a nilable column* in `DeviceBrowseProbe` go on passing on both servers.
- A user with rights to a view and none to the tables beneath it can still open the list, also when the plan comes from the plan cache and was compiled for another user. `BrowseNode.BindToProcess` binds every compiled variant again for the current user, and `DerivedTableVarNode` is what switches to the view owner's rights. Writing the view's expression in place of its name loses that node.
- Inserting, updating and deleting through the list, and reading it inside an application transaction, are unchanged.
- An inner join or a range the engine evaluates may go on taking the copy.

## Worth knowing

- These lists change from D4's order to the database's, which is the order they showed from the top in release 3.1. The migration note for the earlier ticket names views and projections among the kinds that show D4's order, and has to be amended. It is better done before the release than after, so that applications see the order change once.
- `KeepsDeviceSequence` checks each compiled statement, so an insertion that turns out not to hold falls back to the copy rather than answering wrongly.
- `a-postgresql-key-search-reads-the-rest-of-the-table` names the same source file and is about a different cost: how many rows each statement sends.
