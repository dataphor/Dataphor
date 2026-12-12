description: When a session has to take a database connection back from a query that is still reading, and reading the rest of that query fails, the failure is reported against the statement that wanted the connection - which never ran, although it had nothing wrong with it.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/SQLDevice/Source/SQLDevice.cs, libraries/SQLDevice/Source/SQLDeviceCursor.cs
severity: corruption
likelihood: unusual
tradeoffs: The error has to go somewhere, and a maintainer may prefer it reported against the wrong statement over withheld until something reads the abandoned query again - which, if nothing ever does, means a server failure nobody is told about; and there is no cheap reproduction to hold a fix to.
repro: static
----
## The invariant this is about

A device session holds one connection to the database for the statements it runs inside a transaction. When a statement needs that connection and a query is still reading from it, the session takes the connection back: it tells the reading query to let go, keeps whatever the query needs in order to be resumed later, and hands the connection to the new statement. That is the *cursor switch*, and the rule it has to obey is this one:

> **Taking a connection back from one query must never fail the statement that wanted it.** The statement being served has nothing to do with the query being set aside, and a failure in setting that query aside is not its failure to report.

`bug-a-failed-device-query-breaks-the-next-statement` established half of that rule and measured what the other half costs. There, a query the server had refused was left holding the connection, the next statement's cursor switch failed trying to let go of it, and exactly one innocent statement was destroyed per refused query - with the worst case being a `drop table` in a `finally` that never reached the database, so the database kept a table the D4 catalog no longer held. The fix made letting go of a *refused* query safe. One way of failing is left.

## What is left

Setting a query aside is not free for every kind of query. A query read with a **static** cursor - which is what D4 asks for whenever it iterates a table, among other things - promises the rows it has not reached yet will still be there when it is resumed, so before the connection goes the device reads the whole rest of the result into its own buffer. That read goes to the database like any other, and it can fail: the row the query has not reached yet is the one the server refuses (a division by zero, a conversion it cannot make, a value out of range), or the connection has died, or the transaction has already been thrown away.

When it fails, the failure comes out of the cursor switch and lands on the statement that asked for the connection - before that statement has reached the database at all. The abandoned query is correctly taken out of service (it reports *this cursor can no longer be read*, error 126127, if anything reads it again), so nothing is lost by the error not being reported there; what is wrong is the statement it is reported against, which is an unrelated one that would otherwise have succeeded.

Read from the code rather than run, which is why `repro: static`. The site is `SQLDeviceSession.RequestConnection` in `libraries/SQLDevice/Source/SQLDevice.cs`: the cursor switch calls the reading query's release with no handling of its own, and the one thing left in that release that can still raise is the static-cursor buffering (`EnsureStatic` in `libraries/SQLDevice/Source/SQLDeviceCursor.cs`). Every other caller of the release either passes the flag that skips that buffering, or reaches it only once the query has already read its last row, where it does nothing - the switch is the one caller that can make it read. **What would confirm it:** a live SQL Server device case in the shape of `LiveDeviceTest.ARefusedQueryDoesNotBreakTheNextStatement` - one session, one transaction - over a table of more rows than the device buffers at a time, where a row the query has not reached yet is one the server refuses: read the first few rows, run a second device statement, and see which statement is told about the refusal.

## What should happen instead

Stated as an application would see it: a statement that waits for a busy connection either runs or fails for a reason of its own. A query that could not be set aside is out of service, and the next thing that reads it is told so; nothing else is.

Two things a fix has to settle rather than assume.

- **Whether the error may be withheld at all.** Withholding it is sound only because nothing can read the abandoned query again without being told, and because the rows it had not reached were rows nobody asked for yet. If a reader can be left believing it read a whole table when it read part of one, that is worse than the wrong statement failing, and the answer is a different one.
- **Whether the buffering is the right place to pay for this.** The alternative to buffering the rest of a static cursor when the connection goes is not to promise resumability - which is a device behaviour change, not a bug fix, and bigger than this ticket.

## Why it is filed rather than fixed in review

It was found while reviewing the fix above. The change itself is a few lines, but it changes which statement an error reaches on a path that has no reproduction yet, so it owes the live case named above first - and this project's rule is that the behaviour is the specification and a change to it is held to a test, not to an argument.
