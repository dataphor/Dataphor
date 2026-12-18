/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.IO;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Service;

using Alphora.Dataphor.TestFixtures;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// How an account's own login password is stored and matched (docs/modernization-plan.md#ws11-security): a one-way
	/// PBKDF2 hash that nothing recovers a password from, matched exactly as the password was typed, with no password
	/// still stored as the empty string.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Three of these pin behaviour an application can see change. A password is matched case-sensitively, where every
	/// comparison in 3.1 ignored case. The operators that take an already-stored password refuse the form
	/// <c>EncryptPassword</c> produces, which is the deliberate break - a rebuild script from a 3.1 deployment fails
	/// loudly rather than creating accounts nobody can log in as. And the empty password is still stored as the empty
	/// string, which two live checks elsewhere depend on.
	/// </para>
	/// <para>
	/// Only the device-user, server-link and device's-own passwords still go through <c>EncryptPassword</c>; they have to
	/// stay recoverable, so nothing here is about them.
	/// </para>
	/// <para>
	/// The state-script case is the hash meeting the one character the stored form never used to contain. A stored
	/// password reaches a rebuild script through <c>Server.SaveSecurity</c>, which builds each statement as a syntax tree
	/// and emits it, and comes back through the D4 lexer; <see cref="StateScriptRoundTripTest"/> owns what else that
	/// script carries, and this case owns the <c>$</c>.
	/// </para>
	/// </remarks>
	[TestFixture]
	// Not [Parallelizable]: each case starts a server, and two servers in one process share the engine's static state (see
	// the note on TestServerInstance).
	public class PasswordHashTest
	{
		/// <summary>A password spelled in both cases, so that a comparison ignoring case accepts a spelling that is not it.</summary>
		private const string MixedCasePassword = "MixedCasePassword";

		[Test]
		public void APasswordIsMatchedCaseSensitively()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(APasswordIsMatchedCaseSensitively)))
			{
				instance.Server.Start();
				instance.ExecuteScript(String.Format("CreateUser('CaseUser', 'Case User', '{0}');", MixedCasePassword));

				Login(instance.Server, "CaseUser", MixedCasePassword);

				foreach (string spelling in new string[] { MixedCasePassword.ToUpperInvariant(), MixedCasePassword.ToLowerInvariant() })
					Assert.That
					(
						RefusedLogin(instance.Server, "CaseUser", spelling).Code,
						Is.EqualTo((int)ServerException.Codes.InvalidPassword),
						"the login spelled " + spelling + " was refused for some other reason than the password"
					);
			}
		}

		/// <summary>The instance the empty-password case creates, named for itself because it goes into the machine's instance list.</summary>
		private const string EmptyPasswordInstanceName = "PasswordHashEmptyPassword";

		/// <summary>
		/// The cross-subsystem case: hashing must leave no password as the empty string, because the blank-administrator
		/// warning and <c>Server.SaveSecurity</c> both decide what to do by testing the stored value against it. A $D4P1$
		/// value here would switch that warning off and nothing else would say so.
		/// </summary>
		/// <remarks>
		/// Hosted rather than in-process because the warning is the host's: <see cref="AdministratorPasswordWarningTest"/>
		/// owns the branching of the warning itself, and this case owns the stored value it reads. Read through
		/// <see cref="DataphorServiceHost.UnsetAdministratorPasswordWarning"/> rather than out of the log, for the reason
		/// recorded on that property - this suite runs its servers with logging off.
		/// </remarks>
		[Test]
		public void NoPasswordIsStoredAsTheEmptyStringAndIsStillWarnedAbout()
		{
			string directory = TestEnvironment.NewDirectory(EmptyPasswordInstanceName);
			try
			{
				TestEnvironment.CopyLibraries(Path.Combine(directory, TestServerInstance.LibrariesFolderName), new string[0]);
				int[] ports = HostedInstance.ReserveLoopbackPorts(2);

				DataphorServiceHost host = HostedInstance.NewHost();
				try
				{
					host.Start(HostedInstance.Configuration(EmptyPasswordInstanceName, directory, ports[0], false, ports[1]));
					Server server = (Server)host.Server;

					Assert.That
					(
						server.AdminUser.Password,
						Is.EqualTo(String.Empty),
						"the administrator of a new instance has no password, and the stored form of no password is the empty string"
					);
					Assert.That
					(
						host.UnsetAdministratorPasswordWarning,
						Is.Not.Null,
						"a hosted instance whose Admin account has no password said nothing about it, so hashing has made no password look like a password"
					);

					Login(server, Engine.AdminUserID, String.Empty);
					Assert.That
					(
						RefusedLogin(server, Engine.AdminUserID, MixedCasePassword).Code,
						Is.EqualTo((int)ServerException.Codes.InvalidPassword),
						"an account with no password accepted one, so the empty stored value matches more than the empty password"
					);
				}
				finally
				{
					host.Stop();
				}
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void HashPasswordProducesADifferentStoredValueEachTime()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(HashPasswordProducesADifferentStoredValueEachTime)))
			{
				instance.Server.Start();

				string first = (string)instance.Evaluate(String.Format("HashPassword('{0}')", MixedCasePassword));
				string second = (string)instance.Evaluate(String.Format("HashPassword('{0}')", MixedCasePassword));
				Assert.That(first, Does.StartWith("$D4P1$"), "HashPassword did not produce a stored password. Actual: " + first);
				Assert.That
				(
					first,
					Is.Not.EqualTo(second),
					"two hashes of the same password are identical, so the value carries no salt and two accounts with the same password are visible as such in the store"
				);

				// The other half of the empty-password invariant, at the D4 surface: what the operator returns for no password.
				Assert.That(instance.Evaluate("HashPassword('')"), Is.EqualTo(String.Empty), "HashPassword hashed the empty password rather than leaving it as the stored form of no password");

				instance.ExecuteScript(String.Format("CreateUserWithEncryptedPassword('HashedUser', 'Hashed User', HashPassword('{0}'));", MixedCasePassword));
				Login(instance.Server, "HashedUser", MixedCasePassword);
			}
		}

		/// <summary>
		/// The deliberate break: the two operators that take an already-stored password accept what HashPassword produces,
		/// and the empty string, and refuse everything else - the form EncryptPassword produces above all, that operator being
		/// the one a rebuild script written against a 3.1 deployment calls. Without this they would create an account, or
		/// re-password one, with a value no login could ever match.
		/// <para>
		/// What EncryptPassword returns changed under this test, and the case holds either way: it was the built-in key's base64
		/// when this was written and is a secret sealed under the instance's own key since security-instance-key, and neither is
		/// a stored account password. The 3.1 form itself is now produced by nothing, so the arm that pins its refusal is
		/// InstanceSecretKeyTest's, which passes one as a literal to the operators that take a stored secret.
		/// </para>
		/// </summary>
		[Test]
		public void TheFormEncryptPasswordProducesIsRefusedAsAStoredPassword()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(TheFormEncryptPasswordProducesIsRefusedAsAStoredPassword)))
			{
				instance.Server.Start();
				instance.ExecuteScript(String.Format("CreateUser('LegacyUser', 'Legacy User', '{0}');", MixedCasePassword));

				string[] statements =
				[
					String.Format("CreateUserWithEncryptedPassword('LegacyNewUser', 'Legacy New User', EncryptPassword('{0}'));", MixedCasePassword),
					String.Format("SetEncryptedPassword('LegacyUser', EncryptPassword('{0}'));", MixedCasePassword)
				];

				foreach (string statement in statements)
				{
					Exception raised = Assert.Catch(() => instance.ExecuteScript(statement), "a stored password in the form EncryptPassword produces was accepted: " + statement);
					DataphorException refused = InProcessTestFixture.FindError(raised, (int)ServerException.Codes.InvalidStoredPassword);
					Assert.That(refused, Is.Not.Null, "the refusal is not the stored-password error. Actual: " + raised.Message);

					// The one term worth asserting on a message: a refusal that does not name the operator to use instead leaves
					// the reader of a failed rebuild script with nowhere to go.
					Assert.That(refused.Message, Does.Contain("HashPassword"), "the refusal does not name the operator that produces a stored password. Actual: " + refused.Message);
				}

				// A refused statement changed nothing: the account the second one named still has the password it was created with.
				Login(instance.Server, "LegacyUser", MixedCasePassword);
			}
		}

		[Test]
		public void AHashedPasswordSurvivesAServerStateScript()
		{
			using (TestServerInstance source = new TestServerInstance(nameof(AHashedPasswordSurvivesAServerStateScript) + ".Source"))
			using (TestServerInstance target = new TestServerInstance(nameof(AHashedPasswordSurvivesAServerStateScript) + ".Target"))
			{
				source.Server.Start();
				target.Server.Start();

				source.ExecuteScript(String.Format("CreateUser('ScriptedUser', 'Scripted User', '{0}');", MixedCasePassword));

				string stateScript = (string)source.Evaluate("ScriptServerState()");
				Assert.That
				(
					stateScript,
					Does.Contain("$D4P1$"),
					"the state script carries no stored password hash, so nothing below is a test of one surviving the emitter and the lexer"
				);

				target.ExecuteScript(stateScript);
				Login(target.Server, "ScriptedUser", MixedCasePassword);
			}
		}

		/// <summary>Logs in as <paramref name="userID"/> and runs a statement, so that a refused login fails here rather than at the next call.</summary>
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

		/// <summary>The exception a login with <paramref name="password"/> is refused with; fails the case if it is accepted.</summary>
		private static ServerException RefusedLogin(IServer server, string userID, string password)
		{
			return Assert.Throws<ServerException>(() => Login(server, userID, password), String.Format("the login as {0} with the password \"{1}\" was accepted", userID, password));
		}
	}
}
