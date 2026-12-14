description: A new test opens each kind of screen element in the visual designer, saves it with no edits, and checks that nothing the running screen invented got written into the file.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: tests/UI.Tests/FormActivationRoundTripTest.cs, tests/UI.Tests/FormDocumentComparison.cs, tests/UI.Tests/FormDocumentRoundTripTest.cs, docs/architecture/frontend.md, AGENTS.md
----
## What landed

`tests/UI.Tests/FormActivationRoundTripTest` holds the rule that **a form opened and saved with no edits is the form that was read**, with the form actually *started* in between - which is what the form designer does when it opens a document, and what `FormDocumentRoundTripTest` deliberately never does. Each case deserializes a minimal probe document and serializes it (**A**), deserializes the same text again, gives the tree a host and calls `host.Open()`, and serializes that (**B**), then compares A with B. Comparing two saves rather than a save against the file on disk is what keeps the signal clean with no exception list: every other reason a save differs from its document happens on both sides and cancels out.

41 cases, one per entry of the shipped node-type table that needs no data behind it; 29 entries excluded with a reason, asserted against the table both ways so that an entry arriving in or leaving it fails the run. All 41 report no difference, so the fixture's recorded-difference table is empty - no element in this tranche writes run-time state into a saved document.

Three supporting changes landed with it: `tests/UI.Tests/FormDocumentComparison.cs` (the corpus fixture's six comparison members extracted so both fixtures share them), one sentence in `docs/architecture/frontend.md`, and a correction to `AGENTS.md`'s count of the fixtures in `tests/UI.Tests` that reach a server (it said three; it is five). No migration note: nothing here changes anything an application, a deployment script or a custom extension could notice.

See `ticket(implement): debt-a-form-activation-round-trip-harness` for the implementation and its own account of what it left undone.

## Review findings

**Read first, in this order:** the implement diff with fresh eyes, then the handoff, then the surrounding product code (`Source.InternalUpdateView`, `NodeTypeTable`, the sibling fixtures) and the documents.

### Verified

- **The extraction is a move, not a rewrite.** `FormDocumentComparison.cs`'s six members diffed line-for-line against `git show HEAD~1:tests/UI.Tests/FormDocumentRoundTripTest.cs`: the only change in the whole body is `private` to `public` on `CompareElements`. Not one reported string moved, which is what the corpus fixture's recorded-difference table asserts on, and its 52 cases pass with that table untouched.
- **Both deliberate breaks re-run, and both fail usefully.** Setting the started form's `Text` after `host.Open()` failed all 41 cases with `interface: the attribute text is written back as "BREAK" rather than "Probe form"` and both saved documents printed, so the comparison path is live end to end. Pointing the shared probe source at `NoSuchTableInThisCatalog` failed exactly the nine probes that carry it, each naming its element and the compiler exception - and `host.Open()` did **not** throw and the element still reported `Active == true`, which confirms the handoff's central claim: the `ErrorList` assertion, not the `Active` one, is what stops a half-activated case from comparing two identical documents and passing. Both breaks removed; the tree was verified clean before the final run.
- **The classification matches the shipped table.** 70 entries in `libraries/Frontend/Documents/Windows.NodeTypes.dnt`, 41 probed plus 29 excluded, counted. The three exclusion reasons each name the next tranche's ticket and say what is missing, and the five entries blocked by their parent rather than by binding a column themselves say so in their own reason.
- **The probes are not paper.** Every document a probe names exists and holds what it claims (`samples/Sample.Components/Documents/Sample01.dfd`; `tests/libraries/TestFramework.Controls/Documents/ProbeModule.xml`, which really does hold `ModuleAction`). The `source` probe's shape was checked against `Source.InternalUpdateView` in `src/client/Frontend.Client/Data.cs`: a source with no expression is exactly the shape that used to latch `Enabled` off, so that probe covers the instance it claims to.
- **`editfilteraction` is on the right side of the line.** It names a source but binds no column and activates with the source attribute alone, which is the rule the rest of the tranche follows. If the next tranche wants it, the classification being asserted both ways forces that decision rather than letting it drift.
- **Resource handling and run cost.** One host per case, disposed on every path including the ones an assertion fails on; the one-time setup calls its own teardown if it throws part-built; `tests/UI.Tests` declares no assembly-level parallelism, so the fifth server-hosting fixture cannot contend with the other four for ports.
- **Documents reflect the new reality.** `docs/architecture/frontend.md`'s save paragraph names the new fixture and states the rule; `AGENTS.md`'s corrected list of five server-reaching fixtures was checked against the tree; the plan's WS6 narrative ("not visible to `FormDocumentRoundTripTest`, which never activates a form") is still true as written, so nothing there contradicts the change; no migration note is owed. Gates: `check_size.py` 64 files, 0 over; `check_links.py` 4,308 links, 0 errors; `check_notes.py` 350 entries, 0 errors.

### Found and fixed in this pass

- **Nothing tied a probe to the node type its case claims to cover.** The node type is a label on a hand-written document and the deserializer builds whatever the element names say, so a mistyped or copy-pasted probe would cover one entry twice and leave another untested while the classification still read as complete - the exact hole the handoff's own checklist worried about. `AssertTheElementStarted` now asserts the element's exact type against `NodeTypeTable.GetClassType(probe.NodeType)`. All 41 pass, so the coverage claim is now verified rather than asserted.
- **A recorded difference could have been matched against the printed documents instead of the differences.** `AssertTheDifferencesAreRecorded` checked `Does.Contain` against a report string that has both saved documents appended to it, so a recorded fragment short enough to occur in the XML as well - `activepage="ProbePage"`, say - would have been found there and reported a match the comparison never made. Dormant today (the table is empty) but wrong the moment an entry is added, and the sibling fixture it was copied from does not have it. The match is now against the difference lines alone, with the documents kept for the failure message. Checked both ways against the dormant branch, which this review therefore also exercised: a matching record passes, and a record that occurs only inside the saved XML fails.
- **`EveryEntryOfTheShippedTableIsProbedOrExcludedWithAReason` re-read the node-type table from disk** although the fixture already holds it in `_nodeTypes`. One word.
- **A stale measured figure in `src/client/Frontend.Client/Data.cs`.** The `NOTE:` that rests the surrogate decision on "all 39 sourcelinktype attributes in the 54 form documents and their customizations say Detail" was accurate when written on 2026-12-08 and went stale on 2026-12-12, when `debt-security-stale-form-documents` withdrew two Security forms carrying ten of those attributes between them. Re-measured: 29 attributes, all `Detail`, in 52 form documents and 24 customizations - the claim holds, only the counts had moved. The figure is refreshed with today's date. No other tracked file still quotes the old numbers (several tickets do; they are records of their own date and were left alone).

### Recorded, not fixed

- **A tripwire on the fixture's size,** as a `NOTE:` above the probe table: the 41 probe documents are the bulk of the 768-line file, the deferred tranche roughly doubles them, and the note says to give the documents a file of their own rather than let the fixture past a thousand lines. Conditional on that tranche landing as written, so a note and not a ticket.
- **A ticket for one duplication the harness is the ninth instance of, not the cause of.** `tickets/backlog/debt-every-server-backed-fixture-writes-its-own-alias.md`: eight `NewAlias` methods and a ninth inline construction all build the same connection alias off the instance the fixture just started, and the non-obvious reason it must be an alias object and never an alias name is written out six times, four of them as a pointer at a seventh. Filed rather than fixed here because the natural home, `HostedInstance`, would give the shared fixture library its first reference to the client assembly - a design question, not a mechanical edit, and not this ticket's to settle.

### Considered and declined

- **The save-and-collect-errors sequence is still duplicated three times** (twice in `FormDocumentRoundTripTest`, once in the new fixture) and was left that way. `FormDocumentComparison` states at its own import line that it deliberately takes only the two namespace constants from BOP and that "the client's own `Serializer` and `Deserializer` ... belong to the fixtures that save and load". That is a reason, recorded at the site, and a reviewer's preference for one fewer copy is not a better one.
- **The empty recorded-difference table was left without a synthetic entry.** Its machinery is structurally identical to the corpus fixture's, which 18 entries exercise, and this review drove the dormant branch by hand both ways while fixing the matching defect above - which is the assurance a synthetic entry would have bought, without a permanent fake case.
- **Two of the four known run-time-state instances remain out of reach,** as the handoff says: a source whose view fails to open, and a form's error list written out as content, both need a form that *reported errors*, which is what every case here asserts the absence of. They cannot be a probe and a precondition at once. `FormSaveRuntimeStateTest` holds those two by name and is the right home for a third of their kind. No change proposed.
- **No `Active == false` break was constructed.** Break B showed why: an element whose source throws during activation still reports `Active == true`, so the assertion that catches a half-activation is the error list, and `Active` is cheap insurance over a state no probe can reach without changing product code. Left as it is.

### Empty, with the reason

- **No correctness defect in the comparison, the probes or the fixture's life cycle.** The two breaks exercised the comparison and the error-list assertion; the load assertion, the null check and the disposal paths were read; the two defects found were both in the dormant recorded-difference branch and in the unverified link between a probe and its node type, and both are fixed above.
- **No compatibility surface touched.** The only product-code change in this whole ticket, review included, is one comment; no D4 semantics, class name, file format, error code, contract shape, port or on-disk layout is involved, so no `blocked/` question arises and no migration note is owed.
- **No performance concern.** The fixture is linear in the size of the node-type table and measured at 43 cases in 6 s on one server and one session, with the slowest case at about 300 ms. Nothing to flag today; the next tranche's ticket already asks for the before-and-after, and this is the before.

## Verification

`dotnet build Dataphor.slnx` - 0 errors.

One ring wider than the implement stage's filter, run once after the review's own fixes:

```
dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~FormActivationRoundTripTest|FullyQualifiedName~FormDocumentRoundTripTest|FullyQualifiedName~FormDocumentNodeTreeTest|FullyQualifiedName~FormCustomizationSaveTest|FullyQualifiedName~FormSaveRuntimeStateTest|FullyQualifiedName~FormDesignerCopyNodeTest|FullyQualifiedName~NodeTypeRegistrationTest|FullyQualifiedName~NodeTypeChecklistTest|FullyQualifiedName~FrontendClientSerializationTest|FullyQualifiedName~ScriptCompilerTest"
```

**177 passed, 0 failed, 22 s.** The ring is the implement stage's set plus the rest of the form-document family (`FormDocumentNodeTreeTest`), the other server-backed form-node fixture (`FormDesignerCopyNodeTest`) and the two other readers of the serializer and the node-type table (`FrontendClientSerializationTest`, `ScriptCompilerTest`) - where a regression in the extracted comparison or in the shared table would show up. No part command: the change reaches no build or test infrastructure and no lexer, parser or compiler path.

`FormActivationRoundTripTest` was re-run on its own after the last fix - **43 passed, 0 failed, 6 s** - and the two deliberate breaks and the two dormant-branch checks were each built and run during the review and then removed; `git diff` was confirmed empty of them before the final run.

Documentation gates re-run after the review's edits: `check_size.py` 64 files, 0 over the limit; `check_links.py` 4,308 links, 0 errors; `check_notes.py` 350 entries on 35 pages, 0 errors.

No pre-existing failures surfaced.
