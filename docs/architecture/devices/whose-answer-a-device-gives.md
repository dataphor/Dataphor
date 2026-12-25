# Whose answer a device gives

Which rules decide a comparison, an order or a range when the work is done in a database server, and what the engine may and may not assume about the rows it gets back. Part of the [Dataphor architecture](../../architecture.md); what a device does with the plan nodes it claims is on the parent page, [devices.md](../devices.md).

**A device answers with its database's comparison and its database's order.** An expression Dataphor pushes into a database server is evaluated by that server, so equality, ordering and collation are the database's and not D4's. The two disagree in known places:

- D4's `String`, `Name` and `UserID` are case-sensitive and ordered by character code. A SQL Server column on a case-insensitive collation is neither, and a PostgreSQL column under a language collation is not ordered that way.
- SQL Server pads the shorter of two strings with blanks before comparing them, under every collation, so `'a'` equals `'a '` there, in `CompareText` as well. D4 and PostgreSQL tell the two apart.
- D4 orders a `Guid` as it is written. SQL Server compares a `uniqueidentifier` from its last six bytes first. PostgreSQL's `uuid` agrees with D4.
- `Max` and `Min` over text ignore case in D4 and follow the collation in a database.

The same expression can therefore answer differently depending on where it ran, and where it ran is the compiler's choice: adding a condition the device cannot translate moves a whole restriction into the engine. An application that needs D4's own comparison has to have the engine make it.

**A device does not reproduce D4's range checks.** A D4 `Byte` is a `smallint` in PostgreSQL, so `ToByte(300)` pushed into the server answers 300 where the engine refuses it. The engine refuses such a value when it reads one, but a restriction, a key check or an aggregate evaluated in the database never brings it that far.

**This covers comparison, order and range, and nothing else.** An operator whose meaning does not depend on how two values compare owes the engine's answer: a value rendered as text, the length of a value, a position inside it, the current time, a truth value that is nil. So does `CompareText`, as far as ignoring case goes, because ignoring case is what the operator means; which letters are one letter in two cases is still the server's table, and a PostgreSQL database under the `C` locale folds only A to Z. A map that gives a different answer there is a defect.

## Why the database's rules

The behaviour is release 3.1's, and applications were written against it. Changing it changes which rows a restriction returns, which key checks pass and which joins match, with no error to show for it. Three ways of making the server agree were considered:

- **Leaving such work to the engine** gives D4's answer always, and turns an index seek on a text column into a read of the table.
- **Folding both sides** in SQL loses the index as well, and is accurate only for ASCII: the server's case table is not the engine's.
- **Naming a collation** on the columns a device creates does nothing for a table it adopted, and no collation gives D4's `Max` over text.

**The `Guid` order looks like a cheap exception and is not one.** `cast(g as binary(16))` does not give D4's order, because SQL Server stores the first three groups of a `uniqueidentifier` with their bytes reversed. `convert(char(36), g) collate Latin1_General_BIN2` does give it, and no index serves it. The device adds the clustering key to the order of every table it reads (`SQLDevice.DetermineCursorBehavior`), so every read of a table keyed by a `Guid` would sort the whole table. Measured on SQL Server 2016 with 200,000 rows, the first row costs 3 logical reads in the native order and 1,174 in the converted one, and so does each restart of a browse.

## What the engine may assume

**Rows a device has ordered are in the database's order, and an engine algorithm that compares neighbouring rows for itself needs the engine's.** A merge join steps past the side it thinks is behind; an engine-side `distinct` and a quota expect equal rows to be next to each other. Given a sequence sorted by other rules they do not answer by the database's rules or by D4's. They lose rows or repeat them. So the engine uses such an algorithm over a device's sequence only where the device orders every column concerned exactly as the engine does, which is so for numbers, dates and times and is not so for text, or for a `Guid` on SQL Server.

**The engine's own order for a key is the type's unique sort**, the one derived from its `?=` operator, and not the default sort an application can replace with `create sort`. A merge join compares by the unique sort, because that is the order its inputs were accepted in (`JoinNode.DetermineJoinOrder`).

**How the engine knows.** `Schema.Order` says which columns a sequence is sorted by and not whose comparison sorted it, so each `OrderColumn` also carries `IsDeviceSorted`. `TableNode.DetermineAccessPath` sets it where a device supports the node, by asking `Schema.Device.OrdersAsEngine` about the column's type, and a node that passes its source's rows through passes it on. It is a fact about one compiled plan: it is never saved or emitted, and two orders that differ only in it are equal. `SQLDevice` answers from the column's type map, `SQLScalarType.OrdersAsEngine`, which is false unless the map says otherwise, so a map written outside this repository is safe unchanged. A type whose default sort an application has replaced is always false.

**What the engine does about it.** An algorithm asks `Order.IsDeviceSequence` about the columns it compares and no others, so a table keyed on an `Integer` and then on text is still merged on the `Integer`.

- An outer join that would have been a merge searches the inner side instead, where that side's key is unique. A search on a unique key is safe because the engine checks the row the device found with its own comparison: `APPLE` in memory does not match `apple` in a case-insensitive database.
- A join that looks up a key several rows can share asks the device for the rows equal to it, one statement for each outer row, and sorts those itself (`Compiler.EnsureRunSearchableNode`, `BrowseRunTable`). Only the device can say where they end: a case-insensitive database returns `a`, `A`, `a`, `A` as one value. The engine's comparison then decides which of them match, so `a` in memory still does not match `A`. Where the device has no map for the comparison, the source is read into a sorted copy, once.
- Without an index the server reads the whole table for each of those statements. So where no key or order declared in D4 begins with the joined columns, a left or right join that would otherwise have been a merge sends 100 of them and then reads the table into a sorted copy, once, for the outer rows that are left (`BrowseNode.RunSearchLimit`). An index that D4 has not been told of does not count.
- For `distinct` and a quota, the source is read into a sorted copy (`Compiler.EnsureEngineSequenceNode`).
- A range the engine evaluates tests every row (`FilterTable`) rather than stopping at the first one past its end (`ScanTable`).
- An `order by` the application wrote is not sorted again. It gives the database's order, by the rule at the top of this page.
- A cursor that moves both ways and searches (`BrowseNode`) is a set of statements, each reading forward or backward from some row, and all of them have to use one comparison. The filter and the sort each one adds go beneath the engine's work - inside the `where`, `add`, `adorn`, `rename`, `over`, `remove`, left join or view the engine evaluates - so that the device does both and the list keeps the database's order. A view stays in each statement as a node of its own (`ViewIdentifierExpression`), because that node checks the user's right to the view. Each kind of statement is checked once compiled. Where one does not come back in the device's sequence, as with an inner join or a range the engine evaluates or a projection that removes duplicates, or where the browse is in the reverse of the device's order, the whole source is read into a copy sorted by the engine (`BrowseCopyTable`).
