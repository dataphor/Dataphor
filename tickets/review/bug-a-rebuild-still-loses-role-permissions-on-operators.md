description: A rebuilt database used to silently lose the permissions an administrator had set on stored routines, because the export named them by a label that only meant something in the original database. The export now names the routine itself, so the permissions come across, and a replay that cannot find the routine stops instead of carrying on.
architecture: docs/modernization-plan.md#ws4-catalog-store
files: src/engine/Server/Server/Server.cs, tests/DAE.Server.Tests/StateScriptRoundTripTest.cs, docs/users-guide/security.md, docs/migration-notes/catalog-and-libraries.md, tools/docs-migration-notes/pages.tsv, docs/modernization-plan.md
----
## What changed

`Server.SaveSecurity` in [src/engine/Server/Server/Server.cs](../../src/engine/Server/Server/Server.cs) decides the form of the four right-assignment statements a server-state script carries, and both the account block and the role block go through one helper, so one change covers both.

**The two cursor expressions are now left joins onto `Rights`**, lifted into two named constants beside the helper, each projecting the grantee column as `Grantee` so that one helper reads both tables:

```
select RoleRightAssignments left join (Rights rename { Name Right_Name }) { Role_Name Grantee, Right_Name, IsGranted, Catalog_Object_ID }
select UserRightAssignments left join (Rights rename { Name Right_Name }) { User_ID   Grantee, Right_Name, IsGranted, Catalog_Object_ID }
```

The join is a **left** one so that an assignment whose right has no `Rights` row at all arrives with a nil `Catalog_Object_ID` instead of vanishing. The helper reads its four columns **by name** rather than by position, which is a departure from the ticket's wording ("reads its columns by position … the helper updated to the four positions") and is the reason the projection renames the grantee: a projection's column order is one less thing to depend on.

**`RightAssignmentStatement` is the new private method that decides the form**, in three arms:

| the assignment's right | what is emitted |
|---|---|
| `Catalog_Object_ID` is -1 (a standalone right) | the old `GrantRightToUser`/`RevokeRightFromUser`/`GrantRightToRole`/`RevokeRightFromRole` call, unchanged |
| `Catalog_Object_ID` names an object that resolves, and the right is one of that object's `GetRights()` | `grant`/`revoke` with `on <specifier>` and the one suffix in the right list, built as an AST and emitted through `D4TextEmitter` |
| `Catalog_Object_ID` is nil, or the object does not resolve, or the right is not one of its rights | a one-line comment naming the right, the grantee and the reason, and nothing executable |

The suffix comes from `rightName.Substring(objectValue.Name.Length)`, and the arm is guarded by `Array.IndexOf(objectValue.GetRights(), rightName) >= 0` — the engine's own composition of the name is what says both that the right really belongs to the object and what the suffix is. The grant/revoke operator names in the standalone arm are composed from `GranteeType` the way `Compiler.EmitRightNode` composes them, which is why the helper takes a `GranteeType` instead of the two operator-name strings it used to take.

**`GetObjectSpecifier`** builds the `CatalogObjectSpecifier`: an operator by rooted `OperatorName` with one `FormalParameterSpecifier` per operand carrying that operand's own `Modifier` and `DataType.EmitSpecifier(EmitMode.ForCopy)` — the shape `Schema.Operator.EmitDropStatement` already emits — and anything else by rooted `Name`. A role grantee is rooted too (the emitter writes it as an identifier); an account's is a string literal and is left alone.

Nothing public was added: the helpers are private and `Schema.Operator.Operands` and `Operand.DataType.EmitSpecifier` were already public.

## What it now writes

```
revoke { Execute } on .General.Probe(const System.Integer) from role .General.Reporters;
grant { Execute } on .System.Add(var list, generic) to role .System.User;
grant { Execute } on .System.Columns(const generic row) to role .System.User;
grant { Select } on .System.ApplicationTransactions to role .System.CatalogUser;
GrantRightToRole('System.CreateTable', 'System.User');
// Not carried forward: the grant of right General.NoSuchRight0000009999Execute to role General.InertReader - the catalog has no right of that name.
```

## Measured, end to end, 2026-12-07 (Debug, `dataphor d4`/`catalog export --in-process`)

- **The defect's own reproduction, cured.** Two catalogs built from nothing, the second shifted by a table created in an earlier run: `General.Probe0000002235` against `General.Probe0000002240`. Replaying the first's state script into the second left **one** row for the role, `General.Probe0000002240Execute` **revoked**, and `UserHasRight('ProbeUser', …)` answered `false`. (The ticket's pre-fix measurement of the same pair: two rows, the live one still granted, the answer `true`.)
- **A five-library catalog replays whole.** `System.Platform`, `SimpleDevice`, `Frontend`, `Sample.Common`, `Sample.DetailAdd` registered into two catalogs whose numbering diverges (`Frontend.Applications_DefaultDescription0000002784` against `…0000002922`); the 1,362-statement state script of the first replayed into the second reporting **1,362 successes and no error**. That exercises every operand form the shipped libraries use, `var` operands (`.System.Change(const generic cursor, const generic row, var generic row)`), bare-modifier generics (`.System.Debug.AttachProcess(System.Integer)`), typed and generic lists, rows, tables and cursors.
- **The loud failure.** `revoke { Execute } on .General.Missing(const System.Integer) from role …` reports *Unable to resolve operator reference ".General.Missing" with signature "(System.Integer)"*.
- **Size.** A bare catalog's role block is **111,135 characters** where the same 1,185 assignments in the old form compute to **87,262** - about 27% larger, not the fifth the ticket estimated. 1,176 of those 1,185 are object rights; 9 are standalone. The whole script is 111,425 characters.
- **Cost.** The whole of `ScriptServerState()`, measured as the difference between evaluating it and evaluating a constant on a freshly started in-process engine: **about 1.0 s** over the bare catalog and **about 1.8 s** over the five-library one (1,351 object right assignments). Recorded as a `NOTE:` tripwire at the resolve site, with what it would and would not buy to change it.

## Tests

| Case | What it verifies |
|---|---|
| `StateScriptRoundTripTest.StateScriptReplayedIntoARenumberedServerAppliesOperatorPermissions` (new) | the whole defect: the target's numbering is shifted by an object created in a run of its own before the operator is declared, the case **asserts the numbering diverged** before anything else, the whole state script replays raising nothing, `Users` and `UserRoles` compare row for row, both right-assignment tables compare under a key computed in C# from `Rights`, `CatalogObjects` and `Operators` that no numbering can change, and a member of the role is denied the operator's execute right in the rebuilt catalog as in the exporting one. It ends with the loud-failure assertion: the one statement of the script naming the operator, replayed after the operator is dropped, raises an error naming it |
| `StateScriptRoundTripTest.StateScriptDropsARightAssignmentThatAuthorizesNothing` (new) | the third arm. `GrantRightToRole` with a right that does not exist writes an inert row (that is how the old export's own statements made them); the script must carry the comment and **not** a statement that would write the same dead row into the next catalog |
| `StateScriptRoundTripTest.StateScriptReplayedIntoAnotherServerReproducesSecurity` (unchanged) | left exactly as it was, two servers from nothing, all four tables whole-table |

**The new case was proved to have teeth**: with `RightAssignmentStatement` temporarily forced to the pre-fix operator-call form, it fails on *"the role right assignments differ between the exported server and the server the state script was replayed into"* while the pre-existing case still passes. The temporary patch was reverted and the build is clean (`grep -c TEMPORARY` is 0).

`ReadTable`'s session plumbing was factored into `ReadCursor<T>` so the three new readers (`ReadRightAssignments`, `StableRightDescriptions`, `ReadPairs`) share it rather than copying twenty lines each; `Describe` is unchanged in what it produces.

## Validation run

```
dotnet build Dataphor.slnx                                                    # 0 errors
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~StateScriptRoundTripTest|FullyQualifiedName~StoreRebuildWorkflowTest|FullyQualifiedName~CliCatalogCommandTest|Name=Security|Name=SecurityLibrary|FullyQualifiedName~SystemRight"
```

22 tests, 22 passed, 1 m 43 s. That is the ticket's named filter plus `SystemRight*` (the two fixtures about the system rights this code now reads differently). No pre-existing failure was met, so `tickets/.pre-existing-error.md` was not written. The three round-trip cases cost 4 s, 11 s and 13 s.

Docs checks: `python tools/docs-migration-notes/check_notes.py` → 256 entries on 19 pages, 0 errors; `python tools/docs-size-check/check_size.py` → 43 files, 0 over the limit (`catalog-and-libraries.md` 3,253 words of 4,000, from 2,858); `python tools/docs-link-check/check_links.py` → 4,159 links, 0 errors.

## Docs changed

- **[docs/users-guide/security.md](../../docs/users-guide/security.md)**, the *Catalog Object Rights* paragraph: the first two sentences stay (the name still carries the identifier), the advice to re-apply operator grants by hand is gone, and what replaces it is that the script names the object, that the grants survive, and that the consequence to plan for is the other direction - a replay stops where the object has not been created yet, so register the libraries and replay their per-library exports first.
- **[docs/migration-notes/catalog-and-libraries.md](../../docs/migration-notes/catalog-and-libraries.md)**: a new entry for this change naming the three things a deployment notices (the statements change shape, a replay can now fail where it used to write an inert row, the script grows by about a quarter) plus the dropped inert row, with `Look for` = `` `ScriptServerState`, `--server-state`, `GrantRightToRole`, `RevokeRightFromRole` ``; and the stale last paragraph of the role-rights entry, which stated this hole as a remaining limitation, now points at the new entry by its opening words, as does the tail of its *What to do* cell.
- **`tools/docs-migration-notes/pages.tsv`**: the edited entry's new key (`b107b6438fdb`, was `32ce17fd8594`) and a line for the new entry (`c63e5e772095`).
- **[docs/modernization-plan.md](../../docs/modernization-plan.md)** line 751, beyond the ticket's `files:` list: the WS4 defect record's last sentence said this hole was open and filed, and that the user's guide carried the workaround. It now records the fix, what the test case does, and the two things the ticket left out of scope.

## What review should look at

- **The second `NOTE:` at the role block was replaced, as the ticket asked, by a plain comment rather than another `NOTE:`** - it explains the left join rather than flagging a conditional concern, and `NOTE:` is this project's tripwire tag. The kept first `NOTE:`'s measured figure was stale the moment this landed and was re-measured: 109 KB where it said 86 KB, with the old figure kept beside it.
- **The loud-failure assertion lives inside the renumbered case** rather than in a case of its own, to avoid two more server starts for one `Assert.Catch`. It replays the one statement of the real state script that names the operator, after dropping the operator - not the whole script, because the statements before it would fail for reasons of their own against a catalog the script has already been replayed into. Judge whether that is the right trade.
- **The object resolution happens inside the open catalog cursor**, as `SaveDeviceSettings` next door already does. It was left that way rather than reading every row first and resolving after, because the pattern is the established one and because loading a library's operators from the store while a cursor is open on `RoleRightAssignments` is exactly what the five-library measurement above exercised. If review would rather have the two phases separated, the change is local.
- **`docs/architecture/command-line-tools/command-groups/catalog-group.md` got no line.** The ordering the new loud failure makes matter - libraries registered and their scripts replayed before the state script - is already what `dataphor catalog rebuild` does, so no mechanism changed; the consequence for a *hand-written* rebuild is in the migration note and the user's guide instead. Review may judge that the page wants a sentence.
- **Not in scope, unchanged**: making an operator's catalog name stable, renaming rights, making the four operators refuse a right that does not exist (an old state script has to keep replaying, and those operators are what replays it), and recording which assignments an administrator made rather than registration - the provenance column the kept `NOTE:` still proposes, which is what would let the script shrink.
