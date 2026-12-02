description: Two of the permissions the database engine checks were never actually created, so every ordinary account could make the server open a network connection to any address it liked and no administrator could take that away. Both permissions are now created and still granted to everyone, so nothing an application does today changes, and a test catches the next one that goes missing.
architecture: docs/modernization-plan.md#ws11-security
files: src/engine/Server/Server/Server.cs, tests/DAE.Server.Tests/SystemRightRegistrationTest.cs, docs/users-guide/security.md, docs/users-guide/security-posture.md, docs/migration-notes/d4-transactions.md, tools/docs-migration-notes/pages.tsv, docs/modernization-plan.md
----
## What landed

`Server.InternalRegisterCoreSystemObjects` (`src/engine/Server/Server/Server.cs`) now inserts `Schema.RightNames.CreateServer` and `Schema.RightNames.CreateRight` beside the other fourteen system rights, and grants both to the role `System.User` - the role `CreateUser` puts every account into - beside the other seven grants. Four lines in one method, each where its constant sits in `Schema.RightNames`.

Until this build neither right existed, and `CatalogStore.UserHasRight` answers *granted* for a right it cannot find, so every account could already run `create server` and `create right` and no administrator had a right object to revoke. Creating the rights **without** granting them would have closed two statements that work today, which is the compatibility break the project's rules forbid without an explicit decision - so both are granted, behaviour is identical, and what is new is that either can now be revoked per account or per role. Tightening the default to granted-to-nobody stays the owner's call: `backlog/NEXT/debt-tighten-create-server-and-create-right-defaults`.

Two `NOTE:` comments at the site carry the two facts someone adding a seventeenth system right has to know: that this method runs only on a first-time start for a given catalog store, so a right added there never reaches an existing catalog; and why both new rights are granted rather than withheld.

**Tests.** `tests/DAE.Server.Tests/SystemRightRegistrationTest.cs`, two fixtures. `SystemRightRegistrationTest.TestEverySystemRightIsRegistered` holds the rights a newly created catalog has with no catalog object (`select Rights where Catalog_Object_ID < 0`) against the `Schema.RightNames` constants whose value begins with `System.`, read by reflection, asserted in both directions - so a seventeenth constant the registration block forgets fails the suite instead of silently opening a statement. `SystemRightRevocationTest.TestTheNewRightsAreGrantedUntilRevoked` pins the decision rather than the presence: an account created with `CreateUser` still runs `create right` and `create server`, and after `RevokeRightFromRole` takes `System.CreateServer` from `System.User` the same account is refused with `ServerException.Codes.UnauthorizedRight` (106157) while `create right` still succeeds.

**Documentation.** The system-rights list in [docs/users-guide/security.md](../../docs/users-guide/security.md) now has all sixteen; its *Rights the server checks but never creates* section became *The two rights that used to be missing*, with the revoke statements, the caution that `System.CreateRight` is the one an application is more likely to run, and the hand statements an administrator needs on a catalog created before this release. [security-posture.md](../../docs/users-guide/security-posture.md) was retitled and rewritten to match (it had stated the old behaviour as current and linked the replaced heading). One migration-notes entry on `docs/migration-notes/d4-transactions.md`, and the WS11 finding bullet in the plan records what landed.

## Review findings

Read the implement diff (`ticket(implement): system-rights-the-catalog-never-creates`) before the handoff. Checked: the registration and grant block against `Schema.RightNames`; `CatalogStore.UserHasRight`'s implicit-grant path and whether it should complain; `Server.SaveSecurity` / `ScriptServerState`, which the handoff claimed settled the rebuild question; both new tests as code; every document the change touched and the ones it should have; the catalog's actual rights, measured live.

### Major - one, filed

**A revoke of either right is not carried by a catalog rebuild script.** The handoff asked the right question about rebuild and got half the answer: it established that a server-state script emits no `create right`, so a rebuild cannot *collide* with the two new rights, and stopped there. The other half is that `Server.SaveSecurity` emits every **account's** right assignments and no **role's** - four cursors over accounts, device credentials, role memberships and account right assignments, and nothing over `RoleRightAssignments`. So `RevokeRightFromRole('System.CreateServer', 'System.User')` - now the only way to close that statement, and what both user's-guide pages tell an administrator to run - is silently dropped by `dataphor catalog export --server-state`, and a catalog rebuilt from that script has the right granted to every account again.

Measured 2026-12-02 on a catalog this build created, through the in-process CLI: with the revoke in place and visible in `RoleRightAssignments` (`IsGranted` false), the state script carried the account and the account's own `GrantRightToUser` and no statement about the role at all. Repeated with a role of a deployment's own: `ScriptLibrary` emitted `create role .General.RRReader`, the state script emitted the membership, and the permission given to that role appeared in neither.

Filed as `tickets/backlog/bug-a-catalog-rebuild-loses-every-permission-given-to-a-role` rather than fixed here. It is a different site from this ticket's diff, it is pre-existing, and the fix has three judgement calls in it (where the statements sit in the replay order, what reproduces a *reverted* assignment, how a library-qualified role name is written) plus the round-trip test that closes the class - the export-and-replay check the suite has nowhere today, which is what would have caught this. The ticket names the one site, carries the measurement, and names the overlap with `65-security-password-storage-design`, which reads the same method for a different reason.

### Minor - fixed in this pass

Three documentation edits, because the remediation this ticket documents does not survive the product's own upgrade path and an administrator reading those pages today would not know it:

- `docs/users-guide/security.md`: a paragraph after the revoke statements saying the revoke survives a restart but is not carried by a server-state script, with the date of the measurement and what to do until the defect is fixed.
- `docs/users-guide/security-posture.md`: the same, as a clause on the administrator's-checklist item that tells them to revoke. The checklist is read on its own, so the link to the section above is not enough.
- `docs/modernization-plan.md`: the WS11 bullet records the finding as the third fact this fix could not close, and names the ticket.

All three lines come out when that ticket lands; it lists them in its `files:`.

### Considered and not filed

- **Should `CheckRight` complain about a right the catalog does not contain?** The handoff declined it and the reasoning holds: the discriminator is sound (the sixteen constants arrive by name, every cache-only right arrives as an object-right suffix), but a complaint would say nothing on a catalog this build creates - the guard test covers that at build time instead - and would fire on every catalog created before this release, where both rights are legitimately absent and an administrator cannot silence it without the hand statements. No change.
- **Deriving the registration block from `Schema.RightNames` instead of hand-writing it**, which would make the omission unrepresentable rather than merely detected. It needs an attribute per constant to carry the grant, because only seven of the fourteen existing rights are granted to `System.User`, and that is more mechanism than the reflection guard - which already closes the class at test time - is worth. Not filed.
- **The guard's reverse assertion** (nothing in the catalog with no catalog object that `RightNames` does not declare) would be a false failure for a future system right created in D4 rather than by the C# block and so legitimately absent from `RightNames`. The engine has no such right, the failure message says exactly what happened, and the assertion is what catches a renamed constant - so it stays as it is. Worth knowing before adding a right in D4.
- **The order of `CreateUser` and `CreateRole` in the registration block** differs from their order in `Schema.RightNames`. Pre-existing, cosmetic, outside the diff.

### Tests

Nothing cut and nothing added. Both new fixtures earn their place under this project's rule: the guard is the class-level check for the defect, at the cheapest layer, and the revocation case pins the compatibility decision (granted until revoked) rather than restating the implementation - inserting the rights without granting them fails its first half, and a right that still did not exist fails its revoke. The revocation case's two `ExecuteScript` calls must stay separate: nested in one statement, the `ExecuteAs` session cannot see the uncommitted `System.User` membership and is refused for the wrong reason. The comment in the file says so.

### Empty categories

No tripwires recorded: the two `NOTE:` comments at the site are statements of fact a future editor needs, not conditional concerns, and the one conditional-looking thing found (the rebuild gap) turned out to be a defect that is wrong the moment the documented remediation meets the documented upgrade path, not an "if X later" - so it is a ticket. No accepted-tradeoff `NOTE:` was met at any site touched. No architecture page was owed text: no page under `docs/architecture/` describes the system-rights set, which the user's guide owns, and that page is updated. No pre-existing failures surfaced, so `tickets/.pre-existing-error.md` was not written.

### What I ran

`dotnet build Dataphor.slnx` - 0 errors.

```
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~SystemRightRegistrationTest|FullyQualifiedName~SystemRightRevocationTest|FullyQualifiedName~ServerLinkConnectionTest|FullyQualifiedName~ServerLinkUserRollbackTest|Name=ServerLink|Name=Security|Name=SecurityLibrary|FullyQualifiedName~StoreRebuildWorkflowTest|FullyQualifiedName~CatalogStoreTest|FullyQualifiedName~CatalogStoreConcurrencyTest|FullyQualifiedName~CatalogRollbackSnapshotTest|FullyQualifiedName~AdministratorPasswordWarningTest|FullyQualifiedName~ConnectionSecurityModeTest|FullyQualifiedName~ConcurrentDDLTest"
```

169 passed, 0 failed, 4 m 41 s. That is the implement stage's targeted set - the two new fixtures, the two server-link fixtures and the `ServerLink`, `Security` and `SecurityLibrary` coverage scripts, plus the three catalog-store fixtures it added - one ring wider: the catalog store's concurrency and concurrent-DDL fixtures, because the diff is in the block that runs when a catalog store is created, and the two other security-adjacent server fixtures (`AdministratorPasswordWarningTest`, `ConnectionSecurityModeTest`). No part commands: the change is four lines in one registration method plus one new fixture, not build or test infrastructure and nothing the lexer, parser or compiler sees. CI runs the whole suite on the push.

Live measurement, independently of the suite, through `dataphor d4` and `dataphor catalog` in-process on catalogs the current build created: `select Rights where Catalog_Object_ID < 0` returns **16** rows including both new names (it returned 14 on the previous build, which is the original defect reproduced), and the server-state export carries no role right assignment, as above.

Documentation gates: `python tools/docs-link-check/check_links.py` - 4,054 links, 0 errors. `python tools/docs-size-check/check_size.py` - 43 files, 0 over the limit. `python tools/docs-migration-notes/check_notes.py` - 250 entries on 19 pages, 0 errors.
