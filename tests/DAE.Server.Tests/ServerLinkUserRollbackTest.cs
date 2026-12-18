/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Schema;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What a rolled-back change to a server link leaves in the running server: a rollback undoes a link user change
	/// (create, drop, user id, password) and an <c>alter server</c> in memory as well as in the saved catalog, so that
	/// the running server never goes on using settings or credentials its own catalog does not hold.
	/// </summary>
	/// <remarks>
	/// No second Dataphor server is needed: none of these operators connects, so a link naming a host that does not
	/// answer is enough. The nested case pins that a rollback undoes the changes of its own level only.
	/// </remarks>
	[TestFixture]
	public class ServerLinkUserRollbackTest : InProcessTestFixture
	{
		[Test]
		public void TestRolledBackCreateLeavesNoUser()
		{
			ExecuteScript("create server CreateRollbackLink tags { HostName = \"localhost\", InstanceName = \"Nowhere\", OverridePortNumber = \"1\" };");

			Process.BeginTransaction(IsolationLevel.Isolated);
			ExecuteScript("CreateServerLinkUser('Admin', Name('CreateRollbackLink'), 'Remote', 'secret');");
			Process.RollbackTransaction();

			Assert.That(Evaluate("ServerLinkUserExists('Admin', Name('CreateRollbackLink'))"), Is.False);
		}

		[Test]
		public void TestRolledBackDropKeepsTheUser()
		{
			ExecuteScript("create server DropRollbackLink tags { HostName = \"localhost\", InstanceName = \"Nowhere\", OverridePortNumber = \"1\" };");
			ExecuteScript("CreateServerLinkUser('Admin', Name('DropRollbackLink'), 'Remote', 'secret');");

			Process.BeginTransaction(IsolationLevel.Isolated);
			ExecuteScript("DropServerLinkUser('Admin', Name('DropRollbackLink'));");
			Process.RollbackTransaction();

			Assert.That(Evaluate("ServerLinkUserExists('Admin', Name('DropRollbackLink'))"), Is.True);
			Assert.That(LinkUserID("DropRollbackLink"), Is.EqualTo("Remote"));
		}

		[Test]
		public void TestRolledBackSetUserIDKeepsTheOldUserID()
		{
			ExecuteScript("create server SetIDRollbackLink tags { HostName = \"localhost\", InstanceName = \"Nowhere\", OverridePortNumber = \"1\" };");
			ExecuteScript("CreateServerLinkUser('Admin', Name('SetIDRollbackLink'), 'Remote', 'secret');");

			Process.BeginTransaction(IsolationLevel.Isolated);
			ExecuteScript("SetServerLinkUserID('Admin', Name('SetIDRollbackLink'), 'Other');");
			Process.RollbackTransaction();

			Assert.That(LinkUserID("SetIDRollbackLink"), Is.EqualTo("Remote"));
		}

		[Test]
		public void TestRolledBackSetPasswordKeepsTheOldPassword()
		{
			ExecuteScript("create server SetPasswordRollbackLink tags { HostName = \"localhost\", InstanceName = \"Nowhere\", OverridePortNumber = \"1\" };");
			ExecuteScript("CreateServerLinkUser('Admin', Name('SetPasswordRollbackLink'), 'Remote', 'secret');");

			Process.BeginTransaction(IsolationLevel.Isolated);
			ExecuteScript("SetServerLinkUserPassword('Admin', Name('SetPasswordRollbackLink'), 'changed');");
			Process.RollbackTransaction();

			Assert.That(LinkPassword("SetPasswordRollbackLink", "Admin"), Is.EqualTo("secret"));
		}

		[Test]
		public void TestRolledBackAlterKeepsTheOldHostName()
		{
			ExecuteScript("create server AlterRollbackLink tags { HostName = \"localhost\", InstanceName = \"Nowhere\", OverridePortNumber = \"1\" };");

			Process.BeginTransaction(IsolationLevel.Isolated);
			ExecuteScript("alter server AlterRollbackLink alter tags { alter HostName = \"elsewhere\" };");
			Process.RollbackTransaction();

			Assert.That(Evaluate("ServerLinks[LibraryName() + '.AlterRollbackLink'].HostName"), Is.EqualTo("localhost"));
		}

		/// <summary>
		/// A statement that fails part-way leaves the link as it was. <c>ApplyMetaData</c> throws on a tag value it cannot
		/// convert, after <c>ResetServerLink</c> has already cleared the settings, so the settings the statement replaces have
		/// to be recorded before it runs; the implicit transaction every statement runs in then undoes the half-applied change.
		/// </summary>
		[Test]
		public void TestFailedAlterKeepsTheOldSettings()
		{
			ExecuteScript("create server FailedAlterLink tags { HostName = \"localhost\", InstanceName = \"Nowhere\", OverridePortNumber = \"1\" };");

			Assert.Catch(() => ExecuteScript("alter server FailedAlterLink alter tags { alter OverridePortNumber = \"not a number\" };"));

			Assert.That(Evaluate("ServerLinks[LibraryName() + '.FailedAlterLink'].OverridePortNumber"), Is.EqualTo(1));
		}

		/// <summary>
		/// The name on the far server's certificate travels with the link: it is read out of the link's metadata like the
		/// two secure-connection tags beside it, and a rolled-back <c>alter server</c> puts the old one back in the running
		/// server as well as in the catalog.
		/// </summary>
		/// <remarks>
		/// <para>
		/// Read from the in-memory link, because <c>System.ServerLinks</c> exposes the host name, the instance name, the
		/// port and UseSessionInfo and none of the three settings a connection's security is made from - and a column
		/// added to a catalog table is a compatibility surface this ticket has no business changing.
		/// </para>
		/// <para>
		/// The rollback half is what makes this worth a case rather than a reading: the settings are recorded separately
		/// from the metadata they were computed from (CatalogDeviceSession.ApplyServerLinkMetaDataInstruction), so a
		/// setting left out of that record would leave a rolled-back server connecting with a certificate name its own
		/// catalog does not hold - and nothing else in the suite would notice.
		/// </para>
		/// </remarks>
		[Test]
		public void TestTheServerCertificateNameIsReadAndRolledBack()
		{
			ExecuteScript("create server CertificateNameLink tags { HostName = \"localhost\", InstanceName = \"Nowhere\", OverridePortNumber = \"1\", UseSecureConnection = \"true\", ServerCertificateName = \"first.example.com\" };");

			Assert.That(Link("CertificateNameLink").UseSecureConnection, Is.True, "The secure-connection tag did not reach the link.");
			Assert.That(Link("CertificateNameLink").ServerCertificateName, Is.EqualTo("first.example.com"), "The certificate-name tag did not reach the link.");

			Process.BeginTransaction(IsolationLevel.Isolated);
			ExecuteScript("alter server CertificateNameLink alter tags { alter ServerCertificateName = \"second.example.com\" };");
			Assert.That(Link("CertificateNameLink").ServerCertificateName, Is.EqualTo("second.example.com"), "An altered certificate name did not reach the link.");
			Process.RollbackTransaction();

			Assert.That(Link("CertificateNameLink").ServerCertificateName, Is.EqualTo("first.example.com"), "A rolled-back alter left the running server with the certificate name its catalog no longer holds.");
		}

		/// <summary>A link with no certificate name at all reads as empty, which is what every library written before this release says.</summary>
		[Test]
		public void TestALinkWithNoCertificateNameReadsAsEmpty()
		{
			ExecuteScript("create server NoCertificateNameLink tags { HostName = \"localhost\", InstanceName = \"Nowhere\", OverridePortNumber = \"1\" };");

			Assert.That(Link("NoCertificateNameLink").ServerCertificateName, Is.Empty);
		}

		/// <summary>A rollback undoes the changes of its own level only: the outer level's change is still there afterwards.</summary>
		[Test]
		public void TestNestedRollbackKeepsTheOuterChange()
		{
			ExecuteScript("create server NestedRollbackLink tags { HostName = \"localhost\", InstanceName = \"Nowhere\", OverridePortNumber = \"1\" };");

			Process.BeginTransaction(IsolationLevel.Isolated);
			try
			{
				ExecuteScript("CreateServerLinkUser('Admin', Name('NestedRollbackLink'), 'Outer', 'secret');");

				Process.BeginTransaction(IsolationLevel.Isolated);
				ExecuteScript("SetServerLinkUserID('Admin', Name('NestedRollbackLink'), 'Inner');");
				Process.RollbackTransaction();

				Assert.That(LinkUserID("NestedRollbackLink"), Is.EqualTo("Outer"));
			}
			finally
			{
				Process.RollbackTransaction();
			}

			Assert.That(Evaluate("ServerLinkUserExists('Admin', Name('NestedRollbackLink'))"), Is.False);
		}

		/// <summary>A user id with no mapping raises the engine's own error rather than the dictionary's KeyNotFoundException.</summary>
		[Test]
		public void TestSetUserIDForAnUnmappedUserRaisesNotFound()
		{
			ExecuteScript("create server NotFoundLink tags { HostName = \"localhost\", InstanceName = \"Nowhere\", OverridePortNumber = \"1\" };");

			Exception exception = Assert.Catch(() => ExecuteScript("SetServerLinkUserID('Admin', Name('NotFoundLink'), 'Other');"));
			Assert.That(FindError(exception, (int)SchemaException.Codes.ServerLinkUserNotFound), Is.Not.Null, exception.ToString());
		}

		/// <summary>The account the link connects a local user with, from the catalog table rather than from the in-memory object.</summary>
		private string LinkUserID(string linkName)
		{
			return (string)Evaluate(String.Format("(ServerLinkUsers where ServerLink_Name = LibraryName() + '.{0}')[].UserID", linkName));
		}

		/// <summary>Read from the in-memory link: System.ServerLinkUsers deliberately does not expose the password, and nothing else can be asked for it without connecting.</summary>
		/// <remarks>
		/// Through the instance's own protector, because a link user's password is sealed under this instance's key since
		/// security-instance-key; the built-in-key reader this used to call cannot read a <c>$D4S1$</c> value at all. What the
		/// caller asserts is unchanged - that the password the link came back from the catalog with is the one it was given.
		/// </remarks>
		private string LinkPassword(string linkName, string userID)
		{
			return Instance.Server.SecretProtector.Unseal(Link(linkName).Users[userID].ServerLinkPassword);
		}

		/// <summary>The running server's own link object, which is what a connection is made from.</summary>
		private Schema.ServerLink Link(string linkName)
		{
			Schema.ServerLink link = null;
			foreach (Schema.Object objectValue in Instance.Server.Catalog)
				if ((objectValue is Schema.ServerLink) && Schema.Object.Unqualify(objectValue.Name) == linkName)
					link = (Schema.ServerLink)objectValue;
			Assert.That(link, Is.Not.Null, "No server link named " + linkName + " is in the running server's catalog.");
			return link;
		}

		private object Evaluate(string expression)
		{
			return ((ServerProcess)Process).Evaluate(expression, null).AsNative;
		}
	}
}
