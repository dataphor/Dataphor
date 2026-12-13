description: If a table ever reaches Dataphor's catalog without any rule saying which of its columns identify a row, the first query that mentions it kills the whole server process rather than reporting an error. Nothing produces such a table today; a guard would make sure a future change in that area fails with a message instead.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Schema/Device.cs, libraries/SQLDevice/Source/SQLDevice.cs
repro: verified
severity: edge-case
likelihood: contrived
tradeoffs: Nothing on any path today can put a base table variable with no keys into the catalog, so the guard is code that cannot fire and a maintainer may reasonably say the three places that already prevent it are the real protection and that the next person to work on key inference will meet this in a minute of debugging rather than a day - but weigh that against the second trigger below, which needed no keyless table variable and killed the process in ordinary use.
----
## What happens

A base table variable with no keys at all - not a key with no columns, which is legal and in use, but an empty key list - sends the compiler into unbounded recursion. `Compiler.EmitEqualNode` falls back to `iCompare(...) = 0` when it finds no `iEqual` for the operands, and builds that `=` through `EmitBinaryNode`, which comes back to `EmitEqualNode`; with such a table variable in the expression the pair never terminates, and the process dies with a .NET stack overflow, which no `catch` can intercept. In a server that is every session, not one query.

Measured on 11 December 2026, on the code at `c8590914` with one line of `SQLDevice.GetDeviceCatalog` disabled so that a reconciliation adopted two PostgreSQL tables with no key imposed. `Count(<either table variable>)` and `Script('<either name>')` each killed the process; the same instance answered `1+1` and `Count(System.Objects)` normally either side. The disabled line was a throwaway probe and was never in the tree.

## Why it cannot happen today, and why that is thin

Three places stop a keyless base table variable existing, and each is a separate accident of history rather than one rule:

- `Compiler.cs:4393` refuses one from `create table` - *key required* - after `CheckSupported` and the key compilation have run.
- `Compiler.InferKey`, reached through `EnsureKey`, gives every other engine-built table variable a key, which for a table in a device is over the columns the device can compare and may legitimately have no columns at all (`bug-a-keyless-table-of-pictures-cannot-be-created-in-a-device`).
- `SQLDevice.GetDeviceCatalog` imposes a key on each adopted table that declares no unique index of its own.

The third of those is the one being changed: `bug-an-excluded-column-costs-a-reconciled-table-its-key` makes the imposition conditional, which is exactly the shape of change that produces a keyless table variable if the matching refusal is left out. That ticket adds the refusal on the SQL devices' adopt path for its own reasons; what is missing is the invariant underneath it.

## What would hold it

The seam, not the symptom: a base table variable with no keys should be refused where one would enter the catalog, with the error the engine already has for the case (`SchemaException.Codes.KeyRequired`, 113229, *unable to determine a clustering order for table variable "{0}" because it has no non-sparse keys defined* - or a clearer message if one is added). `Device.CreateDeviceTableInServer` is where every device's reconciliation inserts one, and it already calls `CheckSupported` on the way; `Compiler.FindClusteringKey` and `FindClusteringOrder` already raise 113229 when asked for an order, which is evidence that the rest of the engine expects a key to be there rather than that it copes without one.

The recursion itself is worth a look while there: a fallback that can reach its own starting point is a hazard beyond this one trigger, and whether `EmitEqualNode` should give up rather than recurse when `iCompare` resolves to nothing is a question about that pair rather than about keys.

## A second trigger for the recursion, found 2026-12-12

The recursion does not need a keyless table variable. It fires whenever an operator the compiler needs cannot be resolved where it is asked for, and a catalog object whose recorded dependencies are incomplete is one way to arrange that - no keys are missing and nothing is contrived about it.

Measured on `modernization` at `9a454288`, with the engine driven by hand and nothing patched: three statements, on the default device, with one `Integer` column -

```
create table A { PID : Integer, key { PID } };
insert row { 1 PID } into A;
create table B from (A);
```

Then a second server over the same instance directory: the first statement mentioning `B` prints `Stack overflow.` and a 6,787-line trace whose repeating pair is `Compiler.EmitEqualNode` / `Compiler.EmitBinaryNode`, 3,358 times each, under `ServerCatalogDeviceSession.LoadCatalogObject`. A statement mentioning `A` in that same second process answers normally. The cause is that `B` was written into the catalog store recording 2 dependencies where `A` records 11, so the key constraint its stored definition makes the loader compile is built against operators that are not there; `bug-a-copied-key-is-enforced-only-by-the-storage` owns that cause and closes this route.

Two things this changes for the ticket above. The recursion is reachable today in ordinary use, not only through a probe, so the closing paragraph of the section above, which treats it as a side question, is understating it: it is the difference between an error message and a dead server, and it is the only one of the two halves of this ticket with a demonstrated normal-use trigger. And closing the route (that other ticket) removes this trigger without touching the recursion, so after it lands the hazard is again latent - which is an argument for the guard, not against it, since what made this instance survivable was luck about which operator was missing.

A guard here is also cheap to state: `EmitEqualNode` reaching its own starting point means neither `=` nor a usable `?=` was found for the operands, which is a resolution failure and has an error. Giving up with that error, rather than recursing, turns every member of this class - this trigger, the keyless one above, and whatever the next one is - into something a person can read.
