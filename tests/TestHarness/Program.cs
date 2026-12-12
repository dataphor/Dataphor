/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace DAE.Test.Harness
{
	using Alphora.Dataphor.DAE;
	using Alphora.Dataphor.DAE.Client;
	using Alphora.Dataphor.DAE.Contracts;
	using Alphora.Dataphor.DAE.Server;
	using Alphora.Dataphor.DAE.Service;

	/// <summary>
	/// The test suite's own program for either side of a client/server case, and for the console break that stops a
	/// server running at a console. In <see cref="ServeMode"/> it hosts one Dataphor instance in a process of its own,
	/// so that a fixture in tests/DAE.Server.Tests can reach a server the way the product does - from another program,
	/// over the network. In <see cref="ClientMode"/> it is a shipped client stack holding a transaction open until it is
	/// killed, which is what a fixture needs to show what the server does about a client process that dies. In
	/// <see cref="BreakMode"/> it sends one console break to one process, which is the only way a fixture can give a
	/// console server the stop a person gives it.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The serve mode is deliberately not the shipped executable (artifacts/layout/&lt;config&gt;/bin/DAEServer.exe);
	/// tests/DAE.Server.Tests/ShippedHostExecutableTest.cs covers that file instead, through
	/// Alphora.Dataphor.TestFixtures.ShippedHostInstance, which starts it and stops it with this program's break mode.
	/// Four things this mode has that the shipped host does not have and should not grow: the <see cref="ReadyPrefix"/>
	/// line, which says which instance, port and listener setting the child is actually serving; a stop that also
	/// happens when standard input reaches end of file, so the child goes when the test run does, however that run
	/// ends; a listen address on the command line, so that an ordinary case opens no port another machine can reach;
	/// and <see cref="IdleSecondsOption"/>, for the case that watches a connection be reclaimed. It sets the two
	/// host-object properties that are not instance settings - LoggingEnabled and HostName - and then starts the
	/// production host through the production entry point.
	/// </para>
	/// <para>
	/// Everything else about the instance comes from an instance list the caller writes and points this process at with
	/// DATAPHOR_INSTANCE_DIRECTORY (<see cref="InstanceManager.InstanceDirectoryVariableName"/>), so no run of this
	/// program reads or writes the machine's own instance list.
	/// </para>
	/// <para>
	/// The client mode needs no instance list and no files of its own: it is a client, and everything it needs is on its
	/// command line. It is in this program rather than one of its own so that there is one path for a fixture to find
	/// (tests/DAE.Server.Tests records this program's build output as assembly metadata) and one place the two sides'
	/// command lines are declared.
	/// </para>
	/// </remarks>
	public static class Program
	{
		public const string ServeMode = "serve";
		public const string ClientMode = "client";
		public const string BreakMode = "break";
		public const string InstanceOption = "--instance";
		public const string HostNameOption = "--host-name";
		public const string LoggingOption = "--logging";
		public const string IdleSecondsOption = "--idle-seconds";
		public const string HostOption = "--host";
		public const string PortOption = "--port";
		public const string KeepAliveSecondsOption = "--keep-alive-seconds";
		public const string HoldTransactionOption = "--hold-transaction";

		/// <summary>The first word of the one line this program writes to standard output once the server is serving.</summary>
		/// <remarks>The rest of the line is the instance name, the port it is serving on, and listening=&lt;true|false&gt;.</remarks>
		public const string ReadyPrefix = "READY";

		/// <summary>The first word of the one line the client mode writes once its transaction is open.</summary>
		/// <remarks>
		/// The rest of the line is the table name and the identifier of the server session holding the transaction. The
		/// identifier is there so that the fixture can watch that one session go rather than a total of all of them, which
		/// its own observing session is in too.
		/// </remarks>
		public const string HoldingPrefix = "HOLDING";

		private const string ServeUsage = "DAE.Test.Harness " + ServeMode + " " + InstanceOption + " <name> [" + HostNameOption + " <name-or-address>] [" + IdleSecondsOption + " <n>] [" + LoggingOption + "]";
		private const string ClientUsage = "DAE.Test.Harness " + ClientMode + " " + HostOption + " <name-or-address> " + PortOption + " <n> " + InstanceOption + " <name> [" + KeepAliveSecondsOption + " <n>] " + HoldTransactionOption + " <table-name>";
		private const string BreakUsage = "DAE.Test.Harness " + BreakMode + " <process-id>";

		private static string Usage => ServeUsage + Environment.NewLine + "       " + ClientUsage + Environment.NewLine + "       " + BreakUsage;

		public static int Main(string[] args)
		{
			try
			{
				if (args.Length > 0)
					switch (args[0])
					{
						case ServeMode: return Serve(args);
						case ClientMode: return HoldATransactionUntilKilled(args);
						case BreakMode: return SendAConsoleBreak(args);
					}

				throw new ArgumentException("Usage: " + Usage);
			}
			catch (Exception exception)
			{
				// The whole exception: this text is all the fixture that started the process has to diagnose a failed start,
				// and it reports it as the reason the server never became ready.
				Console.Error.WriteLine(exception.ToString());
				Console.Error.Flush();
				return 1;
			}
		}

		/// <summary>
		/// Serves one instance until a line arrives on standard input, or standard input reaches its end, and then stops.
		/// </summary>
		/// <remarks>
		/// End of input matters as much as the line: when the parent process dies, this process's input pipe closes, and
		/// that is what keeps a crashed or killed test run from leaving a server behind holding a port, a catalog and a
		/// temporary folder. DataphorHost deliberately does not read standard input for the shipped host, because a
		/// server's input may be redirected or closed; for a program whose only caller is a test fixture that is the right
		/// mechanism rather than the wrong one.
		/// </remarks>
		private static int Serve(string[] args)
		{
			string instanceName = null;
			// The product default, which is what DataphorServiceHost defaults HostName to; the fixtures pass the loopback
			// literal instead, so no port this suite opens is reachable from another machine - except for a child that
			// serves a listener, which passes this default deliberately (see OutOfProcessInstance.HostName).
			string hostName = Environment.MachineName;
			// Off, which is the opposite of the shipped host's default: a test creates no machine state, and a logging
			// server in an elevated process creates the Windows event-log source. The shipped host can be told the same
			// thing since host-logging-variable, through DATAPHOR_SERVER_LOGGING, so this is no longer a reason for this
			// program to exist - the four in the remarks above are.
			bool loggingEnabled = false;
			// The product's five minutes, so a run that does not ask reclaims connections exactly as a deployment does.
			int connectionIdleTimeInSeconds = ConnectionManager.IdleTimeInSeconds;

			for (int index = 1; index < args.Length; index++)
				switch (args[index])
				{
					case InstanceOption: instanceName = OptionValue(args, ref index, ServeUsage); break;
					case HostNameOption: hostName = OptionValue(args, ref index, ServeUsage); break;
					case IdleSecondsOption: connectionIdleTimeInSeconds = OptionNumber(args, ref index, ServeUsage); break;
					case LoggingOption: loggingEnabled = true; break;
					default: throw new ArgumentException(String.Format("Unrecognized argument \"{0}\". Usage: {1}", args[index], ServeUsage));
				}

			if (String.IsNullOrEmpty(instanceName))
				throw new ArgumentException(String.Format("{0} is required. Usage: {1}", InstanceOption, ServeUsage));

			ServerConfiguration instance = RequireInstance(instanceName);

			DataphorServiceHost host = new DataphorServiceHost();
			host.InstanceName = instanceName;
			host.HostName = hostName;
			host.LoggingEnabled = loggingEnabled;
			// Below one second the host refuses to start, in the ConnectionManager constructor this reaches; the caller
			// then sees that error on standard error, which is the right answer for a value no deployment ever passes.
			host.ConnectionIdleTimeInSeconds = connectionIdleTimeInSeconds;

			// The production entry point, which reads the instance list this process was pointed at.
			host.Start();
			try
			{
				Console.Out.WriteLine("{0} {1} {2} listening={3}", ReadyPrefix, instanceName, instance.PortNumber, host.IsListening ? "true" : "false");
				Console.Out.Flush();

				Console.In.ReadLine();
			}
			finally
			{
				host.Stop();
			}

			return 0;
		}

		/// <summary>The instance this run is to serve, read from the list this process was pointed at.</summary>
		/// <remarks>
		/// Required to be there, rather than left to the host: DataphorServiceHost.Start() registers a default
		/// configuration for a name its list does not hold and saves the list, and that configuration's library directory
		/// is the runtime layout's own - which a running server writes into. A caller that got the redirection or the
		/// file wrong must fail here instead of starting a server against the layout. The port for the ready line comes
		/// from the same read, so that line also says which configuration this process actually found.
		/// </remarks>
		private static ServerConfiguration RequireInstance(string instanceName)
		{
			InstanceManager.Load();
			ServerConfiguration result = InstanceManager.Instances[instanceName];
			if (result == null)
				throw new ArgumentException
				(
					String.Format
					(
						"The instance list in \"{0}\" has no instance named \"{1}\", so there is no configuration to serve. Write one there, or set {2} to the folder that holds it.",
						InstanceManager.InstanceDirectory,
						instanceName,
						InstanceManager.InstanceDirectoryVariableName
					)
				);
			return result;
		}

		private static string OptionValue(string[] args, ref int index, string usage)
		{
			string option = args[index];
			index++;
			if (index >= args.Length)
				throw new ArgumentException(String.Format("{0} needs a value. Usage: {1}", option, usage));
			return args[index];
		}

		private static int OptionNumber(string[] args, ref int index, string usage)
		{
			string option = args[index];
			string value = OptionValue(args, ref index, usage);
			if (!Int32.TryParse(value, out int result))
				throw new ArgumentException(String.Format("{0} needs a whole number, not \"{1}\". Usage: {2}", option, value, usage));
			return result;
		}

		#region Stopping a console server

		/// <summary>The console control event a console break delivers; CTRL_BREAK_EVENT of the Windows console API.</summary>
		private const uint CtrlBreakEvent = 1;

		/// <summary>The process group a control event is generated in; zero means every process sharing this process's console.</summary>
		private const uint EveryProcessSharingTheConsole = 0;

		/// <summary>A console control handler, which answers whether it handled the event.</summary>
		private delegate bool ConsoleCtrlHandler(uint controlEvent);

		[DllImport("kernel32.dll", SetLastError = true)]
		private static extern bool FreeConsole();

		[DllImport("kernel32.dll", SetLastError = true)]
		private static extern bool AttachConsole(uint processId);

		[DllImport("kernel32.dll", SetLastError = true)]
		private static extern bool SetConsoleCtrlHandler(ConsoleCtrlHandler handler, bool add);

		[DllImport("kernel32.dll", SetLastError = true)]
		private static extern bool GenerateConsoleCtrlEvent(uint controlEvent, uint processGroupId);

		/// <summary>
		/// Sends one console break to the process named on the command line - the stop a person gives a server running
		/// at a console - and reports through this program's exit code whether the operating system delivered it.
		/// </summary>
		/// <remarks>
		/// <para>
		/// A mode of its own because none of it can be done from inside a test process: a control event is generated on
		/// a console, so the sender has to be attached to the target's console, and freeing and reattaching a console
		/// changes it for the whole process - which the test runner needs to keep its own.
		/// </para>
		/// <para>
		/// The handler is not optional. The event reaches every process attached to the console, this one included, and
		/// the default handling of a break ends the process: measured, with only SetConsoleCtrlHandler(NULL, TRUE) -
		/// which ignores Ctrl+C and not Ctrl+Break - this program ended with 0xC000013A (STATUS_CONTROL_C_EXIT), so its
		/// caller could not tell a delivered break from a failed one. A handler that returns true says the event is
		/// handled, which leaves this program free to exit 0 and report that.
		/// </para>
		/// </remarks>
		private static int SendAConsoleBreak(string[] args)
		{
			if (args.Length != 2)
				throw new ArgumentException("Usage: " + BreakUsage);

			uint processId;
			if (!UInt32.TryParse(args[1], out processId))
				throw new ArgumentException(String.Format("\"{0}\" is not a process id. Usage: {1}", args[1], BreakUsage));

			// Taken before the console is freed: attaching to another console resets this process's standard handles, so
			// a writer taken afterwards could write into the target's console rather than into the caller's pipe.
			TextWriter report = Console.Error;

			// A failure here is not one: a process started with no console of its own has nothing to free, and the
			// attach below then succeeds anyway. A free that failed while a console was attached fails that attach.
			FreeConsole();

			if (!AttachConsole(processId))
				return Failed(report, String.Format("AttachConsole({0})", processId));

			ConsoleCtrlHandler handler = controlEvent => true;
			if (!SetConsoleCtrlHandler(handler, true))
				return Failed(report, "SetConsoleCtrlHandler");

			int result = GenerateConsoleCtrlEvent(CtrlBreakEvent, EveryProcessSharingTheConsole) ? 0 : Failed(report, "GenerateConsoleCtrlEvent");

			// Holds the delegate until the event has been handled: the only other reference to it is a function pointer
			// the kernel holds, which the garbage collector does not see.
			GC.KeepAlive(handler);
			return result;
		}

		/// <summary>Reports a Windows call that failed, with the error the operating system gave, and the code to exit with.</summary>
		private static int Failed(TextWriter report, string what)
		{
			report.WriteLine("{0} failed. {1}", what, new Win32Exception(Marshal.GetLastWin32Error()).Message);
			report.Flush();
			return 1;
		}

		#endregion

		/// <summary>The client's own host name, which the server records against the connection; not a connection target.</summary>
		/// <remarks>The literal the rest of this suite's clients use, so that nothing in a server's log names this machine.</remarks>
		private const string ClientHostName = "localhost";

		/// <summary>
		/// Connects to a server with the shipped client stack, opens a transaction that creates one table, says so on
		/// standard output, and then blocks for ever: the caller kills this process, which is the case this mode exists
		/// for.
		/// </summary>
		/// <remarks>
		/// <para>
		/// Nothing below is disposed and no path leads out of this method. That is the point: a client that shut its
		/// session down, or let its process exit, would relinquish its connection the ordinary way and show nothing about
		/// a client that dies holding one. The keep-alive thread goes on pinging until the process is killed, so the
		/// server sees a client that was alive and then was not - which is what distinguishes this from a connection that
		/// was never pinged at all (tests/DAE.Server.Tests/AbandonedSessionCleanupTest.cs covers that one, in process).
		/// </para>
		/// <para>
		/// NOTE: a test process that is killed outright between starting this child and killing it leaves this process
		/// sleeping for ever, because there is deliberately no standard-input stop path here as there is in the serve
		/// mode. The fixture kills it on every path it can reach, which covers a failing or throwing case; only a kill of
		/// the test host itself escapes that. If strays are ever actually seen, give this mode the serve mode's
		/// end-of-input exit - it cannot affect a case, which kills the child while its parent is alive - and have the
		/// fixture assert the child's exit code shows a kill rather than a graceful exit.
		/// </para>
		/// </remarks>
		private static int HoldATransactionUntilKilled(string[] args)
		{
			string hostName = null;
			string instanceName = null;
			string tableName = null;
			int portNumber = 0;
			// The shipped client's two minutes, which a caller whose server runs a shorter idle threshold replaces.
			int keepAliveIntervalSeconds = LocalServer.DefaultKeepAliveInterval;

			for (int index = 1; index < args.Length; index++)
				switch (args[index])
				{
					case HostOption: hostName = OptionValue(args, ref index, ClientUsage); break;
					case PortOption: portNumber = OptionNumber(args, ref index, ClientUsage); break;
					case InstanceOption: instanceName = OptionValue(args, ref index, ClientUsage); break;
					case KeepAliveSecondsOption: keepAliveIntervalSeconds = OptionNumber(args, ref index, ClientUsage); break;
					case HoldTransactionOption: tableName = OptionValue(args, ref index, ClientUsage); break;
					default: throw new ArgumentException(String.Format("Unrecognized argument \"{0}\". Usage: {1}", args[index], ClientUsage));
				}

			RequireOption(HostOption, hostName);
			RequireOption(InstanceOption, instanceName);
			RequireOption(HoldTransactionOption, tableName);
			if (portNumber <= 0)
				throw new ArgumentException(String.Format("{0} is required and must be a port number. Usage: {1}", PortOption, ClientUsage));

			// The shipped client stack, as src/client/DAE.Client/ServerConnection.cs assembles it for a connection alias
			// and as tests/DAE.Server.Tests/ProtocolClient.cs assembles it in the test process: a ClientServer on the
			// product's binding, wrapped in a LocalServer. The LocalServer is what pings.
			ClientServer clientServer = new ClientServer(hostName, instanceName, portNumber, ConnectionSecurityMode.Default, 0, ConnectionSecurityMode.Default);
			LocalServer localServer = new LocalServer(clientServer, false, ClientHostName, keepAliveIntervalSeconds);
			IServerSession session = localServer.Connect(new SessionInfo("Admin", ""));
			IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
			process.BeginTransaction(IsolationLevel.CursorStability);
			process.Execute(String.Format("create table {0} {{ ID : Integer, key {{ ID }} }};", tableName), null);

			// The server's own identifier for this session, which is what its System.Sessions table holds. Read inside
			// the transaction, so a caller that sees the line below knows the session it names is the one holding it.
			int sessionID = (int)process.Evaluate("SessionID()", null).AsNative;

			// Written only once the transaction is open, so that a caller which waits for this line never has to sleep
			// to know the child is in the state its case needs.
			Console.Out.WriteLine("{0} {1} {2}", HoldingPrefix, tableName, sessionID);
			Console.Out.Flush();

			Thread.Sleep(Timeout.Infinite);
			return 0;
		}

		private static void RequireOption(string option, string value)
		{
			if (String.IsNullOrEmpty(value))
				throw new ArgumentException(String.Format("{0} is required. Usage: {1}", option, ClientUsage));
		}
	}
}
