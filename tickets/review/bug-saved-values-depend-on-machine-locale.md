description: Dataphor used to write dates and decimal numbers into the files it saves using the conventions of whichever country the machine was set to, so a file saved in one country could be read as a different date in another, or refuse to be read. It now writes one form everywhere and reads that form only, reporting anything else instead of guessing.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/engine/Base/ReflectionUtility.cs, src/engine/Base/BaseException.cs, src/engine/Base/BaseException.resx, src/engine/Base/BOP/Serializer.cs, src/engine/Base/BOP/Deserializer.cs, tests/Common.Tests/PersistedValueCultureTest.cs, tests/UI.Tests/FormDocumentRoundTripTest.cs, docs/migration-notes/forms-and-the-windows-client.md, docs/migration-notes/forms-and-the-windows-client/drawing-at-the-real-resolution.md, docs/architecture/frontend.md, tools/docs-migration-notes/pages.tsv
difficulty: medium
----
Decided `owner, 2026-12-17`: *"we do not care about being able to upgrade an existing server and especially not an existing catalog."* Ruling 1 - write the fixed form exactly as proposed. Ruling 2 - **read strictly**: the fixed form only, and an error naming the value and the regional setting for anything else, because the fallback to the machine's own form existed only so that files an older build wrote on an existing deployment keep reading, which is no longer a requirement. Both rulings are applied; the proposal's own code sketch had the fallback, and the reader shipped here does not.

## What changed

**`ReflectionUtility.ValueToString` / `StringToValue` (`src/engine/Base/ReflectionUtility.cs:140`).** Every file BOP writes by walking an object's properties - form documents, form customizations, `Aliases.config`, `ServerConfigurations.config`, the development environment's settings - and the form theme stored in the catalog go through this pair, and both used to convert through `CultureInfo.CurrentCulture`.

- **Writing.** A date is written `2026-12-01`, a date-and-time `2026-12-01T13:45:30.1234567`, everything else through `ConvertToInvariantString`. ISO 8601 rather than the invariant culture's own `12/01/2026 13:45:30`, as the ruling says. `DateTime.MinValue` is deliberately excluded from the ISO branch: its converter writes it as the **empty string** and reads the empty string back as `MinValue`, and writing `0001-01-01` instead would change what an absent date looks like in every file already written.
- **Reading.** A date is matched against three exact patterns (`yyyy-MM-ddTHH:mm:ss.FFFFFFF`, the same with a space, and `yyyy-MM-dd`) under the invariant culture, and anything else raises `BaseException` code **100134**, which names the value, the type and `CultureInfo.CurrentCulture.Name`. Every other type is read through `ConvertFromInvariantString`, and a parse failure raises the same error.

**Why the date is not simply handed to `ConvertFromInvariantString` - this is the subtlety worth checking.** The invariant `DateTimeConverter` **accepts** `01.12.2026` and reads it as the 12th of January (measured; it treats dot-separated dates as `MM.dd.yyyy`). So the obvious strict implementation - "try the invariant converter, error if it fails" - would still silently misread the exact text the ticket was filed about, and would never report anything. The exact-pattern match is what makes strict reading actually strict. This also means `12/01/2026 13:45:30`, the invariant converter's own output, is now **rejected** for a date; nothing this build writes produces it.

**`Serializer.ReferenceToString` (`Serializer.cs:270`) and `Deserializer.AttributeToValue` (`Deserializer.cs:199`)** now call `ConvertToInvariantString`/`ConvertFromInvariantString` on the converter they find from a `[TypeConverter]` attribute. **This changes no behaviour today** - the three registered converters (`NodeReferenceConverter`, `VersionNumberConverter`, `ExpandableObjectConverter`) are all culture-independent - and was done so the rule is "nothing BOP persists is converted by the machine's regional settings" rather than "nothing it persists happens to be affected yet".

**Documentation.** A migration-notes entry on `forms-and-the-windows-client.md`, the `planned` row that promises these formats keep their shape qualified to point at it, and one sentence added to the persistence rules in `docs/architecture/frontend.md`.

## Tests

| Test | What it verifies |
|---|---|
| `PersistedValueCultureTest.ValueTextIsTheSameInEveryRegionalSetting` (new, `tests/Common.Tests`) | Over `de-DE`, `th-TH`, `en-US`, `sv-SE` and `fa-IR`: the exact text written for a date, a date-and-time, a date-and-time with a fractional second, a `decimal`, a `float` and a `double`, and that each reads back as the value it was written from. The fractional-second case is the one that pins "the whole value survives" - the short pattern this replaced discarded seconds on every machine. |
| `PersistedValueCultureTest.TextInTheMachinesOwnFormIsReported` (new) | On a German machine, `01.12.2026` for a `DateTime` and `1,5` for a `decimal` each raise error 100134 with the value and `de-DE` in the message, instead of being read. These are the assertions the decision note asks for, and the ones that fail if the reader is ever "simplified" to the invariant converter. |
| `PersistedValueCultureTest.AnAbsentDateIsStillTheEmptyString` (new) | `DateTime.MinValue` still writes as the empty string and the empty string still reads back as it - the carve-out above, which a reader would otherwise take for an oversight. |
| `FormDocumentRoundTripTest` (edited) | The two `ProbeSchedule.dfd` / `ProbeScheduleWeek.dfd` entries, the `CultureDateVerdict` constant and the `NOTE:` above them are gone. Both documents now round-trip byte for byte, and the fixture asserts its table both ways, so the entries could not have been left in place. |

**Commands run** (all green):

```
dotnet build Dataphor.slnx
dotnet test tests/Common.Tests --no-build --filter "FullyQualifiedName~PersistedValueCultureTest"                     # 3/3
dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~FormDocumentRoundTripTest|FullyQualifiedName~FrontendClientSerializationTest|FullyQualifiedName~FormCustomizationSaveTest|FullyQualifiedName~FormSaveRuntimeStateTest|FullyQualifiedName~NodeTypeRegistrationTest|FullyQualifiedName~FormActivationRoundTripTest"   # 136/136
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~ConveyorTest"                              # 28/28
python tools/docs-size-check/check_size.py          # 67 files, 0 over
python tools/docs-migration-notes/check_notes.py    # 366 entries on 37 pages, 0 errors
python tools/docs-link-check/check_links.py         # 4346 links, 0 errors
python tools/path-hygiene-check/check_paths.py      # 0 findings
```

`ConveyorTest` was added to the targeted set because it is the only pass that exercises the `Serializer`/`Deserializer` reference-conversion path changed here (`System.LibraryReference`, `System.FileReference` and `System.LibraryDescriptor` cross the wire as this XML).

## Where to look hardest

- **The reader is strict and an error is the only outcome for anything else.** A `.dfd` written by a 3.1 build on a differently configured machine now lands in the deserializer's `Errors` list for that attribute and the element keeps its default, where it used to be read (wrongly). That is the ruling, and it is deliberate; the alternative is recorded as an accepted-tradeoff `NOTE:` at the site in `ReflectionUtility.StringToValue`.
- **The `catch` filter is `FormatException || ArgumentException`, not the three the fix ticket named.** Measured over every converter BOP reaches: a number's converter wraps a `FormatException` in an `ArgumentException`; `bool`, `Guid`, `char`, an enum and `TimeSpan` raise `FormatException`. `NotSupportedException` means the type has no string conversion at all, which is not a regional-settings problem, so it is left to propagate rather than being reported as one. Worth a second opinion on whether that is the right call for a caller that only sees the message.
- **`DateTimeOffset` is not handled** - only `DateTime`. Nothing BOP persists uses it today; a member of that type added later would be converted by `ConvertToInvariantString`, which is culture-independent but not ISO.

## Things noticed on the way, and where they are parked

- **The fix ticket says 54 form documents; there are 52.** Counted: `find libraries samples tests/libraries -path "*/Documents/*" -iname "*.dfd" | wc -l` returns 52, and `FormDocumentRoundTripTest` runs 55 cases (52 documents plus three whole-fixture checks). The ticket's own prose was internally inconsistent, saying both "all 54" and "the other 52". The migration-notes entry says 52.
- **`forms-and-the-windows-client.md` had to be split to fit the entry.** It stood at 3,599 of its 4,000 words and the entry is 398, so the three entries about drawing at the display's real resolution moved to a new child, `forms-and-the-windows-client/drawing-at-the-real-resolution.md` (916 words), leaving the parent at 3,207 with the new entry on it. One moved entry held a sibling-page link, repointed for the child's depth and re-keyed in `pages.tsv`; one entry left on the parent referred to a moved entry *by page* ("the resolution entry on this page") and gained a link, so it was re-keyed too. Both indexes list the child and `tools/docs-migration-notes/README.md` records the split.
- **`docs/architecture/frontend.md` is at 1,467 of its 1,500 words** after the sentence this ticket adds - 33 words of headroom. Not a finding, a tripwire: the next ticket that owes that page a sentence has to split it first. Recorded here rather than as a `NOTE:` because the page is itself the site.
- **The children table in `tools/docs-migration-notes/README.md` is stale and nothing gates it.** It lists 14 of the 23 child pages now on disk; `element-sizes.md` and seven others predate this ticket and have no row. The gated listings (`docs/migration-notes.md`, `docs/README.md`, `pages.tsv`) are all correct and were updated. Left alone rather than half-fixed - a `debt-` ticket to either complete the table or delete it in favour of the two indexes would be the right call if a reviewer agrees.
- **`docs/migrating-to-4.0.md`'s `nothing literal` tally was re-measured** because its own text says that list is the one thing a later entry can leave short: thirty-three hits on sixteen pages, twenty-seven whole-cell, five hybrid (this ticket's entry is the fifth) and one in an entry's prose.

## Not done, by design

- **Nothing was done about files already on disk.** There is no converter, no startup scan and no warning. Under the ruling there is nothing to convert: the repository's own documents are already in the fixed form, and an existing deployment's files are explicitly out of scope.
- **`StreamUtility.SaveDictionary` / `LoadDictionary`** (`StreamUtility.cs:199`) go through the same pair and so are fixed by it; no separate test was added, because the behaviour is the pair's and is covered at that layer.
