description: The security chapter listed every place a Dataphor server keeps a readable password except one — the password a server uses to log in to a back-end database can sit in plain text in a file in the application's own folder. That gap is now filled, and administrators are told to protect that folder too.
architecture: docs/modernization-plan.md#ws11-security
files: docs/users-guide/security-posture.md
difficulty: easy
----
Documentation-only change to one page. No source changes, no migration note, no new test.

## What changed

Three edits to [docs/users-guide/security-posture.md](../../docs/users-guide/security-posture.md), all in the *Stored passwords are recoverable by anyone who has the product* section and the chapter's checklist:

- **A new paragraph**, inserted between the paragraph that begins *A catalog rebuild script carries them too* and the one that begins *Passwords are also matched without regard to case*. It leads with the bolded sentence *A device's own password is not in the catalog at all*, matching the bolded-lead pattern of every other paragraph in that part of the section. It says that a device can carry credentials of its own used for any account with no device user mapped; that the password is part of the text of the defining statement, ordinarily a line in a library's registration script, so it sits in the clear in a file under the instance's library directory; that an administrator can instead put it in the clear as a device setting in the instance's configuration file; that a script of the server's state repeats each device's settings verbatim, so a rebuild script carries it as written; and that the in-memory encryption changes nothing about either file.
- **Two sentences appended to the section's *What to do* paragraph**, telling an administrator to restrict the library directory the same way where a device there has credentials of its own, and to prefer a device user per account so the back-end password stays in the catalog rather than in a file a deployment copies around.
- **The *Restrict the instance directory…* bullet in *What an administrator can do today*** now names the library directory alongside the others, and its closing sentence was corrected: it used to say *They all hold recoverable passwords*, which would be wrong about the newly named item. It now reads *They hold recoverable passwords, and a registration script that defines a device with credentials of its own holds that one in the clear.*

The surrounding paragraphs were not restructured or reflowed, so the four parked work items that each owe this section a paragraph (`65-security-password-storage-design`, `62-security-admin-default`, `66-security-transport-design`, `feat-integrated-authentication`) still land as paragraph insertions rather than rewrites.

## What a reviewer should check

- **Each claim against its code site.** All four were re-read from the 4.0 sources on 2026-12-12 while implementing, and all four held: device credentials are used only when no device user resolves (`Schema.Device.GetDeviceSessionInfo`, `src/engine/DAE/Schema/Device.cs:1276`); a device setting in the instance configuration is applied by name through `ClassLoader.SetProperty` (`ApplyDeviceSettings`, `src/engine/DAE/Schema/Device.cs:677`); a script of the server's state copies `device.ClassDefinition.Attributes` into an `alter device` statement verbatim with nothing redacting on the way out (`SaveSystemDeviceSettings`, `src/engine/Server/Server/Server.cs:340`); and `Password`'s setter encrypts while the getter returns the encrypted form (`src/engine/DAE/Schema/Device.cs:1267`). The claim that the defining statement is ordinarily a line in a library's `Documents\Register.d4` comes from [Working with Libraries](../../docs/developers-guide/working-with-libraries.md), and the library-directory default from [the instance settings](../../docs/users-guide/dataphor-service.md#the-settings).
- **No claim is wider than its evidence.** In particular the paragraph says *read from the 4.0 sources 2026-12-12*, not *measured* — see the gap below.
- **Voice and position.** Whether the new paragraph reads as the page's own prose and sits where the section's argument wants it.

## Known gaps

- **The optional live measurement was not done.** The ticket offered a ten-minute, explicitly-optional step: create a device with a `Password` class-definition attribute through the in-process engine, call `ScriptServerState`, and look for the plaintext in the emitted `alter device` statement, upgrading the paragraph's wording from *read from the 4.0 sources* to *measured*. I skipped it and kept the weaker wording, which the ticket names as the acceptable outcome. The claim rests on `SaveSystemDeviceSettings` copying `ClassDefinition.Attributes` verbatim, read directly. A reviewer who wants the stronger wording would have to run that script; nothing else in the paragraph depends on it.
- **The page is longer than the ticket estimated.** The ticket predicted roughly 170 added words; the actual addition is 255.

## Measurements

- **Word count: 2,691** (`wc -w docs/users-guide/security-posture.md`, 2026-12-12), up from 2,436 before the change. No cap applies to this page — `tools/docs-size-check/check_size.py` gates only `docs/architecture*` (1,500 words) and `docs/migration-notes*` (4,000).
- `python tools/docs-size-check/check_size.py` — clean (56 files, 0 over the limit), confirming no gated page was touched.
- `python tools/docs-link-check/check_links.py` — clean (564 files, 4,248 links, 0 errors). The additions introduce no new link.
- File hygiene preserved: no byte-order mark, LF line endings, one paragraph per line, no reflow of neighbouring paragraphs (`git diff --stat` shows 4 insertions, 2 deletions in the one file).

## Tests

None, and none owed. No subsystem's behaviour is ported or changed, so the project's characterization-test rule does not apply, and there is no code path to reproduce. No build or test command was run: the diff contains no source file.

## Review findings

(for the reviewer to fill)
