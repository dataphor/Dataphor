description: Paging back and forth through a filtered list can show some rows twice and change their order, when the list comes from a database table and the filter is one Dataphor has to apply itself.
prereq: engine-algorithms-assume-a-devices-order-is-their-own
architecture: docs/architecture/devices/whose-answer-a-device-gives.md#what-the-engine-may-assume
files: src/engine/DAE/Runtime.Instructions/CursorNodes.cs, src/engine/DAE/Runtime.Instructions/OrderNodes.cs, src/engine/DAE/Runtime.Data/OrderTables.cs, src/engine/DAE/Compiling/Compiler.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs
repro: verified
severity: wrong-result
likelihood: normal-use
----
# A browse over rows the engine filtered mixes the device's sequence with the engine's comparison

A cursor that can move both ways and search is served by a *browse*: a set of statements, each reading the source forward or backward from some row. Where the database answers those statements, both the filter ("after this row") and the sequence are the database's, and they agree. Where the engine has to evaluate the source, because its restriction uses an operator the device cannot translate, the filter is the engine's comparison and the rows still arrive in the database's sequence.

## Reproduction

Measured 2026-12-25 against SQL Server 2016 LocalDB and PostgreSQL 16.2, on the build before `engine-algorithms-assume-a-devices-order-is-their-own` and on the one after it. All four agree.

```d4
create table ES1 in Dev { K : String, V : Integer, key { K } };      // apple, Banana, cherry, Date
create operator Unsupp(const AV : Integer) : Boolean begin result := true; end;   // no device map
cursor((ES1 where Unsupp(V)) capabilities { Navigable, BackwardsNavigable, Bookmarkable, Searchable } type dynamic)
```

- `Next()` to the end: `apple Banana cherry Date`
- then `Prior()` to the start: `cherry apple Date Banana`
- `FindKey(Banana)`, then `Next()` to the end: `Banana Date apple cherry`

So `apple` is before `Banana` on the way in and after it from `Banana` on.

## Cause

`CursorNode.BindSourceNode` (`src/engine/DAE/Runtime.Instructions/CursorNodes.cs`) emits a `BrowseNode` whenever the source lacks a capability the cursor asked for, whether or not a device supports the source. Each variant the `BrowseNode` compiles is then a restriction the engine evaluates and an order it does not, because the source's order already looks equivalent to the one asked for. The engine's own searched joins are not affected: `Compiler.EnsureSearchableNode` sorts such a source.

## What is wanted

One sequence, whichever way the cursor moves and wherever it starts. `BrowseNode`'s order already carries the answer to when this arises: `Order.IsDeviceSequence` is true and the source is not device-supported.

Sorting the source into a copy is the simple remedy, and it reads the whole source before the first row is shown, where a browse shows a first page after a few rows. Weigh that against having the variants filter by position in the device's sequence. A source the device evaluates, and one ordered only by numbers or dates, must keep the plan it has.
