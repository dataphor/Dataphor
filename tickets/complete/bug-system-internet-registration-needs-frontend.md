description: The library that provides internet features used to need the user interface library installed first, because its setup script quietly borrowed something from it. The one piece of setup that needed it now lives in the setup script itself, so the library installs on its own.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/System.Internet/Documents/Register.d4, tests/DAE.Server.Tests/LibraryLoadingTest.cs, tests/DAE.Server.Tests/FrontendFixture.cs, tests/DAE.Server.Tests/JSONObjectConveyorTest.cs, tests/DAE.Server.Tests/SamplesCorpusTest.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/migration-notes/catalog-and-libraries.md, tools/docs-migration-notes/pages.tsv, docs/reference/libraries/README.md, docs/reference/libraries/System.Internet.md, docs/modernization-plan.md
----
## What landed

`libraries/System.Internet/Documents/Register.d4` used to end by running a second document through `ExecuteScript`, an operator the `Frontend` library defines, while the library's descriptor declares only `System` as a requisite. Whether `System.Internet` registered at all therefore depended on what else the server happened to have registered first. The statements of `Documents/Dynamic.d4` - the `Dynamic` JSON type, its two representations and its fifteen operators - now sit at the end of `Register.d4` itself, and `Documents/Dynamic.d4` is deleted. The library carries no document named `Dynamic` any more, which the migration notes record.

Grants were deliberately not touched: the `Dynamic` type and its operators are granted to no role, which is `bug-internet-rest-and-json-operators-are-admin-only` in `backlog/` and out of scope here. Leaving them alone is also what made the catalog comparison below possible.

Four tests carried an ordering workaround for the defect, and all four are gone: `FrontendFixture.FrontendLibraries` (its Frontend-before-System.Internet clause), `JSONObjectConveyorTest.InternetLibraries` (cut from four libraries to one), `SamplesCorpusTest.Register` (the Frontend hoist, with the constant and parameter it needed), and a doc comment each in `LiveDeviceTest` and `LivePGSQLDeviceTest`.

## Review findings

**Read first, then the handoff.** The implement-stage diff (`ticket(implement): bug-system-internet-registration-needs-frontend`) was read before the handoff summary.

### Verified as claimed

- **The text move is byte-exact.** The appended block is the whole of the deleted `Dynamic.d4`, byte-for-byte, with its LF line endings converted to the CRLF the destination file uses - which is the right call, since the project rule is to preserve the file being edited. Checked by script: `Register.d4` ends with exactly those bytes, has no lone LF anywhere, and has no byte-order mark, the state it was in before. Nothing was dropped, reordered or reflowed, the commented-out `FHIRCore.*` lines included.
- **No other caller of the deleted document.** `ExecuteScript` appears nowhere else in `libraries/System.Internet/`, including its two `Upgrades/` scripts and `Documents/DynamicMusings.d4`. Every other registration script in `libraries/` and `samples/` that calls `ExecuteScript` has `Frontend` in its own requisite closure - `Security` declares it directly; `Sample.Demo` and `Sample.Rental` reach it through theirs - so the diff leaves no sibling instance behind.
- **No stale path left in the tree.** Grepped for `Dynamic.d4` and for the library's `Documents/` path across every tracked file. The three tracked documents the handoff names were the only ones, and the parser corpus's `AllowList`, the `FormatTemplates` list and `coverage-manifest.json` name neither file - so no suppression entry went stale.
- **The one library conveyor still in reach.** `JSONObjectConveyorTest`'s sweep over loaded assemblies is what trimming its library list could have quietly weakened. It cannot: `JSONObjectConveyor` is the only `Conveyor` subclass outside `src/engine/`, so dropping `System.Platform`, `Frontend` and `SimpleDevice` removes no conveyor from the sweep, and the sweep's own remark already disclaims any assertion on the count.
- **The accepted tradeoff at the site is untouched and untripped.** The `NOTE:` above the first grant in `Register.d4` (from `security-operator-rights-review`) records that this library's open network grants are kept deliberately. This change adds and removes no grant, so its revisit condition has not tripped and it was left alone.
- **The documentation checkers pass.** `python tools/docs-migration-notes/check_notes.py` → *298 entries on 25 pages, 0 errors*; `python tools/docs-size-check/check_size.py` → *49 files checked, 0 over the limit*. The migration note's claimed word count is right: `docs/migration-notes/catalog-and-libraries.md` measures 3,717 words of its 4,000 cap.

### Found and fixed in this pass

- **`FrontendFixture`'s remaining ordering claim was false.** The implementer cut the System.Internet clause and kept the rest - "Every library's requisites are already in this list ahead of it, so EnsureLibraryRegistered never has to pull one in on its own." That half does not hold either: `Frontend` requires `SimpleDevice`, and `SimpleDevice` is named two entries *after* `Frontend` in the list, so registering `Frontend` does pull a requisite in. (The pre-existing wording was wrong the same way; the diff just moved the wrongness into the load-bearing position.) With the real constraint gone, nothing about this list's order matters, and the summary no longer says it does: it now states that a library's folder has to be in the list, that `EnsureLibraryRegistered` pulls in whatever requisites a library declares, and names the Frontend/SimpleDevice pair as the instance showing the order is not topological. The list order itself is still unchanged.
- **`LibraryLoadingTest`'s new fixture summary overstated the isolation.** It read "a server that carries nothing else it could lean on: its own files where the layout puts them, and no other library, driver manager or database server in reach." The fixture copies five library folders into one layout, because one fixture serves every arm - so "no other library in reach" is not true of any arm. Rewritten to say what is true: each arm asserts what its own title claims, and whatever that arm says the library does not need is absent from the list. The System.Internet arm's own paragraph already said the load-bearing part correctly - `Frontend` is absent from the layout copy entirely, so the arm cannot pass by accident of arm order - and that paragraph is unchanged. Also fixed a merge artifact in the same comment (a sentence broken across lines mid-clause) and disambiguated "the three library arms", which there are now five of, to "the three private-package arms".
- **`docs/reference/libraries/README.md` was made wrong by its own correction.** The sentence naming where a library's operators are actually declared used to read "`Register.d4` and, for `System.Internet`, `Dynamic.d4` beside it"; the diff shortened it to "`Register.d4`." alone. But that sentence is specifically about the three libraries whose operator documentation is missing, and one of them is `Security`, whose twenty operators live in `Documents/Security.d4` - the document its `Register.d4` runs - not in `Register.d4`. Counted: `grep -c "^create operator"` gives 20 in `Security.d4` and 0 in `Security/Documents/Register.d4`. The sentence now names the register script and the document it runs where there is one, with `Security` as the instance.

### Found and deliberately left

- **The class behind this bug already has a ticket, and it is a better one than I would have filed.** The site-claim grep over `tickets/backlog|fix|plan|implement|review` found `debt-a-library-must-register-against-its-declared-requisites`, which proposes exactly the rung-2 artifact this instance argues for - a sweep registering each library on a server carrying only its declared requisite closure - states that `System.Internet` was the only dishonest descriptor among the thirteen under `libraries/` at filing, and sets out the cost and the exclusion list a maintainer would have to keep honest. Nothing to add: this ticket's reproduction arm is already cited there as covering the instance but not the class. No new ticket filed, and no arm appended, because the instance is the one that ticket was filed from.
- **`tests/UI.Tests/WindowsClientSmokeTest.cs` line 180.** The handoff flagged this for a second opinion. Confirmed the implementer's reading: that comment cites `FrontendFixture` as precedent for carrying `SimpleDevice`, and `SimpleDevice` is `Frontend`'s own declared requisite, which this change does not touch. Correctly left alone.
- **"System.Internet declares forty-four" in `docs/reference/libraries/README.md`.** `Register.d4` now holds 53 uncommented `create operator` statements, which is the 38 it had plus `Dynamic.d4`'s 15 - so the total the library declares is unchanged by this diff, and the figure forty-four already disagreed with it before the move. The sentence reads as a count of what its own table describes, and that table lumps the `Dynamic` operators into one row rather than enumerating them. Pre-existing, unchanged by this change, and chasing the right number is not this ticket's business.
- **`LiveDeviceTest` and `LivePGSQLDeviceTest` still were not run.** Both need a live SQL Server or PostgreSQL that this machine does not have, and the change to each is a doc comment with no library-list change. The comment wording was read instead: the `MSSQLDevice`-is-present-without-a-server explanation is kept in the PostgreSQL one, which is the part that still had to be there, and `Frontend` is still first in both lists, now for no stated reason but also for no cost.

### Conditional concerns

None, and not for want of looking. The two candidates both resolved into something else. The ordering claims in the test comments were *wrong now*, not wrong-if-something-later, so they were fixed rather than parked. And the class-level concern - a registration script using an operator from outside its declared closure - is a filed ticket with a weighed decision in front of it, not a tripwire. So no `NOTE:` was added anywhere by this pass.

### Why no new test

The arm the implementer added, `LibraryLoadingTest.InternetLibraryRegistersWithoutTheFrontendLibrary`, is the bug's reproduction at the lowest layer that shows it, on a server whose layout copy has no `Frontend` folder at all, and the handoff records confirming it fails against the pre-fix scripts. It was reviewed as code and kept as it stands. Nothing else in the diff is a behaviour change that owes a characterization test: the rest is a byte-exact text move whose catalog equivalence is established by the comparison below, four comment edits, three library-list deletions and four documentation corrections. The gap the handoff names - no test pins that `Register.d4` rather than a separate document creates the `Dynamic` type - is covered in substance by two passes that both exercise the type on a server carrying `System.Internet` and nothing else: `JSONObjectConveyorTest`, and the `Internet` coverage script, which `coverage-manifest.json` registers `System.Internet` for. A third test asserting the same thing from a third angle would restate them.

## How the catalog equivalence was established

The implement stage's claim is that this is a text move with no catalog consequence, and the evidence is a comparison of two instances built from copies of `artifacts/layout/debug/Libraries`: an unpatched library registering `SimpleDevice`, `Frontend`, `System.Internet` in that order, against the patched library registering `System.Internet` alone. The query

```
(Objects where Library_Name = "System.Internet" over { Name }) union (Rights where Name like "System.Internet%" over { Name }) order by { Name }
```

returns **457 names on both**, identical once runs of six or more digits are normalised away - the generated object identifiers inside the right names differ because the baseline allocates them after two other libraries have taken theirs. The patched instance also evaluates `System.Internet.ToInteger(System.Internet.Get(System.Internet.Dynamic("{""a"":17}"), "a"))` to `17`. Both instance folders were written under the session scratchpad, not the repository. The review pass did not re-run this; it checked instead that the text whose equivalence it asserts is byte-identical to what was moved, which is the premise the comparison rests on.

## Build and tests run

`dotnet build Dataphor.slnx` → **0 errors**, 203 warnings, all pre-existing. Rebuilt `tests/DAE.Server.Tests` after the comment fixes: 0 warnings, 0 errors.

One widened run, after the fixes, one ring out from the implement stage's set:

```
dotnet test tests/DAE.Server.Tests/DAE.Server.Tests.csproj --no-build --filter "FullyQualifiedName~LibraryLoadingTest|FullyQualifiedName~JSONObjectConveyorTest|FullyQualifiedName~FrontendDerivationGoldenTest|FullyQualifiedName~FormCustomizationTest|FullyQualifiedName~SamplesCorpusTest|FullyQualifiedName~EngineResourceTest|FullyQualifiedName~ParserRoundTripCorpusTest|FullyQualifiedName~D4EmitterRoundTripTest"
```

→ **795 passed, 0 failed, 19 skipped, 1 m 10 s**.

```
dotnet test tests/DAE.Server.Tests --no-build --filter "Name=Internet"
```

→ **1 passed, 4 s**.

What the widening added over the implement stage's filter, and why: `ParserRoundTripCorpusTest`, because the diff deletes one `.d4` file from that corpus and grows another by 43 lines - the moved text was once an `(emitter-malformed)` entry in that test's history, so it is exactly the pass that would notice if the move had disturbed it; `D4EmitterRoundTripTest`, which holds the emitter defects that entry came from fixed; and the `Internet` coverage script, the engine-area script for the library the diff changes, which registers `System.Internet` and exercises the `Dynamic` type end to end. `FormDocumentCorpusTest` was dropped from the filter - it matched nothing in the implement run, because the two fixtures deriving from `FrontendFixture` are `FormCustomizationTest` and `FrontendDerivationGoldenTest`.

No pre-existing failure surfaced, so no `tickets/.pre-existing-error.md` was written. The two comment-only fixes to `FrontendFixture.cs` and `LibraryLoadingTest.cs` and the one-sentence documentation fix were not grounds to re-run anything: the first two cannot change behaviour and their fixtures are in the run above, and the third is prose, checked by the two documentation checkers.

Per the project's by-stage testing rule, the full suite is CI's - `.github/workflows/build.yml` runs it in Debug and Release on the push after this stage.

## Source hygiene

Every file edited in this pass kept its byte-order-mark state, its CRLF line endings and its tab indentation, verified by script after writing: `FrontendFixture.cs` has a byte-order mark and keeps it, `LibraryLoadingTest.cs` has none and still has none, `docs/reference/libraries/README.md` is CRLF throughout with no lone LF. `Register.d4` at 323 lines and 17 KB is nowhere near a size worth splitting, and the moved block sits at the end of the file behind its own `/* Dynamic object support */` header, so the file still reads in registration order.
