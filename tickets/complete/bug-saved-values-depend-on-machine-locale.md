description: Dataphor used to write dates and decimal numbers into the files it saves using the conventions of whichever country the machine was set to, so a file saved in one country could be read as a different date in another, or refuse to be read. It now writes one form everywhere and reads that form only, reporting anything else instead of guessing.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/engine/Base/ReflectionUtility.cs, src/engine/Base/ProperFraction.cs, src/engine/Base/BaseException.cs, src/engine/Base/BaseException.resx, src/engine/Base/BOP/Serializer.cs, src/engine/Base/BOP/Deserializer.cs, src/client/Frontend.Client/SetPropertyAction.cs, tests/Common.Tests/PersistedValueCultureTest.cs, tests/UI.Tests/FormDocumentRoundTripTest.cs, docs/migration-notes/forms-and-the-windows-client.md, docs/migration-notes/forms-and-the-windows-client/drawing-at-the-real-resolution.md, docs/migration-notes/extensions-engine.md, docs/architecture/frontend.md, tools/docs-migration-notes/pages.tsv
----
Decided `owner, 2026-12-17`: *"we do not care about being able to upgrade an existing server and especially not an existing catalog."* Write the fixed form exactly as proposed, and **read strictly** - the fixed form only, and an error naming the value and the regional setting for anything else, because the fallback to the machine's own form existed only so that files an older build wrote on an existing deployment keep reading, which is no longer a requirement.

## What landed

Everything a file BOP writes holds - form documents, form customizations, `Aliases.config`, `ServerConfigurations.config`, the development environment's settings - and the form theme stored in the catalog goes through one pair of functions, `ReflectionUtility.ValueToString` and `ReflectionUtility.StringToValue`, and both used to convert through the machine's regional settings.

**Writing.** A date is written `2026-12-01`, a date-and-time `2026-12-01T13:45:30.1234567`, and everything else through the invariant culture. ISO 8601 rather than the invariant culture's own `12/01/2026 13:45:30`, because that is the form the documents already hold, it is the only form every machine reads back as the same instant, and it keeps the seconds and the fraction of a second that the short pattern this replaced discarded on every machine. `DateTime.MinValue` keeps its old spelling, the empty string, because that is how an absent date looks in every file already written.

**Reading.** A date is matched against three exact patterns under the invariant culture and anything else raises `BaseException` code **100134**, naming the value, the type and the machine's regional setting; every other type is read through the invariant culture, and a parse failure raises the same error. The exact-pattern match rather than the invariant culture's own date converter is the subtle part and is the thing to keep: that converter *accepts* `01.12.2026` and reads it as the 12th of January, so "try the invariant converter, error if it fails" would still silently misread the exact text this ticket was filed about.

**Reach.** `Serializer.ReferenceToString` and `Deserializer.AttributeToValue` convert through the invariant culture too, so the rule is "nothing BOP persists is converted by the machine's regional settings" rather than "nothing it persists happens to be affected yet".

## Review findings

Reviewed against the implement commit `ticket(implement): bug-saved-values-depend-on-machine-locale`, read before its handoff. Two defects, two documentation inaccuracies, one tripwire, one arm appended to an existing ticket. No new ticket was filed: every finding was either fixed here or already has one.

### Fixed in this pass - a regression the change introduced

**`ReflectionUtility.SetInstanceMember` is not a persistence path, and reading its text strictly broke a shipped feature.** Its one caller is `SetPropertyAction.InternalExecute` (`src/client/Frontend.Client/SetPropertyAction.cs:135`), the `setpropertyaction` node an application's form document declares: it hands over a *live data field's* text, `_source.DataView.Fields[...].AsString`. The engine renders that text in the machine's own settings and in no fixed form at all - a date-and-time as `ToString("G")`, a date as `ToString("d")` and a decimal as `ToString()` with no culture (the accessor nodes in `src/engine/DAE/Runtime.Instructions/NativeAccessorNodes.cs:280,410,449`). After the change that text was read as persisted text, so a `setpropertyaction` pushing a date column into a `DateTime` member raised error 100134 **on every machine**, not only on a comma-decimal one, and one pushing a decimal column into a `decimal`, `float` or `double` member raised it wherever the decimal separator is a comma. `SetInstanceMember` now converts in the machine's settings again, as it did before, with the reason at the site; `StringToValue` is untouched and remains the persistence contract. The repository's own content did not catch it because every shipped `setpropertyaction` node targets a `string` member.

**`ProperFractionConverter` ignored its culture argument and read the text a character short** (`src/engine/Base/ProperFraction.cs:84`). `ProperFraction` is a struct, so BOP would persist one through exactly the pair this ticket fixed - and its converter called `Convert.ToString` and `Convert.ToDecimal` with no provider, so the value would have been written in the machine's settings regardless, which is the rule this ticket establishes. The same two lines dropped the first character of the text on the branch that reads a plain fraction as well as on the one that reads a percentage, so `0.5` was read as `.5` and came out right by luck while `0` and `1` threw `FormatException`. Both fixed; a defect with a local, obvious fix, met along the way. Nothing in the product persists a `ProperFraction` today - `FixedSizeCache.Cutoff` is the type's only member anywhere - so this is dormant, which is why it is a fix here rather than a ticket.

### Fixed in this pass - documentation

- **The migration-notes entry claimed all 52 form documents round-trip byte for byte.** They do not: 16 of the 52 are recorded in `FormDocumentRoundTripTest` as not coming back unchanged, for reasons that have nothing to do with regional settings (an unused namespace declaration the serializer drops, and the like). The entry now says what is true - no document is written back differently *because of this*, and the two whose only recorded difference was a date now round-trip clean.
- **The entry's `Look for` cell named `startdate` but not `minimumvalue` or `maximumvalue`.** Measured against `tests/goldens/form-document-settings.txt`, the inventory of every setting a form document can carry: the culture-sensitive ones are `startdate` on the two schedule elements (a `DateTime`), `minimumvalue` and `maximumvalue` on `numerictextbox` (a `decimal`), and `keyboardshortcut` on the two schedule verbs (a keyboard gesture, which its converter renders without consulting the culture). The two decimal ones are now in the cell, which is the literal an affected application would contain.

### Recorded as a tripwire, not a ticket

**A `setpropertyaction` whose `value` is a literal in the document is still converted in the machine's settings**, so a `value="1.5"` against a decimal member fails on a comma-decimal machine - text out of a document is now written in the one fixed form, and this one arm reads it in the machine's. It is not a regression: it behaved identically before this ticket and in 3.1. Telling the two arms apart is a few lines, but it changes what a form already written does on a machine that is not the one it was authored on, so it wants its own ruling rather than a reviewer's edit. `NOTE:` at the site in `SetPropertyAction.InternalExecute`, with the condition that should raise it.

### Appended to an existing ticket rather than filed

**The child-page table in `tools/docs-migration-notes/README.md` carries 14 rows for the 23 child pages on disk.** This is the class `debt-the-migration-notes-checker-does-not-check-what-the-guide-promises` in `backlog/` already names - a list recorded in prose about something a tool in this repository already measures, drifting silently - at the same site, so it went in as an arm of that ticket with the nine missing pages named. The three listings that *are* gated (`docs/migration-notes.md`, `docs/README.md`, `pages.tsv`) are all correct, which is why the drift is invisible. The table was left alone rather than given the one row for the child this ticket created: nine missing rows is a table nobody maintains, not a row somebody forgot.

### Checked and found sound

- **The error path.** A value the strict reader refuses lands in `Deserializer.Errors` for that attribute and is added to `UnreadContent`, so the element keeps a fresh instance's value *and* a later save writes the document's original text back rather than dropping it (`Deserializer.cs:433`). The theme read out of the catalog is the same: its errors go to the same list, and `Session.SetApplication`'s `finally` guarantees a theme either way. The handoff's account of the blast radius is accurate.
- **The carve-outs.** `DateTime.MinValue` writes as the empty string and reads back from it; a nullable date is unwrapped on the read side and boxes as a `DateTime` on the write side, so the two sides agree; `DateTime.MaxValue` and a date-and-time with no fractional second both round-trip, the `.FFFFFFF` section of the pattern being optional on the parse, which the fixture pins.
- **The `catch` filter.** `FormatException || ArgumentException`, with `NotSupportedException` and `OverflowException` left to propagate, matches what the converters actually raise, and neither of the two left out is a regional-settings failure. Both propagated before the change as well, so nothing's blast radius grew.
- **What `ReferenceToString` actually reaches.** `Persistence.GetTypeConverter` reads the `[TypeConverter]` attribute of the member's *type*, not of the member, so the many member-level `NodeReferenceConverter` and `ColumnNameConverter` attributes in the Windows renderer - which the handoff names - are never consulted by BOP; they are for the designer's property grid. The only type-level one a form document reaches is `System.Windows.Input.KeyGesture`, whose converter renders a gesture without consulting the culture. So the handoff's conclusion holds - the change to those two call sites alters no file - even though its reasoning named the wrong converters.
- **The configuration files.** `Alias`, `AliasManager`, `SessionInfo` and `ServerConfiguration` hold no member of a culture-sensitive type, so `Aliases.config` and `ServerConfigurations.config` cannot contain an affected value, whatever the entry's catch-all advice says to look for.
- **The two test edits.** Removing the two schedule documents from the recorded-difference table is correct and could not have been skipped: the fixture asserts its table both ways, so a document that starts round-tripping cleanly fails its own case.

### Empty, and why

- **No new ticket.** Both defects found have a local fix and took one; the one conditional concern is a tripwire by the rules; the one class-level drift already has a ticket on the board. Nothing else cleared the filing bar, and nothing was parked for later.
- **Nothing routed to `blocked/`.** The one compatibility surface this ticket changes already carries the owner's ruling, and nothing found since needs a second one.
- **No tests cut.** The three the implement stage wrote each pin a different piece of the contract - the text in five regional settings, the strict refusal, and the empty-string carve-out - and none restates the implementation or verifies a mock.

## Tests

| Test | What it verifies |
|---|---|
| `PersistedValueCultureTest.ValueTextIsTheSameInEveryRegionalSetting` | Over `de-DE`, `th-TH`, `en-US`, `sv-SE` and `fa-IR`: the exact text written for a date, a date-and-time, a date-and-time with a fractional second, a `decimal`, a `float` and a `double`, and that each reads back as the value it was written from. |
| `PersistedValueCultureTest.TextInTheMachinesOwnFormIsReported` | On a German machine, `01.12.2026` for a `DateTime` and `1,5` for a `decimal` each raise error 100134 with the value and `de-DE` in the message. These are the assertions that fail if the reader is ever "simplified" to the invariant converter. |
| `PersistedValueCultureTest.AnAbsentDateIsStillTheEmptyString` | `DateTime.MinValue` still writes as the empty string and the empty string still reads back as it. |
| `PersistedValueCultureTest.TextTheEngineRenderedIsReadInTheMachinesOwnSetting` (added by the review) | The reproduction of the `SetInstanceMember` regression: a date rendered `ToString("G")` and a decimal rendered `ToString()` both reach a member, in German and in United States settings. Confirmed to fail against the implement commit, with error 100134, before the fix. |
| `PersistedValueCultureTest.AProperFractionIsConvertedByTheCultureItIsHanded` (added by the review) | The reproduction of the converter defect: a whole fraction writes `1` and reads back, and a part one writes with a dot on a comma-decimal machine. Confirmed to fail against the implement commit, with `FormatException` out of `Convert.ToDecimal("")`. |
| `FormDocumentRoundTripTest` | The two schedule documents are out of the recorded-difference table and now round-trip byte for byte. |

**Review run** - build, then one ring wider than the implement stage's set, once (about 2.5 minutes of test time):

```
dotnet build Dataphor.slnx                                                 # 0 errors
dotnet test tests/Common.Tests --no-build --filter "<the four Base fixtures>"              # 23/23
dotnet test tests/UI.Tests --no-build --filter "<the twelve document fixtures below>"      # 230/230
dotnet test tests/DAE.Server.Tests --no-build --filter "...ConveyorTest|...LibraryRegistrationCorpusTest"
                                                                           # 52 passed, 2 skipped as recorded; StatementChangeCheck 0 changed of 7,874 compared
python tools/docs-size-check/check_size.py          # 67 files, 0 over
python tools/docs-migration-notes/check_notes.py    # 367 entries on 37 pages, 0 errors
python tools/docs-link-check/check_links.py         # 4,347 links, 0 errors
python tools/path-hygiene-check/check_paths.py      # 0 findings
```

`tests/Common.Tests` is the whole of the `Base` assembly's own fixtures, which is where the change is: `PersistedValueCultureTest`, `FixedSizeCacheTest`, `ChannelHolderTest`, `PathUtilityTest`. The `UI.Tests` set is the implement stage's six fixtures - `FormDocumentRoundTripTest`, `FrontendClientSerializationTest`, `FormCustomizationSaveTest`, `FormSaveRuntimeStateTest`, `NodeTypeRegistrationTest`, `FormActivationRoundTripTest` - plus the six neighbouring document, serialization and configuration-file passes a regression would show up in: `FormDocumentNodeTreeTest`, `FormDocumentSettingsInventoryTest`, `FormDocumentScriptTest`, `FormDesignerCopyNodeTest`, `ConfigurationUtilityStartupTest`, `FrontendClientEditorAttributeTest`. `ConveyorTest` is the only pass that exercises the `Serializer`/`Deserializer` reference path, and `LibraryRegistrationCorpusTest` reads every `.d4l` in the tree through BOP.

## Not done, by design

- **Nothing was done about files already on disk.** There is no converter, no startup scan and no warning. Under the ruling there is nothing to convert: the repository's own documents are already in the fixed form, and an existing deployment's files are explicitly out of scope. The declined fallback is recorded as an accepted-tradeoff `NOTE:` at the site in `StringToValue`.
- **`DateTimeOffset` is not handled** - only `DateTime`. Nothing BOP persists uses it; a member of that type added later would be written through the invariant culture, which is machine-independent but not ISO.
- **The engine's own rendering of a value as text is unchanged.** `(1.5).AsString` in D4 still answers `1,5` on a comma-decimal machine, because the accessor nodes call `ToString()` with no culture. That is 3.1's behaviour, it is a D4 operator's semantics and so a compatibility surface, and the plan already carries it as a named risk (*Subtle runtime differences (culture and string comparison, floating-point formatting, `DateTime` parsing, sort stability)*). Changing it is a separate question for the owner, not a review edit - the `NOTE:` in `SetPropertyAction` is where a reader meets the one place the two conventions now touch.
- **`docs/architecture/frontend.md` stands at 1,467 of its 1,500 words**, so the next ticket that owes that page a sentence has to split it first. Re-measured this pass.
