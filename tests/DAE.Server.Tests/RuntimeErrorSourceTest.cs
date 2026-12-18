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
	/// The source text a run-time error raised inside a stored operator carries, after a restart has made the call load that
	/// operator from the catalog store.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The case the run-time half of "an error carries the source it came from" exists for: a line and a column say nothing
	/// to anyone who is not looking at the script, and nobody is looking at the script of an operator the catalog loaded. The
	/// restart is what makes it that case rather than a client's own script - a call in the run that created the operator
	/// finds it in memory with the text the client sent still attached, and proves nothing about the stored form.
	/// </para>
	/// <para>
	/// What reads the text is the author's own comment, which no emission rebuilt from the compiled nodes can contain - the
	/// trick <c>LoadedOperatorSourceTest</c> reads the stored declaration with. A run-time error inside an operator body
	/// carries the whole declaration rather than a window round the failing line, because a node of an operator body carries
	/// a line relative to the declaration where <c>SetLineInfo</c> set it and an absolute one where the compiler's two
	/// fallback sites did: see the NOTE at <c>Program.GetSourceContext</c> and
	/// bug-an-error-inside-an-operator-body-is-reported-at-the-wrong-line.
	/// </para>
	/// <para>
	/// A TestServerInstance of its own because it stops and starts the server.
	/// </para>
	/// </remarks>
	[TestFixture]
	public class RuntimeErrorSourceTest
	{
		[Test]
		public void AnErrorInsideAStoredOperatorCarriesThatOperatorsSourceAfterARestart()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(AnErrorInsideAStoredOperatorCarriesThatOperatorsSourceAfterARestart)))
			{
				instance.Server.Start();
				instance.ExecuteScript
				(
					"create operator ProbeFailsAtRunTime() : Byte\r\n" +
					"begin\r\n" +
					"\t// The author's own comment, which no emission rebuilt from the compiled form can contain.\r\n" +
					"\tresult := ToByte(300);\r\n" +
					"end"
				);

				instance.Server.Stop();
				instance.Server.Start();

				// Calling it is what loads it from the catalog store.
				Exception caught = Assert.Catch(() => instance.Evaluate("ProbeFailsAtRunTime()"));

				RuntimeException error = (RuntimeException)InProcessTestFixture.FindError(caught, (int)RuntimeException.Codes.GeneralConstraintViolation);
				Assert.That(error, Is.Not.Null, "the call did not raise the constraint violation the operator body raises: " + caught.ToString());
				Assert.That(error.Message, Does.Contain("outside the range of System.Byte values"));
				Assert.That
				(
					error.Context,
					Does.Contain("The author's own comment"),
					"the error carries no source text from the operator it was raised inside:\r\n" + error.Context
				);
				// The whole declaration, its header included, which is what makes the text readable as an operator at all.
				Assert.That(error.Context, Does.Contain("create operator ProbeFailsAtRunTime"));
				// And it reaches what a person actually reads: every client shows the details, and so does GetDetailedErrorDescription.
				Assert.That(error.GetDetails(), Does.Contain("Source:"));
				Assert.That(error.GetDetails(), Does.Contain("The author's own comment"));
				}
		}
	}
}
