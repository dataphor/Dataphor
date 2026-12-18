description: When a table carries a uniqueness rule the server was told not to check and the data breaks it anyway, the server used to refuse the row with an internal storage error that named nothing. It now names the table, the rule and why the refusal is the application's own declaration being broken.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Data/NativeTable.cs, src/engine/DAE/Schema/Schema.cs, src/engine/DAE/Runtime/RuntimeException.cs, src/engine/DAE/Runtime/RuntimeException.resx, src/engine/DAE/Runtime.Data/OrderTables.cs, src/engine/DAE/Runtime.Instructions/DDLNodes.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4, tests/DAE.Server.Tests/coverage-manifest.json, tests/DAE.Server.Tests/CopiedKeyEnforcementTest.cs, docs/migration-notes/d4-language/keys.md, tools/docs-migration-notes/pages.tsv
----
## What landed

Two error codes, raised where the in-memory device's own storage refuses a row whose key it already holds, with the storage structure's `IndexException` (117105) kept as the inner exception of both, so a handler matching on the old code still matches.

- **104241 `RowCannotBeStored`** — `Row cannot be stored in table "{0}" because another row already has the same values for {1}.{2}` — for a table variable a reader can look up in their own schema. `{1}` is the table's own key where the refusing tree is keyed on exactly that key's columns and the tree's order otherwise; `{2}` is the sentence *That key is declared DAE.Enforced = "false", which promises that its values identify a row.*, present only where the key that was matched carries the tag.
- **104242 `RowsCannotBothBeKept`** — `Two rows have the same values for {0}, and nothing else tells them apart, so they cannot both be kept in the table this expression builds.` — for a private buffer, which has a generated name nothing can look up.

The catch is at two sites in `NativeTable`, the lowest layer that knows what the row was being stored *as*: `IndexInsert` (every tree, on insert and on the population of a tree a `Reconcile` builds) and `IndexUpdate`, which the four `NativeRowTree.Update` calls that *move* an entry to a different key go through. `NativeRowTree` is unchanged and goes on raising 117105 with the same text. Three stale remarks that quoted the old message as current behaviour were corrected to name the new codes (`DDLNodes.ValidateKeyOverExistingRows`, `OrderTables.SortTableBase.InternalOpen`), and the `NOTE:` on `NativeTable.ClusteringKeyOrder` that said what the `DAE.Enforced` tag promises "is a decision for a human" now states that `FindClusteringKey` naming an unenforced key is correct under the decision the owner made.

Which of the two messages a table gets is `Schema.Object.IsUniqueName`, a new internal test of the shape of a generated name, asked together with `TableVar.IsSessionObject` — see the review findings below for why the second half is needed.

The whole of it is recorded for applications in `docs/migration-notes/d4-language/keys.md`.

## Tests

Three blocks in `tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4`, beside the existing unenforced-key blocks, with the `Orders` note in `tests/DAE.Server.Tests/coverage-manifest.json` extended for all three. Each asserts the error *code*, codes being the compatibility surface, through `CheckErrorCode`, which also fails where a code's message table entry does not resolve and so holds the new `.resx` entries too.

| Test | What it verifies |
|---|---|
| `TestUnenforcedClusteringKey`, insert then `CheckErrorCode(..., 104241)` | The reproduction: a duplicate in a key tagged `DAE.Enforced = "false"` on a table whose only key is that one is refused with 104241 rather than with the tree's own 117105. |
| `TestUnenforcedSessionKey`, the same declared as a session table, `CheckErrorCode(..., 104241)` | Added in review: a session table is created under a generated global name of the same shape as a private buffer's, and reported the buffer's message until this pass. |
| `CheckErrorCode('select table { row { 1 A }, row { 1 A } };', 104242)` | The other branch: a buffer with a generated name reports 104242 and names what could not be told apart, with no table name in the message. |

## Review findings

The implement-stage diff (`ticket(implement): name-the-key-a-duplicate-row-breaks`) was read before its handoff, then checked by running the code: every arm of the new message was re-measured by hand through `dataphor d4 run --in-process` over a copied library folder with no database server, 2026-12-18, and the review's own test ring was run once at the end.

**Major — one found, fixed in this pass.**

- **A session table got the private-buffer message, naming no table at all.** `DuplicateKeyError` told a table variable a reader can look up from a private buffer by the shape of its name alone (`Schema.Object.IsUniqueName`). A session table is not named by its author either: `Compiler.CompileCreateTableStatement` creates one under `NameFromGuid(Guid.NewGuid())` — the same shape — and keeps the name the application wrote beside it as the session object name, which is what `DisplayName` gives. Measured: `create session table SessT in System.Temp { A : Integer, B : Integer, key { A } tags { DAE.Enforced = "false" } }` with a duplicate insert reported *Two rows have the same values for key { A }, ... so they cannot both be kept in the table this expression builds* — no table name, and an expression the application never wrote. Fixed by asking `TableVar.IsSessionObject` as well; it now reports *Row cannot be stored in table "General.SessT" because another row already has the same values for key { A }.* with the tag sentence. The reproduction is the new `TestUnenforcedSessionKey` block. The remark on `IsUniqueName` claimed the shape meant "a name nothing declared and nobody can look up", which was the reasoning that produced the defect; it has been corrected to say what the shape does and does not tell a caller. An application-transaction table was checked for the same mistake and does not have it — its name is `.AT_<source>`, not a generated one, and its `DisplayName` is the source table's name, so it was always on the named branch.

**Major — one found, filed.**

- **A refused update loses the row it was moving.** `tickets/fix/bug-a-refused-update-loses-the-row-it-was-moving.md`. `NativeRowTree.Update` removes the old entry before it looks for the new key, so the duplicate it then raises arrives with the row already gone. Measured: two rows in a table with an unchecked key, `update LossT set { A := 1 } where B = 20` caught in its own statement's `try ... except` so the statement commits — the table afterwards holds one row, and the moved row is not in it. Let the error out instead and the enclosing rollback adds *Internal Index Error: "Key not found."* on top, raised out of `ServerProcess.InternalRollbackTransaction`, because the row it is compensating for is already gone. Not introduced here — the same mutation happened when the refusal was the tree's own 117105 — but this work is what turns the refusal into a message an application is invited to catch and carry on from, which is the path the loss is worst on. Filed rather than fixed because the fix is a design question, not a local one: checking before removing costs a third search on *every* update that moves an entry, the correct path included. Climbed the ladder first: the ticket is written as the invariant (a storage operation that fails leaves the structure as it found it, across all of a table's trees), not as the one statement that shows it, and it carries a second arm — `NativeTable.InternalUpdate` is not atomic across trees either, which no shape reachable today exercises. The insert path was measured *not* to have the problem, on the one shape where the refusing tree is not the first written. An enforced key was measured not to reach any of this: its key constraint refuses the statement first (104232) and the table is untouched. A `NOTE:` at `NativeTable.IndexUpdate` points the next reader of that method at the ticket.

**Minor — fixed in this pass.** The remark on `CopiedKeyEnforcementTest.AssertTheEngineRefusedItOverTheKey` said in the present tense that the device's index refusal "arrives as the generic runtime error wrapping Internal Index Error" — the sentence that explains why the code assertion tells the two layers apart, and no longer true now that the device refusal carries 104241. Corrected. (The same file's other mention of the old message is explicitly about what the case saw before an earlier fix and is left as the record it is.)

**Conditional — one, recorded as a tripwire, not filed.** The sentence about the `DAE.Enforced` promise is a `private const string` in `NativeTable` rather than an entry in `RuntimeException.resx`, where every other word the engine reports lives. Nothing in the tree is translated — one resx per exception class, no culture satellite anywhere — so it costs nothing now; if the messages are ever translated it is a string a translator would not be handed. `NOTE:` at the constant.

**Considered and not filed.**

- *`KeyRefusedBy` compares column-name sets and ignores `OrderColumn.Sort`*, which the handoff raised itself. Confirmed unreachable: `AccessPathOrder` answers null for an order that sorts a clustering-key column under a different comparison, so no tree of such a shape exists to refuse anything. Left as the handoff described it.
- *`IsUniqueName` matching a user table literally named `Object_<guid>`.* It parses the remainder as a `Guid` rather than matching the prefix alone, which is as narrow as a shape test can be; and after the session-table fix a false positive costs a table name in one error message, not correctness.
- *The two-argument `NativeRowTree.Update` overload is now called by nothing in the engine.* It delegates to the four-argument one with a null data row — verified, so passing `null` from `IndexUpdate` changed no behaviour — and removing a public member of a public class is a compatibility surface this ticket has no reason to touch.
- *Resource cleanup on the new throw paths.* `IndexInsert` builds its key and data rows with `ValuesOwned = false` because their values are borrowed from the source row, so the refused insert drops nothing; the `finally` blocks that dispose the wrappers still run when the catch rethrows. The refused *update* does drop the data row the tree took out of the entry, which is part of the filed defect, not a second one.
- *K60 in `docs/modernization-plan/known-defects.md`* still says the unenforced half of the clustering-key question is a decision for a human. Confirmed the handoff's reason for leaving it: `decide-what-an-unchecked-uniqueness-rule-promises` names that file in its own `files:` and owns the semantic half.

**Nothing found in** the `.resx` and `Codes` entries (both codes present, both messages resolve — `CheckErrorCode` proves it), the `{2}` placeholder (measured on both arms: the conditional sentence reads correctly after the full stop and leaves no trailing space when empty), the choice of catch filter (`IndexException.Codes.DuplicateKey` is the only code either call site can raise for this), the key-versus-order choice in the message (all three arms measured, including a tree keyed on an order that is no key of the table), thread safety (the error is built under the write lock the caller already holds and reads only the table variable), or the documentation, which was read rather than assumed: `docs/reference/tags.md` already promises in its `Enforced` section that the server "reports the row it cannot store", which is the specification this work satisfies, the migration note is in `keys.md` with its `Look for` cell naming `117105` and the old message text, and `python tools/docs-migration-notes/check_notes.py` reports 384 entries, 0 errors with `python tools/docs-size-check/check_size.py` 0 files over the limit.

**Tests cut: none, and that is deliberate.** Both blocks the implement stage added pin a branch of the one `if` that chooses the message, which is behaviour and not an implementation restatement; the review added the third, which pins the branch the defect above was in. Nothing here tests wiring, a getter, or a mock.

## Measured by hand

Through `artifacts/layout/debug/bin/dataphor.exe d4 run --in-process` over a copied library folder, no database server, 2026-12-18. Each table is `in System.Temp`. The first four rows are the implement stage's measurements, re-run against the reviewed code; the rest are the review's.

| Declaration and statement | What it reports |
|---|---|
| `key { A }` unenforced, duplicate insert | *Row cannot be stored in table "General.S1" because another row already has the same values for key { A }. That key is declared DAE.Enforced = "false", which promises that its values identify a row.* caused by *Internal Index Error: "Duplicate key violation."* |
| The same with `DAE.IsClustered` on that key and an ordinary `key { B }` beside it | The same message. |
| `key { A }` unenforced with a clustered `order { B }` | The same message, out of the **non-clustered** tree, which is keyed on `{ A asc }` exactly because that key's order already contains the clustering key. |
| `key { A }` unenforced with a clustered `order { B, C }`, two identical rows | *... the same values for order { B asc, C asc, A asc }.* — no tag sentence, the tree's key being no key of the table. The `key == null` arm, and the evidence the conditional sentence is not built from a null. |
| `select table { row { 1 A }, row { 1 A } }` | *Two rows have the same values for key { A }, and nothing else tells them apart, so they cannot both be kept in the table this expression builds.* |
| `create session table` with `key { A }` unenforced, duplicate insert | Before the review's fix, the buffer message above, naming no table. Now *Row cannot be stored in table "General.SessT" ...* with the tag sentence. |
| `key { A }` unenforced, two rows, `update` moving one onto the other's key, error caught and the statement committed | The 104241 message — and the table afterwards holds **one** row, the moved row gone. Filed as `bug-a-refused-update-loses-the-row-it-was-moving`. |
| `key { A }` **enforced**, the same update | *The table EnfT already has a row with A (1).* (104232), raised by the key constraint before storage; the table still holds both rows. |
| `key { A }` unenforced with a clustered `order { B }`, insert refused by the non-clustered tree | The table still holds its one original row by every read of it — the row count, a browse by the clustered order, and a restriction by the key all agree. The insert path is not torn. |

## Tests run

Built first (`dotnet build Dataphor.slnx`, 0 errors), then one run of the implement stage's targeted set widened by the fixtures a regression from this pass would show up in — the session-scoped and application-transaction scripts, because the change is to how a table variable's name is read, and the key-affecting-update and copied-key scripts, because the update path is wrapped:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "Name=Orders|Name=Tables|Name=TestSargabilityWithConversion|Name=Devices|Name=ScanTable|Name=DML|Name=SessionTables|Name=SessionAndProcessScopedTables|Name=ApplicationTransactions|Name=KeyAffectingUpdate|Name=CreateTableFrom|FullyQualifiedName~CopiedKeyEnforcementTest"
```

15 passed, 0 failed, 37 s. No part commands: the change is confined to the in-memory device's storage and to one name test, not to anything every script goes through. The full suite is CI's, which runs it in Debug and Release on the push that carries this.
