description: Nothing checks that opening a screen in the visual designer and saving it with no edits gives back the screen that was opened. Build the check, and run it over every kind of screen element that needs no data behind it.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: tests/UI.Tests/FormDocumentRoundTripTest.cs, tests/UI.Tests/FormSaveRuntimeStateTest.cs, tests/UI.Tests/NodeTypes.cs, tests/UI.Tests/NodeTypeRegistrationTest.cs, libraries/Frontend/Documents/Windows.NodeTypes.dnt, docs/architecture/frontend.md, AGENTS.md
difficulty: hard
----
## The invariant

**A form that is opened and saved with no edits is the form that was read.**

That is the same rule `FormDocumentRoundTripTest` already asserts over all 54 form documents in the repository - with the form actually *started* in between. Starting a form is what the visual designer does when it opens one: it builds the elements, connects their data, creates their controls, and shows them in a pane. *Save* then serializes those same started elements. So any value an element gives itself once it is running is written into the file as though the author had chosen it.

`FormDocumentRoundTripTest` deliberately never starts a form - that is what lets it need no server and no window - so this whole class of difference is invisible to it. Four instances were found by hand, one at a time, by people noticing something odd in a saved file: a data source written back switched off because its data could not be loaded, a source written back switched off before it was ever used, the form's list of load errors written out as screen content, and a tabbed element written back opening on whichever tab happened to be showing. `bug-a-form-save-writes-state-no-document-can-hold` and `bug-form-designer-save-writes-the-forms-runtime-state` fixed those four and `FormSaveRuntimeStateTest` holds them; nothing stops the fifth.

This ticket builds the check and covers the elements that need no data behind them. `debt-a-saved-form-is-not-checked-against-the-form-it-read` covers the rest, and finishes the work item.

## Why the comparison is save-against-save

The check compares **two saves of the same document** - one from a tree that was only read, one from a tree that was started - rather than comparing a save with the document on disk. That matters more than it looks:

- It reports **only** what starting the form introduced. Every other reason a save differs from its document cancels out, because both sides do it. The unmatchable `[DefaultValue]` noise `debt-node-defaults-are-unchecked` owns (`usenaturalmaxwidth="False"` on every grid, `stretchstyle="StretchRatio"` on every image) appears on both sides and so reports nothing here; so does the machine-culture date formatting `bug-saved-values-depend-on-machine-locale` owns. The signal is clean without any list of exceptions.
- The four known instances are all differences this comparison reports.
- It needs no judgement about what the document "ought" to say, so a probe document can be a throwaway the fixture writes rather than a document somebody has to maintain.

The two saves come from two separate deserializations of the same text, so that the dormant side is a tree nothing but the serializer has touched.

## The fixture

A new `FormActivationRoundTripTest` in `tests/UI.Tests`, `[TestFixture]` and `[Apartment(ApartmentState.STA)]` like every fixture there that creates a control.

One case per node type, from a `[TestCaseSource]` over a table in the fixture mapping each covered node type to a **minimal probe document** - a form holding that element, with whatever a valid parent and a valid child require - and the `bop:name` of the element under test. `SetName(nodeType)` so that a failure names the element, the way `FormDocumentRoundTripTest` names the document.

Each case does what `FormDesigner.HostFromDocumentData` and `FormDesigner.RequestSave` do, which is already written down twice in this project and is only five steps:

- deserialize the probe document into a fresh `FormInterface` from the node-type table, serialize it, keep that as **A**;
- deserialize it again, set `Owner` to a host, call `host.Open()` - that is the whole of starting a form; the designer shows the form's controls in a pane afterwards but `Open()` is what activates the tree;
- assert the element under test is there and reports itself active, and that the form's `ErrorList` is empty;
- serialize the started tree as **B**;
- compare A with B, reporting every difference rather than the first.

`FormSaveRuntimeStateTest` already stands up everything the third step needs - a `HostedInstance` with no library, a `DAE.Client.DataSession` on a port-and-instance alias rather than an alias name, and a Windows `Frontend.Client.Windows.Session` over it, all created lazily and disposed in the fixture teardown. Copy that shape; its remarks record why each piece is as it is.

Three things that fixture does *not* need and this one does:

- **Load the shipped node-type table into the session** (`session.NodeTypeTable.LoadFromString(NodeTypes.ReadWrappedDocument())`). `FormSaveRuntimeStateTest` leaves the session's table empty because no document of its own has a script action; this fixture's probes cover `scriptaction`, and `ScriptAction` reads `HostNode.Session.NodeTypeTable` (`ScriptAction.cs:233`).
- **A table with rows in it**, for the probes whose element needs a source. Create it once, on the shared data session, in the fixture setup: `create session table ProbeActivationData { … }` and an `insert` of two rows. Per-document `beginscript` - which is how `ProbeControls.dfd` does it - would run once per case against one shared session and the second case would fail on a table that already exists. If a session table created on the data session's own process turns out not to be visible to a `DataView`'s process, fall back to a `beginscript` per probe whose table name carries the node type, and say so in the handoff.
- **A host per case**, disposed on every path. One server and one session for the whole fixture; one host, started and disposed, per case. A started form that is not closed is a hang rather than a failure, which costs the run instead of the case.

This tranche's instance needs no library at all - `System` is built in and the server creates `General`. The second tranche may well have to give it the `Frontend` library and register it, the way `WindowsClientSmokeTest` does, for the elements that load another document. Keep the instance's construction in one place so that becomes one line rather than a reshaping.

The host's root must be a `FormInterface`: the Windows session's `ReportErrors` falls through to a modal `ErrorListForm` under `#if DEBUG` when it cannot find one, and nothing in a test run closes that dialog. `FormSaveRuntimeStateTest` records this too.

## Why the error list has to be asserted

An element that throws while the form is activating does **not** fail `host.Open()`. `Node.AfterActivate` collects each child's exception and the Windows session hands the list to the form, which embeds it. So a case whose element never activated at all would compare two identical documents and pass, proving nothing. Asserting that the element reports itself active and that `FormInterface.ErrorList` is empty is what makes every passing case mean something; without it this fixture is theatre.

## Sharing the comparison

`FormDocumentRoundTripTest`'s tree comparison - `CompareElements`, `CompareAttributes`, `CompareText`, `OwnText`, `Describe`, `DescribeChild` - is exactly the comparison this fixture needs, and it is private. Extract the six into an `internal static` helper of their own (`tests/UI.Tests/FormDocumentComparison.cs`) and have both fixtures call it.

**Do not change a single character of the strings it reports.** `FormDocumentRoundTripTest`'s recorded-difference table asserts on exact difference lines, so a reworded message silently turns every recorded entry into a failure. The extraction is a move, not a rewrite.

## What the check finds

Differences this check reports are not necessarily defects - some will be a value the run time has every right to hold, which simply has no business in a document. Handle them the way this project already handles the two kinds:

- A defect with a local, obvious fix gets fixed here, in this ticket, with this fixture's own case as its reproduction, and is listed in the handoff.
- A difference whose answer changes a design or a compatibility surface gets **recorded** - a table of node type to (verdict, exact difference lines), asserted both ways and to the line, exactly as `FormDocumentRoundTripTest`'s `_differences` is - with the slug of the ticket that answers it. Recording both ways is what makes an entry unable to outlive its cause, and what stops a recorded element becoming a blind spot.
- A difference that is fine now and only becomes work if something changes is a `NOTE:` comment at the site, not a ticket.

## Coverage, asserted both ways

The table this fixture walks is the shipped node-type table, `libraries/Frontend/Documents/Windows.NodeTypes.dnt`, read through `NodeTypes.Load()` - 70 entries, 26 client-neutral and 44 Windows, re-measured 2026-12-13. Every one of them must be in exactly one of two sets, asserted against the table both ways so that an entry arriving in or leaving the shipped table fails the run:

- **probed** - the fixture has a document for it and a case;
- **excluded, with a reason naming what is missing** - never a bare skip.

The exclusions this tranche needs, each a recorded line rather than a silence:

| Entry | Reason |
|---|---|
| `session` | Not a node at all. `NodeTypeRegistrationTest` already records this; cite it rather than re-deriving it. |
| `module` | The root of a module document, not an element of a form. It gets a host of its own, which is a different gesture and a different save. |
| every data-bound element | Needs a source with data. `debt-a-saved-form-is-not-checked-against-the-form-it-read` covers them, and draining this list is how that ticket finishes. |

`forminterface` is **not** an exclusion: it is the root of every probe document, so every case covers it. Say so where the classification is written down, or the next reader will read a missing entry as an oversight.

Expect roughly 43 entries probed here and roughly 26 deferred to the second tranche; count them rather than trusting those figures.

## Edge cases & interactions

- **A case that never activated.** Covered above: assert the element is active and `ErrorList` is empty. This is the one that matters most. Verified by the assertions themselves - a deliberately broken probe should fail them, so write one, watch it fail, and remove it.
- **A published getter that throws on a dormant node.** Serializing a dormant tree reads every published getter, and one that reaches for a control would leave its attribute out of A and write it into B - a difference that is an artefact of the comparison rather than a finding. Collect both serializations' `Errors` into the difference list, each tagged with the side it came from, so such a case is diagnosed by name instead of reported as a bogus difference. No getter in the corpus does this today (`FormDocumentRoundTripTest` reports no serializer error over 54 documents), so a first one is news.
- **State that outlives a case.** The server, the data session and the frontend session are shared by every case; the host is not. A probe that writes to the shared session - a session table, a user-state key - changes what later cases see, and NUnit's order is not the source order. Keep the shared state to the one probe table created in setup, and let each probe document name only what it reads.
- **A started form that is not closed.** Dispose the host in a `finally` on every path, including the paths where an assertion fails. A modal dialog or a live window nobody closes is a hung job.
- **Activation that finishes later.** `host.Open()` activates synchronously, but a control can finish its work on a later message - `HtmlBox.Activate` constructs a `WinForms.WebBrowser` and calls `Navigate`, which does not complete before `Open()` returns, and there is no message pump in these cases. So this check sees what activation did *synchronously*; a member some later message changes is outside it. State that limit in the fixture's remarks rather than letting a reader assume more.
- **`htmlbox` specifically.** It is the one element in this tranche whose activation constructs a browser control. If it will not activate in a test process, exclude it with that as the reason rather than fighting it, and say what you saw.
- **The two notebook members.** `Notebook.ActivePage` and `Notebook.SelectedPage` were separated by `bug-form-designer-save-writes-the-forms-runtime-state` precisely so that activation writes neither. The `notebook` and `notebookpage` probes are the generalized form of two of `FormSaveRuntimeStateTest`'s cases; they must pass on the first run. If either reports a difference, something regressed - do not record it, find it.
- **An element that needs a sibling.** `trigger` needs an action to point at, `exposed` and `menu` need a form interface, a `callaction` needs something to call. A probe whose attribute names an element the document does not contain loads with a reported error and the member stays null, which is a quiet half-activation. Assert the load reported nothing, as `FormDocumentRoundTripTest` asserts its synthetic probe's load *did* report something.
- **Interaction with the corpus pass.** Extracting the comparison touches `FormDocumentRoundTripTest`, whose recorded table is exact-string. Run that fixture in the same command and read its output, not just its exit code.
- **Interaction with the node-type walk.** `NodeTypeRegistrationTest` constructs every entry with no server and no host; `NodeTypeChecklistTest` holds the docs page to the same table; `debt-node-defaults-are-unchecked` asks a third question of the same walk. Four passes now read `NodeTypes.Load()`; keep the reading in `NodeTypes`, where it already is, and do not grow a second spelling of it.

## Verification, and what not to test

This ticket *is* a test, so most of what it covers is verified by construction. Verified other ways:

- that the extraction changed no reported string - by `FormDocumentRoundTripTest` still passing with its recorded table untouched, which is the assertion;
- that a passing case really started its form - by the active-and-no-errors assertions, watched failing once against a deliberately broken probe;
- that the classification covers the table - by the both-ways assertion, which is a type-level fact about the set and needs no second test.

No test for the fixture's plumbing: the server start, the session, the host creation and the disposal are wiring, covered by every case using them.

## Documentation

`docs/architecture/frontend.md` already carries this subject in its "A save writes what the document holds, and nothing else" and "A published member has one meaning: the document's" paragraphs. Add **one sentence** to the first of those naming the new fixture and what it holds - not a new paragraph. The page is 1,271 words of a 1,500-word cap (measured 2026-12-13), so run `python tools/docs-size-check/check_size.py` after editing and do not raise the cap; if the page will not take a sentence, say so in the handoff rather than splitting it here.

`AGENTS.md`'s `tests/UI.Tests` paragraph says "Three fixtures reach a server - `AttachedDataViewTest`, `ClipboardActionTest` and `WindowsClientSmokeTest`". That was already stale before this ticket - `FormSaveRuntimeStateTest` reaches one too - and this fixture makes a fifth. Correct the count and the list in the same commit.

No migration note: nothing here changes anything an application, a deployment script or a custom extension could notice. If a defect found along the way *is* fixed in product code, that fix carries its own entry under `docs/migration-notes/` by the usual rule.

## TODO

- Read `tests/UI.Tests/FormSaveRuntimeStateTest.cs` and `tests/UI.Tests/FormDocumentRoundTripTest.cs` end to end first; between them they record every mechanism this ticket needs and why each is shaped as it is.
- Extract `FormDocumentRoundTripTest`'s six comparison members into `tests/UI.Tests/FormDocumentComparison.cs` as an `internal static` helper, changing no reported string, and point that fixture at it.
- Add `FormActivationRoundTripTest`: the lazily started `HostedInstance`, the data session on a port-and-instance alias, the Windows session with the shipped node-type table loaded into it, and the fixture teardown that disposes both.
- Create the probe table once in the fixture setup, on the shared data session.
- Write the probe-document table: one minimal document per covered node type, with the name of the element under test, modelled on `tests/libraries/TestFramework.Controls/Documents/ProbeControls.dfd` for how a probe document is shaped.
- Write the case: deserialize, serialize as A; deserialize, open the host, assert active and no load errors and no form errors, serialize as B; compare; report every difference with both serializations' errors tagged by side.
- Write the classification of all 70 table entries into probed and excluded-with-reason, asserted both ways against `NodeTypes.Load()`, with the data-bound entries naming `debt-a-saved-form-is-not-checked-against-the-form-it-read`.
- Prove the case can fail: break one probe so its element cannot activate, watch the assertion fail and name the element, then remove the break.
- Triage every difference found: fix the locally obvious ones here with their reproduction, record the rest with a verdict and exact lines naming the ticket that answers them, and `NOTE:` the conditional ones at their site.
- Add the one sentence to `docs/architecture/frontend.md` and run `python tools/docs-size-check/check_size.py`.
- Correct the fixture count and list in `AGENTS.md`'s `tests/UI.Tests` paragraph.
- Build (`dotnet build Dataphor.slnx`), then run the targeted set and name the filter in the handoff: `dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~FormActivationRoundTripTest|FullyQualifiedName~FormDocumentRoundTripTest|FullyQualifiedName~FormSaveRuntimeStateTest|FullyQualifiedName~FormCustomizationSaveTest|FullyQualifiedName~NodeTypeRegistrationTest|FullyQualifiedName~NodeTypeChecklistTest"`.
- Report the fixture's wall-clock time in the handoff. It activates a form per node type and is the most expensive kind of pass this suite has; if it is over about a minute, say so and say where the time goes, so that review and the second tranche know what they are adding to.
