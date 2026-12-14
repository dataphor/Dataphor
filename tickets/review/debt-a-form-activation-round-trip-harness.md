description: A new test opens each kind of screen element in the visual designer, saves it with no edits, and checks that nothing the running screen invented got written into the file. Review the new test and the comparison code it shares with the existing one.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: tests/UI.Tests/FormActivationRoundTripTest.cs, tests/UI.Tests/FormDocumentComparison.cs, tests/UI.Tests/FormDocumentRoundTripTest.cs, docs/architecture/frontend.md, AGENTS.md
difficulty: hard
----
## What landed

A new fixture, `tests/UI.Tests/FormActivationRoundTripTest`, holds this rule: **a form that is opened and saved with no edits is the form that was read**, with the form actually *started* in between. Starting is what the form designer does when it opens a document, and *Save* serializes those same started elements, so any value an element gives itself once it is running reaches the file as though the author had chosen it. `FormDocumentRoundTripTest` cannot see that class of difference because it never starts a form.

41 cases, one per entry of the shipped node-type table that needs no data behind it; 29 entries excluded with a reason, classified against the table both ways so that an entry arriving in or leaving it fails the run. **All 41 report no difference** - no element covered by this tranche writes run-time state into a saved document - so the fixture's recorded-difference table is empty, and the two deliberate breaks below are what prove it is not vacuous.

Three supporting changes:

- `tests/UI.Tests/FormDocumentComparison.cs` is new: `FormDocumentRoundTripTest`'s six private comparison members (`CompareElements`, `CompareAttributes`, `CompareText`, `OwnText`, `Describe`, `DescribeChild`) moved into an `internal static` helper, **changing no reported string**, with both fixtures calling it. The corpus fixture's recorded-difference table asserts on exact difference lines, so the move being a move and not a rewrite is the thing to check.
- `docs/architecture/frontend.md` gained one sentence in its "A save writes what the document holds, and nothing else" paragraph. The page is 1,342 words of the 1,500-word cap (was 1,271); `python tools/docs-size-check/check_size.py` passes.
- `AGENTS.md`'s `tests/UI.Tests` paragraph said "Three fixtures reach a server"; it was already stale before this ticket (`FormSaveRuntimeStateTest` reaches one too) and this made a fifth. Count and list corrected, and the "Those three are why this project references the engine..." sentence after it.

No migration note: nothing here changes anything an application, a deployment script or a custom extension could notice. No product-code change at all - the only files touched outside `tests/UI.Tests` are the two documents above.

## How the check works, in one paragraph

Each case deserializes the probe document, serializes it, and keeps that as **A**; deserializes the same text again, gives the tree a host, calls `host.Open()` - the whole of starting a form - and serializes as **B**; then compares A with B. Comparing two saves rather than a save with the document on disk is what keeps the signal clean without a list of exceptions: every other reason a save differs from its document appears on both sides and cancels out, so the unmatchable `[DefaultValue]` noise `debt-node-defaults-are-unchecked` owns and the machine-culture date formatting `bug-saved-values-depend-on-machine-locale` owns report nothing here. Both serializations' `Errors` join the difference list tagged with the side they came from, so a published getter that threw on one side is diagnosed by name rather than reported as a bogus difference.

## What review should look at

**The two deliberate breaks, which were run and removed.** Both were watched failing, then taken out; neither is in the tree.

- *An element that cannot activate.* A temporary probe whose source named `NoSuchTableInThisCatalog`. The case failed on `Assert.That(errors ?? new ErrorList(), Is.Empty)` with the compiler exception and its stack, naming the element. This is the assertion that matters most: `host.Open()` does **not** throw for such an element - `Node.AfterActivate` collects each child's exception and the Windows session embeds the list in the form - so without it a case whose element never activated would compare two identical documents and pass.
- *A difference activation introduces.* A temporary two-line hack set `Notebook.ActivePage` on the started side of the `notebook` case - the exact shape of the defect `bug-form-designer-save-writes-the-forms-runtime-state` fixed. The case failed with `interface/notebook(Target): the attribute activepage="ProbePage" is added` and printed both saved documents. So the comparison path is live end to end, and this fixture would have caught that defect.

Worth re-running one of them to satisfy yourself; both are two-minute edits.

**Three judgement calls that a reviewer may read differently.**

1. **Where the line between this tranche and the next falls.** The ticket said "the elements that need no data behind them" in one place and "a table with rows in it, for the probes whose element needs a source" in another, which pull in different directions. The reading taken: the elements that *bind a column of a view to a control* are deferred; the elements that merely *name* a source (the source itself, the data actions, the arguments and defaults) are probed here, and they are why the probe table exists. That matches the deferral list `debt-a-saved-form-is-not-checked-against-the-form-it-read` names group by group, and gives 41 probed to 29 excluded. The ticket's "roughly 43 and roughly 26" were estimates; these are counted.
2. **`editfilteraction` is probed, not deferred.** It is a `DataAction` and so names a source, but it binds no column and activates with only a source attribute. The tranche-2 ticket does not list it, so probing it here is consistent, but it is the one entry whose side of the line is arguable.
3. **The `source` probe is deliberately a source with *no* expression.** That is the shape activation used to latch off, writing `enabled="False"` into the document for good, and it is the one of the four known instances a clean probe can reach. Sources that *do* carry an expression are covered too - nine other probes hold the `ProbeSource` helper, which both saves write - so a regression latching those off would fail those cases.

**Which of the four known instances this generalizes, honestly.** Two it reaches (the notebook tab, and the source latched off before it was used). Two it cannot, and no probe written like these ever will: a source whose view could not be opened needs a source that *fails*, and a form's error list written out as screen content needs a form that *reported errors* - and both of those are what every case here asserts the absence of, so they cannot be a probe and a precondition at once. `FormSaveRuntimeStateTest` holds those two by name and that is where a third of their kind belongs. This is written into the fixture's remarks; a reviewer who thinks the harness should reach them too should say how.

**The limit of what the check sees.** `host.Open()` activates synchronously and there is no message pump in these cases, so what a later message changes is outside the check - `HtmlBox.Activate` constructs a `WebBrowser` and calls `Navigate`, which has not completed when `Open()` returns. Stated in the fixture's remarks rather than left for a reader to assume more.

## Known gaps and things left undone

- **The recorded-difference machinery is unexercised by this fixture.** `_differences` is empty, so the branch that asserts a recorded difference both ways has no case of its own here. It is the same shape as `FormDocumentRoundTripTest`'s, which 18 entries do exercise, so this was left rather than given a synthetic entry - a reviewer may disagree.
- **The ticket's claim of "54 form documents" is wrong, and was not propagated.** The corpus is 52 `.dfd` files (counted; `FormDocumentNodeTreeTest.ExpectedFormCount` is 52). The new helper's doc comment says 52, matching the fixture it came from.
- **One tripwire, recorded at its site** as a `NOTE:` above the `htmlbox` probe: that is the one element here whose activation constructs a control over the Internet Explorer shim, and it is the case that will fail or hang first on a machine or runner image that stops carrying it. It activated in 242-266 ms with no message pump on 2026-12-13. No ticket; it is conditional.
- **No `Active`-assertion break was run.** The deliberate break exercised the `ErrorList` assertion, which is the one that catches a half-activation; constructing an element that activates to `Active == false` without touching product code was not attempted. The `Active` assertion is cheap insurance rather than proven machinery.
- **Cost.** The fixture is linear in the size of the node-type table: 41 activated forms, one server, one session. Tranche 2 roughly doubles the activated forms and adds a library registration to the startup, and its ticket asks for a before-and-after measurement - the before is the figure below.

## Verification

Build: `dotnet build Dataphor.slnx` - 0 errors.

Targeted run, the filter the implement ticket named:

```
dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~FormActivationRoundTripTest|FullyQualifiedName~FormDocumentRoundTripTest|FullyQualifiedName~FormSaveRuntimeStateTest|FullyQualifiedName~FormCustomizationSaveTest|FullyQualifiedName~NodeTypeRegistrationTest|FullyQualifiedName~NodeTypeChecklistTest"
```

**109 passed, 0 failed, 17.5 s** (wall clock 20 s), which includes `FormDocumentRoundTripTest`'s 52 corpus cases passing with their recorded table untouched - the assertion that the extraction changed no reported string.

The new fixture on its own: **43 cases (41 probes plus the two classification cases), 12.3 s, wall clock 14 s.** Where the time goes: ~130-170 ms per case, which is one server-backed form activated and two serializations; `source` is the slowest at 311 ms (the first case pays the session warm-up) and `htmlbox` next at 242 ms (the browser control). The server start, data session, frontend session and probe table are a one-time ~1 s in the fixture setup. Under a minute, so nothing to flag on cost today.

Documentation gates: `python tools/docs-size-check/check_size.py` - 64 files, 0 over the limit. `python tools/docs-link-check/check_links.py` - 4,308 links, 0 errors.

No pre-existing failures surfaced.

## Tests, and what each one verifies

| Test | What it holds |
|---|---|
| `FormActivationRoundTripTest.StartingAFormAddsNothingToItsDocument` (41 cases, one per node type) | That starting a form adds nothing to the document a save gives back, per element. Each case also asserts the probe loaded with no reported error, that the element under test is there and reports itself active, and that the form's `ErrorList` is empty - without those three a case would compare two identical documents and prove nothing. |
| `FormActivationRoundTripTest.EveryEntryOfTheShippedTableIsProbedOrExcludedWithAReason` | That all 70 entries of `libraries/Frontend/Documents/Windows.NodeTypes.dnt` are either probed or excluded with a non-empty reason, and none is both - asserted against the table both ways, so an entry arriving in or leaving it fails the run rather than quietly going uncovered. |
| `FormActivationRoundTripTest.TheRecordedDifferencesNameNodeTypesThatAreStillProbed` | That a recorded difference cannot outlive the case it was written for. |

No test for the fixture's plumbing - the server start, the sessions, the host creation and the disposal are wiring, covered by every case that uses them - and none for the comparison extraction beyond the corpus fixture still passing, which *is* the assertion.

## Review checklist

- Re-run one of the two deliberate breaks and satisfy yourself the fixture can fail and says something useful when it does.
- Diff `FormDocumentComparison.cs` against the six members as they stood in `FormDocumentRoundTripTest.cs` and confirm no reported string changed; `git show HEAD:tests/UI.Tests/FormDocumentRoundTripTest.cs` has the originals.
- Check the classification's three exclusion reasons read as something the next tranche can act on, and that the five entries blocked by their *parent* rather than by binding a column themselves (`triggercolumn`, `sequencecolumn`, `searchcolumn`, and the two schedule verbs) say so.
- Decide whether `editfilteraction` belongs on this side of the line.
- The probe documents are hand-written strings. A wrong attribute name does not pass silently - the load assertion catches it - but a probe that is *valid and trivial* would. Read a few and ask whether the element under test is really doing anything.
