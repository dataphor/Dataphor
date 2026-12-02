description: Check which of the built-in routines that reach outside the database — touching files, running programs, sending mail, calling web addresses — every ordinary account can use by default, and write the answer down, because today nobody can tell without reading the source.
architecture: docs/modernization-plan.md#ws11-security
files: libraries/System.Platform/Documents/Register.d4, libraries/System.Internet/Documents/Register.d4, libraries/System.Integration/Documents/Register.d4, src/engine/DAE/Schema/SystemCatalog.d4, docs/reference/libraries/System.Platform.md, docs/reference/libraries/System.Internet.md, docs/reference/libraries/System.Integration.md, docs/users-guide/security.md
difficulty: medium
----
## What this is for

The plan's WS11 findings note that "`System.Platform` exposes process execution with alternate credentials as a D4 operator; it is governed by D4 rights like any operator — confirm the default grants", and the work item asks for a review of the default rights on the file, process and network operators, documented.

The confirmation has been done, and the answer is not uniform. **Measured 2026-12-01** by reading each library's own registration script and the engine's catalog script:

| Library | What it reaches | Granted by default to | Who that is |
|---|---|---|---|
| `System.Platform` | the server's file system, drives, directories, and child processes — including `PlatformExecute` with a user name, password and domain | role `PlatformUser` | **nobody.** The library creates the role and nothing in this repository ever adds a user to it |
| `System.Internet` | outbound network: `SendEmail` (three overloads), `HTTP`, `PostHTTP` | role `User` | **every account.** `System.CreateUser` adds each new user to `System.User` as it creates them |
| `System.Integration` | nothing outside the server — `Copy` and `Insert` take D4 expressions, not connection strings | role `User` | every account; no outside reach, so not a finding |

So the process and file surface is closed by default and the network surface is open by default, and nothing anywhere says so. That asymmetry is the thing this ticket documents, and the only judgment it asks for.

Two further facts a reader needs, both measured the same way:

- `System.HostImplementation` — the right that lets an account create an operator implemented by a host class — is granted to no role in `src/engine/DAE/Schema/SystemCatalog.d4`. So an ordinary account cannot reach a registered class by writing its own `create operator ... class "..."` statement. That matters because `libraries/System.Internet` ships FTP and REST classes (`FTPNodes.cs`, `RESTNodes.cs`) that its own register script never creates an operator for: they are reachable only by an account that can create a host-implemented operator, or by a library that does it.
- `ExecuteAs` is granted to no role. `ExecuteMultiple(String, Integer, String, String)` — the overload that takes a user ID and a password — **is** granted to role `User`. It does not escalate (it logs in with credentials the caller must already know), but it is the one credential-taking operator every account can call, and it belongs in the written record.

## What this ticket does, and does not do

**It does not change a single grant.** Every `grant usage on …` statement in a shipped library is part of what an existing catalog already contains: the grants are replayed by catalog rebuild scripts and by library upgrade scripts, and revoking one would stop an application that uses the operator today from working, with no warning and no error anyone could act on. Changing a default grant is a compatibility change that needs its own ticket and its own owner decision — if this review turns up a grant that should go, file that rather than taking it.

What it does is make the facts above readable from the documentation, so that an administrator deciding what to let an account do, and the author of the next ticket in this area, do not each have to re-derive them from four D4 scripts.

## What to write, and where

**Per-library, in `docs/reference/libraries/`.** Each of the three pages already describes its library; add a short **Default rights** section to each, saying which role the library grants its operators to, who is in that role by default, and what the operators can reach. `System.Platform.md` already opens by saying that everything in the library "runs **on the server**, against the server's file system and with the server process's rights" — the new section is the other half of that sentence: and by default no account may call any of it. Keep each section to a few sentences and a short table; these pages are reference, not advice, and they are not word-gated, but a page nobody reads to the end documents nothing.

**Cross-cutting, in `docs/users-guide/security.md`.** That chapter already explains users, rights and roles and lists the system rights. It does not say the one thing an administrator most needs to know about them: that every account created by `CreateUser` is a member of `System.User`, so a grant to role `User` is a grant to everybody, and that libraries differ in whether they use that role or one of their own. Add a short subsection under the roles material stating that, naming the three libraries above as the worked example, and linking the three reference pages. Also record there that `System.HostImplementation` is granted to no role, and what that protects — it is the control that keeps a registered class that no shipped operator exposes out of an ordinary account's reach, and it is currently invisible.

**A `NOTE:` where the asymmetry lives.** One line at the top of `libraries/System.Internet/Documents/Register.d4`, above the first grant, recording that these operators reach the network and are granted to role `User`, which every account joins — and that this was reviewed on this date and deliberately left as it is, because revoking a shipped grant would break applications that use it. That is an accepted tradeoff in the sense this project's rules mean: the next reviewer who notices the open network grant should find the decision at the site rather than re-file it. State the revisit condition: a release that is allowed to change a default grant.

## Edge cases & interactions

- **Upgrade scripts carry grants too.** `libraries/System.Platform/Upgrades/Upgrade.2.1.*.d4` and `libraries/System.Internet/Upgrades/Upgrade.2.0.*.d4` grant the same operators to the same roles, so a catalog that was upgraded rather than created afresh ends up in the same place. Check that this is true for every operator you document — the documentation must describe the state of both kinds of catalog, and a grant that appears in a register script but not in the upgrade path (or the reverse) would be a real finding worth its own ticket. Verified by reading the upgrade scripts against the register script.
- **`libraries/Security`** defines its own `SecurityUser` role for the account-administration table views it adds, with no members by default, and grants exactly one operator to role `User`: `ChangePassword`, which lets an account change its own password. Correct, and worth one sentence in the users-guide subsection so the pattern (a library's own role, plus a deliberate exception) is visible.
- **`CatalogUser`** is created by `src/engine/DAE/Schema/SystemCatalog.d4` and holds the catalog-modifying grants (`CreateUser`, `SetPassword`, `CreateRole`, `GrantRightToRole`, read and write on `Catalog`). Nothing adds a user to it either. Same treatment: name it, say it is empty by default.
- **`Admin` and `System` are above the right system entirely** — `Schema.Right.IsOwner` returns true for both, and `docs/users-guide/security.md` already says no right can be revoked from them. So every statement the new text makes about default grants is a statement about ordinary accounts, and the text must say so rather than letting a reader think a grant table constrains `Admin`. Verified by inspection.
- **Do not enumerate every operator.** `System.Platform` grants roughly fifty signatures and `System.Internet` rather more. The reference pages already list the operators; the new sections state the rule and the exceptions, not a second copy of the list that will drift from the first.
- **The documentation link checker runs over `docs/`** (`.github/workflows/docs.yml`), so every link the new text adds has to resolve. `docs/reference/libraries/` pages are not size-gated, and neither is `docs/users-guide/`.

## How each case is verified

**No new test.** Nothing here changes behaviour; the deliverable is documentation plus one `NOTE:`, and the project's rule is explicit that wiring and prose get no tests. What does need verifying is that every claim is true of the running server rather than of the scripts alone, and the way to do that is to run the engine, not to write a fixture: start the in-process harness, create an ordinary user, and confirm by evaluating `UserHasRight` and by attempting a call that the two headline claims hold — an ordinary account cannot call `PlatformExecute`, and can call `HTTP`. Report in the handoff what you ran and what came back. If either claim turns out false against a live server, stop and say so: the documentation is then describing something other than the product, and that is a finding, not a wording problem.

The existing `tests/libraries/TestFramework.Coverage.Scripts/Documents/SecurityLibrary.d4` is the coverage script for this area; run it (and re-run it if you touch any `.d4` under `libraries/`) so a stray edit to a register script is caught. Never change an expected value in a D4 test script to make it pass.

## TODO

- Re-derive the table above from the current tree before writing anything: the grants in each of the three libraries' register scripts and their upgrade scripts, the membership `System.CreateUser` adds, and the `System.HostImplementation` and `ExecuteAs` grants in `src/engine/DAE/Schema/SystemCatalog.d4`. Correct the table in this ticket's own terms if anything has moved.
- Confirm the two headline claims against a live in-process server, as above.
- Add a **Default rights** section to `docs/reference/libraries/System.Platform.md`, `System.Internet.md` and `System.Integration.md`.
- Add the cross-cutting subsection to `docs/users-guide/security.md`: every account joins `System.User`; a grant to role `User` is a grant to everybody; libraries differ; `System.HostImplementation` is granted to nobody and what that protects; `Admin` and `System` are outside the right system; `PlatformUser`, `SecurityUser` and `CatalogUser` exist with no members.
- Add the accepted-tradeoff `NOTE:` to `libraries/System.Internet/Documents/Register.d4`, with its revisit condition. Preserve that file's line endings and byte-order-mark state.
- Run `python tools/docs-link-check/check_links.py docs`.
- File a ticket for any grant this review concludes should actually change — do not change it here.
- Update the `security-operator-rights-review` row in the plan's WS11 table, and amend the WS11 finding bullet about `System.Platform` to record that the default grants were confirmed and what they are.
- Build, then run the security coverage script and any fixture covering the files you touched; name the filters in the handoff.
