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
	/// What a hosted instance says about its own administrator account: an instance whose built-in <c>Admin</c> account
	/// still has no password is warned about on every start, and one whose administrator has a password is not.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The branching is the subject, and it is the only thing asserted beyond the warning naming the account: the message's
	/// wording, its log level and where it is written from are read rather than asserted, an assertion on message text
	/// pinning prose rather than behaviour. Naming the wrong account would make the warning useless, which is why that one
	/// term is asserted.
	/// </para>
	/// <para>
	/// Read through <see cref="DataphorServiceHost.UnsetAdministratorPasswordWarning"/> rather than out of the log, for the
	/// reason recorded on that property: this suite runs its servers with logging off - a logging server in an elevated
	/// process also writes the Windows event log - so there is no log to read. <c>IsListening</c> is the precedent, and no
	/// fixture here had any way to read a started instance's log entries.
	/// </para>
	/// <para>
	/// Two starts over one instance directory rather than two instances, because the second arm is about what the catalog
	/// store holds: the password is set against the running server and then resolved from the store by the next start,
	/// which is the path <c>Server.ResolveCoreSystemObjects</c> takes on every start but the first.
	/// </para>
	/// </remarks>
	[TestFixture]
	// Not [Parallelizable]: each case starts a server, and two servers in one process share the engine's static state (see
	// the note on TestServerInstance).
	public class AdministratorPasswordWarningTest
	{
		private const string InstanceName = "AdministratorPasswordWarning";

		/// <summary>Anything but the empty string, which is the stored form of no password.</summary>
		private const string Password = "a password this instance was given";

		[Test]
		public void TestAnInstanceWithNoAdministratorPasswordIsWarnedAboutUntilItHasOne()
		{
			string directory = TestEnvironment.NewDirectory(InstanceName);
			try
			{
				TestEnvironment.CopyLibraries(Path.Combine(directory, TestServerInstance.LibrariesFolderName), new string[0]);

				// One pair of ports for both starts: the first host is stopped before the second one starts.
				int[] ports = HostedInstance.ReserveLoopbackPorts(2);

				// The first start creates the catalog, and with it the blank-password Admin account.
				string warning = Start(directory, ports, host => SetAdministratorPassword(host.Server));
				Assert.That(warning, Is.Not.Null, "A hosted instance whose Admin account has no password said nothing about it.");
				Assert.That(warning, Does.Contain(Engine.AdminUserID), "The warning does not name the account it is about. Actual: " + warning);

				// The same instance, the same catalog, now with an administrator password in it.
				Assert.That
				(
					Start(directory, ports, host => { }),
					Is.Null,
					"A hosted instance whose Admin account has a password was still warned about, so the warning reads first-run state rather than the stored password."
				);
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		/// <summary>Hosts the instance in <paramref name="directory"/>, runs <paramref name="use"/> against it, and returns the warning that start wrote.</summary>
		/// <remarks>Read before Stop, which clears it along with everything else the start built.</remarks>
		private static string Start(string directory, int[] ports, Action<DataphorServiceHost> use)
		{
			DataphorServiceHost host = HostedInstance.NewHost();
			try
			{
				host.Start(HostedInstance.Configuration(InstanceName, directory, ports[0], false, ports[1]));
				use(host);
				return host.UnsetAdministratorPasswordWarning;
			}
			finally
			{
				host.Stop();
			}
		}

		/// <summary>Sets the administrator's password the way an operator is told to, as the administrator.</summary>
		private static void SetAdministratorPassword(IServer server)
		{
			IServerSession session = server.Connect(new SessionInfo(Engine.AdminUserID, String.Empty));
			try
			{
				IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
				try
				{
					process.ExecuteScript(String.Format("SetPassword('{0}', '{1}');", Engine.AdminUserID, Password));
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
	}
}
