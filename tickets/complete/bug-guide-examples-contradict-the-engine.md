description: Code examples in the published developers' guide named properties and classes the engine does not have, and one example passed the wrong number of arguments; every one of them has been corrected against the running engine, and the review found five more places where a page still disagreed with it.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/developers-guide/d4-programming-topics.md, docs/developers-guide/d4-catalog.md, docs/developers-guide/d4-comparison-with-sql.md, docs/developers-guide/realsql.md, docs/reference/system-library/types/System.Error.md, docs/reference/system-library/types/System.Graphic.md, docs/reference/tags.md, docs/users-guide/tutorial-movie-rental.md, src/engine/DAE/Language.RealSQL/RealSQLCompiler.cs, tests/DAE.Server.Tests/ReferenceSignatureGoldenTest.cs
----
## What landed

Documentation only, plus one comment in the engine and three corrected comments in a test. No behaviour changed anywhere, in either stage.

`ticket(implement): bug-guide-examples-contradict-the-engine` corrected the published pages against a running engine:

- **`docs/developers-guide/d4-programming-topics.md`** — the `DateTime` and `TimeSpan` component property names lost their `Part` suffix and became singular as the engine spells them (`Year Month Day Hour Minute Second`, `Day Hour Minute Second Millisecond`), while the overload listings' parameter names became the plural `ADays`/`AHours`/`AYears` forms the catalog declares; "seven properties" became six; the unresolvable `DateTime(2002, 9, 23, 7, 35, 15, 0)` became a six-argument call; the component-update example now sets `.Hour` and reads `.Day`; the two accessor classes became `System.ScalarReadAccessorNode`/`System.ScalarWriteAccessorNode`; line 29 regained the closing quote that made the whole `System.String` block unparseable; the `TimeSpan` representation count became eight with the `AsString` bullet the page had left out; and two instances of "ommitted".
- **`docs/developers-guide/d4-catalog.md`** — the read- and write-accessor examples say `LTimeSpan.Day`, and the read example uses `:=` where it meant assignment.
- **`docs/reference/system-library/types/System.Error.md`** — conveyor corrected to `System.ErrorConveyor`, and the `AsDisplayString` representation the page omitted added with its `DAE.AsDisplayString` static tag. **`System.Graphic.md`** — conveyor corrected to `System.BinaryConveyor`.
- **`docs/developers-guide/realsql.md`** — the variable-arguments sentence, the `<actual parameter> ::= [var] <expression>` production the parser really accepts, and "separataed"/"langauge".
- **`docs/developers-guide/d4-comparison-with-sql.md`** — the two sibling `#### By Clause` headings became *Group By Clause* and *Order By Clause*, and `## Mapping an SQL Query` absorbed the stray `Into D4Mapping an SQL Query Into D4` line below it. (The implement handoff did not mention this file at all; see the findings below.)
- **`src/engine/DAE/Language.RealSQL/RealSQLCompiler.cs`** — a `NOTE:` tripwire above the final `else` of `CompileExpression`, no code change.
- **`tests/DAE.Server.Tests/ReferenceSignatureGoldenTest.cs`** — two prose comments, rewritten because the `System.Error.md` correction made them false.

This review stage then fixed five things (all documentation or comments) and left everything else alone. They are itemized under *What was found*.

## Review findings

### What was checked

- **The implement diff read first, before the handoff summary.** Every hunk against the engine source it claims to follow: the component property names against `src/engine/DAE/Schema/DataTypes.d4`:207-306 and the `A…` parameter names against `src/engine/DAE/Schema/SystemCatalog.d4`:8-13. Both naming rules are right, and they really do differ: the components are singular (`Day`) and the operands are plural (`ADays`), which is what the handoff warned was most likely to have been got wrong.
- **The four `create type` blocks on `d4-programming-topics.md` diffed against the engine, not just read.** The implement stage compared only the `System.String` block line by line; this pass normalized (tabs expanded, whitespace runs collapsed, blank and comment lines dropped) the page's `TimeSpan`, `DateTime`, `Date` and `Time` blocks and diffed them against `DataTypes.d4`:207-397. That is what turned up the first finding below.
- **The `System.Error.md` addition against the catalog**: representation name, property name and type, `System.ErrorAsDisplayStringSelectorNode`, `System.ErrorConveyor` and the `DAE.AsDisplayString` tag all match `DataTypes.d4`:505-534, and the page's style (property list plus `selector class`, no read/write accessor classes) matches the block it sits beside and `System.Graphic.md`.
- **The RealSQL claim, end to end through the engine** rather than through a parse-and-translate harness. This is the second finding below.
- **The `d4-comparison-with-sql.md` headings** against the productions their own paragraphs name, and a grep over `docs/` for links to the old `#by-clause` and `#mapping-an-sql-query` anchors: none.
- **A sweep for anything the ticket's file list missed**: every remaining `…Part` occurrence under `docs/` (all are the `Degree` worked example's own property names on `implementing-data-types.md` and `operator-mapping.md`, which that type is free to choose, or the word "Part" in prose); and a scan of every heading in `docs/` whose text is repeated in the lines below it, looking for more of the conversion artifact that produced `Into D4Mapping an SQL Query Into D4`. One real hit, the fourth finding.
- **`tests/DAE.Server.Tests/ReferenceSignatureGoldenTest.cs` as code**, including whether its recorded verdict for `System.Error.md` should have changed.
- **Documentation obligations**: no migration note is owed by either stage - nothing on a compatibility surface moved, and the names corrected *to* were always the engine's; no `docs/architecture/` page makes a claim this contradicts (the only mentions of RealSQL outside its own chapter are an assembly inventory row and the coverage report).

### What was found, and fixed in this pass

- **`d4-programming-topics.md`'s `Date` and `Time` blocks still disagreed with the engine, in a way neither the class-name nor the parse check would ever see.** The `Date` block published `Frontend.Width = "10"` and `Frontend.DateTimeBox.MaxWidth = "10"` where `DataTypes.d4` has had `11` for both since the 2008 open-source import (`361ebd83`, and the same at `418a5d45`), so this is a page error of the same age as the rest of the ticket and not something the port changed. Both blocks also dropped the `dynamic` qualifier from their `Frontend.*` tags - two on `Date`, three on `Time` - which is a real distinction, not formatting. Corrected; the four blocks are now identical to the engine's text after normalization.
- **`realsql.md`'s rewritten sentence named the wrong mechanism, and the sentence it replaced was closer to right.** The implement stage, following the ticket, said the restriction on variable arguments "is enforced when RealSQL is translated into D4" because the parser accepts `var` and the translator then rejects a `ParameterExpression`. Measured through a real engine, that is only what happens if an author writes the `var` marker - which nothing would lead them to do, since the grammar's acceptance of it was undocumented until this ticket added the production. The form an author would actually write fails for the reason the page *originally* gave: D4 requires the argument given to a `var` operand to be a variable (`InstructionNode.DetermineDataType`, `src/engine/DAE/Runtime.Instructions/InstructionNode.cs`:169-170), nothing a RealSQL expression can build is one, and the invocation is rejected with `Constant data object cannot be passed by reference to parameter "AValue"`. The `var` marker is not what enforces anything in D4 either: it is stripped at that same site, and a var-operand operator invoked from D4 **without** the marker works - measured. The sentence now carries both mechanisms and restores the original reason. The engine `NOTE:` is still accurate and is left as written.
- **The new `AsString` bullet overreached by one clause.** It said the representation is named by the `DAE.AsString` tag "so it is also what the presentation layer uses to display a `TimeSpan`". Display goes through a different native accessor, `AsDisplayString`, and lands on the same representation only because `System.TimeSpan` has no `DAE.AsDisplayString` tag and `ScalarType.FindNativeRepresentation` then falls back to the single string-valued representation - not because of the `DAE.AsString` tag. The bullet now claims only what the tag does: it names the representation read when a client asks a value for its string form (`ScalarValue.AsString`, `src/engine/DAE/Runtime.Data/ScalarValue.cs`:541-556).
- **One more instance of the conversion artifact the ticket's item 6 fixed**, found by the heading sweep: `docs/reference/tags.md`, under `### DetailKeyNames`, carried the line `TagsDetailKeyNamesDetailKeyNames` as its first paragraph. Same cause, same shape, one line; deleted. Also `docs/users-guide/tutorial-movie-rental.md` wrote `.DataPart()` in the prose explaining a default whose code two screens above correctly writes `.DatePart()`; corrected to the operator the catalog has. Both are outside the ticket's file list and are fixed here under the project's "bugs met along the way" rule rather than filed.
- **A stale count in the test under review**: `ReferenceSignatureGoldenTest`'s own remarks sent the reader to `ReferenceDifferenceFamily` "for the five families" where that enum has had seven members for some time. One word.

### What was found and deliberately left alone

- **The `ReferenceSignatureGoldenTest` verdict question the handoff flagged as the one worth reverting.** It is not worth reverting. The `PreThreeOne` doc comment already anticipates this exact entry in as many words - "Where the port did change something as well, a second family on the entry names it (`ConveyorClassChangedByThePort` is the one case), and the verdict stays PreThreeOne because the page is still not being updated to the generated text" - and that is still true: the page keeps its inline `create type` shape rather than the generated copy-script form, which is what the verdict is about and what `CopyScriptShape` records. The fixture's third assertion, that no entry can sit in the table without matching something, still holds because the block still differs. The precedent for correcting a page that published something no catalog has had is `System.RequiredObjects`, which was corrected and kept its entry, so correcting `System.ObjectConveyor` is in keeping rather than against the grain.
- **The implement handoff's three self-reported corrections to the ticket** - that `System.Graphic.md` already carried `AsDisplayString`, that `System.TimeSpan` has eight representations rather than the seven the page claimed, and that the test comments needed rewriting - all check out as stated. The new `AsString` bullet is a fair addition: the page's own quoted `create type TimeSpan` block two screens above already showed the representation the prose omitted, so the page contradicted itself.
- **The `System.String` block's three remaining presentation differences** (qualified type name, brace and conveyor on one line, static tags not shown) and the fact that the overload listings are fenced ```d4 while being signature notation. Both are the implement stage's documented choices, both are consistent with how the page treats its other blocks, and the fence question belongs to `debt-doc-d4-examples-are-unchecked` along with the other 53 blocks.
- **`ReferenceSignatureGoldenTest.cs`'s size** (about 1,500 lines, two passes in one fixture). The site already carries an accepted-tradeoff `NOTE:` saying why it was left whole and naming the condition that would split it - a third pass. That condition has not tripped.

### Nothing filed, and why

No ticket was filed. Every finding was a wrong or overreaching sentence with a local fix, so all five were fixed in this pass; none named a class of defect that a type, a property test or a boundary invariant could retire, and the one check that *would* retire the class - comparing a page's copied engine text against its source - already has an owner. Rather than file beside it, the measurement and the twenty-line shape of that check were appended as an arm to `tickets/backlog/debt-doc-d4-examples-are-unchecked`, whose two prototyped checks both miss a drifting tag *value* because every name in the block is spelled correctly and the block parses. That ticket's measured counts were also marked as the state that motivated it rather than a current count, since this work changes two of its numbers.

### Tripwires

- Carried forward from implement, unchanged: `src/engine/DAE/Language.RealSQL/RealSQLCompiler.cs`, above the final `else` of `CompileExpression` - a `var` actual parameter reaches that arm and the user is told `Unknown expression class "ParameterExpression"`, an internal AST class name. Fine while RealSQL has no real users; worth a message that names `var` if it gets any. Parked as a `NOTE:` at the site; no ticket.
- Nothing new parked. The drift concern that would otherwise have been a tripwire has a code-free home in the backlog ticket above, which is where a future reader of that subject will actually look.

## How it was measured

Everything above was measured, not read off the source alone. The method is the project's standard probe: build, then a throwaway instance over a **copy** of the layout's library folder, because a running server writes into its library directory.

```
cp -r artifacts/layout/debug/Libraries <scratch>/libs
DATAPHOR_INSTANCE_DIRECTORY=<scratch>/inst artifacts/layout/debug/bin/dataphor.exe d4 run <script> \
  --in-process --instance probe --library-directory <scratch>/libs --instance-directory <scratch>/inst
```

The implement stage's own measurement table - every corrected property name, every selector arity, the two equivalences the examples claim, and the nine class names - is in `ticket(implement): bug-guide-examples-contradict-the-engine` and was not re-run here. What this pass added:

| Probe | Result |
|---|---|
| `create operator Bump(var AValue : Integer) …` then `Bump(var LV)` in D4 | succeeds; `LV` becomes 2 |
| the same operator invoked **without** the marker, `Bump(LV)` | also succeeds; `LV` becomes 2 - so the marker is not what D4 resolves on |
| `SetLanguage("RealSQL")` then `Execute('select ID, BumpV(ID) as B from RST')` | `Constant data object cannot be passed by reference to parameter "AValue"` - the error the page now names |
| the same with the marker, `BumpV(var ID)` | `Unknown expression class "ParameterExpression"` - confirming the implement stage's finding end to end through the engine, which its scratch harness could not do |
| the page's four `create type` blocks against `DataTypes.d4`:207-397, normalized | identical after the fixes above; two tag values and five `dynamic` qualifiers before them |
| the page's `System.String` block against `DataTypes.d4`:94-122, normalized | identical apart from the three documented presentation choices |

The engine's own `src/engine/DAE/Language.RealSQL/BNF.txt`:168-173 is where the `<actual parameter>` production the page gained comes from, which is a better source than the parser and says the same thing.

## Tests

**No new test, in either stage, deliberately.** The honest reproduction for a page that contradicts the engine is a gate over the D4 blocks in `docs/`, which is a tool and a design decision rather than a fixture; it is filed as `debt-doc-d4-examples-are-unchecked` and this review added the one check shape that would have caught its own findings. A fixture pinning these particular sentences would test the documentation's wording, not the engine's behaviour. The engine behaviour this pass measured is not new or uncovered either: the by-reference check already has `AssignmentValueOwnershipOperandTest` and the `TableCallsWithStackReferences.d4` coverage script behind it.

**Review run, one ring wider than implement's, run once.** `dotnet build Dataphor.slnx` (0 errors, 203 pre-existing warnings), then:

```
dotnet test tests/DAE.Server.Tests/DAE.Server.Tests.csproj --no-build \
  --filter "FullyQualifiedName~ReferenceSignatureGoldenTest|FullyQualifiedName~ParserRoundTripCorpusTest"
```

705 passed, 0 failed, 19 skipped, 11 s. That is implement's targeted fixture plus the neighbour that shares the `tests/goldens/reference` corpus with it. `ReferenceSignatureGoldenTest` is the only test in the tree that reads any file either stage changed (grepped: the other fixtures naming a `docs/` path only cite one in a comment), and its `System.Error.md` and `System.Graphic.md` entries are still matched, so neither drained. The suite parts were not run and the run was not widened further: the engine diff is a comment, no coverage-script area is touched, and nothing here goes near the lexer, parser, compiler or the build and test infrastructure.

Also green: `python tools/docs-link-check/check_links.py docs` (557 files, 4,199 links, 0 errors), `python tools/docs-size-check/check_size.py` (49 files, 0 over the limit), `python tools/docs-migration-notes/check_notes.py` (293 entries, 0 errors).

**No migration note.** Nothing on a compatibility surface moved in either stage: both corrected documentation to match an engine that never changed, and the names corrected *to* were always the engine's names, so no application, deployment script or C# extension can notice. The `System.Error` conveyor change the port itself made is already recorded under `docs/migration-notes/`; this work only stops a page from contradicting it.

## Out of scope, unchanged

- `docs/developers-guide/implementing-data-types.md` and `operator-mapping.md` keep their `DegreesPart`/`MinutesPart`/`SecondsPart`: those are the `Degree` worked example's own property names. Confirmed by sweeping every remaining `…Part` occurrence under `docs/`.
- The `Vendor Dialects` survey on `d4-comparison-with-sql.md`, the unshipped-device prose (`bug-reference-prose-names-unshipped-devices`), RealSQL's reserved-but-unimplemented `is null`, and RealSQL's two-level expression grammar - all as the ticket left them, for the reasons it gave.
- The other D4 blocks under `docs/` that do not parse, and the mislabeled fences among them: `debt-doc-d4-examples-are-unchecked` carries the list.
