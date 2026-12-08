description: A rebuilt database used to silently lose the permissions an administrator had set on stored routines, because the export named them by a label that only meant something in the original database. The export now names the routine itself, so the permissions come across, and a replay that cannot find the routine stops instead of carrying on.
architecture: docs/modernization-plan.md#ws4-catalog-store
files: src/engine/Server/Server/Server.cs, tests/DAE.Server.Tests/StateScriptRoundTripTest.cs, docs/users-guide/security.md, docs/migration-notes/catalog-and-libraries.md, tools/docs-migration-notes/pages.tsv, docs/modernization-plan.md
repro: verified
----
## What landed

Every catalog object the server protects has a set of rights named after it, and for an **operator** - a stored routine - the object's catalog name is not the name the developer wrote: the server appends the identifier it handed the object, so a routine declared `Probe` is `General.Probe0000002235` and its execute right `General.Probe0000002235Execute`. Those identifiers depend on the order a catalog's objects were created in, so the same declaration in a catalog with a different history gets a different one. `Server.SaveSecurity` wrote each right assignment as `GrantRightToRole('<right name>', '<role>')`, all four of those operators accept a right that does not exist, and so a state script replayed into a rebuilt catalog wrote a row nothing would ever consult. The direction that mattered was the revoke: the library's own registration script re-granted the right under the new numbering, so the rebuilt catalog held a permission that had been deliberately taken away, and nothing said so.

`SaveSecurity` now reads both right-assignment tables joined to `Rights` - a **left** join, so that an assignment whose right has no `Rights` row at all arrives with a nil object identifier instead of vanishing - and one new private method, `RightAssignmentStatement`, decides the statement's form in three arms:

| the assignment's right | what is emitted |
|---|---|
| belongs to no catalog object (`Catalog_Object_ID` of -1): every `System.*` server right, every right made with `create right` | the old `GrantRightToUser`/`RevokeRightFromUser`/`GrantRightToRole`/`RevokeRightFromRole` call, unchanged, its name being author-given and already stable |
| belongs to an object that resolves, and is one of that object's own rights | `grant`/`revoke` with `on <object>` and the one suffix in the right list, built as a syntax tree and written out by `D4TextEmitter` |
| has no `Rights` row at all, or is not one of the rights of the object it is named for | a one-line comment naming the right, the grantee and the reason, and nothing executable |

So a bare catalog's script now reads

```
revoke { Execute } on .General.Probe(const System.Integer) from role .General.Reporters;
grant { Execute } on .System.Columns(const generic row) to role .System.User;
grant { Select } on .System.ApplicationTransactions to role .System.CatalogUser;
GrantRightToRole('System.CreateTable', 'System.User');
// Not carried forward: the grant of right General.NoSuchRight0000009999Execute to role General.InertReader - the catalog has no right of that name.
```

and the replaying catalog forms each right's name from the object *it* resolves. The suffix comes from the object's own `GetRights()`, which is where the server composed the name in the first place, so the arm is guarded by the same list that tells it the suffix. An operator is named by its declared name and full signature with each operand's own modifier - the shape `Schema.Operator.EmitDropStatement` already emits - because `Schema.SignatureElement.Equals` distinguishes `var` from the other modifiers and shipped libraries declare operators with `var` operands. Both halves of the script, the account's and the role's, go through the one helper. Nothing public was added.

The second effect of the defect is also closed: the inert rows earlier exports wrote into deployed catalogs are not passed on, each export having otherwise added its predecessor's.

**Documentation.** The paragraph in `docs/users-guide/security.md` that told an administrator to re-apply operator grants by hand after a rebuild now says the script names the object so the assignment survives, and names the consequence to plan for instead: a replay stops where the object has not been created yet, so register the libraries and replay their per-library exports first, which is the order `dataphor catalog rebuild` uses. `docs/migration-notes/catalog-and-libraries.md` carries a new entry for the three things a deployment notices - the statements change shape, a replay can now fail where it used to write an inert row, the script grows by about a quarter - and the stale last paragraph of the role-rights entry above it, which stated this hole as a remaining limitation, now points at the new entry. `tools/docs-migration-notes/pages.tsv` carries the new key for the edited entry and a line for the new one. The WS4 defect record in `docs/modernization-plan.md` records the fix, the test case and what stayed out of scope.

No page under `docs/architecture/` owns the contents of the state script, and the one page about the workflow, `docs/architecture/command-line-tools/command-groups/catalog-group.md`, describes a mechanism that did not change - `rebuild` already registers the libraries and replays their scripts before the state script - so neither was given text.

## What was measured (2026-12-07, Debug, in-process engine)

- **The defect's own reproduction, cured.** Two catalogs built from nothing, the second shifted by a table created in an earlier run: `General.Probe0000002235` against `General.Probe0000002240`. Replaying the first's state script into the second leaves **one** row for the role, the live right **revoked**, and `UserHasRight('ProbeUser', ...)` answers `false`. Before the fix the same pair left two rows, the live one still granted, and the answer `true`.
- **A five-library catalog replays whole.** `System.Platform`, `SimpleDevice`, `Frontend`, `Sample.Common` and `Sample.DetailAdd` registered into two catalogs whose numbering diverges; the 1,362-statement state script of the first replayed into the second reporting 1,362 successes and no error. That exercises every operand form the shipped libraries use - `var` operands, bare-modifier generics, typed and generic lists, rows, tables and cursors.
- **The loud failure.** `revoke { Execute } on .General.Missing(const System.Integer) from role ...` reports *Unable to resolve operator reference ".General.Missing" with signature "(System.Integer)"*.
- **Size.** A bare catalog's role block is 111,135 characters where the same 1,185 assignments in the old form compute to 87,262 - about 27% larger, not the fifth the fix ticket estimated. 1,176 of the 1,185 are rights on a catalog object.
- **Cost.** The whole of `ScriptServerState()`, as the difference between evaluating it and evaluating a constant on a freshly started engine: about 1.0 s over a bare catalog and about 1.8 s over the five-library one. Recorded as a `NOTE:` tripwire at the resolve site.

## Tests

| Case | What it verifies |
|---|---|
| `StateScriptRoundTripTest.StateScriptReplayedIntoARenumberedServerAppliesOperatorPermissions` (new) | the whole defect. The target's numbering is shifted by an object created in a run of its own, the case **asserts the numbering diverged** before anything else, the whole state script replays raising nothing, `Users` and `UserRoles` compare row for row, both right-assignment tables compare under a key computed in C# from `Rights`, `CatalogObjects` and `Operators` that no numbering can change, and a member of the role is denied the operator's execute right in the rebuilt catalog as in the exporting one. The review added an assignment on the same operator for an **account**, so both halves of the script take the object-anchored form here rather than only the role's. It ends on the loud failure: one of the two statements naming the operator, replayed after the operator is dropped, raises an error naming it |
| `StateScriptRoundTripTest.StateScriptDropsARightAssignmentThatAuthorizesNothing` (new) | the third arm. `GrantRightToRole` with a right that does not exist writes an inert row - that is how the old export's own statements made them - and the script must carry the comment rather than a statement that would write the same dead row into the next catalog |
| `StateScriptRoundTripTest.StateScriptReplayedIntoAnotherServerReproducesSecurity` (unchanged) | the pre-existing case, two servers from nothing, all four security tables whole-table |

The new case was proved to have teeth in the implement stage: with `RightAssignmentStatement` temporarily forced to the pre-fix operator-call form it failed on *"the role right assignments differ ..."* while the pre-existing case still passed.

## Review findings

The diff of `ticket(implement): bug-a-rebuild-still-loses-role-permissions-on-operators` was read before the handoff, and the engine was driven by hand to settle two questions the diff raised.

**Fixed in this pass (minor).**

- **An unreachable arm claiming to do something it cannot.** `RightAssignmentStatement` tested `ResolveCatalogObject` for nil and emitted a "not in the catalog" comment for it, and the method's remarks and the fix ticket's own table both described that as one of the three forms. `ServerCatalogDeviceSession.ResolveCatalogObject(int)` never answers nil: a miss in the catalog index goes to `LoadCatalogObject`, which raises `CatalogObjectLoadFailed`, and a hit whose name is not in the catalog raises `ObjectNotFound` from the `Schema.Objects` indexer. So an orphaned `Rights` row made the export **fail**, not comment, and the code said otherwise. The arm is gone and the remarks now say what happens and why it is right: failing loud is the correct answer for a damaged catalog, because demoting an assignment that may well be live to a comment on a guess is the very defect this method exists to fix. No behaviour changed - the throw was already what happened.
- **The account half of the change had no test over it.** A bare catalog has no right assignment on an account, so every object-anchored statement the suite exercised was a role's; the `to user '...'` form - a string literal where the role's is an identifier - rested on a hand measurement in the fix stage. The renumbered case now grants the account a right on the same operator (a suffix other than `Execute`, so that the account's own assignment cannot be what answers the `UserHasRight` assertions, an account's assignment being consulted ahead of its roles'), and the case's statement count went from one to two, which is what says the account half took the object-anchored form at all.

**Filed (major, pre-existing, verified).**

- **`bug-an-apostrophe-in-a-user-name-breaks-the-rebuild-script`** (`tickets/backlog/`). Five statements in `SaveSecurity` format their values into the statement text between apostrophes without doubling an apostrophe in the value. Verified end to end: `CreateUser('obrien', 'J. O''Brien', 'secret')`, then `ScriptServerState()` answers a line reading `CreateUserWithEncryptedPassword('obrien', 'J. O'Brien', '...')`, and replaying that line reports *Syntax error near ", "*. So a catalog holding one such account exports a script that cannot be replayed at all. A display name has no character rule on it, only a length, so this needs nobody to do anything odd; the same hole read from the other side is that a display name an application sets from user input is text a rebuild replays as an administrator. It is pre-existing and not this ticket's doing - the arm this ticket added is the one part of the method that cannot get it wrong, being built as a syntax tree and emitted by `D4TextEmitter`, which doubles the apostrophes - and that is why the ticket is filed at the level of the representation (rung 1: every statement the method writes goes through the emitter, so no hand-quoted literal exists to get wrong) rather than as five `Replace` calls. A `NOTE:` at the Users block names the ticket so the next reader of the method does not re-derive it.

**Checked and accepted as they stand.**

- **The object is resolved inside the open catalog cursor.** The handoff asked for a judgment. It stays: the block three above it in the same method already resolves a catalog object inside its own open cursor (`DeviceUsers`), the resolve releases its store connection in a `finally` so at most two are held at a time however many rows there are, and the five-library measurement is 1,351 such resolves against a live cursor on `RoleRightAssignments` with no error. What changed is volume, not the shape of the risk, and splitting it into two phases would buy nothing measurable.
- **The suffix derivation is total.** Every one of the seven `GetRights()` overrides in `src/engine/DAE/Schema/` composes its names as `Name + <suffix>`, so `rightName.Substring(objectValue.Name.Length)` cannot produce nonsense for a right the guard has already found in that list.
- **The `grant`/`revoke` form has the same effect as the operator call.** `Compiler.CompileSecurityStatement`'s list branch composes `<resolved object>.Name + <suffix>` and emits exactly the `GrantRightToRole`/`RevokeRightFromUser`/... node the old form emitted; `IsInherited`, `ApplyRecursively` and `IncludeUsers` are not consulted for a user or role grantee. So nothing about who may run the statement, or what it writes, changed with the form.
- **A nil `Catalog_Object_ID` really does mean "no `Rights` row".** `DAERights.Catalog_Object_ID` is `not null` in all three stores and -1 where the right is about no object, so the only nil the left join can produce is the non-match the arm reads it as.
- **The left join cannot pick up a second join column.** `Rights` is `{ Name, Owner_User_ID, Catalog_Object_ID }`, and after the rename its only column in common with either assignment table is `Right_Name` - which is also its key, so the join is many-to-one and the row count is preserved.
- **Docs.** Read every page the change touches and the ones it should have: no other page carried the "re-apply the operator grants by hand" advice, and `catalog-group.md` states no ordering claim that the new loud failure makes false.
- **Source hygiene.** `Server.cs` is 1,134 lines (`wc -l`), which is unremarkable in this tree; tabs, CRLF endings and the byte-order mark are preserved in both files. The long `<remarks>` blocks say why rather than narrating statements, which is this file's own established style.

**Tests cut: none.** Each of the three cases pins a distinct behaviour, and the pre-existing one is the project's record of correct behaviour for the identically-numbered case, which the stable-key comparison does not subsume.

**Tripwires recorded: none new.** The two concerns worth parking - the script's size and the per-assignment resolve cost - already have `NOTE:` tripwires at the role block and the resolve site, each with its re-measured figure.

## Validation

```
dotnet build Dataphor.slnx                                                    # 0 errors
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~StateScriptRoundTripTest|FullyQualifiedName~StoreRebuildWorkflowTest|FullyQualifiedName~CliCatalogCommandTest|FullyQualifiedName~CatalogStoreTest|FullyQualifiedName~CatalogRollbackSnapshotTest|FullyQualifiedName~SystemRight|Name=Security|Name=SecurityLibrary|Name=LibraryAdministration"
```

150 tests, 150 passed, 3 m 25 s - the implement stage's targeted set widened by one ring: the other catalog-store and catalog-rollback fixtures, and the `LibraryAdministration` coverage script, those being where a regression in what the engine writes or reads back about rights and catalog objects would show up. `StateScriptRoundTripTest` was run once more after the comment-only edit that followed (3 passed, 27 s). The part commands were not run: nothing in the diff is build or test infrastructure, and nothing in it is in the lexer, parser or compiler that every script goes through.

Docs checks: `python tools/docs-migration-notes/check_notes.py` gives 256 entries on 19 pages and 0 errors; `python tools/docs-size-check/check_size.py` gives 43 files and 0 over the limit; `python tools/docs-link-check/check_links.py` gives 4,159 links and 0 errors.

No pre-existing failure was met, so `tickets/.pre-existing-error.md` was not written.

## What stays out of scope

Making an operator's catalog name stable, and renaming rights: `Rights`, `RoleRightAssignments` and `UserRightAssignments` are catalog tables an application queries, and the generated names are in documents and scripts in the field. Making the four grant and revoke operators refuse a right that does not exist: an old state script has to keep replaying, and those operators are what replays it. And recording which assignments an administrator made rather than registration - the provenance column the `NOTE:` at the role block still proposes, which is what would let the script shrink.
