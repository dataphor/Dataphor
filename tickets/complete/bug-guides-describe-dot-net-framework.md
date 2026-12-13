description: The user guide, the developer guide and the glossary no longer tell the reader the product runs on an old Microsoft runtime. Thirteen sentences were reworded, three mentions that are deliberately about the previous release were left alone, and the review pass corrected one sentence that said the opposite of what it meant.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/users-guide/architectural-overview.md, docs/users-guide/dataphor-server.md, docs/users-guide/deploying-the-windows-client.md, docs/developers-guide/d4-catalog.md, docs/developers-guide/dataphor-product-anatomy.md, docs/developers-guide/form-automation.md, docs/developers-guide/presentation-overview.md, docs/developers-guide/implementing-data-types.md, docs/glossary.md
difficulty: easy
----
## What landed

Documentation only; nothing under `src/`, `libraries/` or `tests/`. Release 4.0 runs on .NET 10 and has no .NET Framework build; the converted 3.x guides said otherwise in 13 places, and those sentences now name .NET (and, in the architectural overview, .NET 10) instead. Three remaining mentions of the .NET Framework are deliberate statements about release 3.x or about ClickOnce, and stay.

`ticket(implement): bug-guides-describe-dot-net-framework` reworded the 13 sentences across nine pages, dropped the word "application domain" from the three sentences that used it (on .NET 10 a process has one domain and no API makes another, so the concept is gone rather than renamed), added a clarifying clause at `docs/users-guide/deploying-the-windows-client.md`:86 so a future sweep does not "correct" the one accurate .NET Framework mention in the middle of a .NET 10 prerequisites section, and fixed a dropped capital inherited from the AsciiDoc conversion at `docs/users-guide/dataphor-server.md`:88.

The review pass rewrote the hosting sentence at `docs/users-guide/dataphor-server.md`:78, which as written said the opposite of what it meant, and restored a broken table alignment. Details below.

## Review findings

**Checked.** The implement diff read line by line before the handoff summary; each of the 13 reworded sentences read in place in its own paragraph for sense, not just for the absent word; the two clauses that *add* information rather than remove it; the three kept mentions read in place; the claim that each named host really can host a server in-process, checked against the code rather than the ticket; byte-order-mark and line-ending state measured per file after the edits (all nine still no byte-order mark, CRLF, no mixed endings, no paragraph reflowed); `python tools/docs-link-check/check_links.py` (566 files, 4274 links, 0 errors), `python tools/docs-size-check/check_size.py` (58 files, 0 over the limit) and `python tools/docs-migration-notes/check_notes.py` (330 entries, 0 errors) after the review's own edits.

**Fixed in this pass (minor).**

- `docs/users-guide/dataphor-server.md`:78 said the server can be hosted "inside another .NET application that starts it in its own process". In-process hosting means precisely that the server does *not* get a process of its own — it shares the host application's — so the sentence inverted its own meaning. It now reads "or in-process inside another .NET application, which then shares its process with the server", and the list of hosts ends "each can host one this way". "In-process" is also the word the code uses (`InProcessAlias`), so the guide and the program now agree.
- `docs/developers-guide/form-automation.md`:208 and 229. Shortening the header cell from "Native Representation (.NET Framework type)" to "(.NET type)" left the separator row and every body row padded to the old width, so the source table no longer lined up. The header cell is padded back to 43 columns. Rendering was never affected; this is source hygiene.

**Verified, not defects.**

- The three named in-process hosts at `docs/users-guide/dataphor-server.md`:78 all exist: `src/windows/Dataphoria/Dataphoria.cs`:337 and `src/windows/Frontend.Client.Windows/Forms/ServerConnectForm.cs`:339 both construct an `InProcessAlias`, and `src/hosts/Cli/` carries in-process handling across six files.
- The grep the ticket claims as its reproduction re-runs clean: `.NET Framework` across `docs/users-guide`, `docs/developers-guide`, `docs/glossary.md`, `docs/d4-language-guide` and `docs/reference` returns exactly the three kept sentences (`deploying-the-windows-client.md`:86, `deploying-the-windows-client.md`:110, `troubleshooting.md`:82), and `application domain`/`AppDomain` across the same set returns nothing.
- The vocabulary the ticket listed as out of scope and still accurate is untouched and genuinely accurate: ".NET CLR class/type" at `developers-guide/implementing-data-types.md`:34 and `developers-guide/scalar-type-mapping.md`:23 (the common language runtime is still the name of .NET's runtime), and "Microsoft .NET application" at `users-guide/dataphor-service.md`:335 and `users-guide/dataphoria-libraries.md`:39.
- `docs/users-guide/troubleshooting.md` and `docs/developers-guide/scalar-type-mapping.md` are absent from the diff, as the handoff said.
- The footnote the edited paragraph depends on, `implementing-data-types.md`:436, defines a .NET assembly without naming a framework version, so the rewording above it left nothing stale behind it.

**No new test, and none run.** The reproduction is a grep, recorded above. No test covers prose under `docs/`: `tests/UI.Tests/RetiredDomainTest.cs`:52 states in its own comment that prose under `docs/` is deliberately outside its scan, because prose is content a reader judges. `git diff --name-only` for both the implement and the review passes is documentation only, so there was nothing to build and no fixture or coverage script that could cover the change. A vocabulary guard over the guides would need an allow-list of the three historical sentences, which is more machinery than three sentences are worth.

**No migration note.** Nothing an application, a deployment script or a C# extension could notice changed.

**No tickets filed, and why.** The handoff names one known gap: the wider "make the guides describe 4.0" sweep that `docs-retire-removed-client-text` recorded as "other 3.x-isms in the guides are untouched and unsurveyed". This ticket closed the runtime-name instance of that class and did not grow to survey the rest, which is the right call. A survey ticket has no root-cause site to name, and a spot-check for the obvious remaining 3.x-isms across the guides and the glossary (Silverlight, web or browser client, `.asmx`, .NET Remoting, Windows XP, Server 2003, Visual Studio 200x, Internet Explorer) found only two hits, both already correct 4.0-aware statements that name the removed thing as removed: `users-guide/dataphor-service.md`:164 and `users-guide/frontend-clients.md`:19. With no evidenced instance, there is nothing to file; the class stays recorded here and in `complete/23-docs-retire-removed-client-text.md`.

The second gap that ticket recorded, run-together headings in `docs/developers-guide/d4-comparison-with-sql.md`, **does not reproduce**: all 20 headings on that page are well-formed `#`-prefixed lines, and nothing matches the run-in-bold-glued-to-prose pattern. Either a later pass fixed it or the original note was loose. No ticket, no tripwire.

**Tripwires: none.** Nothing here is conditional — the defect was a factual error in prose, now corrected, with no "fine until X happens" edge to park.

**Accepted tradeoffs: none encountered.** No `NOTE:` at any touched site.
