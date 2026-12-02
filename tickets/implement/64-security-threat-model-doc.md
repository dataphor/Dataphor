description: Write down, in one page an administrator can read, what this product does and does not protect — where its trust boundaries are, what it leaves open today, and what to do about each — because that information currently exists only as scattered facts in the source and in internal planning documents.
prereq: security-operator-rights-review
architecture: docs/modernization-plan.md#ws11-security
files: docs/users-guide/security.md, docs/users-guide/README.md, docs/README.md, docs/users-guide/dataphor-service.md, docs/architecture.md
difficulty: medium
----
## What this is for

The plan's WS11 target asks for "a short threat model in `docs/admin/security.md`". The product's documentation suite does not have an administrator guide — it has three guides (User's, Developer's, Reference), and administration material lives in the User's Guide: `docs/users-guide/dataphor-service.md` documents the Windows service and the machine's instance list, and `docs/users-guide/security.md` documents the role-based right system. So the page goes in the User's Guide beside the security chapter, not in a new `docs/admin/` folder with one file in it. Pick a name in that chapter's voice — `docs/users-guide/security-posture.md` or `security-hardening.md` — and say in the handoff which you chose. The plan's path is a pre-reorganization guess, and the plan row should be amended to the real path as part of this ticket.

The reason this is worth a page rather than a paragraph: every fact it states is already true and already written down *somewhere* — in `docs/architecture.md`, in the migration notes, in decision D17, in the WS11 findings list, in a code comment — and none of those are places an administrator looks. An administrator deciding whether this product may hold a given kind of data has nowhere to read the answer.

## What the page must say

Write it as the honest current posture, in the chapter's own voice, for a person deploying the product — not as a plan and not as a list of defects. Where something is weak, say so plainly and give what can be done about it today. Four parts:

**Where the boundaries are.** What authenticates (a user ID and password checked against the catalog), what does not (the transport), what runs with whose rights (every operator in a library runs inside the server process, with the server's own rights, against the server's file system — `docs/reference/libraries/System.Platform.md` already says this of its own library and the general statement belongs here), and what the accounts above the right system are (`Admin` and `System`, from which no right can be revoked). `docs/architecture.md` is the source for the process and protocol shape; do not restate its internals, link it.

**What is not protected, as of 4.0.** Each with its remedy:

- **Connections are not encrypted or authenticated at the transport level.** This is decision **D17**, already settled and already documented for operators in `docs/users-guide/dataphor-service.md` and for alias users in `docs/users-guide/aliases.md`: the product's own secured-connection settings have never reached a binding, a client asking for one is refused naming the setting, an instance or server link asking for one is warned, and a site that needs an encrypted channel supplies its own binding through `DataphorServiceUtility.BuildBindingCall` or `DataphorServiceHostHooks.BuildBindingCall`. The page states the consequence — credentials and data cross the network in the clear unless the site has done that — and links both existing passages rather than repeating them. Transport security as a designed capability is being worked separately (`security-transport-design`); say that it is not in this release, not that it is coming on a date.
- **Stored passwords are recoverable by anyone who has the binaries.** User passwords and device-user passwords are encrypted with a key and initialisation vector compiled into the product (`src/engine/DAE/Schema/Security.cs`, and the same values again in `src/protocol/NativeCLI/SecurityUtility.cs`), so the encryption protects the catalog file against a reader who does not have the product, and nothing else. Say it at that level — what an administrator can conclude — and do not print the key, the file layout, or a recipe. The remedy is operational, and it is the one to give: treat the catalog file and its backups as holding recoverable passwords, and keep the instance directory's permissions accordingly. Being changed by `security-password-storage-design`; same treatment as above.
- **The built-in `Admin` account is created with no password.** With the remedy, and a link to the warning an operator will see at every start of a hosted instance whose administrator password is empty, which `security-admin-password-warning` adds to `docs/users-guide/dataphor-service.md`.
- **Default rights are not uniform across the shipped libraries**, and the network-reaching operators are granted to every account while the file and process ones are granted to a role with no members. The facts and their reasoning are `security-operator-rights-review`'s, which is this ticket's prereq: summarise its conclusion in two or three sentences and link the three reference pages and the security chapter's new subsection. Do not re-derive it.

**What an administrator can do today.** A short checklist, each item traceable to something above: set an administrator password; keep the instance directory and its backups restricted; do not grant `System.HostImplementation` or membership of `PlatformUser`, `SecurityUser` or `CatalogUser` without deciding to; put the server on a network segment you trust, or supply your own secured binding; prefer per-user accounts over shared ones so the right system means something.

**What is out of scope for the product.** Operating-system account security, the back-end databases a device federates (each has its own account model and its own credentials, kept as device users), physical and backup security, and the security of application D4 code, which can grant rights and reach the network as freely as the libraries can.

## Edge cases & interactions

- **Three of the four weaknesses are being changed by other tickets.** Write the page so that each statement names the release it describes rather than a future one, and so that amending it later is a paragraph, not a rewrite. Add a `NOTE:`-style line in the page's own prose, or a short comment in the plan row, recording that `security-password-storage`, `security-transport` and `security-admin-default` each owe this page an amendment when they land — and name the page in each of those tickets' TODO lists if it is not already there. Verified by inspection.
- **This page must not become a second copy of the right system.** `docs/users-guide/security.md` owns users, rights and roles; the new page owns the posture and links to it. Where they would overlap, the new page links. Verified by inspection.
- **Do not write anything that reads as an exploit.** The rule for this page is: state what an administrator must conclude and what to do, never how to carry the attack out. No key material, no file offsets, no step-by-step. This repository is public.
- **The page must be reachable.** `docs/README.md` and `docs/users-guide/README.md` both carry the numbered contents; a new chapter page has to be added to both in the right place (beside Security), or it is a page nobody can navigate to. `.github/workflows/docs.yml` runs `tools/docs-link-check/check_links.py` over `docs/`, so every link has to resolve; `docs/users-guide/` is not word-gated, but "short" is the brief — one page, read end to end.
- **Privacy.** No customer name, deployment name, internal host name or path anywhere in it.

## How each case is verified

**No new test.** The deliverable is one documentation page plus two contents entries. The verification that matters is factual: every claim on the page must be traced to a code site or to an existing document, and the trace recorded in the handoff as a claim-to-site table — the same discipline `host-instance-configuration` was held to, and the reason its review caught six wrong statements. A documentation page's failure mode is being wrong, and the only check for that is re-deriving each claim rather than copying it from this ticket.

Run `python tools/docs-link-check/check_links.py docs` and `python tools/docs-size-check/check_size.py` (the second will not gate this page, but it confirms you have not pushed a gated page over its limit by editing it).

## TODO

- Read `docs/users-guide/security.md`, `docs/users-guide/dataphor-service.md`'s *Instance Configuration* material, `docs/users-guide/aliases.md`'s out-of-process paragraph, `docs/architecture.md`, decision **D17** in the plan, and the WS11 findings list before writing. Read what `security-operator-rights-review` landed and link it rather than re-deriving it.
- Re-derive each claim about stored passwords and the administrator account from the code sites named above; do not take them from this ticket.
- Write the page in the User's Guide beside the security chapter, in four parts: boundaries; what is not protected in 4.0, each with its remedy; the administrator's checklist; what is out of scope.
- Add it to the contents in `docs/README.md` and `docs/users-guide/README.md`.
- Add a link to it from `docs/users-guide/security.md`, and from the security material in `docs/users-guide/dataphor-service.md`.
- Record in the page (or at the plan row) that `security-password-storage`, `security-transport` and `security-admin-default` each owe it an amendment, and add the page to those tickets' file lists so the obligation is visible from both ends.
- Amend the plan: the WS11 target's `docs/admin/security.md` becomes the real path, and the `security-threat-model-doc` row says what landed.
- Run both documentation checks.
- Handoff: the page name you chose, and the claim-to-site table.
