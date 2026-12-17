description: Dataphor writes dates and decimal numbers into the files it saves using the conventions of whichever country the machine is set to, so a file saved in one country can be read as a different date in another, or refuse to be read at all. The fix changes the text that appears inside saved form documents, which is a published file format, so the change needs approving before it is made.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/engine/Base/ReflectionUtility.cs, src/engine/Base/BOP/Serializer.cs, src/engine/Base/BOP/Deserializer.cs, src/engine/Base/BOP/Settings.cs, src/engine/Base/StreamUtility.cs, tests/UI.Tests/FormDocumentRoundTripTest.cs, docs/migration-notes/forms-and-the-windows-client.md, docs/architecture/frontend.md
difficulty: medium
repro: verified
decision: other
decision-note: Owner, 2026-12-17: "we do not care about being able to upgrade an existing server and especially not an existing catalog." Ruling 1: yes, write the fixed form exactly as proposed. Ruling 2: read strictly - the fixed form only, and an error naming the value and the setting for anything else - because the fallback to the machine's regional setting existed only so files an older build wrote on an existing deployment keep reading, which is no longer a requirement. The characterization test asserts that 01.12.2026 and 1,5 are reported as errors on a German machine instead of read; the "planned" row in the forms migration notes is qualified rather than kept as a promise.
----
**Blocked category: a declared compatibility surface has to change, and the ruling is the owner's.** The form document (`.dfd`), the form customization (`.dfdx`) and the node type table (`.dnt`) are formats the migration notes promise to keep ([forms-and-the-windows-client.md](../../docs/migration-notes/forms-and-the-windows-client.md), the `planned` row: *"Form documents (`.dfd`, `.dfdx`), node type tables (`.dnt`) and library files (`.d4l`) keep their formats"*). The fix changes the text a date and a decimal number are written as inside those files, which is a change to that promise however small it turns out to be in practice.

**What unblocks this: two rulings.**

- **Ruling 1 — writing.** May the writer stop following the machine's regional setting and always write a date and a number the same way, everywhere? The recommendation is yes, in the exact form set out under *The proposal* below, which was prototyped and measured: **every one of the 54 form documents in the repository comes back from a save unchanged, byte for byte** — including the two that fail today.
- **Ruling 2 — reading.** When the reader meets text that is *not* in that fixed form — a file an older build wrote on a machine set to Germany, say — should it fall back to reading the text the way that machine would, or report an error? The recommendation is to fall back, because it is the only option under which a deployment's existing files go on reading correctly on the machines that wrote them.

Everything below is evidence and a proposed answer. No further investigation is needed first: the fix was written, built and run, and the tree is back as it was.

## The one sentence of background

Several kinds of file are written by walking an object's properties and turning each value into text — form documents, form customizations, the development environment's settings, the client's saved connection aliases, the server's instance configuration — and the two functions that do the turning, `ReflectionUtility.ValueToString` and `ReflectionUtility.StringToValue` (`src/engine/Base/ReflectionUtility.cs:140`), both use **the machine's regional setting**: the country and language Windows is set to, which decides whether the first of December 2026 is written `12/1/2026` or `01.12.2026` or `2026-12-01`, and whether one and a half is `1.5` or `1,5`.

## What goes wrong, measured

Measured on 2026-12-09 at commit `615960b6`, by driving the .NET type converters these two functions call directly, over fifteen regional settings (a throwaway console program; nothing kept).

**Writing.** The same date and the same number come out as different text on different machines:

| Machine set to | A date-only value | One and a half |
|---|---|---|
| United States | `12/1/2026` | `1.5` |
| United Kingdom | `01/12/2026` | `1.5` |
| Germany, Poland | `01.12.2026` | `1,5` |
| France | `01/12/2026` | `1,5` |
| Sweden, Lithuania | `2026-12-01` | `1,5` |
| Japan | `2026/12/01` | `1.5` |
| Hungary | `2026. 12. 01.` | `1,5` |
| Thailand | `1/12/2569` | `1.5` |
| Saudi Arabia | a Hijri date, `1448` for the year | `1` and `5` around an Arabic decimal separator |

Two machines then disagree about what a file says. The silent cases are the dangerous ones: `01.12.2026` written in Germany is read in the United States as the 12th of January, and `04/03/2026` written in the United States is read in Germany as the 3rd of April — a date months out, with nothing reported. The loud cases drop the value instead: `1,5` written in Germany is refused outright in the United States, so the setting is reported as an error and the form opens on whatever the element defaults to.

**Writing also loses part of the value today.** A date-and-time value is written through the machine's *short* time pattern, which has no seconds in it: `01.12.2026 13:45` for 13:45:30. Seconds and fractions of a second are discarded on every machine, in every regional setting. The fixed form proposed below keeps them.

**Reading is already wrong on some machines, with no save involved.** The two schedule documents in the test libraries hold `startdate="2026-12-01"`. Read on a machine set to Thailand that text comes back as the year **1483**; set to Iran, as **2648-02-20**; set to Saudi Arabia it is refused outright. Those machines cannot correctly open a form the repository ships, today, because the reader asks the regional setting what `2026-12-01` means and a non-Gregorian calendar answers differently. So this is not only "what a save does to a file" as the fix ticket had it — the reader needs the same treatment, and the proposal below fixes both halves at one site.

## What is *not* affected (measured, so the blast radius is bounded)

- **Most values are the same text in every regional setting:** whole numbers, `True`/`False`, single characters, text, globally unique identifiers, the names of enumerated choices, and time spans. Only dates, date-and-times, and the three fractional number types (`decimal`, `double`, `float`) differ.
- **Library files (`.d4l`) are unaffected.** They hold text, flags and a version number, and the version number has a converter of its own (`VersionNumberConverter`, `src/engine/DAE/Runtime.Data/VersionNumber.cs:294`) that parses and prints `a.b.c.d` without consulting the regional setting.
- **Values travelling between client and server are unaffected.** Three D4 types cross as this same XML (`BOPObjectConveyor`, `src/engine/DAE/Streams/Conveyor.cs:467`): `System.LibraryReference`, `System.FileReference` and `System.LibraryDescriptor`. Every member of those three is text, a flag or a version number.
- **The repository's own content is in no way wrong on disk.** Its only fractional numbers are `minimumvalue="0"` in two sample documents, which is `0` everywhere.

One extra surface *is* affected and is worth naming because it is data in a database rather than a file: a form **theme** is stored in the catalog as this same XML and read back at `src/windows/Frontend.Client.Windows/Session.cs:390`, and `GradiantTheme.Angle` is a `float` (`Theme.cs:54`). A theme written `angle="45.5"` is refused on a machine whose regional setting uses a comma. The proposal's reader fixes that too.

## The proposal

One change, at the one site both halves share. Write in a fixed form that does not depend on the machine; read that fixed form first and fall back to the machine's regional setting for anything else.

```csharp
private static readonly string[] _dateTimeFormats =
{
    "yyyy-MM-ddTHH:mm:ss.FFFFFFF",
    "yyyy-MM-dd HH:mm:ss.FFFFFFF",
    "yyyy-MM-dd"
};

public static object StringToValue(string value, Type type)
{
    var underlying = Nullable.GetUnderlyingType(type) ?? type;
    DateTime parsed;
    if
    (
        (underlying == typeof(DateTime)) && !String.IsNullOrEmpty(value)
            && DateTime.TryParseExact(value, _dateTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed)
    )
        return parsed;

    var converter = TypeDescriptor.GetConverter(type);
    try
    {
        return converter.ConvertFromInvariantString(value);
    }
    catch (Exception)        // narrow this to the parse failures; see the TODO list
    {
        return converter.ConvertFromString(value);
    }
}

public static string ValueToString(object value, Type type)
{
    if ((value is DateTime) && !DateTime.MinValue.Equals(value))
    {
        var dateTime = (DateTime)value;
        return
            dateTime.TimeOfDay == TimeSpan.Zero
                ? dateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : dateTime.ToString("yyyy-MM-ddTHH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture);
    }
    return TypeDescriptor.GetConverter(type).ConvertToInvariantString(value);
}
```

**The fixed form for a date is ISO 8601** — `2026-12-01`, or `2026-12-01T13:45:30.1230000` when there is a time — rather than whatever the framework's own country-independent converter emits, which is `12/01/2026 13:45:00`: month first, and indistinguishable at a glance from a date some other country wrote day first. Three measured reasons for ISO:

- **It is the form the documents already use,** so no file in the repository changes. Prototyped and run: all 54 form documents come back from a designer save with no difference at all, where two of them differ today. (The two that differ are recorded as failures in `FormDocumentRoundTripTest`; under the prototype they round-trip clean, and the fixture correctly fails *because* they are clean, which is what its recorded-difference table is designed to do.)
- **It is the only text every machine reads correctly.** `2026-12-01T13:45:30.1230000` was read back as that exact instant on all fifteen regional settings measured, Thailand, Iran and Saudi Arabia included, because the framework recognises the shape and uses the Gregorian calendar for it. No other candidate form managed that: `2026-12-01 13:45:30` (a space instead of the `T`) gave the year 1483 in Thailand and was refused in Saudi Arabia, and `12/01/2026 13:45:30` was read as the 12th of January in the United Kingdom, Germany, France, Poland and Türkiye. That matters for two readers: an older build of the client, and anything outside this repository that reads these files.
- **It keeps the whole value.** Seconds and fractions of a second survive, where today's writer discards them.

**Reading the fixed form first is safe**, and that was the part worth measuring rather than assuming, because reading in the wrong order would make things worse, not better. Two checks:

- **No date another country wrote can be mistaken for the fixed form.** `01.12.2026`, `12/1/2026`, `25.12.2026`, `1.12.2026`, `1/12/2569` and `1405/9/10` all fail the exact-match attempt and fall through to the machine's own reading, which is the reading that was correct for them. Had the reader instead asked the framework's country-independent converter to read first — the obvious implementation — `01.12.2026` would have been *accepted* as the 12th of January and the fallback would never have fired, so a German deployment would have started misreading its own existing files. ISO exact-match first is what avoids that.
- **No number another country wrote can be mistaken for the fixed form either.** The writer never emits a thousands separator, so a comma in the text is always a decimal comma; `1,5`, `1 234,5`, `1.234,5` and `1,234.5` are all refused by the country-independent reading and fall through. The fixed form `1.5` is accepted only where it means one and a half.

So after this change: a file written by this build reads identically everywhere, and a file written by an older build reads exactly as well as it does today — correctly on the machine that wrote it, and with the same old ambiguity across machines, which nothing can repair without knowing which country wrote the file.

## Alternatives, and why they are not the recommendation

- **Read strictly: fixed form only, error on anything else.** Cleanest definition of the format, and it does report rather than guess. But a deployment on a comma-decimal regional setting would find its existing form documents, instance configuration and connection aliases start reporting errors on values that read fine today, for no gain — the file is on the machine that wrote it, which is exactly the case the fallback handles. Rejected on that cost. (It is a one-line difference from the recommendation, so it stays easy to change later.)
- **Read the machine's way first, fixed form second.** Preserves today's reading of old files perfectly, but measured, it misreads the *new* files: `12/01/2026 13:45:30`-shaped text read in Germany, and ISO date-only text read in Thailand or Iran, come back as different dates. Rejected.
- **Use the framework's own country-independent converter for everything, with no ISO special case.** One line shorter. But it writes `12/01/2026 13:45:00` for a date-and-time, which changes the two schedule documents' text, is misread by an older client in five of the fifteen regional settings measured, and discards the fractional second. Rejected for the ISO form.
- **Record the writing machine's country in the file and read each value by it.** Repairs even the cross-machine ambiguity in old files. But it is a genuine format addition rather than a convention, it leaves every file already written without the marker, and it keeps the machine-dependent reading alive forever. Rejected as disproportionate.
- **Do nothing** — see below.

## What happens if we do nothing

A deployment where every machine has the same regional setting never notices, and that is almost certainly why this has survived twenty years. One where they differ can lose a date or a number out of a form the moment anybody opens and saves it in the designer, with nothing reported; the same applies to the server's instance configuration if it is ever edited on a differently configured machine. And a deployment on a non-Gregorian calendar cannot correctly read the dates in the forms it already has, saved or not.

## How reversible the ruling is

Very. It is one function pair in one file, with no stored state and no protocol: reverting restores today's behaviour exactly, and any file written in the meantime still reads, because the recommended reader accepts both the fixed form and the machine's. The irreversible part is only that files written while it is in force carry the fixed text — which is text the current reader already accepts in every regional setting measured but three.

## What the implementing ticket then does

Once Ruling 1 and Ruling 2 are given, the work is small and mostly already written. Promote this as an `implement/` ticket with the TODO list below (adjusted to whatever the rulings actually say).

- Make the change at `src/engine/Base/ReflectionUtility.cs:140` as set out above, and narrow the `catch (Exception)` of the prototype to the exceptions a parse failure actually raises (`FormatException`, `ArgumentException`, `NotSupportedException` — the converters wrap, so inspect what comes out rather than guessing).
- Route the two reference-type conversions in the same persistence path through the same rule: `Serializer.cs:270` and `Deserializer.cs:199` call `ConvertToString`/`ConvertFromString` on a converter found from a `[TypeConverter]` attribute, which is the machine's regional setting again. No type registered today has a representation that depends on it (`NodeReferenceConverter` converts a node's name, `VersionNumberConverter` parses `a.b.c.d`, `ExpandableObjectConverter` converts nothing to text), so this changes no behaviour now — do it so that the rule is "nothing BOP persists is converted by the machine's regional setting" rather than "nothing it persists happens to be affected yet".
- Remove the two `ProbeSchedule.dfd` and `ProbeScheduleWeek.dfd` entries from `_differences` in `tests/UI.Tests/FormDocumentRoundTripTest.cs` (and the `CultureDateVerdict` constant and the `NOTE:` comment above those entries, which exist only for them). Both documents then round-trip clean and the fixture asserts that, which is what the table is for. Measured under the prototype: with the entries still in place the fixture fails those two cases with *"is recorded as not surviving a designer save … but now round-trips unchanged"*, and the other 52 documents pass untouched.
- Add the characterization test this subsystem owes, which the corpus pass cannot give because it only ever runs in one regional setting: a fixture that sets the thread's regional setting to a comma-decimal, day-first one (Germany) and to a non-Gregorian-calendar one (Thailand), puts a date, a date-and-time with seconds and fractional seconds, and a `decimal` through `ValueToString`/`StringToValue`, and asserts both the exact text written and the value read back. Include the reading-order cases that justify the design — `01.12.2026` read on a German machine is the 1st of December, `1,5` read on a German machine is one and a half, `2026-12-01` read on a Thai machine is the year 2026 — because those are the three assertions that fail if someone later "simplifies" the function to the framework's own country-independent converter. `tests/UI.Tests` is the wrong home if the test needs no user interface; `tests/Common.Tests` holds the `Base` assembly's own tests and is where this belongs.
- Add a migration-notes entry to [docs/migration-notes/forms-and-the-windows-client.md](../../docs/migration-notes/forms-and-the-windows-client.md), and qualify the `planned` row that promises these formats keep their shape so the two statements do not contradict each other. The `Look for` cell has literals: an attribute value containing `/` or `.` where a date is expected, and `startdate`; say plainly that no file in the repository changes and that an application only notices if it has a form that was last saved on a machine whose regional setting is not the one reading it. Run `python tools/docs-migration-notes/check_notes.py` afterwards. The entry belongs on that page even though the change is in `Base`, because form documents are the surface an application has.
- Add one sentence to the persistence rules in [docs/architecture/frontend.md](../../docs/architecture/frontend.md) (the paragraph beginning *"A reader of a form document reports what it cannot read"*) saying that a persisted value's text does not depend on the machine's regional setting, and that the reader accepts the machine's form as a fallback for files older builds wrote. Run `python tools/docs-size-check/check_size.py` afterwards — that page is near its cap.
- Targeted tests for the implement stage: `dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~FormDocumentRoundTripTest|FullyQualifiedName~FrontendClientSerializationTest|FullyQualifiedName~FormCustomizationSaveTest|FullyQualifiedName~FormSaveRuntimeStateTest|FullyQualifiedName~NodeTypeRegistrationTest"` plus the new fixture. All of those passed under the prototype (10 of 10 for the last three, 52 of 54 documents, the 2 failing as described above).

Two sibling tickets touch `BOP/Serializer.cs` and `FormDocumentRoundTripTest.cs` from a different angle and neither claims this site: `debt-node-defaults-are-unchecked` and `debt-a-saved-form-is-not-checked-against-the-form-it-read`, both in `backlog/`. They can land in any order relative to this one; the only overlap is the `_differences` table, which each edits in a different place.
