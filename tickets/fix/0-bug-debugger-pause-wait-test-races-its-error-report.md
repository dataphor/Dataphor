description: A user-interface test of the debugger checks that an error was reported before the background thread has had time to report it, so it fails now and then on a slow machine.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: tests/UI.Tests/DebuggerPauseWaitTest.cs
repro: ci
----
# `AReadThatThrowsDoesNotEndTheWait` asserts the report before it can have happened

CI went red once, in Debug only, at `ticket(implement): tool-cli-catalog-commands` (`150bdb41`, run 46559337971); Release passed on the same commit. The commit range is `848ddb1c..150bdb41`. The test came in with `ticket(review): bug-attaching-a-session-can-wedge-the-development-environment` (`848ddb1c`) and passed in every CI run between that commit and `30586409`. `150bdb41` touches only the command-line tool, nothing the debugger uses.

```
Failed AReadThatThrowsDoesNotEndTheWait [626 ms]
  the failed read was not reported exactly once
  Assert.That(_dataphoria.ReportedErrors(), Is.EqualTo(1))
  Expected: 1
  But was:  0
  at Alphora.Dataphor.UI.Tests.DebuggerPauseWaitTest.AReadThatThrowsDoesNotEndTheWait() in tests/UI.Tests/DebuggerPauseWaitTest.cs:line 285
```

## Why it is the test

The test makes the next read throw, then waits until `FailedReads() == 1` and at once asserts `ReportedErrors() == 1`. The read failing and the failure being reported are two steps on the debugger's wait thread, and the report goes through the fixture's `Invoke` to the errors list, so the test thread can see the count of failed reads before the report lands. Expected 1, was 0 is that order; a product defect that never reported would fail every run, and this passed every run before.

## The fix

Wait for the report rather than assuming it: `WaitUntil(() => _dataphoria.ReportedErrors() >= 1, ...)` before the `Is.EqualTo(1)` assertion on line 285, so the assertion still catches a report per interval (the reason it asserts exactly one). Check the other waits in the fixture for the same shape - an assertion on a count that another thread increments, made right after waiting on a different count - and fix any in the same way. Do not change the product code.

Confirm by running the fixture repeatedly (`dotnet test tests/UI.Tests --filter FullyQualifiedName~DebuggerPauseWaitTest`, for example twenty times in a loop) in Debug; it should pass every time.
