description: Permissions given to a group of accounts were lost when a database was rebuilt from its own scripts; the rebuild script now carries them, and a new test catches the next kind of state it forgets.
architecture: docs/modernization-plan.md#ws4-catalog-store
files: src/engine/Server/Server/Server.cs, tests/DAE.Server.Tests/StateScriptRoundTripTest.cs, tests/DAE.Server.Tests/StoreRebuildWorkflowTest.cs, docs/users-guide/security.md, docs/users-guide/security-posture.md, docs/modernization-plan.md, docs/migration-notes/catalog-and-libraries.md, tools/docs-migration-notes/pages.tsv
repro: verified
difficulty: medium
----
## What landed

`Server.SaveSecurity` opened four cursors and wrote a statement per row of each - accounts, device credentials, role memberships, and the rights assigned to each *account*. The fifth catalog table of the same shape, `RoleRightAssignments`, was never read, so every right an administrator granted to or revoked from a **role** was dropped by `ScriptServerState()` and a catalog rebuilt from an exported state script came back with the role rights a brand new catalog is created with.

**The fix** is a fifth block in [src/engine/Server/Server/Server.cs](../../src/engine/Server/Server/Server.cs), appended after the account block (so nothing already in the script moved): `select RoleRightAssignments`, and per row `GrantRightToRole('<Right_Name>', '<Role_Name>')` where granted, `RevokeRightFromRole(...)` where not. Every row is emitted - granted and revoked alike, with no filter on role or right, and in particular **without** the `Role_Name <> 'System.User'` filter the memberships cursor above carries, because a right granted to or revoked from `System.User` is exactly the decision being carried.

A `NOTE:` tripwire sits at the new block and carries the three facts a later reader needs: that emitting every row is deliberate and why a filter on "system role plus system right" was rejected (the table records only role, right and flag - nothing says who made an assignment, so any such filter silently loses a class of administrator decision); that the only sound way to shrink the script is to record which assignments registration made, a column on `DAERoleRightAssignments` across the three stores; and that `GrantRightToRole` does not require the right to exist, so a replay onto a catalog whose objects are numbered differently leaves rows naming rights that are not there - harmless, and a property the account block has had since 3.x.

**Documentation.** The three places that said this defect was open no longer do: the "not carried by a catalog rebuild script" paragraph is out of [docs/users-guide/security.md](../../docs/users-guide/security.md), the "Re-run the revoke after a catalog rebuild" clause is out of the checklist item in [docs/users-guide/security-posture.md](../../docs/users-guide/security-posture.md), and the WS11 bullet in [docs/modernization-plan.md](../../docs/modernization-plan.md) (line 750) now records the fix, the fixture and the accepted size cost instead of naming this ticket as open. One migration-notes entry was added to [docs/migration-notes/catalog-and-libraries.md](../../docs/migration-notes/catalog-and-libraries.md) with its `tools/docs-migration-notes/pages.tsv` line; `check_notes.py` reports 251 entries, 0 errors, `check_size.py` 0 over the limit (that page is now 2,747 words against the 4,000 cap), `check_links.py` 0 errors.

No page under `docs/architecture/` owns the contents of the state script, so none was given text.

## What was measured

- **The defect, reproduced at the test layer.** With the new block's cursor temporarily narrowed to yield nothing (`where false`, to stand in for the pre-fix method), the new fixture failed exactly as the fix ticket predicted: `RoleRightAssignments` **Missing (3)** - `General.RoundTripReader` / `System.CreateUser` granted, `General.RoundTripReader` / `System.CreateRole` revoked, `System.User` / `System.CreateServer` revoked - and **Extra (1)**, `System.User` / `System.CreateServer` granted, which is the row a new catalog creates for itself. The other three tables passed. The cursor was restored and the solution rebuilt before the final test run.
- **The script's size.** 535 characters before the fix, 87,937 after, on a server with no libraries registered beyond the automatic ones. The fixture prints that number on every run (`ScriptServerState() = … characters`), so a later reader can watch it move.
- **The round trip.** All four security tables compare equal, row for row, after replaying the state script into a second server - including the ~1,185 assignments the engine's own registration makes, whose right names carry generated object numbers.

## The test

One new fixture, [tests/DAE.Server.Tests/StateScriptRoundTripTest.cs](../../tests/DAE.Server.Tests/StateScriptRoundTripTest.cs), one case, `StateScriptReplayedIntoAnotherServerReproducesSecurity` (about 10 s). It is both the reproduction of this bug and the generalized check that closes the class: nothing in `tests/` read `ScriptServerState()` before, so nothing caught a statement that stopped reproducing the state it was meant to.

| Test | What it verifies |
|---|---|
| `StateScriptRoundTripTest.StateScriptReplayedIntoAnotherServerReproducesSecurity` | `ScriptServerState()` taken from one server and replayed into a second, different server reproduces `Users`, `UserRoles`, `UserRightAssignments` and `RoleRightAssignments` row for row. The case makes one of each kind of decision the script must carry: a right granted to a role, a right revoked from a role, a right revoked from `System.User`, a right granted to a role and then reverted (so the case also pins that a reverted assignment needs no statement), and an account with a password, a role membership and a right of its own |

Shape worth knowing when reading it:

- Two `TestServerInstance`s in one process. The roles are created on the target **before** the script runs - that stands in for the library and `--library General` exports a real rebuild replays first, and the script's own `AddUserToRole` needs the role for the same reason.
- The assertions compare **whole tables**, not the handful of rows the case creates. That is the point: it is what makes the fixture catch the next piece of security state the script forgets. It is also what the reviewer should weigh - see the first gap below.
- `StoreRebuildWorkflowTest` was not given assertions; it already proves a role's rights survive a *restart*, which is the behaviour next door and was never broken. Its `<remarks>` now says which half of a rebuild it covers and points at the new fixture for the other half.

## Gaps and judgement calls for the reviewer

- **The whole-table comparison depends on two catalogs in one process numbering their objects identically.** About 850 of the ~1,185 registration-made assignments name a right whose name carries a generated object number (`System.AddUserToRole0000001019Execute`). They matched, which is what `bug-object-id-counter-is-process-wide` giving each engine its own generator buys. If that ever regresses, this fixture fails on hundreds of rows rather than on the three decisions the case makes - a true failure, but a noisy one to read. The `NOTE:` at the top of `TestServerInstance` about engine state shared between two servers in one process is the place a reader would start.
- **The migration-notes page assignment is arguable.** The fix ticket named `catalog-and-libraries.md` and that is where the entry went; it already holds an entry of the same kind ("A catalog built from scripts has one client type in `Frontend.ClientTypes`…"). The other candidate is `d4-language/printed-and-scripted-d4.md`, whose scope line in `tools/docs-migration-notes/README.md` names "an application that … rebuilds a catalog from scripts" as its reader. Moving it means moving its `pages.tsv` line too; the key is `32f7ed555a6b`.
- **The round trip covers security only.** `ScriptServerState()` also emits a server-settings block and a device-settings block; on a test instance both came out empty (only non-default settings and devices with class-definition attributes are written), so the fixture does not exercise them. A deliberate scope choice, not an oversight - but it means the fixture would not notice a device-settings statement that stopped reproducing its state.
- **Nothing was added over the CLI.** `CliCatalogCommandTest` is unchanged; it remains the only pass over the `export` verb, and it does not assert on the content of what `--server-state` writes.
- **Overlap with `65-security-password-storage-design`** (in `tickets/blocked/`): that design also edits `Server.SaveSecurity`, to change the form the passwords in the script are written in, and its own edge-case list asks for a round trip of `ScriptServerState()` and back in. **`StateScriptRoundTripTest` is that round trip** - that design can assert on it rather than build its own. Whichever of the two lands second edits a method the other changed, so read the other's diff first. This ticket was deliberately not gated on it.

## What was run

Build: `dotnet build Dataphor.slnx` - 0 errors (204 warnings, all pre-existing).

Targeted set, the filter the fix ticket named:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~StateScriptRoundTripTest|FullyQualifiedName~StoreRebuildWorkflowTest|FullyQualifiedName~SystemRightRegistrationTest|FullyQualifiedName~SystemRightRevocationTest|FullyQualifiedName~CliCatalogCommandTest|Name=Security|Name=SecurityLibrary"
```

20 tests, all passed, 1.4 minutes. That is the four fixtures named plus `CliCatalogCommandTest`'s cases and the two coverage scripts (`Security`, `SecurityLibrary`). No pre-existing failure surfaced, so `tickets/.pre-existing-error.md` was not written.

Doc checks: `python tools/docs-migration-notes/check_notes.py` (251 entries on 19 pages, 0 errors), `python tools/docs-size-check/check_size.py` (43 files, 0 over the limit), `python tools/docs-link-check/check_links.py` (4,054 links, 0 errors).

## Review suggestions

- Read the new block against the account block above it: same shape, same argument order (right first, role second), role name written exactly as the cursor returns it in a single-quoted literal.
- Weigh the `NOTE:`'s length. It carries three facts the fix ticket asked for and is long; if it should be shorter, the third fact (a grant does not require the right to exist) is the one with the weakest claim on this site, since the account block above has always had it.
- Re-run the targeted set plus one ring wider: the other `DAE.Server.Tests` fixtures around the catalog store and the rebuild, and the coverage scripts for the catalog area, since the diff touches what `ScriptServerState()` writes.
