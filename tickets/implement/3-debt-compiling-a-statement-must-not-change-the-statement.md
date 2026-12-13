description: Running a statement should not change the statement, so that running the same one again does the same thing. Seven cases where it did have been found and fixed one at a time, two of them cases that made the second run fail outright; this adds a check that watches for the rest while the test suite runs, so the next one is caught instead of waiting for whoever happens to read that part of the code.
prereq: bug-the-compiler-writes-into-the-statement-at-two-more-sites, bug-create-type-like-copies-a-stale-picture-of-the-type-it-copies
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Server/ServerPlan.cs, src/engine/DAE/Server/ServerProcess.cs, src/engine/DAE/Compiling/Compiler.cs, tests/DAE.Server.Tests/CoverageScripts.cs, tests/DAE.Server.Tests/ParserRoundTripCorpusTest.cs
difficulty: hard
----
## The rule with nothing holding it

A statement a caller hands the server stays the caller's. The compiler builds schema objects and plan nodes from it; some plan nodes keep it and read it again when they execute. Callers run the same statement more than once - a statement plan a client prepares and executes again, a plan the engine cached, a library script replayed on a catalog rebuild - and the engine now recompiles a held statement plan before every execution after the first. So every edit made to the statement is a difference between one run and the next.

Nothing checks this. Seven passes have each found one case by reading the code around the previous one, measured it, and fixed that one case: a class definition stored by reference (`bug-remembered-statement-applies-a-changed-setting`), the tags of a catalog object (`bug-altered-tags-rewrite-the-create-statement`), a view's own tags (`bug-view-tags-lose-to-tags-inherited-from-the-source`), the generated representations of a `create type ... like` (found in the review of `bug-a-held-query-plan-keeps-answering-from-a-stale-catalog`, the first case to make the second run fail outright), the tags on a table's keys, its sort orders and a reference an `adorn` clause creates (`bug-altered-key-and-order-tags-rewrite-the-create-statement`, the second such case), and the two this ticket waits on. Being found by whoever happens to look is the signature of a class with no guard.

## What to build

A check, off by default, that the test suite turns on: before a statement plan is compiled, take a snapshot of what the statement says; after it is compiled, and again after each execution, take another and compare. A difference is recorded with the statement's source location and the two texts. The test assembly fails the run if anything was recorded.

**At the plan, not inside the compiler.** This is the seam the rule is actually about - "running the same statement again does the same thing" - and it is also the only one that sees the whole class. One of the two instances this ticket waits on edits the statement while the statement **executes**, not while it compiles: `AlterDeviceNode` holds the parsed `alter device` statement and builds its operator maps from `InternalExecute`. A check inside `Compiler.CompileStatement` would not see that, and would pay its cost on every nested statement of every operator body besides. The plan seam costs two snapshots per statement plan.

It also happens to cover everything the suite runs. Every statement of every script reaches `ServerProcess.CompileStatement` as its own `ServerStatementPlan`: `ServerBatch.PrepareStatement` goes straight there, `IServerProcess.ExecuteScript` runs a `ServerScript`'s batches, and the D4 `ExecuteScript` operator - which is how most coverage scripts are run - prepares a script of its own (`SystemExecuteNode.ExecuteScript`). So the corpus the check watches is the whole coverage suite, with every statement in its real catalog context - which is what the corpus idea in the original ticket could not get, since a `create` statement read out of a `.d4` file and compiled against a bare server fails before it reaches any of these sites.

### The snapshot

A snapshot is the statement printed to D4 text, with two things normalised away. Taking it:

1. print the statement with `D4TextEmitter`,
2. parse that text back - which is the only deep copy of a D4 syntax tree there is,
3. scrub the copy (below),
4. print the copy and keep that text.

Both sides go through the identical pipeline, so wherever printing and re-reading is not perfectly faithful the two sides are unfaithful in the same way and the check does not fire on it. `ParserRoundTripCorpusTest` is what keeps that round trip honest over the whole `.d4` corpus, and `D4EmitterRoundTripTest` over the snippets it cannot reach; both already exist.

### The two things the scrub removes

**An object identifier the compiler is given on purpose.** `Plan.GetObjectID` removes a `DAE.ObjectID` tag from the statement's metadata and returns its value, which is how a catalog rebuild gives an object the identifier it had (`src/engine/DAE/Schema/ObjectIDGenerator.cs:77`). That removal is intended, and it is why a re-executed create statement allocates a fresh identifier - already a documented behaviour. Remove the tag from the copy, wherever it appears.

**A resolved `by` clause filled into a table indexer.** `Compiler.CompileIndexerExpression` (`src/engine/DAE/Compiling/Compiler.cs:13060`) resolves which key a `T[x]` indexes by and writes the resolved column names into the expression as a `by` clause. The plan node keeps that same expression object and re-emits it (`ExtractRowNode.EmitStatement`, `src/engine/DAE/Runtime.Instructions/ExtractionNodes.cs:118`), so a view or operator defined with `T[x]` is stored with `T[x by { ID }]`. That is long-standing and affects what the catalog emits, so it is not in scope to change, and it is reached by ordinary D4 in the tree - `ZipCode[ARow.ZipCode]` in `samples/Sample.Shipping/Documents/Schema.ContactTables.d4:405` and `Organization[Contact_ID]` in `Sample.Demo/Documents/Views.d4:40` are both inside statements the corpus compiles. Clear the clause from the copy, and leave a `NOTE:` at the compiler site saying the write is deliberate and is exempt here, so that a later reader does not "fix" it.

Both are small reflective passes over the copied tree; `ParserRoundTripCorpusTest.TreesEqual` is the shape to follow - a walk over properties, with no visitor to write. Each exemption needs a unit case proving it is narrow: a `DAE.ObjectID` tag removed does not fire, a *different* tag removed does; a `by` clause filled in where there was none does not fire, a `by` clause **changed** from one the author wrote does.

### Shape

A new `public static class StatementChangeCheck` in `src/engine/DAE/Server/`, beside `ServerPlan.cs`:

- `public static bool Enabled` - false in every configuration; nothing in the product turns it on.
- `public static IReadOnlyList<string> Failures` and a way to clear them. Thread-safe: the coverage harness runs scripts on worker threads and several servers live in one test process.
- `internal static string Snapshot(Statement statement)` - null when disabled.
- `internal static void Verify(Statement statement, string snapshot, string stage)` - records a failure naming the stage ("compiling" or "executing"), the statement's locator, line and position, and both texts.

Three call sites, all in the engine's own server:

- `ServerProcess.CompileStatement` - snapshot before `Compile(...)`, verify after, and keep the snapshot on the plan (a new internal field on `ServerStatementPlan`).
- `ServerStatementPlan.Execute` - verify after `_program.Execute(paramsValue)`. This is what catches an edit made during execution, and it also catches one made by the recompilation that `Execute` may run first, so `RecompileStatementPlan` needs no call of its own.

**Record, do not throw.** A coverage script may wrap a `create` in `try ... except`, and an exception raised from inside the execution would be swallowed there and the failure lost. Recording cannot be swallowed, and it keeps a diagnostic out of the engine's error table - no new error code, which is a compatibility surface here.

In the test assembly: a `[SetUpFixture]` **outside any namespace**, so it brackets the whole assembly however the run is filtered, turning the check on in its `[OneTimeSetUp]` and asserting in its `[OneTimeTearDown]` that nothing was recorded, printing each failure. Each of the six part commands is its own process with its own list, so a part that runs no affected statement simply records nothing.

## What the measurement run has to settle

Two things, both of which the implementer must measure rather than assume, and both of which have a stated default:

**What else trips.** Turn the check on and run all six part commands from the root `AGENTS.md`. For each distinct failure: if it is a defect, file it (`bug-` if reachable now, `debt-` if dormant, into `tickets/backlog/`) and add a narrowly keyed temporary exemption naming the ticket that owns it, in the shape `ParserRoundTripCorpusTest.AllowList` uses - an entry per cause, with the reason beside it, and a case that fails if a listed entry stops tripping, so the list cannot rot. If it is deliberate, like the two above, add it as a scrub with its justification. Do **not** leave the check off and do not widen a scrub to make a run green. Say in the handoff how many distinct causes there were and what each became.

**What it costs.** Measure the `Ca` fixture part and the second coverage part with the check on and off, best of two runs each, per the variance warning in the root `AGENTS.md`. Default: leave it on for the whole assembly. If either part grows by more than about a tenth, narrow it - the first lever is to skip statements compiled in a loading context (`plan.InLoadingContext()`), which is the catalog store deserialising objects whose text it wrote itself and which no caller holds a plan for; the second is to snapshot only statements that create or alter something. Record which lever you pulled and the numbers behind it.

This part of the run is the expensive one and it is why the ticket is marked hard. If the six parts plus the triage will not fit one run, finish the check and its unit cases, land them with `Enabled` left false and the `[SetUpFixture]` not yet turning it on, and file the measurement-and-triage as its own ticket in `tickets/implement/` with this one as its prereq - that is the intended split, not a failure.

## Edge cases and interactions

- **A statement the emitter cannot print.** If printing or re-reading the snapshot throws, record nothing and move on: an emitter gap must not fail the suite. But count those skips and report the count in the handoff - a check that is silently skipping everything is worse than no check. By a counter, read in the teardown.
- **An expression plan.** Not covered: `PrepareExpression` compiles an expression, which builds no catalog object, and the one known expression-level write is the indexer clause that is exempt anyway. Say so in the class's remarks.
- **A server in another process.** The CLI and host fixtures start servers out of process, which never see the switch. Say so too; the in-process coverage suite is the corpus.
- **A statement plan prepared and never executed.** The post-compile verify still runs, so a compile-time edit is caught without an execution.
- **A statement executed many times.** Each execution verifies against the one snapshot taken at prepare time, so a drift that appears on the fifth execution is still a difference from what the caller wrote. Intended.
- **Two threads, several servers, one process.** The switch and the failure list are process-wide statics while the coverage harness runs each script's server on its own thread. The list must be safe to add to from any thread, and a failure must carry enough to identify the script that caused it - the locator is `doc:<Library>:<Document>`, which names it.
- **A failure recorded by a test that then passes.** Expected and acceptable: the assembly teardown is what fails, and the recorded locator and line say where to look. Note it in the fixture's remarks so the next reader is not puzzled by a green test list beside a red run.
- **The `DAE.ObjectID` scrub in practice.** No `.d4` or `.d4l` file in the tree carries that tag (checked 2026-12-13); it is written only by the catalog's own emitter during a load, and a load may not reach a statement plan at all. So the scrub is exercised by its unit case and possibly by nothing else - which is fine, and worth saying where it is defined.
- **The parted runs.** Each part asserts over its own failures. A cause that only one part reaches is reported only by that part, and CI's whole-suite run in both configurations is what sees all of them.

## Tasks

- [ ] Add `StatementChangeCheck` in `src/engine/DAE/Server/`, with the snapshot pipeline, the two scrubs, the failure list and the skip counter.
- [ ] Call it from `ServerProcess.CompileStatement` and `ServerStatementPlan.Execute`, keeping the snapshot on the plan.
- [ ] Leave a `NOTE:` at `Compiler.CompileIndexerExpression` saying the resolved `by` clause is written into the expression on purpose, that the plan node re-emits it so the stored script carries it, and that it is scrubbed by this check.
- [ ] Add the unit cases for the check itself: a hand-mutated statement fires; each scrub does not fire on the thing it exempts and does fire on a near neighbour of it; a statement nothing touched does not fire.
- [ ] Add the assembly-wide `[SetUpFixture]` in `tests/DAE.Server.Tests/`, outside any namespace, turning the check on and asserting the failure list is empty.
- [ ] Build (`dotnet build Dataphor.slnx`), then run all six part commands from the root `AGENTS.md` - this change goes through every script, so the wide run is the right one here and the handoff should say so.
- [ ] Triage every distinct failure as above: a scrub with a reason, or a backlog ticket plus a temporary exemption naming it. Report the count and the disposition of each.
- [ ] Measure the cost as above and record the numbers; narrow only if the threshold is crossed, and say which lever you pulled.
- [ ] No migration note: the check is off in every configuration, adds no error code and changes nothing an application contains. Say so in the handoff rather than leaving the reader to wonder.
- [ ] No architecture text: `docs/architecture/sessions-processes-plans.md` would own it and is at 1,491 of its 1,500-word cap (measured 2026-12-13). The rule and the two exemptions live in the class's own remarks and in the `NOTE:` at the indexer site.
