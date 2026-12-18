description: The tool that keeps documentation pages from growing too long only complains once a page is already too long, so whoever next adds a line to a page that is exactly at the limit discovers it as a failure in the middle of unrelated work.
architecture: docs/modernization-plan.md#ws8-documentation
files: tools/docs-size-check/check_size.py, tools/docs-size-check/README.md, .github/workflows/docs.yml
difficulty: easy
tradeoffs: Nothing is broken and nothing is wrong today - the gate catches every oversized page, which is what it is for - so a maintainer may reasonably say that a page filling up is the author's business to notice, and that one more number in a passing tool's output is noise for everyone else.
----

## What happens today

`tools/docs-size-check/check_size.py` gates two sets of pages - everything under `docs/architecture/` at 1,500 words of prose, everything under `docs/migration-notes/` at 4,000 - and `.github/workflows/docs.yml` runs it on every push. It reports a page only when the page is **over** its limit. A page sitting at exactly the limit passes, silently, with the same output as a page at a quarter of it:

```
52 files checked, 0 over the limit, 0 excepted
```

So the signal that a page has no room left arrives as a *failure*, and it arrives for the next person to add a line - who is in the middle of some other change, owes that page one entry as part of it, and now has to split the page first or take the failure. The project's rule is firm that the answer is to split rather than raise the cap, so the work is real; the problem is only that it lands by ambush, on whoever is unlucky, rather than being visible while there is still room to plan it.

## That this is the normal case, not a near-miss

Measured 2026-12-10 with `python tools/docs-size-check/check_size.py --limit <n>`, three of the 52 gated pages are at or within one entry of their cap:

| page | words | limit | headroom |
|---|---|---|---|
| `docs/architecture/operand-ownership.md` | 1,500 | 1,500 | none |
| `docs/migration-notes/devices-and-connections.md` | 4,000 | 4,000 | none |
| `docs/migration-notes/d4-language.md` | 3,961 | 4,000 | 39 words |

Both of the full pages reached zero the same way: a ticket drafted an entry, found it did not fit, and trimmed it down to the last word. `debt-split-the-operand-ownership-architecture-page` is that discovery for the architecture page, filed 2026-12-07 after `bug-a-loop-over-a-read-only-parameter-orphans-a-computed-argument` took it from 1,491 to 1,500. `bug-mssql-device-time-renders-as-wrong-text` is the same discovery for the migration-notes page three days later: it had 130 words of headroom, the entry as drafted did not fit, and the entry that shipped is the drafted one with its example text and format-string names cut. Neither ticket's subject had anything to do with documentation length, and in both cases the trimming cost more than a warning read weeks earlier would have.

Each discovery has also had to be recorded by hand so the next reader meets it - a note in `tools/docs-migration-notes/README.md` for the migration-notes page, a whole ticket for the architecture one - which is the tool's job being done in prose.

## What is wanted

Someone adding to a documentation page should be able to learn that the page is nearly full **before** they are the one it fails on, from the tool that already knows. Concretely: a routine run of the checker, and the documentation workflow's log, should say which gated pages are close to their limit, as well as which are over it.

Two decisions belong to whoever takes this and are deliberately not made here:

- **What counts as close.** A fraction of the limit, a fixed number of words, or the size of a typical entry on that page (which differs a lot between the two sets - the entries on one migration-notes page measure anywhere from 25 to 668 words, where an architecture bullet is far smaller).
- **Whether it is ever more than a report.** The checker today either fails or is silent; a third state that prints but still exits zero is the obvious shape, but a maintainer may prefer the number always printed for every page, or printed only in the workflow.

Whatever shape it takes, the existing behaviour must not change: a page over its limit still fails, the limits still live in the one place `check_size.py` names, and the near-limit report must not become a reason to raise a cap instead of splitting a page.

## It happened again, on a page that was not on the list

`security-transport-client` met it on 2026-12-18. The entry that ticket owed `docs/migration-notes/extensions-client-and-protocol/client-and-provider.md` replaced a 133-word row with a 331-word one, and was trimmed twice to fit; the page came out of it at **3,988 of its 4,000 words**, so the next ticket that owes that page an entry has to cut a child first. Nothing warned anybody, and the page was not one of the three the table above names - the three pages that were close in December have since been split or have grown slack (measured 2026-12-18: `operand-ownership.md` 830, `devices-and-connections.md` 3,775, `d4-language.md` 3,821), while a page nobody was watching filled up instead. That is the shape of the problem: which page is nearly full changes with every ticket, so a hand-kept list of the full ones is always the previous answer, and only a run of the tool knows today's.

## Related

- `debt-split-the-operand-ownership-architecture-page` is the architecture page's own split, filed from the first instance of this. It is the work this would have scheduled rather than ambushed; it is not blocked by this and does not block it.
- `debt-split-the-devices-and-connections-migration-notes-page` is the same for the migration-notes page.
- The hand-written note this would replace is in `tools/docs-migration-notes/README.md`, under *The word limit is not here*.
