description: The "where that stands, honestly" list on the front page of the repository still quotes a test result measured during the first survey a year ago, and nothing in the release routine asks anyone to re-read that list, so it drifts further from the truth every time a piece of work lands.
architecture: docs/modernization-plan.md#ws8-documentation
files: README.md, docs/contributing/release-checklist.md
repro: verified
severity: wrong-result
likelihood: normal-use
tradeoffs: It is four sentences on one page, and a maintainer may reasonably decide the section should simply be deleted once the port is finished rather than kept current while it is in flight - in which case the only change worth making is removing the one stale number now.
----
## What is wrong

The repository README has a short section headed *Status*, whose list is introduced with "Where that stands, honestly". It is the first and often only place a visitor reads about how far the modernization has got, and it is written as present-tense fact.

One claim in it is measurably out of date. The first bullet still says "62 of 76 existing D4 regression scripts pass untouched". That number was measured during the baseline survey, before the test harness existed; the plan's *Where we are starting from* table records it as a survey finding, which is correct there because that table is explicitly a historical snapshot. The README repeats it as the current state. Since then the harness runs a much larger set of scripts, so the figure is both stale and smaller than the truth.

Two other claims in the same list were corrected while reviewing `build-remove-legacy-build`: the bullet about what the build covers, and a bullet saying the Windows client and Dataphoria had not yet been run on .NET 10 when in fact they had, months earlier. Three wrong facts out of three bullets is the symptom; the cause is below.

## Why it keeps happening

No one owns the section and nothing prompts a re-read. Each work item updates its own work-item row in the plan and, where an application would notice, a migration note - both of which the tooling checks. The README's status list is checked by nothing and named by no process: `docs/contributing/release-checklist.md` has steps for the installer, the ClickOnce publish, the changelog and the version, and no step for it. So it only gets corrected when someone editing a neighbouring sentence happens to notice, which is how the two corrections above were found.

## What the fix should cover

Two arms, at the two sites:

- **`README.md`** - replace the survey-era script figure with the current one, measured rather than estimated, and read the rest of the section for anything else that has quietly become false. A figure that needs a full test run to state is worth stating only if it will be kept current; a sentence that says where to find the live number may serve a reader better than a number in prose.
- **`docs/contributing/release-checklist.md`** - add a step that re-reads the README status section against reality, so the page a visitor lands on is correct at each release at least. This is the arm that stops the drift; the first arm only fixes today's instance.

A plausible third option, worth weighing rather than assuming: decide the section is inherently perishable and reduce it to a pointer at the plan, which is maintained per work item. That removes the maintenance burden instead of scheduling it, at the cost of the honest at-a-glance summary that makes the section worth having.
