/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Runtime;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// That an error raised while a stack window carrying no locator is current keeps its own message.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Four run-time stack windows carry no locator: the ones the generated comparison of two rows, of a compound scalar
	/// type and of the two inclusion tests of a table comparison run under. The base of the private stack a cursor runs its
	/// operations on was a fifth until this fix gave it the locator current where the cursor was created. Building the
	/// location of an error raised under one of those read the current window's locator straight into
	/// <c>DebugLocator(DebugLocator, int, int)</c>, which dereferences it, and the handler that was asked to *place* the
	/// error threw instead - so the error and everything under it were replaced by "Could not determine the current
	/// location for program &lt;guid&gt;"
	/// (bug-a-runtime-error-inside-a-row-or-table-comparison-loses-its-message).
	/// </para>
	/// <para>
	/// The cursor half is covered by the <c>ErrorLocations</c> D4 coverage script, which is the lowest layer that shows it.
	/// The comparison half has no error a D4 script can raise inside it: a conversion between differing column types is
	/// hoisted out of the generated comparison by <c>DetermineDataType</c>, a user-defined <c>=</c> for a scalar type
	/// cannot be declared because the one generated from its representation already occupies the signature, and a
	/// table-valued column's rows are materialised before the comparison runs. What was observed there was an
	/// engine-internal failure - a read of a row another defect had destroyed. So this case covers the comparison sites at
	/// the layer all four share, which is the only thing they differ in: a window pushed with no locator, and a real plan
	/// node raising under it. Nothing is mocked; the state is built exactly as <c>RowEqualNode.InternalCompare</c> builds
	/// it.
	/// </para>
	/// </remarks>
	[TestFixture]
	public class ErrorLocationTest : InProcessTestFixture
	{
		/// <summary>
		/// One case, not four: <c>RowEqualNode</c>, <c>CompoundScalarEqualNode</c> and <c>TableComparisonNode</c>'s two
		/// inclusion tests differ only in which operator pushed the window.
		/// </summary>
		[Test]
		public void AnErrorUnderAWindowWithNoLocatorKeepsItsOwnMessage()
		{
			ServerExpressionPlan plan = (ServerExpressionPlan)Process.PrepareExpression("ToByte(300)", null);
			try
			{
				Program program = plan.Program;
				program.Start(null);
				try
				{
					// The one-argument overload, which is what the four comparison sites push with: a window whose Locator is null.
					program.Stack.PushWindow(0);
					try
					{
						Exception caught = Assert.Catch(() => program.Code.Execute(program));

						Assert.That(
							FindError(caught, (int)ServerException.Codes.CouldNotDetermineProgramLocation),
							Is.Null,
							"The failure to build a location replaced the error it was asked to place: " + caught.ToString());

						RuntimeException error = (RuntimeException)FindError(caught, (int)RuntimeException.Codes.GeneralConstraintViolation);
						Assert.That(error, Is.Not.Null, caught.ToString());
						Assert.That(error.Message, Does.Contain("outside the range of System.Byte values"));
						// And the error was placed rather than merely survived: the location walked out to the program's own base
						// window, which is the enclosing window with a locator, and carries the failing node's line.
						Assert.That(error.Locator, Does.StartWith(Debug.DebugLocator.ProgramLocatorPrefix + ":"));
						Assert.That(error.Line, Is.GreaterThan(0));
						// And the source it carries was built under that same window: the walk for the operator an error is inside
						// dereferences a window's originator (RuntimeStackWindow.GetOriginatingOperator), which this window has none of,
						// so a walk that did not skip it would have thrown inside the handler describing the error and replaced it. No
						// window here was pushed for an operator call, so the source is the program's own expression, windowed at the
						// failing line - which is the whole of it, numbered, since the expression is one line.
						Assert.That(error.Context, Is.EqualTo("1: ToByte(300)"), "the error does not carry the source it was raised in");
					}
					finally
					{
						program.Stack.PopWindow();
					}
				}
				finally
				{
					program.Stop(null);
				}
			}
			finally
			{
				Process.UnprepareExpression(plan);
			}
		}

		/// <summary>
		/// A script need not start its document: the development environment runs a selection with the locator of the
		/// selection's own start, here line 10 and column 5. Only the script's first line shares its line with what comes
		/// before it, so only there does the column move.
		/// </summary>
		[TestCase("PartWayRuntime", "create operator {0}() : Byte begin result := ToByte(300); end; {0}();", "ToByte", 0, TestName = "AnErrorInAScriptThatStartsPartWayAlongALine(run time, in an operator declared on its first line)")]
		[TestCase("PartWayRuntimeBelow", "create operator {0}() : Byte\r\nbegin\r\n\tresult := ToByte(300);\r\nend; {0}();", "ToByte", 2, TestName = "AnErrorInAScriptThatStartsPartWayAlongALine(run time, on a later line of that operator)")]
		[TestCase("", "ToByte(NoSuchVariable);", "NoSuchVariable", 0, TestName = "AnErrorInAScriptThatStartsPartWayAlongALine(compile time, on its first line)")]
		[TestCase("", "begin\r\n\tToByte(NoSuchVariable);\r\nend;", "NoSuchVariable", 1, TestName = "AnErrorInAScriptThatStartsPartWayAlongALine(compile time, on a later line)")]
		public void AnErrorInAScriptThatStartsPartWayAlongALine(string operatorName, string script, string failing, int lineIndex)
		{
			script = String.Format(script, operatorName);
			IServerScript serverScript = Process.PrepareScript(script, new Debug.DebugLocator("doc:Test:PartWay", 10, 5));
			try
			{
				Exception caught = Assert.Catch(() => serverScript.Execute(null));

				ILocatorException error = null;
				for (Exception exception = caught; exception != null; exception = exception.InnerException)
					if ((exception is ILocatorException) && (((ILocatorException)exception).Line > 0))
						error = (ILocatorException)exception;
				Assert.That(error, Is.Not.Null, caught.ToString());

				int column = script.Split("\r\n")[lineIndex].IndexOf(failing) + 1 + (lineIndex == 0 ? 4 : 0);
				Assert.That(error.Locator + "@" + error.Line + ":" + error.LinePos, Is.EqualTo("doc:Test:PartWay@" + (10 + lineIndex) + ":" + column), caught.ToString());
			}
			finally
			{
				Process.UnprepareScript(serverScript);
			}
		}
	}
}
