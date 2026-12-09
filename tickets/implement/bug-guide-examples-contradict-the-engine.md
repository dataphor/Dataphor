description: Code examples in the published developers' guide do not work: the property and class names they use for the built-in date, time-span and error types are not the names the engine actually has, and one example passes the wrong number of arguments, so a reader who copies any of them gets an error.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/developers-guide/d4-programming-topics.md, docs/developers-guide/d4-catalog.md, docs/developers-guide/d4-comparison-with-sql.md, docs/developers-guide/realsql.md, docs/reference/system-library/types/System.Error.md, docs/reference/system-library/types/System.Graphic.md, src/engine/DAE/Schema/DataTypes.d4, src/engine/DAE/Language.RealSQL/RealSQLCompiler.cs
repro: verified
----
## What is wrong

These pages were converted from the 2007 documentation, which was written against an earlier engine and carried some plain typos of its own. Nothing in the repository checks a D4 code block in `docs/` against the engine that ships beside it, so the examples were published as they stood. Several of them do not work.

The prereq `docs-remove-old-sources` has landed, so these are ordinary Markdown files now — there is no converter to rerun.

Every claim below was **verified against the running engine**, not inferred. The method is the project's standard one (see `docs/architecture/` and the engine CLI): a probe instance over a copy of `artifacts/layout/debug/Libraries`, driven with `dataphor d4 eval --in-process`. The exact expressions and their output are in the *How each was measured* section at the end, so the implement stage can re-measure rather than re-derive.

### 1. The `DateTime` and `TimeSpan` property names are all wrong — the engine has no `Part` suffix

`docs/developers-guide/d4-programming-topics.md` names the properties of the built-in `DateTime` and `TimeSpan` representations with a `Part` suffix throughout: `YearsPart`, `MonthsPart`, `DaysPart`, `HoursPart`, `MinutesPart`, `SecondsPart`, `MillisecondsPart`. `src/engine/DAE/Schema/DataTypes.d4` names them in the singular with no suffix:

| Representation | What the page writes | What the engine defines |
|---|---|---|
| `DateTime` (6 properties) | `YearsPart` `MonthsPart` `DaysPart` `HoursPart` `MinutesPart` `SecondsPart` | `Year` `Month` `Day` `Hour` `Minute` `Second` |
| `TimeSpan` (5 properties) | `DaysPart` `HoursPart` `MinutesPart` `SecondsPart` `MillisecondsPart` | `Day` `Hour` `Minute` `Second` `Millisecond` |

Measured: `DateTime(2002, 9, 23, 7, 35, 15).Year` returns `2002`; `.YearsPart` fails with `Invalid qualifier "YearsPart"`. `TimeSpan(10, 2).Day` returns `10`; `.DaysPart` fails the same way. There are **33 occurrences of `Part`** on 32 lines of `d4-programming-topics.md`, and `docs/developers-guide/d4-catalog.md` lines 504 and 527 carry two more (`LTimeSpan.DaysPart`) in its read- and write-accessor examples.

**Do not blanket-replace `Part`.** `docs/developers-guide/implementing-data-types.md` and `docs/developers-guide/operator-mapping.md` also use `MinutesPart` and `SecondsPart`, but as the property names of *their own worked example type* `Degree`, which is free to name its properties anything. Those two pages are correct and are not in this ticket's `files:`.

### 2. The `DateTime` selector example passes an argument that does not exist

`d4-programming-topics.md` line 409 says the `DateTime` representation "has seven properties" and then lists six. Line 423's example is `DateTime(2002, 9, 23, 7, 35, 15, 0);` — seven arguments.

Measured: that exact expression fails with *Unable to resolve operator reference "DateTime" with signature "(System.Integer, …)"* for seven integers. The arities that exist are **3, 5 and 6** (`DateTime(2002, 9, 23)`, `DateTime(2002, 9, 23, 7, 35)`, `DateTime(2002, 9, 23, 7, 35, 15)`); four arguments also fails. So the example is broken twice over — a wrong count in the prose and a call that cannot resolve — and the overload list that follows it (which shows only the 5- and fewer-argument forms) is the part that is right.

`TimeSpan`'s equivalent is fine by contrast: the page's five-argument `TimeSpan(10, 2, 55, 30, 12)` works, and so do all of the 4-, 3-, 2- and 1-argument overloads the page lists.

### 3. `d4-programming-topics.md`'s own `TimeSpan` example confuses a component with a total

At lines 372-375 the page writes:

```d4
var LTimeSpan : TimeSpan := TimeSpan(10, 5);
LTimeSpan.Hours := 6;
// Equivalent selector invocation
LTimeSpan := TimeSpan(LTimeSpan.Days, 6);
```

`Hours` and `Days` are not the component properties — they are **whole representations** of their own, holding the total. Measured: `TimeSpan(10, 2).Days` is `10.0833333333333` and `.Hours` is `242`, where `.Day` is `10` and `.Hour` is `2`. So as written the example sets the entire span to six hours, which is not what the surrounding sentence ("each of these components can be updated independently of the others") says it does. The repair is `.Hour` and `.Day`, but read the paragraph around it: it is making a point about components, and the two words have to agree with it.

### 4. Three wrong class names, and one unterminated string

| Page | What it writes | What the engine registers |
|---|---|---|
| `d4-programming-topics.md`:15-16 | `System.ScalarReadAccessor`, `System.ScalarWriteAccessor` | `System.ScalarReadAccessorNode`, `System.ScalarWriteAccessorNode` |
| `docs/reference/system-library/types/System.Error.md`:15 | `System.ObjectConveyor` as `System.Error`'s conveyor | `System.ErrorConveyor` |
| `docs/reference/system-library/types/System.Graphic.md`:16 | `System.ObjectConveyor` as `System.Graphic`'s conveyor | `System.BinaryConveyor` |

These four are the **only** unresolved class names in the whole of `docs/`: 988 `System.*` class strings appear in D4 code blocks across the tree, and 984 of them resolve against the 1,091 classes the System library registers. `docs/developers-guide/d4-catalog.md` gets the same two accessor classes right (with `Node`), which is what makes the `d4-programming-topics.md` pair a local typo rather than a change since 2007.

Separately, `d4-programming-topics.md` line 29 has an **unterminated string literal**: `} class "System.SystemStringUTF8Node,` — the closing quote was lost, so the whole `System.String` definition fails to parse at all. The engine's own text for that type is at `src/engine/DAE/Schema/DataTypes.d4` lines 93-122; compare the published block against it line by line, because it is also where the two accessor names come from.

**While you are in `System.Error.md` and `System.Graphic.md`:** both published type definitions also omit the `AsDisplayString` representation the engine defines for those types. Adding it is more than a typo fix — decide whether it belongs to this ticket or to a page-completeness ticket, and say which in the handoff. Do not silently leave it unmentioned.

### 5. `realsql.md`'s claim about variable arguments is right, but for the wrong reason

`docs/developers-guide/realsql.md` line 357 says that "unlike D4, operators which take variable arguments may not be invoked, because RealSQL has no imperative mechanism for declaring a variable."

**The conclusion is correct — do not change it to say the opposite.** The reason is not. `var` is in RealSQL's keyword table and the parser's own BNF has `<actual parameter> ::= [var] <expression>`, so `select ID, Bump(var ID) as B from RST` **parses**. It then fails in the translator: `Compiler.CompileExpression` in `src/engine/DAE/Language.RealSQL/RealSQLCompiler.cs` (around line 886) has no branch for the `ParameterExpression` the parser built, so every argument form raises `LanguageException`: *Unknown expression class "ParameterExpression"*. Measured on four shapes — a column, a qualified column, a literal, and a call inside a `where` — all four fail identically.

So the fix is one sentence: the restriction holds, but it is enforced by the translator rejecting a `var` argument, not by the grammar refusing to parse one. Two consequences worth stating on the page, because a reader hitting this gets no help from the current text:

- The published grammar at line 362, `<operator invocation> ::= <identifier>"("<expression commalist>")"`, omits the optional `var` the parser accepts. Either add it and say it is rejected later, or say in the prose that the parser accepts a token the translator refuses.
- The error a user sees, *Unknown expression class "ParameterExpression"*, names an internal AST class. This is a tripwire, not work for this ticket: add a `NOTE:` at `CompileExpression` in `RealSQLCompiler.cs` saying that a `var` actual parameter reaches this method's final `else` and reports an internal class name, and that if RealSQL ever gets real users the arm is worth a message naming `var`. Do not file a ticket for it and do not change the engine here.

### 6. Two mangled headings on `d4-comparison-with-sql.md`

Found while sweeping, same class, same cause:

- Line 145-153: two sibling headings both read `#### By Clause`. From their bodies they are **Group By Clause** (line 149) and **Order By Clause** (line 153) — each paragraph names its own production, `<group by clause>` and `<order by clause>`. The first word was lost in conversion.
- Line 223-224: the heading `## Mapping an SQL Query` is followed by a stray body line `Into D4Mapping an SQL Query Into D4`. The section title is *Mapping an SQL Query Into D4*; the converter split it and then duplicated the remainder as prose. The heading should carry the whole title and the stray line should go.

### 7. Three spellings

`d4-programming-topics.md` lines 346 and 426: "ommitted" → "omitted". `realsql.md` line 290: "separataed" → "separated" and "langauge" → "language" (two words in one sentence; the ticket that found this one listed only the first).

## What this ticket does not cover

- **Prose naming unshipped devices**, and the missing PostgreSQL entries. `bug-reference-prose-names-unshipped-devices` owns that, on a disjoint set of files. Neither ticket needs the other to land first.
- **The `Vendor Dialects` section of `d4-comparison-with-sql.md`.** Its *Oracle SQL* and *DB2 SQL* subsections survey SQL dialects and claim no device for either, so they state nothing false. Leave them. The same ticket above records that PostgreSQL's dialect is missing from the survey, as a gap rather than a defect.
- **The other 53 D4 blocks under `docs/` that do not parse**, and the mislabeled code fences among them. `debt-doc-d4-examples-are-unchecked` carries the full list. Fix only the blocks named in this ticket, so that worklist stays accurate.
- **`is null`.** `RealSQLKeywords.cs` declares `Is` and `Null`, but neither constant is referenced anywhere in the parser or the compiler, so the construct is reserved and unimplemented. `realsql.md` never mentions it, which is correct. Nothing to do; noted because the keyword table makes it look like an omission.
- **The grammar's shape.** `realsql.md` presents a two-level expression grammar (`<binary expression>` over `<arithmetic expression>`) where the parser implements a nine-level precedence ladder. This is a deliberate simplification and the page already handles it: line 274 says "Operator precedence and associativity in RealSQL is the same as D4" and sends the reader to the D4 Language Guide for it. The operator *sets* in the page's `<binary operator>`, `<arithmetic operator>` and `<unary operator>` productions match what the parser accepts. Nothing here is false, so leave it — the only change is the `var` sentence in item 5.

## Expected behaviour

A reader can copy any D4 example from these pages into the development environment and have it compile, and every built-in property, representation and class name they name is one the engine actually has.

## No migration note, and no new test

**No migration note.** Nothing changes on a compatibility surface: these edits correct documentation to match an engine that never changed. The names being corrected to were always the engine's names, so no application, deployment script or C# extension can notice.

**No new test, deliberately, and this is the one judgement call in the ticket.** The project's rule buys a test for a bug's reproduction, and the honest reproduction here is a gate over every D4 block in `docs/` — which is a tool and a design decision, not a fixture, and is filed as `debt-doc-d4-examples-are-unchecked` with the measurements that make it concrete. Writing a fixture that pins these particular six sentences would test the documentation's text rather than the engine's behaviour, and would need rewriting the next time a page is reworded. Say so in the handoff rather than leaving it to the reviewer to wonder.

## How each was measured

For the implement stage to re-measure instead of re-deriving. Build first (`dotnet build Dataphor.slnx`), then stand up a throwaway instance over a **copy** of the layout's library folder — a running server writes into its library directory:

```
cp -r artifacts/layout/debug/Libraries <scratch>/libs
DATAPHOR_INSTANCE_DIRECTORY=<scratch>/inst artifacts/layout/debug/bin/dataphor.exe d4 eval \
  --in-process --instance probe --library-directory <scratch>/libs --instance-directory <scratch>/inst \
  "<expression>"
```

| Expression | Result |
|---|---|
| `DateTime(2002, 9, 23, 7, 35, 15).Year` | `2002` |
| `DateTime(2002, 9, 23, 7, 35, 15).YearsPart` | `Invalid qualifier "YearsPart".` |
| `DateTime(2002, 9, 23, 7, 35, 15, 0).AsString` | `Unable to resolve operator reference "DateTime" with signature "(…seven integers…)".` |
| `DateTime(2002, 9, 23, 7).AsString` | same failure, four integers |
| `DateTime(2002, 9, 23).AsString` / `(…, 7, 35)` / `(…, 7, 35, 15)` | all succeed |
| `TimeSpan(10, 2).Day` | `10` |
| `TimeSpan(10, 2).DaysPart` | `Invalid qualifier "DaysPart".` |
| `TimeSpan(10, 2).Days` / `.Hours` | `10.0833333333333` / `242` |
| `TimeSpan(10, 2, 55, 30, 12).AsString` down to `TimeSpan(10).AsString` | all five succeed |
| `System.RegisteredClasses over { Name }` | 1,091 rows, the class list the four wrong names were checked against |

The RealSQL `var` result needs no engine, only the two assemblies: parse with `Language.RealSQL.Parser().ParseStatement(...)` and translate with `Language.RealSQL.Compiler().Compile(...)`, which is exactly what `src/engine/DAE/Compiling/Compiler.cs:587` does. `select ID, Bump(ID) as B from RST` translates; the same with `var` raises *Unknown expression class "ParameterExpression"*.

## TODO

- `docs/developers-guide/d4-programming-topics.md`: strip the `Part` suffix from every `DateTime` and `TimeSpan` property name (33 occurrences on 32 lines — check each, some are prose rather than a name), fix the `DateTime` selector example to a resolvable arity, correct "seven properties" to six, fix the `.Hours`/`.Days` component example, add the missing closing quote on line 29, and correct the two accessor class names to the `…Node` forms. Compare the whole `System.String` block against `src/engine/DAE/Schema/DataTypes.d4`:93-122.
- `docs/developers-guide/d4-catalog.md`: `LTimeSpan.DaysPart` → `LTimeSpan.Day` at lines 504 and 527, and in the two comments above them. Line 504 also writes `LInteger = LTimeSpan.DaysPart;` with `=` where the sentence means assignment — `:=`.
- `docs/reference/system-library/types/System.Error.md` and `System.Graphic.md`: correct the conveyor class to `System.ErrorConveyor` and `System.BinaryConveyor`. Decide and state whether the omitted `AsDisplayString` representation is added here.
- `docs/developers-guide/realsql.md`: rewrite the one sentence at line 357 per item 5, decide what to do about the `<operator invocation>` production at line 362, and fix "separataed" and "langauge" at line 290.
- Add the `NOTE:` tripwire at `CompileExpression` in `src/engine/DAE/Language.RealSQL/RealSQLCompiler.cs` as described in item 5. This is the only source file this ticket edits, and it adds a comment only.
- `docs/developers-guide/d4-comparison-with-sql.md`: the two `#### By Clause` headings and the mangled `## Mapping an SQL Query` heading and its stray line.
- "ommitted" → "omitted" at `d4-programming-topics.md` lines 346 and 426.
- Re-run the measurement table above against the corrected examples: every D4 expression a page now shows should evaluate. Then `python tools/docs-link-check/check_links.py docs`, `python tools/docs-size-check/check_size.py`, and `dotnet build Dataphor.slnx`.
- Targeted tests: the only source change is a comment, so there is no fixture to run. Say so in the handoff with the filter you would have used, so review can see the set was empty by inspection rather than by omission.
