description: Asking for the distinct values of a list of pictures or documents handed back the duplicates as well, and the same request over a list of rows, of lists or of tables failed outright with an internal error; all of them now work, and a list with two or more empty elements no longer fails.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Data/NativeSet.cs, src/engine/DAE/Runtime/ValueManager.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/StreamValues.d4, tests/libraries/TestFramework.Coverage.Scripts/Documents/ListLibrary.d4, docs/migration-notes/d4-values.md, tools/docs-migration-notes/pages.tsv
----
# Distinct deduplicates every element type now

## What changed, in one paragraph

`Distinct(const AList : list)` builds a set of the elements it has already seen (`NativeSet`) and asks it whether each next element is in it. That set's `Equals` goes through the element type's own D4 `=` operator, which is right, but its hash was `obj.GetHashCode()` - a hash of the *contents* only for a value the engine keeps inline (a `string`, a boxed `int`), and a hash of *where the value lives* for everything else, so two equal pictures landed in different buckets and `Equals` was never asked. Three edits in two files, exactly as the implement ticket specified them: the hash now puts every value it cannot hash by contents into one bucket, leaving the `=` operator as the only thing that decides; the set releases its elements with `DataValue.DisposeValue` rather than the native-only `DataValue.DisposeNative`, which was casting `(NativeRow)` over a host `Row` and throwing; and `ValueManager.EvaluateEqualitySort` answers `false` where the comparison answers nil rather than casting the nil to `bool` and throwing. The third is not optional - fixing the hash is what first makes a nil and a real value share a bucket and meet.

Nothing was changed about D4 syntax, operator signatures, class names or any file format. The one D4-visible behaviour change is `Distinct`'s own result, and it has a migration-note entry.

## Measured against the running engine

Every figure below was run on 2026-12-08 after the three edits, through the built CLI over a copy of the layout's library folder:

```
artifacts/layout/debug/bin/dataphor.exe d4 run <script> --in-process --instance ReproDistinct \
  --library-directory <copy of artifacts/layout/debug/Libraries> --instance-directory <temp folder>
```

| The list | At commit 47a21040 (the implement ticket's measurement) | Now |
|---|---|---|
| `{ Binary('ABEiM0RVZnc='), Binary('qrvM3Q=='), Binary('ABEiM0RVZnc=') }` | 3 elements | **2** |
| `{ 'a', 'b', 'a' }` / `{ 1, 2, 1 }` | 2 / 2 | **2 / 2** - unchanged, the regression case |
| `{ row { 1 ID }, row { 2 ID }, row { 1 ID } }` | *Unable to cast object of type 'Row' to type 'NativeRow'* | **2** |
| `{ { 1, 2 }, { 1, 2 } }` (a list of lists) | *Unable to cast object of type 'ListValue' to type 'NativeList'* | **1** |
| `{ table { row { 1 ID } }, table { row { 1 ID } } }` | *Unable to cast object of type 'TableValue' to type 'NativeTable'* | **1** |
| `{ nil, nil }` over a list of `String` | *A nil was encountered where a value was expected* | **2** - both kept |
| `{ 'a', nil }` / a list of one nil | 2 / 1 | **2 / 1** - unchanged |
| `{ Binary('qrvM3Q=='), nil, Binary('ABEiM0RVZnc=') }` | 3 | **3** - unchanged |
| `{ row { nil ID }, row { 1 ID }, row { nil ID } }` | not run | **2** - the two nil rows collapse |
| `{ { nil }, { nil } }` (a list of lists) | not run | **2** - both kept |
| `{ table { row { nil ID } }, table { row { nil ID } } }` | not run | **1** - they collapse |

Two things to read out of the last three rows, because they look inconsistent and are not: a nil *element* is never equal to anything, so it survives; a nil *inside* a row or a table is a question for that type's own `=`, which calls two rows nil in the same column equal, and two such tables equal, while `{ nil } = { nil }` is nil so two one-element lists each holding a nil both survive. That is the neighbouring operators' behaviour, not a rule this change invented - `nil in <list>` and `<list>.IndexOf(nil)` answer nil rather than true too.

A literal nil in a list selector has to be typed - `nil as String`, `row { nil as Integer ID }` - because an untyped one makes the selector `list(System.Generic)` and nothing resolves against it. That is why the coverage scripts are written that way, and it is not part of this change.

### Performance, re-measured

`list(String)` stays free: `Distinct` over an all-distinct list of 5,000 strings ran in 1.215 s wall clock against the implement ticket's measured 1.23-1.41 s engine start-up control - i.e. inside the control's own spread, and nothing like the 9.34 s the all-one-bucket prototype cost. The string branch of the hash is doing its job.

### Streams balance on both release paths

The release half of the change is the one that could leak or double-free, so it was measured with `Diagnostics.StreamCount()` either side of a nested block, which read 0 both times in each case:

- a list of `Binary` with a duplicate and a nil: 3 distinct elements, 0 streams before -> 0 after, source list still readable
- a list of `row { B : Binary }` with a duplicate: 2 elements, 0 -> 0, both lists readable
- a list of `list(Binary)` with a duplicate: 2 elements, 0 -> 0, both lists readable

The second and third are the `IDataValue` arm of `DataValue.DisposeValue` - the one the old code never reached because it threw first. A release that did nothing would have left streams behind; one that happened twice would have raised *StreamID (n) not found* on the read-back. Neither did.

## The three things to look hardest at

**The nil answer is a behaviour judgement, not a correction.** `{ nil, nil }.Distinct()` now returns 2 - both nils - where it used to raise. Nothing forced that number: "an answer the engine cannot give is not equality" is one defensible reading, and "two unknowns are the same unknown" is another. The reading taken follows the neighbouring list operators (above) and is the only one a set can act on, since a set that treated nil as equal to everything in its bucket would also swallow real values. It is asserted in both coverage scripts and recorded in the migration note. If review disagrees, the place to change it is `NativeSet.CompareEqual` - a nil-aware wrapper there - not `EvaluateEqualitySort`, which has the other caller below.

**The `NativeRowMap` sibling - confirmed by reading the code, and the implement ticket's description of it was wrong.** The implement ticket says a nil key column "threw there too, and now gets false, which makes two keys that are nil in a column unequal where row-level equality calls two all-nil rows equal". It does not: `NativeRowMap.CompareKeys` (`src/engine/DAE/Runtime.Data/NativeRowMap.cs:91`) guards nil itself at the top of each key column - `if ((indexKey.Values[index] != null) && (compareKey.Values[index] != null))`, with both-nil falling through to equal and one-nil returning false - so a top-level nil key column never reaches `EvaluateEqualitySort` at all, and two keys nil in the same column compare *equal* there both before and after this change. The paths that do change are narrower: a non-scalar key column whose own contents include a nil (the host-value branch at line 107), and a scalar type whose `=` answers nil for two non-nil operands. Both threw before and now compare unequal. The `NOTE:` at the site states it this way rather than the ticket's way. Read from the code, not run; the in-memory index keys are exercised by `Name=SessionTables` and `Name=RowLibrary`, which pass.

**The two-branch hash is a judgement about which types .NET can be trusted to hash.** `(obj is string) || (obj is ValueType)`, with `StreamID` answered first because it is itself a struct. The returned-0 branch covers a `StreamID`, a `NativeRow`/`NativeList`/`NativeTable`, a `byte[]` (a possible scalar representation, per `DataValue.NativeValuesEqual`), and a host `Row`/`ListValue`/`TableValue`. D4's `String` equality is case-sensitive, so hashing a `string` by contents agrees with the system `String` type's `=`. The hole this leaves is recorded as a `NOTE:` tripwire, below.

## Tests added, and what each one verifies

Four behaviours, four places, no C# fixture - the lowest layer that shows any of this is a D4 coverage script. Neither script's `coverage-manifest.json` entry changes; both were already `pass`.

`tests/libraries/TestFramework.Coverage.Scripts/Documents/StreamValues.d4`, in the list section:

- the existing `Distinct` block, **tightened** from `LD.Count() < 2` to `<> 2`, with its comment paragraph rewritten: the paragraph that explained why the count was deliberately unasserted now explains what the count pins. Its stream-count assertions and read-back of the source list are untouched - they cover a different defect at the same call site. *Verifies: the duplicate goes from a list of `Binary`, and the streams still balance.*
- a new block over `{ Binary(LEight), nil as Binary, Binary(LEight), Binary(LFour) }`. *Verifies: a nil element is kept and reads back as nil while the duplicate beside it goes - the case that regresses if the comparison is not nil-tolerant, and which only exists because the hash fix makes a nil share a bucket with real values.*
- a new block over a list of `row { B : Binary }` and one over a list of `list(Binary)`, each with a duplicate. *Verifies the release half: that the set releases a **host** element, and releases it exactly once - the stream inside the element is the instrument, and neither a leak nor a double-free passes. The `ListLibrary` blocks below cannot see this, because their elements hold `Integer` and so hold no stream.*

`tests/libraries/TestFramework.Coverage.Scripts/Documents/ListLibrary.d4`, a new `Distinct` section before `create operator Test()` - one block per element representation, because what the operator has in hand differs by representation and the deduplication worked for only one of them:

- inline scalars: `{ 1, 2, 1 }`, `{ 'a', 'b', 'a' }`, an empty list, two nils, and `{ 'a', nil, 'a' }`. *Verifies the behaviour that must not regress, plus that a nil does not stop a real duplicate beside it from being found.*
- rows: a duplicate removed, and three rows two of which are nil in the same column collapsing to 2. *Verifies the host-`Row` path, which raised before.*
- lists: a duplicate removed, and two one-element lists each holding a nil both kept. *Verifies the host-`ListValue` path, and the `{ nil } = { nil }` asymmetry with rows.*
- tables: a duplicate removed, and two tables nil in the same column collapsing to 1. *Verifies the host-`TableValue` path - the case the implement ticket had verified as raising but had not run against its prototype. It behaves.*

No test was added for the hash's branch structure, the added `using`, or the comments.

## What was run

Build first - `dotnet build Dataphor.slnx`, 0 errors, no new warnings - then the implement stage's targeted filter, the one the ticket names, which is the fixtures and coverage scripts covering the two changed engine files:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "Name=StreamValues|Name=ListLibrary|Name=NilLibrary|Name=_3VLProofs|Name=Sorts|Name=Types.CompoundEquality|Name=RowLibrary|Name=TableLibrary|Name=SessionTables|Name=ContainerValueOwnershipTest" --logger "console;verbosity=normal"
```

**16 of 16 passed, 41.2 s** - the same 16 cases and the same time as the implement ticket records at HEAD. Run twice: once with the three code edits and the first two coverage blocks, once after adding the host-value blocks. No pre-existing failures surfaced, so nothing was written to `tickets/.pre-existing-error.md`.

Not run, and left to review by the stage rules: the rest of `tests/DAE.Server.Tests`, the UI tests, and the suite parts. `EvaluateEqualitySort` is reached by every in-memory index and every sort, so the ring to widen on is the `Transaction.*`, `Cursor*` and device coverage scripts rather than more list scripts - though note the comparison change only takes effect where the comparison previously *threw*, which no passing test can have been exercising.

`python tools/docs-migration-notes/check_notes.py`: 267 entries on 21 pages, 0 errors. `python tools/docs-size-check/check_size.py`: 45 files, 0 over the limit (`d4-values.md` was at 2,080 words of its 4,000 before this entry).

## Tripwires parked

Three `NOTE:` comments, all at the code site; none of them is work today and none is filed as a ticket:

- `src/engine/DAE/Runtime.Data/NativeSet.cs`, at `GetHashCode` - **one shared bucket is quadratic in the distinct element count**, with the implement ticket's measured figures (+0.30 s at 200 `Binary` elements, +0.50 s at 400, +1.78 s at 800, +5.94 s at 1,600; +24.2 s at 400 when the values grow from 4 to 1,604 bytes). Free today: nothing in the shipped tree calls `Distinct`, and the only call anywhere is in parked `legacy/libraries/FHIR.Server`, over a list of `String`. The revisit condition and the right answer if it trips - a hash asked of the type system, not a guessed bucket key - are in the note.
- the same site - **the deliberate limit at the other end**: a scalar type whose own `=` disagrees with .NET equality on an inline representation (a case-insensitive type over `String`) still fails to deduplicate, because its values keep hashing by contents. No such type exists in the tree; closing it costs either never hashing (8 s for 5,000 strings) or a hash declared in the type system.
- `src/engine/DAE/Runtime/ValueManager.cs`, at `EvaluateEqualitySort` - **what the nil answer means for the other caller**, stated as the code actually reads rather than as the implement ticket read it (see above).

No architecture page needed text; the explanation belongs at the two sites, and `docs/architecture/value-lifetime.md` had 76 words of headroom.

## Migration note

One entry on `docs/migration-notes/d4-values.md` covering all of it - the duplicates removed for pictures and documents, the internal error gone for rows, lists and tables, and the nil list no longer failing with every nil kept - with `Look for`: `Distinct`, `Binary`, `Graphic`, and its `tools/docs-migration-notes/pages.tsv` line (key `1b15e98209fc`).

## Not done, deliberately

- No `NativeSet` test at the C# layer: the project's rule puts a bug fix's reproduction at the lowest layer that *shows* it, and that is the D4 script. `NativeSet` is reachable only through a compiled plan carrying an equality sort, so a C# fixture would have to build most of a server to say less.
- `NativeRowMap`'s nil behaviour was not changed; only its reaching-a-nil paths stopped throwing. If review decides an in-memory index wants two nil-containing non-scalar keys to collide, that is its own ticket at that file.
