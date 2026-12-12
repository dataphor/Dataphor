/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Runtime.Versioning;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Service;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What the environment variable <c>DATAPHOR_SERVER_LOGGING</c> means to the two shipped host executables: which of
	/// its values turn a hosted server's logging off, and what is reported about the decision.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The case calls <see cref="DataphorHost.LoggingEnabledFromValue"/>, which takes the value rather than reading the
	/// variable, so nothing here changes this process's environment, starts a server or needs an elevated session.
	/// </para>
	/// <para>
	/// Two of the four answers are worth stating, because they are the point of the branching: a value that is not
	/// understood leaves logging <em>on</em> and reports why, rather than failing the start - a server that loses its
	/// log to a typo in a machine's environment is worse than one that keeps it - and a deliberate off is reported too,
	/// so that an instance with no log says why it has none.
	/// </para>
	/// <para>
	/// What a shipped host then does with the decision - that it really writes no log and creates no Windows event-log
	/// source - is <see cref="ShippedHostExecutableTest"/>'s, which starts the executable itself with the variable set
	/// to off and asserts that the instance was left with no Log folder. Reading the
	/// variable from the environment, carrying the reported line to the host's logger, and the
	/// <c>dataphor server run --logging</c> switch winning over the variable are wiring over this and have no case here.
	/// </para>
	/// </remarks>
	// DataphorHost is annotated Windows-only (it registers a Windows service and reads the Windows event log), so the
	// fixture is too, as HostProgramTest and ServiceUtilityTest are.
	[SupportedOSPlatform("windows")]
	[TestFixture]
	// Parallelizable: the member under test reads and writes nothing outside its arguments.
	[Parallelizable(ParallelScope.Self)]
	public class HostLoggingVariableTest
	{
		private sealed class Case
		{
			public Case(string value, bool loggingEnabled, bool reports)
			{
				Value = value;
				LoggingEnabled = loggingEnabled;
				Reports = reports;
			}

			public readonly string Value;
			public readonly bool LoggingEnabled;

			/// <summary>Whether this value is one the host says a line about.</summary>
			public readonly bool Reports;

			public override string ToString()
			{
				return Value == null ? "(unset)" : "\"" + Value + "\"";
			}
		}

		private static readonly Case[] _cases =
			new Case[]
			{
				// Unset and empty: a hosted server has always logged, so nothing is decided and nothing is said.
				new Case(null, true, false),
				new Case("", true, false),
				new Case("   ", true, false),

				// On, in the letter cases and with the surrounding space an environment can carry.
				new Case("on", true, false),
				new Case("ON", true, false),
				new Case("On", true, false),
				new Case(" on ", true, false),

				// Off, which is what the variable exists for.
				new Case("off", false, true),
				new Case("OFF", false, true),
				new Case("Off", false, true),
				new Case("\toff ", false, true),

				// Anything else leaves logging on and is reported. "1" is first because it is the value
				// DATAPHOR_TEST_LOGGING takes - the suite's own variable, which has the opposite sense - so confusing
				// the two is the mistake most likely to be made with this one.
				new Case("1", true, true),
				new Case("0", true, true),
				new Case("true", true, true),
				new Case("false", true, true),
				new Case("no", true, true),
				new Case("of", true, true)
			};

		[Test]
		public void EveryValueOfTheLoggingVariableDecidesAndReportsAsSpecified()
		{
			Assert.Multiple
			(
				() =>
				{
					foreach (Case test in _cases)
					{
						string report;
						bool loggingEnabled = DataphorHost.LoggingEnabledFromValue(test.Value, out report);

						Assert.That(loggingEnabled, Is.EqualTo(test.LoggingEnabled), test.ToString());
						Assert.That(report, test.Reports ? Is.Not.Null : Is.Null, test.ToString());

						// Whatever is reported names the variable: the reader is an operator looking at one line in a
						// console window or an event log, who has to know which setting produced it.
						if (test.Reports)
							Assert.That(report, Does.Contain(DataphorHost.LoggingVariableName), test.ToString());

						// A line reported with logging left on is the one about a value that was not understood, and it
						// is the only mitigation there is for a mistyped value, since the server keeps its log either
						// way: it has to carry enough for an operator to fix the environment without reading the
						// documentation.
						if (test.Reports && test.LoggingEnabled)
							Assert.That
							(
								report,
								Does.Contain(test.Value.Trim()).And.Contain(DataphorHost.LoggingOn).And.Contain(DataphorHost.LoggingOff),
								test.ToString()
							);
					}
				}
			);
		}
	}
}
