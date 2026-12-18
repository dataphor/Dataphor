/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

using Alphora.Dataphor.TestFixtures;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// Whose rights a library's upgrade scripts run with: the library's owner, even when that owner is an ordinary account
	/// with a password of its own. See security-connect-as-trusted.
	/// </summary>
	/// <remarks>
	/// Why this is C# and not a section of LibraryUpgrades.d4. Every library that script creates is owned by Admin, the user
	/// the coverage run itself is, and Admin is exempt from every rights check (ServerCatalogDeviceSession.UserHasRight), so
	/// no section of it can tell a session running as the owner from a session running as Admin. The owner here is a user
	/// created for the case, and the library is registered from that user's own session, because the owner of a loaded
	/// library is whoever registered it - there is no operator that reassigns one.
	///
	/// What the non-empty password is for. 3.1 ran a library's upgrade scripts by recovering the owner's password out of the
	/// catalog, putting it in a SessionInfo and letting the ordinary Connect validate it against the same stored value. Every
	/// library owner's password being empty in practice, that round trip would have gone on appearing to work had it been
	/// replaced by anything that still validated a password - so the account here is given one, and the case fails with
	/// InvalidPassword rather than silently proving nothing. The premise assertion below is what pins that the account really
	/// has a password; without it a later change to the fixture could quietly empty it and leave the case toothless.
	///
	/// The grants, and why there are so many. The System.User role every new account joins carries none of what the upgrade
	/// driver script (LibraryNodes.InternalUpgradeLibrary) needs beyond the transaction and SetLibrary operators: not
	/// UpgradeVersions, not LoadUpgrade, not LogMessage, not writing the LibraryVersions row, and not the catalog device's
	/// own write right, which the CatalogUser role carries and nobody joins by default. That is a property of the shipped
	/// rights rather than of this fixture - an installation with non-Admin library owners has to grant the same set, and
	/// Admin needs none of it because Admin is exempt from every check. RegisterLibrary is for the registration step above.
	///
	/// The upgrade is made pending the way LibraryUpgrades.d4 makes one pending: InjectUpgrade writes the script and carries
	/// both version numbers to 1.0.1, then the recorded version is put back to 1.0.0, which stands for "the files of a newer
	/// version arrived and the server was restarted on them". LibraryUpgradeRestartTest is the fixture that produces that
	/// state honestly, by rewriting the descriptor on disk across a restart; this case is about who runs the script, not
	/// about how the state arises, so it takes the cheaper stand-in.
	/// </remarks>
	[TestFixture]
	public class LibraryUpgradeOwnerTest
	{
		private const string OwnerUserID = "UpgradeOwner";

		/// <summary>Anything but the empty string: see the remarks on the fixture.</summary>
		private const string OwnerPassword = "a password of its own";

		private const string LibraryName = "UpgradeOwned";

		/// <summary>
		/// A library owned by an ordinary account upgrades, and its upgrade script sees that account as the session's user.
		/// </summary>
		[Test]
		public void AnUpgradeRunsAsTheLibrarysOwner()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(AnUpgradeRunsAsTheLibrarysOwner)))
			{
				instance.Server.Start();

				instance.ExecuteScript
				(
					String.Format("CreateUser('{0}', 'Upgrade Owner', '{1}');", OwnerUserID, OwnerPassword)
						+ String.Format(" grant usage on RegisterLibrary(Name) to user '{0}';", OwnerUserID)
						+ String.Format(" grant usage on UpgradeVersions(Name) to user '{0}';", OwnerUserID)
						+ String.Format(" grant usage on LoadUpgrade(Name, VersionNumber) to user '{0}';", OwnerUserID)
						+ String.Format(" grant usage on Diagnostics.LogMessage(String) to user '{0}';", OwnerUserID)
						+ String.Format(" AddUserToRole('{0}', 'CatalogUser');", OwnerUserID)
						+ String.Format(" grant {{ Insert, Update }} on LibraryVersions to user '{0}';", OwnerUserID)
						+ String.Format(" CreateLibrary(LibraryDescriptor('{0}', VersionNumber(1, 0, 0), \"\", list(FileReference){{}}, list(LibraryReference){{}}));", LibraryName)
				);

				ServerException refused = Assert.Throws<ServerException>
				(
					() => instance.Server.Connect(new SessionInfo(OwnerUserID, String.Empty)),
					"The owner account has no password, so this case could not tell a trusted connect from a validated one."
				);
				Assert.That(refused.Code, Is.EqualTo((int)ServerException.Codes.InvalidPassword), "The blank-password login was refused for some other reason than the password.");

				// Registered from the owner's own session: the owner of a loaded library is the user who registered it.
				instance.ExecuteScript(String.Format("ExecuteAs(\"RegisterLibrary('{0}');\", '{1}', '{2}');", LibraryName, OwnerUserID, OwnerPassword));
				Assert.That(instance.Evaluate(String.Format("Owner from row from (LibraryOwners where LibraryName = '{0}')", LibraryName)), Is.EqualTo(OwnerUserID));

				instance.ExecuteScript
				(
					String.Format
					(
						"InjectUpgrade('{0}', \"create table UpgradeTrace {{ ID : Integer, RunAs : String, key {{ ID }} }}; insert table {{ row {{ 0 ID, UserID() RunAs }} }} into UpgradeTrace;\");",
						LibraryName
					)
						+ String.Format(" update LibraryVersions set {{ Version := VersionNumber(1, 0, 0) }} where LibraryName = '{0}';", LibraryName)
				);

				instance.ExecuteScript(String.Format("UpgradeLibrary('{0}');", LibraryName));

				Assert.That(instance.Evaluate(String.Format("(Version from row from (LibraryVersions where LibraryName = '{0}')).ToString()", LibraryName)), Is.EqualTo("1.0.1.*"), "The upgrade did not run.");
				Assert.That(instance.Evaluate(String.Format("RunAs from row from .{0}.UpgradeTrace", LibraryName)), Is.EqualTo(OwnerUserID), "The upgrade script did not run as the library's owner.");
			}
		}
	}
}
