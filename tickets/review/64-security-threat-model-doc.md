description: A new chapter in the User's Guide states what the product does and does not protect — its trust boundaries, what this release leaves open and what an administrator can do about each — so that someone deciding whether the product may hold a given kind of data has somewhere to read the answer.
architecture: docs/modernization-plan.md#ws11-security
files: docs/users-guide/security-posture.md, docs/users-guide/security.md, docs/users-guide/dataphor-service.md, docs/users-guide/README.md, docs/README.md, docs/modernization-plan.md, tickets/plan/65-security-password-storage-design.md, tickets/plan/66-security-transport-design.md, tickets/blocked/62-security-admin-default.md
difficulty: medium
----
## What landed

**The page is `docs/users-guide/security-posture.md`, titled *Security Posture*** — a User's Guide chapter beside [Security](../../docs/users-guide/security.md), not the `docs/admin/security.md` the plan named. The reason is the one the implement ticket gave: there is no administrator guide in this suite, and the administration material is in the User's Guide. *Posture* was chosen over *hardening* because three of the four parts describe the product's state rather than telling a reader what to do to it; the doing is one part of four.

It is 2,018 words (`wc -w`), in four parts, in the order the ticket named:

- **Where the boundaries are** — what authenticates, what does not (the listener), what runs with whose rights, and the two accounts above the right system.
- **What is not protected, as of 4.0** — six subsections, each ending in a **What to do** paragraph: the unsecured transport, the stored passwords, the empty `Admin` password, the asymmetric library grants, and (see *Two additions* below) the case-insensitive password comparison and the two statements no right assignment can close.
- **What an administrator can do today** — eight checklist items, each traceable to a subsection above.
- **What is out of scope for the product** — the operating-system account, the federated back ends, physical and backup security, and application D4 code.

Everything else is reachability and bookkeeping: the page is in both contents lists (`docs/README.md`, `docs/users-guide/README.md`, the latter with a blurb beside the other chapters'), linked inbound from the Security chapter's summary and from the end of the administrator-password paragraph in `docs/users-guide/dataphor-service.md`, and the plan's WS11 target and `security-threat-model-doc` row now name the real path and say what landed.

## Claim-to-site table

Every claim was re-derived rather than copied from the implement ticket. "Measured" means run against a server started from these sources on 2026-12-01, through `dataphor d4 run --in-process` over a throwaway instance directory.

| Claim on the page | Where it comes from |
|---|---|
| Authentication is a user ID and a password checked against the catalog; a mismatch is refused with *Invalid password* | `src/engine/Server/Server/Server.cs:825-840` (`ValidateLogin` → `ResolveUser`, `ServerException.Codes.InvalidPassword`) |
| There is no other credential, and both endpoints take credentials the same way | Same site has no other branch; `src/engine/DAE/SessionInfo.cs` and `src/protocol/NativeCLI/NativeSessionInfo.cs` carry a user ID and a password and nothing else |
| The listener takes no credentials and answers with instance names and addresses | `src/engine/Server/Contracts/IListenerService.cs` — `EnumerateInstances`, `GetInstanceURI`, `GetNativeInstanceURI`, no credential parameter on any of them. Port 8060: the endpoint table in `docs/architecture/hosting-protocol-discovery.md` |
| All D4 runs in the server process, under the server's account, against the server's file system — for every library, not only `System.Platform` | `docs/reference/libraries/System.Platform.md` states it of its own library; it generalises because a library's classes are loaded into the server process (`docs/architecture/libraries-and-class-loading.md`) and a plan node runs there |
| A device connects as the mapped device user, else as the device, else with the connecting user's own Dataphor credentials | `src/engine/DAE/Schema/Device.cs:1276-1292` (`GetDeviceSessionInfo`), in that fallback order |
| Only the server itself logs in as `System`; no right can be revoked from `System` or `Admin` | `src/engine/Server/Server/Server.cs:827-833` (`CannotLoginAsSystemUser`). **Measured**: `--user System` against an in-process engine is refused. The revocation rule is `docs/users-guide/security.md`, *Users* |
| The secured-connection settings exist, reach nothing, and are now reported — client refused, instance and server link warned | Decision **D17** in `docs/modernization-plan.md`; `docs/users-guide/dataphor-service.md` (*The settings*); `docs/users-guide/aliases.md` (*Out-Of-Process Aliases*); `docs/architecture/hosting-protocol-discovery.md` |
| The login crosses the wire encrypted with the built-in key rather than as plain text | `src/engine/DAE/SessionInfo.cs:94-98` — the serialized `[DataMember]` is `UnstructuredData`, whose getter is `EncryptPassword(_password)`; the `Password` property itself carries no `[DataMember]`. Same shape at `src/protocol/NativeCLI/NativeSessionInfo.cs:46-51` |
| The two host and client hooks are the only route to an encrypted connection | `docs/architecture/hosting-protocol-discovery.md`; D17 |
| One key compiled into the product, the same in every copy, duplicated in the client assembly | `src/engine/DAE/Schema/Security.cs:31-43` and the identical arrays at `src/protocol/NativeCLI/SecurityUtility.cs:16-27` |
| The passwords affected are the users' own and the device-user and server-link-user ones | `src/engine/Server/Runtime.Instructions/SecurityNodes.cs:124,155,579,674`; `src/engine/DAE/Schema/Device.cs:2044,2055`; `src/engine/DAE/Runtime.Instructions/SystemNodes.cs:1790,1841` |
| A given password has the same stored form on every installation | Both the key and the initialisation vector are constants (`Security.cs:31-43`), so the transform is deterministic. **Measured**: `EncryptPassword` of a fixed string returns a fixed value |
| The stored form is accepted as a credential exactly as stored | **Measured**: a login with `--encrypted-password <the stored form>` succeeds as that user. Mechanism: the `UnstructuredData` setter decrypts, so the wire form and the stored form are one format |
| No catalog table exposes a stored password | `src/engine/DAE/Schema/SystemCatalog.d4:1414-1419` — `Users` is `{ ID, Name }` — and `:1659-1668` — `DeviceUsers` has `UserID` and `ConnectionParameters` and no password column |
| Reaching them means reading the catalog store: `DAECatalog.sqlite` under the instance's `Catalog` folder, else the configured database | `docs/users-guide/dataphor-service.md` (*catalogstoreconnectionstring*, whose empty default is that file); `docs/architecture/on-disk.md` |
| Passwords are matched without regard to case | `src/engine/Server/Server/Server.cs:835` — `String.Compare(stored, offered, true)`. **Measured**: a user created with `MixedCase` logs in when it is typed `MIXEDCASE`, and is refused for a different password |
| `Admin` is created with an empty password | `src/engine/DAE/Server/Engine.cs:742` — `new Schema.User(AdminUserID, "Administrator", String.Empty)`, inserted at `:746` |
| A network-served instance warns at every start while that is so, naming both remedies, and refuses nothing meanwhile | `docs/users-guide/dataphor-service.md` (*The administrator password warning*), landed by `security-admin-password-warning` at `DataphorServiceHost.Start` |
| Whether a new instance must have an administrator password is still open | `tickets/blocked/62-security-admin-default.md`; the plan's `security-admin-default` row |
| The file and process surface is closed by default, the network surface open, and neither was changed | `security-operator-rights-review`'s two sections in `docs/users-guide/security.md` and the three reference pages' `Default rights` sections. Summarised in three sentences and linked, not re-derived |
| `System.HostImplementation` is granted to no role | `docs/users-guide/security.md`, *Who a grant to a role reaches* |
| `create server` and `create right` are open to every account and cannot be closed by a right assignment | `docs/users-guide/security.md#rights-the-server-checks-but-never-creates`, which carries the measurement and the workaround; `tickets/fix/system-rights-the-catalog-never-creates.md` owns the fix |
| Whether a device's or the catalog store's connection is encrypted is the back end's own setting | `docs/users-guide/dataphor-service.md` — the SQL Server and PostgreSQL connection-setting sections |

## Two additions beyond the four weaknesses the ticket listed

Both are honest current posture with a remedy, and both are the reviewer's to cut if the owner would rather the page carried only the plan's four. Say which, if so.

- **Passwords are matched without regard to case.** Found while re-deriving the login claim, measured, and folded into the stored-password section rather than given one of its own, because it is about passwords and its remedy ("length, not case") belongs beside theirs. It is **not** filed as a ticket: the site is the comparison `security-password-storage-design` already owns, so it went in there as a second arm, with the measurement and with the reason it cannot be fixed without a login-behaviour decision (accounts whose users have been typing the wrong case would stop being able to log in).
- **Two statements the right system cannot close** — `create server` and `create right`. One paragraph linking the Security chapter's existing subsection. It is the most consequential open item for the question the page exists to answer, it is already published, and it has a remedy, so leaving it out would have made the page less honest than the chapter it sits beside.

## Two things fixed along the way

- **Two links in `docs/users-guide/security.md` left the installed documentation set.** `security-operator-rights-review` added a paragraph linking `../modernization-plan.md#ws4-catalog-store` and `../architecture/libraries-and-class-loading.md`. Neither folder is installed, so both resolve to nothing in an installed Dataphor, and the installer's CI job runs `check_links.py` over the built image's `docs/` folder. Fixed in place by the convention `installer/image/InstallImage.csproj` records verbatim for exactly this case: name the document and its repository-relative path in prose, in a code span, and do not link it. This is why the new page cites `docs/architecture.md` in prose and links the User's Guide's own [Architectural Overview](../../docs/users-guide/architectural-overview.md) instead.
- **`docs/README.md`'s User's Guide contents omitted two chapters** — *Deploying the Windows Client* and *Command-Line Tools*, both present in `docs/users-guide/README.md`. Added while renumbering that list for the new page, since leaving a known gap in a contents list edited for navigability would be odd. Nothing else about the list changed.

## Tests

**None added.** The deliverable is one documentation page, two contents entries, two inbound links, a plan amendment and three ticket annotations; nothing changes behaviour, and the project's rule gives prose no test. A documentation page's failure mode is being *wrong*, which no test reaches — the claim-to-site table above is the verification that matters, and re-deriving it is what the reviewer should spend the time on.

## What was run

- `dotnet build Dataphor.slnx` — 0 errors, 204 warnings (unchanged; no source file was touched).
- `python tools/docs-link-check/check_links.py docs` — 547 files, 4,052 links, 0 errors.
- `python tools/docs-size-check/check_size.py` — 43 files, 0 over the limit. (`docs/users-guide/` is not a gated set; this confirms no gated page was pushed over by the edits.)
- `python tools/docs-migration-notes/check_notes.py` — 249 entries, 0 errors. **No migration note is owed**: nothing an application, a deployment script or a C# extension could notice changed.
- **The shipped-set link check**, which is the one that caught the `security.md` links and is not in `AGENTS.md`. The installer's CI job runs the link checker over the *built image's* `docs/`, which holds only `users-guide`, `developers-guide`, `reference`, `images`, the glossary, the bibliography and `installer/image/docs-README.md` as its index. Simulate it without a 231 MB publish by copying those into an empty folder and running `check_links.py` over it. 491 files, 3,627 links, 0 errors after the fix.
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~ReferenceSignatureGoldenTest"` — 4 passed. The only fixture that reads the `docs/` tree; it reads `docs/reference/system-library/`, which this diff does not touch, so it is a sanity check rather than coverage. Nothing in `tests/` reads any file this diff changed.

## What the reviewer should do

The ring wider here is not more tests; it is the claim table. Suggested order:

- **Re-derive the table.** Take the rows one at a time against the sites named. `host-instance-configuration`'s review found six wrong statements in a page built this way, and the two measured rows most worth repeating are the stored form being usable as a credential and the case-insensitive comparison — both are live measurements, both are a sentence in the page, and both would be embarrassing to have wrong.
- **Check the two generalisations**, which are the page's only claims not read straight off a site. That *every* library's operators run with the server process's rights (not just `System.Platform`'s), and that a device falls back to the connecting user's own credentials — the second is true on the default `RequiresAuthentication`, and `bug-device-requires-authentication-setter-ignores-value` is the filed bug about that setting; the page deliberately says nothing about it.
- **Read it as an administrator would**, end to end, for the two rules the ticket set: it must not become a second copy of the right system (it links to `security.md` at every overlap), and nothing in it may read as an exploit. On the second: no key material, no byte values, no file offsets, no step-by-step anywhere; the stored-password section states what an administrator must conclude and what to protect, and the `create right` workaround is linked rather than repeated. This repository is public, so that line is worth re-reading rather than assumed.
- **Judge the length.** 2,018 words against a "short, one page" brief. Two trimming passes were made and the remainder is content the ticket asked for — six weaknesses each with a remedy, plus the checklist and the out-of-scope list. If it should be shorter, the checklist is the part that most duplicates the **What to do** paragraphs above it.
- **Check the amendment obligation is visible from both ends.** The plan's `security-threat-model-doc` row names the three work items that owe the page an amendment, and each of the three tickets on the board now names the page in its `files:` and says which section it owes: `tickets/plan/65-security-password-storage-design.md`, `tickets/plan/66-security-transport-design.md`, `tickets/blocked/62-security-admin-default.md`. No `NOTE:` went into the page itself — a user-facing chapter is the wrong place for ticket slugs, and the implement ticket offered the plan row as the alternative.

## Known gaps

- **The page states the posture of a catalog built from the current registration scripts**, inheriting the same caveat `security-operator-rights-review` recorded: an instance upgraded in place from an older version does not have the same objects, because each library's `Upgrades/` scripts stop below its descriptor version. The page does not repeat that; it links the two sections that do. Whether a posture page owes the caveat in its own voice is a judgement call worth a second opinion.
- **Nothing was measured about what a reader of the catalog store file can actually extract** — deliberately, since doing so would be writing the recipe the page must not contain. The claim is about what an administrator must conclude ("treat it as holding recoverable passwords"), which follows from the key being in the product; it is not a claim about how hard the extraction is.
- **The `Admin`-with-no-password claim was not re-measured live.** It is read off `Engine.cs:742` and off the warning `security-admin-password-warning` landed, both of which are specific enough to be wrong only if the constructor argument means something other than a password. Every other measured row was run.
