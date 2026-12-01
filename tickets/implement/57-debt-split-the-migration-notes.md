description: Split the long list of changes existing applications will notice into one page per kind of thing an application contains, with the old file left as the index a reader starts from, and add the new pages to the word-count check.
prereq: debt-migration-notes-look-for-forms
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/migration-notes.md, docs/migration-notes/, tools/docs-migration-notes/, tools/docs-size-check/check_size.py, tools/docs-size-check/README.md, docs/README.md, AGENTS.md, docs/contributing/writing-docs.md, tickets/rules/10-dataphor.md
difficulty: hard
----
## What this finishes

`docs/migration-notes.md` is the running record of every change an existing application, a deployment script or a custom C# extension can notice in the move from 3.1 to 4.0. Measured 2026-12-01, with every `Look for` cell filled, it is **41,215 words in 243 entries** across five tables, and it grows by design: the project's rules make every change that an application could notice add an entry in the same commit.

The chain ahead of this ticket gave every entry a `Look for` cell naming the literal strings an application would contain if the change affects it, and recorded in `tools/docs-migration-notes/pages.tsv` which page each entry belongs on. This ticket moves the entries onto those pages, turns the old file into the index a reader starts from, and puts the new pages under a word-count gate so the record cannot grow back into one long document.

**It is one commit.** The pages, the index, the gate and the rule change have to land together: a gate added before the pages exist turns the documentation workflow red, and a rule that still says "add an entry to `docs/migration-notes.md`" after the split sends the next landing ticket to a file that is now an index.

## The page set

`docs/migration-notes.md` stays where it is and becomes the index. The entries move to `docs/migration-notes/`, one page per kind of thing an application contains, which is the taxonomy declared by `debt-migration-notes-look-for-column` and recorded in `tools/docs-migration-notes/README.md`: `d4-language.md`, `d4-transactions.md`, `d4-values.md`, `catalog-and-libraries.md`, `devices-and-connections.md`, `forms-and-the-windows-client.md`, `extensions-engine.md`, `extensions-catalog.md`, `extensions-client-and-protocol.md`, `extensions-user-interface.md`, `extensions-platform.md`, `deployment-and-hosting.md`, `command-line-tools.md`, `building-from-source.md` - plus whatever child pages the back-fill tickets created under a folder named after a parent that passed the limit.

**`pages.tsv` is the authority, not this list.** If it names a page this ticket does not expect, write that page; if it omits one of the fourteen, do not write an empty page for it.

Each page holds one table with the same four columns the record has now, `| Status | Change | Look for | What to do |`, under a short heading and one sentence saying which artifacts it covers. **No entry's text is rewritten** - the cells move byte-for-byte.

## The root index

The index is what an agent or a person reads first, so it carries only what is needed to get to the right page:

- the preamble the document has now, kept, saying what the record is and that it will be turned into a guide before release (`docs-migration-guide-custom-code`);
- **how to run a pass over an application**, in a few lines: read this index, grep the application's artifacts for the `Look for` terms of the pages that match what the application contains, then read the matching entries. Say that an entry sits on exactly one page and that a change touching two artifacts may need a second page's terms;
- one line per page saying which artifacts it covers, in the order a reader would walk an application: D4, catalog and libraries, devices, forms, extensions, deployment, tools, build;
- **the maintenance rule**: a landing change adds its entry to the page for the artifact it changes, with a `Look for` cell;
- one line recording that about thirty comments in `src/`, `tests/` and the shipped D4 test scripts cite `docs/migration-notes.md` generically and land on this index on purpose - they are pointers to the record, not links to a section, and repointing each at a page would be a large diff through engine source for no reader's benefit. This is the accepted-tradeoff note for that decision; it lives here because the decision has no single code site.

The index must stay short - a few hundred words. It is not a summary of the record.

## The gate

`tools/docs-size-check/check_size.py` gates the architecture pages at 1,500 words today, with one `CHECKED` set and one `LIMIT`. This record needs its own limit, because the reasoning behind 1,500 does not transfer: the architecture pages are prose a reader navigates, and this is a lookup table a reader greps. At 41,215 words a 1,500-word cap forces about twenty-eight leaf pages, and since the artifact taxonomy has fourteen members the extra splits would have to be by subsystem - the producer's taxonomy that this record's whole criterion rejects - while multiplying the chance that a landing entry is filed on the wrong page. The reasoning is written out in full in `tools/docs-migration-notes/README.md`.

So generalize the tool rather than bending it: **one list of checked sets, each with its own limit.** The architecture set keeps 1,500; the record set - `docs/migration-notes.md` and `docs/migration-notes/**/*.md` - gets **4,000**. `EXCEPTIONS` stays global and stays empty. Each finding line has to say which limit the page was measured against, or a failure is ambiguous. `--limit N` keeps working as a what-if and now overrides every set's limit; say so in the help text and the README.

The response to a page over its limit is unchanged and is the point of the gate: split it into a parent page beside a folder of its own name. The limit is not raised and no exception is added.

**The number is now written down in more places than the tool claims.** `check_size.py`'s own comment and `tools/docs-size-check/README.md` both say three documents state the 1,500 rule, naming `AGENTS.md`, `tickets/rules/10-dataphor.md` and WS8 of `docs/modernization-plan.md` - but `docs/contributing/writing-docs.md` states it too, which makes five files rather than four. Correct that count while adding the second limit, and state in each place that the record set has its own.

## Edge cases & interactions

- **Nothing may be lost or reworded in the move.** Verified by script, not by eye: the multiset of data rows before and after must be identical, and the entry count per page must equal `pages.tsv`'s. Run the comparison against the pre-split file from `git show HEAD:docs/migration-notes.md` so the check is against what is committed, not against a working copy that the same script just rewrote.
- **A page over its limit must be split in this commit**, not left for the gate to fail on. The back-fill tickets report running per-page totals, so the overflow pages are known before this ticket starts - and as of the last of them (`debt-migration-notes-look-for-forms`, 2026-12-01) **no page is over the limit**: `check_notes.py` prints eighteen pages, the fullest `d4-language.md` at 3,541 words and `extensions-user-interface.md` at 3,513. Earlier text here expected `forms-and-the-windows-client.md` to need a child; measured it is 2,352 words, because the high-resolution entries that would have filled it are about the development environment or a control class and went to `extensions-user-interface.md`. So this ticket creates the fourteen parents and the four children `pages.tsv` names and no others - but re-run `check_notes.py` first, because every landing entry since adds words.
- **Every page must be reachable.** The link check reports a link that points at nothing but says nothing about a page nothing links to. The index must link every page, and `docs/README.md` must list them the way it already lists the architecture pages - a nested bullet per page. Verify by comparing the set of files under `docs/migration-notes/` against the links in both.
- **Letter case must match.** The link check runs on a case-sensitive file system and a Windows checkout is not; a page linked as `D4-Language.md` works locally and fails in the workflow.
- **The glob in the new checked set matches nothing until the pages exist**, which the tool treats as fine - but a literal path in a set must exist, so `docs/migration-notes.md` being listed literally is what keeps a renamed index from dropping out of the gate unnoticed. Keep it literal for that reason.
- **The index itself is in the gated set** and must pass, which it will at a few hundred words.
- **The append rule changes in four places, in this commit**: `AGENTS.md`, `docs/contributing/writing-docs.md`, `tickets/rules/10-dataphor.md` and the index's own maintenance line. Each must say that an entry goes on the page for the artifact the change affects and carries a `Look for` cell. `docs/contributing/README.md` carries a pointer with no rule in it and needs only its link checked.
- **`check_notes.py` has to follow the text.** It reads one file today; after the split it reads the index and every page. An empty `Look for` cell becomes an **error** rather than a report at this point, because the back-fill is finished and an empty cell can now only be a new entry that skipped the rule. Its tests move with it.
- **`tools/docs-size-check/README.md` has a table of documents deliberately outside the checked set, with the record's stale 18,573-word figure in it.** The row comes out - the record is inside the set now - and the README gains the second limit and why it differs. The `docs/modernization-plan.md` row stays; it belongs to `debt-split-the-modernization-plan`.
- **One reference in the documentation points at the record for a specific fact** rather than as a pointer: `docs/contributing/running-the-samples.md` cites it for the development environment's Help target not shipping. Repoint that one at the page that ends up holding the entry. The other documentation references - `AGENTS.md`, the root `README.md`, `docs/README.md`, `docs/contributing/README.md`, `docs/contributing/writing-docs.md`, `docs/users-guide/frontend-clients.md`, `docs/contributing/node-type-checklist.md` and the twelve in `docs/modernization-plan.md` - are generic and correctly land on the index; check each renders sensibly and leave the wording alone where it does.
- **Nothing in `tickets/` is rewritten.** The completed tickets are archives of landed work, and the open backlog tickets cite the record generically. `tools/docs-size-check/README.md` names this ticket's slug as the owner of the split; the slug survives the chain, so that reference stays correct.
- **Line endings and encoding.** The record is UTF-8 with no byte-order mark, CRLF in the working copy and LF in the index, and `.gitattributes` deliberately sets no `text` rule for Markdown. New pages must match: no byte-order mark, and the same terminator the working copy uses. Read and write with `newline=''`.
- **Moving a file and editing it are separate commits** by the project's rules. This is one commit because the gate and the rule cannot be split from the move without leaving the workflow red or the rule wrong; the entry text is moved unchanged, so the commit is a move plus new index, gate and rule text, not a move plus a rewrite. Say so in the commit message.
- **Seventeen entries point at another entry by position**, which is what "the cells move byte-for-byte" above collides with: `the entry below`, `its own entry below`, `the entries above`, `see the next section`, `see the entries under *Platform and deployment*`. Once the entries are on separate pages those phrases name nothing a reader can follow, and four of the seventeen point at an entry this chain assigned to a *different* page (the `BusyTimeout` entry cites error 130103, whose entry is in the D4 table). Found by `grep -nE "entr(y|ies) (above|below)|the next section|sections? (above|below)|under \*(Platform|D4|Custom|Forms|Building)" docs/migration-notes.md` over the 2026-11-30 text, which reports 17 rows. Decide one way for all of them - the cheapest being a link to the page that holds the target, since `pages.tsv` already says which page that is - and say in the handoff that this is the one edit the move makes to an entry's text.

## TODO

Phase 1 - move the text

- Write the split script in `tools/docs-migration-notes/`: read `pages.tsv` and the record, write one page per target, and compare the data rows before and after against `git show HEAD:docs/migration-notes.md`.
- Run it. Confirm the row multisets match and the per-page counts equal `pages.tsv`'s.
- Split any page over 4,000 words into a parent beside a folder of its own name, and record the child in `pages.tsv`.

Phase 2 - the index

- Rewrite `docs/migration-notes.md` as the index: preamble, how to run a pass over an application, one line per page, the maintenance rule, and the note about the generic citations in `src/`, `tests/` and the D4 test scripts.
- Add the page list to `docs/README.md` beside the architecture block.

Phase 3 - the gate

- Generalize `check_size.py` to a list of checked sets each with its own limit; architecture 1,500, record 4,000; findings say which limit applied; `--limit` overrides every set. Update `test_check_size.py`.
- Update `tools/docs-size-check/README.md`: the second set and its limit, why it differs, the corrected count of the files that state a limit, and the removal of the record's row from the deliberately-outside table.
- Make an empty `Look for` cell an error in `check_notes.py`, and point it at the index and the pages instead of the single file. Update its tests.

Phase 4 - the rules and the references

- Update the append rule in `AGENTS.md`, `docs/contributing/writing-docs.md` and `tickets/rules/10-dataphor.md`: the page for the artifact changed, plus a `Look for` cell.
- Repoint `docs/contributing/running-the-samples.md`'s specific citation at the page that holds that entry; check the generic references still read correctly.

Phase 5 - checks

- `python tools/docs-link-check/check_links.py docs` - 0 errors.
- `python tools/docs-size-check/check_size.py` - 0 over the limit, 0 excepted, and the file count should now include the index and every new page.
- `python tools/docs-migration-notes/check_notes.py`, `python -m unittest discover -s tools/docs-migration-notes`, `python -m unittest discover -s tools/docs-size-check`.
- `git status` and `git diff --stat`: the record's rows accounted for by the new pages, no file reformatted, no stray artifact left behind.
- In the handoff: the final page set with each page's word count, the row-count comparison that proves nothing was lost, which pages needed a second level, and the references deliberately left generic.
