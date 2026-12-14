description: The index that lists the project's documentation promises one page per subsystem, then leaves ten of the architecture pages out, so a reader browsing from the index never finds them.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/README.md, installer/image/installed-docs.txt, installer/image/InstallImage.csproj
difficulty: easy
----

## What is wrong

`docs/README.md` is the documentation suite's index. Its *Project documents* section opens the architecture entry (line 125) with

> [Architecture](architecture.md): how the parts of Dataphor fit together … **One page per subsystem, under `architecture/`:**

and then lists eighteen of the twenty-eight pages under `docs/architecture/`. Ten are missing. Re-measured 2026-12-14, unchanged from the plan ticket's count:

```
grep -o 'architecture/[a-z0-9./-]*\.md' docs/README.md | sort -u > listed.txt
find docs/architecture -name '*.md' | sed 's|^docs/||' | sort > actual.txt
comm -13 listed.txt actual.txt     # the ten below; comm -23 is empty, so no listed page is gone
```

| missing page |
|---|
| `architecture/value-lifetime.md` |
| `architecture/operand-ownership.md` |
| `architecture/operand-ownership/lending-a-value.md` |
| `architecture/command-line-tools.md` |
| `architecture/command-line-tools/connecting.md` |
| `architecture/command-line-tools/command-groups.md` |
| `architecture/command-line-tools/command-groups/d4-group.md` |
| `architecture/command-line-tools/command-groups/server-group.md` |
| `architecture/command-line-tools/command-groups/catalog-group.md` |
| `architecture/command-line-tools/command-groups/library-group.md` |

Three are top-level subsystem pages the list's own promise covers - value lifetime, operand ownership and the command-line tools - and seven are children of those: the lending page under operand ownership, and six under the command-line tools. All ten are reachable, from `docs/architecture.md` and from each page's own parent, so nothing is unfindable; the suite index is what is out of step. `docs/contributing/writing-docs.md` (line 27) states the convention these ten missed: "`docs/README.md` indexes everything; add a new page to it, and to its folder's own `README.md` where there is one."

Keeping the list mechanically true is the follow-on ticket `debt-nothing-checks-that-an-index-lists-its-whole-page-set`, which cannot land until this one has: the check it adds fails at HEAD today.

## Where each entry goes

The existing list is in `docs/architecture.md`'s own order, and the three insertion points follow from that order rather than being a choice:

- **after** `sessions-processes-plans.md` (which `docs/architecture.md` covers at its line 40) - `value-lifetime.md` then `operand-ownership.md`, which that document covers next, at line 44; `lending-a-value.md` nests under operand ownership.
- **after** `hosting-protocol-discovery.md` (line 68) and **before** `on-disk.md` - `command-line-tools.md`, which that document covers at line 72, with `connecting.md` and `command-groups.md` nested under it and the four group pages nested under `command-groups.md` in the order its own table gives them: `d4`, `server`, `catalog`, `library`.

Indentation is two spaces per level, as the list already uses (`  - ` for a child, `    - ` for a grandchild). The four group pages are the first entries in this index at a third level, `      - `; that is the shape of the folder and the list is already a tree, so nest them rather than flattening them against their siblings.

## Proposed entries

Written in the voice the list already uses - the page's own title as the link text, then a lower-case summary of what it answers. Drawn from each page's opening sentence and, for the four group pages, from the table in `command-groups.md`; edit them if a better line comes while reading the page, but do not leave an entry without a summary.

```
  - [Value lifetime](architecture/value-lifetime.md): which values the garbage collector will not reclaim, who owns each one while it sits in a stack slot, a row or a list, and what releases it.
  - [Operand ownership](architecture/operand-ownership.md): who owns the value handed to a call's operand, which turns on the operand's modifier and on the node that produced the argument.
    - [How a node says it is lending](architecture/operand-ownership/lending-a-value.md): how a plan node is asked to hand over the value it already holds rather than a copy, and which nodes can answer yes.
  - [Command-line tools](architecture/command-line-tools.md): the programs a deployment runs from a prompt - the five 3.1 executables, kept with their names and switches, and `dataphor`, the one new commands are added to - and the exit codes a script reads.
    - [How a dataphor command reaches a server](architecture/command-line-tools/connecting.md): the two shapes a command gets a session in, and where the configuration of the engine it starts itself comes from.
    - [The command groups of the dataphor tool](architecture/command-line-tools/command-groups.md): what each group of commands is for, one page per group.
      - [`dataphor d4`](architecture/command-line-tools/command-groups/d4-group.md): run a D4 script, evaluate one expression, or type D4 at an interactive prompt, in either output format.
      - [`dataphor server`](architecture/command-line-tools/command-groups/server-group.md): host an instance in a console session, and register, remove, start and stop the Windows service for one.
      - [`dataphor catalog`](architecture/command-line-tools/command-groups/catalog-group.md): rebuild a catalog from an application's own scripts, write parts of one out as D4, and check that every object it holds still loads.
      - [`dataphor library`](architecture/command-line-tools/command-groups/library-group.md): list what an instance has and what is on disk, register a library, check a library folder before a server is given it, and run a library's own D4 documents.
```

## The two stale figures this edit moves

`installer/image/installed-docs.txt` carries a `NOTE:` saying that listing the repository's own `docs/README.md` in the installed set would produce **53** errors, "measured 2026-12-09 by listing it", and that the figure grows with the project's own documents. `installer/image/InstallImage.csproj` (line 109) carries the same claim with the older figure, **44**. Both are stale now, and this edit moves the figure again by exactly ten: each new link points at an architecture page, and `architecture/` is not in the installed set.

Measured 2026-12-14, before this edit: **68**, every one of them on `docs/README.md`. Expect **78** after it. The measurement, which writes nothing into the tree:

```
cp installer/image/installed-docs.txt "$TEMP/with-readme.txt"
echo "README.md" >> "$TEMP/with-readme.txt"
python tools/docs-link-check/check_links.py docs --installed-set "$TEMP/with-readme.txt"
```

Correct both places to the measured figure with today's date, and keep each sentence's reasoning as it is - the reasoning is sound, only the number was out. Leave `docs/README.md` out of `installed-docs.txt`, which is the whole point of the note.

## Edge cases & interactions

- **The index's order must stay `docs/architecture.md`'s order.** A reader moving between the two indexes loses their place otherwise. Verified by inspection against the insertion points above; the diff is three insertions and nothing moves.
- **Nothing is added to `docs/architecture.md`.** It links parent pages only, by its own convention, and already names all three top-level pages. Verified by inspection - the diff must not touch that file.
- **`docs/README.md` is not size-gated.** `tools/docs-size-check/check_size.py` gates `docs/architecture.md`, `docs/architecture/**` and the migration-notes set; the suite index is in no checked set, so ten more lines cannot push a page over a limit. Verified by inspection of `CHECKED` in that file.
- **Every new link must resolve with exact letter case.** Three of the ten paths are two folders deep and four are three deep, which is where a hand-typed path goes wrong. Verified by the link check below, which compares each component against the real directory listing.
- **The shipped index is a different file.** `installer/image/docs-README.md` is what an installed product gets as `docs/README.md`; it is five links into the installed set and must not grow an architecture entry, because the installer ships none of those pages. Verified by inspection - the diff must not touch it.
- **Source hygiene.** `docs/README.md` and `installed-docs.txt` are both CRLF with no byte-order mark; keep them that way. The entries above are one paragraph per line, not hard-wrapped.
- **No new test, and no migration note.** This is a documentation index, so there is no behaviour to characterize and nothing an application, a deployment script or an extension could notice; the mechanical gate is the follow-on ticket's work. The project's testing rule is satisfied by the checks below.

## TODO

- Insert the ten entries into the architecture list in `docs/README.md` at the three positions above, reading each page's opening paragraph as you go and tightening its summary if the proposed line misses the point of the page.
- Re-measure the installed-set figure with the three commands above and correct it in `installer/image/installed-docs.txt` and `installer/image/InstallImage.csproj`, dating both.
- Verify the set is now complete: the `comm -13` one-liner at the top prints nothing, and `comm -23` still prints nothing.
- Run `python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt` - 0 errors, and the link count rises from 4,313 to 4,323.
- Run `python tools/docs-size-check/check_size.py` and `python tools/docs-migration-notes/check_notes.py` once, since both read `docs/README.md`: neither should change.
- Hand off naming the measured figure and the two files it was written into, so the reviewer does not have to re-measure it.
