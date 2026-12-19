/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.CommandLine;
using System.CommandLine.Parsing;
using System.Threading;

using Alphora.Dataphor.DAE;
using Alphora.Dataphor.DAE.Client;
using Alphora.Dataphor.DAE.Server;

// The engine class itself, which --in-process constructs. Spelled through an alias because the simple name Server
// resolves to the type here, while every other file in the product reads Server.Server as namespace-then-type.
using EmbeddedEngine = Alphora.Dataphor.DAE.Server.Server;

namespace Alphora.Dataphor.Cli
{
	/// <summary>
	/// The switches every command that reaches a server takes, the conflicts between them, and the two ways of getting
	/// a session out of them.
	/// </summary>
	/// <remarks>
	/// One instance per command: a System.CommandLine option object belongs to the command it is added to, so each
	/// command builds a set of its own and reads the values back through that object. The later WS10 commands
	/// (catalog export, library test, ...) are meant to do the same, so that every command takes the same switches.
	/// </remarks>
	internal sealed class ConnectionOptions
	{
		/// <summary>What --in-process says about the machine state it touches, which is the one option that needs explaining.</summary>
		private const string InProcessDescription =
			"Do not connect over the network: start an engine inside this process and use it directly. It opens no port"
				+ " and registers nothing on this machine: it reads the machine's instance list to find --instance and"
				+ " never writes it, and DATAPHOR_INSTANCE_DIRECTORY redirects that list as it does for every other"
				+ " Dataphor program. Where --instance names no entry of the list, the engine starts from the default"
				+ " configuration with --library-directory and --instance-directory applied over it.";

		public ConnectionOptions()
		{
			Alias =
				new Option<string>("--alias")
				{
					Description =
						"Connect through this entry of the machine-and-user alias list. Used in preference to --host,"
							+ " --instance and --port, as D4Runner's /AliasName is."
				};
			Host =
				new Option<string>("--host")
				{
					Description = "Host name or address of a server that is already running. The default is " + ConnectionAlias.DefaultHostName + "."
				};
			Instance =
				new Option<string>("--instance")
				{
					Description = "Instance name. The default is " + Engine.DefaultServerName + "."
				};
			Port =
				new Option<int>("--port")
				{
					Description = "Connect on this port and do not ask the listener where the instance is."
				};
			User =
				new Option<string>("--user")
				{
					Description = "User to log in as. The default is " + SessionInfo.DefaultUserName + ", the engine's built-in administrator."
				};
			Password =
				new Option<string>("--password")
				{
					Description = "Password, in plain text."
				};
			EncryptedPassword =
				new Option<string>("--encrypted-password")
				{
					Description =
						"Password in the already-encrypted form that a saved alias and D4Runner's /Password carry. Not"
							+ " to be given with --password."
				};
			InProcess =
				new Option<bool>("--in-process")
				{
					Description = InProcessDescription
				};
			LibraryDirectory =
				new Option<string[]>("--library-directory")
				{
					Description =
						"With --in-process: a library directory of the engine to start. Repeatable. Note that a running"
							+ " server writes into its library directory."
				};
			InstanceDirectory =
				new Option<string>("--instance-directory")
				{
					Description = "With --in-process: where the engine keeps its catalog and its logs."
				};
		}

		public readonly Option<string> Alias;
		public readonly Option<string> Host;
		public readonly Option<string> Instance;
		public readonly Option<int> Port;
		public readonly Option<string> User;
		public readonly Option<string> Password;
		public readonly Option<string> EncryptedPassword;
		public readonly Option<bool> InProcess;
		public readonly Option<string[]> LibraryDirectory;
		public readonly Option<string> InstanceDirectory;

		/// <summary>Adds every option to <paramref name="command"/>, with the validator that checks them against each other.</summary>
		public void AddTo(Command command)
		{
			AddTo(command, null);
		}

		/// <summary>
		/// <see cref="AddTo(Command)"/> for a command that answers part of what it is asked without a server at all, and
		/// so takes the two directory switches with no <c>--in-process</c>.
		/// </summary>
		/// <param name="readsTheDirectoriesItself">
		/// Asked of each parse: true where this command line names directories that the command reads for itself rather
		/// than directories for an engine to be started on. <c>library list --available</c> is the one such command - it
		/// reads the library directories and connects to nothing - and null here means every other command, for which
		/// a directory switch with no <c>--in-process</c> is still refused.
		/// </param>
		public void AddTo(Command command, Func<CommandResult, bool> readsTheDirectoriesItself)
		{
			command.Options.Add(Alias);
			command.Options.Add(Host);
			command.Options.Add(Instance);
			command.Options.Add(Port);
			command.Options.Add(User);
			command.Options.Add(Password);
			command.Options.Add(EncryptedPassword);
			command.Options.Add(InProcess);
			command.Options.Add(LibraryDirectory);
			command.Options.Add(InstanceDirectory);
			// The predicate reaches the validator through this closure rather than through a field of this object, so
			// that two commands built from one instance could not take each other's answer.
			command.Validators.Add(delegate(CommandResult result) { Validate(result, readsTheDirectoriesItself); });
		}

		/// <summary>
		/// Refuses a combination that cannot mean what it says. Each of these would otherwise be ignored in silence,
		/// which is how an operator comes to believe they ran against the server when they ran against an empty local
		/// engine, or sends a password the server cannot read.
		/// </summary>
		/// <remarks>
		/// An error added here is a parse error, so the program exits 2. --alias together with --host or --port is
		/// deliberately not an error: the alias wins, which is what D4Runner does with /AliasName, and the help text
		/// for --alias says so.
		/// </remarks>
		/// <param name="readsTheDirectoriesItself">The predicate <see cref="AddTo(Command,Func{CommandResult,bool})"/> was given, or null.</param>
		private void Validate(CommandResult result, Func<CommandResult, bool> readsTheDirectoriesItself)
		{
			if (result.GetValue(InProcess))
			{
				if (result.GetResult(Alias) != null)
					result.AddError("--in-process starts an engine in this process, so --alias, which names a server to connect to, cannot be given with it.");
				if (result.GetResult(Host) != null)
					result.AddError("--in-process starts an engine in this process, so --host, which names a server to connect to, cannot be given with it.");
				if (result.GetResult(Port) != null)
					result.AddError("--in-process starts an engine in this process, which opens no port, so --port cannot be given with it.");
			}
			else if (!((readsTheDirectoriesItself != null) && readsTheDirectoriesItself(result)))
			{
				if (result.GetResult(LibraryDirectory) != null)
					result.AddError("--library-directory configures the engine that --in-process starts; a server that is already running has library directories of its own. Add --in-process, or drop it.");
				if (result.GetResult(InstanceDirectory) != null)
					result.AddError("--instance-directory configures the engine that --in-process starts; a server that is already running has an instance directory of its own. Add --in-process, or drop it.");
			}

			if ((result.GetResult(Password) != null) && (result.GetResult(EncryptedPassword) != null))
				result.AddError("--password and --encrypted-password are the plain and the encrypted form of the same thing; give one of them.");

			// A port outside the range is refused rather than ignored: only a positive number reaches the alias, so
			// "--port 0" would otherwise ask the listener where the instance is, which is what giving no port at all does.
			if ((result.GetResult(Port) != null) && ((result.GetValue(Port) < 1) || (result.GetValue(Port) > 65535)))
				result.AddError("--port takes a TCP port number from 1 to 65535. Leave it out to ask the machine's listener where the instance is.");
		}

		/// <summary>
		/// Opens a session over whichever of the two connection shapes the command line asked for, runs
		/// <paramref name="work"/> on it and returns what it answers, then closes the session - and stops the engine that
		/// <c>--in-process</c> started - however the work ended.
		/// </summary>
		/// <remarks>
		/// This is the only way a command gets a session, so that no command can close one in a <c>using</c> or a
		/// <c>finally</c>: either would let a teardown that failed replace the error the command failed with, and the
		/// operator would be told why the session could not be closed instead of why the command did not work. The rule
		/// is the one on docs/architecture/how-an-error-is-reported/when-cleanup-fails-too.md: after work that failed, a
		/// teardown failure is attached to the work's error, which <c>Failure.Describe</c> prints beneath it; after work
		/// that succeeded, it is the error.
		/// </remarks>
		public T OnASession<T>(ParseResult parseResult, Func<IServerSession, T> work)
		{
			ConnectedSession connected = Connect(parseResult);
			return ExceptionUtility.RunThenCleanup(() => work(connected.Session), connected.Close);
		}

		/// <summary><see cref="OnASession{T}"/> for work that answers nothing.</summary>
		public void OnASession(ParseResult parseResult, Action<IServerSession> work)
		{
			ConnectedSession connected = Connect(parseResult);
			ExceptionUtility.RunThenCleanup(() => work(connected.Session), connected.Close);
		}

		/// <summary>
		/// <see cref="OnASession{T}"/> on an engine started in this process on <paramref name="configuration"/>, with the
		/// credentials the command line gave.
		/// </summary>
		/// <remarks>
		/// For <c>library test --isolate</c>, which gives each document an engine of its own in a directory of its own: it
		/// takes <see cref="InProcessConfiguration(ParseResult)"/> and replaces the instance directory, so that every other
		/// setting of the engine it starts is the one the command line asked for. This returns only once that engine has
		/// stopped.
		/// </remarks>
		public T OnASessionInProcess<T>(ParseResult parseResult, ServerConfiguration configuration, Func<IServerSession, T> work)
		{
			ConnectedSession connected = ConnectInProcessTo(parseResult, configuration);
			return ExceptionUtility.RunThenCleanup(() => work(connected.Session), connected.Close);
		}

		/// <summary>Opens a session over whichever of the two connection shapes the command line asked for.</summary>
		private ConnectedSession Connect(ParseResult parseResult)
		{
			string instanceName = InstanceNameOf(parseResult);
			return
				parseResult.GetValue(InProcess)
					? ConnectInProcess(parseResult, instanceName)
					: ConnectRemotely(parseResult, instanceName);
		}

		/// <summary>The instance the command line names, or the default instance where it names none.</summary>
		/// <remarks>
		/// Public because a command may need the name before it connects: <c>catalog rebuild --fresh</c> resolves the
		/// instance's catalog store and deletes it before any engine is started, and names the instance when it reports
		/// what it did.
		/// </remarks>
		public string InstanceNameOf(ParseResult parseResult)
		{
			string result = parseResult.GetValue(Instance);
			return String.IsNullOrEmpty(result) ? Engine.DefaultServerName : result;
		}

		/// <summary>Where this command line points, as a command says it in its own output.</summary>
		/// <remarks>
		/// Not <see cref="InstanceNameOf"/>, which answers the <c>--instance</c> switch alone: an alias carries its own
		/// instance and wins over <c>--instance</c>, so a command that reported the switch would name an instance it never
		/// touched. The prompt of <c>d4 repl</c> says it this way for the same reason - the first mistake at a prompt like
		/// that is typing into the wrong server - and a command that reports what it changed has to be right about where it
		/// changed it.
		/// </remarks>
		public string Where(ParseResult parseResult)
		{
			string alias = parseResult.GetValue(Alias);
			if (!String.IsNullOrEmpty(alias))
				return "alias " + alias;

			string instance = InstanceNameOf(parseResult);
			if (parseResult.GetValue(InProcess))
				return instance + "@this process";

			string host = parseResult.GetValue(Host);
			return instance + "@" + (String.IsNullOrEmpty(host) ? ConnectionAlias.DefaultHostName : host);
		}

		private ConnectedSession ConnectRemotely(ParseResult parseResult, string instanceName)
		{
			DataSession dataSession = new DataSession();
			try
			{
				string aliasName = parseResult.GetValue(Alias);
				if (!String.IsNullOrEmpty(aliasName))
				{
					dataSession.AliasName = aliasName;
				}
				else
				{
					ConnectionAlias alias = new ConnectionAlias();
					string hostName = parseResult.GetValue(Host);
					alias.HostName = String.IsNullOrEmpty(hostName) ? ConnectionAlias.DefaultHostName : hostName;
					alias.InstanceName = instanceName;
					int portNumber = parseResult.GetValue(Port);
					if (portNumber > 0)
						alias.OverridePortNumber = portNumber;
					dataSession.Alias = alias;
				}

				// After the alias and not before it: setting either alias property replaces the session info with a clone
				// of the alias's own, so credentials written first would be thrown away.
				ApplyCredentials(parseResult, dataSession.SessionInfo);

				dataSession.Open();
				return new ConnectedSession(dataSession.ServerSession, dataSession.Dispose);
			}
			catch (Exception exception)
			{
				ExceptionUtility.CleanupAfterFailure(exception, dataSession.Dispose);
				throw;
			}
		}

		private ConnectedSession ConnectInProcess(ParseResult parseResult, string instanceName)
		{
			return ConnectInProcessTo(parseResult, InProcessConfiguration(parseResult, instanceName));
		}

		/// <summary>
		/// Starts an engine in this process on <paramref name="configuration"/>, with the credentials the command line
		/// gave, and opens a session on it.
		/// </summary>
		private ConnectedSession ConnectInProcessTo(ParseResult parseResult, ServerConfiguration configuration)
		{
			SessionInfo sessionInfo = new SessionInfo();
			ApplyCredentials(parseResult, sessionInfo);

			EmbeddedEngine engine = new EmbeddedEngine();
			configuration.ApplyTo(engine);
			try
			{
				// ApplyTo carries no network settings - the name, the library directories, the instance directory, the
				// catalog store and the device settings, and nothing else - which is why an engine started this way opens
				// no port and advertises nothing.
				engine.Start();
			}
			catch (Exception exception)
			{
				// The engine names the file it could not open, but not the configuration it was given; an operator who
				// pointed the tool at the wrong directory needs to see which one it used.
				throw
					new InvalidOperationException
					(
						String.Format
						(
							"The engine could not be started in this process for instance \"{0}\" (instance directory \"{1}\", library directories \"{2}\"). One cause is another process holding that instance's catalog store open.",
							configuration.Name,
							String.IsNullOrEmpty(configuration.InstanceDirectory) ? "this instance's default" : configuration.InstanceDirectory,
							configuration.LibraryDirectories
						),
						exception
					);
			}

			try
			{
				IServerSession session = engine.Connect(sessionInfo);
				return
					new ConnectedSession
					(
						session,
						// A disconnect that failed still stops the engine, which would otherwise hold its catalog store open,
						// and a stop that then failed too is attached to the disconnect's error rather than replacing it.
						() => ExceptionUtility.RunThenCleanup(() => engine.Disconnect(session), engine.Stop)
					);
			}
			catch (Exception exception)
			{
				ExceptionUtility.CleanupAfterFailure(exception, engine.Stop);
				throw;
			}
		}

		/// <summary>The configuration the engine that --in-process starts is built from, for the instance the command line names.</summary>
		/// <remarks>
		/// Public for the same reason as <see cref="InstanceNameOf"/>: <c>catalog rebuild --fresh</c> has to know which
		/// catalog store the engine it is about to start would open, before it starts it.
		/// </remarks>
		public ServerConfiguration InProcessConfiguration(ParseResult parseResult)
		{
			return InProcessConfiguration(parseResult, InstanceNameOf(parseResult));
		}

		/// <summary>The configuration the engine that --in-process starts is built from.</summary>
		/// <remarks>
		/// Built here rather than taken from an InProcessAlias through ServerConnection, although that path exists: its
		/// embedded branch calls InstanceManager.GetInstance, which throws InstanceNotFound for a name that is not in
		/// this machine's list, so it cannot serve --in-process against a directory an operator has just named. Reading
		/// the list where the name is in it and defaulting where it is not covers both cases in one place.
		/// </remarks>
		private ServerConfiguration InProcessConfiguration(ParseResult parseResult, string instanceName)
		{
			// LoadConfiguration rather than the static Instances list: it loads and hands back a copy, so nothing here
			// depends on whether another part of the process has loaded that list already.
			InstanceConfiguration machineInstances = InstanceManager.LoadConfiguration();
			ServerConfiguration result =
				machineInstances.Instances.HasInstance(instanceName)
					? machineInstances.Instances.GetInstance(instanceName)
					: ServerConfiguration.DefaultInstance(instanceName);

			string[] libraryDirectories = parseResult.GetValue(LibraryDirectory);
			if ((libraryDirectories != null) && (libraryDirectories.Length > 0))
				result.LibraryDirectories = String.Join(";", libraryDirectories);

			string instanceDirectory = parseResult.GetValue(InstanceDirectory);
			if (!String.IsNullOrEmpty(instanceDirectory))
				result.InstanceDirectory = instanceDirectory;

			return result;
		}

		/// <summary>
		/// Writes the credentials the command line gave, and only those: an alias carries a user and a password of its
		/// own, and defaulting them here would overwrite what a saved alias holds. SessionInfo already defaults to the
		/// built-in administrator with an empty password, which is what the two switches document.
		/// </summary>
		private void ApplyCredentials(ParseResult parseResult, SessionInfo sessionInfo)
		{
			string user = parseResult.GetValue(User);
			if (!String.IsNullOrEmpty(user))
				sessionInfo.UserID = user;

			if (parseResult.GetResult(EncryptedPassword) != null)
			{
				string encrypted = parseResult.GetValue(EncryptedPassword) ?? String.Empty;
				try
				{
					// The setter decrypts, so a value that is not an encrypted password fails here rather than as a login
					// the server refuses for no stated reason.
					sessionInfo.UnstructuredData = encrypted;
				}
				catch (Exception exception)
				{
					throw new InvalidOperationException("--encrypted-password is not an encrypted password. Pass a plain-text password with --password instead, or copy the encrypted form out of a saved alias.", exception);
				}
			}
			else if (parseResult.GetResult(Password) != null)
			{
				sessionInfo.Password = parseResult.GetValue(Password) ?? String.Empty;
			}
		}
	}

	/// <summary>A server session and whatever has to be taken down with it, whichever way it was opened.</summary>
	/// <remarks>
	/// <para>
	/// The teardown matters most for an engine started in this process: a server left running holds its catalog store
	/// open, so it is stopped on every path out - a D4 error, a failure writing the result, and an interrupt.
	/// </para>
	/// <para>
	/// Only <see cref="ConnectionOptions"/> makes one, in its private connect methods, and only its OnASession methods
	/// close one, after the command's work - or the Ctrl+C handler below, during it. It is not
	/// <see cref="IDisposable"/> so that no command can close one in a <c>using</c>, whose <c>finally</c> would let a
	/// failed teardown replace the error the command failed with.
	/// </para>
	/// </remarks>
	internal sealed class ConnectedSession
	{
		public ConnectedSession(IServerSession session, Action teardown)
		{
			_session = session;
			_teardown = teardown;

			// Ctrl+C: the runtime terminates the process once the handlers have run and a finally block does not run at
			// all, so the stop has to be hooked here. Cancel is left false - an operator who interrupts a command wants
			// the program to go - and the stop is best effort: terminating the process releases the store file either
			// way, and this only makes the stop a clean one.
			Console.CancelKeyPress += Interrupted;
		}

		private readonly IServerSession _session;
		private Action _teardown;

		public IServerSession Session
		{
			get { return _session; }
		}

		/// <summary>Runs the teardown, unless the interrupt handler has already claimed it.</summary>
		public void Close()
		{
			Console.CancelKeyPress -= Interrupted;

			// The interrupt handler runs on a thread of its own, so the teardown is claimed rather than tested.
			Action teardown = Interlocked.Exchange(ref _teardown, null);
			if (teardown != null)
				teardown();
		}

		private void Interrupted(object sender, ConsoleCancelEventArgs args)
		{
			try
			{
				Close();
			}
			catch (Exception exception)
			{
				Console.Error.WriteLine(Failure.Describe(exception));
			}
		}
	}
}
