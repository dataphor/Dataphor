/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;

using Alphora.Dataphor.DAE.Server;

namespace Alphora.Dataphor.TestFixtures
{
	/// <summary>
	/// One Dataphor server running as the program the product ships - <c>DAEServer.exe</c>, out of a copy of the
	/// runtime layout's bin folder - for the life of a case: a temporary root with an instance list of its own, a free
	/// loopback port, the published executable started on it, and a console break to stop it again.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The third of the family. <see cref="HostedInstance"/> starts a host in the test's own process and
	/// <see cref="OutOfProcessInstance"/> starts the suite's own server program in a child process; this class is
	/// shaped like that one and shares its port reservation and configuration. What only this one establishes is that
	/// the <em>published file</em> runs: its native host, its runtime-configuration file, and the dependency closure
	/// needed to reach <c>Main</c>.
	/// </para>
	/// <para>
	/// <see cref="OutOfProcessInstance"/> is not to be pointed at this executable. It needs four things the shipped
	/// host does not have and should not grow: the <c>READY</c> line that tells a fixture which instance, port and
	/// listener setting the child is serving; a stop that also happens when the test process dies and the child's
	/// standard input reaches end of file; a listen address on the loopback literal, so that no ordinary case opens a
	/// port another machine can reach; and a connection idle threshold, for the case that watches a connection be
	/// reclaimed.
	/// </para>
	/// <para>
	/// The stop is a console break, delivered by a short-lived run of the test harness
	/// (<c>DAE.Test.Harness break &lt;pid&gt;</c>). The child has a console of its own because it is started with
	/// <c>CreateNoWindow</c>, so the stopper frees whatever console it was given, attaches to the child's, and
	/// generates the event there; it has to be a separate process, because a fixture cannot free and reattach the test
	/// runner's own console without breaking the rest of the run. tests/TestHarness/Program.cs says why that program
	/// installs a control handler of its own.
	/// </para>
	/// <para>
	/// The one exposure to state outside the temporary root is the listen address. The shipped host listens on the
	/// machine's own name, deliberately and for a measured reason - a name makes CoreWCF bind both address families,
	/// where a literal binds one and leaves a client whose name resolves to the other paying about two seconds per
	/// channel open (see <see cref="OutOfProcessInstance.HostName"/>) - and nothing can tell it otherwise, because
	/// <c>DataphorServiceHost.HostName</c> is a property of the host object rather than a setting a
	/// <see cref="ServerConfiguration"/> carries. So while this child runs, a dynamically reserved high port is bound
	/// on every interface, for a few seconds, subject to whatever the machine's firewall allows inbound. That is the
	/// suite's second deliberate exception to "no test opens a port another machine can reach", after the listening
	/// child of the ServerLink coverage script, and the smaller of the two. A client still reaches it on the loopback
	/// literal, which is what <see cref="HostName"/> gives.
	/// </para>
	/// <para>
	/// A test run killed outright leaves this child running, where it does not leave
	/// <see cref="OutOfProcessInstance"/>'s: that child stops when its standard input reaches end of file, and the
	/// shipped host has no such path to be given, so this one is a separate process with nothing watching it. Its port
	/// is ephemeral and its folder is swept by the next run.
	/// </para>
	/// </remarks>
	// NOTE: the start, the bounded wait, the captured output, the stop and the diagnostic of this class and of
	// OutOfProcessInstance are one shape over two different signals - two copies, which is bearable and was the shape
	// this class was asked for. A fourth child-process fixture is the point to extract that scaffolding rather than
	// copy it again.
	public sealed class ShippedHostInstance : IDisposable
	{
		/// <summary>The shipped host program this class starts, by its name in the runtime layout's bin folder.</summary>
		/// <remarks>
		/// The console name of the two the product ships. DAEService.exe is the same program under the name a Windows
		/// service registration carries, so starting it here would establish nothing more; what covers that file is the
		/// launch case of tests/DAE.Server.Tests/ShippedHostExecutableTest.cs.
		/// </remarks>
		public const string ProgramName = "DAEServer.exe";

		/// <summary>The folder under the root holding the child's instance list, which is what DATAPHOR_INSTANCE_DIRECTORY names.</summary>
		private const string InstancesFolderName = "Instances";

		/// <summary>The copy of the layout's bin folder this class starts the program out of.</summary>
		private const string BinFolderName = "HostBin";

		/// <summary>The instance-name switch of the host's command line; see src/hosts/Host/HostCommandLine.cs.</summary>
		private const string InstanceOption = "-n";

		// The shipped host's own logging switch and the value that turns logging off. Spelled here because this project
		// does not compile against the host assembly; src/hosts/Host/DataphorHost.cs declares the same two as
		// DataphorHost.LoggingVariableName and DataphorHost.LoggingOff and is the one to change.
		private const string LoggingVariableName = "DATAPHOR_SERVER_LOGGING";
		private const string LoggingOff = "off";

		/// <summary>The test harness mode that sends a console break; tests/TestHarness/Program.cs declares the same string.</summary>
		private const string BreakMode = "break";

		/// <summary>How long the child is given to serve its port, counted from the moment it was started.</summary>
		/// <remarks>Generous: a first start creates the catalog store from scratch and registers the General library.</remarks>
		private const int ReadyTimeoutMilliseconds = 120000;

		/// <summary>How often the wait for the port looks; it only bounds how long a child that failed to start is waited on.</summary>
		private const int ReadyPollMilliseconds = 50;

		/// <summary>How long the child is given to exit after it is sent the break.</summary>
		/// <remarks>
		/// Well above the ten seconds NetTcpServiceHost gives Kestrel to close connections a client still holds open,
		/// plus the engine's own shutdown and the sixty seconds DataphorHost.ShutdownTimeout allows for both: the point
		/// of sending the break is to find out that the program stops by itself.
		/// </remarks>
		private const int StopTimeoutMilliseconds = 90000;

		/// <summary>How long a killed child, or the stopper, is given to go.</summary>
		private const int KillTimeoutMilliseconds = 15000;

		public ShippedHostInstance(string instanceName)
		{
			_instanceName = instanceName;
			_directory = TestFixtureEnvironment.NewDirectory(instanceName);
			try
			{
				// One listener per machine serves every instance on it, so this instance is configured not to listen and
				// opens exactly one port, the one reserved here: never the product's 8060 or 8061, and never a port a
				// real instance could own.
				// NOTE: the port is probed on the loopback literal while the shipped host binds the machine's name, so a
				// port held by a socket bound to one specific non-loopback address would probe free and then fail the
				// child's bind. Improbable in the ephemeral range, and loud when it happens - the child fails to start
				// and its standard error is in the diagnostic - so the probe is left as the rest of the suite's.
				_portNumber = HostedInstance.ReserveLoopbackPorts(1)[0];

				// Out of a copy, never the layout itself. A server run writes nothing into bin - verified by hand, byte
				// for byte, when this class was written - so the copy is insurance rather than necessity: it is
				// tools/layout/Layout.csproj that mirrors that folder, deleting what it did not put there, so a build's
				// output must not be able to depend on whether a test has run.
				// NOTE: 69 MB and 269 files in Debug (measured 2026-12-12), copied once per instance of this class,
				// which is a second or two. A second fixture that wants a copy should share this one, not take another.
				_binDirectory = Path.Combine(_directory, BinFolderName);
				TestFixtureEnvironment.CopyDirectory(TestFixtureEnvironment.BinDirectory, _binDirectory);

				// No libraries named: System is built in, and the server creates General - in this copy, never in the
				// runtime layout or the repository. This is also what makes the library directory the server requires.
				TestFixtureEnvironment.CopyLibraries(Path.Combine(_directory, TestInstanceLayout.LibrariesFolderName), new string[0]);

				_instanceDirectory = Path.Combine(_directory, InstancesFolderName);
				Directory.CreateDirectory(_instanceDirectory);
				WriteInstanceList(HostedInstance.Configuration(_instanceName, _directory, _portNumber, false, 0));

				Start();
			}
			catch
			{
				Dispose();
				throw;
			}
		}

		/// <summary>The instance's own temporary root: its instance list, its library copy, its bin copy and its catalog are all under it.</summary>
		private readonly string _directory;

		/// <summary>The folder holding the one instance list the child reads; DATAPHOR_INSTANCE_DIRECTORY names it.</summary>
		private readonly string _instanceDirectory;

		/// <summary>The copy of the layout's bin folder the program is started out of.</summary>
		private readonly string _binDirectory;

		private readonly string _instanceName;
		public string InstanceName => _instanceName;

		/// <summary>
		/// The instance's own data folder, which its configuration names: its catalog is under this, and so is its log
		/// where it keeps one.
		/// </summary>
		/// <remarks>What a case reads to find out what the run left behind - whether a log was written, and how the catalog store was closed.</remarks>
		public string InstanceDirectory => Path.Combine(_directory, TestInstanceLayout.InstanceFolderName);

		private readonly int _portNumber;
		/// <summary>The child's port; never 8060 or 8061, and never a port a real instance could own.</summary>
		public int PortNumber => _portNumber;

		/// <summary>The host name a client connects to.</summary>
		/// <remarks>
		/// The loopback literal, although the shipped host publishes its endpoint addresses under the machine's own name:
		/// the host-name part of an address is not compared when a CoreWCF call is dispatched, the path is (measured;
		/// recorded under "CoreWCF hosting" in docs/modernization-plan.md). So a client needs no name this class could
		/// not give it, and the remarks on the class say what binding the machine's name costs.
		/// </remarks>
		public string HostName => HostedInstance.LoopbackAddress;

		private Process _process;

		private int? _exitCode;
		/// <summary>The child's exit code once it has stopped, or null while it is still running.</summary>
		public int? ExitCode => _exitCode;

		private bool _wasStarted;
		private bool _wasKilled;

		/// <summary>What the stopper could not do, for the diagnostic, or null where it reported success.</summary>
		private string _stopProblem;

		private readonly ChildOutput _childOutput = new ChildOutput();

		/// <summary>Writes the child's whole instance list: one instance, the one it is started on.</summary>
		/// <remarks>
		/// A plain file write, through the same serializer the product reads the file with, rather than
		/// InstanceManager.Save - which writes wherever the *test* process resolves its instance directory to. Nothing
		/// here touches the static InstanceManager.InstanceDirectory, so no other fixture in this process is disturbed
		/// by this one, and this one depends on nothing another fixture has set.
		/// </remarks>
		private void WriteInstanceList(ServerConfiguration configuration)
		{
			InstanceConfiguration instances = new InstanceConfiguration();
			instances.Instances.Add(configuration);
			instances.Save(Path.Combine(_instanceDirectory, InstanceManager.InstanceConfigurationFileName));
		}

		private void Start()
		{
			string program = Path.Combine(_binDirectory, ProgramName);
			if (!File.Exists(program))
				throw new InvalidOperationException(String.Format("The shipped host program is missing: \"{0}\" does not exist. Build the runtime layout - dotnet build Dataphor.slnx, with the same -c configuration.", program));

			ProcessStartInfo startInfo = new ProcessStartInfo(program);
			startInfo.ArgumentList.Add(InstanceOption);
			startInfo.ArgumentList.Add(_instanceName);

			// The child's whole view of where instances live, and the only thing keeping this machine's instance list and
			// %ProgramData% out of a case. Its environment is otherwise this process's, so a developer who has either of
			// these set for their own use has it overwritten here, which is what we want.
			startInfo.Environment[InstanceManager.InstanceDirectoryVariableName] = _instanceDirectory;
			// Logging off, as everywhere in this suite: a logging server in an elevated process - continuous-integration
			// runners are elevated - creates and writes the Windows event-log source. A case asserts that the instance
			// was left with no Log folder, which is what shows this reached the host - so this child, unlike
			// OutOfProcessInstance's, is kept quiet even when DATAPHOR_TEST_LOGGING asks the suite's servers to log.
			startInfo.Environment[LoggingVariableName] = LoggingOff;

			// So that anything the child resolves relative to its working directory lands under this temporary root.
			startInfo.WorkingDirectory = _directory;
			startInfo.UseShellExecute = false;
			// A console of the child's own, which is what the stop attaches to. Without it the child would share this
			// process's console where there is one, and a break generated there would reach the test runner as well.
			startInfo.CreateNoWindow = true;
			// Redirected although nothing is ever written to it, so that the child cannot read the test runner's own
			// standard input. The shipped host reads none - host-generic-host replaced 3.1's Console.ReadLine() with the
			// Generic Host's console lifetime.
			startInfo.RedirectStandardInput = true;
			startInfo.RedirectStandardOutput = true;
			startInfo.RedirectStandardError = true;

			_process = new Process();
			_process.StartInfo = startInfo;
			_process.OutputDataReceived += OnOutputDataReceived;
			_process.ErrorDataReceived += OnErrorDataReceived;
			_process.Start();
			_wasStarted = true;

			// Drained from the moment the process starts, and asynchronously: a child that fills a pipe buffer nobody
			// reads stops, and reading one stream to its end while the other fills up deadlocks.
			_process.BeginOutputReadLine();
			_process.BeginErrorReadLine();

			if (!WaitForThePortOrExit())
				throw new InvalidOperationException(Diagnostic(String.Format("The shipped host did not serve port {0} within {1} seconds.", _portNumber, ReadyTimeoutMilliseconds / 1000)));

			// A host that bound its port and then went is a port with no server behind it: without this a case would
			// fail on a refused connection instead of on what actually happened.
			if (_process.HasExited)
				throw new InvalidOperationException(Diagnostic("The shipped host served its port and then exited."));
		}

		/// <summary>Waits until the child's port is listening, the child exits, or the wait runs out of time.</summary>
		/// <remarks>
		/// <para>
		/// The port rather than a line of the child's output: the shipped host prints its host lifecycle lines, but they
		/// are a logger's text rather than a contract a fixture may parse, and the port is what a client needs. It is
		/// bound after the engine is up - the order of the instance log's lines shows it - so one connect after it
		/// appears needs no retry.
		/// </para>
		/// <para>
		/// The exit ends the wait as well, so a child that failed to start fails the case with its own captured output
		/// rather than on a timeout. Polled rather than driven by Process.Exited, which fires on a thread-pool thread
		/// and so could reach this object after it has been disposed.
		/// </para>
		/// </remarks>
		// NOTE: each look enumerates every listening TCP socket on the machine, which a start of about five seconds does
		// a hundred times. Nothing measurable beside the start itself; if several fixtures ever wait this way at once,
		// or a start gets much longer, poll the port with a connect attempt instead of reading the machine's table.
		private bool WaitForThePortOrExit()
		{
			for (int waited = 0; waited < ReadyTimeoutMilliseconds; waited += ReadyPollMilliseconds)
			{
				if (HostedInstance.IsListeningOn(_portNumber))
					return true;

				if (_process.HasExited)
				{
					// The overload with no timeout also waits for the asynchronous readers, so the diagnostic has
					// everything the child said. See the NOTE in Stop for what that wait depends on.
					_process.WaitForExit();
					return false;
				}

				Thread.Sleep(ReadyPollMilliseconds);
			}
			return HostedInstance.IsListeningOn(_portNumber);
		}

		private void OnOutputDataReceived(object sender, DataReceivedEventArgs arguments)
		{
			_childOutput.AppendOutput(arguments.Data);
		}

		private void OnErrorDataReceived(object sender, DataReceivedEventArgs arguments)
		{
			_childOutput.AppendError(arguments.Data);
		}

		/// <summary>Everything there is to say about the child, for the message of a failing assertion.</summary>
		/// <remarks>Its own output included: a host that failed to start said why there, and nowhere else.</remarks>
		public string Diagnostic(string problem)
		{
			return
				_childOutput.Diagnostic
				(
					_stopProblem == null ? problem : problem + Environment.NewLine + _stopProblem,
					"shipped host process",
					Path.Combine(_binDirectory, ProgramName),
					DescribeState()
				);
		}

		private string DescribeState()
		{
			if (_process == null)
			{
				if (!_wasStarted)
					return "was never started";
				if (_exitCode == null)
					return _wasKilled ? "was killed and was not seen to exit within the time allowed" : "was not seen to exit";
				return String.Format("exited with code {0}{1}", _exitCode, _wasKilled ? " after being killed, because it did not stop when it was sent a console break" : "");
			}

			try
			{
				return _process.HasExited ? String.Format("exited with code {0}", _process.ExitCode) : "is still running";
			}
			catch (InvalidOperationException exception)
			{
				return "could not be inspected: " + exception.Message;
			}
		}

		/// <summary>
		/// Stops the child: a console break, then a bounded wait, then a kill of it and anything it started. Does
		/// nothing the second time, so a case may stop the child and the fixture still dispose this object.
		/// </summary>
		public void Stop()
		{
			Process process = _process;
			if (process == null)
				return;
			_process = null;

			using (process)
			{
				// Only while it is still running: a process id is free to be reused the moment its process goes, and
				// the break is generated on whatever console that id names by then - another program's, which would
				// be stopped instead of this one.
				if (!process.HasExited)
					AskToStop(process);

				if (!process.WaitForExit(StopTimeoutMilliseconds))
				{
					_wasKilled = true;
					try
					{
						process.Kill(entireProcessTree: true);
					}
					// It exited between the wait above and here, so there is nothing left to kill.
					catch (InvalidOperationException) { }
					process.WaitForExit(KillTimeoutMilliseconds);
				}

				if (process.HasExited)
				{
					// The overload with no timeout also waits for the asynchronous readers, so the captured output is complete.
					// NOTE: that wait ends when both pipes reach end of file, which is when the last handle to them closes - so
					// it would not end if the child ever started a process of its own that outlived it and inherited them. A
					// server starts none.
					process.WaitForExit();
					_exitCode = process.ExitCode;
				}
			}
		}

		/// <summary>Sends the console break that asks the child to stop, through a short-lived run of the test harness.</summary>
		/// <remarks>
		/// What the stopper could not do is recorded for the diagnostic rather than thrown: a break that was not
		/// delivered leaves the child running, which the kill behind the wait in <see cref="Stop"/> deals with, and the
		/// case then fails on an exit code that is not zero - with this text beside it, saying why.
		/// </remarks>
		private void AskToStop(Process process)
		{
			ProcessStartInfo startInfo = new ProcessStartInfo(TestFixtureEnvironment.TestHarnessPath);
			startInfo.ArgumentList.Add(BreakMode);
			startInfo.ArgumentList.Add(process.Id.ToString());
			startInfo.WorkingDirectory = _directory;
			startInfo.UseShellExecute = false;
			// A console of its own, which it frees before it attaches to the child's: it must not be given the test
			// runner's, and a process with no console at all has nothing to free.
			startInfo.CreateNoWindow = true;
			startInfo.RedirectStandardOutput = true;
			startInfo.RedirectStandardError = true;

			try
			{
				using (Process stopper = Process.Start(startInfo))
				{
					// The bounded wait first and the output read after it, which is what makes that bound mean anything: a
					// read to end returns at end of file, so a stopper that wedged with its pipes still open would hang this
					// wait for ever rather than fail it. Safe in the other direction only because this program writes at most
					// one short line - a child that could fill a pipe nobody is reading has to be drained asynchronously from
					// the start, as the server child above is.
					if (!stopper.WaitForExit(KillTimeoutMilliseconds))
					{
						_stopProblem = String.Format("The console-break program ({0}) did not exit within {1} seconds.", TestFixtureEnvironment.TestHarnessPath, KillTimeoutMilliseconds / 1000);
						try
						{
							stopper.Kill(entireProcessTree: true);
						}
						catch (InvalidOperationException) { }
						return;
					}

					if (stopper.ExitCode != 0)
						_stopProblem = String.Format("The console-break program ({0}) exited with code {1} and said: {2}", TestFixtureEnvironment.TestHarnessPath, stopper.ExitCode, stopper.StandardError.ReadToEnd());
				}
			}
			catch (Exception exception) when (exception is Win32Exception || exception is InvalidOperationException || exception is IOException)
			{
				_stopProblem = String.Format("The console-break program ({0}) could not be run. {1}", TestFixtureEnvironment.TestHarnessPath, exception.Message);
			}
		}

		/// <summary>Stops the child and removes its folder, on the constructor's failure path as well as a fixture's teardown.</summary>
		public void Dispose()
		{
			try
			{
				Stop();
			}
			finally
			{
				// Only after the exit wait: a folder the child still has files open in cannot be removed, and
				// TryDeleteDirectory reports and leaves one it cannot remove for the next run's sweep.
				TestFixtureEnvironment.TryDeleteDirectory(_directory);
			}
		}
	}
}
