description: Two of the permissions the database engine checks were never actually created, so every ordinary account could make the server open a network connection to any address it liked and no administrator could take that away. Both permissions are now created and still granted to everyone, so nothing an application does today changes, and a test catches the next one that goes missing.
architecture: docs/modernization-plan.md#ws11-security
files: src/engine/Server/Server/Server.cs, tests/DAE.Server.Tests/SystemRightRegistrationTest.cs, docs/users-guide/security.md, docs/users-guide/security-posture.md, docs/migration-notes/d4-transactions.md, tools/docs-migration-notes/pages.tsv, docs/modernization-plan.md
----
## What landed

**The fix is four lines in one method.** `Server.InternalRegisterCoreSystemObjects` (`src/engine/Server/Server/Server.cs:788-826`) now inserts `Schema.RightNames.CreateServer` and `Schema.RightNames.CreateRight` beside the other fourteen system rights, and grants both to `_userRole` beside the other seven grants. Each new line sits where the constant sits in `Schema.RightNames` - `CreateServer` after `CreateDevice`, `CreateRight` after `CreateRole` - so the two lists read in the same order.

**The compatible option was taken, as the ticket instructed, and why it is the right one:** until this build neither right existed, and `CatalogStore.UserHasRight` answers granted for a right it cannot find, so every account could already run `create server` and `create right`. Creating the rights without granting them would therefore have closed two statements that work today, which is exactly the compatibility break the project's rules forbid without an explicit decision. Granting them to `System.User` - the role `CreateUser` puts every account into - leaves behaviour identical and makes both rights revocable per account or per role, which is the whole of what was missing. Tightening the default to granted-to-nobody stays the owner's call and is filed as `backlog/NEXT/debt-tighten-create-server-and-create-right-defaults`.

**Two `NOTE:` comments at the site.** The first says that this method runs only on a first-time start for a given catalog store, so a right added there reaches catalogs this build creates and no catalog that already exists, and points at the test and at the user's guide. The second says why both new rights are granted rather than withheld. Neither is a tripwire: they are the two facts a person adding a seventeenth system right has to know.

## Tests

Both in `tests/DAE.Server.Tests/SystemRightRegistrationTest.cs`, two fixtures in one file.

| Test | What it verifies |
|---|---|
| `SystemRightRegistrationTest.TestEverySystemRightIsRegistered` | The set of rights a newly created catalog holds with no catalog object (`select Rights where Catalog_Object_ID < 0 over { Name }`) is exactly the set of `Schema.RightNames` string constants whose **value** begins with `System.`, read by reflection. Asserted in both directions inside `Assert.Multiple`, so the failure message names the missing and the extra names. This is the guard for the class, not for the two instances: a seventeenth constant the registration block forgets fails the suite. |
| `SystemRightRevocationTest.TestTheNewRightsAreGrantedUntilRevoked` | An account created with `CreateUser` still runs `create right` and `create server` - the behaviour the compatible option preserves - and after `RevokeRightFromRole` takes `System.CreateServer` from role `System.User` the same account is refused `create server` with `ServerException.Codes.UnauthorizedRight` (106157), while `create right` still succeeds. This pins the decision, not just the rights' presence: inserting without granting would fail the first half, and a right that still did not exist would fail the revoke. |

**Watched it fail first.** Before the fix the guard reported `But was: < "System.CreateRight", "System.CreateServer" >`, which is the ticket's reproduction turned into an assertion.

Two things a reviewer should know about the test design.

- **The reflection rule is on each constant's value, not on its declaration order or position.** `Schema.RightNames` also holds the object-right suffixes (`Alter`, `Drop`, `Execute`, and so on), which are bare words qualified with an object's name at each use, so a `System.`-prefixed value is what tells a server right from a suffix. A system right declared outside the `System` namespace would escape the test; the engine has none, and the comment in the file says so.
- **Two fixtures rather than two cases on one server, on purpose.** `create right` adds a row to the very set the guard compares - a user-created right belongs to no catalog object either - so the behaviour case would have made the guard order-dependent. The second server costs about 2 s.

Also measured by hand, because the test cannot say it in those terms: `select Rights where Catalog_Object_ID < 0` returns 16 rows on a new catalog where it returned 14.

### What I ran

Build first: `dotnet build Dataphor.slnx`, 0 errors.

```
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~SystemRightRegistrationTest|FullyQualifiedName~SystemRightRevocationTest|FullyQualifiedName~ServerLinkConnectionTest|FullyQualifiedName~ServerLinkUserRollbackTest|Name=ServerLink|Name=Security|Name=SecurityLibrary"
```

23 passed, 1 m 26 s - the two new cases, the two server-link fixtures, and the `ServerLink`, `Security` and `SecurityLibrary` coverage scripts. `ServerLink.d4` is the one coverage script that creates server links, and it was unaffected as the ticket predicted: its `create server` statements all run as the script's own `Admin` session, and its `ExecuteAs` blocks only call `EvaluateOn`, which needs no right this change touches.

```
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~StoreRebuildWorkflowTest|FullyQualifiedName~CatalogStoreTest|FullyQualifiedName~CatalogRollbackSnapshotTest"
```

128 passed, 1 m 50 s. Not in the ticket's list; run because the registration block is what a rebuilt catalog starts from. It also settles a question the ticket did not raise: **a server-state script does not emit the two new rights, so a rebuild cannot collide with them.** `Server.SaveSecurity` (`src/engine/Server/Server/Server.cs:390-500`) emits users, device users, role memberships other than `System.User` and user right assignments - no `create right` for any right, and no role right assignment at all - so nothing in `ScriptServerState` output changes and `RebuildRegistersLibrariesAndSurvivesRestart` passes unchanged.

No new or pre-existing failures. `tickets/.pre-existing-error.md` was not written.

## The verdict the ticket asked for: should `CheckRight` complain?

**Considered, and deliberately not done.** The question was whether a right the compiler checks and the catalog does not contain should be reported rather than silently granted.

The two kinds can be told apart at the call site. `Plan.CheckRight` takes a plain right name, and the store's comment names three kinds of object whose rights nothing ever creates - internal constraint check tables, and in some configurations application-transaction and session tables - but every one of those reaches `CheckRight` as an object right, a name built from an object's own name plus a suffix (`src/engine/DAE/Runtime.Instructions/TableNodes.cs:1528-1550` passes `_insertRight`, `_updateRight`, `_deleteRight`). The rights the compiler checks by constant are the sixteen in `Schema.RightNames`. So "is this name one of the sixteen?" is a sound discriminator, and no measurement is needed to see that.

Acting on it is what is unavailable. A complaint would add nothing on a catalog this build creates - the guard test already covers that case at a cheaper layer, at build time rather than per statement - and it would fire on **every catalog created before this release**, where both rights are legitimately absent. Those are precisely the deployments the compatible option exists to protect. A hard refusal there would break `create server` and `create right` on an upgraded instance, which is the break this ticket was told not to make; a warning would log on every such instance for a condition its administrator cannot fix without the hand statements, which teaches people to ignore the log. So `UserHasRight` is unchanged, and the class is guarded by the test instead.

That leaves one honest gap, stated in all three documents: **the guard sees only catalogs this build creates.** An upgraded catalog is still open at both statements and nothing in the suite can notice. Closing that means teaching the engine to insert missing system rights into an existing catalog at start-up - a catalog write on every start and a behaviour change for a running deployment - which the ticket put out of scope.

## Documentation

- **`docs/users-guide/security.md`** - `System.CreateServer` and `System.CreateRight` added to the system-rights list (16 entries now, matching `RightNames`), each with the statement it protects. The *Rights the server checks but never creates* section is replaced by **The two rights that used to be missing**: both are created and granted to `System.User` so nothing changes; a site exposing its server to untrusted accounts should revoke them, with `System.CreateServer` named as the one that reaches the network and `System.CreateRight` carrying the caution about applications that define rights at run time; and a catalog created before this release has neither right and needs the two `create right` statements plus the grants, with both scripts given.
- **`docs/users-guide/security-posture.md`** - **not in the ticket's list, and it had to change.** Its section *Two statements the right system cannot close* stated the old behaviour as current and linked the heading this ticket replaced, which `python tools/docs-link-check/check_links.py` reported as a missing anchor. Retitled *Two statements that were open to every account*, rewritten to say that they are closeable now but still open by default and why, and its administrator checklist item changed from "create the right by hand" to "revoke it from `System.User`". The link check now reports 0 errors over 4,054 links.
- **`docs/migration-notes/d4-transactions.md`** - one `done` row (the page owns rights and ownership). `Look for`: `create server`, `create right`, `System.CreateServer`, `System.CreateRight`, all four of which appear in the row. `tools/docs-migration-notes/pages.tsv` carries its key `ef4aa1d75640`. `python tools/docs-migration-notes/check_notes.py`: 250 entries on 19 pages, 0 errors. `python tools/docs-size-check/check_size.py`: 0 over the limit; the page went from 2,954 to 3,208 of its 4,000 words.
- **`docs/modernization-plan.md`** - the WS11 finding bullet (line 750) now records what landed, the guard, the existing-catalog gap with its hand statements, and the deferred default-tightening ticket. Two stale clauses in the `security-operator-rights-review` row below it were also corrected: it claimed in the present tense that no catalog contains `System.CreateRight`, and it pointed at a caution whose section this ticket replaced.

## For the reviewer

Where I would look hardest, in order.

- **Is `System.User` the right role to grant to?** The grant block beside it gives the `User` role only seven of the fourteen existing system rights - `CreateUser`, `CreateRole`, `AlterUser`, `DropUser`, `MaintainSystemDeviceUsers`, `MaintainUserSessions` and `HostImplementation` are created and granted to nobody. So the two new grants are deliberately unlike the half of the block they sit in. The reason is compatibility rather than symmetry - those seven were never implicitly granted, because they have always existed - and the ticket's gardener settled it, but it is the decision most worth a second reading, and the second `NOTE:` at the site is what states it.
- **The reflection rule.** Selecting literal string fields whose value starts with `System.` is the whole discriminator. Worth checking that no non-right constant could ever be added to that class with a `System.`-prefixed value, which would make the guard demand a right that is not one.
- **The second fixture's quoting.** `ExecuteAs` is handed a D4 double-quoted script with single-quoted tag values inside it, built with `String.Format`. It passes, but it is the kind of thing that breaks silently into a different error, which is why the assertion matches error code 106157 rather than catching any exception.
- **`CreateUser` and `ExecuteAs` must stay separate `ExecuteScript` calls.** Nested in one statement, the `ExecuteAs` session authenticates as the account but cannot see the uncommitted `System.User` membership, so it is refused every right the role grants and the case fails for the wrong reason - the same reason `tests/DAE.Server.Tests/coverage-manifest.json:101` runs the `ServerLink` script batch by batch. The comment in the test says so; a future tidy-up that merges them would reintroduce it.
- **What I did not run.** No part commands: the change is four lines in one registration method plus one new fixture, not build or test infrastructure, and not the lexer, parser or compiler. CI runs the whole suite on the push.
