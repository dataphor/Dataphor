description: When a table carries a uniqueness rule the server was told not to check and the data breaks it anyway, the server used to refuse the row with an internal storage error that named nothing. It now names the table, the rule and why the refusal is the application's own declaration being broken.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Data/NativeTable.cs, src/engine/DAE/Schema/Schema.cs, src/engine/DAE/Runtime/RuntimeException.cs, src/engine/DAE/Runtime/RuntimeException.resx, src/engine/DAE/Runtime.Data/OrderTables.cs, src/engine/DAE/Runtime.Instructions/DDLNodes.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4, tests/DAE.Server.Tests/coverage-manifest.json, docs/migration-notes/d4-language/keys.md, tools/docs-migration-notes/pages.tsv
difficulty: medium
----
## What landed

Two new error codes, raised where the in-memory device's own storage refuses a row whose key it already holds, with the storage structure's `IndexException` (117105) kept as the inner exception of both.

- **104241 `RowCannotBeStored`** — `Row cannot be stored in table "{0}" because another row already has the same values for {1}.{2}` — for a table variable a reader can look up in their own schema. `{1}` is the table's own key where the refusing tree is keyed on exactly that key's columns, and the tree's order otherwise; `{2}` is the sentence *That key is declared DAE.Enforced = "false", which promises that its values identify a row.*, present only where the key that was matched carries the tag.
- **104242 `RowsCannotBothBeKept`** — `Two rows have the same values for {0}, and nothing else tells them apart, so they cannot both be kept in the table this expression builds.` — for a private buffer, which has a generated name nothing can look up.

The catch is at two sites in `NativeTable`, which is the lowest layer that knows what the row was being stored *as*: `IndexInsert` (reached from `InternalInsert` for every tree, and from `InternalPopulate` when `Reconcile` builds a tree for a newly gained access path) and a new `IndexUpdate` helper, which the four `NativeRowTree.Update` calls in `InternalUpdate` that *move* an entry to a different key go through. The two calls that pass the old key as the new one are left calling the tree directly: `NativeRowTree.Update` compares the keys first and updates the data in place when they are equal, so they cannot reach its duplicate check. `NativeRowTree` is unchanged and goes on raising 117105 with the same text.

The named/unnamed test is a new `internal static bool Schema.Object.IsUniqueName(string)`, next to `GetUniqueName`/`NameFromGuid` which build such a name. **This is a file the implement ticket did not list** — see *Deviations* below for why `TableVar.Keys.Count == 0` could not be the test.

The `NOTE:` on `NativeTable.ClusteringKeyOrder` that said what the tag promises "is a decision for a human" is replaced: it now states that `FindClusteringKey` naming an unenforced key is *correct* under the decision and cites `docs/reference/tags.md`.

Three stale remarks elsewhere quoted the old message as current behaviour and were corrected to name the new codes: `DDLNodes.ValidateKeyOverExistingRows` (two paragraphs) and `OrderTables.SortTableBase.InternalOpen` (one).

## Deviations from the implement ticket, and why

Two, both from reading what the buffer sites actually construct, which the ticket asked for.

**The ticket's premise that a private buffer carries "columns and one order and no keys" is true of the sort only.** `UnionTable.InternalOpen` adds a key from `Node.TableVar.Keys.MinimumKey(true)`, `ExplodeTable.InternalOpen` adds a key over the sequence column, `ObjectMarshal.ToNativeOf` adds one over the first column, and `TableValue.CopyNativeTable` builds a `Schema.ResultTableVar` through `Program.EnsureKey`. So the number of keys cannot tell a buffer from a named table. What *can* is the name: all of those take `Schema.Object.GetUniqueName()`, which is `Object_` followed by a GUID with its hyphens replaced by underscores, and nothing else in the tree names a table variable that way. `IsUniqueName` tests that shape (prefix, then `Guid.TryParse` of the rest with the underscores put back) rather than a bare prefix match, so a user table literally named `Object_Something` is not mistaken for a buffer.

**The buffer branch is reachable, contrary to the ticket, and its message was reworded because of it.** The ticket expected no statement to reach it (every sort's order is completed, so it is already total) and said to implement the branch untested. A `table { ... }` literal reaches it: `TableSelectorNode.InternalExecute` materializes into a `LocalTable` over a `ResultTableVar` with a generated name and a key over every column, so a literal naming the same row twice is refused there. The ticket's draft wording — *The rows cannot be kept in order { U asc } because two of them have the same values for its columns, so that order does not tell them apart* — was premised on the buffer having only an order, and reads wrongly for a literal, where the user wrote no order at all. So 104242 names whatever the refusing tree is keyed on by the same rule 104241 uses (a key where there is one, an order otherwise) and its sentence no longer talks about an order. **Judgement call worth a second opinion: whether one code for both buffer shapes is right, or whether a literal deserves wording of its own.**

The second consequence is a test the ticket said not to add: the 104242 arm in `Orders.d4`. The ticket's "add nothing else" was written believing the branch unreachable; it is one statement, and it pins the half of the one `if` the other arm does not.

## Tests

Two blocks in `tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4`, beside the existing unenforced-key blocks, with the `Orders` note in `tests/DAE.Server.Tests/coverage-manifest.json` extended for both.

| Test | What it verifies |
|---|---|
| `TestUnenforcedClusteringKey`, insert then `CheckErrorCode(..., 104241)` | The reproduction: a duplicate in a key tagged `DAE.Enforced = "false"` on a table whose only key is that one is refused with 104241 rather than with the tree's own 117105. `CheckErrorCode` also fails where a code's message table entry does not resolve, so it holds the new `.resx` entry too. |
| `CheckErrorCode('select table { row { 1 A }, row { 1 A } };', 104242)` | The other branch of the same `if`: a buffer with a generated name reports 104242 and names what could not be told apart, with no table name in the message. Holds that `.resx` entry as well. |

Nothing else was added. No test for the codes being distinct, for `NativeRowTree` still raising 117105, or for `IsUniqueName` in isolation — the first two are what `CheckErrorCode` already covers and the third is exercised by both arms above, one per branch.

**Run** (implement-stage targeted set, all green, exit code 0 so the statement-change check passed too):

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests --no-build --filter "Name=Orders|Name=Tables|Name=TestSargabilityWithConversion|Name=Devices|Name=ScanTable|Name=DML|FullyQualifiedName~CopiedKeyEnforcementTest"
```

10 passed, 0 failed, 23 s. `Name=DML` and `CopiedKeyEnforcementTest` are beyond the ticket's filter: the update path changed, and that fixture's whole subject is which layer refuses a duplicate row. `python tools/docs-migration-notes/check_notes.py` reports 0 errors and `python tools/docs-size-check/check_size.py` 0 files over the limit.

## Measured by hand

All through `artifacts/layout/debug/bin/dataphor.exe d4 run --in-process` over a copied library folder, with no database server, 2026-12-18. Each table is `in System.Temp`.

| Declaration and statement | What it reports now |
|---|---|
| `{ A : Integer, B : Integer, key { A } tags { DAE.Enforced = "false" } }`, second insert with `A = 1` | *Row cannot be stored in table "General.S1" because another row already has the same values for key { A }. That key is declared DAE.Enforced = "false", which promises that its values identify a row.* caused by *Internal Index Error: "Duplicate key violation."* |
| The same key also tagged `DAE.IsClustered = "true"`, with an ordinary `key { B }` beside it | The same message. |
| `key { A }` unenforced with a clustered `order { B }` | The same message. The refusing tree here is the **non-clustered** one, keyed on `{ A asc }` exactly, because that key's order already contains the clustering key and so is its own access path - which is what the ticket asked to be verified before writing a key into the message. |
| `key { A }` unenforced, two rows, then `update ... set { A := 1 }` onto the other row's key | The same message, through `IndexUpdate` on the clustered tree. |
| `key { A }` unenforced with a clustered `order { B, C }`, two identical rows | *Row cannot be stored in table "General.S5" because another row already has the same values for order { B asc, C asc, A asc }.* - no tag sentence, the tree's key being no key of the table. This is the `key == null` arm, and the evidence that the conditional sentence is not built from a null and leaves no trailing space. |
| `select table { row { 1 A }, row { 1 A } }` | *Two rows have the same values for key { A }, and nothing else tells them apart, so they cannot both be kept in the table this expression builds.* caused by the same inner error. |

## Known gaps — worth a reviewer's attention

- **One combination has no reproduction**: an unnamed buffer whose refusing tree is keyed on an *order* rather than a key, which is the sort's shape. `Compiler.IsOrderUnique` completes every such order, so nothing reaches it; the expression that builds the message is the same one the named branch uses, and that one is measured (row 5 above). If `decide-what-an-unchecked-uniqueness-rule-promises` stops completing those orders, this becomes reachable and wants pinning there.
- **A key carrying no `DAE.Enforced` tag reaching this path** is covered only by inspection and by the `key == null` arm. An enforced key's constraint refuses the row before storage, so no statement found in this work gets an enforced, non-sparse key's duplicate as far as a tree. The sentence is gated on `key.Enforced`, a `bool` defaulting to `true`, so there is no null to build from.
- **`Reconcile`/`Truncate` and the application transaction's deleted-row twin** are by inspection only, as the ticket allowed. `Reconcile` reaches `IndexInsert` through `InternalPopulate` and the table variable is named, so it gets the 104241 message about a row that cannot be stored; the twin's name comes from the compiler's `create table`, not from `GetUniqueName`, so it reports its own name - which is generated-looking but resolvable.
- **`docs/modernization-plan/known-defects.md` K60 still says** the unenforced half of the clustering-key question "is a decision for a human, filed as `decide-what-an-unchecked-uniqueness-rule-promises`". That is now stale in the same way the `NativeTable` NOTE was, but the companion ticket already names that file in its `files:` and owns the semantic half, so it was left alone rather than half-corrected here.
- **The named branch quotes `TableVar.DisplayName`.** That is the precedent in this file's neighbours (`DDLNodes` uses it for constraint violations) and is the right answer for a session object and for an application-transaction mapping, but it has not been measured for either - only for a database-wide table, where it is the qualified name.
- **A key column under a non-default sort** is not distinguished: `KeyRefusedBy` compares column-name sets and ignores `OrderColumn.Sort`, so a tree whose order sorts a key column under a custom comparison still reports that key. Two values that differ but compare equal under such a sort would then be reported as "the same values". No statement in this tree reaches that - `AccessPathOrder` answers null for an order that sorts a clustering-key column differently - and chasing it looked like more machinery than the case is worth; raise it if you disagree.
