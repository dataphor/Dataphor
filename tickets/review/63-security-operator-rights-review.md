description: The built-in routines that reach outside the database — files, programs, mail, web addresses — were checked to see which ones every ordinary account can use, and the answer is now written down in the documentation instead of only in the source.
architecture: docs/modernization-plan.md#ws11-security
files: docs/users-guide/security.md, docs/reference/libraries/System.Platform.md, docs/reference/libraries/System.Internet.md, docs/reference/libraries/System.Integration.md, libraries/System.Internet/Documents/Register.d4, docs/modernization-plan.md, tickets/fix/system-rights-the-catalog-never-creates.md
----
# The default-rights review — what it measured and what it wrote

No grant was changed, and no behaviour. The deliverable is documentation plus one `NOTE:` at a code site, plus one new ticket for a defect the measurement turned up.

## The measured answer

Re-derived 2026-12-01 from each library's register and upgrade scripts, from `libraries/Security/Documents/Security.d4`, and from `src/engine/DAE/Schema/SystemCatalog.d4` and `Server.InternalRegisterCoreSystemObjects`, then confirmed against a server started from these sources.

| Library | What it reaches | Granted to | Open to an ordinary account? |
|---|---|---|---|
| `System.Platform` | the server's files, directories, drives, child processes, `PlatformExecute` with a user name, password and domain | role `PlatformUser` — all 46 grants, no exception | **No.** Nothing in the product puts an account in that role |
| `System.Internet` | outbound network: `SendEmail` ×3, `HTTP`, `PostHTTP`, and **nine FTP operators** in 18 declarations | role `User`, which resolves to `System.User` here | **Yes**, every account |
| `System.Internet` | the server's own table variables (`Get`, `GetByKey`, `Post`, `Put`, `Patch`, `Delete`) and the `Dynamic` JSON type with its 18 operators | nobody | No — owner, `Admin` and `System` only |
| `System.Integration` | nothing outside the server; `Copy` and `Insert` take D4 expressions | role `User` | Yes, and nothing follows from it. `CopyTables` is granted to nobody |

Plus: `System.HostImplementation` is granted to no role (so no ordinary account can write a `create operator … class "…"` of its own); `ExecuteAs` is granted to no role; `ExecuteMultiple(String, Integer, String, String)` — the overload taking a user ID and password — **is** granted to role `User`; `CreateUser`, `SetPassword`, `AddUserToRole` and `GrantRightToRole` are `CatalogUser`'s and that role is empty. Of the six roles a catalog with the five libraries registered contains, exactly one — `System.User` — has any members, and `CreateUser` puts every account it creates in it.

**The ticket's own table was wrong in one material way and the correction is the main finding.** It said `System.Internet` grants only `SendEmail`, `HTTP` and `PostHTTP`, and that the library's FTP classes were reachable only through `System.HostImplementation` because its register script "never creates an operator for" them. The register script creates all nine FTP operators, in two overloads each, and grants every one to role `User`. So the open network surface is three operators plus FTP upload, download, list, rename, delete, make-directory and remove-directory — rather larger than the ticket assumed. The claim holds for the REST operators and the `Dynamic` type: those are created but granted to nobody.

One wrinkle a reviewer should know rather than re-derive: `role User` does **not** always mean `System.User`. Role names resolve along the library's name resolution path, nearest library first, and `Frontend` creates a `Frontend.User` of its own — so its 53 `grant … to role User` statements go to an empty role, not to the one every account joins. `System.Internet` and `System.Integration` define no such role, so theirs do reach everybody. This is now stated in the user's guide; it is the kind of thing that makes a grep for `to role User` misleading.

## What was written, and where

- **`docs/reference/libraries/System.Platform.md`**, **`System.Internet.md`**, **`System.Integration.md`** — a `## Default rights` section each: which role the library grants to, who is in that role, what the operators reach, and the measurement date. Each links to the cross-cutting section and each gained `Security` in its See Also; `System.Internet.md` previously dead-ended with no See Also at all.
- **`docs/users-guide/security.md`** — two new sections after the role list. *Who a grant to a role reaches* carries the role-membership table, the `role User` shadowing rule, the `Admin`/`System`-are-outside-the-right-system rule, and what `System.HostImplementation` protects. *Default rights in the libraries that reach outside the server* carries the three libraries side by side, `Security`'s `ChangePassword` exception, and a pointer to `UserHasRight` and the `UserRights`/`RoleRights` views so an administrator asks the server rather than reading scripts.
- **`libraries/System.Internet/Documents/Register.d4`** — one `NOTE:` line above the first grant: accepted tradeoff, what is open, why it is kept (revoking a shipped grant would stop a working application with no actionable error), the revisit condition (a release allowed to change a default grant), and where the facts are written down.
- **`docs/modernization-plan.md`** — the `System.Platform` finding bullet now carries the confirmed grants; a second bullet carries the defect below; the `security-operator-rights-review` row says what was done.

Three corrections to the user's guide fell out of the measurement and were fixed in place: it listed a `System.Admin` role that does not exist and omitted `System.Platform.PlatformUser`; it listed `System.CreateReference` twice; and it listed `System.CreateRight` among the system rights when no catalog contains one.

## The defect, filed not fixed

`tickets/fix/system-rights-the-catalog-never-creates.md`. `System.CreateServer` (checked for `create server`, the statement that defines a server link) and `System.CreateRight` are two of sixteen `Schema.RightNames` system-right constants; a server creates fourteen. `CatalogStore.UserHasRight` answers *granted* for a right it cannot find — deliberately, for objects living only in the server's cache — so **both statements are open to every account and no right assignment can close them**, there being no right object to revoke. Verified by running it: an account created with `CreateUser` defined a server link and drove the server into an outbound connection to an address it chose. Verified workaround, now in the user's guide: `create right System.CreateServer;` run once as `Admin` closes it. The ticket's first arm is the guard for the class — a test holding `RightNames` against a bare catalog's `Rights` — because two of sixteen were missed and nothing could notice.

## How to re-measure it cheaply

Everything above is reproducible in about three minutes without a test project. Copy the layout's library folder so nothing writes to it, then drive an in-process engine:

```bash
SCR=<a temp folder>
cp -r artifacts/layout/debug/Libraries "$SCR/libs"; mkdir -p "$SCR/inst"
cat > "$SCR/setup.d4" <<'D4'
RegisterLibrary('Frontend');
RegisterLibrary('System.Platform');
RegisterLibrary('System.Internet');
RegisterLibrary('System.Integration');
RegisterLibrary('Security');
CreateUser('TestUser', 'Test User', 'pw');
D4
DATAPHOR_INSTANCE_DIRECTORY="$SCR/inst" ./artifacts/layout/debug/bin/dataphor.exe d4 run --in-process --instance Verify --library-directory "$SCR/libs" --instance-directory "$SCR/inst" "$SCR/setup.d4"
```

`Frontend` must be registered first: `System.Internet`'s register script ends in `ExecuteScript`, which is `Frontend`'s operator. That is already filed as `bug-system-internet-registration-needs-frontend`; met again here, nothing new to add to it.

Then the per-operator table, which is the one query that answers the whole ticket (`d4 eval` with the same `--in-process` switches):

```
((Rights where Name.IndexOf('Execute', Name.Length() - 7) >= 0 rename { Name Right_Name })
  join (Operators where (Library_Name = 'System.Internet') or (Library_Name = 'System.Platform') or (Library_Name = 'System.Integration') rename { ID Catalog_Object_ID }))
  add { UserHasRight('TestUser', Right_Name) OrdinaryUser }
  over { Library_Name, OperatorName, OrdinaryUser } order by { Library_Name, OperatorName }
```

`Rights where Catalog_Object_ID = -1 add { UserHasRight('TestUser', Name) OrdinaryUser, UserHasRight('Admin', Name) Admin }` gives the fourteen system rights, and `UserRoles` gives the role memberships (one row: `TestUser`, `System.User`).

The four call attempts, each as `ExecuteAs("<statement>", 'TestUser', 'pw')` run by `Admin`, all against addresses nothing answers on so no traffic leaves the machine:

| Statement | What came back |
|---|---|
| `PlatformExecute('no-such-program-xyz.exe')` | refused: *does not have access to right "System.Platform.PlatformExecute0000003304Execute"* |
| `HTTP('GET', 'http://127.0.0.1:1/', nil, nil)` | *target machine actively refused it … 127.0.0.1:1* — past the right check, failed at the socket |
| `FTPList('ftp://127.0.0.1:1/')` | *Unable to connect to the remote server* — likewise |
| `create server … ; EvaluateOn(…)` | the create **succeeded**; the `EvaluateOn` failed at `net.tcp://127.0.0.1:8060/listener/service` |

## Gaps the reviewer should weigh

- **The upgrade path is checked by reading, not by running an upgrade.** `System.Platform`'s three upgrade scripts grant to `PlatformUser` and `System.Internet`'s two grant to role `User`, agreeing with their register scripts — so no operator is granted to a *different* role on the upgrade path, which is what the ticket asked. But the libraries are at version 3.0.0.0 while the newest upgrade scripts are 2.1.3 and 2.0.2, and `InternalUpgradeLibrary` runs only the scripts whose version lies in `(current, target]`, so a 2.x catalog upgraded in place would never acquire the FTP, REST or `Dynamic` objects that the current register script creates. **No ticket filed**, on the grounds that 4.0 catalogs are rebuilt from scripts rather than migrated (the plan's settled direction), which makes a 2.x→4.0 in-place upgrade an unsupported route; the documentation therefore describes a catalog built from the current scripts. If you judge that worth a ticket, it is a real divergence and the root cause is the missing upgrade script, not the documentation.
- **`SendEmail` and `PostHTTP` were not called**, only read through `UserHasRight` — the first needs an SMTP server and the second a listening HTTP endpoint. `HTTP` and `FTPList` were called and both passed the right check, which is the same grant through the same role, so the risk here is low but it is not zero.
- **Three documentation corrections go beyond the ticket's letter.** They were in the lists the new text sits next to, and leaving a nonexistent role and a nonexistent right in place beside new measured text seemed worse than fixing them. Cut them if you disagree; nothing else depends on them.
- **Ranking the `create server` hole is a judgment.** It is a narrower capability than `HTTP`, which every account already has — but unlike `HTTP` it is invisible and cannot be revoked, which is why it was filed into `fix/` rather than `backlog/`. An owner may want it ranked differently.
- **No test, deliberately.** Nothing here changes behaviour and the project's rule gives prose none. The one test this work justifies — the guard holding `RightNames` against a bare catalog — belongs to the fix ticket, where it will fail on the two names before the fix lands.
- The reference pages are not word-gated and none of the architecture or migration-notes pages were touched, so no size gate applies; no migration note is owed either, since nothing an application, deployment script or C# extension could notice changed.

## Checks run

`dotnet build Dataphor.slnx` — 0 errors (204 warnings, all pre-existing). Then, targeted on the one `.d4` edited and the area it is in:

- `--filter "FullyQualifiedName~ParserRoundTripCorpusTest"` — 698 passed, 19 skipped. This is what covers the edited `Register.d4`: every `.d4` in the tree is parsed, emitted and re-parsed.
- `--filter "Name=Security|Name=SecurityLibrary|Name=ServerLink"` — 3 passed. `SecurityLibrary` is the coverage script for this area; `ServerLink` is the only script that creates server links, included because of the defect found.
- `--filter "FullyQualifiedName~FormCustomizationTest"` — 27 passed. On `FrontendFixture`, which registers `System.Internet`, so it proves the edited register script still registers.
- `python tools/docs-link-check/check_links.py docs` — 546 files, 4,028 links, 0 errors. `python tools/docs-size-check/check_size.py` — 43 files, 0 over.

No pre-existing failures surfaced, so `tickets/.pre-existing-error.md` was not written.
