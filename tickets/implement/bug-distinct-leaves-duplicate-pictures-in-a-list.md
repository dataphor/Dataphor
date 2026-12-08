description: Asking for the distinct values of a list of pictures or documents hands back the duplicates as well, and the same request over a list of rows, of lists or of tables fails outright with an internal error naming a .NET type. The fix is in how the engine decides whether two such values are the same.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Data/NativeSet.cs, src/engine/DAE/Runtime/ValueManager.cs, src/engine/DAE/Runtime.Instructions/ListNodes.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/StreamValues.d4, tests/libraries/TestFramework.Coverage.Scripts/Documents/ListLibrary.d4, docs/migration-notes/d4-values.md
repro: verified
----
## What is wrong

`Distinct(const AList : list)` - written `AList.Distinct()` in D4 - returns the list with its duplicates removed. It does that for a list of `String` or `Integer`; for every other element type it either returns the duplicates or fails.

Measured 2026-12-08 at commit 47a21040, by running each block as a D4 script against an in-process engine:

```
artifacts/layout/debug/bin/dataphor.exe d4 run <script> --in-process --instance ReproDistinct --library-directory <copy of artifacts/layout/debug/Libraries> --instance-directory <temp folder>
```

| The list | What `Distinct` gives today | What it must give |
|---|---|---|
| `{ Binary('ABEiM0RVZnc='), Binary('qrvM3Q=='), Binary('ABEiM0RVZnc=') }` | 3 elements | 2 |
| `{ 'a', 'b', 'a' }` and `{ 1, 2, 1 }` | 2 elements | 2 - unchanged, and the regression risk in any fix |
| `{ row { 1 ID }, row { 2 ID }, row { 1 ID } }` | raises: *Unable to cast object of type 'Row' to type 'NativeRow'* | 2 |
| `{ { 1, 2 }, { 1, 2 } }` (a list of lists) | raises: *Unable to cast object of type 'ListValue' to type 'NativeList'* | 1 |
| `{ table { row { 1 ID } }, table { row { 1 ID } } }` | raises: *Unable to cast object of type 'TableValue' to type 'NativeTable'* | 1 |
| `{ nil, nil }` over a list of `String` | raises: *A nil was encountered where a value was expected*, under it *Object reference not set to an instance of an object* | 2 - see "Nils" below |
| `{ 'a', nil }`, and a list of one nil | 2 and 1 - correct | unchanged |
| `{ Binary('qrvM3Q=='), nil, Binary('ABEiM0RVZnc=') }` | 3 - correct today, and the fix must not break it | 3 |

Each case is a separate script, because a run-time error ends the whole script.

## The one site, and the three things wrong with it

`DistinctListNode` (`src/engine/DAE/Runtime.Instructions/ListNodes.cs`, around line 726) builds a set of the elements it has already seen and asks it whether each next element is in it. That set is `NativeSet` (`src/engine/DAE/Runtime.Data/NativeSet.cs`): a `HashSet<object>` whose comparer's `Equals` goes through the engine's equality operator for the element type - which is right - and whose `GetHashCode` is `obj.GetHashCode()`, the hash .NET gives the value as the engine holds it. Everything below resolves in that one class.

**The hash does not respect the equality.** For a value the engine keeps inline - a `string`, a boxed `int` - .NET's hash is a hash of the contents, so the set works. For everything else it is a hash of *where* the value is: a `Binary` or `Graphic` is a `StreamID`, which hashes as the number naming its stream, and a row, list or table is a native structure that hashes by reference. Two equal values therefore land in different buckets, the comparer's `Equals` is never asked, and the set deduplicates nothing. The engine's equality itself is fine: `Binary('qrvM3Q==') = Binary('qrvM3Q==')` is true, `Binary('qrvM3Q==') in <list>` is true, and `IndexOf` finds it - all measured.

**The set releases its elements as if they were native values.** The element the operator puts in the set comes from `ListValue`'s indexer, which returns the engine's native value for a scalar element type and a **host** value (`Row`, `ListValue`, `TableValue`, built by `DataValue.FromNativeList`) for every other. `NativeSet.DisposeValue` releases through `DataValue.DisposeNative`, which expects a native value and casts it - `(NativeRow)` for a row element - so dropping the set at the end of the operator throws `InvalidCastException` rather than releasing anything. That is the three raising rows of the table above. The insert side is already right: `DistinctListNode` copies with `DataValue.CopyValue`, which handles both representations, so only the release half is mismatched.

**The comparison is three-valued and is read as two-valued.** `NativeSet.CompareEqual` returns `(bool)sort.CompareNode.Execute(program)` by way of `ValueManager.EvaluateEqualitySort`. An equality sort is an ordinary D4 expression, so it answers **nil** whenever it cannot tell: `'a' = nil` is nil, and so is `row { nil ID } = row { 1 ID }` (while `row { nil ID } = row { nil ID }` is true, and `{ nil } = { nil }` is nil - all measured). Casting nil to `bool` throws `NullReferenceException`, which the engine reports as *A nil was encountered where a value was expected*. Today that takes two nil elements to show, because a nil and a non-nil hash differently and so never meet - **which is exactly what fixing the hash takes away.** Once every stream-backed and non-scalar value shares a bucket, `{ Binary('qrvM3Q=='), nil, ... }` and `{ row { nil ID }, row { 1 ID } }` start comparing a nil against a value, and start crashing. So this arm is not optional: it has to land in the same change as the hash.

## The fix

Three edits, all small. The shape of the first was chosen by measurement rather than taste, so the figures are below.

**One.** In `NativeSetEqualityComparer.GetHashCode`, hash by contents only where the value the engine holds is one whose .NET hash *is* its contents, and put everything else in one bucket so that the engine's own equality operator is the only thing that decides:

```csharp
if (obj is StreamID)
	return 0;
return ((obj is string) || (obj is ValueType)) ? obj.GetHashCode() : 0;
```

`StreamID` is tested first because it is itself a struct. `NativeSet.cs` needs `using Alphora.Dataphor.DAE.Streams;`, which it does not have today. The returned-0 branch covers a `StreamID`, a `NativeRow`, `NativeList` or `NativeTable`, a `byte[]` (which `DataValue.NativeValuesEqual` shows is a possible scalar representation), and the host `Row`, `ListValue` or `TableValue` a non-scalar element is read as. D4's `String` equality is case-sensitive (`'A' = 'a'` is false, measured), so hashing a `string` by contents agrees with the engine's answer for the system `String` type.

**Two.** `NativeSet.DisposeValue` releases with `DataValue.DisposeValue(manager, value)` instead of `DataValue.DisposeNative(manager, _listType.ElementType, value)`. That is the matching half of the `DataValue.CopyValue` the operator inserts with: it disposes a host value (and `DataValue.Copy` sets `ValuesOwned`, so the streams under it are released), deallocates a `StreamID`, and walks a `NativeRow`, `NativeList` or `NativeTable`. Nothing changes for a scalar element type. Say in the class what the set holds, because it is not obvious: an element in the stack representation of the element type - native for a scalar, a host value otherwise - which is the representation `EvaluateEqualitySort` needs, since the compiled comparison reads a row operand as `IRow`.

**Three.** In `ValueManager.EvaluateEqualitySort`, treat a nil answer as "not equal" rather than casting it:

```csharp
var result = sort.CompareNode.Execute(program);
return (result is bool booleanResult) && booleanResult;
```

An answer the engine cannot give is not equality, which is the only reading a set or an index can act on. Put the reasoning in a `NOTE:` at the site, including its effect on the other caller: `NativeRowMap` compares index keys column by column through the same method, so a nil key column reaches the same nil - it threw there too, and now gets false, which makes two keys that are nil in a column unequal where row-level equality calls two all-nil rows equal. Nothing can depend on the old behaviour, which was a crash; if an in-memory index ever needs two nil keys to collide, that decision belongs in `NativeRowMap` rather than here. That sibling is read from the code, not run - say in the handoff whether you confirmed it, so review can decide whether it is worth a ticket of its own.

### What the measurements say

Three shapes were prototyped and run on this machine on 2026-12-08, Debug build. The control in each case is the same script with the `Distinct` call removed, which costs 1.23-1.41 s of engine start-up; the figures in brackets are the cost of `Distinct` on top of that. The `String` figures are the best of two rounds; the `Binary` figures are single runs.

- **No content hash at all** (`GetHashCode` returns 0 for everything). Correct for every case in the table, and too slow to accept: an all-distinct `list(String)` of 2,000 cost 2.66 s (+1.4 s) and of 5,000 cost 9.34 s (+8.0 s), against a control of 1.29 s. Quadratic, and paid by the element types that work today.
- **The two-branch hash above.** Correct for every case in the table, and a `list(String)` stays free: 5,000 cost 1.33 s and 20,000 cost 1.32 s, both inside the control's own spread.
- **A hash derived from the value's physical representation** (`DataValue.GetPhysicalSize`/`WriteToPhysical`). Not prototyped and not recommended: it costs a serialization of every element, and it is only correct where two values the engine calls equal always serialize identically, which a type with a custom equality operator can break.

With the two-branch hash, a `list(Binary)` of all-distinct 6-byte values cost +0.30 s at 200 elements, +0.50 s at 400, +1.78 s at 800 and +5.94 s at 1,600 - quadratic in the number of distinct elements, because they all share one bucket. The per-comparison cost also grows with the size of the values: the same test with values growing from 4 to 1,604 bytes cost +24.2 s at 400 elements, since each comparison reads both values' streams. Record that as a `NOTE:` tripwire at the hash. It is fine now - nothing in the shipped tree calls `Distinct` at all; the only call anywhere is in parked `legacy/libraries/FHIR.Server`, over a list of `String` - and if `Distinct` over a large list of pictures ever shows up as slow, the answer is to give the type system a way to hash a value, not to put back a hash the type's equality does not stand behind. A cheap bucket key such as the length of the stream would work for the system `Binary` and `Graphic` types and not for a type with its own equality operator, so it would have to be asked of the type rather than assumed.

Record one more limit at the same site, as a `NOTE:`, because it is a deliberate choice and not an oversight: a scalar type whose own `=` disagrees with .NET equality on an inline representation - a case-insensitive type over `String`, say - still fails to deduplicate, because its values keep hashing by contents. No such type exists anywhere in the tree, and closing it means either never hashing (measured above: 8 seconds for 5,000 strings) or a hash declared in the type system. Revisit if D4 gains a way for a type to declare a hash, or if a type with a custom equality operator meets `Distinct`.

## Nils

With the three edits, `{ nil, nil }.Distinct()` over a list of `String` returns **2** - both nils - and a list of rows mixing `row { nil ID }` with `row { 1 ID }` keeps both. That follows the neighbouring operators rather than inventing a rule: `nil in <list>`, `<list>.IndexOf(nil)` and `{ 'a', nil } = { 'a', nil }` all answer nil rather than true (measured), so the set can never prove a nil equal to anything and keeps every one of them. Two rows that are nil in the *same* column still collapse, because row equality calls them equal. Assert that in the coverage scripts and call it out in the handoff: it is the one piece of this ticket that is a judgement about behaviour rather than a correction, and review should look at it.

## Tests

The project's rule is that a bug fix owes its reproduction at the lowest layer that shows it, which here is a D4 coverage script. Four behaviours, so four blocks; do not add a C# fixture for any of them.

`tests/libraries/TestFramework.Coverage.Scripts/Documents/StreamValues.d4` already has a `Distinct` block (around line 705) that deliberately asserts only `LD.Count() < 2`, with a comment paragraph recording this defect as the reason. Tighten it to exactly 2 and rewrite that paragraph: what is left to say is that the set puts stream-backed values in one bucket and compares them with the engine's equality, and that the count is what pins it. Keep the block's existing stream-count assertions and its read-back of the source list - they cover a different defect at the same call site. Add the nil case there too, since a nil `Binary` element is the one that regresses if the comparison is not made nil-tolerant.

`tests/libraries/TestFramework.Coverage.Scripts/Documents/ListLibrary.d4` has blocks for scalar, row and table lists and covers `Distinct` for none of them. Add: deduplication over a list of rows and a list of lists (and of tables, if it behaves - the table case was verified to raise today but was not run against the prototype, so check it and say so); deduplication over a list of `Integer` and of `String`, which is the behaviour that must not regress; and the nil cases above.

Neither script's `coverage-manifest.json` entry changes - both are already `pass`.

Targeted run for this stage, after `dotnet build Dataphor.slnx`. These are the fixtures and scripts that cover the two changed engine files; they took 42 s for 16 cases at HEAD on this machine:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "Name=StreamValues|Name=ListLibrary|Name=NilLibrary|Name=_3VLProofs|Name=Sorts|Name=Types.CompoundEquality|Name=RowLibrary|Name=TableLibrary|Name=SessionTables|Name=ContainerValueOwnershipTest" --logger "console;verbosity=normal"
```

All 16 passed at HEAD, and the 7 of them that cover `NativeSet` alone (`Name=StreamValues|Name=ListLibrary|Name=ContainerValueOwnershipTest`) also passed against a prototype carrying edits one and two. Name the filter you used in the handoff.

## Migration note

The behaviour of a D4 operator changes, so this needs an entry in `docs/migration-notes/d4-values.md` - the page that owns lists and stream-backed values, 2,080 of its 4,000 words used on 2026-12-08. One entry covering all of it: `Distinct` over a list of pictures or documents now removes the duplicates where it returned them; over a list of rows, of lists or of tables it now returns a result where it failed with an internal error naming a .NET type; and a list with two or more nil elements no longer fails, with every nil kept. `Look for`: `Distinct`, `Binary`, `Graphic`. Run `python tools/docs-migration-notes/check_notes.py` afterwards.

No architecture page needs text: the explanation belongs in comments at the two sites. If you judge otherwise, `docs/architecture/value-lifetime.md` is the page that owns this subject and had 1,424 of its 1,500 words used on 2026-12-08, while `docs/architecture/operand-ownership.md` was at exactly 1,500 and has no room at all.

## TODO

- Fix the hash in `NativeSetEqualityComparer.GetHashCode`, with the `using Alphora.Dataphor.DAE.Streams;` it needs, replacing the existing `NOTE:` that records the defect with the two `NOTE:`s described above - the quadratic-cost tripwire and the custom-equality limit.
- Release the set's elements with `DataValue.DisposeValue`, and say in `NativeSet` what representation the set holds and why.
- Make `ValueManager.EvaluateEqualitySort` answer false rather than throwing when the comparison is nil, with the `NOTE:` covering `NativeRowMap`.
- Tighten the `Distinct` block in `StreamValues.d4` to an exact count, rewrite its comment paragraph, and add the nil case.
- Add `Distinct` coverage to `ListLibrary.d4` for rows, lists, tables, inline scalars and nils.
- Add the `docs/migration-notes/d4-values.md` entry and run `python tools/docs-migration-notes/check_notes.py`.
- Build, run the targeted filter above, and say in the handoff what you ran, whether the list-of-tables case behaves, whether you confirmed the `NativeRowMap` sibling, and that the nil answer is a behaviour judgement for review to weigh.
