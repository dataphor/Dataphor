description: A list written with "browse by" leaves out rows because of a column the engine added to its order, which the application never named. The owner needs to say whether such lists should start showing those rows.
prereq: bug-a-cursor-over-an-outer-join-leaves-out-the-rows-with-no-match
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, docs/developers-guide/space-between-data.md, docs/migration-notes/d4-language/comparing-and-ordering-values.md, tests/DAE.Server.Tests/CursorTest.cs
difficulty: easy
repro: verified
needs: decision
question: Should a "browse by" list show rows it leaves out only because of a column the engine added to its order?
options:
  - A: Show them. Only a column the application names without "include nil" leaves rows out. → implement
  - B: Keep today's lists, the same as 3.1, and say in the Developer's Guide that added columns leave rows out too. → implement
recommend: A — the rows vanish with no error, and even writing "include nil" on every named column does not bring them back.
if-nothing: Lists over outer joins go on leaving out the rows with no match, as they did in 3.1.
reversible: yes — it is one argument in one method, though users would see the rows disappear again.
confidence: low — existing applications would show more rows, and whether any relies on today's lists could not be checked.
checked: 2026-12-25
----
Blocked: the specification is silent. Choosing A or B unblocks it.

# A `browse by` leaves out rows through a column it does not name

## What happens

A `browse by` leaves out every row with no value in a column of its order, unless the column is written with `include nil`. The Developer's Guide documents that, as an optimization. The engine then adds key columns to the order, to tell any two rows apart, and it does not mark those `include nil`. The key of an outer join contains the key of its optional side, which has no value in a row with no match. So those rows are left out too.

Measured 2026-12-25 on the in-memory device, SQL Server 2016 LocalDB and PostgreSQL 16.2, with the same results on all three. `LN` has three rows, `V` 1, 2 and 3. Only the first has matches in `LD`, two of them, so the join has four rows. `S` has no value in the first row of `LN`.

| List | Rows today | Rows under A |
|---|---|---|
| `LN left join LD browse by { V }` | 2 | 4 |
| `LN left join LD browse by { V asc include nil }` | 2 | 4 |
| `LN left join LD browse by { S }` | 0 | 2, the ones with a value in `S` |
| `LN left join LD browse by { S asc include nil }` | 0 | 4 |

The only way round it today is to find out which key columns the engine adds and name them with `include nil`. Windows client lists use `browse by` unless a form turns `UseBrowse` off, so this reaches ordinary forms.

## Why it is a question

The guide says a browse excludes rows with no value "for the columns of the order", and says separately that the compiler appends key columns to that order. It never says whether the appended columns exclude rows, so either reading fits. The code behaves as it did in 3.1.

`bug-a-cursor-over-an-outer-join-leaves-out-the-rows-with-no-match` corrects `order by`, and cursors given no order, where the engine adds the whole browse. It leaves every `browse by` as it is, whichever option is chosen here.

## Option A

Proposed text for the guide, after the sentence on `include nil`: "Only the columns named in the **browse** clause exclude rows. The columns the compiler appends to the order never do."

The change is to pass `true` for `includeNils` where `Compiler.EnsureOrderUnique` builds the column it appends. The appended column then carries `include nil` wherever the order is written out or reported. That is needed, because a client data set reopens its list from the order the cursor reported.

It was tried: it gives the right-hand column above, paging and `FindKey` were right in every case, and `CursorTest`, the device translation and derived form goldens, and the `Orders`, `Browse`, `CursorLibrary`, `CursorOpenFailure`, `Cursors`, `JoinKeyInference` and `RowParameterColumnOrder` scripts all passed. Over an outer join of 50,000 rows on each server, any extra time was at most about a second in 25 repetitions, which is all D4's clock can resolve.

It needs a migration note, because lists over outer joins would show more rows, and a case in `CursorTest`.

## Option B

Proposed text for the guide: "The columns the compiler appends to the order exclude rows in the same way. To keep the rows of an outer join that had no match, name the key columns of its optional side with **include nil**." Nothing in the engine changes, and an accepted-tradeoff `NOTE:` goes at `EnsureOrderUnique`.

## Rejected

Including nils in the added columns only when the application wrote `include nil` on all the columns it named. It would change fewer lists, but which rows a list shows would depend on a rule nobody would guess.
