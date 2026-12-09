description: Code examples in the published developers' guide named properties and classes the engine does not have, and one example passed the wrong number of arguments; every one of them has been corrected against the running engine.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/developers-guide/d4-programming-topics.md, docs/developers-guide/d4-catalog.md, docs/developers-guide/d4-comparison-with-sql.md, docs/developers-guide/realsql.md, docs/reference/system-library/types/System.Error.md, docs/reference/system-library/types/System.Graphic.md, src/engine/DAE/Language.RealSQL/RealSQLCompiler.cs, tests/DAE.Server.Tests/ReferenceSignatureGoldenTest.cs
----
## What landed

Documentation only, plus one comment in the engine and two corrected comments in a test. No behaviour changed anywhere.

**`docs/developers-guide/d4-programming-topics.md`** — the bulk of it.

- The `DateTime` and `TimeSpan` component property names lost their `Part` suffix and became singular, as the engine spells them: `Year Month Day Hour Minute Second` and `Day Hour Minute Second Millisecond`. This is *not* a mechanical strip of the word `Part`: `DaysPart` becomes `Day`, not `Days`, because `Days` is a whole representation of its own holding the total.
- The overload listings' *parameter* names, by contrast, are plural and are a plain strip: the engine declares `TimeSpan(const ADays, const AHours, const AMinutes, const ASeconds)` and `DateTime(const AYears, const AMonths, const ADays, const AHours, const AMinutes)` in `src/engine/DAE/Schema/SystemCatalog.d4`:8-13, so `ADaysPart` became `ADays`. The two naming rules differ, which is the thing most likely to have been got wrong — please check both lists against the engine source rather than against each other.
- "This representation has seven properties" became "six", and the broken selector example `DateTime(2002, 9, 23, 7, 35, 15, 0)` became `DateTime(2002, 9, 23, 7, 35, 15)`, which resolves and produces the value the surrounding sentence claims.
- The component-update example now sets `.Hour` and reads `.Day` instead of `.Hours` and `.Days`, so it says what its paragraph says it says. The equivalence the comment asserts was measured, not assumed.
- The `System.String` block's two accessor classes became `System.ScalarReadAccessorNode` / `System.ScalarWriteAccessorNode`, and line 29 regained the closing quote it had lost, so the block parses.
- Two instances of "ommitted".

**`docs/developers-guide/d4-catalog.md`** — the read- and write-accessor examples now say `LTimeSpan.Day`, in the code and in the comment above each, and the read example uses `:=` where it meant assignment.

**`docs/reference/system-library/types/System.Error.md`** — conveyor corrected to `System.ErrorConveyor`, and the `AsDisplayString` representation the page omitted was added, with the `DAE.AsDisplayString` static tag that goes with it.

**`docs/reference/system-library/types/System.Graphic.md`** — conveyor corrected to `System.BinaryConveyor`. Nothing else; see the first correction below.

**`docs/developers-guide/realsql.md`** — the variable-arguments sentence now says what actually enforces the restriction, the `<operator invocation>` production gained the `<actual parameter> ::= [var] <expression>` the parser really accepts, and "separataed"/"langauge" are fixed.

**`src/engine/DAE/Language.RealSQL/RealSQLCompiler.cs`** — a `NOTE:` tripwire above the final `else` of `CompileExpression`, saying that a `var` actual parameter lands there and reports an internal AST class name. No code change.

**`tests/DAE.Server.Tests/ReferenceSignatureGoldenTest.cs`** — two comments only; see the third correction below.

## Three corrections to the ticket, for the reviewer to weigh

**The ticket was wrong about `System.Graphic.md`.** It said "both published type definitions also omit the `AsDisplayString` representation". `System.Graphic.md` already had it (its lines 12-15), so only `System.Error.md` was missing one. I added it there and left Graphic's alone.

I decided the `AsDisplayString` addition belongs to this ticket rather than to a page-completeness ticket, because it is on the same line I was already correcting (line 15 carried both the wrong conveyor and the truncated static tags) and because its siblings — `System.Graphic.md`, `System.Binary.md`, `System.Money.md` — all show theirs. A corrected-looking block that is still incomplete is worse than an obviously old one.

**One item beyond the ticket's list.** `d4-programming-topics.md` said "`System.TimeSpan` has seven possible representations" and listed seven, leaving out `AsString`. The engine has eight (`Ticks Milliseconds Seconds Minutes Hours Days TimeSpan AsString` — `DataTypes.d4`:207-272, and the catalog agrees). The page's own quoted `create type TimeSpan` block two screens above *does* show `AsString`, so the prose contradicted the block on the same page. This is the same kind of defect as the ticket's "seven properties", so I corrected the count and added the bullet. Push back if you think the new bullet's wording overreaches — it is the only sentence on these pages I wrote rather than corrected.

**A test records this ticket's `System.Error` finding, and the ticket did not mention it.** `tests/DAE.Server.Tests/ReferenceSignatureGoldenTest.cs` compares every published reference page's declaration block against the running catalog and carries a table of recorded disagreements. Two things there bear on this work:

- Its `ConveyorClassChangedByThePort` family remark said, in prose, "The published page names neither (it says System.ObjectConveyor)". My edit made that sentence false, so I rewrote it and the matching comment above the `System.Error.md` entry. **Assertions, verdicts and families are untouched** — only the two prose comments changed.
- The entry's verdict is `PreThreeOne`, whose own doc comment says "The page is left as the published record". I read that as a decision not to *regenerate* the pages from the catalog (the generated form is a copy script — a bare `create type` plus one `alter type` per representation, see `tests/goldens/reference/system-library/types/System.Error.d4`), not as a bar on correcting a class name no catalog has ever had. The test's own `Stale` verdict is defined as "the page publishes something no catalog has had", and `System.ObjectConveyor` is exactly that; the family remark says so itself. The verdict stays `PreThreeOne` because the copy-script difference, which is what the verdict is about, is unchanged.

  **If you disagree, this is the one change in the ticket worth reverting** — it is two pages and two comments, isolated from everything else. The rest of the work does not depend on it.

## Everything was measured, and how to re-measure it

Build, then a throwaway probe over a **copy** of the layout's library folder (a running server writes into its library directory):

```
cp -r artifacts/layout/debug/Libraries <scratch>/libs
DATAPHOR_INSTANCE_DIRECTORY=<scratch>/inst artifacts/layout/debug/bin/dataphor.exe d4 eval \
  --in-process --instance probe --library-directory <scratch>/libs --instance-directory <scratch>/inst \
  "<expression>"
```

Use `d4 run <file>` for the `begin … end` examples. Note that running the page's `create type System.String` block against the probe *succeeds* — it creates a type in the probe's current library rather than colliding with the system one — so throw the probe away afterwards if you do that, as I did.

| What the corrected page now shows | Measured result |
|---|---|
| `DateTime(2002, 9, 23, 7, 35, 15).AsString` | `9/23/2002 7:35:15 AM` |
| `DateTime(2002, 9, 23, 7, 35).AsString` / `DateTime(2002, 9, 23).AsString` | both succeed — the two overloads the page lists |
| `DateTime(2002, 9, 23, 7, 35, 15, 0)` and `DateTime(2002, 9, 23, 7)` | still fail to resolve; these arities do not exist, which is why the example changed |
| `TimeSpan(10, 2, 55, 30, 12).AsString` down to `TimeSpan(10).AsString` | all five succeed — the selector and the four overloads |
| `DateTime(…).Year/.Month/.Day/.Hour/.Minute/.Second` | `2002 9 23 7 35 15` |
| `TimeSpan(…).Day/.Hour/.Minute/.Second/.Millisecond/.AsString` | `10 2 55 30 12` and `1wks 3days 2hrs 55min 30sec 12mil` |
| `.YearsPart` / `.DaysPart` | `Invalid qualifier "…"` — the names the pages used to carry |
| `Days(10.5) = TimeSpan(10, 12)` | `True` — the equivalence the `Days` bullet claims |
| `TimeSpan(10, 5)` with `.Hour := 6`, against `TimeSpan(10, 6)` | `True` — the equivalence the corrected component example claims |
| `LTimeSpan.Day` read, then `LTimeSpan.Day := 100` | `d4-catalog.md`'s two accessor examples, wrapped in a `begin … end` with declarations so they run |
| the nine `System.*` class names the corrected blocks name | all nine resolve against `System.RegisteredClasses` |
| `System.ObjectConveyor`, `System.ScalarReadAccessor`, `System.ScalarWriteAccessor` | not registered — nothing in `docs/` names them now |

The RealSQL `var` claim needs no engine, only the two assemblies. A scratch console referencing `Alphora.Dataphor.DAE.dll` and doing what `src/engine/DAE/Compiling/Compiler.cs`:587 does — `new RealSQL.Parser().ParseStatement(…)` then `new RealSQL.Compiler().Compile(…)` — gave, over five statements: `select ID, Bump(ID) as B from RST` parses and translates; the same with `var` on a column, a qualified column, a literal, or inside a `where` **parses** and then fails translation with `LanguageException: Unknown expression class "ParameterExpression"` in every case. So the page's conclusion was right and its reason was not, which is what the one rewritten sentence now says.

I also diffed the published `System.String` block line by line against `DataTypes.d4`:94-122. It now matches exactly, apart from three presentation choices I left alone: the type name is written qualified (`System.String`), the closing brace and conveyor are on one line, and the `static tags` are not shown. The page's `TimeSpan`/`DateTime`/`Date`/`Time` blocks *do* show their static tags, so that is an inconsistency between blocks on one page rather than a false claim.

## Tests

**No new test, deliberately**, as the ticket argued and I agree. The honest reproduction is a gate over every D4 block in `docs/`, which is a tool and a design decision, not a fixture — it is filed as `debt-doc-d4-examples-are-unchecked`. A fixture pinning these particular sentences would test the documentation's wording, not the engine's behaviour, and would need rewriting the next time a page is reworded.

**Targeted run.** `dotnet build Dataphor.slnx` (0 errors), then:

```
dotnet test tests/DAE.Server.Tests/DAE.Server.Tests.csproj --no-build --filter "FullyQualifiedName~ReferenceSignatureGoldenTest"
```

4 passed. That is the only existing test that reads any file this ticket changed — it compares `docs/reference/system-library/types/*.md` against the live catalog, so it covers both reference-page edits and the comment change in its own source. The `System.Error.md` and `System.Graphic.md` entries are still matched (the pages still differ from the generated copy-script form), so neither entry drained.

Nothing covers the developers-guide pages — that absence is the subject of `debt-doc-d4-examples-are-unchecked`. The engine change is a comment, so there is no fixture for it; the filter I would have used is `FullyQualifiedName~RealSQL`, and it matches nothing in `tests/` (the only occurrence of the string there is a remark in `ParserRoundTripCorpusTest`). I did not run the suite parts and did not widen the run — per the project's stage rule, that is review's call.

Also green: `python tools/docs-link-check/check_links.py docs` (557 files, 4199 links, 0 errors), `python tools/docs-size-check/check_size.py` (0 over the limit), `python tools/docs-migration-notes/check_notes.py` (293 entries, 0 errors).

**No migration note.** Nothing on a compatibility surface moved: these edits correct documentation to match an engine that never changed, and the names corrected *to* were always the engine's names, so no application, deployment script or C# extension can notice. The `System.Error` conveyor change the port made is already recorded under `docs/migration-notes/`; this ticket only stops a page from contradicting it.

## What review should look at

- **The two naming rules in `d4-programming-topics.md`** — singular component properties against plural `A…` parameter names. Hold both lists against `DataTypes.d4`:207-306 and `SystemCatalog.d4`:8-13 directly.
- **The `ReferenceSignatureGoldenTest.cs` question above.** It is the only judgment call with a prior recorded decision behind it.
- **The new `AsString` bullet** on the TimeSpan representation list, and the `AsDisplayString` representation added to `System.Error.md` — both are additions, not corrections.
- One ring wider, the neighbouring tests a regression would show in: the rest of `ReferenceSignatureGoldenTest`'s fixture (all four tests already run) and `ParserRoundTripCorpusTest`, which shares the `tests/goldens/reference` corpus. No coverage script area is touched — the engine diff is a comment.

## Tripwires

- `src/engine/DAE/Language.RealSQL/RealSQLCompiler.cs`, above the final `else` of `CompileExpression`: a `var` actual parameter reaches that arm and the user is told `Unknown expression class "ParameterExpression"`, an internal AST class name. Fine while RealSQL has no real users; if it gets any, the arm is worth a message that names `var`. Parked as a `NOTE:` at the site, per the ticket's instruction; no ticket filed.

## Out of scope, unchanged

- `docs/developers-guide/implementing-data-types.md` and `operator-mapping.md` keep their `MinutesPart`/`SecondsPart` — those are the `Degree` worked example's own property names, which that type is free to choose. I swept `docs/` to confirm every remaining `…Part` occurrence is one of those.
- The overload-signature listings are fenced ```d4 but are signature notation, not D4 that parses. That belongs to `debt-doc-d4-examples-are-unchecked` along with the other 53 blocks; I corrected only the names inside them.
- The `Vendor Dialects` survey, the unshipped-device prose (`bug-reference-prose-names-unshipped-devices`), RealSQL's `is null` keywords, and the two-level expression grammar — all as the ticket left them.
