description: Two test passes that each try to install every application in a folder kept the same bookkeeping in two copies; the shared part now lives in one place, so a fix to it reaches both and the third such pass already planned inherits it.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/DAE.Server.Tests/CorpusExceptionLists.cs (new), tests/DAE.Server.Tests/CorpusExceptionListsTest.cs (new), tests/DAE.Server.Tests/SamplesCorpusTest.cs, tests/DAE.Server.Tests/LibraryRegistrationCorpusTest.cs, tests/DAE.Server.Tests/CorpusLibrary.cs, AGENTS.md
difficulty: medium
----
## What landed

`tests/DAE.Server.Tests/CorpusExceptionLists.cs` holds the two new types the plan specified, with the signatures it specified:

- `CorpusExceptionList` - one hand-written exception list: the `Name` the pass's messages call it (the field name a reader greps for) and the `Entries` in it, normally a live view of a dictionary's `Keys`.
- `CorpusExceptionLists` - the bookkeeping a pass wraps around `CorpusLibrary`. Constructed with the singular and plural noun its messages use, a description of where it looked, what the walk found, and its lists in the order its cases read them. It exposes `CheckEveryEntryNamesOneOfThem()`, `CheckNoneIsInTwoLists()`, `CheckTheLayoutListAgreesWithTheLayout(listName)`, the public `LayoutHasTheLibrary(libraryName)`, and the static pair `WhatIsWrongWithTheRecordedFailure(...)` / `HoldTheFailureToItsRecord(...)`.

Both passes are on it. Each now declares its lists once in a `Lists()` that returns a `CorpusExceptionLists`, and its accounted-for case is three statements inside the `Assert.Multiple` it already had, with the pass's own extra arm beside them:

- `SamplesCorpusTest.EverySampleIsAccountedFor` keeps its SQL-device-library arm, now calling the public `CorpusExceptionLists.LayoutHasTheLibrary`. `CheckTheSurfacesAgreeWithTheList` (the registered-server direction of `DefinesNoTableVariable`) is untouched. The tail of `AttemptTheSampleThatNamesItsOwnServer` is one call to the shared `HoldTheFailureToItsRecord` with the clause `"registers against the server {DATAPHOR_TEST_MSSQL} names"`.
- `LibraryRegistrationCorpusTest.EveryLibraryIsAccountedFor` is the three shared statements and nothing else. `NoLibraryNameAppearsInTwoRoots` and `EveryCorpusRootHoldsLibraries` are untouched.

Both copies of `LayoutHasTheLibrary` are gone; there is one definition and both passes reach it. The two "corpus is not empty" cases, the two-line `NotInTheRuntimeLayout.TryGetValue` / `Assert.Inconclusive` head of each case, and the accepted-tradeoff `NOTE:` comments at both sites are all left where they were, as the plan asked.

**One deviation from the plan's TODO, worth a reviewer's eye.** The plan said to make `LibraryRegistrationCorpusTest.HoldTheFailureToItsRecord` call the shared one. It had exactly one call site, so a private method whose body was a single forwarding call would have been glue with a name that shadowed the shared one; the call is inlined at the site instead and the private method is deleted. The doc comment it carried is on the shared method. If a reviewer would rather have the wrapper back, it is a three-line change.

## Message texts

Every arm's text is the plan's, with the subject noun and the roots description coming from the constructor. Two previously-differing texts were replaced by the plan's single wording, which no longer counts the lists ("in more than one list" rather than "in more than one of the three lists" / "in both lists"). Every other message is reproduced character for character - the samples pass's quoted absolute path comes through `rootsDescription` as `String.Format("\"{0}\"", SamplesDirectory)`, the library pass's as `String.Join(" or ", CorpusFolderNames)`, so neither message changed.

## Tests added

| Test | What it verifies |
| --- | --- |
| `CorpusExceptionListsTest.TestNothingIsWrongWhenItFailedAsRecorded` | An attempt that failed with the text its entry records is nothing wrong: `WhatIsWrongWithTheRecordedFailure` returns null. |
| `CorpusExceptionListsTest.TestASucceedingAttemptSaysTheEntryHasToGo` | An attempt that now succeeds returns a message naming the library, the clause the entry claimed could not happen, and the list the stale entry is in. |
| `CorpusExceptionListsTest.TestAnUnrecordedErrorIsReportedWithBothTexts` | An attempt that failed with other text returns a message carrying both the substring the entry records and the error that came back, which is what a reader needs to tell which of the two is wrong. |

Three cases over one pure function, no mocking. The reason they are worth their run time: all four recorded entries in the tree take the warning path, so before this the two failing arms of that judgement had never run against anything. Nothing else was added - every other arm's passing direction is covered by the two real passes over the real tree.

## What was run

```
dotnet build Dataphor.slnx                                     # 0 errors, 203 warnings (all pre-existing)
dotnet test tests/DAE.Server.Tests --no-build \
  --filter "FullyQualifiedName~CorpusExceptionListsTest|FullyQualifiedName~SamplesCorpusTest|FullyQualifiedName~LibraryRegistrationCorpusTest" \
  --logger "console;verbosity=normal"
```

43 cases: **38 passed, 5 reported Skipped, 0 failed**, 2 m 09 s in Debug with no SQL Server configured. The five are exactly the ones the plan predicted - two warnings (`TestFramework.Coverage` and `TestFramework.Coverage.Devices`, each held to its recorded failure through the shared judgement) and three Inconclusive (`Sample.Forum`, `Sample.Pubs`, `Sample.Shipping`, which need a database server). VSTest's own summary line says "Total tests: 40 ... Skipped: 2" because it does not tally Inconclusive cases; that is pre-existing and not a sign of cases going missing. `python tools/docs-size-check/check_size.py` passes (65 files, 0 over) - `AGENTS.md` is not one of the capped pages, and there is no migration note to add: the new types are new, and in a test assembly.

## Honest gaps

- **The samples pass's recorded-failure path was not exercised end to end.** With no `DATAPHOR_TEST_MSSQL` configured, its three entries report Inconclusive and never reach the shared `HoldTheFailureToItsRecord`. What covers that call is the library pass's two entries, which do reach it, plus the three unit cases over the judgement itself. A reviewer with a SQL Server configured could confirm the three warning messages are unchanged; the texts are the plan's and were compared by eye, not by a run.
- **The failing directions of the three shared checks did not run** - the tree is clean, as it was before this change. They were read against the two copies they replace rather than executed.
- **`ListNamed`'s `ArgumentException` is untested.** The plan specifies that a list name a pass did not declare must throw and name the lists it does have; it does. Both call sites pass `nameof(NotInTheRuntimeLayout)`, so the only way to reach it is a future pass naming a list it never declared. Judged not worth a case; a reviewer may disagree.
- **The duplication re-measurement is not comparable to the plan's figure.** The plan measured 22 of `LibraryRegistrationCorpusTest`'s 69 non-comment lines over twenty characters as also being lines of `SamplesCorpusTest`, after normalising "sample" to "library". Applying my own normalisation of that rule (which also excludes the licence line, the `using`s and the `namespace`, and so is not the author's) to both HEAD and the working tree gives 29 of 64 before and 23 of 53 after. Read the pair, not the absolute numbers. What remains shared is the walk-and-register skeleton - the discovery source, the test-case source, the closure resolution, the server start, the catch-and-flatten - plus each pass's own `NotInTheRuntimeLayout` dictionary and the three one-line calls into the shared checks. None of it is bookkeeping the plan asked to move.
- **`CorpusExceptionListsTest` starts with `Co`**, so it lands in the `C(?!a)` part of the six part commands in `AGENTS.md`. Three sub-millisecond cases, so that part's cost is unchanged and the figure there was left alone.

## Documentation

- `AGENTS.md`: the sample-corpus paragraph's closing sentence now names `CorpusExceptionLists.cs` as the companion holding the shared bookkeeping and says which single check is repository-specific (the runtime-layout one, which reads `TestEnvironment.LibrariesDirectory` and whose remedy names `tools/layout/Layout.csproj`) and that WS13's pass calls every check but that one. The library-registration paragraph's "asserted against the tree in both directions" now says the checks doing the asserting are the shared ones.
- `CorpusLibrary.cs`'s class remark names the companion the same way, and now names `LibraryRegistrationCorpusTest` beside `SamplesCorpusTest` as the second pass pointing the walk at a root.
- Both fixtures' own class remarks gained a sentence pointing at `CorpusExceptionLists` - not in the plan's documentation list, but the two paragraphs that already explained where `CorpusLibrary` lives would otherwise have read as though it were the whole of the shared code.
- `docs/modernization-plan.md` rows untouched, as the plan asked.

## Where to look first in review

1. That the arms really are the same checks - read `CorpusExceptionLists.CheckEveryEntryNamesOneOfThem`, `CheckNoneIsInTwoLists` and `CheckTheLayoutListAgreesWithTheLayout` against the deleted blocks in the two fixtures' diffs. The second direction of the layout check changed shape: it was `!NotInTheRuntimeLayout.ContainsKey(name)` and is now `!list.Entries.Contains(name)`. Those agree because `Entries` is a `Dictionary.KeyCollection`, whose `ICollection<string>.Contains` answers with the dictionary's own `OrdinalIgnoreCase` comparer - the same reason the two-lists arm could already use `Contains`. A plain `List<string>` passed as `Entries` would compare ordinally and quietly stop matching a differently-cased folder; the remark on `Entries` says so, and nothing in the tree does it.
2. The discovered-name set is built `OrdinalIgnoreCase`, as both copies did.
3. Both `NotInTheRuntimeLayout` dictionaries are empty, so every arm must be a no-op over zero entries rather than a false failure. Each arm is a `Where` over `Entries`, so it is - and `EveryLibraryIsAccountedFor` / `EverySampleIsAccountedFor` passing is the evidence.
4. `Assert.Warn` does not throw and both callers return straight after `HoldTheFailureToItsRecord`, so a recorded failure stays a warning (VSTest: Skipped) rather than becoming a passing case. The two Skipped library cases in the run above are the evidence.

For review's one-ring-wider run: the three fixtures above plus the other `*Corpus*` fixtures in the project and the fixture that owns the claim these passes deliberately do not make -

```
dotnet test tests/DAE.Server.Tests --filter "FullyQualifiedName~CorpusExceptionListsTest|FullyQualifiedName~SamplesCorpusTest|FullyQualifiedName~LibraryRegistrationCorpusTest|FullyQualifiedName~FormDocumentCorpusTest|FullyQualifiedName~ParserRoundTripCorpusTest|FullyQualifiedName~LibraryLoadingTest" --logger "console;verbosity=normal"
```
