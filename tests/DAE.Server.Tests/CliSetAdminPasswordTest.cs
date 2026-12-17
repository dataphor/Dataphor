/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.CommandLine;
using System.IO;
using System.Runtime.Versioning;

using NUnit.Framework;

using Alphora.Dataphor.Cli;
using Alphora.Dataphor.TestFixtures;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// <c>dataphor server set-admin-password</c> against an instance: that the password it is given is the password the
	/// administrator can then log in with, and that a blank login stops working.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The password carries an apostrophe, which is what makes this a test of the parameter rather than of quoting: the
	/// command passes the value to <c>SetPassword</c> as a parameter of the statement, so a D4 string literal is never
	/// built and the apostrophe needs no doubling. A password quoted into the statement text instead would fail here.
	/// </para>
	/// <para>
	/// Two engines over one instance directory, as <see cref="AdministratorPasswordOnFirstRunTest"/> uses: the command
	/// starts an engine of its own with <c>--in-process</c>, and what is asserted is what reached the catalog store,
	/// which only a later start can answer. The fixture points the static instance directory at a folder of this run's
	/// own for the whole of its run, as every other fixture that drives this command line does, so that nothing reads
	/// or writes the machine's own instance list.
	/// </para>
	/// </remarks>
	// The verb is registered behind a platform guard with the rest of the server group, so the fixture is Windows-only
	// as CliServerCommandTest is.
	[SupportedOSPlatform("windows")]
	[TestFixture]
	// Not [Parallelizable]: the case starts engines in this process (see the note on TestServerInstance), and the
	// fixture redirects the static instance directory for the whole of its run.
	public class CliSetAdminPasswordTest
	{
		private const string InstanceName = "CliSetAdminPassword";

		/// <summary>With an apostrophe in it, for the reason the fixture's remark gives, and a space, which must survive too.</summary>
		private const string Password = "it's a password";

		/// <summary>This run's own instance list, which the command reads in place of the machine's.</summary>
		private string _instanceListDirectory;

		[OneTimeSetUp]
		public void SetUpFixture()
		{
			_instanceListDirectory = TestEnvironment.NewDirectory("CliSetAdminPasswordInstanceList");
			InstanceManager.InstanceDirectory = _instanceListDirectory;
		}

		[OneTimeTearDown]
		public void TearDownFixture()
		{
			// Cleared rather than put back: the property resolves the whole order rather than reporting what was set, so
			// there is no prior value to save.
			InstanceManager.InstanceDirectory = null;
			if (_instanceListDirectory != null)
			{
				TestEnvironment.TryDeleteDirectory(_instanceListDirectory);
				_instanceListDirectory = null;
			}
		}

		[Test]
		public void TheCommandSetsAPasswordTheAdministratorCanThenLogInWith()
		{
			string directory = TestEnvironment.NewDirectory(InstanceName);
			try
			{
				TestEnvironment.CopyLibraries(Path.Combine(directory, TestServerInstance.LibrariesFolderName), new string[0]);

				// This start creates the instance's catalog, so the account the command sets the password on is one
				// created with none - which is the state every instance an operator reaches for this command is in.
				Invocation set = Invoke(directory, "server", "set-admin-password", "--admin-password", Password);
				Assert.That(set.ExitCode, Is.EqualTo(ExitCode.Success), set.Diagnosis);
				Assert.That(set.Output + set.Error, Does.Not.Contain(Password), "the command wrote the password it was given to one of its own output streams");
				// Where the command went, and not the --instance switch: an alias carries its own instance and wins over that
				// switch, so a report built from the switch names an instance the command never reached.
				Assert.That(set.Output, Does.Contain(InstanceName + "@this process"), "the command did not say which server it set the password on");

				using (Server engine = StartAnEngineOn(directory))
				{
					ConnectAsAdministrator(engine, Password);

					ServerException refused =
						Assert.Throws<ServerException>
						(
							() => ConnectAsAdministrator(engine, String.Empty),
							"the administrator of an instance that has been given a password still accepted a blank-password login"
						);
					Assert.That(refused.Code, Is.EqualTo((int)ServerException.Codes.InvalidPassword), "the blank-password login was refused for some other reason than the password");
				}
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		/// <summary>Logs in as the administrator with <paramref name="password"/> and runs a statement, so that a refused login fails here rather than at the next call.</summary>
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

		/// <summary>
		/// A second engine over the same instance directory, which is what reads the password back out of the catalog
		/// store the command's own engine wrote it to.
		/// </summary>
		/// <remarks>
		/// Built from a configuration rather than from a <see cref="TestServerInstance"/>, as <c>CliCatalogCommandTest</c>
		/// does and for the same reason: that class configures a catalog store connection string of its own, so its
		/// catalog file would not be the file the command line resolved.
		/// </remarks>
		private static Server StartAnEngineOn(string directory)
		{
			ServerConfiguration configuration = new ServerConfiguration();
			configuration.Name = InstanceName;
			configuration.LibraryDirectories = Path.Combine(directory, TestServerInstance.LibrariesFolderName);
			configuration.InstanceDirectory = Path.Combine(directory, TestServerInstance.InstanceFolderName);

			Server result = new Server();
			configuration.ApplyTo(result);
			result.LoggingEnabled = TestEnvironment.LoggingEnabled;
			try
			{
				result.Start();
				return result;
			}
			catch
			{
				result.Dispose();
				throw;
			}
		}

		/// <summary>What one run of the program produced.</summary>
		private sealed class Invocation
		{
			public int ExitCode;
			public string Output;
			public string Error;
			public string CommandLine;

			/// <summary>What to put in a failing assertion: the command line, and both streams.</summary>
			public string Diagnosis
			{
				get { return String.Format("dataphor {0}\r\nexit code {1}\r\nstandard output:\r\n{2}\r\nstandard error:\r\n{3}", CommandLine, ExitCode, Output, Error); }
			}
		}

		/// <summary>Runs the given command line with the switches that start an engine over <paramref name="directory"/> appended.</summary>
		private static Invocation Invoke(string directory, params string[] args)
		{
			string[] commandLine =
				new string[]
				{
					"--in-process",
					"--instance", InstanceName,
					"--library-directory", Path.Combine(directory, TestServerInstance.LibrariesFolderName),
					"--instance-directory", Path.Combine(directory, TestServerInstance.InstanceFolderName)
				};
			string[] whole = new string[args.Length + commandLine.Length];
			args.CopyTo(whole, 0);
			commandLine.CopyTo(whole, args.Length);

			StringWriter output = new StringWriter();
			StringWriter error = new StringWriter();
			InvocationConfiguration configuration = new InvocationConfiguration();
			configuration.Output = output;
			configuration.Error = error;

			Invocation result = new Invocation();
			result.CommandLine = String.Join(" ", whole);
			result.ExitCode = Program.Run(whole, configuration);
			result.Output = output.ToString();
			result.Error = error.ToString();
			return result;
		}
	}
}
