description: A test that has eight sessions create and drop catalog objects at once failed in CI because one session waited more than thirty seconds for its turn at the catalog file and gave up; it now gets the same longer wait its sister test was already given.
architecture: docs/modernization-plan.md#ws4-catalog-store
files: tests/DAE.Server.Tests/CatalogStoreConcurrencyTest.cs
difficulty: easy
----
## What changed

One hunk, six added lines, test-only. In `CatalogStoreConcurrencyTest.ConcurrentDDLWithQueriesAndDrops`, the test instance's catalog store connection string now carries `;BusyTimeout=120000`, set before `instance.Server.Start()` — the same configuration, in the same place, as `ConcurrentDDLTest.ConcurrentSessionsStoreTheirOwnScripts` (line 67 there) and the three cleanup fixtures that set a timeout of their own. Above it a five-line comment says why: the busy wait is sleep-and-retry rather than a queue so a session can be passed over repeatedly and time out with nothing held long, and it points the reader at the two places that already record the mechanism (the `NOTE:` at `SQLiteStore.DefaultBusyTimeout` and the 130103 bullet of `docs/architecture/catalog-and-store.md`) rather than restating them. It also records this failure's evidence: CI run 48952838685's Debug job, 1 m 16 s there against 9 s locally, one of the 120 cycles crossing the 30 s default.

Nothing else. No production code, no change to `SQLiteStore.DefaultBusyTimeout`, no shared default in `TestServerInstance`, no migration note (a test's own connection string is invisible to applications, deployment scripts and C# extensions), no new test — the reproduction of this bug *is* `ConcurrentDDLWithQueriesAndDrops`.

## What to check in review

- The diff really is six inserted lines and nothing else: `git diff` on the one file. The load (`SessionCount` 8, `CycleCount` 15) and `Assert.That(failures, Is.Empty, ...)` are untouched, so a 130103 here after this change is still real news.
- The two tests in the fixture that set `BusyTimeout=1000` **on purpose** — `StoreLockWaitReportsStoreLocked` (line 152) and `BusyAtTransactionStartLeavesNoTransaction` (line 411) — are untouched and still pass, which is what proves the engine's bound on 130103 is still asserted somewhere.
- File hygiene preserved: UTF-8 with byte-order mark, CRLF, tab-indented (the insert was written byte-wise for that reason).

## Tests

No test added or changed; the fix is to an existing test's own configuration.

Run (filters as the project rules require for implement — targeted, no part commands):

- `dotnet build Dataphor.slnx` — 0 errors, 203 warnings (all pre-existing at this commit).
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~CatalogStoreConcurrencyTest"` — 7 passed, 0 failed, 33 s for the whole fixture, including the two deliberately-short-timeout tests.
- `dotnet test tests/DAE.Server.Tests --no-build --filter "Name=ConcurrentDDLWithQueriesAndDrops" -v n` — the test's own progress line reads `8 sessions x 15 cycles in 5020 ms; 0 failed.` The 120 s wait is headroom for the starvation tail, not something the normal case spends: five seconds of work, nowhere near even the old 30 s default locally.

## Known gaps, honestly

- **The fix cannot be proved locally.** The whole test is 9 s on this machine, so no single wait can approach 30 s here; the failure was only ever seen on a CI machine running the same work roughly 5x slower. The confirmation is CI's Debug job on `tests/DAE.Server.Tests` staying green over subsequent runs, as it did for the sister test after the same change. A reviewer who wants more than that has the same limitation and should not go looking for a local reproduction.
- **This treats the symptom at the test's edge, not the starvation.** The engine-side answer — a fair gate in front of the store write transaction — stays parked as a tripwire at `SQLiteStore.DefaultBusyTimeout`, to be built only if an application is ever seen taking spurious 130103s. If a reviewer disagrees with that priority, that is a decision for a human, not a finding against this change.
- **The cost of the longer wait is real and is written down in the sister test, not here.** With 120 s instead of 30 s, a store-lock *deadlock* introduced by some future change hangs this test two minutes per statement rather than failing in thirty seconds; the Debug lock-order assertion in `ServerCatalogDeviceSession.BeginStoreTransactions` is what has to catch that shape early. That paragraph already exists verbatim at `ConcurrentDDLTest.cs:59`, and the ticket said not to copy the sister test's measurements here — so a reader of this test alone does not learn it. If review thinks the warning belongs at both sites, one sentence here would be a reasonable inline fix.
- No other test in the fixture or in `MemoryDeviceConcurrencyTest` needs the same treatment; that survey is in the implement ticket's body and was not re-done.

## Review findings

(for the reviewer to fill)
