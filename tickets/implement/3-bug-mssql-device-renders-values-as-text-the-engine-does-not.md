description: For a table held in a SQL Server database, Dataphor turns an amount of money, a yes/no value and a unique identifier into text differently than it does for a table it holds itself - no currency symbol on the amount, a capital letter on the yes/no, and a reading of the identifier that fails outright.
prereq: bug-mssql-device-counts-bytes-where-d4-counts-characters
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/goldens/devices/MSSQL/Query.Extend.Time.sql, tests/goldens/devices/MSSQL/Query.Extend.Guid.sql, src/engine/DAE/Runtime.Instructions/NativeAccessorNodes.cs
difficulty: medium
repro: verified
----
## Four maps, one site, one kind of defect

A D4 operator means one thing, and a device that holds the table is not entitled to its own answer for it. `libraries/MSSQLDevice/Source/SystemCatalog.d4` has four maps that give one anyway. All four are in that one file, all four are measured below, and all four need the same shape of test, which is why they are one ticket.

`bug-mssql-device-time-renders-as-wrong-text` corrected the five date and time maps of this same set on 2026-12-10; these four are what was left, three of them found while the PostgreSQL device's equivalents were being fixed and one found by hand on 2026-12-11.

### `System.ToString(System.Money)` - line 653

Measured 2026-12-11. The map is `class "MSSQLDevice.MSSQLToString"`, which emits `Convert(varchar, <column>)`:

```
sqlcmd -S "(localdb)\MSSQLLocalDB" -E -Q "select convert(varchar, cast(98.60 as money)), convert(varchar, cast(-1.00 as money)), convert(varchar, cast(1000.50 as money)), convert(varchar, cast(0.128 as money));"
98.60    -1.00    1000.50    0.13
```

The engine's `ToString(Money)` is `decimal.ToString("C")`, so it answers `$98.60`, `($1.00)`, `$1,000.50`, `$0.13`.

**`System.Money.ReadAsString(System.Money)` at line 109 is correct and must not be changed.** The engine's accessor is `decimal.ToString("F")` (`MoneyAsStringReadAccessorNode`, `src/engine/DAE/Runtime.Instructions/NativeAccessorNodes.cs`), which is `98.60` - exactly what `Convert(varchar, …)` gives. The two maps differ on purpose, and the PostgreSQL device's `SystemCatalog.d4` already carries a comment saying so; mirror it here so the next reader does not "fix" the pair into agreement.

The corpus will not catch this. Check 996's own recorded expectation is `0.01` and `-1.00`, which is what the device returns, so **the check passes while the device is wrong**. The engine is the oracle here, not the corpus; whether that expectation should change is `tickets/blocked/device-corpus-expectations-the-engine-contradicts`'.

### `System.ToString(System.Boolean)` - line 656

Measured 2026-12-11, by writing a `Boolean` column to a table on the device and comparing `ToString` over it with `ToString` over the same value as a literal:

| | the device answers | the engine answers |
|---|---|---|
| `ToString(true)` | `True` | `true` |
| `ToString(false)` | `False` | `false` |

The map is `class "SQLDevice.SQLBooleanToString"`. Note that `System.Boolean.ReadAsString` is **commented out** at line 61, so the engine answers that one, and it agrees (`true`) - the same split as `Money` above, and the same reason not to touch the half that is right. No corpus check covers either, which is why nothing caught this.

Mind the blast radius on this one: `SQLDevice.SQLBooleanToString` lives in the shared `SQLDevice` library, so changing the class changes both SQL devices. Check what the PostgreSQL device does with the same class before choosing between changing the class and replacing this device's map with a `Storage.TranslationString`.

### `System.Guid.ReadValue(System.Guid)` - line 219

Check 227 records the engine's own complaint: *Unable to cast object of type 'System.Guid' to type 'System.String'.* The map is `class "SQLDevice.SQLScalarReadAccessor"`, which hands the column back uncast, so the driver returns a `System.Guid` where the engine's accessor returns the text of one. The engine's three `Guid`-to-text nodes all call `Guid.ToString()` (`SystemGuidReadAccessorNode` and `GuidAsStringReadAccessorNode` in `NativeAccessorNodes.cs`, `GuidToStringNode` in `ConversionNodes.cs`), so the answer is `1d00f663-1111-2222-3333-444455556666` as a `String`.

The identical defect was fixed on the PostgreSQL device by `bug-pgsql-device-guid-maps-treat-a-uuid-as-text`. Here the map wants `Convert(varchar(36), Lower({{0}}))` - which is exactly what this device's own `System.ToString(System.Guid)` already emits, and which `tests/goldens/devices/MSSQL/Query.Extend.Guid.sql` records. **The `Lower` is needed on this device and is not needed on the other**: measured on SQL Server 2016 LocalDB, T-SQL renders a `uniqueidentifier` as text in upper case (`1D00F663-…`), where PostgreSQL's `uuid` output is always lower case.

`System.Guid.AsString(System.String)` on this device is `Convert(UniqueIdentifier, {{0}})` and is right; the three maps that go the other way, which were defects on PostgreSQL, are not defects here, because T-SQL converts a character string to a `uniqueidentifier` implicitly and PostgreSQL does not. The golden's `GS` and `GW` columns show the selector and the write accessor emitting the character column uncast, which works for that reason alone - a reader of that file should not take it for a second defect.

### `System.NameFromGuid(System.Guid)` - line 222

The map is `Storage.TranslationString = "Replace(Lower({{0}}), '-', '_')"`, which returns `1d00f663_1111_2222_3333_444455556666`. The engine's `Schema.Object.NameFromGuid` prefixes every name it makes with `Object_`; it is four lines long and has no branch. So the device answers one name and the engine another for the same call.

Check 717 **passes** on this device, because its recorded expectation (`12345678_91ab_cdef_abcd_0123456789ab`) agrees with the device rather than with the engine. Same situation as `ToString(Money)`: read the engine. The expectation belongs to `device-corpus-expectations-the-engine-contradicts`; the map belongs here, because a device does not get its own answer for an operator the engine defines.

## One decision the implementer has to make, not re-litigate

Rendering an amount the way `decimal.ToString("C")` does needs a currency symbol, a thousands separator and a parenthesised negative. `Convert(varchar, money, 1)` gives `98.60` with grouping but no symbol and a plain minus. `FORMAT(<value>, 'C', 'en-US')` gives the engine's text exactly, and **it arrived in SQL Server 2012, well below the supported minimum of SQL Server 2022** (plan decisions D15 and Q12), so using it is allowed by a decision already taken rather than a new one. The caution that comes with it is real though: these maps are registered outside the script's own version branches, and the comment above `System.ToString(System.DateTime)` (around line 645) records the same constraint for the date maps, which were hand-built instead. Either route is acceptable - say which you took and why in the entry, and do not change `ReadAsString`.

The culture question is already settled by precedent: the engine renders in the culture the process runs in, the date maps spell the en-US ordering and the English AM and PM, and those maps carry a note saying the two agree only while that is the culture. Do the same here rather than inventing a different answer.

## Tests owed

- **Extend `LiveDeviceTest.EveryRenderingMapReturnsTheTextTheEngineReturns` to cover `Money` and `Boolean`.** It already writes a device table and, for each of `ReadAsString` and `ToString` over `Date`, `Time` and `DateTime`, compares the device's answer with the same operator applied to the same value as a literal - the engine's own accessor. Add a `Money` column and a `Boolean` column and the values that tell the cases apart: a negative amount, an amount over a thousand, an amount that rounds, and both truth values. `LivePGSQLDeviceTest`'s sibling case already covers all eight of its maps and is the model.
- **Add `LiveDeviceTest.EveryGuidMapAnswersWhatTheEngineAnswers`**, the sibling of the PostgreSQL case of the same name, covering all six `Guid` maps and reading each expectation from the engine at run time - which is what makes it sound while check 717's expectation is unruled.
- **Regenerate the goldens the maps change.** `tests/goldens/devices/MSSQL/Query.Extend.Time.sql` records the two `Money` maps in its `RM` and `TM` columns and `Query.Extend.Guid.sql` records all six `Guid` maps; a `Boolean` rendering may need a column adding to one of the extend cases so that the live case has a golden behind it. `DATAPHOR_UPDATE_DEVICE_GOLDENS=1` rewrites them and fails the run anyway, by design.

## TODO

- Measure the before state by hand so the after is a comparison: drive the engine over a copied `Libraries` folder against LocalDB and reproduce the four tables above.
- Correct `System.ToString(System.Money)` (line 653), `System.ToString(System.Boolean)` (656), `System.Guid.ReadValue` (219) and `System.NameFromGuid` (222). Leave `System.Money.ReadAsString` (109), the commented-out `System.Boolean.ReadAsString` (61), `System.ToString(System.Guid)` and `System.Guid.AsString` exactly as they are.
- For the `Boolean` map, check what `SQLDevice.SQLBooleanToString` does for the PostgreSQL device before changing the shared class; prefer a map change on this device if the other one is right.
- Put a comment at each pair that now differs on purpose (`Money`, and `Boolean` if its two halves end up differing) saying why, so the pair is not "tidied" later.
- Extend the rendering case, add the `Guid` case, regenerate the goldens.
- Add a migration note for each map an application can see: text an application reads back for a Money, a Boolean or a Guid column on a SQL Server device changes. `Look for` can name the operator spellings (`ToString(`, `NameFromGuid(`) together with a device-held table of that type. Run `python tools/docs-migration-notes/check_notes.py` after.
- Re-measure the corpus: 227 should pass, and 717 and 996 should start failing, which is correct and is `device-corpus-expectations-the-engine-contradicts`' to rule on. Record both in `LiveDeviceTest.KnownFailureFamilies` with that ticket named as the owner, and say so in the handoff.
- Targeted tests: `LiveDeviceTest`, `MSSQLDeviceTranslationGoldenTests`, `DeviceTranslationGoldenTests`, and `LivePGSQLDeviceTest` if the shared `SQLBooleanToString` class changes. Name the filters in the handoff.
