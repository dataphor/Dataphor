description: One architecture page had reached its word limit exactly, so it was split into a parent page and a child page before the next person who needs a sentence on it has to pay for the split. All the comments and links that cited the old page now point at whichever half answers them.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/architecture/operand-ownership.md, docs/architecture/operand-ownership/lending-a-value.md, docs/migration-notes/extensions-engine/value-ownership.md, tools/docs-migration-notes/pages.tsv, tools/docs-size-check/README.md, src/engine/DAE/Runtime/Stack.cs, src/engine/DAE/Runtime.Instructions/PlanNode.cs, src/engine/DAE/Runtime.Instructions/InstructionNode.cs, src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs, src/engine/DAE/Runtime.Instructions/RowComparisonNodes.cs, src/engine/DAE/Runtime.Instructions/RowNodes.cs, src/engine/DAE/Runtime.Instructions/SystemNodes.cs, tests/DAE.Server.Tests/OperandOwnershipShapeTest.cs
difficulty: easy
----
## What landed

`docs/architecture/operand-ownership.md` was at exactly 1,500 words against the 1,500-word cap `tools/docs-size-check` applies to every page under `docs/architecture/`. It is now a parent page beside a folder of the same name, the shape every other split in this tree has:

| page | words (`check_size.py --limit 0`) |
|---|---|
| `docs/architecture/operand-ownership.md` | 830 |
| `docs/architecture/operand-ownership/lending-a-value.md` | 834 |

The parent keeps the title, the intro paragraph and the whole modifier section - who owns an operand's value for each of `in`, `var` and `const`, and the uncalled-operand path - plus the invariant paragraph, which was moved back onto the parent as that section's last paragraph so the `var` bullet's reference to "the invariant at the foot of this page" stays true. A pointer paragraph to the child sits just before it, in the form `devices.md` already uses. *Where to look* keeps two of its three rows; the lending row moved to the child.

The child, titled `# How a node says it is lending`, carries the section body verbatim (no word of it was rewritten), preceded by the framing paragraph the other child pages in this set carry and followed by a three-row *Where to look* of its own. No prose was restated on either side.

## What to check, and how

**The one real failure mode is a citation pointed at the wrong half, and no checker can see it.** `check_links.py` reads `docs/` only, and a path inside a `//` or `///` comment is not a link anywhere; both paths exist, so both checkers pass either way. The verification is the grep, read hit by hit:

```
grep -rn "operand-ownership" docs src tests tools --include=*.md --include=*.cs
```

I read all **26** hits. Eleven are now the child (`PlanNode.cs:602`, `ImperativeNodes.cs:1012`, `RowComparisonNodes.cs:110/187/446`, `RowNodes.cs:326`, `SystemNodes.cs:931`, `OperandOwnershipShapeTest.cs:27/97/120`, and the migration-notes link in `extensions-engine/value-ownership.md:19`). Two citations named both halves in one sentence and were split into two clauses rather than substituted - `Stack.cs:46-48` and `InstructionNode.cs:221-224`, both exactly as the implement ticket specified. Four stay on the parent untouched and deliberately: `docs/architecture.md:44` and `docs/architecture/value-lifetime.md:7`/`:16`, which cite the subject's front door and a `const` operand's slot, plus `CompiledScalarNode.cs:271` (general) and `ImperativeNodes.cs:1321` (the `CallNode` copy, which cites the invariant - and the invariant is on the parent). The rest are the two pages' own text, the `pages.tsv` row and the checker's `NOTE:`. `tests/DAE.Server.Tests/AssignmentValueOwnershipOperandTest.cs:89` matches the grep but is the phrase "operand-ownership case", not a path.

**The fixture's assertion messages are instructions to a future developer**, and nothing asserts on their text, so a green run proves nothing about them. `OperandOwnershipShapeTest.cs:97` ("add the node to ReviewedNodes in this fixture and to that page") and `:120` ("remove it from ReviewedNodes and from …") both now name the child, which is where the checked list of nodes lives after the split. Read them.

**`docs/README.md`, `docs/architecture.md` and `docs/architecture/value-lifetime.md` were deliberately not edited.** No child page in this set is listed in the root index, and the root index's one-line summary describes the modifier half the parent keeps. The `docs/README.md` gap is the separate `debt-the-docs-index-omits-nine-architecture-pages` in `backlog/`.

**Re-wrapped comment blocks.** The child's path is 22 characters longer than the parent's, so five comment blocks were reflowed to stay inside the surrounding ~118-120 column width: `ImperativeNodes.cs` 1011-1020, `RowComparisonNodes.cs` 107-119 and 187-191, `RowNodes.cs` 325-335, `SystemNodes.cs` 930-937. The reflow is word-for-word identical to what was there - worth a skim of `git diff` to confirm no word was dropped at a wrap boundary, since that is the kind of slip a reflow makes.

## Verification run

- `dotnet build Dataphor.slnx` - 0 errors, 203 warnings (unchanged pre-existing WFDEV/CS0618 set).
- `dotnet test tests/DAE.Server.Tests --filter "FullyQualifiedName~OperandOwnershipShapeTest"` - 1 passed, 0 failed.
- `python tools/docs-size-check/check_size.py` - 65 files checked, 0 over the limit, 0 excepted.
- `python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt` - 4,311 links checked, 0 errors.
- `python tools/docs-migration-notes/check_notes.py` - 352 entries on 35 pages, 0 errors.
- `grep -rn "operand-ownership.md#" docs src tests tools` - no hits, so promoting the section heading to a page title broke no anchor.
- No new test. This moves prose and re-points comments; it changes no behaviour, and the only runtime-visible strings are the fixture's own assertion messages, covered by running that fixture.

## One thing the ticket did not foresee

Editing the one documentation link inside the row-equality entry of `docs/migration-notes/extensions-engine/value-ownership.md` changed that entry's text, and `check_notes.py` keys each entry by a hash of its `Change` cell - so the first run reported two errors, an `unkeyed` entry and a `changed` key. The fix is the re-key the tool's own README prescribes for exactly this case: `tools/docs-migration-notes/pages.tsv:135` now carries the new key `da685477a7a9` in place of `e23d6de520ff`, same page and same `first_words`. Worth a look, because it is the kind of ledger edit that is easy to get wrong silently.

## The checker's NOTE:

The architecture half of the `NOTE:` in `tools/docs-size-check/README.md` was rewritten with figures re-measured at this commit, not copied: the six pages now with no room for a sentence are `third-party-code.md` (1,498), `third-party-code/resource-guard.md` (1,496), `value-lifetime.md` (1,495), `sessions-processes-plans.md` (1,491), `devices.md` (1,488) and `catalog-and-store.md` (1,487). Two of those - the `third-party-code` pair - the previous note did not mention at all, and `devices.md` has grown back to within a dozen words of the cap since its own split, which the note now says as the reason to re-measure rather than read a figure. The migration-notes half is dated 2026-12-11 and was left alone; this ticket changed no migration-notes page's length meaningfully.
