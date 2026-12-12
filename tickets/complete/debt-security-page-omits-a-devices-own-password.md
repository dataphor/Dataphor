description: The security chapter listed every place a Dataphor server keeps a readable password except one — the password a server uses to log in to a back-end database. That gap is now filled, and the review found the new text had understated the problem: the password sits in the clear in three places, not one.
architecture: docs/modernization-plan.md#ws11-security
files: docs/users-guide/security-posture.md, tickets/blocked/65-security-password-storage-design.md
----
Documentation-only change to one page, plus a measured correction appended to a parked design ticket. No source changes, no migration note, no new test.

## What landed

[docs/users-guide/security-posture.md](../../docs/users-guide/security-posture.md), section *Stored passwords are recoverable by anyone who has the product*, gained a paragraph on the one kind of password the page had never mentioned: the credentials a device carries of its own, used to reach its back end for any account that has no device user mapped. The section's *What to do* paragraph and the chapter's *Restrict the instance directory…* checklist bullet were extended to match.

`ticket(implement): debt-security-page-omits-a-devices-own-password` wrote that paragraph around the claim that the value is **not in the catalog at all**. The review measured that claim and it is false, so the paragraph was rewritten in this stage. The corrected text is below under *Review findings*; the short version is that the password is in the clear in three places at once — the library's registration script, the catalog store, and a script of the server's state — and the page now says so.

Paragraph positions were not changed and nothing was reflowed, so the four parked work items that each owe this section a paragraph (`65-security-password-storage-design`, `62-security-admin-default`, `66-security-transport-design`, `feat-integrated-authentication`) still land as insertions rather than rewrites.

## Review findings

### Checked

- **Every factual claim in the implement diff against its code site**, re-read rather than taken from the handoff: `Schema.Device.GetDeviceSessionInfo` (`src/engine/DAE/Schema/Device.cs:1276`) for when a device's own credentials are used; `ApplyDeviceSettings` (`:677`) for the configuration-file route; `Password`'s asymmetric getter/setter (`:1267`); `SaveSystemDeviceSettings` and `SaveDeviceSettings` (`src/engine/Server/Server/Server.cs:340`, `:362`) for what a state script emits. All held as the handoff described them.
- **The one claim the handoff had *not* measured** — that the value is absent from the catalog — by following the persistence path the handoff never looked at, then running it. This is where the finding below came from.
- **Whether an ordinary account can reach the plaintext through D4.** The page already claims the scripting operators are granted to no role; this was verified live for both `ScriptServerState` and the separate `Script` operator, which emits the same class definition. An ordinary account calling `Script` on a device is refused for the right `System.Script…Execute`. The page's existing claim holds and needed no change, and there is no new exposure to an ordinary account.
- **The surrounding paragraphs** for claims the finding invalidated — the section's opening universal and the *What to do* contrast, both of which needed correcting, and the *Two things limit how far that reaches* paragraph, which remains accurate (no catalog *table* exposes the value; it is in the stored statement text).
- **Source hygiene and the doc gates**: no byte-order mark, LF line endings, one paragraph per line, no reflow.

### Found and fixed in this pass

**The new paragraph's bolded lead sentence was wrong, and it understated the exposure.** It read *A device's own password is not in the catalog at all*, and the paragraph went on *Those are not kept in the instance's bookkeeping with the others*. Both are false. `Schema.Device.EmitStatement` clones the whole `ClassDefinition` into a `CreateDeviceStatement` for every emit mode, `ServerCatalogDeviceSession.ScriptPersistentObject` emits that as D4 text, and `InternalInsertPersistentObject` writes the text into the catalog store for any device that is not an application-transaction object. The password is therefore in the catalog store — not encrypted like the other three, but **in the clear**.

Measured 2026-12-12 against a server started from the 4.0 sources, by creating `create device … class "System.MemoryDevice" attributes { "Password" = "<literal>" }` through `dataphor d4 run --in-process` over a copied library folder:

- The literal is present in the instance's `Catalog/DAECatalog.sqlite`, inside the stored statement text (`create device .General.… class "System.MemoryDevice" attributes { "Password" = "<literal>" } static tags { DAE.ObjectID = "…" }`).
- `ScriptServerState()` emitted `alter device … alter class { alter "Password" = "<literal>" }`, the value as written.
- In the same instance and the same script, an account's own password and a device user's were **not** findable in either the catalog store or the state script — only their encrypted forms appear. So the contrast the section draws is real, and sharper than the page had it.

Four edits, all inline in this stage, no ticket needed:

- The paragraph now leads **A device's own password is never encrypted anywhere** and names all three places, with the configuration-file route described accurately: supplying the value as a device setting puts it in the clear in that file and keeps it *out* of the catalog store and the state script, because `ApplyDeviceSettings` sets the live property and never touches `ClassDefinition`. The *read from the 4.0 sources* hedge is gone — the whole paragraph is now measured.
- The section's opening sentence said *Every password an instance stores … is encrypted with a single key*, a universal the new paragraph falsifies. It now reads *Three of the four kinds of password an instance holds … are encrypted*, and points at the fourth.
- The *What to do* advice had the wrong contrast — *keeps the back-end password in the catalog rather than in a file*, when both are in the catalog. The advice itself survives for a better reason: a device user keeps the password *in its encrypted form* and out of a registration script a deployment copies around.
- The checklist bullet said only a registration script holds that one in the clear; it now names the registration script, the catalog store and a state script.

### Found, and taken somewhere other than a ticket

**The same wrong premise sits in a parked design ticket, and it is a design input there.** `tickets/blocked/65-security-password-storage-design.md` is where the *stored nowhere* reading came from — its evidence table's fourth row says the value is stored **nowhere — it is a class-definition attribute, stored as DDL text**. That row was appended to in place rather than filed as a new ticket, because 65 is awaiting an owner decision and this changes what that decision is choosing between: its sealing seam is the catalog-write path, which a device's own password never passes through, so making `Schema.Device.Password` a pass-through as drafted would leave the value plaintext in the catalog store rather than sealing it; its in-place-rebuild reassurance does not cover this value; and the 200-character column constraint that decides the rest of the design does not bind it at all. The correction carries the measurement and names the three consequences without resolving them — that is the owner's call, not this ticket's.

### Nothing filed, and why

- **No ticket.** The one finding was a factual error in the prose under review, fixed inline in the same paragraph it was introduced in. There is no code defect behind it and no class of problem for the architecture ladder to climb — no type, property test or boundary invariant applies to a sentence in a user's guide.
- **No tripwire.** Nothing found is conditional. The paragraph was simply wrong and is now right; there is no "fine now, matters if X" left at any site.
- **No accepted tradeoff re-opened.** No `NOTE:` at any site this ticket touches bears on the finding.
- **One process observation, recorded here only.** The plan ticket made the live measurement explicitly optional and the implement stage declined it, keeping the weaker *read from the 4.0 sources* wording — and the single claim that turned out to be false is precisely the one carrying that hedge. The measurement cost about ten minutes in this stage and would have cost the same there. Worth knowing for the next ticket that writes a security claim, but it is a judgment about ticket authoring rather than a code-level invariant, so it does not meet the filing bar.

## Measurements

- **Word count: 2,798** (`wc -w docs/users-guide/security-posture.md`, 2026-12-12), up from 2,436 before the implement stage and 2,691 after it. No cap applies to this page — `tools/docs-size-check/check_size.py` gates only `docs/architecture*` (1,500 words) and `docs/migration-notes*` (4,000).
- `python tools/docs-size-check/check_size.py` — clean: 56 files checked, 0 over the limit, confirming no gated page was touched.
- `python tools/docs-link-check/check_links.py` — clean: 564 files, 4,248 links, 0 errors. Neither stage added a link.
- Hygiene preserved: no byte-order mark, LF line endings, one paragraph per line, no reflow of neighbouring paragraphs.

## Tests

None added, and none owed. No subsystem's behaviour is ported or changed by either stage — the diff is prose — so the project's characterization-test rule does not apply, and there is no defect to reproduce: the engine behaves exactly as the corrected page now describes. The live measurement that found the error was taken with `dataphor d4 run --in-process` over a copied library folder and a throwaway instance directory, which is the project's standing route for a live-behaviour question and deliberately leaves no fixture behind.

No build or test command was run. Per the project's by-stage testing rule, review runs the implement stage's targeted set one ring wider; the implement stage's set was empty because its diff contained no source file, and this stage's diff contains none either. There is no test whose coverage either diff could affect. The pre-built CLI in `artifacts/layout/debug` was used as-is for the measurement.
