description: A program can ask the server to compile a query once and then run it as often as it likes. If the database definition changes in between, the program keeps getting answers worked out from the definition as it was, with no error and no sign that anything is out of date. Such a query is now worked out again before it is run, and refused outright in the one case where the answer's shape would change under a caller that has already been told what to expect.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Server/ServerPlan.cs, src/engine/DAE/Server/ServerProcess.cs, src/engine/DAE/Server/ServerException.cs, src/engine/DAE/Server/ServerException.resx, src/engine/DAE/Server/PlanCache.cs, src/engine/DAE/Server/ServerSession.cs, tests/DAE.Server.Tests/HeldPlanStalenessTest.cs, docs/modernization-plan/known-defects.md, docs/migration-notes/d4-language.md
difficulty: hard
repro: verified
----
## The rule to land

**A plan the caller is holding is compiled afresh before it is used again whenever the catalog has changed since that compilation; for a query plan the new compilation is accepted only if it describes the same result as the one the caller was already given, and is otherwise refused with a new error.**

Two arms, one mechanism, one site. Both were reproduced on 2026-12-07 against an in-process server; the reproductions are below, each with the number it produced.

## Why this is wrong today

The engine will compile an expression once and hand the caller a plan (`IServerProcess.PrepareExpression`, published in `src/engine/DAE/CLI.cs`). The caller may then `Open` a cursor from that plan, close it, open another, or `Evaluate`, as often as it likes. A compilation captures a great deal of the catalog as it stood: a scalar type's ordering resolved into the plan's order and key columns, the answer a storage device gave about which parts of the plan it can run and the device's translation of them, which operator overload a call resolves to, which conversion path a value takes, and the description a remote client is handed about which row proposals it may answer out of its own copy of the schema. The known-defects register has all of those, as K42 and K45.

The engine already knows how to notice: `Catalog.PlanCacheTimeStamp` is a counter that every statement changing the catalog advances, and `PlanCache.Get` throws a stored plan away when the counter has moved past the plan's own stamp (`src/engine/DAE/Server/PlanCache.cs`). That check runs **only** where the shared memo of compiled plans hands one out. Nothing checks a plan the caller is already holding: neither `ServerExpressionPlan.Open` nor `ServerExpressionPlan.Evaluate` consults the stamp, and `ServerStatementPlan.Execute` consults it only for the different question K46 answers (does this plan's own statement change the catalog, so that running it twice would put back the object the first run built).

So every answer a held plan gives after the catalog has moved is worked out from the catalog as it was, with no error and nothing to tell the caller.

## The ways it shows, measured

All of these were run on 2026-12-07 on this machine, Debug, through `tests/DAE.Server.Tests` fixtures, with no database server involved.

**A stale answer, same shape.** Create a scalar type, a table over it and three rows; prepare `select T order by { N }`; open a cursor and read the first row's `ID`; close it; `create sort` on the type comparing the other way round; open a second cursor **from the same plan**. It read `ID` 1 again, where 3 is correct and is what a freshly prepared plan gives. Through the shipped client stack in front of the same engine (a `LocalServer` over a `RemoteServer`, which is what a program connecting over the network holds) the same sequence also read 1, so this is not an engine-only route. The plan's published order was `order { N asc, ID asc }` before and after, which matters: the main arm's result shape does not change, so it passes the equivalence gate described below and is simply put right.

The same staleness through `Evaluate`: `create operator F(const X : Decimal)` returning `'Decimal'`, prepare `F(5)`, evaluate (`'Decimal'`, correct), then create the better overload `F(const X : Integer)` returning `'Integer'`, and evaluate the held plan again. It gave `'Decimal'`; a freshly prepared expression gives `'Integer'`.

**The object the expression names is gone.** Prepare `select T`, open and read a row, then `delete T; drop table T;`, then open from the held plan again. It returned **no rows and no error**, and `plan.DataType` still reported `table{ID:System.Integer, N:System.String}`. A caller cannot tell an empty table from a dropped one.

**Recompiling would change the shape.** Create a table and a view over it, prepare `select V`, open it; then `drop view V; create view V T add { 7 Z };`. The held plan still reported and returned the two-column shape; a freshly prepared `select V` reports three columns. This is the arm that makes a blind recompilation unsafe, and the reason this ticket is separate from K46's statement-side work.

**The same staleness in a held statement plan, on its first execution.** `create operator F(const X : Decimal) : Integer` returning 1, and a table `T`; prepare `insert table { row { 1 ID, F(5) N } } into T`; **then** create the better overload `F(const X : Integer) : Integer` returning 2; then execute the held plan once. It wrote `N = 1`. A freshly compiled statement writes 2. K46's recompilation does not reach this: its trigger is "this plan's node tree contains a statement that changes the catalog, and it has been executed once already", and an `insert` is neither. This is arm two, and that it happens on the *first* execution is why the trigger here has to be the stamp and not an execution count.

## What the rule is, in detail

**Trigger.** `Catalog.PlanCacheTimeStamp > plan.PlanCacheTimeStamp`, read at the top of the call that is about to produce an answer. Not an execution count: the statement arm above fires on the first execution.

**Where.** Three entry points, all of them in `src/engine/DAE/Server/ServerPlan.cs`: `ServerExpressionPlan.Open`, `ServerExpressionPlan.Evaluate` and `ServerStatementPlan.Execute`. Nowhere else. The description-reading members (`DataType`, `TableVar`, `Capabilities`, `CursorType`, `Isolation`, `Order`, `RequestRow`) stay as they are: they are property reads outside any transactional call, they produce no answer, and after the first `Open` or `Evaluate` the plan has either been brought up to date or refused, so a caller that reads them and then uses the plan cannot be given a shape that silently stops matching. Say so in a comment at the site.

**The equivalence gate, for query plans only.** A caller that has read `DataType`, `TableVar`, `Capabilities` or `Order` has been told the shape of the result, and a remote caller has been sent a whole plan descriptor and a copy of the plan's catalog at prepare time; none of that can change underneath it. So the new compilation is built, checked for errors, and then compared with the one it would replace. Accept and swap only if every published part agrees:

- the result data type, by `Schema.IDataType.Equivalent` — for a table type that is "the same columns, same types, left to right", which is the right notion here because it is what a row buffer and the wire format are sized from (the comment at `Schema.Columns.Equivalent` says as much);
- for a cursor-producing plan, the source node's `CursorCapabilities`, `CursorType`, `CursorIsolation` and `Order`.

If any differ, dispose the new compilation, leave the plan exactly as it was, and raise a new `ServerException` saying the plan's result no longer matches what the caller was given and the expression must be prepared again. **106214 is the next free code**; add it to `src/engine/DAE/Server/ServerException.cs` and its `.resx`. A statement plan publishes no result, so it needs no gate — recompile and swap.

**When the compilation itself fails** — the dropped-table arm, and anything else the catalog no longer supports — the compiler's own error is what the caller gets, which is what preparing the expression again would give. Nothing is swapped in, so a plan whose recompilation failed is left as executable as it was; this mirrors `RecompileStatementPlan`.

**Never under an open cursor.** `ServerPlan.SetActiveCursor` already refuses a second cursor from one plan (`ServerException.Codes.PlanCursorActive`), and `ServerCursor` reads `_plan.SourceNode` and `_plan.CursorNode` live rather than copying them, so swapping a compilation while a cursor from that plan is open would move the tree under it. Skip the recompilation entirely when `ActiveCursor != null`, with a `NOTE:` at the site saying that is the invariant being protected and that `Open` could not have got there anyway.

**Stamp every plan when it is compiled.** This is load-bearing and easy to miss. Today the only thing that ever sets `ServerPlan.PlanCacheTimeStamp` is `PlanCache.Add`, and `ServerSession.AddCachedPlan` calls it only when the session has the plan cache on, the server's cache size is above zero, and the session holds no non-generated session objects — so a plan that never reaches the memo keeps a stamp of **0**, which the trigger above would read as "infinitely stale" and recompile on every single use. Every batch plan is in that class: `ServerBatch.PrepareExpression` goes straight to `ServerProcess.CompileExpression` and never offers the plan to the cache, so without this every expression batch of every script would be compiled twice. Set the stamp in `CompileExpression` and `CompileStatement` once the compilation has succeeded. Leave `PlanCache.Add`'s own assignment where it is: it deliberately re-stamps at admission, and the `NOTE:` above it says why.

**Re-stamp after a successful swap**, `PlanCacheTimeStamp = Catalog.PlanCacheTimeStamp`, exactly as `RecompileStatementPlan` does, so one catalog change costs one recompilation and not one per use.

**What to clear on a swap.** `ServerExpressionPlan` caches `_tableVar`; it must be dropped so the getter resolves the new plan's catalog entry. `SwapCompilation` already returns the displaced `Plan` for the caller to dispose and must stay a pure field swap — the completed statement-side review made it one on purpose, and its remarks say why.

**What the recompilation compiles.** The parsed statement the plan keeps (`ServerPlan.SourceStatement`), with the plan's own `SourceContext` and its own `ID`, and the parameters this call was given — all four decisions already made and explained at `ServerProcess.RecompileStatementPlan`; its remarks also carry the two tripwires that apply here unchanged (compiling writes into the statement it compiles, and the recompilation binds the execution's context rather than the prepare's). `CompileExpression` is the shape to copy, with `isExpression: true`. Keeping the ID matters: the plan's catalog entry is named from it (`Schema.Object.NameFromGuid`), and a remote client's cache reference and the debugger's program locator are built from it.

## Why recompiling, rather than refusing the stale plan

The ticket this came from asked whether the only safe answer is to refuse a stale held plan rather than silently recompile it. Reading the shipped data-access client settles it: refusing wholesale would break ordinary master/detail browsing. `DAEDataSet.DAECursor.Close` closes the cursor and **keeps the plan**, and `Open` then calls `_plan.Open(_params)` (`src/client/DAE.Client/DAEDataSet.cs`); a detail dataset re-opens exactly that way every time the master row moves, through `TableDataSet.MasterRowChanged` and `MasterDataChanged` calling `CursorSetChanged(null, false)`, which runs `CloseCursor(); OpenCursor();`. So every move of a master row in an open form re-opens a held plan, and `Catalog.PlanCacheTimeStamp` is server-wide: one `create operator` on any session anywhere would then make every open form's detail dataset start raising errors until each was re-prepared. (Read from the code, not run.) Refusing is also the option the owner already weighed and rejected on the statement side, on 2026-11-23, in favour of rebuilding — K46 records that.

The equivalence gate is what keeps the honest half of the refusal argument. A caller that has been told the result's shape is refused precisely when the shape has moved, which is the only case where carrying on silently would corrupt it, and that case needs a drop and re-create of something the expression names rather than any ordinary alteration.

**Doing nothing was priced too, and is not enough.** The shipped client stack's second mechanism, `Catalog.CacheTimeStamp` compared against the value a plan was prepared at, covers only the three row proposals (`LocalPlan.IsSchemaCurrent`, from K43/K45). It does not touch opening a cursor: `LocalExpressionPlan.Open` passes straight through `RemoteServerExpressionPlan.Open` to the engine's `ServerExpressionPlan.Open`, which is why the client-stack reproduction above reads the stale order. That mechanism does, usefully, mean this fix need not re-send the client's copy of the plan's catalog after a recompilation: a catalog change moves `CacheTimeStamp` as well, so a client whose copy is behind already refuses to answer a proposal locally.

**The cost.** One recompilation per plan per catalog change. A full `PrepareExpression` of `select T where ID >= n order by { N }` over a two-column table measured 1.42 ms on this machine in Debug (200 iterations, fresh text each time, so every one a real compilation); the recompilation is that work without the parse. It is paid only after real catalog DDL: `Catalog.PlanCacheTimeStamp` did **not** move for `insert`, `update` or `delete`, for `create session table`, or across a whole application-transaction cycle (begin, join, update, leave, prepare, commit) — measured, the counter sat at the same value throughout each. A form's own edit cycle therefore pays nothing.

## What a reviewer should look hardest at

The remote path. A plan prepared by a remote client was described to it once, by `RemoteServerExpressionPlan.GetCatalog`, which emits the plan's catalog under the name `Schema.Object.NameFromGuid(ID)` and records it in the server's per-session catalog cache. After a recompilation the server holds a freshly built plan catalog under the same name and the client is not re-sent it. The equivalence gate guarantees the row shape still matches; the parts of the client's copy it does not cover (keys, orders, references, the `DAE.Is*Remotable` tags) are the proposal mechanism's subject and are already handled as described above. Check `RemoveCacheReference` and `CatalogCaches` behave across a swap, and that nothing holds the displaced `Plan`'s `PlanCatalog`.

## TODO

### Phase 1 — the mechanism

- Set `PlanCacheTimeStamp` on a plan when its compilation succeeds, in `ServerProcess.CompileExpression` and `ServerProcess.CompileStatement`, leaving `PlanCache.Add`'s own assignment alone. Comment at both sites saying which plans would otherwise carry a stamp of 0 and what that would cost (batch plans; a session with the plan cache off).
- Add `ServerPlan.IsStale` (or similarly named), the one place the counters are compared, with the comparison explained there and nowhere else.
- Add `ServerProcess.RecompileExpressionPlan(ServerExpressionPlan, DataParams)` beside `RecompileStatementPlan`, built to the same shape: fresh `Plan` and `Program` on the plan's own `ID`, `IsCached` carried over, `ShouldPushLocals` set, `Compile(..., isExpression: true, serverPlan.SourceContext)`, `plan.CheckCompiled()`, then the equivalence gate, then `SwapCompilation`, then the re-stamp — with one `abandonedPlan` local disposed in `finally`, as the statement version has.
- Add error code 106214 to `ServerException.cs` and `ServerException.resx`, worded so a caller is told the plan's result no longer matches what it was given and the expression has to be prepared again.
- Have `ServerExpressionPlan` drop its cached `_tableVar` when a swap happens.
- Call the recompilation from `ServerExpressionPlan.Open` and `ServerExpressionPlan.Evaluate`, inside the transactional call, skipped when `ActiveCursor != null`.
- Widen `ServerStatementPlan.Execute`'s guard so a stale plan with a kept `SourceStatement` recompiles whether or not it has been executed before, keeping K46's existing condition intact and keeping the "no statement means no recompilation" guard that `ServerSession.DropSessionObjects` depends on.

### Phase 2 — the reproductions

New fixture `tests/DAE.Server.Tests/HeldPlanStalenessTest.cs` on `InProcessTestFixture`, holding the arms this ticket measured. `PreparedPlanRecompileTest` keeps the DDL-contains rule and is not the place for these. Each case must have been seen to fail with the new guard neutralized — say so in the handoff, per case.

- `create sort` with a held plan, through `Open`: the register's measured case, with one held plan in place of the two prepares in `SchemaCacheInvalidationTest.CreateSortInvalidatesCachedPlans`. This is the load-bearing case.
- The operator overload through `Evaluate`.
- The held `insert` statement plan whose better overload arrives before its first execution.
- The dropped table: assert the error the recompilation raises, not an empty result.
- The view dropped and re-created with an extra column: assert error 106214, and that the plan is left untouched (its `DataType` still reports the shape the caller was given).
- One case through the shipped client stack, on `ClientStackTestFixture`, asking the `create sort` question of both stacks and asserting they agree — the case that proves the remote route is covered.
- One case pinning that a plan the memo never admitted is not recompiled on every use: prepare on a session with `UsePlanCache` off, open twice with no DDL in between, and assert the compilation was not replaced. Without this nothing would catch a regression of the stamping change, and the cost of that regression is every batch of every script compiled twice.

### Phase 3 — the record

- `K49` in `docs/modernization-plan/known-defects.md` (K48 is the highest in use), carrying the measurements above with their date, the decision against refusing with the master/detail evidence, and the cost numbers.
- One `done` row in `docs/migration-notes/d4-language.md`, where the statement-side entry from K46 already sits. **Keep it short and measure the page afterwards**: it was 3,597 of its 4,000-word cap on 2026-12-07, so aim at 250 words or fewer and run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`. If it will not fit, say so in the handoff rather than splitting the page — that split is a human decision already in flight (`blocked/debt-split-the-migration-notes`).
- No architecture-page text. `docs/architecture/sessions-processes-plans.md` owns sessions, processes and plans and was 1,491 of its 1,500-word cap on 2026-12-07, so the rule goes in K49 and in the comment at the site, as K46's did. Nothing on that page becomes false.

### Tests to run (implement stage rule: targeted only)

Build first (`dotnet build Dataphor.slnx`), then the new fixture together with the existing fixtures over the files this changes — `PreparedPlanRecompileTest`, `SchemaCacheInvalidationTest`, `DeviceClassAttributeRerunTest`, `RemoteProposalStalenessTest`, `RemoteEventHandlerCacheTest`, `CursorTest` — and the `PlanCache` coverage script. Name the filters used in the handoff. Leave the wider regression ring to the review stage.
