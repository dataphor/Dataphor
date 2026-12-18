description: When opening a cursor fails part-way, whatever it had already set aside is never handed back - the rows it had copied into a working buffer stay allocated for the life of the server process. One such failure is now something an application can cause on purpose.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Data/TableValue.cs, src/engine/DAE/Runtime.Data/OrderTables.cs, src/engine/DAE/Runtime.Data/UnionTable.cs, src/engine/DAE/Runtime.Data/ExplodeTable.cs, src/engine/DAE/Runtime.Data/LocalTable.cs
repro: static
severity: wrong-result
likelihood: unusual
tradeoffs: Every instance leaks only what one failed cursor open had allocated, and most ways of reaching it are themselves errors an application does not repeat, so a maintainer may judge the audit of twenty-three teardown methods a poor trade against a leak nobody has reported.
----
## The invariant nobody wrote down

Every kind of cursor the engine opens is a `Table` (`src/engine/DAE/Runtime.Data/TableValue.cs`). `Table.Open` (line 281) calls the subclass's `InternalOpen` and only then sets the cursor active; `Table.Close` (line 294) does nothing unless the cursor *is* active, and `Table.Dispose` (line 226) is a `Close`. So a subclass that allocates in `InternalOpen` and releases in `InternalClose` - which is what every one of them does - releases nothing at all when its open throws part-way, even though the callers are careful: `OrderNode.InternalExecute` and its dozen siblings each wrap the open in a `try ... catch { table.Dispose(); throw; }`, and that `Dispose` reaches a `Close` that declines to run.

Measured by reading, 2026-12-18: 25 `InternalOpen` overrides and 23 `InternalClose` overrides across `src/engine/DAE/Runtime.Data/` and `src/engine/Server/Device.Catalog/CatalogDeviceTable.cs`. What leaks depends on the subclass. The ones that hold a working buffer of their own leak the most, because the buffer's rows are released by the tree's own teardown and by nothing else, and a row's non-scalar values are allocations of the process's stream manager rather than managed memory the collector can reclaim:

- `SortTableBase.InternalOpen` (`OrderTables.cs`) - the buffer every engine-side sort materializes into. Fixed in place by `decide-what-an-unchecked-uniqueness-rule-promises`, which is the review that found this, because that ticket made one way of reaching it something an application causes on purpose: a read whose order comes from a `key` clause tagged `DAE.Enforced = "false"` whose promise the data breaks is refused as it is being materialized (error 104242), with however many rows preceded the tie already in the buffer.
- `UnionTable.InternalOpen` - same shape, same buffer, not fixed.
- `ExplodeTable.InternalOpen` - the buffer plus two rows and whatever source tables it had pushed.

The rest leak a source cursor, a row or a key row each, which is smaller but the same fault.

## Why this is one ticket and not three

The fault is in the seam, not in any subclass: `Open` marks the cursor active after the subclass has already taken resources, so the teardown is unreachable for exactly the window in which it is needed. One change closes the class:

```csharp
public void Open()
{
    if (!_active)
    {
        try { InternalOpen(); }
        catch { InternalClose(); throw; }
        _active = true;
    }
}
```

Fixing the instances one at a time - as the sort buffer was - leaves the next `InternalOpen` anyone writes with the same hole and nothing to warn them.

## What the seam fix needs first

`InternalClose` is only ever called today on a cursor that opened completely, so it may assume everything its open allocates exists. Most do not assume it - `AdornTable`, `AggregateTable`, `DifferenceTable`, `ExtendTable`, `JoinTables`, `ProjectTable`, `QuotaTable`, `RenameTable`, `RestrictTables`, `SystemTableValues`, `UnionTable`, `ExplodeTable` and `SortTableBase` each guard every field with a null test and null it afterwards, so each is already safe to call twice and safe to call on a half-open cursor. `LocalTable.InternalClose` (`LocalTable.cs:54`) is the one read so far that does not: it dereferences `_scan` unguarded, so it would raise a null reference from inside the new handler and hide the error that caused it. Whoever takes this reads all 23 and guards the ones that need it before changing the seam - and a secondary failure inside the handler must not replace the original error in any case.

A reproduction is the open question. The leak is invisible from D4: nothing counts what a working buffer holds, and the rows of the shapes that reach the refusal today are scalars the collector would reclaim anyway. What would show it is a C# test over a sort whose source carries a value the stream manager allocates, asserting that the process's allocated-stream count is where it started after a refused open - if the stream manager exposes that count; if it does not, saying so and pinning the behaviour the other way round (that a refused open leaves the buffer dropped) is the honest alternative.
