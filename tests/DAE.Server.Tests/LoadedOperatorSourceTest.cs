/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What an operator keeps of the text it was written with once it has been loaded from the catalog store, which is the
	/// state every operator is in after a server restart.
	/// </summary>
	/// <remarks>
	/// The defect these pin: the main <c>Compiler.Compile</c> overload pushed the source context it was given
	/// unconditionally, so a caller that pushed the script it was about to compile and then called an overload taking no
	/// source context had its own context hidden by a null for the whole of that compile.
	/// <c>ServerCatalogDeviceSession.LoadPersistentObject</c> - the path every catalog object takes when it is loaded from
	/// the store - is one of the two callers that do that, and everything
	/// <c>Compiler.ProcessSourceContext</c> does is conditioned on there being a source context. So a loaded operator was
	/// given no declaration or body text, lost the debug locator stored with it, and compiled at an offset of zero.
	/// See fix-a-nested-compile-hides-the-script-being-compiled.
	/// The application-transaction arm of that fix - <c>ApplicationTransaction.AddOperator</c>, the other such caller - is
	/// the same two lines of <c>ProcessSourceContext</c> reached from a second place and is covered by inspection; so is
	/// the aggregate-operator half of <c>ProcessSourceContext</c>, which takes the same branch on the same condition.
	/// Each case has a TestServerInstance of its own because it stops and starts the server.
	/// </remarks>
	[TestFixture]
	public class LoadedOperatorSourceTest
	{
		/// <summary>
		/// The text is the author's, not a reconstruction of it: a comment and the spacing inside the body are things no
		/// emission rebuilt from the compiled nodes can contain, so they are what tells the two apart.
		/// </summary>
		/// <remarks>
		/// The creation script deliberately ends at the operator's <c>end</c>, with no statement terminator and no newline
		/// after it. That is the shape that puts <c>SourceUtility.CopySection</c> - which walks the script by character
		/// with no bounds check - at the last character of the script it copies out of.
		/// </remarks>
		[Test]
		public void AnOperatorKeepsTheTextItWasWrittenWithAcrossARestart()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(AnOperatorKeepsTheTextItWasWrittenWithAcrossARestart)))
			{
				instance.Server.Start();
				instance.ExecuteScript
				(
					"create operator ProbeKeepsItsText() : Integer\r\n" +
					"begin\r\n" +
					"\t// The author's own comment, which no emission rebuilt from the compiled form can contain.\r\n" +
					"\tresult := 1   +   2;\r\n" +
					"end"
				);

				instance.Server.Stop();
				instance.Server.Start();

				// Calling it is what loads it from the catalog store.
				Assert.That((int)instance.Evaluate("ProbeKeepsItsText()"), Is.EqualTo(3), "The operator loaded from the catalog store does not run.");

				string script = (string)instance.Evaluate("Script('ProbeKeepsItsText()')");
				Assert.That
				(
					script,
					Does.Contain("The author's own comment"),
					"The operator was scripted from its compiled form rather than from the text it was written with:\r\n" + script
				);
				Assert.That(script, Does.Contain("1   +   2"), "The body text came back reformatted, so it was rebuilt rather than kept:\r\n" + script);
			}
		}

		/// <summary>
		/// The position recorded for the operator survives the load. It is what a run-time error inside the operator is
		/// placed against and what the debugger steps through, and it is stored in the operator's <c>DAE.Locator</c>
		/// metadata tag - which the compiler reads back only where the compile has a source context. Without it a loaded
		/// operator's position was the bare <c>operator:&lt;name&gt;@0:0</c>, which names no document and no line.
		/// </summary>
		[Test]
		public void AnOperatorLoadedFromTheCatalogKeepsItsRecordedPosition()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(AnOperatorLoadedFromTheCatalogKeepsItsRecordedPosition)))
			{
				instance.Server.Start();

				// The locator a client gives a script names a document and the line in it the script starts at, in the form
				// the development environment and library registration both use (DocumentDesignBuffer.GetLocatorName,
				// LibraryUtility.RegisterDocumentLocator). The operator starts on the script's third line, so the position
				// recorded for it is the locator's own line plus two.
				ExecuteScript
				(
					instance,
					"// A script standing in for a document a client would have given the server.\r\n" +
					"// The operator below starts on the next line.\r\n" +
					"create operator ProbeLocated() : Integer\r\n" +
					"begin\r\n" +
					"\tresult := 4;\r\n" +
					"end;\r\n",
					new Debug.DebugLocator("doc:General:ProbeDocument", 1, 1)
				);

				instance.Server.Stop();
				instance.Server.Start();

				Assert.That((int)instance.Evaluate("ProbeLocated()"), Is.EqualTo(4), "The operator loaded from the catalog store does not run.");

				Schema.Operator operatorValue = ResolveOperator(instance, "ProbeLocated");
				Assert.That(operatorValue.Locator, Is.Not.Null, "The operator loaded from the catalog store carries no locator at all.");
				Assert.That
				(
					operatorValue.Locator.ToString(),
					Is.EqualTo("doc:General:ProbeDocument@3:1"),
					"The operator loaded from the catalog store did not keep the position it was stored with."
				);
			}
		}

		/// <summary>Runs D4 on a session and process of its own, as the instance's own helper does, but with a debug locator for the script.</summary>
		private static void ExecuteScript(TestServerInstance instance, string script, Debug.DebugLocator locator)
		{
			IServerSession session = instance.Connect();
			try
			{
				IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
				try
				{
					IServerScript localScript = process.PrepareScript(script, locator);
					try
					{
						localScript.Execute(null);
					}
					finally
					{
						process.UnprepareScript(localScript);
					}
				}
				finally
				{
					session.StopProcess(process);
				}
			}
			finally
			{
				instance.Server.Disconnect(session);
			}
		}

		/// <summary>Finds the test's own operator by its unqualified name, which is how the script names it.</summary>
		private static Schema.Operator ResolveOperator(TestServerInstance instance, string name)
		{
			foreach (Schema.Object objectValue in instance.Server.Catalog)
			{
				Schema.Operator operatorValue = objectValue as Schema.Operator;
				if (operatorValue != null && Schema.Object.Unqualify(operatorValue.OperatorName) == name)
					return operatorValue;
			}

			Assert.Fail("the test's own operator " + name + " is not in the catalog.");
			return null;
		}
	}
}
