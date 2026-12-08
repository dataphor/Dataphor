/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// An operator whose body grants or revokes a right on a catalog object, called after the server has restarted. After a
	/// restart the operator is not in memory: the first call deserializes it from the catalog store, which compiles its body,
	/// and the loader requires every object that compilation resolves to have been loaded first, from the operator's recorded
	/// dependencies (ServerCatalogDeviceSession.ResolveCatalogObject, error 113243 ObjectAlreadyLoading otherwise).
	/// </summary>
	/// <remarks>
	/// The defect this pins: the target of a grant, revoke or revert was resolved without being attached as a dependency
	/// (Compiler.CompileSecurityStatement), so it was not among the operator's dependencies, was not loaded first, and the
	/// call failed with "Errors occurred while attempting to deserialize catalog object id (n)" caused by 113243. Called in
	/// the same server run that created it, the operator works, because nothing has to be loaded. The defect is as old as
	/// 3.1. See bug-an-operator-that-grants-on-a-table-cannot-be-loaded-after-a-restart.
	/// Each case has a TestServerInstance of its own because it stops and starts the server.
	/// </remarks>
	[TestFixture]
	public class GrantInOperatorReloadTest
	{
		[Test]
		public void AnOperatorThatGrantsOnATableRunsAfterARestart()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(AnOperatorThatGrantsOnATableRunsAfterARestart)))
			{
				instance.Server.Start();
				instance.ExecuteScript
				(
					"CreateRole('ProbeRole');\r\n" +
					"create table ProbeTable { ID : Integer, key { ID } };\r\n" +
					"create operator ProbeGrantSelect()\r\n" +
					"begin\r\n" +
					"\tgrant { Select } on ProbeTable to role ProbeRole;\r\n" +
					"end;\r\n"
				);

				instance.Server.Stop();
				instance.Server.Start();

				Assert.DoesNotThrow(() => instance.ExecuteScript("ProbeGrantSelect();"), "An operator that grants on a table could not be called after a restart.");
				Assert.That((bool)instance.Evaluate("RoleHasRight('General.ProbeRole', 'General.ProbeTableSelect')"), Is.True, "The operator ran but the role does not have the right.");
			}
		}

		/// <summary>
		/// The second arm: an operator loaded from the catalog store carries no declaration text, so Script and every other
		/// emission rebuild its body from the compiled nodes (Operator.EmitStatement). A grant compiled to bare calls of the
		/// right operators, which emit as expressions where a statement belongs, so emitting such an operator failed with
		/// "Unknown statement class "CallExpression"" - which is what dataphor catalog verify reports. The script is also
		/// run back in, because emitted text that does not compile would be no better.
		/// </summary>
		[Test]
		public void AnOperatorThatGrantsCanBeScriptedAfterARestartAndTheScriptRunsBackIn()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(AnOperatorThatGrantsCanBeScriptedAfterARestartAndTheScriptRunsBackIn)))
			{
				instance.Server.Start();
				instance.ExecuteScript
				(
					"CreateRole('ProbeRole');\r\n" +
					"create table ProbeTable { ID : Integer, key { ID } };\r\n" +
					"create operator ProbeGrantSelect()\r\n" +
					"begin\r\n" +
					"\tgrant { Select } on ProbeTable to role ProbeRole;\r\n" +
					"\tgrant usage on ProbeTable to role ProbeRole;\r\n" +
					"end;\r\n"
				);

				instance.Server.Stop();
				instance.Server.Start();

				string script = null;
				Assert.DoesNotThrow(() => script = (string)instance.Evaluate("Script('ProbeGrantSelect()')"), "An operator that grants on a table could not be scripted after a restart.");

				instance.ExecuteScript("drop operator ProbeGrantSelect();");
				Assert.DoesNotThrow(() => instance.ExecuteScript(script), "The script emitted for the operator does not run back in:\r\n" + script);
				Assert.DoesNotThrow(() => instance.ExecuteScript("ProbeGrantSelect();"), "The operator recreated from its script could not be called.");
				Assert.That((bool)instance.Evaluate("RoleHasRight('General.ProbeRole', 'General.ProbeTableSelect')"), Is.True, "The recreated operator ran but the role does not have the right.");
			}
		}

		/// <summary>The usage form resolves its target the same way and emits one right per kind of access.</summary>
		[Test]
		public void AnOperatorThatGrantsUsageOnATableRunsAfterARestart()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(AnOperatorThatGrantsUsageOnATableRunsAfterARestart)))
			{
				instance.Server.Start();
				instance.ExecuteScript
				(
					"CreateRole('ProbeRole');\r\n" +
					"create table ProbeTable { ID : Integer, key { ID } };\r\n" +
					"create operator ProbeGrantUsage()\r\n" +
					"begin\r\n" +
					"\tgrant usage on ProbeTable to role ProbeRole;\r\n" +
					"end;\r\n"
				);

				instance.Server.Stop();
				instance.Server.Start();

				Assert.DoesNotThrow(() => instance.ExecuteScript("ProbeGrantUsage();"), "An operator that grants usage on a table could not be called after a restart.");
			}
		}

		/// <summary>
		/// The change an application can notice, recorded in the D4 language migration notes: the operator now depends on the
		/// object it grants on, so that object cannot be dropped from under it. Before, the drop went through and left an
		/// operator that no longer compiled.
		/// </summary>
		[Test]
		public void TheObjectAnOperatorGrantsOnCannotBeDroppedFromUnderIt()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(TheObjectAnOperatorGrantsOnCannotBeDroppedFromUnderIt)))
			{
				instance.Server.Start();
				instance.ExecuteScript
				(
					"CreateRole('ProbeRole');\r\n" +
					"create table ProbeTable { ID : Integer, key { ID } };\r\n" +
					"create operator ProbeGrantSelect()\r\n" +
					"begin\r\n" +
					"\tgrant { Select } on ProbeTable to role ProbeRole;\r\n" +
					"end;\r\n"
				);

				Assert.Throws(Is.InstanceOf<Exception>(), () => instance.ExecuteScript("drop table ProbeTable;"), "The table an operator grants on was dropped from under it.");

				instance.ExecuteScript("drop operator ProbeGrantSelect(); drop table ProbeTable;");
				Assert.That((bool)instance.Evaluate("exists (Objects where Name = 'General.ProbeTable')"), Is.False, "Dropping the operator first did not let the table go.");
			}
		}
	}
}
