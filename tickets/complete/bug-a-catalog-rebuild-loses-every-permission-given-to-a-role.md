description: Permissions given to a group of accounts were lost when a database was rebuilt from its own scripts; the rebuild script now carries them, and a new test catches the next kind of state it forgets.
architecture: docs/modernization-plan.md#ws4-catalog-store
files: src/engine/Server/Server/Server.cs, tests/DAE.Server.Tests/StateScriptRoundTripTest.cs, tests/DAE.Server.Tests/StoreRebuildWorkflowTest.cs, docs/users-guide/security.md, docs/users-guide/security-posture.md, docs/modernization-plan.md, docs/migration-notes/catalog-and-libraries.md, tools/docs-migration-notes/pages.tsv
repro: verified
----
## What landed

`Server.SaveSecurity` opened four cursors and wrote a statement per row of each - accounts, device credentials, role memberships, and the rights assigned to each *account*. The fifth catalog table of the same shape, `RoleRightAssignments`, was never read, so every right an administrator granted to or revoked from a **role** was dropped by `ScriptServerState()` and a catalog rebuilt from an exported state script came back with the role rights a brand new catalog is created with.

`SaveSecurity` now writes a fifth block, appended after the account block so that nothing already in the script moved: `select RoleRightAssignments`, and per row `GrantRightToRole('<Right_Name>', '<Role_Name>')` where granted, `RevokeRightFromRole(...)` where not. Every row is emitted - granted and revoked alike, with no filter on role or right, and in particular **without** the `Role_Name <> 'System.User'` filter the memberships cursor above carries, because a right granted to or revoked from `System.User` is exactly the decision being carried.

The review pass turned the account block and the new role block into one call each on a shared `SaveRightAssignments` helper, the two being the same statement shape over the same three columns. The script it writes is unchanged, character for character: 87,937 characters on a server with no libraries registered beyond the automatic ones, the same number the implement stage measured.

Two `NOTE:` tripwires sit at the role block. The first records that emitting every row is deliberate, and why a filter on "system role plus system right" was rejected: the table records only role, right and flag, so nothing distinguishes an administrator's assignment from registration's, and the only sound way to shrink the script is to record provenance - a column on `DAERoleRightAssignments` across the three stores. The second records the hole the fix leaves, which the review found and measured; see the findings below.

**Documentation.** The three places that said this defect was open no longer do: the "not carried by a catalog rebuild script" paragraph is out of `docs/users-guide/security.md`, the "Re-run the revoke after a catalog rebuild" clause is out of the checklist item in `docs/users-guide/security-posture.md`, and the WS11 bullet in `docs/modernization-plan.md` records the fix, the fixture, the accepted size cost and the residual defect instead of naming this ticket as open. One migration-notes entry is in `docs/migration-notes/catalog-and-libraries.md` with its `tools/docs-migration-notes/pages.tsv` line. `docs/users-guide/security.md` gained a paragraph under *Catalog Object Rights* saying that an operator's rights are named for the catalog they were created in, which is the fact the residual defect turns on.

No page under `docs/architecture/` owns the contents of the state script, so none was given text.

## What was measured

- **The defect, reproduced at the test layer.** With the new block's cursor temporarily narrowed to yield nothing (`where false`, standing in for the pre-fix method), the new fixture failed as the fix ticket predicted: `RoleRightAssignments` **Missing (3)** - `General.RoundTripReader` / `System.CreateUser` granted, `General.RoundTripReader` / `System.CreateRole` revoked, `System.User` / `System.CreateServer` revoked - and **Extra (1)**, `System.User` / `System.CreateServer` granted, the row a new catalog creates for itself. The other three tables passed.
- **The script's size.** 535 characters before the fix, 87,937 after. The fixture prints that number on every run (`ScriptServerState() = … characters`), so a later reader can watch it move.
- **The round trip.** All four security tables compare equal, row for row, after replaying the state script into a second server - including the ~1,185 assignments the engine's own registration makes.

## The test

One fixture, `tests/DAE.Server.Tests/StateScriptRoundTripTest.cs`, one case, `StateScriptReplayedIntoAnotherServerReproducesSecurity` (about 10 s). It is both the reproduction of this bug and the generalized check that closes the class: nothing in `tests/` read `ScriptServerState()` before, so nothing caught a statement that stopped reproducing the state it was meant to.

| Test | What it verifies |
|---|---|
| `StateScriptRoundTripTest.StateScriptReplayedIntoAnotherServerReproducesSecurity` | `ScriptServerState()` taken from one server and replayed into a second, different server reproduces `Users`, `UserRoles`, `UserRightAssignments` and `RoleRightAssignments` row for row. The case makes one of each kind of decision the script must carry: a right granted to a role, a right revoked from a role, a right revoked from `System.User`, a right granted to a role and then reverted (so the case also pins that a reverted assignment needs no statement), and an account with a password, a role membership and a right of its own |

Two `TestServerInstance`s run in one process, and the roles are created on the target before the script runs - standing in for the library and `--library` exports a real rebuild replays first, which is also what the script's own `AddUserToRole` needs. The assertions compare whole tables rather than the handful of rows the case creates, which is what makes the fixture catch the next piece of security state the script forgets.

`StoreRebuildWorkflowTest` was not given assertions; it already proves a role's rights survive a *restart*, which is the behaviour next door and was never broken. Its `<remarks>` says which half of a rebuild it covers and points at the new fixture for the other half.

## Review findings

### What was checked

The implement diff (`ticket(implement): bug-a-catalog-rebuild-loses-every-permission-given-to-a-role`) was read before the handoff summary. Beyond reading it:

- **The column ordinals**, against the table's declaration in `src/engine/DAE/Schema/SystemCatalog.d4`: `Role_Name` (0), `Right_Name` (1), `IsGranted` (2). Correct, and the same shape as the account block's table, which is what let the two become one helper.
- **What the two operators require**, in `src/engine/Server/Runtime.Instructions/SecurityNodes.cs` and `src/engine/Server/Device.Catalog/ServerCatalogDeviceSession.cs`: the *role* must resolve or the statement raises; the *right* need not exist, for the revoke exactly as for the grant. The implement stage's `NOTE:` claimed this of the grant only.
- **What `select RoleRightAssignments` actually returns**, in `ServerCatalogDevice.cs`: the store view joins the assignment rows to `DAEObjects` for the role's name and does not join `Rights` at all, so a row naming a right that does not exist is returned like any other - and is therefore re-emitted by the next export.
- **Replay order.** `SaveSecurity` is the last thing `ScriptServerState` appends and the role block is the last thing `SaveSecurity` appends, so no statement in the script runs after a revoke the script itself emits. A rebuild replays as `Admin`, for which `UserHasRight` answers granted unconditionally, so the `CheckRight` inside each statement cannot refuse one.
- **Quoting, cleanup and types**: the role and right go into a single-quoted D4 literal exactly as the four blocks above do theirs, the cursor is closed in a `finally` and the row disposed by a `using`, and the `(bool)`/`(string)` casts match the declared column types. Nothing new on any of the four.
- **Source hygiene**: tabs, CRLF and the byte-order mark preserved in both source files; `Server.cs` is 1,002 lines and `SaveSecurity` 117, down from 1,011 and 153 after the extraction below.
- **The documents the change touched and the ones it should have.** `docs/users-guide/command-line-tools.md` describes `--server-state` by the kinds of thing it writes and needed nothing; `docs/architecture/command-line-tools/command-groups/catalog-group.md` names the three operators and not their contents; no page under `docs/architecture/` owns what the state script emits, which is why the implement stage gave none text, and that holds.

### Fixed in this pass

- **The fix added a fifth near-identical cursor block.** The account and role right-assignment blocks are isomorphic - same three columns, same two arms, same statement shape - so both now call one `SaveRightAssignments(localProcess, result, expression, grantOperatorName, revokeOperatorName)`. `SaveSecurity` lost 36 lines and the duplicated ordinal comments went with them. The emitted script is byte-identical: the fixture prints the same 87,937 characters it printed at the implement stage. The three blocks above are left alone, each resolving objects of its own.
- **The `NOTE:` was 17 lines and one of its three facts was half right.** It said that replaying the script onto a differently-numbered catalog "writes rows naming rights that are not there; they authorize nothing" - true of the row and false of the consequence, which is that the administrator's decision is not applied at all. Trimmed to the size-and-filter decision, with the identity hole stated accurately as a second `NOTE:` naming the ticket it is filed as.
- **The documentation claimed more than the fix delivers.** The migration-notes entry opened "The server-state script carries every right granted to or revoked from a *role*" and repeated the "they authorize nothing" framing; it now says which rights are carried, states what a lost revoke actually leaves behind, and its *What to do* cell distinguishes the hand-written grants that can now come out of a rebuild script from the ones that have to stay. The plan bullet records the residual. `docs/users-guide/security.md` gained the paragraph under *Catalog Object Rights* that an administrator needs in order to know which of their own grants will survive a rebuild. `check_notes.py` keys an entry by its opening words, so `pages.tsv` carries the new key (`32ce17fd8594`) in place of `32f7ed555a6b`.
- **The fixture's `<remarks>` did not say why its whole-table comparison is sound.** It is sound because both servers are built from nothing in one process and so number their catalog objects identically - which is also precisely what stops the fixture from seeing the defect below. Both halves are now written down there.

### Filed

- **`bug-a-rebuild-still-loses-role-permissions-on-operators`** (`tickets/backlog/`, `repro: verified`). A right on an operator is named for the catalog it was created in: `Operator.OperatorName`'s setter appends the object identifier, so a routine declared `Probe` is `General.Probe0000002222` and its execute right `General.Probe0000002222Execute`. Measured 2026-12-02 on two catalogs built from nothing, one with a single extra table created first: the same declaration is `0000002222` in one and `0000002234` in the other. Both `GrantRightToRole` and `RevokeRightFromRole` accept a right that does not exist and were run to confirm it - each reports success and leaves a row in `RoleRightAssignments` naming a right that is not there. So a state script replayed into a catalog with a different object-creation history does not apply its decision on an operator's right, and the direction that matters is the revoke: the library's own registration script re-grants the right under the new numbering, and the administrator's revoke is the statement that does not arrive. **969 of a bare catalog's 1,186 role right assignments are rights on operators** - 82% - so most of what the new block carries is in the affected class; the other 217 are system rights and table and view rights, whose names carry no number and which do replay. The inert rows are also re-exported, so each rebuild generation adds its predecessor's dead rows to the script.

  This is the same class of silent loss this ticket set out to fix, narrowed rather than closed, and it is a real latent defect rather than a tripwire: it is wrong the moment the workflow this release prescribes is run on a catalog that has a history. It is **not a regression** - the account half of the script has had the identical hole since 3.x, and before this fix the role half lost everything - and it is not something to fix inline, because the sound repair changes the form of the statements an exported script contains, which is a file deployments keep and replay. The ticket names the one site (`SaveSecurity`, now one helper for both blocks), the thread a fix would pull (`Rights.Catalog_Object_ID`, so an assignment can be written against the *object* rather than the generated right name), the constraint that stops the obvious alternative (operators overload, which is why the number is in the name at all) and the reproduction the fix owes.

### Weighed and left alone

- **The migration-notes page.** The handoff called the assignment arguable between `catalog-and-libraries.md` and `d4-language/printed-and-scripted-d4.md`. Left where it is: the page already holds an entry of the same kind about what a catalog built from scripts contains, and the reader this entry is for is running a rebuild, not reading printed D4.
- **The round trip covers security only.** `ScriptServerState()` also emits a server-settings and a device-settings block; both are empty on a test instance, so the fixture does not exercise them. Not filed - nothing has reported a defect in either block, and a ticket for coverage of a block with no known defect is below the filing bar. Recorded here so the next reader of the fixture knows its edge.
- **The whole-table comparison's failure noise.** The handoff worried that a numbering regression would fail the fixture on hundreds of rows. `Is.EquivalentTo` reports only the missing and extra rows - as the implement stage's own repro output shows (`Missing (3)`, `Extra (1)`) - so a failure names what differs rather than dumping the table. Not a finding.
- **The overlap with `65-security-password-storage-design`** (in `tickets/blocked/`), which also edits `SaveSecurity`. The advice stands: whichever lands second should read the other's diff. The conflict surface is smaller than it was, that design touching the two password blocks while this ticket's work is now confined to one helper and the two calls on it.
- **No test was added or cut.** The one case earns its 10 s - it is the reproduction of this bug and the only thing in `tests/` that reads `ScriptServerState()` - and the defect filed above needs its reproduction at a layer this fixture cannot reach today, two catalogs with different object-creation histories, which belongs with its fix and is named in that ticket.

## What was run

Build: `dotnet build Dataphor.slnx` - 0 errors, 204 warnings, all pre-existing (the one `CA1416` in `Server.cs` is in its event-log mapping, untouched by this ticket and present in the implement commit).

The implement stage's targeted set, plus one ring wider - the other `DAE.Server.Tests` fixtures over the catalog store and the rebuild, and the coverage scripts for every engine area the diff touches:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~StateScriptRoundTripTest|FullyQualifiedName~StoreRebuildWorkflowTest|FullyQualifiedName~SystemRightRegistrationTest|FullyQualifiedName~SystemRightRevocationTest|FullyQualifiedName~CliCatalogCommandTest|FullyQualifiedName~StoreContractTests|FullyQualifiedName~CatalogStoreTest|FullyQualifiedName~CatalogRollbackSnapshotTest|Name=Security|Name=SecurityLibrary|Name=SystemCatalog|Name=SystemCatalogOperators"
```

164 passed, 0 failed, 30 skipped, 3.5 minutes. The 30 skipped are `StoreContractTests`' SQL Server and PostgreSQL passes, which need a live database server this machine has none configured for. Added over the implement stage: `StoreContractTests`, `CatalogStoreTest` and `CatalogRollbackSnapshotTest` (the catalog store and its rollback, which the diff's cursors read) and the `SystemCatalog` and `SystemCatalogOperators` coverage scripts (the catalog tables the new block selects from). No pre-existing failure surfaced, so `tickets/.pre-existing-error.md` was not written.

The measurements behind the filed ticket were taken by hand against an in-process engine, `dataphor d4 run` and `dataphor d4 eval --in-process` over two instance directories, not by a fixture.

Doc checks: `python tools/docs-migration-notes/check_notes.py` (251 entries on 19 pages, 0 errors), `python tools/docs-size-check/check_size.py` (43 files, 0 over the limit), `python tools/docs-link-check/check_links.py` (4,054 links, 0 errors).
