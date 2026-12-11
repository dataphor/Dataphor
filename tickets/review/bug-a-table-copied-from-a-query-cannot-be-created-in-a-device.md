description: Creating a table in a SQL Server or PostgreSQL database by copying the rows of a query used to fail when the query had a picture or document column in it. It now works, by identifying the new table the same way the engine already identifies one written out column by column.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Compiling/Compiler.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/goldens/devices/MSSQL/, tests/goldens/devices/PGSQL/, docs/migration-notes/d4-language.md, tools/docs-migration-notes/pages.tsv, docs/architecture/devices.md
difficulty: medium
----
<!-- resume-note -->
RESUME: A prior agent run on this ticket did not complete.
  Prior run: 2026-12-11T07:42:51.993Z (agent: claude)
  Log file: C:\Projects\DataphorModernized\modernization\tickets\.logs\bug-a-table-copied-from-a-query-cannot-be-created-in-a-device.review.2026-12-11T07-42-51-992Z.log
Read the log to see what was done. Resume where it left off.
If the prior run hit a timeout or repeated error, be cautious not to rush into the same situation.
<!-- /resume-note -->
## What changed, in one paragraph

D4 has two ways to put a table into a device. One names the columns (`create table T in MSSQLDevice { ID : Integer, Payload : Binary };`); the other takes its columns and its rows from an expression (`create table T in MSSQLDevice from (SomeQuery);`). Neither says which columns identify a row, so the engine works that out. The first form asks the device - it identifies the table by the columns the device itself can compare, which leaves a picture column out. The second form never asked: it copied the expression's own keys, which are the *engine's* inference and have included picture columns since the engine learned to order `Binary` and `Graphic`, and the device then refused to store such a key. Now the second form drops each copied key the device could not hold and falls back to the same device-aware inference when that leaves none, and the key it infers that way is compiled into a key constraint so the engine enforces it.

## The reproduction, measured

Confirmed on `modernization` before the fix, by running the new corpus cases with the narrowing call commented out, then restoring it:

```
SetUp : Alphora.Dataphor.DAE.Compiling.CompilerException : Table "MSSQLDevice.CreateFromKeyless" cannot be stored in device "MSSQLDevice.GoldenDevice" because the device does not support comparison for the type "System.Binary" of key column "PPayload".
```

Both SQL devices, identically. After the fix the same statements create the table and get `key { .PID }` (where an orderable column survives) or `key {  }` (where none does). No database server takes part in any of this.

## What the change is, by site

All of it is in the `from` arm of `Compiler.CompileCreateTableStatement`. `Schema.TableVar.CopyTableVar` and `Schema.Device.CheckSupported` are untouched.

- **`Compiler.NarrowCopiedKeysToWhatTheDeviceCanHold`** (new private helper beside `InferKey`, `src/engine/DAE/Compiling/Compiler.cs:3334`, called at `:4444`). Drops every copied key with a column the device answers no to from `SupportsComparison`, then adds `InferKey(plan, node.Table)` if that left none. Called immediately after `CopyTableVar`, so nothing downstream - the insert node built from the table variable, `CheckSupported`, the device's own create - sees a key the device could not hold. Nothing is narrowed in a loading context, for `InferKey`'s reason.
- **Whole keys are dropped, not trimmed.** A key with the offending column removed is a *stronger* constraint than the source's, and where a source has two keys and the device can hold one of them, trimming the second would produce a key of no columns beside a perfectly good `{ ID }`. Dropping keeps `{ ID }`. The helper's remark carries this.
- **The inferred key is enforced** (`src/engine/DAE/Compiling/Compiler.cs:4486`, the block after `CheckSupported`): `plan.PushGlobalContext()` / `if (!plan.IsEngine) CompileTableVarKeyConstraints(plan, node.Table)` / pop, mirroring `CompileCreateTableVarStatement`. That method skips `IsInherited` keys and every *copied* key is inherited, so this compiles a constraint for exactly the key the narrowing inferred and is a no-op for every other `create table ... from`. Measured: without it the statement below runs and lands the row (see the test note).
- **`Compiler.InferKey`'s remark** no longer names this ticket as an open gap; it now says that the `from` form reaches `InferKey` when none of its copied keys survived the narrowing.

## What a reviewer should go and check

- **The placement of the narrowing, before the insert node is built.** The call sits inside the region where the `from` arm has popped the creation object and the symbol window. One consequence worth a look: `SupportsComparison` calls `plan.AttachDependency` on the device's compare operator map when it answers yes, and `Plan.AttachDependency` is a no-op with no creation object pushed - so the narrowing itself attaches nothing. The `CheckSupported` call a few lines later re-asks `SupportsComparison` for every surviving key column *inside* the pushed region and does attach, which is why the end state matches the column-naming form. If that reasoning is wrong, the symptom would be a device compare operator map that can be dropped while a `create table ... from` table still depends on it.
- **`plan.EnsureDeviceStarted` is now called a few lines earlier than it was** (inside the helper at `:4444` rather than only at `:4475`). Every statement that reaches the helper would have started the device moments later anyway, so this should be invisible; it is the one ordering change in the arm.
- **Whether the narrowing should ever warn.** It silently substitutes a narrower key. The fix ticket considered and rejected a compiler warning: the column-naming form narrows silently and the two forms should behave the same, and a new message would be a new error code, which is a compatibility surface. The failure a user sees instead is the engine's own key violation, which names the key.
- **`docs/migration-notes/d4-language.md` stands at 3,977 of its 4,000 words** (measured 2026-12-11, up 16 from 3,961). Under the cap, but 23 words of headroom - the next ticket with an entry for that page still has to cut a child first, as `tools/docs-migration-notes/README.md` says. No new entry was added: the `Binary`/`Graphic` entry is the one whose claim changed, in both its *Change* and its *What to do* cell, and its `pages.tsv` key moved from `27845e45b8e6` to `9885245efde0` accordingly.

## Tests, and what each one verifies

Four new corpus entries in `tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs`, which is a shared corpus so both SQL devices get all of them, and one new assertion test. No database server is needed by any of them.

| Test | What it verifies |
|---|---|
| `Table.CreateFromKeyless` statement case (+ `tests/goldens/devices/{MSSQL,PGSQL}/Table.CreateFromKeyless.sql`) | `create table ... from (table of { PID : Integer, PPayload : Binary } { })` compiles at all, and the SQL shows the create plus a unique index over `PID` alone. Failed to compile before the fix |
| `Table.CreateFromBinaryOnly` statement case (+ its two goldens) | The same for a source of nothing but a picture column: the create, and no index, because the narrowed key has no columns. Failed to compile before the fix |
| `Table.CreateFromKeylessWithRow` statement case (+ its two goldens) | The same statement with one row in the source. Its golden carries the engine's generated key-check select *and* the insert, which is the SQL evidence that a constraint was compiled for the narrowed key; it is also the only case in the corpus that pins a `Binary` insert parameter |
| `DuplicateRowAgainstNarrowedKey` unsupported case | That the narrowed key is *enforced*. The recorder is armed to answer the key check with 0 - "a row is already there" - so the source's single row must be refused with error 104151, *Violation of insert transition for constraint "Key" defined on table "…"*. **Measured: with the `CompileTableVarKeyConstraints` call disabled this case fails with "expected error 104151, but the statement ran"**, so it pins the enforcement arm rather than passing either way |
| `TheKeyCopiedFromAnExpressionIsNarrowedToWhatTheDeviceCanHold` | What key each of the three new tables actually got, read out of `Script(ObjectName(...))`: `key { .PID }`, `key {  }`, `key { .PID }`. SQL that omits a column cannot say whether the key or the index lost it, which is why this is asserted separately - the same split the existing `TheInferredKeyIsOverWhatTheDeviceCanCompare` makes for the column-naming pair |

**No existing golden changed** - `git diff tests/goldens/` is empty and only the six new files are added. Every line of all six was read before committing.

**The copied orders were checked, as the ticket asked.** `Script(ObjectName(...))` of all three new tables carries no `order` clause at all (probed on 2026-12-11 and the probe removed), so `CopyTableVar`'s order copying is not in play for a table selector and there is no second question hiding behind `CheckSupported` not looking at orders.

## Known gaps, honestly

- **The engine's key-violation message for a *narrowed* key is not pinned by any automated test.** `DuplicateRowAgainstNarrowedKey` asserts the error *code* 104151, which is the key-of-no-columns shape. The custom-message shape (*The table T already has a row with PID (1).*, which a key with columns gets through `GetCustomMessageForKey`) was measured by hand in the fix stage and has no server-free home: the recorder answers one integer column and cannot be made to answer "present" for the second row and "absent" for the first.
- **Copied keys that *survive* the narrowing are still enforced by the storage alone.** Nothing in this change touches them; that is `bug-a-copied-key-is-enforced-only-by-the-storage` in `tickets/backlog/`, which resolves at this same site and names this ticket as its prerequisite. `docs/architecture/devices.md` and the new helper's remark both say so.
- **Nothing was run against a real database server.** The whole pass is the recorder, so what is pinned is the SQL the devices generate and the engine's own behaviour, not that SQL Server or PostgreSQL accepts the text. That is `test-device-live` and `LivePGSQLDeviceTest`'s job; the ticket's second option, a live PostgreSQL case, was not taken because the recorder route turned out to pin the enforcement arm directly.
- **`feat-let-a-sql-device-key-a-binary-column` is still the owner of "a device table of nothing but pictures holds one row".** This change makes the `from` form reach that state instead of failing; it does not improve the state itself.

## Tripwires parked

- `src/engine/DAE/Compiling/Compiler.cs:4482`, a `NOTE:` above the new `CompileTableVarKeyConstraints` call - it costs nothing per row today because the one key it compiles a constraint for is the one key the statement's source could not supply. If `CopyTableVar` ever stops marking a copied key inherited, which is what `bug-a-copied-key-is-enforced-only-by-the-storage` would have it do, this call starts compiling a constraint per copied key, and that is an extra read per row of the bulk copy people use this statement for.

## How to try it by hand

```
create device D ... ;            -- any MSSQLDevice or PGSQLDevice
create table T in D from (table of { ID : Integer, Picture : Binary } { });
Script(ObjectName('T'))          -- key { .ID }, where this used to be an error
create table U in D from (table of { Picture : Binary } { });
Script(ObjectName('U'))          -- key {  }, a table of one row
```

## Build and tests run

- `dotnet build Dataphor.slnx` - 0 errors, 203 warnings, which is the same count as `HEAD` before the change; none of them is in the new code.
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~DeviceTranslationGoldenTests|Name=CreateTableFrom|Name=BinaryComparison|Name=Tables|Name=Views|Name=Constraints|Name=DeferredConstraintsWithKeys|Name=JoinKeyInference|Name=KeyAffectingUpdate"` - 24 passed, 0 failed, 47 s. `CreateTableFrom.d4` is the coverage script for this very statement in the in-memory device, where nothing narrows (the memory device compares everything), so it is the net under "a `from` form whose key the device can hold is untouched".
- `python tools/docs-migration-notes/check_notes.py` - 306 entries on 26 pages, 0 errors. `python tools/docs-size-check/check_size.py` - 52 files, 0 over the limit. `python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt` - 4,218 links, 0 errors.
- No pre-existing failure surfaced, so no `tickets/.pre-existing-error.md` was written.

## What review should widen to

One ring out from the above: the rest of `tests/DAE.Server.Tests`'s compiler and schema fixtures, and the coverage scripts for every engine area a key-inference change could reach - the `Key*`, `Constraint*`, `Reference*` and `Insert*`/`Update*` scripts beside the ones already run, and `tests/DAE.Server.Tests`'s catalog fixtures, because a key compiled into a constraint is written into the catalog store and replayed by a rebuild. The diff touches the compiler, so it does not need the part commands; it changes one arm of one statement, not the lexer, parser or anything every script goes through.
