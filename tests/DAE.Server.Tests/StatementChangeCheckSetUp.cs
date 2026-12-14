/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Text;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Server;

/// <summary>
/// Turns the engine's statement-change check on for the whole run and fails the run if anything was recorded: no statement a
/// caller hands the server may be changed by compiling or executing it.
/// </summary>
/// <remarks>
/// <para>
/// Outside any namespace on purpose. A SetUpFixture brackets the namespace it is declared in, and the suite is run filtered -
/// by fixture name, and in six parts by class name (the root AGENTS.md says what they are) - so only a fixture at the
/// assembly level is guaranteed to bracket whatever the filter selected. Each of those part commands is its own process with
/// its own failure list, so a part that runs no affected statement simply records nothing, and CI's whole-suite run in both
/// configurations is what sees every cause at once.
/// </para>
/// <para>
/// A case that records a difference can itself pass: the check records rather than throws (StatementChangeCheck says why), so
/// the green test list below a red run is expected - the recorded locator and line are what say where to look, and a
/// coverage-script failure names its script as "doc:&lt;Library&gt;:&lt;Document&gt;".
/// </para>
/// <para>
/// What a failing run looks like: the terse summary line still reads "Passed! - Failed: 0", because the failure is a
/// fixture teardown and not a test, and only the "TearDown failed for test fixture StatementChangeCheckSetUp" line above
/// it says otherwise. The process exit code is 1 either way (measured 2026-12-13), which is what CI and the ticket runner
/// read, so the run does go red - but read the exit code rather than that line.
/// </para>
/// <para>
/// Three counts are printed whether or not anything failed, because neither failure mode of the check itself shows up in the
/// failure count. A check that is silently skipping every statement, because the emitter or the parser cannot round-trip them,
/// reports no failures; so does a check that is not being called at all, whose comparison count is zero where a part command
/// over this assembly compares between seven and twenty-one thousand. Neither is a gate - a filtered run that prepares no
/// statement plan is right to compare nothing, and one statement of the first coverage part is genuinely not round-trippable
/// (measured 2026-12-13) - so all three are printed and judged by a reader.
/// </para>
/// <para>
/// Where to read them. The line goes to the progress stream, which is carried into the .trx file - the whole of what CI keeps,
/// since CI runs with no console logger at all - and onto the console only at verbosity normal. Assert.Warn was tried for the
/// skip count and is not a channel at all: a warning raised from a setup fixture's one-time teardown appeared in no console
/// output at any verbosity and in no .trx, as neither a message nor a Warning outcome (measured 2026-12-13, by a run of the
/// first coverage part whose skip count was 1). So nothing here warns; the counts are printed and the failure list is what fails.
/// </para>
/// </remarks>
[SetUpFixture]
public class StatementChangeCheckSetUp
{
	[OneTimeSetUp]
	public void TurnTheCheckOn()
	{
		StatementChangeCheck.Clear();
		StatementChangeCheck.Enabled = true;
	}

	[OneTimeTearDown]
	public void NoStatementWasChanged()
	{
		StatementChangeCheck.Enabled = false;

		IReadOnlyList<string> failures = StatementChangeCheck.Failures;
		int skipped = StatementChangeCheck.SkippedCount;
		int compared = StatementChangeCheck.ComparedCount;
		TestContext.Progress.WriteLine(String.Format(
			"StatementChangeCheck: {0} statement(s) changed, {1} skipped as not round-trippable, {2} compared.",
			failures.Count, skipped, compared));

		// A skip count above the one known skip, or a comparison count of zero in a run that prepared statements, is a check that
		// has quietly stopped looking rather than a check that found nothing. Neither can be asserted on here - what a filtered run
		// legitimately compares and skips depends on the filter - so the line above is the whole report of both, and the remarks
		// say where to read it.
		if (failures.Count == 0)
			return;

		StringBuilder report = new StringBuilder();
		report.AppendFormat(
			"{0} of {1} statement(s) compared were changed by compiling or executing them. Running the same statement again therefore does not do the same thing; see StatementChangeCheck for the rule and its three exemptions.",
			failures.Count, compared);
		report.AppendFormat(" {0} statement(s) were skipped as not round-trippable and so were not compared at all.", skipped);
		// Only the first few are printed. One cause writes into every statement of its kind, so the first probe run of this check
		// recorded a difference for every statement of a script at once; a report that prints two statement texts per difference
		// is then megabytes of output that no reader reaches the end of, and the differences past the first few are the same cause
		// again. Raise the cap, or read the count above, when the tail matters.
		const int reportedAtMost = 20;
		for (int index = 0; (index < failures.Count) && (index < reportedAtMost); index++)
		{
			report.AppendLine();
			report.AppendLine();
			report.Append(failures[index]);
		}
		if (failures.Count > reportedAtMost)
		{
			report.AppendLine();
			report.AppendLine();
			report.AppendFormat("... and {0} further difference(s), not printed.", failures.Count - reportedAtMost);
		}
		Assert.Fail(report.ToString());
	}
}
