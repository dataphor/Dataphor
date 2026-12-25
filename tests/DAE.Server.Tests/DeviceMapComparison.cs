/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What the live device fixtures' "does this device answer what the engine answers?" cases share: one probe that asks
	/// the same question twice - once over a table held on the device, once over the same value written as a literal,
	/// which a literal makes the engine evaluate - and records a line when the two disagree.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Here rather than in either fixture because both of them ask it, of different maps: <see cref="LiveDeviceTest"/> of a
	/// SQL Server device and <see cref="LivePGSQLDeviceTest"/> of a PostgreSQL one. What each fixture keeps is its own rows
	/// and columns, which genuinely differ - the amounts, dates and column types one server accepts are not the other's,
	/// and the two devices do not map the same set of operators - so only the probe is shared.
	/// </para>
	/// <para>
	/// The expectation is never written here. Reading it from the engine at run time is what keeps these cases from being a
	/// second oracle beside the device-coverage corpus (decision D2), and it is what makes them sound where a corpus
	/// expectation contradicts the engine, whose answer is the specification
	/// (<see cref="DeviceCoverageCorpus.EngineAnswerRule"/>).
	/// </para>
	/// </remarks>
	public static class DeviceMapComparison
	{
		/// <summary>
		/// Evaluates both expressions and adds a line to <paramref name="disagreements"/> unless they answer the same
		/// thing; <paramref name="what"/> names the map the line is about.
		/// </summary>
		/// <remarks>
		/// <para>
		/// An expression the device or the engine refuses is recorded rather than allowed to end the case, so that one map
		/// neither of them will run does not hide what the others did. <see cref="TestServerInstance.Evaluate"/> gives each
		/// probe its own session and process, so a device transaction rolled back by one does not reach the next.
		/// </para>
		/// <para>
		/// <paramref name="allowNil"/> is for a probe over a value that is itself absent, where nil is the answer rather
		/// than a failure: nil has no native value, so without it the evaluation raises and the line reads as a device
		/// refusal. It is off by default on purpose - where neither side can legitimately answer nil, two nils are more
		/// likely to be a probe that is asking the wrong thing than a device and an engine that agree.
		/// </para>
		/// </remarks>
		public static void CompareWithTheEngine
		(
			TestServerInstance instance,
			List<string> disagreements,
			string what,
			string throughTheDevice,
			string throughTheEngine,
			bool allowNil = false
		)
		{
			object fromDevice;
			try
			{
				fromDevice = instance.Evaluate(throughTheDevice, allowNil);
			}
			catch (Exception exception)
			{
				// The whole chain rather than exception.Message, which names no cause: the engine wraps a device's own
				// error, so a SQL Server conversion error inside the query reads as "A nil was encountered where a value
				// was expected" until the chain is read. FlattenMessages is what the rest of this assembly reads a
				// wrapped device error with - ARefusedQueryDoesNotBreakTheNextStatement asserts through it.
				disagreements.Add(String.Format("{0}: the device raised \"{1}\".", what, FrontendFixture.FlattenMessages(exception)));
				return;
			}
			object fromEngine;
			try
			{
				fromEngine = instance.Evaluate(throughTheEngine, allowNil);
			}
			catch (Exception exception)
			{
				// Recorded rather than allowed to end the case, for the same reason the device side above is: a probe the
				// engine itself will not answer is one line of the report rather than the loss of every other map's. Named
				// as the engine's so a reader can tell which side of the comparison broke.
				disagreements.Add(String.Format("{0}: the engine raised \"{1}\".", what, FrontendFixture.FlattenMessages(exception)));
				return;
			}
			if (!Equals(fromDevice, fromEngine))
				disagreements.Add
				(
					String.Format("{0}: the device answered \"{1}\" where the engine answers \"{2}\".", what, fromDevice ?? "nil", fromEngine ?? "nil")
				);
		}
	}
}
