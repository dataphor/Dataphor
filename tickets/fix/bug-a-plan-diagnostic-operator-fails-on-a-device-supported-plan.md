description: Two operators that report how the server planned a query stop with an internal error naming nothing whenever the query was one a storage device answered for itself - which is the ordinary case for a plain query against a stored table - so a test script cannot ask about such a query at all.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/SystemNodes.cs
repro: verified
severity: edge-case
likelihood: unusual
tradeoffs: Both operators are diagnostics that only a coverage script or someone inspecting a plan calls, the failure is loud rather than silent, and settling what they should answer for a query the engine did not plan costs more thought than the one-line guard, so a maintainer may reasonably leave it until a test script needs the answer.
----
## What happens

`System.Diagnostics.GetRestrictionAlgorithm(expression)` answers the name of the algorithm the engine chose for a restriction - `SeekTable`, `ScanTable` or `FilterTable` - and `System.Diagnostics.GetJoinAlgorithm(expression)` does the same for a join. Both fail when the expression is one the storage device answered for itself, because there is then no engine-side algorithm to name:

```
GetRestrictionAlgorithm('TableVars where Name = ''System.TableVars''')
  A nil was encountered where a value was expected.
    caused by: Object reference not set to an instance of an object.
```

Measured 2026-12-14 through an in-process engine with no database server, over a copied library folder. The same expression with the device taken out of the picture answers normally - `GetRestrictionAlgorithm('(TableVars add { 1 X }) where Name = ''System.TableVars''')` is `SeekTable`, and `GetJoinAlgorithm('(TableVars add { 1 X }) join (TableDee add { 1 X })')` is `RightUniqueSearchedJoinTable`.

The message names no operator, no expression and no device, so the reader's first guess is that the expression is wrong rather than that the question does not apply to it. A coverage script that wants to assert the algorithm for a restriction has to know in advance whether the device will take it, and cannot assert anything at all where it does.

## Why

`RestrictNode.RestrictionAlgorithm` and `JoinNode.JoinAlgorithm` are set while the node determines its access path, and only on the branch taken when the device did *not* claim the node: a node the device answers has no algorithm and the field stays null. `SystemGetRestrictionAlgorithmNode.InternalExecute` and `SystemGetJoinAlgorithmNode.InternalExecute` read `.Name` off it without asking whether it is there (`src/engine/DAE/Runtime.Instructions/SystemNodes.cs:1158` and the node three lines below it).

One site, one shape, two copies of it. Whatever is decided applies to both.

## What it should do instead

The requirement is that asking the question of a device-answered expression gets an answer a reader can act on, rather than an internal error. What that answer is has not been settled; the candidates, for whoever takes this:

- **Say which device took it.** The most informative, and the operators already have the node in hand: the device is on it.
- **Answer a reserved name** such as `DeviceSupported`, which keeps the operator total and lets a script assert it like any other answer.
- **Raise a named error** that says the expression was answered by a device and so has no engine algorithm. The least useful to a script, but the smallest change in what callers can rely on.

Note that the first two change what the operator *answers* for input that used to fail, which is a compatibility surface: a D4 script somewhere may be relying on the failure, however unlikely that is. Whichever is chosen should get an entry in the migration notes.

## How it was found

Met while measuring `debt-a-seek-needs-a-condition-per-claimed-column`, which needed the algorithm for a restriction over a catalog table and got this instead. It is unrelated to that ticket's defect and outside its one code site, so it was left where it was found and filed here.
