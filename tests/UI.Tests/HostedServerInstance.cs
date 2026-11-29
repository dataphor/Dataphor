/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.IO;
using System.Net;
using System.Net.Sockets;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Server;
using Alphora.Dataphor.DAE.Service;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// A temporary instance directory, a free loopback port, and a <see cref="DataphorServiceHost"/> started over a
	/// configuration of its own: what a user-interface test needs to reach a real server without touching this machine's
	/// state.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Reached through a connection-alias <em>object</em> carrying this instance's host name, instance name and port -
	/// never an alias looked up by name. A name resolves through
	/// %ProgramData%\Alphora\Dataphor\&lt;major&gt;\Aliases.config and the user's own copy of it, and merely resolving
	/// those two paths creates both folders; that machine state is what made the deleted client test project unrunnable
	/// (known defect K18). <c>AttachedDataViewTest.NewAlias</c> is the client half of this class.
	/// </para>
	/// <para>
	/// The server runs in this process rather than a child one, because nothing here is about the transport: the subject
	/// is a control bound to a live view, and an in-process host is the smallest thing that serves one over a real
	/// connection.
	/// </para>
	/// </remarks>
	// NOTE: this is HostedInstance's shape (tests/DAE.Server.Tests/HostedInstance.cs) in a project that cannot reach it.
	// That class is internal to tests/DAE.Server.Tests and leans on three TestEnvironment members in an 820-line file
	// entangled with the engine suite's device attributes, repository paths and environment variables; referencing one
	// test project from another to borrow an internal class is worse than these sixty lines. test-ui-smoke owns the
	// convergence - it extracts OutOfProcessInstance and the parts of HostedInstance it reuses into a net10.0 library
	// under tests/ that both test projects reference - and deletes this copy when it lands.
	internal sealed class HostedServerInstance : IDisposable
	{
		/// <summary>The loopback literal the instance listens on and the client connects to, so no port is reachable from another machine.</summary>
		private const string LoopbackAddress = "127.0.0.1";

		private const string LibrariesFolderName = "Libraries";
		private const string InstanceFolderName = "Instance";

		/// <summary>No connection options: the SQLite store applies write-ahead logging and its busy timeout itself.</summary>
		private const string CatalogStoreConnectionString = @"Data Source=%CatalogPath%\DAECatalog";

		public HostedServerInstance(string instanceName)
		{
			_instanceName = instanceName;
			_directory = NewTemporaryDirectory(instanceName);
			try
			{
				_portNumber = ReserveLoopbackPort();

				// No libraries: System is built in, and the server creates General - so creating the folder is the whole job,
				// and it is also what the server requires of its library directory. Never the runtime layout's own Libraries
				// folder, or the repository's: a running server writes into its library directory.
				Directory.CreateDirectory(Path.Combine(_directory, LibrariesFolderName));

				_host = new DataphorServiceHost();
				_host.HostName = LoopbackAddress;
				// A logging server in an elevated process also creates and writes the Windows event-log source, and
				// continuous-integration runners are elevated.
				_host.LoggingEnabled = false;
				_host.Start(Configuration());
			}
			catch
			{
				Dispose();
				throw;
			}
		}

		private readonly string _directory;

		private readonly string _instanceName;
		public string InstanceName => _instanceName;

		/// <summary>The loopback address the client is given; see <see cref="LoopbackAddress"/>.</summary>
		public string HostName => LoopbackAddress;

		private readonly int _portNumber;
		/// <summary>The instance's port; never 8061, and never a port a real instance could own.</summary>
		public int PortNumber => _portNumber;

		private DataphorServiceHost _host;

		public void Dispose()
		{
			try
			{
				if (_host != null)
				{
					_host.Stop();
					_host = null;
				}
			}
			finally
			{
				TryDeleteDirectory(_directory);
			}
		}

		/// <summary>This instance's configuration: its catalog store, libraries and instance directory all under the temporary root.</summary>
		private ServerConfiguration Configuration()
		{
			return
				new ServerConfiguration
				{
					Name = _instanceName,
					PortNumber = _portNumber,
					// Nothing has to discover this instance - the client is handed its port outright - and a listener would
					// take the machine-wide listener port, which belongs to this machine's real instances.
					ShouldListen = false,
					LibraryDirectories = Path.Combine(_directory, LibrariesFolderName),
					// Created by the server, which puts its catalog store under it: %CatalogPath% above resolves here.
					InstanceDirectory = Path.Combine(_directory, InstanceFolderName),
					CatalogStoreClassName = Server.DefaultCatalogStoreClassName,
					CatalogStoreConnectionString = CatalogStoreConnectionString
				};
		}

		/// <summary>A new, empty folder under %TEMP%\Dataphor.Tests, which is where this suite writes and nothing a test does should reach outside.</summary>
		private static string NewTemporaryDirectory(string name)
		{
			string result =
				Path.Combine
				(
					Path.GetTempPath(),
					"Dataphor.Tests",
					String.Format("{0}-{1}-{2}", name, Environment.ProcessId, Guid.NewGuid().ToString("N").Substring(0, 8))
				);
			Directory.CreateDirectory(result);
			return result;
		}

		/// <summary>Deletes the instance's folder, best effort; a folder it cannot delete is reported and left behind.</summary>
		private static void TryDeleteDirectory(string directory)
		{
			try
			{
				Directory.Delete(directory, true);
			}
			catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
			{
				TestContext.Progress.WriteLine("Could not delete {0}. {1}", directory, exception.Message);
			}
		}

		/// <summary>Reserves one free loopback port by binding it and releasing it again.</summary>
		/// <remarks>
		/// A configured port of 0 cannot be used instead: the endpoint address is what CoreWCF builds its address table
		/// from, and that happens before Kestrel binds the socket, so the real port is not known in time. The port is also
		/// part of the address the client is given.
		/// </remarks>
		// NOTE: another process could take this port between the release here and CoreWCF's bind. Nothing on a test machine
		// hands out ephemeral ports in that window, and the alternative - a fixed port - would collide with a real instance
		// on the build machine. The accepted risk is recorded at HostedInstance.ReserveLoopbackPorts, which this follows.
		private static int ReserveLoopbackPort()
		{
			TcpListener probe = new TcpListener(IPAddress.Parse(LoopbackAddress), 0);
			try
			{
				probe.Start();
				return ((IPEndPoint)probe.LocalEndpoint).Port;
			}
			finally
			{
				probe.Stop();
			}
		}
	}
}
