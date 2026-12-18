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
	/// server's state with <c>ScriptServerState()</c>, replay it into a *different* server, and prove the five security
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
	/// The first case's two servers are created from nothing and so number their catalog objects identically, which is what
	/// lets its comparison be whole-table: most of a role right assignment's right name is an operator name with that
	/// operator's object ID in it. The second case is the rebuild of an evolved catalog, where those numbers disagree: it
	/// shifts the target's numbering first and then compares the two catalogs' assignments under a key that the numbering
	/// cannot change. The third case needs one server: it is about the rows the script deliberately does not carry. The fourth
	/// is the first case again over security values that hold an apostrophe, which the script has to quote rather than format
	/// into its statements.
	/// </remarks>
	[TestFixture]
	public class StateScriptRoundTripTest
	{
		/// <summary>The security tables the server-state script is responsible for carrying.</summary>
		private static readonly string[] SecurityTables = ["Users", "UserRoles", "UserRightAssignments", "RoleRightAssignments", "DeviceUsers"];

		/// <summary>The two of those whose rows name no catalog object, and so read the same in two differently numbered catalogs.</summary>
		private static readonly string[] NumberingFreeSecurityTables = ["Users", "UserRoles"];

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

		/// <summary>The object whose creation shifts the target catalog's numbering, created in a run of its own.</summary>
		private const string ShiftScript = "create table Shifter { ID : Integer, key { ID } };";

		/// <summary>The operator the renumbered case is about, and the role whose permission on it the rebuild has to carry.</summary>
		private const string ProbeCreationScript =
			"create role ProbeReporters;"
				+ " create operator Probe(const AValue : Integer) : Integer begin result := AValue; end;";

		/// <summary>What a library's own registration script does, and so what both catalogs do for themselves.</summary>
		private const string ProbeGrantScript = "grant usage on Probe(const Integer) to role ProbeReporters;";

		/// <summary>The administrator's decision, made in the exporting catalog only: the one the rebuild used to lose.</summary>
		private const string ProbeRevokeScript = "revoke { Execute } on Probe(const Integer) from role ProbeReporters;";

		/// <summary>The account whose answer the case ends on, carried to the target by the state script rather than created there.</summary>
		private const string ProbeUserScript =
			"CreateUser('ProbeUser', 'Probe User', 'secret');"
				+ " AddUserToRole('ProbeUser', 'ProbeReporters');";

		/// <summary>The same kind of decision made on an account rather than a role, which the script carries through the same helper.</summary>
		/// <remarks>
		/// A suffix other than Execute, so that the account's own assignment cannot be what answers the UserHasRight assertions
		/// below: an account's assignment is consulted ahead of the roles it belongs to, so a grant of Execute here would make
		/// the case pass whatever became of the role's revoke.
		/// </remarks>
		private const string ProbeUserGrantScript = "grant { Alter } on Probe(const Integer) to user 'ProbeUser';";

		/// <summary>
		/// The rebuild of an evolved catalog: the target numbers its catalog objects differently from the server the state
		/// script came from, so a statement naming a right by name - which for an operator's rights embeds that number - means
		/// nothing there. The case asserts the numbering really diverged, that the replay raised nothing, that the two catalogs'
		/// right assignments agree under a key no numbering can change, and that a member of the role is denied the operator in
		/// the rebuilt catalog as it is in the exporting one. The exporting catalog carries one assignment on the operator for an
		/// account as well as one for the role, so that both halves of the script are replayed and compared here.
		/// </summary>
		[Test]
		public void StateScriptReplayedIntoARenumberedServerAppliesOperatorPermissions()
		{
			using (TestServerInstance source = new TestServerInstance(nameof(StateScriptReplayedIntoARenumberedServerAppliesOperatorPermissions) + ".Source"))
			using (TestServerInstance target = new TestServerInstance(nameof(StateScriptReplayedIntoARenumberedServerAppliesOperatorPermissions) + ".Target"))
			{
				// The shift has to be made by an earlier run: creating the extra object in the same run that declares the operator
				// moves the identifier generator past the declaration as well, and the two catalogs then happen to number Probe
				// identically (measured 2026-12-07). A stop raises the generator from the store's own maximum on the way back up.
				target.Server.Start();
				target.ExecuteScript(ShiftScript);
				target.Server.Stop();
				target.Server.Start();

				source.Server.Start();
				source.ExecuteScript(ProbeCreationScript);
				source.ExecuteScript(ProbeGrantScript);
				source.ExecuteScript(ProbeRevokeScript);
				source.ExecuteScript(ProbeUserScript);
				source.ExecuteScript(ProbeUserGrantScript);

				// The rebuild's own order: the libraries and the per-library scripts first, which is what re-grants the right the
				// exporting catalog's administrator took away, and the state script after.
				target.ExecuteScript(ProbeCreationScript);
				target.ExecuteScript(ProbeGrantScript);

				string sourceRight = ProbeExecuteRight(source);
				string targetRight = ProbeExecuteRight(target);
				TestContext.WriteLine("Probe's execute right is {0} in the exporting catalog and {1} in the rebuilt one", sourceRight, targetRight);
				Assert.That
				(
					targetRight,
					Is.Not.EqualTo(sourceRight),
					"the two catalogs numbered Probe identically, so nothing below is a test of a rebuild into a renumbered catalog"
				);

				string stateScript = (string)source.Evaluate("ScriptServerState()");
				TestContext.WriteLine("ScriptServerState() = {0} characters", stateScript.Length);
				Assert.DoesNotThrow(() => target.ExecuteScript(stateScript), "replaying the state script into the renumbered catalog failed");

				foreach (string table in NumberingFreeSecurityTables)
					Assert.That
					(
						ReadTable(target, table),
						Is.EquivalentTo(ReadTable(source, table)),
						table + " differs between the exported server and the server the state script was replayed into"
					);

				Assert.That
				(
					ReadRightAssignments(target, "UserRightAssignments", "User_ID"),
					Is.EquivalentTo(ReadRightAssignments(source, "UserRightAssignments", "User_ID")),
					"the account right assignments differ between the exported server and the server the state script was replayed into"
				);
				Assert.That
				(
					ReadRightAssignments(target, "RoleRightAssignments", "Role_Name"),
					Is.EquivalentTo(ReadRightAssignments(source, "RoleRightAssignments", "Role_Name")),
					"the role right assignments differ between the exported server and the server the state script was replayed into"
				);

				// The assertion a reader believes without reading the key above: the decision the exporting catalog's administrator
				// made is the decision the rebuilt catalog applies.
				Assert.That(source.Evaluate(String.Format("UserHasRight('ProbeUser', '{0}')", sourceRight)), Is.False, "the exporting catalog did not revoke the operator's execute right from the role");
				Assert.That(target.Evaluate(String.Format("UserHasRight('ProbeUser', '{0}')", targetRight)), Is.False, "the rebuilt catalog still lets a member of the role execute the operator, so the revoke did not survive the rebuild");

				// The other half of the fix: where the object is not there, the statement fails rather than writing a row nothing
				// will consult. Only one of the statements naming it is replayed, because the ones before it would fail for reasons
				// of their own against a catalog the script has already been replayed into. There are two, the account's and the
				// role's in that order, and that there are two is what says the account half of the script took this form as well.
				string[] probeStatements = Array.FindAll(stateScript.Split('\n'), line => line.Contains(".General.Probe("));
				Assert.That(probeStatements, Has.Length.EqualTo(2), "the state script does not carry one statement naming the operator for the account and one for the role");
				target.ExecuteScript("drop operator Probe(const Integer);");
				Assert.That
				(
					Assert.Catch(() => target.ExecuteScript(probeStatements[0]), "replaying the statement into a catalog without the operator succeeded").Message,
					Does.Contain("General.Probe"),
					"the failure does not name the operator the statement could not resolve"
				);
			}
		}

		/// <summary>The right assignment the renumbered case's defect left behind in deployed catalogs, which the script must not pass on.</summary>
		private const string InertAssignmentScript =
			"create role InertReader;"
				+ " GrantRightToRole('General.NoSuchRight0000009999Execute', 'InertReader');";

		/// <summary>
		/// The same dead assignment made to an account whose login name holds a line break, which a D4 string literal may carry
		/// and a line comment may not: the account name is written here as a literal spanning two lines, so the value holds a
		/// carriage return and a line feed.
		/// </summary>
		private const string InertAssignmentOnMultiLineAccountScript =
			"CreateUser('n\r\nl', 'Broken Comment', 'secret');"
				+ " GrantRightToUser('General.NoSuchRight0000009999Execute', 'n\r\nl');";

		/// <summary>
		/// The third form the script has for a right assignment: one whose right the Rights table does not hold authorizes
		/// nothing where it stands, so the script says which assignment it dropped rather than carrying a statement that would
		/// write the same dead row into the next catalog - and each export would otherwise add its predecessor's. GrantRightToRole
		/// accepts a right that does not exist, which is how this case makes such a row and how the exports that wrote one made it.
		///
		/// The comment has to stay one line to cost nothing, which is the second thing asserted here: a line comment ends at the
		/// first line break, so an account name carrying one would leave the rest of the sentence standing as a statement and the
		/// whole script would fail to parse, exactly as an unquoted apostrophe in a statement does.
		/// </summary>
		[Test]
		public void StateScriptDropsARightAssignmentThatAuthorizesNothing()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(StateScriptDropsARightAssignmentThatAuthorizesNothing)))
			{
				instance.Server.Start();
				instance.ExecuteScript(InertAssignmentScript);
				instance.ExecuteScript(InertAssignmentOnMultiLineAccountScript);
				Assert.That
				(
					instance.Evaluate("exists (RoleRightAssignments where Right_Name = 'General.NoSuchRight0000009999Execute') and exists (UserRightAssignments where Right_Name = 'General.NoSuchRight0000009999Execute')"),
					Is.True,
					"the assignments this case is about were not written, so nothing below is a test of what the script does with one"
				);

				string stateScript = (string)instance.Evaluate("ScriptServerState()");
				Assert.That
				(
					stateScript,
					Does.Not.Contain("GrantRightToRole('General.NoSuchRight0000009999Execute'"),
					"the script carries a statement that would write the dead row into the catalog it is replayed into"
				);
				Assert.That
				(
					stateScript,
					Does.Contain("// Not carried forward: the grant of right General.NoSuchRight0000009999Execute to role "),
					"the script does not say which assignment it dropped"
				);
				Assert.That
				(
					stateScript,
					Does.Contain("// Not carried forward: the grant of right General.NoSuchRight0000009999Execute to user 'n l' - the catalog has no right of that name.\r\n"),
					"the comment naming the account whose login name holds a line break does not stay on one line, so the rest of its sentence stands as a statement and the script cannot be parsed"
				);
			}
		}

		/// <summary>The role the apostrophe case's account belongs to, created in both catalogs as a rebuild's library scripts would.</summary>
		private const string ApostropheRoleCreationScript = "create role ApostropheReaders;";

		/// <summary>
		/// One account and one device login, with an apostrophe in every value of them that can hold one: the account's login
		/// name and display name, and the device login's name and connection parameters. The other values these statements carry
		/// cannot - a role, right or device name is Name-typed and so a valid identifier, and a stored password is a hash or a
		/// sealed secret, both of which are a marked prefix and base64. The account also has a password, a role membership and a
		/// right of its own, so that one case covers four of the five statements Server.SaveSecurity formats; the fifth, the
		/// administrator's SetEncryptedPassword, carries only the administrator's own name and an encrypted password and is not
		/// reached here, a test instance having no such password. An apostrophe is written doubled in a D4 literal, so each
		/// value below holds exactly one.
		/// <para>
		/// The device login's password is deliberately empty, where it was <c>devpw</c> until security-instance-key. A non-empty
		/// device-user password is sealed under the exporting instance's own key, so the statement the state script carries for
		/// it cannot be replayed into a second instance at all - that refusal is the point of the key, and InstanceSecretKeyTest
		/// is where it is pinned. Nothing of this case's subject is lost: the apostrophes it is about are in the login's name and
		/// its connection parameters, and System.DeviceUsers exposes no password column for the comparison below to read.
		/// </para>
		/// </summary>
		private const string ApostropheSecurityScript =
			"CreateUser('O''Hara', 'J. O''Brien', 'secret');"
				+ " AddUserToRole('O''Hara', 'ApostropheReaders');"
				+ " GrantRightToUser('System.CreateTable', 'O''Hara');"
				+ " CreateDeviceUser('O''Hara', 'Temp', 'dev''id', '', 'Param=O''Brien');";

		/// <summary>
		/// The first case again over values that hold an apostrophe. The script's statements have to quote their values the way
		/// the language requires - doubling the apostrophe - rather than formatting them between apostrophes: an apostrophe
		/// formatted in closes the string literal early, and because a client parses a whole script before running any of it,
		/// the replay then applies *nothing*, not even the statements before the broken one.
		/// </summary>
		[Test]
		public void StateScriptCarriesSecurityValuesContainingApostrophes()
		{
			using (TestServerInstance source = new TestServerInstance(nameof(StateScriptCarriesSecurityValuesContainingApostrophes) + ".Source"))
			using (TestServerInstance target = new TestServerInstance(nameof(StateScriptCarriesSecurityValuesContainingApostrophes) + ".Target"))
			{
				source.Server.Start();
				target.Server.Start();

				source.ExecuteScript(ApostropheRoleCreationScript);
				source.ExecuteScript(ApostropheSecurityScript);

				string stateScript = (string)source.Evaluate("ScriptServerState()");
				TestContext.WriteLine("ScriptServerState() = {0} characters", stateScript.Length);

				target.ExecuteScript(ApostropheRoleCreationScript);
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

		/// <summary>The name of Probe's execute right in this catalog: the operator's catalog name, identifier and all, plus the suffix.</summary>
		private static string ProbeExecuteRight(TestServerInstance instance)
		{
			List<string> names = ReadCursor(instance, "select Operators where OperatorName = 'General.Probe'", row => Text(row, "Name"));
			Assert.That(names, Has.Count.EqualTo(1), "General.Probe is not declared exactly once in this catalog");
			return names[0] + "Execute";
		}

		/// <summary>
		/// Every row of a right-assignment table as a sorted list of strings, each describing its grantee, its flag and its
		/// right in terms two catalogs with different object numbering agree on.
		/// </summary>
		private static List<string> ReadRightAssignments(TestServerInstance instance, string table, string granteeColumn)
		{
			Dictionary<string, string> rightDescriptions = StableRightDescriptions(instance);
			List<string> rows = [];
			foreach (string[] assignment in ReadCursor(instance, "select " + table, row => new string[] { Text(row, granteeColumn), Text(row, "Right_Name"), Text(row, "IsGranted") }))
			{
				string description;
				if (!rightDescriptions.TryGetValue(assignment[1], out description))
					description = assignment[1] + " (no Rights row)";
				rows.Add(String.Format("{0} = {1}, Right = {2}, IsGranted = {3}", granteeColumn, assignment[0], description, assignment[2]));
			}

			rows.Sort(StringComparer.Ordinal);
			return rows;
		}

		/// <summary>
		/// Every right of the catalog, keyed by the name it has here and described in terms that survive a rebuild: an object
		/// right by the stable identity of its object plus the suffix that made it a right of that object, a standalone right by
		/// its own name, which is author-given and so already stable.
		/// </summary>
		/// <remarks>
		/// An object right's name is its object's catalog name plus the suffix, and of the object kinds that own rights only an
		/// operator's catalog name embeds the identifier the server handed it - which is the whole subject of the renumbered
		/// case - so an operator is identified the way its declaration names it, by operator name and signature.
		/// </remarks>
		private static Dictionary<string, string> StableRightDescriptions(TestServerInstance instance)
		{
			Dictionary<string, string> objectNames = ReadPairs(instance, "select CatalogObjects { ID, Name }", "ID", "Name");
			Dictionary<string, string> operatorIdentities = ReadPairs(instance, "select Operators add { (OperatorName + Signature) Identity } { ID, Identity }", "ID", "Identity");

			Dictionary<string, string> descriptions = [];
			foreach (string[] right in ReadCursor(instance, "select Rights { Name, Catalog_Object_ID }", row => new string[] { Text(row, "Name"), Text(row, "Catalog_Object_ID") }))
			{
				string objectName;
				if (!objectNames.TryGetValue(right[1], out objectName))
				{
					// A standalone right, whose Catalog_Object_ID is -1 and so matches no catalog object.
					descriptions.Add(right[0], right[0]);
					continue;
				}

				string identity;
				if (!operatorIdentities.TryGetValue(right[1], out identity))
					identity = objectName;
				descriptions.Add(right[0], identity + right[0].Substring(objectName.Length));
			}
			return descriptions;
		}

		/// <summary>
		/// Every row of a catalog table as a sorted list of strings. Every column is included, named in the text, so that a
		/// column added to one of these tables is compared without this fixture being told about it.
		/// </summary>
		private static List<string> ReadTable(TestServerInstance instance, string table)
		{
			List<string> rows = ReadCursor(instance, "select " + table, Describe);
			rows.Sort(StringComparer.Ordinal);
			return rows;
		}

		/// <summary>A two-column read as a dictionary, for the lookups the stable right description is built from.</summary>
		private static Dictionary<string, string> ReadPairs(TestServerInstance instance, string expression, string keyColumn, string valueColumn)
		{
			Dictionary<string, string> pairs = [];
			foreach (string[] pair in ReadCursor(instance, expression, row => new string[] { Text(row, keyColumn), Text(row, valueColumn) }))
				pairs.Add(pair[0], pair[1]);
			return pairs;
		}

		/// <summary>Reads every row of a D4 expression through IServerProcess.OpenCursor, as Server.SaveSecurity itself does.</summary>
		private static List<T> ReadCursor<T>(TestServerInstance instance, string expression, Func<IRow, T> read)
		{
			List<T> rows = [];
			IServerSession session = instance.Connect();
			try
			{
				IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
				try
				{
					IServerCursor cursor = process.OpenCursor(expression, null);
					try
					{
						while (cursor.Next())
							using (IRow row = cursor.Select())
								rows.Add(read(row));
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
				description.Append(Text(row, index));
			}
			return description.ToString();
		}

		/// <summary>One column of a row as text, by name.</summary>
		private static string Text(IRow row, string columnName)
		{
			return Text(row, row.IndexOfColumn(columnName));
		}

		/// <summary>One column of a row as text, with a nil distinguishable from every value these tables hold.</summary>
		private static string Text(IRow row, int index)
		{
			return row.HasValue(index) ? Convert.ToString(row[index], CultureInfo.InvariantCulture) : "<nil>";
		}
	}
}
