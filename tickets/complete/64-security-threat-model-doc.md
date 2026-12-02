description: A new chapter in the User's Guide states what the product does and does not protect — its trust boundaries, what this release leaves open and what an administrator can do about each — so that someone deciding whether the product may hold a given kind of data has somewhere to read the answer.
architecture: docs/modernization-plan.md#ws11-security
files: docs/users-guide/security-posture.md, docs/users-guide/security.md, docs/users-guide/dataphor-service.md, docs/users-guide/README.md, docs/README.md, docs/modernization-plan.md, tickets/plan/65-security-password-storage-design.md, tickets/plan/66-security-transport-design.md, tickets/blocked/62-security-admin-default.md
----
## What landed

**`docs/users-guide/security-posture.md`, titled *Security Posture*** — a User's Guide chapter beside [Security](../../docs/users-guide/security.md), not the `docs/admin/security.md` the plan named, because there is no administrator guide in this documentation suite and the administration material lives in the User's Guide. The plan's WS11 target and its `security-threat-model-doc` row now name the real path and say what landed. Implemented by `ticket(implement): security-threat-model-doc`.

2,319 words in four parts:

- **Where the boundaries are** — what authenticates, what does not (the listener), what runs with whose rights, and the two accounts above the right system.
- **What is not protected, as of 4.0** — five subsections, each ending in a **What to do** paragraph: the unsecured transport, the stored passwords (with the case-insensitive comparison, the rebuild script and the server's own string encryption folded in), the empty `Admin` password, the asymmetric library grants, and the two statements no right assignment can close.
- **What an administrator can do today** — eight checklist items, each traceable to a subsection above.
- **What is out of scope for the product** — the operating-system account, the federated back ends, physical and backup security, and application D4 code.

Reachability: the page is in both contents lists (`docs/README.md`, `docs/users-guide/README.md`, the latter with a blurb beside the other chapters'), and is linked inbound from the Security chapter's summary and from the end of the administrator-password paragraph in `docs/users-guide/dataphor-service.md`.

Two things the implement stage fixed along the way: two links in `docs/users-guide/security.md` that left the installed documentation set (`../modernization-plan.md` and a page under `../architecture/`, neither folder installed), replaced with the name-in-prose form `installer/image/InstallImage.csproj` records for that case; and two chapters — *Deploying the Windows Client* and *Command-Line Tools* — missing from `docs/README.md`'s User's Guide contents.

## Review findings

The diff is documentation only, so the review was the claim table rather than more tests: every claim on the page was re-derived against the source site named for it, and the live rows were re-measured with `dataphor d4 run|eval --in-process` over a throwaway instance on 2026-12-02.

### Re-derived and confirmed

Every row of the implement stage's claim-to-site table holds. The ones worth recording because they were measured rather than read:

- A password stored as `MixedCase` logs in when typed `MIXEDCASE`, and is refused for a different password with *Invalid password* (`String.Compare(…, true)` at `src/engine/Server/Server/Server.cs:835`).
- `EncryptPassword` of a fixed string returns a fixed value on repeated calls, and that value is accepted as a credential through `--encrypted-password` — the wire form and the stored form are one format, by way of the `UnstructuredData` setter.
- `--user System` is refused with *Cannot login as system user*. The `IsEngine` branch beside that check does **not** weaken it for the in-process route: `Server.IsEngine` is `false`, and only the base definition-repository `Engine` returns `true`.
- `Admin` logs in with no password at all — the one claim the implement stage left unmeasured. Confirmed: a default connection to a fresh instance returns `Admin` from `UserID()`.
- `UserHasRight` returns `true` unconditionally for `System` and `Admin` (`ServerCatalogDeviceSession.cs:2093-2096`), which is the page's "no right can be revoked from either".
- The two generalisations the implement stage flagged both hold. Nothing sandboxes a library's code — the only load context in the engine is `AssemblyLoadContext.Default` — so "every library's operators run with the server process's rights" is right, not just `System.Platform`'s. And `Device.GetDeviceSessionInfo` does fall back to the connecting user's own user ID and plaintext password when neither a mapped device user nor the device's own credentials exist.

### Found, and fixed in this pass

Three findings, all on the page itself, all in the stored-password section, all with the same root cause the page already names (one key compiled into the product). The site is `security-password-storage-design`'s, which already owns both code sites, so no ticket was filed — the two substantive facts were added to that ticket instead.

- **A catalog rebuild script carries every password in the recoverable stored form, and the page's "what to protect" list left it out.** The page told an administrator to protect the catalog store and its backups; rebuilding from a script is this product's route for moving an instance's state, so the script is the copy most likely to reach source control or a share. Measured: a script of a server's state emits `CreateUserWithEncryptedPassword('TestCase', 'Case Test', '<the stored form>')` and `CreateDeviceUserWithEncryptedPassword(… '<the stored form>' …)`, each value equal to `EncryptPassword` of the password the account was created with, and that form logs in. Server-link user passwords travel the same way through `ServerLink.EmitStatement` in a catalog script. Added as a paragraph with its remedy, and folded into the checklist item about the instance directory.
- **`EncryptString` / `DecryptString` protect nothing from an account that can log in.** They use a second built-in key in the same file, and `grant usage on DecryptString(String) to role User` reaches every account, since `CreateUser` adds each new account to `System.User`. Measured: an ordinary account decrypted a value `Admin` had produced, and the result equalled the plaintext. A page whose stated purpose is deciding what kind of data an instance may hold owed this, so one paragraph states it. **This and the two additions the implement stage flagged are the owner's to cut** if the page should carry only the plan's four weaknesses.
- **"A logged-in account cannot read them through D4" was true but for an unstated reason.** No catalog table exposes a password, but the scripting operators do — they are simply granted to no role. Measured: an ordinary account running the server-state script operator through `ExecuteAs` is refused, naming the `Execute` right it does not hold. The sentence now names the grant as the reason, which is also what makes the rebuild-script paragraph that follows it coherent.

One shape fix: the *Two statements the right system cannot close* subsection was the only one of the five with no **What to do** paragraph, on a page whose structure promises a remedy per weakness. It now has one, pointing at the workaround and its caution rather than restating them.

### Checked and deliberately left alone

- **Length.** 2,319 words after the additions, against the brief's "short, one page". Measured against the suite it sits in: the User's Guide's chapters run from 388 to 13,198 words, and the neighbouring *Security* chapter is 2,774. This one is mid-distribution and shorter than the chapter it sits beside, so no trim. The checklist stays: it duplicates the **What to do** paragraphs by design, and it is the part an administrator works from.
- **The in-place-upgrade caveat.** `security-operator-rights-review` recorded that these tables describe a catalog built from the current registration scripts, not one upgraded in place. The page does not repeat it in its own voice; it says up front that every statement describes 4.0 as it ships and links the two sections that carry the caveat. That is the right division — repeating it would start the page down the path of restating the Security chapter.
- **No new test.** Nothing in the diff changes behaviour, and the project's rule gives prose none. Specifically declined: a characterization test pinning the case-insensitive password comparison. It is a behaviour `security-password-storage-design` is expected to change, so pinning it now would create exactly the assertion that design has to delete; the measurement is recorded in that ticket instead.
- **No tripwires.** Nothing conditional surfaced — the three findings were all wrong-today rather than "fine now, if X then Y" — and the one accepted-tradeoff `NOTE:` in this area (`libraries/System.Internet/Documents/Register.d4`, on the open network grants) has not had its revisit condition tripped: the page documents those grants rather than changing them.
- **Not an exploit recipe, re-read for a public repository.** No key material, no byte values, no file offsets, no step-by-step. The new rebuild-script paragraph names the statements an administrator would see on opening their own script — the `Look for` spirit — and not the operator that produces one. The stored-password section still states what an administrator must conclude and what to protect.

### Handoff imprecisions, for the record

The implement handoff said "six subsections, each ending in a **What to do** paragraph". There are five subsections carrying six weaknesses between them, and one of the five had no **What to do** until this pass added it.

## Amendment obligations

Three later work items owe this page a paragraph, and each names it in its own `files:` and says which section it owes: `tickets/plan/65-security-password-storage-design.md` (the stored-password section — now also the `EncryptString` paragraph, and what a rebuild script taken before a storage change does afterwards), `tickets/plan/66-security-transport-design.md` (the transport section) and `tickets/blocked/62-security-admin-default.md` (the administrator-password section). The plan's `security-threat-model-doc` row names all three from the other end. No `NOTE:` went into the page: a user-facing chapter is the wrong place for ticket slugs.

## What was run

- `dotnet build Dataphor.slnx` — 0 errors, 204 warnings (unchanged; no source file is in the diff).
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~ReferenceSignatureGoldenTest|FullyQualifiedName~ConnectionSecurityModeTest|FullyQualifiedName~ServerLinkUserRollbackTest"` — 18 passed. The first is the only fixture that reads the `docs/` tree; the other two are the security-area fixtures nearest the behaviour the page describes.
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~Security"` — 46 passed, which is the `Security.d4` and `SecurityLibrary.d4` coverage scripts and those fixtures together. That is the ring wider for this diff: there is no engine change to regress, so the neighbouring ring is the documentation tooling plus the area the claims are about.
- `python tools/docs-link-check/check_links.py docs` — 547 files, 4,052 links, 0 errors. Anchors are checked too, confirmed by injecting a bad one into a scratch copy.
- The **shipped-set link check**, which is what the installer's CI job runs and is not in `AGENTS.md`: copy `users-guide`, `developers-guide`, `reference`, `images`, the glossary, the bibliography and `installer/image/docs-README.md` (as `README.md`) into an empty folder and run the link checker over that. 491 files, 3,627 links, 0 errors. Worth keeping in a reviewer's habits for any change to an installed page.
- `python tools/docs-size-check/check_size.py` — 43 files, 0 over the limit. `docs/users-guide/` is not a gated set; this confirms no gated page was pushed over.
- `python tools/docs-migration-notes/check_notes.py` — 249 entries, 0 errors. **No migration note is owed**: nothing an application, a deployment script or a C# extension could notice changed.
