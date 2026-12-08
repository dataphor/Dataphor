description: Saving a form, or any other file the product writes this way, puts dates and decimal numbers in the format of whichever country the machine is set to. A file saved in one country can then be read as a different date in another, or refuse to be read at all.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/engine/Base/ReflectionUtility.cs, src/engine/Base/BOP/Serializer.cs, src/engine/Base/BOP/Deserializer.cs, src/engine/Base/BOP/Settings.cs, src/engine/Base/StreamUtility.cs, tests/UI.Tests/FormDocumentRoundTripTest.cs
difficulty: medium
repro: verified
severity: wrong-result
likelihood: unusual
tradeoffs: Writing these values in one fixed format changes the text of every date and decimal in every file the product saves, and a file already written on a machine set to another country would stop being readable unless the reading side keeps a fallback — and in a deployment where every machine is set to the same country none of this has ever mattered.
----
## What happens

The product writes several kinds of file by walking an object's properties and turning each value into text: form documents, form customizations, the development environment's own settings, the client's saved connection aliases, and the server's instance configuration. The conversion in both directions is two functions:

```
ReflectionUtility.ValueToString(value, type)   // TypeDescriptor.GetConverter(type).ConvertToString(value)
ReflectionUtility.StringToValue(text, type)    // TypeDescriptor.GetConverter(type).ConvertFromString(text)
```

Both overloads used are the ones that format and parse in **the machine's current culture**. For most values that makes no difference — a string is a string, `True` is `True`, an integer is an integer — but for dates, decimals and floating-point numbers the text depends on where the machine thinks it is.

Verified on 2026-11-30 by `FormDocumentRoundTripTest` (`tests/UI.Tests`), which puts every form document in the repository through the visual designer's save path. Two documents hold a date:

```
tests/libraries/TestFramework.Controls/Documents/ProbeSchedule.dfd      startdate="2026-12-01"
tests/libraries/TestFramework.Controls/Documents/ProbeScheduleWeek.dfd  startdate="2026-12-01"
```

A save on a machine set to the United States writes `startdate="12/1/2026"`. Same date, different text. On a machine set to Germany the same save writes `01.12.2026`; on one set to Sweden, `2026-12-01`.

The harm is between machines. Open the German-written form on the American machine and the parse fails, the setting is reported as an error and dropped, and the schedule opens on whatever date the element defaults to. Where two countries' formats are both readable but mean different things — `03.04.2026` against `04/03/2026` — a form can come back with a date three weeks out with nothing reported at all. Decimal and floating-point settings have the same problem through the decimal separator: `1.5` written in Germany is `1,5`, which an American machine reads as fifteen.

Nothing in the repository's own content is currently wrong: every value on disk is in a form the English-speaking cultures read correctly. The defect is what a *save* does to it.

## Scope

The two functions have exactly these callers, measured on 2026-11-30 by searching every `.cs` under `src` for their names:

- `BOP.Serializer` and `BOP.Deserializer` — every document the Basic Object Persistence mechanism writes or reads. Form documents and form customizations are the ones an application ships; the client's connection aliases and the server's instance configuration go through the same path.
- `BOP.Settings` — the development environment's saved settings.
- `StreamUtility`'s dictionary save and load.

So this is not a form-document problem with a form-document fix; it is one conversion pair shared by everything the product persists this way.

## What the fix has to decide

Writing in a single fixed, country-independent format is the only way a file written on one machine can be read on another, and it is what a file format should have done from the start. The two questions a maintainer has to settle:

- **Reading.** A file already written on a machine set to another country holds text the fixed format does not accept. Reading can try the fixed format first and the machine's own culture second, which recovers those files, at the cost of a reader that is no longer strictly defined. Or reading can be strict, and such files report an error on the setting instead of silently misreading it.
- **The file format itself.** The `.dfd`, `.dfdx` and `.dnt` formats are declared compatibility surfaces. Changing the text a date is written as changes what a tool reading those files sees, and anything outside this repository that parses them with a country-specific reader would be affected. Changing it is still almost certainly right, but it is a format change and needs saying out loud — which means the owner answers it, not the ticket that implements the fix: whoever promotes this writes the format question up for a decision before any code changes, rather than deciding it along the way.

## What happens if we do nothing

A deployment where every machine is set to the same country never notices. One where they are not can lose a date or a decimal in a form the moment anybody opens and saves it in the designer, with no error shown — and the same applies to the server's instance configuration if it is ever edited on a differently configured machine.

## Where this was found

`FormDocumentRoundTripTest`'s difference table records both schedule documents, verdict `CultureDateVerdict`, which names this ticket. Those two entries deliberately record only the part of the failure text that does not depend on the machine's culture; the comment above them explains why, and notes that on a machine whose culture writes a date the way the document does, the difference disappears and the entry fails — which is itself the finding.
