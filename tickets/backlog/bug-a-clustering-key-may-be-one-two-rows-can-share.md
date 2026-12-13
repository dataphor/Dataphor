description: A table can declare that the engine should not police one of its uniqueness rules, or that the rule does not apply to rows leaving the column empty. If such a rule is the only one the table has, or the table names it as the one the rows are physically kept in, the table then refuses a second row the rule was supposed to permit, and reports an internal error that names neither the table nor the column.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Data/NativeTable.cs
repro: verified
severity: wrong-result
likelihood: unusual
tradeoffs: A table whose only key is one the engine does not police is an unusual declaration and nothing in the shipped libraries or samples has one, so a maintainer may reasonably park this behind work a user is waiting for - and the fix is in the compiler's answer to "which key are this table's rows kept in", which the whole engine and every device read, so it is a small change in a place where a wrong one is expensive.
----
## What D4 promises

A key may carry either of two tags that narrow what it claims:

- `DAE.Enforced = "false"` - the application promises the values are unique and the engine does not check. Two rows sharing a value in such a key are legal data.
- `DAE.IsSparse = "true"` - the rule does not apply to rows that leave a key column nil. Any number of rows may have nil there.

Both are honoured as long as the key is not the one the table's rows are physically kept in. Measured 2026-12-13 through an in-process engine with no database server, on the `modernization` branch with `ticket(implement): bug-memory-device-offers-an-index-it-does-not-keep` and that ticket's review fixes in place: `create table T in System.Temp { A : Integer, U : Integer, key { A }, key { U } tags { DAE.Enforced = "false" } }` takes `(1, 7)` and then `(2, 7)` and answers `Count = 2`; and the `TestSparseKey` block of the `Orders` coverage script holds two rows with nil in a sparse key and passes.

## What happens instead

Three declarations, each accepted by `create table`, refuse the second row with *Internal Index Error: "Duplicate key violation."* - an error naming no table, no column and no constraint, raised from inside a storage structure rather than by the constraint checker. Each was measured the same way, on the same build, each time as the third statement of a script whose first two statements - the `create table` and the first `insert` - both succeeded:

| Declaration | Second row |
|---|---|
| `{ A : Integer, B : Integer, key { A } tags { DAE.Enforced = "false" } }` | `(1, 2)` after `(1, 1)` - refused |
| `{ A : Integer, B : Integer, key { A } tags { DAE.Enforced = "false", DAE.IsClustered = "true" }, key { B } }` | `(1, 2)` after `(1, 1)` - refused |
| `{ A : Integer nil, B : Integer, key { A } tags { DAE.IsSparse = "true", DAE.IsClustered = "true" }, key { B } }` | `(nil, 2)` after `(nil, 1)` - refused |

The first needs no tag beyond the one that makes the promise: a table whose *only* key is unenforced is enough.

## Where it comes from

`Compiler.FindClusteringKey` answers "which key are this table's rows kept in". It answers in two steps, and neither step asks whether the key it is about to name can tell two rows apart:

- a key tagged `DAE.IsClustered` is returned whatever else is true of it, sparse and unenforced included;
- otherwise the smallest key that is not sparse is returned - which skips sparse keys but not unenforced ones.

Every consumer then treats the answer as unique, because that is the only thing a clustering key is for. The in-memory device keys the tree that holds the rows on it, so two rows the key cannot separate collide inside the tree and the insert fails with the tree's own error (`NativeTable.AccessPaths` derives that key, and its remarks state the requirement the answer does not meet: "its key has to tell any two of them apart"). `Compiler.EnsureOrderUnique` appends the same key's columns to a partial order to make it unique, so an ordered read of such a table claims a sequence that is not actually determined - read from the code, not measured.

The three rows above are one site and one missing condition, not three defects: an unenforced key and a sparse key are both keys that do not identify a row on their own, and `DAE.IsClustered` only widens which of them can be reached.

## What done looks like

The invariant, rather than the instance: **the key a table's rows are kept in is one that tells any two of them apart.** Whoever takes this should decide, and write down, which of these the engine means - the choice is a specification question, not a coding one:

- refuse the declaration, so `create table` says what is wrong with it where a user can read it, with the tag on a sparse or unenforced key reported rather than silently honoured; or
- ignore the tag on such a key and fall back to the smallest key that does identify a row, raising only where the table has none - which keeps every existing declaration working and makes the clustering choice advisory, as the tag's name suggests it already is.

Either way the condition belongs in `FindClusteringKey`, so that the device, `EnsureOrderUnique` and anything else that asks the question gets a usable answer rather than each checking for itself - which is the fault `bug-memory-device-offers-an-index-it-does-not-keep` was about in the device.

Whichever is chosen, a table whose only key is unenforced has to end up with a definite answer: that shape is the one a user can reach without naming any tag about storage, and refusing it outright would stop a declaration that works today for every other device.

The reproduction is a D4 script: the three declarations above with their inserts, as blocks of the `Orders` coverage script beside the ones that already cover a clustered key and a clustered order.
