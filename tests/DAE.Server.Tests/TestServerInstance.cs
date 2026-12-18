/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

using NUnit.Framework;

using Alphora.Dataphor.TestFixtures;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// An in-process server on a fresh temporary directory: Libraries\ holds copies of the runtime layout's library folders it
	/// was given (or of a template instance's), Instance\ its catalog. It opens no port, and with logging off (the default) it
	/// writes neither a log file nor the Windows event log.
	/// </summary>
	// NOTE: two servers in one process share the engine's static state. port-catalog-emitter-race fixed the shared catalog
	// emitter (K1) and the lazily built keyword tables; the object-id counter was a third, found by protocol-corewcf-proof
	// and fixed by bug-object-id-counter-is-process-wide, which gave each engine a generator of its own. Re-check before
	// fixtures run in parallel.
	public sealed class TestServerInstance : IDisposable
	{
		// TestInstanceLayout's (tests/TestFixtures) since test-ui-smoke, which needed the same four for the fixtures it
		// shares with tests/UI.Tests; forwarded here so that a fixture naming them through this class still compiles.
		public const string LibrariesFolderName = TestInstanceLayout.LibrariesFolderName;
		public const string InstanceFolderName = TestInstanceLayout.InstanceFolderName;
		public const string CatalogStoreClassName = TestInstanceLayout.CatalogStoreClassName;
		public const string CatalogStoreConnectionString = TestInstanceLayout.CatalogStoreConnectionString;

		/// <summary>The catalog store connection string with a two-minute lock wait, for the fixtures that change the schema from several sessions at once.</summary>
		// NOTE: this is the starvation tail's headroom, not time the normal case spends: SQLite's busy wait is sleep-and-retry rather
		// than a queue, so under sustained concurrent DDL a session can be passed over repeatedly and see 130103 with no transaction
		// held long (the NOTE: at SQLiteStore.DefaultBusyTimeout and the 130103 bullet of docs/architecture/catalog-and-store.md). CI
		// machines run these fixtures several times slower than a development machine and crossed the store's 30 s default there. What
		// the longer wait costs: a store-lock deadlock introduced later hangs such a test two minutes per statement instead of failing
		// in thirty seconds, so the Debug lock-order assertion in ServerCatalogDeviceSession.BeginStoreTransactions is what has to
		// catch that shape early.
		public const string ConcurrentCatalogStoreConnectionString = CatalogStoreConnectionString + ";BusyTimeout=120000";

		/// <summary>Copies the named libraries from the runtime layout. None is valid: System is built in, and the server creates General.</summary>
		public TestServerInstance(string name, params string[] libraryNames)
			: this(name, librariesDirectory => TestEnvironment.CopyLibraries(librariesDirectory, libraryNames))
		{
		}

		/// <summary>
		/// Copies the given library folders, wherever they are, each under its own folder name. For a corpus whose
		/// libraries are not all in the runtime layout; the constructor above is the one an ordinary fixture uses.
		/// </summary>
		// NOTE: an argument of static type string[] binds to the constructor above, not to this one - the compiler prefers
		// the exact array match over the conversion to IEnumerable<string> - so a caller holding an array of *folders*
		// must pass it as something else (a List<string>, as SamplesCorpusTest does) or the folders would be read as
		// layout library names. Either way a folder that does not exist fails loudly rather than producing a server
		// missing a library.
		public TestServerInstance(string name, IEnumerable<string> libraryDirectories)
			: this(name, librariesDirectory => TestEnvironment.CopyLibraryFolders(librariesDirectory, libraryDirectories))
		{
		}

		/// <summary>
		/// The shared body of the two constructors above: a new directory, the libraries copied into its Libraries folder
		/// by <paramref name="copyLibraries"/>, and a server configured over it, with the directory removed again if any
		/// of that fails.
		/// </summary>
		private TestServerInstance(string name, Action<string> copyLibraries)
		{
			_directory = TestEnvironment.NewDirectory(name);
			try
			{
				copyLibraries(Path.Combine(_directory, LibrariesFolderName));
				_server = CreateServer(name);
			}
			catch
			{
				DeleteDirectory();
				throw;
			}
		}

		/// <summary>
		/// Copies the whole directory of a stopped instance (library folders, catalog and library data), so that the server
		/// starts with whatever the template registered. A registered library's assembly is still loaded only once per process,
		/// from the first copy that loaded it.
		/// </summary>
		public TestServerInstance(string name, TestServerInstance template)
		{
			if (template._server.State != ServerState.Stopped)
				throw new InvalidOperationException(String.Format("The template instance in {0} must be stopped before it is copied.", template._directory));

			_directory = TestEnvironment.NewDirectory(name);
			try
			{
				TestEnvironment.CopyDirectory(template._directory, _directory);
				_server = CreateServer(name);
			}
			catch
			{
				DeleteDirectory();
				throw;
			}
		}

		private Server CreateServer(string name)
		{
			// No PortNumber: ApplyTo does not pass it, and an in-process server listens on nothing.
			ServerConfiguration configuration =
				new ServerConfiguration
				{
					Name = name,
					LibraryDirectories = Path.Combine(_directory, LibrariesFolderName),
					InstanceDirectory = Path.Combine(_directory, InstanceFolderName),
					CatalogStoreClassName = CatalogStoreClassName,
					CatalogStoreConnectionString = CatalogStoreConnectionString
				};
			Server server = new Server();
			configuration.ApplyTo(server);
			server.LoggingEnabled = TestEnvironment.LoggingEnabled;
			return server;
		}

		private readonly string _directory;
		/// <summary>The absolute path of this instance's directory.</summary>
		public string Directory => _directory;

		private readonly Server _server;
		public Server Server => _server;

		public IServerSession Connect()
		{
			return _server.Connect(new SessionInfo("Admin", ""));
		}

		/// <summary>Opens this instance's catalog file directly, read-only, to check what the store holds.</summary>
		/// <remarks>Without pooling, so that nothing holds the file open when the instance directory is deleted.</remarks>
		public SQLiteConnection OpenCatalogStoreFile()
		{
			SQLiteConnectionStringBuilder connectionString =
				new SQLiteConnectionStringBuilder
				{
					DataSource = new SQLiteConnectionStringBuilder(_server.GetCatalogStoreConnectionString()).DataSource,
					ReadOnly = true,
					Pooling = false
				};
			SQLiteConnection connection = new SQLiteConnection(connectionString.ConnectionString);
			try
			{
				connection.Open();
				return connection;
			}
			catch
			{
				connection.Dispose();
				throw;
			}
		}

		/// <summary>
		/// Runs D4 on a session and process of its own. A locator gives the script the document position a client would have
		/// given it, which is the position the operators it creates record as their own; without one the script has no position,
		/// as an ad-hoc one sent by a client does not.
		/// </summary>
		public void ExecuteScript(string script, Debug.DebugLocator locator = null)
		{
			IServerSession session = Connect();
			try
			{
				IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
				try
				{
					IServerScript localScript = process.PrepareScript(script, locator);
					try
					{
						localScript.Execute(null);
					}
					finally
					{
						process.UnprepareScript(localScript);
					}
				}
				finally
				{
					session.StopProcess(process);
				}
			}
			finally
			{
				_server.Disconnect(session);
			}
		}

		/// <summary>
		/// Evaluates a D4 expression on a session and process of its own and returns its native value. A nil answer has no
		/// native value, so by default this raises <em>A nil was encountered where a value was expected</em> - which is what
		/// a case wants where nil can only be a failure. Pass <paramref name="allowNil"/> to be given null instead, for a
		/// case whose expression may legitimately answer nil: nil propagating through an operator pushed into a device, say.
		/// </summary>
		public object Evaluate(string expression, bool allowNil = false)
		{
			IServerSession session = Connect();
			try
			{
				IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
				try
				{
					var value = ((ServerProcess)process).Evaluate(expression, null);
					return allowNil && value.IsNil ? null : value.AsNative;
				}
				finally
				{
					session.StopProcess(process);
				}
			}
			finally
			{
				_server.Disconnect(session);
			}
		}

		private bool _disposed;

		/// <summary>
		/// Stops the server if it is running and deletes the directory (unless KeepFiles). A failure to stop is written to the
		/// test output and rethrown unless another exception is already propagating, so that it never hides the test's own failure.
		/// </summary>
		public void Dispose()
		{
			if (_disposed)
				return;
			_disposed = true;

			Exception stopError = null;
			if (_server != null && _server.State != ServerState.Stopped)
			{
				try
				{
					_server.Stop();
				}
				catch (Exception exception)
				{
					stopError = exception;
					TestContext.Progress.WriteLine("Stopping the test server in {0} failed: {1}", _directory, exception);
				}
			}

			DeleteDirectory();

			// Non-zero while an exception is unwinding through the caller, as when Dispose runs in the finally of a using block
			// whose body threw.
			if (stopError != null && Marshal.GetExceptionPointers() == IntPtr.Zero)
				ExceptionDispatchInfo.Capture(stopError).Throw();
		}

		/// <summary>
		/// Gives up on a server that a thread still runs a script on: stops it on a background task, waits at most
		/// <paramref name="wait"/> for that, and leaves the directory for the next run's sweep. Dispose then does nothing.
		/// </summary>
		public void Abandon(TimeSpan wait)
		{
			if (_disposed)
				return;
			_disposed = true;

			Task stop = Task.Run(() => _server.Stop());
			try
			{
				if (!stop.Wait(wait))
					TestContext.Progress.WriteLine("Abandoned the test server in {0}; it did not stop within {1} s.", _directory, wait.TotalSeconds);
			}
			catch (AggregateException exception)
			{
				TestContext.Progress.WriteLine("Abandoned the test server in {0}; stopping it failed: {1}", _directory, exception.InnerException.Message);
			}
		}

		private void DeleteDirectory()
		{
			TestEnvironment.TryDeleteDirectory(_directory);
		}
	}
}
