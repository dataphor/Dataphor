description: The record of what changed between release 3.1 and 4.0 is a running list written in the order the changes happened, which is the wrong shape for the person actually moving an application across. Turn it into a guide that says what to do, in the order to do it.
prereq: docs-admin-guide
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/migrating-to-4.0.md, docs/migration-notes.md, docs/users-guide/administration.md, docs/README.md, docs/modernization-plan.md
difficulty: medium
----
# A guide for moving an application from 3.1 to 4.0

## What this is

`docs/migration-notes.md` and the thirteen pages under `docs/migration-notes/` are a running list: an entry is written as each change lands, filed by the kind of artifact it affects, and each entry carries the literal strings an application would contain if the change touches it. That is exactly the right shape for the people writing the port, and it has been kept honestly - about 21,400 words across the pages.

It is the wrong shape for the one reader it was built for. Someone moving an application from 3.1 wants to be told what to do, in the order to do it: stand up a 4.0 instance, move the libraries and form documents, rebuild the catalog, recompile any custom C# extensions, open the application's screens, and know what will have changed under them. The notes index already gives that reader a mechanical procedure - pick the pages for the artifacts you have, grep them for the `Look for` terms, read what you hit - but a procedure is not a plan, and it cannot tell you that the catalog rebuild has to come after the libraries are in place, or that some of the changes it records cannot be found by grepping anything.

This ticket writes the plan. Its own forward reference already exists and this ticket closes it: the first paragraph of `docs/migration-notes.md` says "It will be turned into a proper guide before release (`docs-migration-guide-custom-code` in the plan)".

## Where it goes, and why it is not installed with the product

**A new page, `docs/migrating-to-4.0.md`**, beside `docs/migration-notes.md`, listed in the *Project documents* section of `docs/README.md`.

It is a project document, not a shipped one, and that is a decision rather than an oversight. The guide's whole substance is sending the reader into the notes pages, and those pages are deliberately not installed with the product - the install image carries the three guides, the glossary and the bibliography, and its own index says in as many words that the project's documents live with the source. A page under `docs/users-guide/` may not link to anything outside the installed set, because the installer's build runs the link checker over the built image; a shipped migration guide would therefore have to either duplicate 21,400 words of entries or send the reader to pages they do not have. **Tradeoff, recorded here so the next reader does not re-litigate it:** a customer does not find this guide in their install folder, and reaches it instead from the repository, whose address the shipped index already carries once for this purpose. If that turns out to be the wrong call, the fix is to ship the whole `migration-notes` set as a fourth installed folder and move the guide into it - not to copy entries into the User's Guide.

Two things follow:

- **It is not in a word-capped set.** `tools/docs-size-check/check_size.py` caps the architecture pages at 1,500 words and `docs/migration-notes.md` plus `docs/migration-notes/**` at 4,000. A page at the `docs/` root is in neither set. **Do not add it to either** - the cap would force a split of the one document whose value is being a single readable path. It still should not sprawl: aim for roughly 2,500 to 3,500 words, because anything longer stops being a path and becomes a second copy of the notes.
- **The notes set keeps its shape.** Do not move the guide into `docs/migration-notes/`: that folder is one page per kind of artifact, `tools/docs-migration-notes/check_notes.py` validates it against `tools/docs-migration-notes/pages.tsv`, and a narrative page there would be neither.

## Do not rewrite `docs/migration-notes.md`

It stays the index. Two reasons, both load-bearing: twenty-eight citations in seventeen files under `src/` and `tests/` point at it as the record (there is an accepted-tradeoff `NOTE:` at the foot of that page explaining why they are not repointed), and its "How to run a pass over an application" steps are the mechanical procedure the guide sends the reader into.

The only edit it takes is the forward-reference sentence in its first paragraph, which becomes a link to the new guide, and a line saying which reader each document is for.

## The guide's shape

Chapters in the order of the move. Each step says what to do, what decides it, and which notes pages to run the grep procedure against - it does **not** restate entries. Where a step depends on an earlier one, say so; that ordering is the thing the notes cannot express and the main reason this document exists.

- **Before you start.** What does not happen: 4.0 does not convert a 3.x catalog and does not read one. What you need in hand: the application's D4 libraries, its catalog rebuild scripts, its form documents, and the source of any custom C# extension. That the 3.1 installation can stay installed and keep running throughout, so this is not a cutover under time pressure. And the one thing to establish first - whether the application has custom C# at all, because that chapter is the long one and most applications skip it.
- **Stand up a 4.0 instance.** Short, and mostly links: `docs/users-guide/installing-dataphor.md` and `docs/users-guide/administration.md` (both written by `docs-admin-guide`, this ticket's prerequisite) for the install, the instance, the ports and the service. What belongs here rather than there: that the instance you are migrating onto should be a scratch one until the rebuild is clean, and why a rebuild must be pointed at a *copy* of the library folders.
- **Move the libraries and the form documents.** What a library directory holds, what the `.d4l` descriptor is, what has changed about registration and upgrade. Send the reader to `migration-notes/catalog-and-libraries.md` and `migration-notes/forms-and-the-windows-client.md`.
- **Rebuild the catalog.** Link the *Rebuilding, exporting and checking a catalog* section of `docs/users-guide/command-line-tools.md` for the command, and keep here only what is migration-specific: that the users, roles, rights and device users live only in the store and so only in whatever script creates them, so a 3.1 deployment that never had such a script needs one written before the first rebuild; and that `--fresh` is how you iterate - the rebuild is meant to be run again and again until it is clean. Send the reader to `migration-notes/d4-language.md`, its two sub-pages, and `migration-notes/d4-transactions.md` for what their scripts may now compile differently.
- **Recompile custom C# extensions.** The long chapter, and the one the work item is named for. What a 4.0 extension project looks like - target framework, the SDK-style project, which assemblies to reference and under what names, package references. Then the order to work through the five pages that hold the entries: `migration-notes/extensions-platform.md` (assembly names and versions, the .NET APIs that are gone or now throw - start here, because it fails the build rather than the behaviour), `extensions-engine.md` and its `value-ownership.md` sub-page, `extensions-catalog.md`, `extensions-client-and-protocol.md` with its `client-and-provider.md` sub-page, and `extensions-user-interface.md`. Say what each page is for in one line so the reader can skip the ones they have no code in. And `migration-notes/building-from-source.md` for anyone who builds against the tree rather than against shipped assemblies.
- **Open the application.** The Windows client and the development environment, and `docs/users-guide/deploying-the-windows-client.md` for a ClickOnce site, including the note already there on upgrading a 3.x ClickOnce deployment. This is the step that proves the migration, so say what "done" looks like: the application's screens open and behave.
- **What will have changed under you.** The chapter that justifies the whole document. Several recorded changes are behavioural and no grep finds them, because their entry's `Look for` cell says `nothing literal` and names how to tell instead - value lifetime and binary values, transaction and isolation behaviour, what a running form is told about defaults, checks and handlers. Gather those by page and say plainly that this is the class of change that will surprise a reader who only grepped, with a pointer to `migration-notes/d4-values.md`, `d4-transactions.md` and `d4-language/defaults-checks-and-handlers.md`.
- **A checklist** to work down and tick off, one line per step above.

## What it must not do

- **Do not copy entries.** If the guide and an entry disagree in six months, the entry is right, and the guide should have linked it.
- **Do not state how passwords are stored, or what the transport protects.** Three decisions are open with the owner (`security-password-storage-design`, `security-transport-design`, `security-admin-default`, all in `tickets/blocked/`) and will change `docs/users-guide/security-posture.md` when they are settled. The guide points at that page and says the rebuild script set is a secret because it carries every account's password in whatever form the release stores, which is true regardless of how that decision goes.
- **No customer name, path, schema, library name or data anywhere in it.** This repository is public. Use the same generic shapes the notes pages and `command-line-tools.md` already use.

## This guide gets executed, not just read

`compat-application-run` - in `tickets/backlog/feat-ws13-application-compat.md` - names `docs-migration-guide-custom-code` as a prerequisite: that work item runs the port against a real application corpus, following this guide. So write it as a procedure somebody will actually follow with an application in front of them, not as an overview. Where a step is genuinely not knowable until someone tries it, say so in the guide rather than writing a confident sentence that turns out to be wrong.

## Edge cases & interactions

| Case | How it is covered, and how that is checked |
|---|---|
| A link points at nothing | Every `migration-notes/**` link must name a page that exists, sub-pages included (`d4-language/`, `deployment-and-hosting/`, `extensions-client-and-protocol/`, `extensions-engine/` each hold one or two). `python tools/docs-link-check/check_links.py docs` reports 0 errors; it is a CI gate |
| The notes checker breaks on the index edit | The forward-reference sentence is inside `docs/migration-notes.md`, which `tools/docs-migration-notes/check_notes.py` parses. Run `python tools/docs-migration-notes/check_notes.py` after the edit |
| The new page gets capped | It is at the `docs/` root and in neither checked set. Do not add it to `check_size.py`. Run `python tools/docs-size-check/check_size.py` to confirm the gated sets are still clean |
| A dead link into the admin chapters | `docs-admin-guide` is this ticket's prerequisite, so `installing-dataphor.md` and `administration.md` exist. Confirm by reading them before linking - and if a section anchor is not there, link the page rather than inventing an anchor |
| The admin guide has no link back | `docs-admin-guide` deliberately does not link forward to a page that did not yet exist. **Add the back-link from `docs/users-guide/administration.md` in this ticket**, as a citation of `docs/migrating-to-4.0.md` by path with no link, because a User's Guide page may not link outside the installed set. The reason is in `docs-admin-guide`'s "The constraint that will catch you out" |
| The guide and the plan disagree | Mark the `docs-migration-guide-custom-code` row of the WS8 table done, naming the page, the way the other finished rows are marked |
| An application with no custom C# | The longest chapter is skippable, and the guide says so in *Before you start* rather than making every reader walk it |
| A reader who only greps | The *What will have changed under you* chapter exists precisely for the entries no grep finds. By inspection: every page whose entries carry a `nothing literal` cell is named there |
| Entries added after this lands | The guide links pages, not entries, so a new entry needs no guide edit. Say that in the guide's own opening, so the next person to add an entry knows they do not owe this page anything |

## No new automated test

A documentation page: no behaviour is ported or changed, so the project's characterization-test rule does not reach it. The three checkers above stand in; run all three and name them in the handoff. Do not add a test that asserts prose.

## TODO

- Read `docs/migration-notes.md` and every page under `docs/migration-notes/`, including the sub-pages, and note which entries carry a `nothing literal` cell - those are the *What will have changed under you* chapter.
- Read `docs/users-guide/installing-dataphor.md` and `docs/users-guide/administration.md` (landed by the prerequisite) so the deployment chapter links rather than repeats them.
- Write `docs/migrating-to-4.0.md` in the chapter order above, closing with the checklist.
- Replace the forward-reference sentence in the first paragraph of `docs/migration-notes.md` with a link to the guide, and say which reader each of the two documents is for.
- Add the citation of the guide to `docs/users-guide/administration.md` - by path, not as a link.
- Add the guide to the *Project documents* section of `docs/README.md`.
- Mark the `docs-migration-guide-custom-code` row of the WS8 table in `docs/modernization-plan.md` done, naming the page and the decision not to install it.
- Run `python tools/docs-link-check/check_links.py docs`, `python tools/docs-size-check/check_size.py` and `python tools/docs-migration-notes/check_notes.py`; all three clean.
