/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What the three value-ownership fixtures share: the counts their loop cases assign, and the assertions they
	/// measure a script's streams with. Between them they cover one rule - every value on the stack has exactly one
	/// owner, which is the thing that must release it - and each takes one of the owners the engine has: a slot
	/// (<see cref="AssignmentValueOwnershipSlotTest"/>), a call's operands
	/// (<see cref="AssignmentValueOwnershipOperandTest"/>) and a scope
	/// (<see cref="AssignmentValueOwnershipScopeTest"/>).
	/// </summary>
	/// <remarks>
	/// The leak cases assert on Diagnostics.StreamCount(), which reports how many streams the server is holding, read
	/// before and after each script: a script that declares its own variables must leave the count where it found it,
	/// whether it ran to completion or raised. Exact numbers, because the assertion is arithmetic rather than a
	/// threshold. The loop cases assign, or continue, many times rather than once, so that a regression reports the
	/// full count of orphans instead of one and cannot be mistaken for an off-by-one somewhere else.
	///
	/// Every case whose script raises also asserts on the error - that it reached the caller, or that the script's own
	/// handler saw it - because a case that silently stopped raising would otherwise pass while testing nothing.
	/// </remarks>
	// NOTE: each fixture's class summary enumerates its own cases, and names some of them by ordinal - "the second
	// case", "the four cases from X through Y". Inserting a case invalidates every count and ordinal after it,
	// silently: two groups of the operand fixture's summary were stale by one when the undivided fixture was split,
	// because bug-row-equality-change-breaks-implicitconversions had added a case to each without renumbering. A case
	// added to any of the three has to be read against that fixture's summary, not only appended.
	public abstract class AssignmentValueOwnershipTestBase : InProcessTestFixture
	{
		/// <summary>How many times the loop cases assign, enough that a per-assignment leak is unmistakable.</summary>
		protected const int AssignmentCount = 100;

		/// <summary>The row cases are an order of magnitude smaller: a row costs a stream per stream-backed column plus the row itself.</summary>
		protected const int RowAssignmentCount = 10;

		/// <summary>
		/// Runs one shape of a case inside an Assert.Multiple, naming the shape in both assertions. Neither assertion
		/// throws, so one shape's failure does not hide the shapes after it; each reads its own baseline count, so a
		/// shape that ran after a failing one is still measured against the count it started from.
		/// </summary>
		protected void AssertShapeLeavesNoStreams(string shape, string script)
		{
			int before = StreamCount();
			Assert.That(() => ExecuteScript(script), Throws.Nothing, shape + ": the script raised.");
			Assert.That(StreamCount(), Is.EqualTo(before), shape + ": the script left streams behind.");
		}

		/// <summary>
		/// How many streams the script left behind, for a case that compares two shapes against each other rather
		/// than against nought - the shape to reach for when another, open defect makes both shapes leak equally.
		/// </summary>
		protected int StreamsLeftBy(string script)
		{
			int before = StreamCount();
			ExecuteScript(script);
			return StreamCount() - before;
		}

		/// <summary>
		/// Runs the script on the fixture's own process and asserts that the server is holding the same number of
		/// streams afterwards as before. The script must declare and release its own variables, so that the count
		/// is back in balance by the time it returns.
		/// </summary>
		protected void AssertScriptLeavesNoStreams(string script)
		{
			int before = StreamCount();
			ExecuteScript(script);
			Assert.That(StreamCount(), Is.EqualTo(before), "The script left streams behind.");
		}

		/// <summary>
		/// The same, for a script that must raise: the error has to carry the given text, and the count has to be back
		/// in balance afterwards. Asserting the text is what keeps the case honest if the script ever stops raising.
		/// </summary>
		protected void AssertRaisingScriptLeavesNoStreams(string script, string errorText)
		{
			int before = StreamCount();
			Assert.That(() => ExecuteScript(script), Throws.Exception.With.Message.Contains(errorText), "The script did not raise.");
			Assert.That(StreamCount(), Is.EqualTo(before), "The script left streams behind.");
		}
	}
}
