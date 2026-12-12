/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.Versioning;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Runtime;
using Alphora.Dataphor.TestFixtures;

// The host assembly's string table, aliased because Alphora.Dataphor.DAE.Strings is nearer this namespace and would
// win the unqualified name - returning null for a resource it does not have rather than failing to compile.
using HostStrings = Alphora.Dataphor.DAE.Service.Strings;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// The two programs the product ships a server as - <c>DAEServer.exe</c> and <c>DAEService.exe</c>, one program
	/// under two names - run as published files: that each launches, and that a server started that way serves the
	/// shipped client over a socket and stops cleanly when a console break arrives.
	/// </summary>
	/// <remarks>
	/// <para>
	/// What nothing else establishes. <see cref="HostProgramTest"/> builds the same program's host in this process, so
	/// it says nothing about the published file - its native host, its runtime-configuration file, or the dependency
	/// closure needed to reach <c>Main</c>; the out-of-process fixtures do start a real server in a real child process,
	/// but a small program of the suite's own (<c>tests/TestHarness</c>) rather than this one. Until this fixture
	/// existed, a build whose server executable would not start was a green run.
	/// </para>
	/// <para>
	/// It is also <c>host-logging-variable</c>'s characterization test. The serving case runs its child with
	/// <c>DATAPHOR_SERVER_LOGGING=off</c> and asserts that the instance was left with no <c>Log</c> folder, which is
	/// the only thing that shows the variable reaches the shipped host rather than only the member that reads a value
	/// (<see cref="HostLoggingVariableTest"/>). That arm cannot be dropped: logging off is also what keeps an elevated
	/// run - continuous-integration runners are elevated - from creating the Windows event-log source.
	/// </para>
	/// <para>
	/// Only <c>DAEServer.exe</c> serves. The two names are one program over one <c>Main</c>, so starting the second one
	/// as a server would cost another few seconds of suite time to establish nothing the launch case has not already
	/// established about <c>DAEService.exe</c>'s own file.
	/// </para>
	/// </remarks>
	// The programs are annotated Windows-only - they register a Windows service and read the Windows event log - so the
	// fixture is too, as HostProgramTest and HostLoggingVariableTest are.
	[SupportedOSPlatform("windows")]
	[TestFixture]
	// Not [Parallelizable]: the child's engine is its own, but the serving case's ProtocolClient starts a client-side
	// engine in this process, and two engines in one process share whatever engine statics are left (see the note on
	// TestServerInstance). Nothing in this project is parallelizable.
	public class ShippedHostExecutableTest
	{
		private const string InstanceName = "ShippedHost";

		/// <summary>Both names the product ships the host program under; each is a published file of its own.</summary>
		/// <remarks>
		/// The two host executables by name rather than the layout's whole program list: the other programs there are
		/// not server hosts and have cases of their own, and what notices a program added to the layout is
		/// <see cref="HostProgramTest"/>, whose list is derived from the dependency files.
		/// </remarks>
		private static readonly string[] _hostProgramNames = new string[] { ShippedHostInstance.ProgramName, "DAEService.exe" };

		/// <summary>An argument no version of either program's command line has accepted.</summary>
		private const string UnknownOption = "-nosuchswitch";

		/// <summary>The host assembly's name for the syntax message a rejected command line is reported with.</summary>
		private const string SyntaxMessageResourceName = "InvalidCommandLine";

		/// <summary>How long a program that only has to print its syntax message and exit is given.</summary>
		/// <remarks>Measured in milliseconds; it only bounds how long a program that will never exit is waited on.</remarks>
		private const int LaunchTimeoutMilliseconds = 60000;

		/// <summary>
		/// Each shipped host executable, started in place with one argument it does not know, prints the syntax message
		/// and exits 1.
		/// </summary>
		/// <remarks>
		/// <para>
		/// Four things at once, for both names and in well under a second each: that the published file's native host
		/// starts, that its runtime-configuration file is valid, that the dependency closure needed to reach
		/// <c>Main</c> is in the layout, and that the program's string resources load. What the arguments are is
		/// <see cref="HostCommandLineTest"/>'s subject, in process; this case only needs one the parser rejects, so
		/// that no server starts, no port is opened and no instance list is read.
		/// </para>
		/// <para>
		/// In place, out of the runtime layout itself and with no instance directory of its own: this run writes
		/// nothing at all - verified by hand when the case was written - so it needs neither the copy of the layout nor
		/// the private instance list that the serving case takes.
		/// </para>
		/// </remarks>
		[Test]
		public void EveryShippedHostExecutableLaunchesAndRejectsAnArgumentItDoesNotKnow()
		{
			// Read from the host assembly rather than spelled here, so that this case compares against the text the
			// programs actually print. A resource that is not there comes back null, which would make the comparison
			// below vacuous, so it is asserted first.
			string syntaxMessage = HostStrings.Get(SyntaxMessageResourceName);
			Assert.That(syntaxMessage, Is.Not.Null.And.Not.Empty, String.Format("The host assembly has no \"{0}\" string, so this case has nothing to compare against.", SyntaxMessageResourceName));

			Assert.Multiple
			(
				() =>
				{
					foreach (string programName in _hostProgramNames)
					{
						string program = Path.Combine(TestEnvironment.BinDirectory, programName);
						if (!File.Exists(program))
						{
							// Recorded and the next name tried, rather than started: a multiple-assert block goes on after a
							// failure, and starting a program that is not there would bury this message under the exception that
							// Process.Start then throws.
							Assert.Fail(String.Format("The runtime layout has no {0}, so the product ships no server under that name.", programName));
							continue;
						}

						string output, error;
						int? exitCode = Run(program, out output, out error);

						string said = String.Format("{0} said, on standard output:{1}{2}and on standard error:{1}{3}", programName, Environment.NewLine, output, error);
						Assert.That(exitCode, Is.Not.Null, String.Format("{0} did not exit within {1} seconds. {2}", programName, LaunchTimeoutMilliseconds / 1000, said));
						Assert.That(error, Does.Contain(syntaxMessage), String.Format("{0} did not report the command line it was given as invalid. {1}", programName, said));
						Assert.That(exitCode, Is.EqualTo(1), String.Format("{0} rejected the command line and did not exit 1, which is what a script reads. {1}", programName, said));
					}
				}
			);
		}

		/// <summary>Runs a program with <see cref="UnknownOption"/>, and gives what it said and its exit code, or null where it did not exit.</summary>
		private static int? Run(string program, out string output, out string error)
		{
			ProcessStartInfo startInfo = new ProcessStartInfo(program);
			startInfo.ArgumentList.Add(UnknownOption);
			startInfo.WorkingDirectory = TestEnvironment.BinDirectory;
			startInfo.UseShellExecute = false;
			startInfo.CreateNoWindow = true;
			startInfo.RedirectStandardOutput = true;
			startInfo.RedirectStandardError = true;

			using (Process process = Process.Start(startInfo))
			{
				// The bounded wait first and the output read after it, which is what makes the bound mean anything: a read
				// to end returns at end of file, so a program that neither wrote nor exited would hang the run here rather
				// than fail this case. Safe in the other direction only because this program writes one short line and
				// nothing more - a program that could fill either pipe would block until the wait above gave up on it and
				// has to be drained asynchronously from the start, as the server child of ShippedHostInstance is.
				bool exited = process.WaitForExit(LaunchTimeoutMilliseconds);
				if (!exited)
				{
					try
					{
						process.Kill(entireProcessTree: true);
					}
					// It exited between the wait and here, so there is nothing left to kill.
					catch (InvalidOperationException) { }
				}

				error = process.StandardError.ReadToEnd();
				output = process.StandardOutput.ReadToEnd();
				return exited ? process.ExitCode : (int?)null;
			}
		}

		/// <summary>
		/// <c>DAEServer.exe</c>, started on a private instance list, serves the shipped client over a socket and stops
		/// cleanly when a console break arrives: exit code 0, no log written, and a catalog store that was closed
		/// rather than abandoned.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The three things asserted after the stop are each about something a start and a connect cannot show. The
		/// exit code says the program stopped by itself rather than being killed, which is the stop an operator gives a
		/// console server and the one a service control manager's shutdown becomes. The absent <c>Log</c> folder says
		/// <c>DATAPHOR_SERVER_LOGGING=off</c> reached the host. And the catalog folder holding the store file alone
		/// says the stop was clean: the SQLite store's write-ahead log and shared-memory files are folded back in and
		/// deleted when the store is closed, so either of them still being there is an abrupt stop. The store file is
		/// <c>DAECatalog</c> with no extension, which is how every instance of this suite is configured; an instance
		/// configured with no connection string at all would have <c>DAECatalog.sqlite</c> there instead.
		/// </para>
		/// <para>
		/// Deliberately nothing about what the server then does on the wire beyond answering: the protocol, the
		/// streams, the quotas and the faults all run against the real host with the real client over a real socket in
		/// <see cref="CoreWcfProtocolTest"/> and <see cref="OutOfProcessProtocolTest"/>, and starting the published
		/// executable changes no part of that path.
		/// </para>
		/// <para>
		/// One thing this case must not do: ask the server for its log list (the D4 operator
		/// <c>Diagnostics.ListLogs</c>, which Dataphoria's log view derives over). That call creates the empty
		/// <c>Log</c> folder whatever logging is set to, which would make the assertion below fail for a reason that is
		/// nothing to do with the variable; the <c>NOTE:</c> at <c>Server.GetLogDirectory</c> records it.
		/// </para>
		/// </remarks>
		[Test]
		public void TheShippedHostServesTheShippedClientAndStopsOnAConsoleBreak()
		{
			using (ShippedHostInstance instance = new ShippedHostInstance(InstanceName))
			{
				using (ProtocolClient client = new ProtocolClient(instance.HostName, instance.InstanceName, instance.PortNumber))
					client.OnProcess
					(
						process => Assert.That((int)process.Evaluate("1 + 1", null).AsNative, Is.EqualTo(2), instance.Diagnostic("The shipped host does not answer the shipped client over the wire."))
					);

				instance.Stop();

				Assert.That(instance.ExitCode, Is.EqualTo(0), instance.Diagnostic("The shipped host did not stop by itself, with exit code 0, when it was sent a console break."));

				string logDirectory = Path.Combine(instance.InstanceDirectory, Server.DefaultLogDirectory);
				Assert.That
				(
					Directory.Exists(logDirectory),
					Is.False,
					instance.Diagnostic(String.Format("The instance has a {0} folder (\"{1}\"), so {2} did not turn this server's logging off - which on an elevated run also means it created the Windows event-log source.", Server.DefaultLogDirectory, logDirectory, "DATAPHOR_SERVER_LOGGING"))
				);

				string catalogDirectory = Path.Combine(instance.InstanceDirectory, Server.DefaultCatalogDirectory);
				Assert.That
				(
					CatalogFileNames(catalogDirectory),
					Is.EqualTo(new string[] { TestInstanceLayout.CatalogStoreFileName }),
					instance.Diagnostic(String.Format("The catalog folder (\"{0}\") holds more than the store file, so the catalog store was not closed: a clean close folds the write-ahead log and the shared-memory file back in and deletes them.", catalogDirectory))
				);
			}
		}

		/// <summary>Every file in the instance's catalog folder, by name, in a fixed order.</summary>
		private static string[] CatalogFileNames(string catalogDirectory)
		{
			if (!Directory.Exists(catalogDirectory))
				return new string[0];

			string[] result = Array.ConvertAll(Directory.GetFiles(catalogDirectory), Path.GetFileName);
			Array.Sort(result, StringComparer.OrdinalIgnoreCase);
			return result;
		}
	}
}
