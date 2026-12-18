/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.IO;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Schema;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// The passwords the server has to be able to send on again - a device user's and a server link user's - sealed under a key
	/// belonging to the instance alone rather than encrypted with one built into the product: that they still reach a back end
	/// as the password they are, that a value from another instance is refused as such, that a secret too long for the catalog's
	/// column is refused before it is written, that a rolled-back change to a device's own password leaves the device able to
	/// log in, and that a catalog restored without its key file still loads and can have its passwords set again.
	/// </summary>
	/// <remarks>
	/// Each case starts a server of its own rather than sharing one, because the subject is per-instance: the key file lives in
	/// the instance's catalog folder, so two instances are two keys and that is what the cross-instance case needs.
	/// <para>
	/// What is deliberately not here. The package reference, the unchanged registration of the EncryptPassword operator, the
	/// removed DeviceUser constructors and the platform guard on the Windows implementation are what the compiler and its
	/// analyzer already enforce. The access rule on the key file is not asserted either: reading it back proves only that this
	/// process can read what it just wrote, which it could with no rule at all.
	/// </para>
	/// </remarks>
	[TestFixture]
	public class InstanceSecretKeyTest
	{
		/// <summary>The device-user login the round-trip case defines, with a password holding the characters a careless encoding would lose.</summary>
		private const string DevicePassword = "s3cret pass'w\"ord äß中";

		/// <summary>
		/// A device user's password survives the round trip through the store and reaches the device session as the password it
		/// was given: GetDeviceSessionInfo is the whole of the decision every device reaches its back end with.
		/// </summary>
		[Test]
		public void DeviceUserPasswordReachesTheDeviceSessionAsPlainText()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(DeviceUserPasswordReachesTheDeviceSessionAsPlainText)))
			{
				instance.Server.Start();
				instance.ExecuteScript
				(
					"create device SealDevice class \"System.MemoryDevice\" attributes { \"RequiresAuthentication\" = \"True\" };"
						+ String.Format(" CreateDeviceUser('Admin', Name('SealDevice'), 'DeviceLogin', '{0}');", DevicePassword.Replace("'", "''"))
				);

				// What a copy of the catalog would hand somebody: the stored form, read out of the store file rather than off the
				// in-memory object, so this says the password is not in the store in the clear as well as that it round-trips.
				string stored = StoredDeviceUserPassword(instance);
				Assert.That(stored, Does.StartWith(SecurityUtility.SealedSecretPrefix));
				Assert.That(stored, Does.Not.Contain("s3cret"));

				Assert.That(DeviceSessionPassword(instance, "SealDevice"), Is.EqualTo(DevicePassword));
				Assert.That(File.Exists(KeyFile(instance)), Is.True, "no key file after a secret was sealed");

				// And the stored form survives the emitter: a script of the server's state carries it into a
				// CreateDeviceUserWithEncryptedPassword call as a D4 string literal, where the leading $ of the marker has to
				// come through the emitter and the lexer unchanged.
				Assert.That((string)instance.Evaluate("ScriptServerState()"), Does.Contain(stored));
			}
		}

		/// <summary>
		/// The cross-machine rebuild: a sealed value produced by one instance is refused by another, naming what is wrong rather
		/// than reporting a bare cryptographic failure. This is the error an operator replaying a catalog rebuild script on a
		/// second machine actually reads.
		/// </summary>
		[Test]
		public void SealedValueFromAnotherInstanceIsRefused()
		{
			using (TestServerInstance source = new TestServerInstance(nameof(SealedValueFromAnotherInstanceIsRefused) + ".Source"))
			using (TestServerInstance target = new TestServerInstance(nameof(SealedValueFromAnotherInstanceIsRefused) + ".Target"))
			{
				source.Server.Start();
				target.Server.Start();

				string sealedElsewhere = (string)source.Evaluate("EncryptPassword('devicesecret')");
				Assert.That(sealedElsewhere, Does.StartWith(SecurityUtility.SealedSecretPrefix));

				target.ExecuteScript("create device TargetDevice class \"System.MemoryDevice\" attributes { \"RequiresAuthentication\" = \"True\" };");

				// The state a cross-machine rebuild actually starts from: the target has sealed nothing, so it has no key file at
				// all and there is no tag to check the foreign value against. It still has to say that the value is another
				// instance's rather than that a key file is missing, which is the file an operator would then hunt for a backup of.
				AssertRefusedAsAnotherInstances(target, sealedElsewhere, "before this instance had a key of its own");
				Assert.That(File.Exists(KeyFile(target)), Is.False, "a refused value created a key file");

				// And once it has a key, the tag check is what refuses the same value.
				string sealedHere = (string)target.Evaluate("EncryptPassword('devicesecret')");
				Assert.That(File.Exists(KeyFile(target)), Is.True, "sealing created no key file");
				AssertRefusedAsAnotherInstances(target, sealedElsewhere, "once this instance had a key of its own");

				// The target's own value is accepted and recovered, so the refusal is about the key and not about the form.
				target.ExecuteScript(String.Format("CreateDeviceUserWithEncryptedPassword('Admin', Name('TargetDevice'), 'DeviceLogin', '{0}');", sealedHere));
				Assert.That(DeviceSessionPassword(target, "TargetDevice"), Is.EqualTo("devicesecret"));
			}
		}

		/// <summary>
		/// Something that is not a sealed secret at all is refused with the error that names the operator producing one, rather
		/// than with the key-mismatch error. The form the built-in key used to produce is the value this guards against: it is
		/// pure base64, so an instance with no key file at all must still report what is wrong with it.
		/// </summary>
		[Test]
		public void ValueThatIsNotASealedSecretIsRefused()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(ValueThatIsNotASealedSecretIsRefused)))
			{
				instance.Server.Start();
				instance.ExecuteScript("create device NotSealedDevice class \"System.MemoryDevice\";");

				Exception exception =
					Assert.Catch
					(
						() => instance.ExecuteScript("CreateDeviceUserWithEncryptedPassword('Admin', Name('NotSealedDevice'), 'DeviceLogin', 'EQAAAHxdQhVQrPN1Zg==');")
					);
				Assert.That
				(
					InProcessTestFixture.FindError(exception, (int)ServerException.Codes.InvalidStoredSecret),
					Is.Not.Null,
					exception.ToString()
				);
				Assert.That(File.Exists(KeyFile(instance)), Is.False, "a refused value created a key file");
			}
		}

		/// <summary>
		/// The length the catalog's 200-character column leaves for the secret itself: the longest one that fits is stored and
		/// recovered, and one byte more is refused naming the limit rather than written for a store to reject or silently keep.
		/// </summary>
		[Test]
		public void SecretLongerThanTheColumnAllowsIsRefusedAndTheLongestOneFits()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(SecretLongerThanTheColumnAllowsIsRefusedAndTheLongestOneFits)))
			{
				instance.Server.Start();
				instance.ExecuteScript("create device LengthDevice class \"System.MemoryDevice\" attributes { \"RequiresAuthentication\" = \"True\" };");

				string longest = new String('p', SecurityUtility.MaximumSecretLength);
				instance.ExecuteScript(String.Format("CreateDeviceUser('Admin', Name('LengthDevice'), 'DeviceLogin', '{0}');", longest));
				Assert.That(DeviceSessionPassword(instance, "LengthDevice"), Is.EqualTo(longest));

				string stored = StoredDeviceUserPassword(instance);
				Assert.That(stored.Length, Is.LessThanOrEqualTo(200), "the stored form overflows the catalog's Data column: " + stored.Length + " characters");

				string tooLong = new String('p', SecurityUtility.MaximumSecretLength + 1);
				Exception exception =
					Assert.Catch
					(
						() => instance.ExecuteScript(String.Format("SetDeviceUserPassword('Admin', Name('LengthDevice'), '{0}');", tooLong))
					);
				DataphorException refusal = InProcessTestFixture.FindError(exception, (int)ServerException.Codes.SecretTooLong);
				Assert.That(refusal, Is.Not.Null, exception.ToString());
				Assert.That(refusal.Message, Does.Contain(SecurityUtility.MaximumSecretLength.ToString()), "the refusal does not name the limit");

				// The refused statement wrote nothing: the password the device user had is the one it still has.
				Assert.That(DeviceSessionPassword(instance, "LengthDevice"), Is.EqualTo(longest));
			}
		}

		/// <summary>
		/// A rolled-back change to a device's own password leaves the device able to log in to its back end. The class
		/// definition's attributes are recorded by reading the live object's property and restored by writing it back, so a
		/// property whose getter and setter disagreed left the device holding a doubly transformed password and unable to
		/// connect until an administrator set it again.
		/// </summary>
		[Test]
		public void RolledBackDeviceClassPasswordLeavesTheDeviceAbleToConnect()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(RolledBackDeviceClassPasswordLeavesTheDeviceAbleToConnect)))
			{
				instance.Server.Start();

				IServerSession session = instance.Connect();
				try
				{
					IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
					try
					{
						ServerProcess serverProcess = (ServerProcess)process;
						serverProcess.ExecuteScript("create device RollbackPasswordDevice class \"System.MemoryDevice\" attributes { \"RequiresAuthentication\" = \"False\", \"UserID\" = \"DeviceOwnLogin\", \"Password\" = \"deviceownsecret\" };");

						serverProcess.BeginTransaction(IsolationLevel.Isolated);
						serverProcess.ExecuteScript("alter device RollbackPasswordDevice alter class { alter \"Password\" = \"changed\" };");
						serverProcess.RollbackTransaction();

						Schema.Device device = Device(instance, "RollbackPasswordDevice");
						Assert.That
						(
							device.GetDeviceSessionInfo(serverProcess, serverProcess.ServerSession.User, serverProcess.ServerSession.SessionInfo).Password,
							Is.EqualTo("deviceownsecret"),
							"the device cannot log in to its back end after the rollback"
						);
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
		}

		/// <summary>
		/// A server link's users are kept as D4 text - a CreateServerLinkUserWithEncryptedPassword call per user inside the
		/// link's own stored create script - rather than as rows, so a sealed value has to survive the emitter and the lexer and
		/// still unseal when the catalog is loaded again.
		/// </summary>
		[Test]
		public void SealedServerLinkUserPasswordSurvivesACatalogReload()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(SealedServerLinkUserPasswordSurvivesACatalogReload)))
			{
				instance.Server.Start();
				instance.ExecuteScript
				(
					"create server ReloadLink tags { HostName = \"localhost\", InstanceName = \"Nowhere\", OverridePortNumber = \"1\" };"
						+ " CreateServerLinkUser('Admin', Name('ReloadLink'), 'Remote', 'linksecret');"
				);

				instance.Server.Stop();
				instance.Server.Start();

				Assert.That(instance.Evaluate("ServerLinkUserExists('Admin', Name('ReloadLink'))"), Is.True, "the link user did not survive the reload");
				Assert.That(LinkPassword(instance, "ReloadLink", "Admin"), Is.EqualTo("linksecret"));
			}
		}

		/// <summary>
		/// A catalog restored without its key file still loads, and the passwords in it can be set again - which is the remedy
		/// the key errors name, and which a server link whose users refused to deserialize would make impossible. A server
		/// link's users come back out of the link's own stored create script through the same operator an administrator calls,
		/// so the catalog-write guard would otherwise refuse them on the way in.
		/// </summary>
		[Test]
		public void CatalogRestoredWithoutItsKeyFileStillLoadsAndCanBeRepassworded()
		{
			using (TestServerInstance source = new TestServerInstance(nameof(CatalogRestoredWithoutItsKeyFileStillLoadsAndCanBeRepassworded) + ".Source"))
			{
				source.Server.Start();
				source.ExecuteScript
				(
					"create server LostKeyLink tags { HostName = \"localhost\", InstanceName = \"Nowhere\", OverridePortNumber = \"1\" };"
						+ " CreateServerLinkUser('Admin', Name('LostKeyLink'), 'Remote', 'linksecret');"
				);
				Assert.That(File.Exists(KeyFile(source)), Is.True, "the source sealed nothing");
				source.Server.Stop();

				// A backup of the instance directory that left the key file out of it, which is the case the key errors tell an
				// operator to recover from by setting each password again.
				using (TestServerInstance restored = new TestServerInstance(nameof(CatalogRestoredWithoutItsKeyFileStillLoadsAndCanBeRepassworded) + ".Restored", source))
				{
					File.Delete(KeyFile(restored));
					restored.Server.Start();

					Assert.That(restored.Evaluate("ServerLinkUserExists('Admin', Name('LostKeyLink'))"), Is.True, "the link did not load without its key file");

					restored.ExecuteScript("SetServerLinkUserPassword('Admin', Name('LostKeyLink'), 'again');");
					Assert.That(LinkPassword(restored, "LostKeyLink", "Admin"), Is.EqualTo("again"));
				}
			}
		}

		/// <summary>That creating a device user from the given stored value is refused as the work of another instance.</summary>
		private static void AssertRefusedAsAnotherInstances(TestServerInstance instance, string storedValue, string what)
		{
			Exception exception =
				Assert.Catch
				(
					() => instance.ExecuteScript(String.Format("CreateDeviceUserWithEncryptedPassword('Admin', Name('TargetDevice'), 'DeviceLogin', '{0}');", storedValue))
				);
			Assert.That
			(
				InProcessTestFixture.FindError(exception, (int)ServerException.Codes.SecretSealedByAnotherInstance),
				Is.Not.Null,
				what + ": " + exception.ToString()
			);
		}

		/// <summary>The password a device session on the named device would be opened with, for the Admin account.</summary>
		private static string DeviceSessionPassword(TestServerInstance instance, string deviceName)
		{
			IServerSession session = instance.Connect();
			try
			{
				IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
				try
				{
					ServerProcess serverProcess = (ServerProcess)process;
					return
						Device(instance, deviceName)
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

		/// <summary>The stored form of the only device-user password in this instance's catalog store, read out of the store file itself.</summary>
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

		/// <summary>Read from the in-memory link, through this instance's own protector: System.ServerLinkUsers deliberately does not expose the password.</summary>
		private static string LinkPassword(TestServerInstance instance, string linkName, string userID)
		{
			Schema.ServerLink link = null;
			foreach (Schema.Object objectValue in instance.Server.Catalog)
				if ((objectValue is Schema.ServerLink) && (Schema.Object.Unqualify(objectValue.Name) == linkName))
					link = (Schema.ServerLink)objectValue;
			Assert.That(link, Is.Not.Null, "server link " + linkName + " is not in the catalog");
			Assert.That(link.Users[userID].ServerLinkPassword, Does.StartWith(SecurityUtility.SealedSecretPrefix), "the stored link password is not a sealed secret");
			return instance.Server.SecretProtector.Unseal(link.Users[userID].ServerLinkPassword);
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

		/// <summary>The path the key file takes in this instance's catalog folder.</summary>
		private static string KeyFile(TestServerInstance instance)
		{
			return Path.Combine(instance.Server.GetCatalogDirectory(), "SecretKey.dat");
		}
	}
}
