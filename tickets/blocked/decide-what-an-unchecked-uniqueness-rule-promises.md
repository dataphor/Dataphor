description: A table can tell Dataphor not to check one of its uniqueness rules, promising that the application keeps the values unique itself. Two parts of the product read that promise in opposite ways - one relies on it, one refuses to - and the engine's own internal tables depend on it being relied on. One sentence of documentation has to settle which reading is right before three open defects can be fixed.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: docs/reference/tags.md, src/engine/DAE/Schema/SystemCatalog.d4, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Data/NativeTable.cs, src/engine/DAE/Runtime.Instructions/RestrictNode.cs
----
**Blocked because the specification is contradictory.** What unblocks it: a decision on one sentence - when a key carries `DAE.Enforced = "false"`, may the engine rely on the values being unique? Accept or edit the proposed wording below and this returns as an ordinary fix ticket.

**Revisited 2026-12-17 against the owner's statement that upgrading an existing server, and especially an existing catalog, is not a requirement.** Still blocked: this is a question about what the tag means, not about carrying anything forward. What the statement removes is one objection to the *unrelied-upon, refusing* alternative: the system catalog's keys are declared in `SystemCatalog.d4`, which is source, so they could be re-tagged with no existing catalog to reconcile. The engine would then check about a hundred keys on every catalog write, which it skips today. The other half of that objection, refusing a `create table` that works today, is about application text rather than a stored catalog, and still stands. The recommendation, *trusted*, rests on its other two reasons and is unchanged.

## The question in plain terms

A key is a uniqueness rule: no two rows of the table may carry the same values in the key's columns. The tag `DAE.Enforced = "false"` on a key tells the Dataphor server not to check that rule. There are two things that can mean, and the product currently does both:

- **Trusted.** The application guarantees uniqueness and the server takes it at its word: it skips the check as a cost saving, and still plans, sorts and physically stores the table as though the values identify a row.
- **Unrelied-upon.** The server must not depend on anything it does not check, so as far as every other part of the server is concerned two rows may share those values.

## The evidence on each side

**The engine's own internal tables are declared the trusted way.** `src/engine/DAE/Schema/SystemCatalog.d4` gives every key of every catalog table `static tags { DAE.Enforced = "False" }` - `TableVars`, `BaseTableVars`, `ApplicationTransactions` and the rest, around a hundred keys - because the catalog's own store already guarantees uniqueness and re-checking it in the engine would be waste. Every one of those keys really does identify a row, and the engine relies on it: it is what the rows of each catalog table are kept in and what a lookup by name or id seeks on. Measured 2026-12-14: an engine changed to skip unenforced keys when choosing the key a table's rows are kept in cannot start a server at all - building a test server failed with *Unable to determine a clustering order for table variable "System.TableVars" because it has no non-sparse keys defined*.

**Two changes already shipped in 4.0 read it the other way.** `Compiler.IsOrderUnique` (`src/engine/DAE/Compiling/Compiler.cs:3618`) and `NativeTable.AccessPaths` (`src/engine/DAE/Runtime.Data/NativeTable.cs:197`) were both changed to treat an unenforced key as one that does not tell two rows apart, each with a remark saying so, under `bug-sorting-by-an-unenforced-key-column-fails`. The reason was concrete: a table whose data broke the promise could not be sorted by the unenforced key's columns, failing with an internal error naming nothing. Both changes are conservative in themselves - they add a tie-break column rather than removing one - which is why neither broke the catalog.

**The reference manual does not settle it.** `docs/reference/tags.md` says only that the tag "disables constraint validation in the Dataphor Server for the given constraint". It says nothing about whether two rows may then share the values, which is exactly the question.

## What is waiting on the answer

Three open defects, all measured on 2026-12-14 at `06463dc4` through an in-process engine with no database server:

| Shape | What happens now |
|---|---|
| `{ A : Integer, B : Integer, key { A } tags { DAE.Enforced = "false" } }` - the table's only key is unenforced | `(1, 1)` is accepted and `(1, 2)` is refused with *Internal Index Error: "Duplicate key violation."* |
| The same key tagged `DAE.IsClustered = "true"` as well, beside an ordinary `key { B }` | the same refusal |
| `{ A : Byte, U : Byte, key { A }, key { U } tags { DAE.Enforced = "false" } }` on the in-memory device, holding rows that **keep** the promise | `Count(T where U = 10)` does not compile: *Index was outside the bounds of the array*, naming nothing. This one needs no storage tag and no duplicate data to reach - any table in `System.Temp` with an unenforced key has it. Recorded as an arm of `debt-a-seek-needs-a-condition-per-claimed-column` |

Under *trusted*, the first two are the application breaking its own promise and the defect is only that the engine reports it as an internal error instead of naming the table and the key; the third is a plain coding fault in how a lookup is built, already ticketed. Under *unrelied-upon*, all three need the engine to stop depending on such a key - and for the first shape there is then nothing left to depend on, so either the declaration has to be refused or something has to be invented to put in its place.

## Proposed answer: trusted

Add to the `Enforced` section of `docs/reference/tags.md`, after the sentence that is there:

> A key the server does not enforce is still a key: the application guarantees that its values identify a row, and the server plans, orders and physically stores the table as though they do. Where the guarantee is broken the server reports the row it cannot store or the order it cannot complete rather than accepting the duplicate. A key the server must *not* rely on is a sparse key (`DAE.IsSparse = "true"`), which says outright that rows leaving a key column empty are exempt from the rule.

Three reasons. The engine's own catalog has used the tag this way since before the port, on about a hundred keys, and is the largest body of evidence about what it was meant to mean. The reference describes the tag as switching off *validation*, which is a cost saving, not as changing what data is legal. And it is the only reading under which the first shape in the table above has an answer that neither refuses a declaration the product accepts today nor needs a new mechanism invented for it.

What follows if this is accepted, as the fix ticket that returns:

- `Compiler.IsOrderUnique` and `NativeTable.AccessPaths` go back to counting an unenforced key as one that identifies a row, and the remarks that explain why they do not are removed. That also removes the extra tie-break column those changes append to every partial order over a catalog table's key.
- The failure that `bug-sorting-by-an-unenforced-key-column-fails` was filed for comes back for a table whose data breaks the promise, and has to be reported properly: the sort buffer and the in-memory device's clustered tree both refuse such a row today with *Internal Index Error: "Duplicate key violation."*, and both should name the table and the key instead. That ticket's coverage blocks in `Orders.d4` assert the old behaviour on a table whose promise is deliberately broken, so they have to be rewritten with it - which is a change to a test's expected values and needs saying out loud, since the rule here is normally never to touch one.
- `RestrictNode.DetermineIsSeekable` and `FindSeekOrder` keep treating an unenforced key as identifying at most one row, which is what they do now.

## The alternatives, and why they were not proposed

- **Unrelied-upon, refusing the declaration.** Where no key of a table identifies a row, refuse the `create table` with the error the engine already gives a table whose only keys are sparse. Clean, and it closes the first shape where a user can read it - but it stops a declaration that works today, which this project's compatibility rule puts out of reach without exactly this decision. It also has to be squared with the catalog, whose tables would all be refused.
- **Unrelied-upon, inferring a key over every column.** Where no declared key identifies a row, have the engine quietly use all of the table's comparable columns as the key its rows are kept in - a relation holds no duplicate rows, so that always identifies one. Measured 2026-12-14: it does make all three shapes accept and read back their rows correctly. But it widens the order every read of such a table claims, and until the lookup fault in the third shape above is fixed a restriction by the table's own key then fails with the same internal error - so it buys one defect at the price of another, and it was the variant that broke the system catalog.

## If nothing is decided

The three shapes stay as they are. The first two are unusual declarations that nothing in the shipped libraries or samples has. The third is not unusual - any table in `System.Temp` with an unenforced key cannot be restricted by that key's columns - and it is reachable from plain D4 today, so it is the one that argues for settling this rather than leaving it.

## How reversible

The decision is a predicate read in three or four places plus the documentation sentence, so reversing the code is cheap. What is not cheap is reversing it twice: each reading changes what `create table` accepts and what a lookup by an unenforced key returns, both of which an application can see, so each change of mind costs a migration-note entry and a round of rewritten test expectations. It is worth settling once and writing down where the next reader of the tag will find it.
