/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

using Microsoft.Extensions.Hosting;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Runtime;
using Alphora.Dataphor.DAE.Service;
using Alphora.Dataphor.DAE.Store.MSSQL;
using Alphora.Dataphor.DAE.Store.PGSQL;
using Alphora.Dataphor.DAE.Store.SQLite;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// The host program (<see cref="DataphorHost"/>), which both host executables are one line over: that the .NET
	/// Generic Host it builds brings a server up when it is started and takes it down when it is stopped, and that a
	/// failure to start is not swallowed. Then the two halves of the same check over every program the runtime layout
	/// ships: that each program able to start a server in its own process names every assembly the server loads by
	/// simple name, and that the layout holds every file those dependency files name. Which programs those are is
	/// derived from the dependency files themselves rather than listed, so a program added to the layout is checked
	/// without anyone remembering to add it.
	/// </summary>
	/// <remarks>
	/// The server here is handed in already started from a configuration of this suite's own, which is what
	/// <see cref="DataphorHost.BuildHost"/>'s factory parameter is for: the program's own factory calls
	/// <see cref="DataphorServiceHost.Start()"/>, which reads this machine's instance list and adds a default instance
	/// to it when the name is not there. No case here reads or writes that list, opens a port another machine can
	/// reach, or needs administrative rights. What the server then does on the wire is CoreWcfProtocolTest's subject,
	/// not this fixture's; here it only has to answer.
	/// </remarks>
	// The program is annotated Windows-only (it registers a Windows service and reads the Windows event log), so the
	// fixture is too, as ServiceUtilityTest already is.
	[System.Runtime.Versioning.SupportedOSPlatform("windows")]
	[TestFixture]
	// Not [Parallelizable]: two servers in one process share the engine's static state (see the note on TestServerInstance).
	public class HostProgramTest
	{
		private const string InstanceName = "HostProgram";

		/// <summary>Loopback by literal, so that no case opens a port another machine can reach.</summary>
		private const string LoopbackAddress = "127.0.0.1";

		[Test]
		public void TheBuiltHostStartsAndStopsTheServer()
		{
			string directory = TestEnvironment.NewDirectory(InstanceName);
			try
			{
				// No libraries: System is built in, and the server creates General. This is also what makes the library
				// directory, which the server requires.
				TestEnvironment.CopyLibraries(Path.Combine(directory, TestServerInstance.LibrariesFolderName), new string[0]);
				ServerConfiguration configuration = Configuration(directory, ReserveLoopbackPort());

				DataphorServiceHost serviceHost = null;
				using
				(
					IHost host =
						DataphorHost.BuildHost
						(
							InstanceName,
							() =>
							{
								DataphorServiceHost result = NewServiceHost();
								result.Start(configuration);
								serviceHost = result;
								return result;
							}
						)
				)
				{
					Assert.That(serviceHost, Is.Null, "building the host started the server; nothing should run until the host is started");

					host.StartAsync().GetAwaiter().GetResult();
					try
					{
						Assert.That(serviceHost, Is.Not.Null, "the host started without starting the server");
						Assert.That(serviceHost.IsActive, Is.True, "the host started but the server is not active");
						Assert.That(Evaluate(serviceHost, "1 + 1"), Is.EqualTo(2), "the started server does not answer");
					}
					finally
					{
						host.StopAsync().GetAwaiter().GetResult();
					}

					Assert.That(serviceHost.IsActive, Is.False, "the host stopped but the server is still active");
				}
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void AServerThatFailsToStartFailsTheHost()
		{
			// The failure must reach the caller of host.Run, which is how a console session exits 1 and the service
			// control manager learns that the service did not start. Swallowing it would leave a process that runs and
			// serves nothing.
			InvalidOperationException failure = new InvalidOperationException("the server did not start");

			using (IHost host = DataphorHost.BuildHost(InstanceName, () => { throw failure; }))
			{
				Assert.That(Assert.Catch(() => host.StartAsync().GetAwaiter().GetResult()), Is.SameAs(failure));

				// And there is nothing left to stop: the hosted service holds a server only once it is running.
				Assert.DoesNotThrow(() => host.StopAsync().GetAwaiter().GetResult());
			}
		}

		// Every catalog store the runtime layout ships, as types rather than names so that the compiler keeps the list
		// honest. A store added under src\engine\Store.* belongs here, in both host projects and in the Bin list of
		// tools\layout\Layout.csproj.
		private static readonly Type[] _shippedCatalogStoreTypes = new Type[] { typeof(SQLiteStore), typeof(MSSQLStore), typeof(PostgreSQLStore) };

		// Every program the runtime layout's bin\ holds, by dependency file. A program added to the Bin list of
		// tools\layout\Layout.csproj belongs here: the second case below is what keeps its dependency file and the layout
		// in step, and that failure mode is not visible at compile time. Every third-party assembly those files name now
		// comes from a NuGet package and reaches bin\ the way Npgsql and the SQLite interop do. That was not always so:
		// the Windows client and Dataphoria carried *loose assembly references* - a <Reference> with a HintPath into
		// external\, which only a branch of its own in GetDataphorLayoutItems put in bin\ - and the last of them, the
		// code editor, became a package in 37.5-ui-editor-and-docking (the docking library in ui-docking-replace, the
		// three Ascend assemblies deleted outright in 37-ui-toolbox-replace-ascend). The case compares by file name over
		// whatever the dependency file names, so it covered every route without knowing which is which, and needed no
		// change through any of those moves.
		private static readonly string[] _layoutProgramDependencyFileNames = new string[] { "DAEServer.deps.json", "DAEService.deps.json", "D4Runner.deps.json", "dataphor.deps.json", "WindowsClient.deps.json", "DAEConfigUtil.deps.json", "Dataphoria.deps.json" };

		// The server assembly, whose name a program's dependency file carries exactly when that program can reach the
		// code that starts a server. The case below derives the programs that need every catalog store from this rather
		// than from a second hand-written list: being in the layout list above and absent from that list is exactly how
		// D4Runner came to ship with a dependency file naming no catalog store at all, so that /AliasName against an
		// embedded in-process alias failed with error 115107 before running anything (measured by hand both ways,
		// 2026-11-30, tool-d4runner-shim). A program added to the layout must land inside this check by default.
		private static readonly string _serverAssemblyFileName = typeof(Server).Assembly.GetName().Name + ".dll";

		// The one layout program whose dependency file names the server assembly although the program never starts a
		// server: the tray configuration utility compiles against ServerConfiguration and InstanceManager, which live in
		// that assembly, so that it can edit the machine's instance list, and it registers and controls the Windows
		// service that runs the server rather than running one itself. So it references no catalog store and its
		// dependency file names none. An entry here is asserted against the layout list above and against its own
		// dependency file, so it can neither go stale nor be written for a program that is not shipped.
		private static readonly string[] _programsThatNameTheServerAndStartNone = new string[] { "DAEConfigUtil.deps.json" };

		[Test]
		public void TheHostsDependencyFilesNameTheAssembliesTheServerLoadsByName()
		{
			// On .NET 10 an assembly that sits next to the executable but is not named in the executable's .deps.json
			// cannot be loaded by simple name, however it got into the folder: there is no app-local probing to fall
			// back on, and the engine's assembly-resolve hook only matches assemblies that are already loaded. What the
			// server loads this way is its catalog store, which CatalogStore.CreateStore resolves with Type.GetType from
			// the instance's catalogstoreclassname setting or, where that is empty, from Server.DefaultCatalogStoreClassName.
			// A missing entry is invisible at compile time and shows up only when a server starts on that store, as error
			// 115107 - so every store the layout ships is checked, not only the default: shipping one a deployment cannot
			// name is the same bug with a quieter symptom.
			string[] defaultStoreClassName = Server.DefaultCatalogStoreClassName.Split(',');
			Assert.That(defaultStoreClassName.Length, Is.EqualTo(2), "DefaultCatalogStoreClassName is no longer <type>,<assembly>; this case needs rewriting");
			Assert.That
			(
				Array.ConvertAll(_shippedCatalogStoreTypes, type => type.Assembly.GetName().Name),
				Does.Contain(defaultStoreClassName[1].Trim()),
				"the default catalog store's assembly is not among the shipped stores this case checks"
			);

			foreach (string dependencyFileName in _programsThatNameTheServerAndStartNone)
				Assert.That(_layoutProgramDependencyFileNames, Does.Contain(dependencyFileName), String.Format("{0} is recorded as a program that starts no server, and the runtime layout does not ship it; remove the entry", dependencyFileName));

			string binDirectory = TestEnvironment.BinDirectory;
			int programsChecked = 0;
			foreach (string dependencyFileName in _layoutProgramDependencyFileNames)
			{
				string dependencyFilePath = Path.Combine(binDirectory, dependencyFileName);
				Assert.That(File.Exists(dependencyFilePath), Is.True, String.Format("the runtime layout has no {0}; that program is not in it", dependencyFileName));
				HashSet<string> named = new HashSet<string>(NamedFiles(dependencyFilePath), StringComparer.OrdinalIgnoreCase);
				bool namesTheServer = named.Contains(_serverAssemblyFileName);

				if (Array.IndexOf(_programsThatNameTheServerAndStartNone, dependencyFileName) >= 0)
				{
					Assert.That(namesTheServer, Is.True, String.Format("{0} is recorded as naming the server assembly without starting a server, and it does not name {1} at all; remove the entry", dependencyFileName, _serverAssemblyFileName));
					continue;
				}

				if (!namesTheServer)
					continue;

				programsChecked++;
				foreach (Type storeType in _shippedCatalogStoreTypes)
				{
					string storeAssemblyFileName = storeType.Assembly.GetName().Name + ".dll";
					Assert.That
					(
						named.Contains(storeAssemblyFileName),
						Is.True,
						String.Format("{0} names {1} and so can start a server, but does not name {2}, so a server whose catalogstoreclassname names {3} cannot load it; give the executable's project a reference to the store project, or record the program in _programsThatNameTheServerAndStartNone with the reason it starts none", dependencyFileName, _serverAssemblyFileName, storeAssemblyFileName, storeType.FullName)
					);
				}
			}

			Assert.That(programsChecked, Is.GreaterThan(0), String.Format("no program in the layout names {0}; this case is checking nothing", _serverAssemblyFileName));
		}

		/// <summary>The sections of a dependency file's target that name a file the host expects beside its executable.</summary>
		private static readonly string[] _dependencyFileSections = new string[] { "runtime", "runtimeTargets", "native", "resources" };

		[Test]
		public void TheRuntimeLayoutProvidesEveryAssemblyTheHostsDependencyFilesName()
		{
			// The other half of the case above, and the half that caught the PostgreSQL store out (store-pgsql-port): a host
			// loads an assembly its dependency file names from its own folder, so a file that is named and not there fails at
			// run time with FileNotFoundException the moment something needs it - for a catalog store, when an instance
			// configured on it starts, which no build check sees. The two halves fail for different reasons and are fixed in
			// different files: a name missing from the dependency file means a host project needs a reference, while a file
			// missing from bin\ means tools\layout\Layout.csproj does not copy it. Every Bin project's own assembly and
			// package closure is copied for it, but not a referenced *project's* assembly, which is how the PostgreSQL store's
			// connection library came to be named and absent.
			string binDirectory = TestEnvironment.BinDirectory;
			HashSet<string> present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (string file in Directory.GetFiles(binDirectory, "*", SearchOption.AllDirectories))
				present.Add(Path.GetFileName(file));

			foreach (string dependencyFileName in _layoutProgramDependencyFileNames)
			{
				string dependencyFilePath = Path.Combine(binDirectory, dependencyFileName);
				Assert.That(File.Exists(dependencyFilePath), Is.True, String.Format("the runtime layout has no {0}; that program is not in it", dependencyFileName));

				// Compared by file name alone, not by the path the dependency file gives: those paths are the package's own
				// (lib\net10.0\Npgsql.dll), which the layout flattens into bin\, and the files that keep a subfolder keep the
				// runtimes\<rid>\ one the host resolves them through. A name is unique across a published folder anyway - two
				// files of one name would be the version split the layout already fails the build on.
				foreach (string named in NamedFiles(dependencyFilePath))
					Assert.That
					(
						present,
						Does.Contain(named),
						String.Format("{0} names {1}, which the runtime layout's bin folder does not hold, so a program that loads it fails at run time; add what brings it to the Bin list in tools\\layout\\Layout.csproj, or to GetDataphorLayoutItems in Directory.Build.targets if nothing there returns it", dependencyFileName, named)
					);
			}
		}

		/// <summary>The assembly file names a dependency file's single target names, over every library in it.</summary>
		private static IEnumerable<string> NamedFiles(string dependencyFilePath)
		{
			using (JsonDocument document = JsonDocument.Parse(File.ReadAllText(dependencyFilePath)))
			{
				JsonElement targets = document.RootElement.GetProperty("targets");
				foreach (JsonProperty target in targets.EnumerateObject())
					foreach (JsonProperty library in target.Value.EnumerateObject())
						foreach (string section in _dependencyFileSections)
						{
							JsonElement files;
							if (!library.Value.TryGetProperty(section, out files))
								continue;
							foreach (JsonProperty file in files.EnumerateObject())
							{
								string name = Path.GetFileName(file.Name.Replace('/', Path.DirectorySeparatorChar));
								if (name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
									yield return name;
							}
						}
			}
		}

		/// <summary>A configuration whose catalog, libraries and instance directory are all under <paramref name="directory"/>.</summary>
		private static ServerConfiguration Configuration(string directory, int portNumber)
		{
			return
				new ServerConfiguration
				{
					Name = InstanceName,
					PortNumber = portNumber,
					// Nothing here needs discovery, and the listener port is shared with every instance on the machine.
					ShouldListen = false,
					LibraryDirectories = Path.Combine(directory, TestServerInstance.LibrariesFolderName),
					InstanceDirectory = Path.Combine(directory, TestServerInstance.InstanceFolderName),
					CatalogStoreClassName = TestServerInstance.CatalogStoreClassName,
					CatalogStoreConnectionString = TestServerInstance.CatalogStoreConnectionString
				};
		}

		/// <summary>A host listening on loopback, with logging off as everywhere in this suite.</summary>
		/// <remarks>A logging server in an elevated process also creates and writes the Windows event-log source.</remarks>
		private static DataphorServiceHost NewServiceHost()
		{
			DataphorServiceHost serviceHost = new DataphorServiceHost();
			serviceHost.HostName = LoopbackAddress;
			serviceHost.LoggingEnabled = TestEnvironment.LoggingEnabled;
			return serviceHost;
		}

		/// <summary>Reserves a free loopback port by binding it and releasing it.</summary>
		/// <remarks>
		/// A configured port of 0 cannot be used instead: CoreWCF builds its address table from the endpoint address
		/// before Kestrel binds the socket, so the real port is not known in time (see CoreWcfProtocolTest).
		/// </remarks>
		// NOTE: another process could take the port between the release here and CoreWCF's bind. Nothing on a test
		// machine hands out ephemeral ports in that window, and a fixed port would collide with a real instance.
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

		/// <summary>Evaluates a D4 expression on the hosted server in process, which is all this fixture asks of it.</summary>
		private static object Evaluate(DataphorServiceHost serviceHost, string expression)
		{
			IServer server = serviceHost.Server;
			IServerSession session = server.Connect(new SessionInfo("Admin", ""));
			try
			{
				IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
				try
				{
					return ((ServerProcess)process).Evaluate(expression, null).AsNative;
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
