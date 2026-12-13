description: The upgrade guide lists which documentation pages carry a particular kind of entry, and counts them. Nothing checks that list, so it fell out of date without anyone noticing; the tool that already reads every one of those pages should check it instead.
architecture: docs/modernization-plan.md#ws8-documentation
files: tools/docs-migration-notes/check_notes.py, tools/docs-migration-notes/README.md, docs/migrating-to-4.0.md, docs/migration-notes.md
tradeoffs: It is one paragraph of one document that no application depends on, the guide already tells its reader to run the grep rather than trust the numbers, and a maintainer may reasonably hold that a checker verifying prose against itself is more machinery than the problem deserves.
----
## What is wrong

Migration-note entries are rows in a table, and a row whose `Look for` cell has no literal string to search for takes the form `nothing literal - <how to tell instead>` instead. Those rows are the ones a reader cannot find with a text search, so [docs/migrating-to-4.0.md](../../docs/migrating-to-4.0.md) - the upgrade guide - devotes a section to them, and that section does two things nothing checks:

- it **lists the pages** that carry such a row, and
- it **quotes three counts**: how many of these rows there are in total, how many are whole cells of the form, and how many are the mixed cells that name a few search terms and then say `nothing literal` for the rest.

[docs/migration-notes.md](../../docs/migration-notes.md), the notes index, already states the maintenance rule in as many words: an entry of this form on a page the guide does not already name "needs that chapter's list of pages extended in the same commit", because the guide links pages rather than entries, so that list is the one place a new entry can leave it short. The guide repeats the warning about itself.

It was left short anyway. On 2026-12-13, sixteen pages carried such a row and the guide's list named fifteen: `docs/migration-notes/deployment-and-hosting/installing-and-the-service.md` was missing, and all three counts had drifted (the guide said twenty-six rows, twenty-two whole cells and four mixed; the measurement was thirty, twenty-five and five, and one of the five had moved to a page the guide's own breakdown did not name). None of that was anybody's deliberate decision - each later entry simply did not visit the guide. The review of `bug-a-device-text-position-outside-the-value-answers-wrongly` corrected the list and the counts by hand on 2026-12-13, so the page is right today and will drift again the same way.

## Why a checker rather than another correction

`python tools/docs-migration-notes/check_notes.py` already walks every migration-note page, parses every row, and prints the whole-cell count the guide quotes - so it is holding, at the moment it runs, every fact the guide states by hand. The rule that has been broken is one it could enforce instead of one a human has to remember: *every page with a row of this form appears in the guide's list of pages*. The two numbers that sit beside the list are the same kind of fact, and the checker is the only thing that measures them.

This is the general shape rather than this one paragraph: a count or a list recorded in prose, about something a tool in this repository already measures, drifts silently. The same thing happened to the device-coverage roll-up recorded in `AGENTS.md` and in the user's guide, which read one behind what the test prints for a day; that one the test's own output makes visible on every run, which this one has nothing equivalent to.

## What a fix should do

- `check_notes.py` fails when a page carrying a `nothing literal` row is not named in the guide's list of pages, naming the page and where to add it. Needs no new parsing of prose beyond finding the links in that one section.
- The counts the guide quotes come from the checker's output rather than from prose, or the checker holds the guide's numbers to what it measured - whichever reads better to whoever does the work. If the guide is to go on stating them in words, something has to compare them.
- `tools/docs-migration-notes/README.md` records the new rule beside the ones it already states, and `docs/migration-notes.md`'s *How to maintain it* can then point at the check rather than asking a human to remember.

The counts and the list are correct as of 2026-12-13, so a fix starts from a page that is right and is adding the guard, not repairing the page.
