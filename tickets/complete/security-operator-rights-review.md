description: The built-in routines that reach outside the database — files, programs, mail, web addresses — were checked to see which ones every ordinary account can use, and the answer is now written down in the documentation instead of only in the source.
architecture: docs/modernization-plan.md#ws11-security
files: docs/users-guide/security.md, docs/reference/libraries/System.Platform.md, docs/reference/libraries/System.Internet.md, docs/reference/libraries/System.Integration.md, libraries/System.Internet/Documents/Register.d4, libraries/System.Platform/Documents/Register.d4, docs/modernization-plan.md, tickets/fix/system-rights-the-catalog-never-creates.md
----
# What landed

No grant was changed and no behaviour. The deliverable is documentation of the measured default rights on the three shipped libraries that reach past the database, two `NOTE:` tradeoff records at the code sites that state them, and one `fix/` ticket for a defect the measurement turned up.

## The measured answer

| Library | What it reaches | Granted to | Open to an ordinary account? |
|---|---|---|---|
| `System.Platform` | the server's files, directories, drives, child processes, `PlatformExecute` with a user name, password and domain | role `PlatformUser` — all 46 grants, no exception | **No.** Nothing in the product puts an account in that role |
| `System.Internet` | outbound network: `SendEmail` ×3, `HTTP`, `PostHTTP`, and nine FTP operators in 18 declarations | role `User`, which resolves to `System.User` here | **Yes**, every account |
| `System.Internet` | the server's own table variables (`Get`, `GetByKey`, `Post`, `Put`, `Patch`, `Delete`) and the `Dynamic` JSON type | nobody | No — owner, `Admin` and `System` only |
| `System.Integration` | nothing outside the server; `Copy` (five signatures) and `Insert` take D4 expressions | role `User` | Yes, and nothing follows from it. `CopyTables` is granted to nobody |

So the file and process surface is closed by default and the network surface is open by default, and nothing said so anywhere before this ticket. `System.HostImplementation` and `ExecuteAs` are granted to no role; `ExecuteMultiple(String, Integer, String, String)` — the overload taking a user ID and password — is granted to role `User`. Of the six roles a catalog with the five libraries registered contains, exactly one (`System.User`) has any members, and `CreateUser` puts every account it creates in it.

The implement stage corrected the original ticket's own table, which claimed `System.Internet` granted only `SendEmail`, `HTTP` and `PostHTTP` and that the FTP classes were reachable only through `System.HostImplementation`: the register script creates all nine FTP operators in two overloads each and grants every one to role `User`.

One mechanism worth knowing rather than re-deriving: **`role User` does not always mean `System.User`.** A role name resolves along the library's name resolution path, nearest library first, and `Frontend` creates a `Frontend.User` of its own, so its 83 `grant … to role User` statements reach an empty role. `System.Internet` and `System.Integration` create no such role, so theirs reach everybody. The `Security` library sidesteps the ambiguity by writing `to role System.User` explicitly for its one public grant. This is now stated in the user's guide, because a bare grep for `to role User` is misleading.

## Where the facts now live

- **`docs/reference/libraries/System.Platform.md`**, **`System.Internet.md`**, **`System.Integration.md`** — a `## Default rights` section each, and `Security` added to each page's See Also (`System.Internet.md` previously had no See Also at all).
- **`docs/users-guide/security.md`** — *Who a grant to a role reaches* (role-membership table, the `role User` shadowing rule, the `Admin`/`System`-are-outside-the-right-system rule, what `System.HostImplementation` protects) and *Default rights in the libraries that reach outside the server* (the three libraries side by side, `Security`'s `ChangePassword` exception, and a pointer to `UserHasRight` and the `UserRights`/`RoleRights` views so an administrator asks the server rather than reading scripts). Also a new *Rights the server checks but never creates* passage for the defect below, which comes out when the fix lands.
- **`libraries/System.Internet/Documents/Register.d4`** and **`libraries/System.Platform/Documents/Register.d4`** — one `NOTE:` each above the role the file grants to: what is open or closed, why it is kept, the revisit condition, and where the facts are written down.
- **`docs/modernization-plan.md`** — the `System.Platform` finding bullet carries the confirmed grants, a second bullet carries the defect, and the `security-operator-rights-review` row says what was done.

Four corrections to the user's guide fell out of the measurement: it listed a `System.Admin` role that does not exist and omitted `System.Platform.PlatformUser`; it listed `System.CreateReference` twice; it listed `System.CreateRight` among the system rights when no catalog contains one; and its `System.CatalogUser` description named five operators where that role holds 153 grants.

## The defect, filed not fixed

`tickets/fix/system-rights-the-catalog-never-creates.md`. `System.CreateServer` (checked for `create server`, which defines a server link) and `System.CreateRight` are two of sixteen `Schema.RightNames` system-right constants; `Server.InternalRegisterCoreSystemObjects` creates fourteen. `CatalogStore.UserHasRight` answers *granted* for a right it cannot find — deliberately, for objects living only in the server's cache — so **both statements are open to every account and no right assignment can close them**, there being no right object to revoke. Verified by running it: an account created with `CreateUser` defined a server link and drove the server into an outbound connection to an address it chose. The ticket's first arm is the guard for the class — a test holding `RightNames` against a bare catalog's `Rights` — because two of sixteen were missed and nothing could notice.

## How to re-measure it

Copy the layout's library folder so nothing writes to it, then drive an in-process engine. `Frontend` must be registered first: `System.Internet`'s register script ends in `ExecuteScript`, which is `Frontend`'s operator — already filed as `bug-system-internet-registration-needs-frontend`. Register `Frontend`, `System.Platform`, `System.Internet`, `System.Integration` and `Security` in that order, then `CreateUser('TestUser', 'Test User', 'pw')`, through `dataphor d4 run --in-process` with `--library-directory` on the copy and both `DATAPHOR_INSTANCE_DIRECTORY` and `--instance-directory` on a temporary folder.

The one query that answers the whole ticket (`d4 eval`, same switches):

```
((Rights where Name.IndexOf('Execute', Name.Length() - 7) >= 0 rename { Name Right_Name })
  join (Operators where (Library_Name = 'System.Internet') or (Library_Name = 'System.Platform') or (Library_Name = 'System.Integration') rename { ID Catalog_Object_ID }))
  add { UserHasRight('TestUser', Right_Name) OrdinaryUser }
  over { Library_Name, OperatorName, OrdinaryUser } order by { Library_Name, OperatorName }
```

`Rights where Catalog_Object_ID = -1 add { UserHasRight('TestUser', Name) OrdinaryUser, UserHasRight('Admin', Name) Admin }` gives the fourteen system rights, and `UserRoles` the role memberships (one row: `TestUser`, `System.User`).

## Review findings

The diff is prose plus one comment line, so the review re-derived every measured claim from the source independently before reading the handoff: `Schema.RightNames` against `Server.InternalRegisterCoreSystemObjects` (16 constants, 14 inserted), `CatalogStore.UserHasRight`'s implicit-grant branch and its comment, the grant and `CreateRole` statements of all five libraries and their upgrade scripts, `SystemCreateUserNode`/`SystemCreateUserWithEncryptedPasswordNode`'s `InsertUserRole` call, `Compiler.ResolveCatalogIdentifier` for role-name resolution, `CreateRightNode`/`InsertRight` for how a hand-created right is stored, `GetNode`/`GetByKeyNode` for the claim that the REST operators name their table variable at compile time, and every operator and view name the new prose cites. Everything the implement stage measured held. What did not:

**Fixed in this pass (minor).**

- `System.Integration.md` said `Copy` has "all four signatures"; the register script grants **five** (three over table expressions, two deprecated string forms) plus `Insert`. Corrected, with the split named.
- `System.Platform.md` and `security.md` both pointed an administrator at "the Role page of the `Security` library's user-administration form". There is no such page: `UserBrowse.dfdx` exposes role membership through a **Roles...** detail button. Both now name the button and the form document (`Form('Security', 'UserBrowse')`).
- `security.md` described `System.CatalogUser` as five operators plus catalog read/write. That role holds **153 grants** in `src/engine/DAE/Schema/SystemCatalog.d4`, including library registration, attachment and detachment, the server's settings and its logs. Since the whole point of the section is what a grant to a role actually reaches, under-describing an empty-but-powerful role was worth correcting.
- `System.Platform.md` claimed a catalog upgraded from an earlier version "is in the same position as one created fresh". It is not, and the claim is not needed for the point being made (that no operator reaches a different role on the upgrade path). Narrowed to that point; the upgrade divergence is now a tripwire, below.
- The user's guide offered `create right System.CreateServer;` as a workaround with no caution. Creating the right **refuses the statement for every ordinary account that runs it successfully today** precisely because the right is missing — and this chapter's own summary invites applications to define rights at run time, so `System.CreateRight` is the riskier of the two. The passage now says so and names `GrantRightToUser`/`GrantRightToRole`.
- The dashes and one paragraph break in the new prose were normalised to the page's own style.

**Filed as tickets: none new.** The one defect the measurement found was already filed by the implement stage as `tickets/fix/system-rights-the-catalog-never-creates.md`, and the review confirmed every claim in it against the source. Its site-claim grep found no competing ticket (`debt-compiling-a-statement-must-not-change-the-statement` touches `RightNames.HostImplementation` at a different site; `security-password-storage-design` touches `Server.cs` for a different reason). One thing in it was tightened rather than left: it said which default the two rights should carry "is an owner call … so decide it in this ticket's own handoff", which is self-contradictory routing. It is not an owner call — this project's rule is that D4 semantics for existing applications do not change without a ticket saying so, and only one of the two options preserves behaviour. The ticket now names that option as the recommended default with its reason, and says that choosing the other is a deliberate behaviour change that goes to `blocked/`.

**Recorded as tripwires, not tickets.**

- *The upgrade path does not carry what a later register script adds.* `System.Platform` and `System.Internet` are at descriptor version 3.0.0.0 while their newest upgrade scripts are 2.1.3 and 2.0.2, and `UpgradeLibrary` records the descriptor version whether or not a script ran — so a 2.x catalog upgraded in place never acquires the FTP operators, the REST operators or the `Dynamic` type that the current `System.Internet` register script creates (its two upgrade scripts carry only `LoadXML`/`SaveXML`). Genuinely conditional: the plan settles the route at Q9 and in WS4 — catalogs are rebuilt from scripts, not migrated — so an in-place 2.x→4.0 upgrade is unsupported and nothing is wrong today. Parked as a paragraph in `docs/users-guide/security.md`'s library section rather than a `NOTE:`, because it is architectural and spans three libraries; `docs/architecture/libraries-and-class-loading.md` would be the better home but sits at 1,482 of its 1,500-word cap, and splitting that page is not this ticket's work. If in-place upgrade ever has to be supported, the missing upgrade scripts are the root cause, not the documentation.
- *The documented tables can go silently out of step with the scripts that produce them.* `System.Internet`'s register script already carried a `NOTE:` pointing at the pages that state its grants; `System.Platform`'s — the closed side, where a grant moved to `System.User` would be the dangerous direction — carried none. Mirrored one onto it, naming the two pages to change in the same commit.

**Considered and declined.**

- *A characterization test pinning the asymmetry* (an account with `System.Internet.HTTP…Execute` and without `System.Platform.PlatformExecute…Execute`). Declined: nothing here changes behaviour, so the project's testing rule owes none; the right names embed catalog object ids, which makes the assertion brittle; and what it would really be checking is the content of two `grant` statements, which is wiring. The staleness risk it would cover is covered by the two `NOTE:`s above. The one test this work justifies — `RightNames` held against a bare catalog's `Rights` — belongs to the fix ticket, where it fails on the two names before the fix lands.
- *The deprecated `Copy(String, String, …)` string forms compile caller-supplied D4 at run time and are granted to every account.* Read `CopyNode`: it prepares both expressions through `program.ServerProcess`, the caller's own process, so they run with the caller's rights. No escalation, nothing to record.
- *The hand-created right could be tied to a library and vanish when it is unregistered.* Read `CatalogStore.InsertRight`: a right created this way is stored with `Catalog_Object_ID = -1`, the same as the system rights, so it is not a library's object. The documented workaround is durable; nothing to add.
- *`System.Integration.md`'s generated `## Operators` section lists only the two deprecated string declarations of `Copy`.* Pre-existing staleness in generated reference prose, outside this diff, and the reference pages are deliberately kept as the published 3.x record. Not touched.
- *`SendEmail` and `PostHTTP` were measured through `UserHasRight` rather than called*, because the first needs an SMTP server and the second a listening endpoint. Accepted: `HTTP` and `FTPList` were actually called and both passed the right check through the same grant to the same role, so the unmeasured two carry the same evidence.
- *Three documentation corrections in the implement stage went beyond the ticket's letter* (the nonexistent `System.Admin` role, the duplicate `System.CreateReference`, the nonexistent `System.CreateRight`). Kept, and a fourth added: leaving a nonexistent role and right in the lists the new measured text sits beside would be worse than fixing them, and nothing depends on the old entries.

**Checks run.** `dotnet build Dataphor.slnx` — 0 errors, 204 warnings, all pre-existing. Then one ring wider than the implement stage, on the two `.d4` register scripts edited and the areas they are in:

- `--filter "Name=Internet|Name=Security|Name=SecurityLibrary|Name=ServerLink|FullyQualifiedName~ServerLinkConnectionTest|FullyQualifiedName~ServerLinkUserRollbackTest|FullyQualifiedName~ConnectionSecurityModeTest"` — 28 passed, 1 m 25 s. The implement stage ran `Security`, `SecurityLibrary` and `ServerLink`; the `Internet` coverage script is the one for the library whose register script was edited and it had not been run, so it was added, along with the three server-link and connection-security fixtures a regression in this area would surface in.
- `--filter "FullyQualifiedName~ParserRoundTripCorpusTest"` — 698 passed, 19 skipped. Every `.d4` in the tree parsed, emitted and re-parsed; this is what covers a comment added to a register script.
- `--filter "FullyQualifiedName~FormCustomizationTest|FullyQualifiedName~FrontendDerivationGoldenTest|FullyQualifiedName~JSONObjectConveyorTest|FullyQualifiedName~SamplesCorpusTest|FullyQualifiedName~FormDocumentCorpusTest"` — 126 passed, 45 s. The whole `FrontendFixture` set, which registers `System.Internet` and `System.Platform`, so it proves both edited register scripts still register.
- After the `System.Platform` edit: rebuilt (which refreshes `artifacts/layout`, verified to carry both `NOTE:`s) and re-ran `ParserRoundTripCorpusTest`, `StoreRebuildWorkflowTest`, `EngineResourceTest`, `FrontendDerivationGoldenTest`, `JSONObjectConveyorTest`, `FormCustomizationTest` and `Name=Internet` — 735 then 5 passed. `StoreRebuildWorkflowTest` registers `System.Platform` against the layout copy, so it is the one that proves the edit lands in a real registration.
- `python tools/docs-link-check/check_links.py docs` — 546 files, 4,030 links, 0 errors. `python tools/docs-size-check/check_size.py` — 43 files, 0 over. `python tools/docs-migration-notes/check_notes.py` — 249 entries, 0 errors. No migration note is owed: nothing an application, a deployment script or a C# extension could notice changed. No page in a gated set was touched.

Total test wall clock about 4 minutes. No pre-existing failures surfaced, so `tickets/.pre-existing-error.md` was not written.
