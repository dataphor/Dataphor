/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Runtime;
using Alphora.Dataphor.DAE.Runtime.Data;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// That the system rights the engine's own constants declare are exactly the rights a newly created catalog holds for
	/// operations that belong to no catalog object.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The guard that the omission this fixture was written for could not have survived. Two of the sixteen system-right
	/// constants in <see cref="Schema.RightNames"/> - <c>System.CreateServer</c> and <c>System.CreateRight</c> - were never
	/// inserted by <c>Server.InternalRegisterCoreSystemObjects</c>, and the catalog store answers granted for a right it
	/// cannot find, so the two statements they protect were open to every account with no right object an administrator
	/// could revoke. Nothing in the build or the suite could notice, and the same mistake is available to anyone adding a
	/// seventeenth constant.
	/// </para>
	/// <para>
	/// No library at all: the System rights are a function of the engine, and a registered library creates rights of its
	/// own, some of which also belong to no catalog object.
	/// </para>
	/// </remarks>
	[TestFixture]
	public class SystemRightRegistrationTest : InProcessTestFixture
	{
		[Test]
		public void TestEverySystemRightIsRegistered()
		{
			List<string> registered = SystemRightsInTheCatalog();
			List<string> declared = DeclaredSystemRights();

			Assert.Multiple
			(
				() =>
				{
					Assert.That(declared.Except(registered, StringComparer.Ordinal), Is.Empty, "Declared in Schema.RightNames and missing from the catalog");
					Assert.That(registered.Except(declared, StringComparer.Ordinal), Is.Empty, "In the catalog with no catalog object and not declared in Schema.RightNames");
				}
			);
		}

		/// <summary>
		/// The system rights the engine declares, read from <see cref="Schema.RightNames"/> rather than listed again here: a
		/// second hand-written list is the thing this test exists to do without.
		/// </summary>
		/// <remarks>
		/// The rule is on each constant's *value*, not on where it is declared or in what order: the same class also holds
		/// the object-right suffixes (<c>Alter</c>, <c>Drop</c>, <c>Execute</c>, ...), which are bare words qualified with an
		/// object's name at each use, so a value in the <c>System</c> namespace is what tells a server right from a suffix. A
		/// system right declared outside that namespace would escape this test; the engine has none, every right it creates
		/// for itself belonging to the System library.
		/// </remarks>
		private static List<string> DeclaredSystemRights()
		{
			return
				typeof(Schema.RightNames).GetFields(BindingFlags.Public | BindingFlags.Static)
					.Where(field => field.IsLiteral && field.FieldType == typeof(string))
					.Select(field => (string)field.GetRawConstantValue())
					.Where(name => name.StartsWith("System.", StringComparison.Ordinal))
					.OrderBy(name => name, StringComparer.Ordinal)
					.ToList();
		}

		/// <summary>The names of the rights in the catalog that belong to no catalog object.</summary>
		/// <remarks>
		/// The sign of <c>Catalog_Object_ID</c> is the discriminator rather than a pattern in the name: a right created for
		/// an operation with no object stores -1, while every object right carries its object's id - and a bare server's
		/// Rights table is otherwise some thousands of object rights, one set per operator and type the engine declares.
		/// </remarks>
		private List<string> SystemRightsInTheCatalog()
		{
			var result = new List<string>();
			IServerCursor cursor = Process.OpenCursor("select Rights where Catalog_Object_ID < 0 over { Name } order by { Name }", null);
			try
			{
				while (cursor.Next())
					using (IRow row = cursor.Select())
						result.Add((string)row["Name"]);
			}
			finally
			{
				Process.CloseCursor(cursor);
			}
			return result;
		}
	}

	/// <summary>
	/// What the two rights the catalog now creates are worth: an ordinary account still runs both the statements they
	/// protect, as it did when neither right existed, and revoking one from the role every account is in now actually
	/// refuses the statement - which is the whole of what creating them buys.
	/// </summary>
	/// <remarks>
	/// A fixture of its own rather than a second case beside the guard above, because <c>create right</c> adds a row to the
	/// very set that guard compares: the right an account creates belongs to no catalog object either.
	/// </remarks>
	[TestFixture]
	public class SystemRightRevocationTest : InProcessTestFixture
	{
		private const string UserID = "RevocationUser";
		private const string Password = "pw";

		/// <summary>The link names a host nothing answers on: the statement is what is being tested, and it connects to nothing.</summary>
		private const string CreateServerStatement =
			"create server {0} tags {{ HostName = 'localhost', InstanceName = 'Nowhere', OverridePortNumber = '1' }};";

		[Test]
		public void TestTheNewRightsAreGrantedUntilRevoked()
		{
			// Separate statements on purpose, not one script. CreateUser adds the account to the User role in the current
			// transaction, and the session ExecuteAs opens authenticates as the account but cannot see an uncommitted role
			// membership - so an ExecuteAs nested in the same statement is refused every right the role grants, for a reason
			// that has nothing to do with this test. The ServerLink coverage script is run batch by batch for the same reason.
			ExecuteScript(String.Format("CreateUser('{0}', 'Revocation User', '{1}');", UserID, Password));

			ExecuteAs("create right RevocationUserRight;");
			ExecuteAs(String.Format(CreateServerStatement, "GrantedLink"));

			ExecuteScript("RevokeRightFromRole('System.CreateServer', 'System.User');");

			Exception exception = Assert.Catch(() => ExecuteAs(String.Format(CreateServerStatement, "RefusedLink")));
			Assert.That(FindError(exception, (int)ServerException.Codes.UnauthorizedRight), Is.Not.Null, exception.ToString());

			// The other right is untouched by that revoke: one right, one statement.
			ExecuteAs("create right SecondRevocationUserRight;");
		}

		/// <summary>The statement run in a session of the test account's own, which is the only way a right check reaches a user other than Admin.</summary>
		private void ExecuteAs(string statement)
		{
			ExecuteScript(String.Format("ExecuteAs(\"{0}\", '{1}', '{2}');", statement, UserID, Password));
		}
	}
}
