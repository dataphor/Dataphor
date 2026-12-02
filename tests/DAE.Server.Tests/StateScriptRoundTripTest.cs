/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Runtime;
using Alphora.Dataphor.DAE.Runtime.Data;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// WS4's rebuild workflow (docs/modernization-plan.md#ws4-catalog-store), the half a restart cannot show: export one
	/// server's state with <c>ScriptServerState()</c>, replay it into a *different* server, and prove the four security
	/// tables come back row for row.
	/// </summary>
	/// <remarks>
	/// StoreRebuildWorkflowTest next door stops and starts one server, so it proves only that the catalog store round-trips -
	/// which is why bug-a-catalog-rebuild-loses-every-permission-given-to-a-role stayed invisible: Server.SaveSecurity emitted
	/// each account's right assignments and no role's, and a restart reads the store rather than the script.
	///
	/// The assertions compare whole tables rather than the handful of rows the case creates, deliberately: that is what makes
	/// this fixture catch the *next* piece of security state the script forgets as well as the one it was written for.
	///
	/// Both servers here are created from nothing and so number their catalog objects identically, which is what lets the
	/// comparison be whole-table: most of a role right assignment's right name is an operator name with that operator's object
	/// ID in it. A rebuild of an evolved catalog is the case this fixture therefore cannot show, and it is still broken - see
	/// bug-a-rebuild-still-loses-role-permissions-on-operators.
	/// </remarks>
	[TestFixture]
	public class StateScriptRoundTripTest
	{
		/// <summary>The security tables the server-state script is responsible for carrying.</summary>
		private static readonly string[] SecurityTables = ["Users", "UserRoles", "UserRightAssignments", "RoleRightAssignments"];

		/// <summary>
		/// The roles the case needs, as a rebuild would create them: a real rebuild replays the libraries and the per-library
		/// exports, which carry the roles an application's own scripts created, before the state script - and the state
		/// script's own AddUserToRole needs the role to exist for the same reason.
		/// </summary>
		private const string RoleCreationScript =
			"create role RoundTripReader;"
				+ " create role RoundTripWriter;";

		/// <summary>
		/// One of each kind of security decision the script has to carry: a right granted to a role, a right revoked from a
		/// role, a right revoked from System.User (which every account belongs to, and which a filter on role name would
		/// lose), a right granted to a role and then reverted (no row, so no statement), and an account with a password, a
		/// role membership and a right of its own.
		/// </summary>
		private const string SecurityDecisionsScript =
			"GrantRightToRole('System.CreateUser', 'RoundTripReader');"
				+ " RevokeRightFromRole('System.CreateRole', 'RoundTripReader');"
				+ " RevokeRightFromRole('System.CreateServer', 'System.User');"
				+ " GrantRightToRole('System.CreateType', 'RoundTripWriter');"
				+ " RevertRightForRole('System.CreateType', 'RoundTripWriter');"
				+ " CreateUser('RoundTripUser', 'Round Trip User', 'secret');"
				+ " AddUserToRole('RoundTripUser', 'RoundTripReader');"
				+ " GrantRightToUser('System.CreateTable', 'RoundTripUser');";

		[Test]
		public void StateScriptReplayedIntoAnotherServerReproducesSecurity()
		{
			using (TestServerInstance source = new TestServerInstance(nameof(StateScriptReplayedIntoAnotherServerReproducesSecurity) + ".Source"))
			using (TestServerInstance target = new TestServerInstance(nameof(StateScriptReplayedIntoAnotherServerReproducesSecurity) + ".Target"))
			{
				source.Server.Start();
				target.Server.Start();

				source.ExecuteScript(RoleCreationScript);
				source.ExecuteScript(SecurityDecisionsScript);

				string stateScript = (string)source.Evaluate("ScriptServerState()");
				TestContext.WriteLine("ScriptServerState() = {0} characters", stateScript.Length);

				target.ExecuteScript(RoleCreationScript);
				target.ExecuteScript(stateScript);

				foreach (string table in SecurityTables)
					Assert.That
					(
						ReadTable(target, table),
						Is.EquivalentTo(ReadTable(source, table)),
						table + " differs between the exported server and the server the state script was replayed into"
					);
			}
		}

		/// <summary>
		/// Every row of a catalog table as a sorted list of strings, read through IServerProcess.OpenCursor as
		/// Server.SaveSecurity itself does. Every column is included, named in the text, so that a column added to one of these
		/// tables is compared without this fixture being told about it.
		/// </summary>
		private static List<string> ReadTable(TestServerInstance instance, string table)
		{
			List<string> rows = [];
			IServerSession session = instance.Connect();
			try
			{
				IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
				try
				{
					IServerCursor cursor = process.OpenCursor("select " + table, null);
					try
					{
						while (cursor.Next())
							using (IRow row = cursor.Select())
								rows.Add(Describe(row));
					}
					finally
					{
						process.CloseCursor(cursor);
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

			rows.Sort(StringComparer.Ordinal);
			return rows;
		}

		/// <summary>A row as <c>Column = value</c> pairs, so that a failure names the columns that differ.</summary>
		private static string Describe(IRow row)
		{
			StringBuilder description = new StringBuilder();
			for (int index = 0; index < row.DataType.Columns.Count; index++)
			{
				if (index > 0)
					description.Append(", ");
				description.Append(row.DataType.Columns[index].Name);
				description.Append(" = ");
				description.Append(row.HasValue(index) ? Convert.ToString(row[index], CultureInfo.InvariantCulture) : "<nil>");
			}
			return description.ToString();
		}
	}
}
