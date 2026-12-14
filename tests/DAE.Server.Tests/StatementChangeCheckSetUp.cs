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
/// The skip count is reported beside the failures whether or not anything failed. A check that is silently skipping every
/// statement, because the emitter or the parser cannot round-trip them, is worse than no check at all, and the count is the
/// only thing that would say so.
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
		TestContext.Progress.WriteLine(String.Format(
			"StatementChangeCheck: {0} statement(s) changed, {1} skipped as not round-trippable.", failures.Count, skipped));

		if (failures.Count == 0)
		{
			// Reported where the run can see it rather than only on the progress stream, which the default console verbosity
			// does not print: a clean run says nothing, and a run that skipped anything says how much, so a check that has
			// quietly stopped looking at statements cannot pass for a check that found nothing.
			if (skipped > 0)
				Assert.Warn(String.Format(
					"StatementChangeCheck skipped {0} statement(s): the emitter or the parser could not round-trip them, so nothing was compared for those. Not a failure, but a rise here narrows what the check covers.",
					skipped));
			return;
		}

		StringBuilder report = new StringBuilder();
		report.AppendFormat(
			"{0} statement(s) were changed by compiling or executing them. Running the same statement again therefore does not do the same thing; see StatementChangeCheck for the rule and its two exemptions.",
			failures.Count);
		report.AppendFormat(" {0} statement(s) were skipped as not round-trippable and so were not compared at all.", skipped);
		foreach (string failure in failures)
		{
			report.AppendLine();
			report.AppendLine();
			report.Append(failure);
		}
		Assert.Fail(report.ToString());
	}
}
