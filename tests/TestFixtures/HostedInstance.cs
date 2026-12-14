/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

using Alphora.Dataphor.DAE.Client;
using Alphora.Dataphor.DAE.Server;
using Alphora.Dataphor.DAE.Service;

namespace Alphora.Dataphor.TestFixtures
{
	/// <summary>
	/// A temporary instance directory, free loopback ports, and a <see cref="DataphorServiceHost"/> started over a
	/// configuration of its own: what a test needs to reach a hosted server without touching this machine's state.
	/// </summary>
	/// <remarks>
	/// In a project of its own rather than in a test project, so that both test projects that need a server can reach it:
	/// it began inside CoreWcfProtocolTest, moved out of it when a second fixture of tests/DAE.Server.Tests wanted it,
	/// and moved here when tests/UI.Tests did (test-ui-smoke, which also deleted the copy of this class that
	/// test-ui-attached-data-view had had to make). The static members are the same pieces one step apart, for a case
	/// that has to drive the start itself - one that expects it to fail, for instance.
	/// </remarks>
	public sealed class HostedInstance : IDisposable
	{
		/// <param name="listenerPortNumber">0 to reserve a free port; otherwise the port the listener must use, so that a test can hold it first.</param>
		public HostedInstance(string instanceName, bool shouldListen, int listenerPortNumber)
			: this(instanceName, shouldListen, listenerPortNumber, NativeSessionManager.IdleTimeInSeconds)
		{
		}

		/// <param name="listenerPortNumber">0 to reserve a free port; otherwise the port the listener must use, so that a test can hold it first.</param>
		/// <param name="nativeSessionIdleTimeInSeconds">The threshold the hosted server reclaims uncalled native CLI sessions at; the product's five minutes unless a case cannot wait that long.</param>
		public HostedInstance(string instanceName, bool shouldListen, int listenerPortNumber, int nativeSessionIdleTimeInSeconds)
			: this(instanceName, shouldListen, listenerPortNumber, nativeSessionIdleTimeInSeconds, new string[0])
		{
		}

		/// <param name="listenerPortNumber">0 to reserve a free port; otherwise the port the listener must use, so that a test can hold it first.</param>
		/// <param name="nativeSessionIdleTimeInSeconds">The threshold the hosted server reclaims uncalled native CLI sessions at; the product's five minutes unless a case cannot wait that long.</param>
		/// <param name="libraryNames">
		/// The runtime layout's libraries to copy into this instance's own library folder, which is the only place it
		/// reads them from. None for a case that needs no library - System is built in and the server creates General -
		/// which is what every case had until a client had to find an application on this server.
		/// </param>
		public HostedInstance(string instanceName, bool shouldListen, int listenerPortNumber, int nativeSessionIdleTimeInSeconds, string[] libraryNames)
		{
			_instanceName = instanceName;
			_directory = TestFixtureEnvironment.NewDirectory(instanceName);
			try
			{
				if (listenerPortNumber == 0)
				{
					int[] ports = ReserveLoopbackPorts(2);
					_portNumber = ports[0];
					_listenerPortNumber = ports[1];
				}
				else
				{
					_portNumber = ReserveLoopbackPorts(1)[0];
					_listenerPortNumber = listenerPortNumber;
				}

				// Copied, never read in place: a running server writes into its library directory, so it must never be
				// pointed at the runtime layout or the repository. With no library named this only creates the folder,
				// which the server requires either way - System is built in and the server creates General.
				TestFixtureEnvironment.CopyLibraries(Path.Combine(_directory, TestInstanceLayout.LibrariesFolderName), libraryNames);

				_host = NewHost(nativeSessionIdleTimeInSeconds);
				_host.Start(Configuration(instanceName, _directory, _portNumber, shouldListen, _listenerPortNumber));
			}
			catch
			{
				Dispose();
				throw;
			}
		}

		private readonly string _directory;
		/// <summary>The instance's own temporary root: its library copy, its instance folder and so its catalog store are all under it.</summary>
		public string RootDirectory => _directory;

		private readonly string _instanceName;
		public string InstanceName => _instanceName;

		private readonly int _portNumber;
		/// <summary>The instance's port; never 8061, and never a port a real instance could own.</summary>
		public int PortNumber => _portNumber;

		private readonly int _listenerPortNumber;
		/// <summary>The port this instance's listener was configured for; never the default 8060.</summary>
		public int ListenerPortNumber => _listenerPortNumber;

		private DataphorServiceHost _host;
		public DataphorServiceHost Host => _host;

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
				TestFixtureEnvironment.TryDeleteDirectory(_directory);
			}
		}

		/// <summary>
		/// The host name the hosted instances listen on and the clients connect to.
		/// </summary>
		/// <remarks>
		/// Loopback by literal, so a test never opens a port another machine can reach. The product default is
		/// Environment.MachineName, which is what makes CoreWCF bind both address families; that is established by
		/// measurement and recorded under "CoreWCF hosting" in docs/modernization-plan.md, not re-measured here.
		/// </remarks>
		public const string LoopbackAddress = "127.0.0.1";

		/// <summary>A configuration for a server of this suite's own, with its catalog, libraries and instance directory under <paramref name="directory"/>.</summary>
		public static ServerConfiguration Configuration(string instanceName, string directory, int portNumber, bool shouldListen, int listenerPortNumber)
		{
			return
				new ServerConfiguration
				{
					Name = instanceName,
					PortNumber = portNumber,
					ShouldListen = shouldListen,
					OverrideListenerPortNumber = listenerPortNumber,
					LibraryDirectories = Path.Combine(directory, TestInstanceLayout.LibrariesFolderName),
					InstanceDirectory = Path.Combine(directory, TestInstanceLayout.InstanceFolderName),
					CatalogStoreClassName = TestInstanceLayout.CatalogStoreClassName,
					CatalogStoreConnectionString = TestInstanceLayout.CatalogStoreConnectionString
				};
		}

		/// <summary>
		/// The alias a client is given to reach a server this suite started: an object carrying the instance's host name,
		/// instance name and port, under the label <paramref name="aliasName"/>.
		/// </summary>
		/// <remarks>
		/// <para>
		/// An object, never a name. <see cref="AliasManager"/> resolves a name against
		/// %ProgramData%\Alphora\Dataphor\&lt;major&gt;\Aliases.config and the user's own copy of that file, and merely
		/// resolving those paths creates both folders - PathUtility.CommonAppDataPath and UserAppDataPath create what they
		/// return. That is the machine state that made the deleted client test project unrunnable (known defect K18); the
		/// provider case deleted with it named "LocalInstance", an instance that exists only on a machine carrying a 3.1
		/// installation. Nothing here may reintroduce it. src/windows/WindowsClient/Start.cs hands DataSession.Alias an
		/// alias object in the same way.
		/// </para>
		/// <para>
		/// A fresh object per call rather than one shared, so that nothing one client does to its alias can reach another.
		/// That was not hypothetical: DAEConnection.Open used to stamp its environment name onto the alias it was handed,
		/// where it outlived the connection. That is fixed, and this stays, an alias being a client's own configuration.
		/// </para>
		/// <para>
		/// The one place in this suite that does start a client from a named alias - the shipped Windows client, which takes
		/// an alias name on its command line - writes a private alias file instead and points the client at it through
		/// <see cref="AliasManager"/>'s alias-directory override; see WindowsClientProcess.WriteAliasList in tests/UI.Tests.
		/// </para>
		/// <para>
		/// Static beside the instance overload, as <see cref="Configuration"/> and <see cref="NewHost()"/> are, so that an
		/// instance class other than this one can hand it its own three values.
		/// </para>
		/// </remarks>
		public static ConnectionAlias NewAlias(string aliasName, string instanceName, string hostName, int portNumber)
		{
			ConnectionAlias alias = new ConnectionAlias();
			alias.Name = aliasName;
			alias.InstanceName = instanceName;
			alias.HostName = hostName;
			// Given, so that the client builds the service URI from it rather than asking a listener where the instance is:
			// the caller already knows it, and an instance here may well serve no listener.
			alias.OverridePortNumber = portNumber;
			return alias;
		}

		/// <summary>This instance's alias, under the label <paramref name="aliasName"/>; see <see cref="NewAlias(string, string, string, int)"/>.</summary>
		public ConnectionAlias NewAlias(string aliasName)
		{
			return NewAlias(aliasName, _instanceName, LoopbackAddress, _portNumber);
		}

		/// <summary>A host listening on loopback, with logging off.</summary>
		/// <remarks>
		/// Logging is off as everywhere in this suite: a logging server in an elevated process also creates and writes the
		/// Windows event-log source.
		/// </remarks>
		public static DataphorServiceHost NewHost()
		{
			DataphorServiceHost host = new DataphorServiceHost();
			host.HostName = LoopbackAddress;
			host.LoggingEnabled = TestFixtureEnvironment.LoggingEnabled;
			return host;
		}

		/// <summary>A host as <see cref="NewHost()"/> builds it, reclaiming native CLI sessions uncalled for <paramref name="nativeSessionIdleTimeInSeconds"/>.</summary>
		/// <remarks>
		/// Set here rather than by the caller because the property, like the other two above, refuses to change once the
		/// host is active, and <see cref="HostedInstance"/>'s constructor starts it.
		/// </remarks>
		public static DataphorServiceHost NewHost(int nativeSessionIdleTimeInSeconds)
		{
			DataphorServiceHost host = NewHost();
			host.NativeSessionIdleTimeInSeconds = nativeSessionIdleTimeInSeconds;
			return host;
		}

		/// <summary>Reserves the given number of distinct free loopback ports by binding them all and then releasing them.</summary>
		/// <remarks>
		/// A configured port of 0 cannot be used instead: the endpoint address is what CoreWCF builds its address table
		/// from, and that happens before Kestrel binds the socket, so the real port is not known in time. The port is
		/// also part of the address the client is given.
		/// </remarks>
		// NOTE: another process could take one of these ports between the release here and CoreWCF's bind. Nothing on a
		// test machine hands out ephemeral ports in that window, and the alternative - a fixed port - would collide with a
		// real instance on the build machine.
		public static int[] ReserveLoopbackPorts(int count)
		{
			TcpListener[] probes = new TcpListener[count];
			int[] result = new int[count];
			try
			{
				for (int index = 0; index < count; index++)
				{
					probes[index] = new TcpListener(IPAddress.Parse(LoopbackAddress), 0);
					probes[index].Start();
					result[index] = ((IPEndPoint)probes[index].LocalEndpoint).Port;
				}
			}
			finally
			{
				foreach (TcpListener probe in probes)
					if (probe != null)
						probe.Stop();
			}
			return result;
		}

		/// <summary>Every port this machine has a listening TCP socket on, one entry per socket.</summary>
		public static List<int> ListeningPorts()
		{
			List<int> result = new List<int>();
			foreach (IPEndPoint endPoint in IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners())
				result.Add(endPoint.Port);
			return result;
		}

		public static bool IsListeningOn(int portNumber)
		{
			return ListeningPorts().Contains(portNumber);
		}
	}
}
