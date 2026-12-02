description: The third of the five chunks the test suite is run in now takes about six minutes on the slow machine, the point at which AGENTS.md says to cut it again; make the cut it has already chosen.
architecture: docs/modernization-plan.md#ws3-test-suite
files: AGENTS.md, docs/coverage-report.md, tickets/rules/10-dataphor.md, tools/coverage-report/README.md
difficulty: easy
----
# Split suite part three at `Ca`

The gardener's board-drain run at `3786057d` (2026-12-01) measured part three - the `C` fixtures other than `CoverageScripts` - at 5 m 55 s wall clock (5 m 47 s of test time, 285 cases), up from 4 m 42 s at `30953029` the day before. AGENTS.md says: "If a part grows past about 6 minutes, split it further; the next cut is already chosen. The `C` part splits at `Ca`".

Make that cut, the same way `0-debt-test-part-one-near-the-runner-limit` made the last one:

- In AGENTS.md's agent run list, replace the part-three command with two: `class =~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.Ca'` (the three `Catalog*` fixtures) and `class =~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.C(?!a)' && class != Alphora.Dataphor.DAE.Server.Tests.CoverageScripts`. Keep the partition argument in the following paragraph true (every class still lands in exactly one part) and update "five" to "six" wherever the count is stated; re-state the "next cut" sentence for whichever part is now largest, or drop it if none is near the limit.
- Mirror the change wherever the part list is repeated (`docs/coverage-report.md`'s reproduce fence, `tickets/rules/10-dataphor.md`, `tools/coverage-report/README.md` - check each with a search for the part-three filter text).
- Run the two new commands once each and record their times in AGENTS.md's measurement sentence; confirm the two together run the same case count part three ran (285 passed, 1 skipped at `3786057d`).

No code under `src/` or `tests/` changes.
