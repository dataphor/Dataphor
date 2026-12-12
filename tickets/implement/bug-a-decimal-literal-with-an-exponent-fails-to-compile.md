description: Writing a large or small number in scientific notation works in a Dataphor script until you say it is an exact decimal, at which point the script will not compile at all - the language accepts the notation and then refuses to read it.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Language/Lexer.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Lexer.d4
difficulty: easy
repro: verified
----
## What is wrong

D4's scanner accepts scientific notation in a numeric literal: `src/engine/DAE/Language/Lexer.cs` has a case for `e`/`E` in its number scan that sets the token type to `Float`, takes an optional sign and keeps scanning digits, and the `d`/`D` case after it turns the token into a `Decimal`. So `1e18d` is a token the scanner builds on purpose. The conversion then refuses it: `Lexer.AsDecimal` parses with `NumberStyles.AllowDecimalPoint` alone, which does not allow an exponent, so the parse throws and the script does not compile.

Measured 2026-12-11 at commit `07b16ee5` with the built runner (`dataphor.exe d4 eval --in-process`):

| Expression | Result |
|---|---|
| `1e18` | `1000000000000000000` |
| `1.5e2` | `150` |
| `1e2f` | `100` |
| `1e18d` | *Syntax error. caused by: The input string '1e18' was not in a correct format.* |
| `1.5e2d` | *Syntax error. caused by: The input string '1.5e2' was not in a correct format.* |

So the notation works for every numeric type the scanner can produce except the one a program asks for by name. The error names the token rather than the problem, and it arrives as a syntax error at compile time, so a single such literal anywhere in a script costs the whole batch - which is how it was found: check 463 of the device-coverage corpus (`System.iMultiplication(Decimal,Decimal)`) has `1e18d` in its own insert statement and fails on it before reaching any device.

`Lexer.AsMoney` one property below carries the same narrow `NumberStyles`. It looks unreachable - the `e` case overwrites the `Money` token type with `Float`, so `$1e2` is not a money token at all - but check that rather than trusting this paragraph, and if it is unreachable say so at the site instead of leaving two properties that differ for no stated reason.

## What the fix has to decide

Two shapes, and the first is recommended:

- **Allow the exponent in the conversion** - add `NumberStyles.AllowExponent` to `AsDecimal`. The scanner already decided the literal is well formed, `1e18` already works as a `Float`, and `1e18d` is the natural way to write a large exact decimal. This is the smaller change and the one that makes the language consistent with itself.
- **Reject the `d` suffix after an exponent in the scanner**, so the error is a lexer error that names the real rule. Only worth doing if the owner's view is that an exact decimal may not be written in scientific notation - which nothing in the reference documentation says, and which would still want a better message than the one above.

Either way, two things to check: that a literal whose exponent puts it outside `Decimal`'s range (`1e40d`) raises a lexer error rather than an unhandled `OverflowException` from `Decimal.Parse`, and that a negative exponent (`1e-18d`) round-trips, since the scanner takes the sign.

## TODO

- Decide between the two shapes above - the first unless there is a reason not to - and make the change in `src/engine/DAE/Language/Lexer.cs`.
- Check `AsMoney` for the same narrowness and either fix it or record at the site why it cannot be reached.
- Add the reproduction to `tests/libraries/TestFramework.Coverage.Scripts/Documents/Lexer.d4`, which is the lowest layer that shows this and already passes (`tests/DAE.Server.Tests/coverage-manifest.json` has it as `pass`): one assertion that `1e18d` equals the same value written out in full, with the negative-exponent and out-of-range forms beside it. Before the fix the script does not compile, which is the reproduction.
- Run that script (`dotnet test tests/DAE.Server.Tests --no-build --filter "Name=Lexer"`) and the `DecimalLibrary` and `Conversions` scripts, which are the neighbouring coverage of the same values.
- No migration-notes entry is owed if the change only makes a literal the scanner already accepted compile: nothing an application contains stops working. If the owner chooses the second shape instead, that *is* a change an application could notice, and it needs an entry on `docs/migration-notes/d4-language.md` with `e` notation and `d` named in its `Look for` cell.
