description: A program can ask the server to compile a query once and then run it as often as it likes. If the database definition changed in between, the program kept getting answers worked out from the definition as it was, with no error and no sign anything was out of date. Such a query is now worked out again before it runs, and refused outright in the one case where the answer's shape would change under a caller that has already been told what to expect.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Server/ServerPlan.cs, src/engine/DAE/Server/ServerProcess.cs, src/engine/DAE/Server/ServerException.cs, src/engine/DAE/Server/ServerException.resx, tests/DAE.Server.Tests/HeldPlanStalenessTest.cs, docs/modernization-plan/known-defects.md, docs/migration-notes/d4-language.md, tools/docs-migration-notes/pages.tsv
difficulty: hard
----
## What landed

**A plan the caller is holding is compiled afresh before it is used again whenever the catalog has changed since that compilation; for a query plan the new compilation is accepted only if it describes the same result the caller was already given, and is otherwise refused with new error 106214.**

Recorded as K49 in `docs/modernization-plan/known-defects.md`, with one `done` row in `docs/migration-notes/d4-language.md`. No architecture-page text, as the ticket directed.

### The mechanism, site by site

- `ServerPlan.IsStale` (new public property) — the one place `Catalog.PlanCacheTimeStamp` is compared with the plan's own stamp. The comparison and why it is greater-than are explained there and nowhere else.
- `ServerProcess.CompileStatement` and `CompileExpression` now stamp the plan once the compilation is in hand. Until this change the only thing that set a plan's stamp was admission to the shared plan memo, so a plan the memo never admits carried 0 and would read as infinitely stale.
- `ServerProcess.RecompileExpressionPlan` — new, beside `RecompileStatementPlan` and built to the same shape (fresh `Plan` and `Program` on the plan's own `ID`, `IsCached` carried over, `ShouldPushLocals` set, `Compile(..., isExpression: true, SourceContext)`, `CheckCompiled()`, gate, swap, re-stamp, one `abandonedPlan` local disposed in `finally`).
- `ServerExpressionPlan.RecompileIfStale` — called from `Open` and `Evaluate` inside the transactional call, skipped when `ActiveCursor != null` (with the `NOTE:` the ticket asked for, saying that is the invariant and that `Open` could not have got there anyway).
- `ServerExpressionPlan.CheckRecompilationPublishesTheSameResult` — the equivalence gate; `CheckAndSwapCompilation` is the gate-then-swap pair `RecompileExpressionPlan` calls.
- `ServerPlan.SwapCompilation` became `virtual`; `ServerExpressionPlan` overrides it to drop the cached `_tableVar`. Still a pure field swap that cannot throw — the gate throws *before* the swap, from a separate method.
- `ServerStatementPlan.NeedsRecompilation` now has two arms: stale, or K46's "contains DDL and has been executed once". The null-statement guard moved to the top; K46's memo of the DDL walk is now `_containsDDL` with the same caching comment.
- Error 106214 `RecompiledPlanResultChanged` in `ServerException.cs` and `.resx`.

## Tests added, and what each verifies

New fixture `tests/DAE.Server.Tests/HeldPlanStalenessTest.cs`, holding two `[TestFixture]` classes and one small `internal static` helper that reads a plan's first row (the two fixtures have different base fixtures, so the helper is shared rather than written twice). Seven cases.

**Every case was seen to fail with the guard neutralized.** Two neutralizations were run, each with a full build:

| Case | What it verifies | With `IsStale => false` |
|---|---|---|
| `TestCreatedSortReachesAHeldPlansCursor` | the load-bearing arm — `create sort` on the column's scalar type reaches a held plan's next `Open`; the published order is unchanged, so the gate accepts; and the plan's `TableVar` is re-resolved out of the new compilation | first `ID` 1 where 3 is correct |
| `TestCreatedOverloadReachesAHeldPlansEvaluate` | a better operator overload created between two `Evaluate` calls on one held plan | `'Decimal'` where `'Integer'` is correct |
| `TestCreatedOverloadReachesAHeldStatementPlansFirstExecution` | the statement arm on the **first** execution — a held `insert` whose value calls an operator that gained a better overload after the prepare | wrote `N = 1` where 2 is correct |
| `TestDroppedTableRefusesAHeldPlansCursor` | the dropped-table arm reports the compiler's own error (105167) rather than an empty result | no error raised at all |
| `TestRecreatedViewWithAnExtraColumnRefusesAHeldPlan` | the refusal arm — error 106214, and the plan left reporting the shape the caller was given | no error raised at all |
| `TestCreatedSortReachesAHeldPlansCursorOnBothStacks` (on `ClientStackTestFixture`) | the remote route — the same question asked of a `LocalServer` over a `RemoteServer` and of the engine, asserted to agree *and* named as 3 | both stacks read 1 |
| `TestAnUnadmittedPlanIsNotRecompiledWithoutACatalogChange` | a plan the memo never admitted (session with the plan cache off) is **not** recompiled when nothing changed; asserts the plan's `Header` is null first, so the case cannot pass for the wrong reason | passes (this is the negative case — see below) |

The negative case has its own neutralization: with the two stamping lines removed from `ServerProcess`, **the engine does not start at all** — `CompilerException` 105236 while loading the system catalog, so every case in the fixture failed in `OneTimeSetUp`. That is a stronger consequence than the "every batch of every script compiled twice" the ticket predicted, and it is what the comment at both stamp sites and K49 now record.

The `_tableVar = null` line in the override has its own neutralization too: renamed to a decoy field and rebuilt, `TestCreatedSortReachesAHeldPlansCursor` failed on `plan.TableVar` still being the displaced compilation's instance.

## Tests run (implement stage: targeted only)

`dotnet build Dataphor.slnx` first, 0 errors. Then one command with `--filter`:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~HeldPlanStaleness|FullyQualifiedName~PreparedPlanRecompileTest|FullyQualifiedName~SchemaCacheInvalidationTest|FullyQualifiedName~DeviceClassAttributeRerunTest|FullyQualifiedName~RemoteProposalStalenessTest|FullyQualifiedName~RemoteEventHandlerCacheTest|FullyQualifiedName~CursorTest|FullyQualifiedName~ApplicationTransactionTest|Name=PlanCache"
```

41 passed, 0 failed, 0 skipped, 38 s. That is the ticket's named set plus `ApplicationTransactionTest`, added because widening the statement-plan trigger could have made an application transaction's own create and drop of its per-table copies recompile held plans; it does not. `Name=PlanCache` is the coverage script, which passes. The two documentation checkers pass: `python tools/docs-size-check/check_size.py` (43 files, 0 over) and `python tools/docs-migration-notes/check_notes.py` (254 entries, 0 errors). No pre-existing failures were met, so `tickets/.pre-existing-error.md` was not written.

Regression testing is review's ring. The diff touches `ServerPlan`, `ServerProcess` and one error code — not the build or test infrastructure, not the lexer, parser or compiler — so the part commands should not be needed.

## What a reviewer should look hardest at

**The order comparison is a judgement I made that the ticket did not settle.** The ticket says to compare "`Order`" and also says the `create sort` arm must *pass* the gate. Those two conflict if the comparison is `Schema.Order.Equals`: that walks `OrderColumn.Equivalent`, which compares each column's `Sort` by its compare-expression text, and the whole point of the `create sort` arm is that the text changes. So the gate compares `Schema.Order.Name` — the whole order definition, which is also exactly what `RemoteServerProcess.GetPlanDescriptor` sends a remote caller, and which carries column names, directions and any sort the order definition *itself* named while leaving out a default sort the compiler filled in from the column's type. Measured: with `Equals` the load-bearing arm would be refused with 106214 instead of corrected. The reasoning is in the `<remarks>` at the gate. If a reviewer disagrees, the arm to re-cut is that comparison, not the arm's expectation.

**Keys and references are outside the gate, and I did not test a key change under a held client plan.** The gate compares the result data type, and for a cursor plan the source node's capabilities, cursor type, isolation and order. A remote client's copy of the plan's catalog also carries the plan table variable's keys, orders and references, and is not re-sent after a recompilation. The ticket's position is that those are the row-proposal mechanism's subject and are already handled by `Catalog.CacheTimeStamp` (`LocalPlan.IsSchemaCurrent`) — but `IsSchemaCurrent` gates only the three proposals, not `LocalCursor`'s key seek. I found no reproduction and am not filing a suspicion as a defect; what I can say is what I checked: `RemoteServerExpressionPlan._cacheObjectName` is `Schema.Object.NameFromGuid(ID)` and the plan's `ID` is unchanged by a swap, so `RemoveCacheReference` and `CatalogCaches.RemovePlanDescriptor` still name the right entry, and nothing in the engine holds the displaced `Plan`'s `PlanCatalog` (the `finally` disposes it). The client-stack case exercises the whole remote path for the `create sort` arm and passes. A key change under a held *client* plan is the probe I did not write.

**Three smaller things.**

- `ServerPlan.IsStale` is a new public member on a public type, and I did **not** add an `extensions-engine.md` migration-note row for it. Judgement: it is purely additive and places no obligation on an existing extension, unlike the `extensions-catalog.md` precedent whose added members an extension has to start calling. The behaviour an extension holding an `IServerExpressionPlan` can notice is in the `d4-language.md` row. Second-guess this if you read the project rule more literally than I did.
- The migration-note row is **296 words, not the 250 or fewer the ticket asked for**, and the page is now 3,893 words of its 4,000 cap — 107 words of headroom. It was trimmed once (from 319). I did not split the page: that is a human decision already in flight as `blocked/debt-split-the-migration-notes`. The next append to `d4-language.md` will have to deal with it.
- The cost and no-cost figures carried into K49 — 1.42 ms per full prepare of a two-column query in Debug, and the counter not moving for `insert`, `update`, `delete`, `create session table` or a whole application-transaction cycle — are **the fix-stage ticket's own measurements of 2026-12-07**, not re-measured here. Same tree, same day, so they are current; but if a reviewer wants them stood behind independently, they have not been.

## What is not covered

- No case reads `Capabilities`, `CursorType` or `Isolation` across a recompilation, so three of the gate's four cursor comparisons are only exercised in the accepting direction (the `create sort` arm, where they agree). The refusal direction is covered by the data-type comparison alone, through the re-created view.
- No case holds a plan with parameters across a catalog change. The recompilation is given the parameters of the call that triggered it, which is what `RecompileStatementPlan` does and what K46's remarks explain, so this is inherited behaviour rather than new — but it is untested on the expression side.
- No case covers a recompilation inside an open transaction. The recompilation runs inside the transactional call, which is ordinary (every script and every library registration compiles inside a running program), and `ApplicationTransactionTest` passes; nothing stronger was measured.
- `D4Runner`, Dataphoria and the Windows client were not run by hand. The client-stack fixture is the stand-in for the remote route.
