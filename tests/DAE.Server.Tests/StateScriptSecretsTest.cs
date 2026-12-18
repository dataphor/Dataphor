/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.IO;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Runtime;
using Alphora.Dataphor.DAE.Schema;
using Alphora.Dataphor.TestFixtures;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What a catalog rebuild script carries once each kind of secret is stored as WS11 settled it
	/// (docs/modernization-plan.md#ws11-security): that a rebuild of an instance *in place* still round-trips all three,
	/// and that <c>ScriptServerState(true)</c> - what <c>dataphor catalog export --server-state --include-secrets</c>
	/// evaluates - is what makes a rebuild on another machine possible.
	/// </summary>
	/// <remarks>
	/// Three kinds of secret reach a rebuild script and each takes a different form, which is why the first case asks about
	/// all three at once rather than about the one this ticket changed: an account's password as a one-way hash, a device
	/// user's as a value sealed under the instance's own key, and a device's own password in the clear, as the
	/// class-definition attribute it is.
	/// <para>
	/// What is deliberately not here. That a sealed value from another instance is refused, and with which error, is
	/// InstanceSecretKeyTest's; that an account's hash survives the emitter and the lexer is PasswordHashTest's; that the
	/// script reproduces the five security tables row for row is StateScriptRoundTripTest's. This fixture is about the
	/// secrets alone, and the second half of the switch - the command line that evaluates the new overload and warns about
	/// the file it wrote - is CliCatalogCommandTest's, which has the harness for driving the program.
	/// </para>
	/// </remarks>
	[TestFixture]
	public class StateScriptSecretsTest
	{
		/// <summary>The account's own login password: mixed case, because a hash is what makes the case count.</summary>
		private const string AccountPassword = "Account-Secret";

		/// <summary>The device user's password, which the server has to be able to send to the back end as it stands.</summary>
		private const string DeviceUserPassword = "device-user-secret";

		/// <summary>A device's own password, which nothing protects anywhere and which the script therefore carries as written.</summary>
		private const string DeviceOwnPassword = "device-own-secret";

		private const string DeviceName = "StateScriptSecretsDevice";

		private const string AccountID = "StateScriptSecretsUser";

		/// <summary>
		/// What a library's registration script does, and so what the machine being rebuilt onto does for itself before the
		/// state script is replayed: it creates the device, with whatever password its own script carries.
		/// </summary>
		private static string DeviceCreationScript(string deviceOwnPassword)
		{
			return
				String.Format
				(
					"create device {0} class \"System.MemoryDevice\" attributes {{ \"RequiresAuthentication\" = \"True\", \"UserID\" = \"DeviceOwnLogin\", \"Password\" = \"{1}\" }};",
					DeviceName,
					deviceOwnPassword
				);
		}

		/// <summary>The security the state script is responsible for carrying: an account with a password and a device user.</summary>
		private static string SecurityScript()
		{
			return
				String.Format
				(
					"CreateUser('{0}', 'State Script Secrets User', '{1}');"
						+ " CreateDeviceUser('{0}', Name('{2}'), 'DeviceLogin', '{3}');",
					AccountID,
					AccountPassword,
					DeviceName,
					DeviceUserPassword
				);
		}

		/// <summary>
		/// The common case, and the one a regression would break silently: the catalog is rebuilt from a state script on the
		/// instance it was taken from, and all three secrets still work. The account logs in, the device user's password
		/// reaches the device session as the password it was given, and the device's own password is the one its script set.
		/// </summary>
		[Test]
		public void ARebuildInPlaceRoundTripsEverySecret()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(ARebuildInPlaceRoundTripsEverySecret)))
			{
				instance.Server.Start();
				instance.ExecuteScript(DeviceCreationScript(DeviceOwnPassword));
				instance.ExecuteScript(SecurityScript());

				string stateScript = (string)instance.Evaluate("ScriptServerState()");
				TestContext.WriteLine("ScriptServerState() = {0} characters", stateScript.Length);

				// What the default script holds, which is what makes the replay below a test of three different forms rather
				// than of three copies of one. Two of the three are not in it at all in the clear; the third is.
				Assert.That(stateScript, Does.Contain(SecurityUtility.PasswordHashPrefix), "the script carries no account password hash");
				Assert.That(stateScript, Does.Contain(SecurityUtility.SealedSecretPrefix), "the script carries no sealed device user password");
				Assert.That(stateScript, Does.Contain(DeviceOwnPassword), "the script does not carry the device's own password, which it has to for the rebuild to work");
				Assert.That(stateScript, Does.Not.Contain(AccountPassword), "the script carries the account's password in the clear");
				Assert.That(stateScript, Does.Not.Contain(DeviceUserPassword), "the script carries the device user's password in the clear");

				// The rebuild: the catalog store goes and the instance directory - the key file with it - stays, which is what
				// a rebuild in place is. Starting again creates a catalog from nothing.
				instance.Server.Stop();
				File.Delete(CatalogFile(instance));
				instance.Server.Start();

				instance.ExecuteScript(DeviceCreationScript("whatever-the-library-script-carries"));
				instance.ExecuteScript(stateScript);

				Login(instance.Server, AccountID, AccountPassword);
				Assert.That(DeviceSessionPassword(instance, AccountID), Is.EqualTo(DeviceUserPassword), "the device user cannot log in to its back end after the rebuild");
				Assert.That(Device(instance, DeviceName).Password, Is.EqualTo(DeviceOwnPassword), "the device's own password was not carried by the rebuild");
			}
		}

		/// <summary>
		/// A script written with the secrets included replays on a *different* instance and the device user's password reaches
		/// the back end there. This is the whole of what the switch exists for: the default script's sealed value is refused by
		/// any other instance (InstanceSecretKeyTest), so without this there is no cross-machine rebuild at all.
		/// </summary>
		[Test]
		public void AScriptWithTheSecretsIncludedReplaysOnAnotherInstance()
		{
			using (TestServerInstance source = new TestServerInstance(nameof(AScriptWithTheSecretsIncludedReplaysOnAnotherInstance) + ".Source"))
			using (TestServerInstance target = new TestServerInstance(nameof(AScriptWithTheSecretsIncludedReplaysOnAnotherInstance) + ".Target"))
			{
				source.Server.Start();
				target.Server.Start();

				source.ExecuteScript(DeviceCreationScript(DeviceOwnPassword));
				source.ExecuteScript(SecurityScript());

				string stateScript = (string)source.Evaluate("ScriptServerState(true)");

				target.ExecuteScript(DeviceCreationScript("whatever-the-library-script-carries"));
				target.ExecuteScript(stateScript);

				Login(target.Server, AccountID, AccountPassword);
				Assert.That(DeviceSessionPassword(target, AccountID), Is.EqualTo(DeviceUserPassword), "the device user cannot log in to its back end on the instance the script was replayed into");

				// The target sealed the recovered password under its own key as it stored it, rather than keeping the clear
				// value the script carried: what makes the script portable must not make the catalog it builds unprotected.
				Assert.That(StoredDeviceUserPassword(target), Does.StartWith(SecurityUtility.SealedSecretPrefix));
			}
		}

		/// <summary>Logs in as <paramref name="userID"/> and runs a statement, so that a refused login fails here rather than later.</summary>
		private static void Login(IServer server, string userID, string password)
		{
			IServerSession session = server.Connect(new SessionInfo(userID, password));
			try
			{
				IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
				try
				{
					process.ExecuteScript("select 1;");
				}
				finally
				{
					session.StopProcess(process);
				}
			}
			finally
			{
				server.Disconnect(session);
			}
		}

		/// <summary>The password a device session on this fixture's device would be opened with, for the named account.</summary>
		/// <remarks>
		/// The account's own session, not an administrator's: GetDeviceSessionInfo resolves the device user of the account it
		/// is asked about, so asking as anybody else would answer with the device's own credentials instead.
		/// </remarks>
		private static string DeviceSessionPassword(TestServerInstance instance, string userID)
		{
			IServerSession session = instance.Server.Connect(new SessionInfo(userID, AccountPassword));
			try
			{
				IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
				try
				{
					ServerProcess serverProcess = (ServerProcess)process;
					return
						Device(instance, DeviceName)
							.GetDeviceSessionInfo(serverProcess, serverProcess.ServerSession.User, serverProcess.ServerSession.SessionInfo)
							.Password;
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

		/// <summary>The device of that unqualified name, as the running server's catalog holds it.</summary>
		private static Schema.Device Device(TestServerInstance instance, string deviceName)
		{
			foreach (Schema.Object objectValue in instance.Server.Catalog)
				if ((objectValue is Schema.Device) && (Schema.Object.Unqualify(objectValue.Name) == deviceName))
					return (Schema.Device)objectValue;
			Assert.Fail("Device " + deviceName + " is not in the catalog.");
			return null;
		}

		/// <summary>The stored form of the only device-user password in this instance's catalog store, read out of the store file.</summary>
		private static string StoredDeviceUserPassword(TestServerInstance instance)
		{
			using (var connection = instance.OpenCatalogStoreFile())
			using (var command = connection.CreateCommand())
			{
				command.CommandText = "select Data from DAEDeviceUsers";
				object value = command.ExecuteScalar();
				Assert.That(value, Is.Not.Null, "no device user row in the catalog store");
				return (string)value;
			}
		}

		/// <summary>The catalog store file of this instance, which a rebuild in place deletes.</summary>
		private static string CatalogFile(TestServerInstance instance)
		{
			return Path.Combine(instance.Directory, TestServerInstance.InstanceFolderName, Server.DefaultCatalogDirectory, TestInstanceLayout.CatalogStoreFileName);
		}
	}
}
