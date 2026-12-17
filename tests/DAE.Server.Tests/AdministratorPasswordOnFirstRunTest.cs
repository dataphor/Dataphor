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
	/// What an administrator password handed to a starting server does: a start that creates an instance's catalog puts
	/// the password on the built-in <c>Admin</c> account as it creates it, and a start that creates no catalog applies
	/// nothing and says so.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Two starts over one instance directory in each case, because what is being asserted is what the catalog store holds:
	/// the password is applied against the running server of the first start and has to be resolved from the store by the
	/// second, which is the path <c>Server.ResolveCoreSystemObjects</c> takes on every start but the first. The same shape
	/// as <see cref="AdministratorPasswordWarningTest"/>, whose subject is the warning this one must not provoke.
	/// </para>
	/// <para>
	/// The two warnings are read through properties rather than out of the log, for the reason recorded on
	/// <see cref="DataphorServiceHost.UnsetAdministratorPasswordWarning"/>: this suite runs its servers with logging off, so
	/// there is no log for a test to read. Neither warning's wording is asserted on - an assertion on message text pins
	/// prose rather than behaviour - only whether each was written.
	/// </para>
	/// </remarks>
	[TestFixture]
	// Not [Parallelizable]: each case starts a server, and two servers in one process share the engine's static state (see
	// the note on TestServerInstance).
	public class AdministratorPasswordOnFirstRunTest
	{
		private const string NewInstanceName = "AdministratorPasswordOnFirstRun";
		private const string ExistingInstanceName = "AdministratorPasswordNotOnFirstRun";

		/// <summary>Anything but the empty string, which is the stored form of no password.</summary>
		private const string Password = "a password this instance was created with";

		[Test]
		public void TestAnInstanceCreatedWithAnAdministratorPasswordHasIt()
		{
			string directory = TestEnvironment.NewDirectory(NewInstanceName);
			try
			{
				TestEnvironment.CopyLibraries(Path.Combine(directory, TestServerInstance.LibrariesFolderName), new string[0]);

				// One pair of ports for both starts: the first host is stopped before the second one starts.
				int[] ports = HostedInstance.ReserveLoopbackPorts(2);

				// The first start is the one that creates the catalog, and so the one that applies the password.
				Start
				(
					directory,
					NewInstanceName,
					ports,
					Password,
					host =>
					{
						Assert.That(host.UnsetAdministratorPasswordWarning, Is.Null, "An instance created with an administrator password was still warned about having none.");
						Assert.That(NotAppliedWarning(host), Is.Null, "A first run reported the password it had just applied as one it could not apply.");

						ConnectAsAdministrator(host.Server, Password);

						ServerException refused = Assert.Throws<ServerException>
						(
							() => ConnectAsAdministrator(host.Server, String.Empty),
							"An instance created with an administrator password still accepted a blank-password login as Admin."
						);
						Assert.That(refused.Code, Is.EqualTo((int)ServerException.Codes.InvalidPassword), "The blank-password login was refused for some other reason than the password.");
					}
				);

				// The same instance again, supplying the empty string - which is what a caller passing on whatever an operator
				// typed hands in when they typed nothing, and must mean the same as supplying nothing at all. Silence from both
				// warnings here is what proves the password reached the catalog store rather than only the first start's cached
				// account object.
				Start
				(
					directory,
					NewInstanceName,
					ports,
					String.Empty,
					host =>
					{
						Assert.That(host.UnsetAdministratorPasswordWarning, Is.Null, "The password an instance was created with did not reach its catalog store: the next start of it found a blank administrator password.");
						Assert.That(NotAppliedWarning(host), Is.Null, "An empty administrator password was reported as one that could not be applied, rather than as nothing supplied.");
					}
				);
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void TestAnAdministratorPasswordIsNotAppliedToAnInstanceThatAlreadyExists()
		{
			string directory = TestEnvironment.NewDirectory(ExistingInstanceName);
			try
			{
				TestEnvironment.CopyLibraries(Path.Combine(directory, TestServerInstance.LibrariesFolderName), new string[0]);
				int[] ports = HostedInstance.ReserveLoopbackPorts(2);

				// Created the way an instance is created when nobody supplies a password: with none, and warned about it.
				Start
				(
					directory,
					ExistingInstanceName,
					ports,
					null,
					host => Assert.That(host.UnsetAdministratorPasswordWarning, Is.Not.Null, "An instance created with no administrator password said nothing about it.")
				);

				// The same instance, now given a password that has nowhere to go: the catalog it would have been applied to as
				// it was created already exists.
				Start
				(
					directory,
					ExistingInstanceName,
					ports,
					Password,
					host =>
					{
						Assert.That(NotAppliedWarning(host), Is.Not.Null, "A password supplied to a start that creates no catalog was dropped silently.");

						// Untouched, which is the whole point of applying a supplied password on a first run only.
						ConnectAsAdministrator(host.Server, String.Empty);
						Assert.That(host.UnsetAdministratorPasswordWarning, Is.Not.Null, "A password supplied to a start that creates no catalog was applied to the Admin account anyway.");
					}
				);
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		/// <summary>Hosts the instance in <paramref name="directory"/> having supplied <paramref name="password"/>, and runs <paramref name="use"/> against it.</summary>
		/// <remarks>The password is supplied before the start, which is the only time the server accepts one.</remarks>
		private static void Start(string directory, string instanceName, int[] ports, string password, Action<DataphorServiceHost> use)
		{
			DataphorServiceHost host = HostedInstance.NewHost();
			try
			{
				host.SupplyAdministratorPassword(password);
				host.Start(HostedInstance.Configuration(instanceName, directory, ports[0], false, ports[1]));
				use(host);
			}
			finally
			{
				host.Stop();
			}
		}

		/// <summary>The warning the hosted server wrote because a password it was given could not be applied, or null when it wrote none.</summary>
		/// <remarks>Read off the server rather than the host: the capability is the server's, and the host only passes a password through to it.</remarks>
		private static string NotAppliedWarning(DataphorServiceHost host)
		{
			return ((Server)host.Server).AdministratorPasswordNotAppliedWarning;
		}

		/// <summary>Logs in as the administrator with <paramref name="password"/> and runs a statement, so that a refused login is a failure here rather than at the next call.</summary>
		private static void ConnectAsAdministrator(IServer server, string password)
		{
			IServerSession session = server.Connect(new SessionInfo(Engine.AdminUserID, password));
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
	}
}
