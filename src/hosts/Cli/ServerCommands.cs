/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.CommandLine;
using System.CommandLine.Parsing;
using System.ComponentModel;
using System.IO;
using System.Runtime.Versioning;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Hosting;

using Alphora.Dataphor.DAE;
using Alphora.Dataphor.DAE.Runtime;
using Alphora.Dataphor.DAE.Server;
using Alphora.Dataphor.DAE.Service;

namespace Alphora.Dataphor.Cli
{
	/// <summary>
	/// <c>dataphor server</c>: host an instance in the foreground, register, remove, start, stop and list the Windows
	/// services that run instances, and set an instance's administrator password.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Every mechanism these seven verbs reach already exists and is public: <see cref="DataphorHost.BuildHost"/> hosts
	/// an instance, <see cref="ServiceUtility"/> registers and removes the service, <see cref="ServiceController"/>
	/// starts and stops it, <see cref="InstanceManager"/> holds the machine's instance list, and the <c>SetPassword</c>
	/// operator the engine ships sets a password. This file is the command line over them and adds no mechanism of its
	/// own.
	/// </para>
	/// <para>
	/// Windows-only, because registering and inspecting a Windows service is, and because the host program is
	/// (<see cref="DataphorHost"/> carries the same annotation). <see cref="CommandLine.NewRootCommand"/> registers
	/// this group behind a platform guard, which is what keeps the rest of the program free of the annotation.
	/// </para>
	/// </remarks>
	[SupportedOSPlatform("windows")]
	internal static class ServerCommands
	{
		/// <summary>How long <c>start</c> and <c>stop</c> wait for the service to reach the state asked for.</summary>
		/// <remarks>Thirty seconds, which is what the tray configuration utility waits.</remarks>
		private const int DefaultTimeoutInSeconds = 30;

		/// <summary>ERROR_SERVICE_EXISTS, which <c>install</c> reports with the name of the service that is in the way.</summary>
		private const int ErrorServiceExists = 1073;

		public static Command NewCommand()
		{
			Command result = new Command("server", "Host an instance, manage the Windows service that runs one, and set an instance's administrator password.");
			result.Subcommands.Add(NewRunCommand());
			result.Subcommands.Add(NewInstallCommand());
			result.Subcommands.Add(NewUninstallCommand());
			result.Subcommands.Add(NewStartCommand());
			result.Subcommands.Add(NewStopCommand());
			result.Subcommands.Add(NewListCommand());
			result.Subcommands.Add(NewSetAdminPasswordCommand());
			return result;
		}

		#region The command tree

		/// <summary>The instance switch, which every verb but <c>list</c> takes.</summary>
		private static Option<string> NewInstanceOption()
		{
			return
				new Option<string>("--instance")
				{
					Description = "Instance name. The default is " + Engine.DefaultServerName + "."
				};
		}

		private static Command NewRunCommand()
		{
			Option<string> instance = NewInstanceOption();
			// The two values are DataphorHost's, so that this switch and the environment variable below take the same
			// vocabulary and it is spelled in one place.
			Option<string> logging =
				new Option<string>("--logging")
				{
					Description =
						"Whether the hosted server writes its log: " + DataphorHost.LoggingOn + " (the default) or "
							+ DataphorHost.LoggingOff + ". A logging server in an elevated session also creates the"
							+ " Windows event-log source \"" + ServiceUtility.EventLogSource + "\" and writes to the"
							+ " Windows event log. Left out, the environment variable "
							+ DataphorHost.LoggingVariableName + " decides, which is how the shipped host executables"
							+ " are told; given, this switch wins over it."
				};
			logging.AcceptOnlyFromAmong(DataphorHost.LoggingOn, DataphorHost.LoggingOff);

			Option<string> adminPassword =
				new Option<string>("--admin-password")
				{
					Description =
						"The password to put on the " + Engine.AdminUserID + " account of an instance this run CREATES."
							+ " It is applied by the start that creates the instance's catalog and by no later one, so"
							+ " an instance that already exists keeps the password it has: \"dataphor server"
							+ " set-admin-password\" is what changes that one. Given on a command line it is visible in"
							+ " process listings and in shell history, so it is the form for a script; left out, this"
							+ " command asks for the password where it would create the instance and there is a console"
							+ " to ask at."
				};
			Option<bool> noAdminPassword =
				new Option<bool>("--no-admin-password")
				{
					Description =
						"Create the instance with no password on its " + Engine.AdminUserID + " account, and ask for"
							+ " none. Anyone who can reach the instance's port can then log in with every right, and the"
							+ " instance says so in its log at every start."
				};

			Command result =
				new Command
				(
					"run",
					"Host an instance in this console session until Ctrl+C stops it. An instance name that is not in"
						+ " this machine's instance list is ADDED to it with a default configuration, which is what the"
						+ " server host has always done - so a mistyped name creates an instance rather than failing."
				);
			result.Options.Add(instance);
			result.Options.Add(logging);
			result.Options.Add(adminPassword);
			result.Options.Add(noAdminPassword);
			result.Validators.Add
			(
				delegate(CommandResult commandResult)
				{
					if ((commandResult.GetResult(adminPassword) != null) && commandResult.GetValue(noAdminPassword))
						commandResult.AddError("--admin-password and --no-admin-password are the two answers to one question; give one of them.");
					RefuseAnEmptyAdminPassword(commandResult, adminPassword, "Use --no-admin-password to create an instance whose " + Engine.AdminUserID + " account has none.");
				}
			);
			result.SetAction(delegate(ParseResult parseResult) { return Run(parseResult, instance, logging, adminPassword, noAdminPassword); });
			return result;
		}

		/// <summary>Refuses <c>--admin-password</c> given no value at all, rather than taking it as a password of no characters.</summary>
		/// <remarks>
		/// <para>
		/// The rule <c>catalog export --library ""</c> is refused by, for the same reason: a deployment that wrote
		/// <c>--admin-password "%ADMIN_PASSWORD%"</c> with that variable unset would otherwise create an instance whose
		/// administrator has no password, say nothing and exit 0 - which is the exact outcome this whole feature exists
		/// to make visible. <paramref name="whatToDoInstead"/> is how the caller says it meant it.
		/// </para>
		/// <para>
		/// The token is read rather than the converted value, as <see cref="NewTimeoutOption"/> reads its own: asking
		/// for the value of a switch given no argument at all raises rather than answering empty, and that case is the
		/// parser's own error to report.
		/// </para>
		/// </remarks>
		private static void RefuseAnEmptyAdminPassword(CommandResult result, Option<string> adminPassword, string whatToDoInstead)
		{
			OptionResult given = result.GetResult(adminPassword);
			if ((given != null) && (given.Tokens.Count > 0) && (given.Tokens[0].Value.Length == 0))
				result.AddError("--admin-password was given no value, which is a command line that lost it rather than a password. " + whatToDoInstead);
		}

		private static Command NewInstallCommand()
		{
			Option<string> instance = NewInstanceOption();
			Option<string> image =
				new Option<string>("--image")
				{
					Description =
						"Register this binary path and arguments instead of the default registration. Quote a path that"
							+ " contains a space, as the service control manager splits an unquoted path at the first one."
				};

			Command result =
				new Command
				(
					"install",
					"Register the Windows service for an instance. Needs an elevated session. The default registration"
						+ " names DAEService.exe in this program's own folder, which is the registration the installer"
						+ " and the tray configuration utility write, so replacing an installation's files in place"
						+ " needs no re-registration."
				);
			result.Options.Add(instance);
			result.Options.Add(image);
			result.SetAction(delegate(ParseResult parseResult) { return Install(parseResult, instance, image); });
			return result;
		}

		private static Command NewUninstallCommand()
		{
			Option<string> instance = NewInstanceOption();

			Command result =
				new Command
				(
					"uninstall",
					"Remove the Windows service registration for an instance. Needs an elevated session. Stop the"
						+ " service first: Windows only marks a running service for deletion."
				);
			result.Options.Add(instance);
			result.SetAction(delegate(ParseResult parseResult) { return Uninstall(parseResult, instance); });
			return result;
		}

		private static Command NewStartCommand()
		{
			Option<string> instance = NewInstanceOption();
			Option<int> timeout = NewTimeoutOption("started");

			Command result =
				new Command
				(
					"start",
					"Start the Windows service for an instance. A service that is already running is reported and left"
						+ " alone. An instance name that is not in this machine's instance list is ADDED to it with a"
						+ " default configuration by the server the service starts."
				);
			result.Options.Add(instance);
			result.Options.Add(timeout);
			result.SetAction(delegate(ParseResult parseResult) { return Start(parseResult, instance, timeout); });
			return result;
		}

		private static Command NewStopCommand()
		{
			Option<string> instance = NewInstanceOption();
			Option<int> timeout = NewTimeoutOption("stopped");

			Command result =
				new Command
				(
					"stop",
					"Stop the Windows service for an instance. A service that is already stopped is reported and left"
						+ " alone."
				);
			result.Options.Add(instance);
			result.Options.Add(timeout);
			result.SetAction(delegate(ParseResult parseResult) { return Stop(parseResult, instance, timeout); });
			return result;
		}

		private static Option<int> NewTimeoutOption(string whatItWaitsFor)
		{
			Option<int> result =
				new Option<int>("--timeout")
				{
					Description =
						String.Format
						(
							"Seconds to wait for the service to report itself {0}. The default is {1}.",
							whatItWaitsFor,
							DefaultTimeoutInSeconds
						)
				};

			// Refused rather than ignored: a non-positive wait would reach WaitForStatus as a deadline already past,
			// which reports a timeout for a service that is starting perfectly well.
			result.Validators.Add
			(
				delegate(OptionResult optionResult)
				{
					// The token is read rather than the converted value, so that this says nothing about a value the
					// parser has already refused as not being a number at all.
					int seconds;
					if ((optionResult.Tokens.Count > 0) && Int32.TryParse(optionResult.Tokens[0].Value, out seconds) && (seconds < 1))
						optionResult.AddError("--timeout takes a whole number of seconds, one or more. Leave it out for the default of " + DefaultTimeoutInSeconds + ".");
				}
			);
			return result;
		}

		private static Command NewListCommand()
		{
			Option<string> output =
				new Option<string>("--output")
				{
					Description =
						"How to write the listing: " + ScriptResultWriter.TextFormatName + " (the default) for a person"
							+ " to read, or " + ScriptResultWriter.JsonFormatName + " for one JSON array on standard"
							+ " output and nothing else on standard output."
				};
			output.AcceptOnlyFromAmong(ScriptResultWriter.TextFormatName, ScriptResultWriter.JsonFormatName);

			Command result =
				new Command
				(
					"list",
					"List the instances this machine's instance list holds, with the state of each one's Windows"
						+ " service. A machine with no instance list has an empty listing, which is not an error."
				);
			result.Options.Add(output);
			result.SetAction(delegate(ParseResult parseResult) { return List(parseResult, output); });
			return result;
		}

		/// <remarks>
		/// The one verb of this group that reaches a server rather than acting on this machine, so it takes the shared
		/// <see cref="ConnectionOptions"/> - with its own <c>--instance</c> - as every <c>catalog</c> and
		/// <c>library</c> verb does, and runs against a server that is already running or against an engine started in
		/// this process with <c>--in-process</c>.
		/// </remarks>
		private static Command NewSetAdminPasswordCommand()
		{
			Option<string> adminPassword =
				new Option<string>("--admin-password")
				{
					Description =
						"The password to set. Given on a command line it is visible in process listings and in shell"
							+ " history, so it is the form for a script; left out, this command asks for it and asks"
							+ " again to confirm, which needs a console to ask at."
				};
			ConnectionOptions connection = new ConnectionOptions();

			Command result =
				new Command
				(
					"set-admin-password",
					"Set the password of an instance's " + Engine.AdminUserID + " account - the built-in administrator,"
						+ " from which no right can be revoked. This is how an instance that already exists is given"
						+ " one, including an instance created before this release and one created by the Windows"
						+ " service, which creates its instance with no password because nothing on that path can ask"
						+ " anybody for one."
				);
			result.Options.Add(adminPassword);
			connection.AddTo(result);
			result.Validators.Add
			(
				delegate(CommandResult commandResult)
				{
					RefuseAnEmptyAdminPassword(commandResult, adminPassword, "This command sets a password; it cannot clear one.");
					// Refused rather than run: with nothing to type at and no switch there is no value to be had, and a
					// deployment script that lost the switch would otherwise hang at a prompt nobody can see.
					if ((commandResult.GetResult(adminPassword) == null) && Console.IsInputRedirected)
						commandResult.AddError("set-admin-password asks for the password where there is a console to ask at, and standard input here is redirected. Pass it with --admin-password.");
				}
			);
			result.SetAction(delegate(ParseResult parseResult) { return SetAdminPassword(parseResult, connection, adminPassword); });
			return result;
		}

		#endregion

		#region run

		/// <summary>Hosts the named instance in the foreground until the console lifetime stops it.</summary>
		/// <remarks>
		/// The same hosting the shipped host executables do, reached through the same public entry point
		/// (<see cref="DataphorHost.BuildHost"/>): the factory creates the server, starts it and hands it over for the
		/// hosted service to stop when the host stops. Ctrl+C is the Generic Host's own console lifetime and no second
		/// signal handler is installed; the stop is bounded by <see cref="DataphorHost.ShutdownTimeout"/>.
		/// </remarks>
		// NOTE: server run is the same workload DAEServer.exe sets ServerGarbageCollection for; this program keeps the
		// workstation default because its other commands are short-lived. If a deployment ever hosts an instance through
		// this program rather than through DAEService.exe, measure it and consider a separate host executable.
		private static int Run(ParseResult parseResult, Option<string> instance, Option<string> logging, Option<string> adminPassword, Option<bool> noAdminPassword)
		{
			TextWriter output = parseResult.InvocationConfiguration.Output;
			TextWriter error = parseResult.InvocationConfiguration.Error;
			string instanceName = InstanceNameOf(parseResult, instance);

			// Asked for before anything is built, so that a run which ends here leaves nothing behind: it is
			// DataphorServiceHost.Start that adds this instance to the machine's list, and it has not been called yet.
			string administratorPassword;
			if (!TryResolveAdministratorPassword(parseResult, instanceName, adminPassword, noAdminPassword, output, error, out administratorPassword))
				return ExitCode.Failure;

			// The switch wins where it was given, and the environment variable decides where it was not, so that this
			// program and the two shipped host executables - which are the same DataphorHost and have only the variable -
			// never disagree about the same environment. Nothing is reported about a decision the switch made: the caller
			// typed it.
			string loggingReport = null;
			bool loggingEnabled;
			if (parseResult.GetResult(logging) == null)
				loggingEnabled = DataphorHost.LoggingEnabledFromEnvironment(out loggingReport);
			else
				loggingEnabled = parseResult.GetValue(logging) != DataphorHost.LoggingOff;

			IHost host;
			try
			{
				host =
					DataphorHost.BuildHost
					(
						instanceName,
						delegate
						{
							DataphorServiceHost server = StartServer(instanceName, loggingEnabled, administratorPassword);
							// Let go of here as well as on the host object, which clears its own copy as it starts: the
							// factory is called once, and after this the only plaintext left is the string itself, which
							// nothing in .NET can erase.
							administratorPassword = null;
							return server;
						},
						loggingReport,
						loggingEnabled
					);
			}
			catch (Exception exception)
			{
				// Nothing has a logger yet, so this line is the only report there can be.
				return Failure.Report(error, exception);
			}

			using (host)
			{
				try
				{
					host.Run();
				}
				catch (Exception)
				{
					// Already reported: the hosted service logs a failure to start or to stop with the instance name,
					// and the Generic Host logs a start failure again. The exit code is what a caller reads, and it
					// matters most for the case this inherits from DataphorHost - a port another process already holds,
					// where the program must exit rather than sit there serving nothing.
					return ExitCode.Failure;
				}
			}

			return ExitCode.Success;
		}

		private static DataphorServiceHost StartServer(string instanceName, bool loggingEnabled, string administratorPassword)
		{
			DataphorServiceHost result = new DataphorServiceHost();
			result.InstanceName = instanceName;
			result.LoggingEnabled = loggingEnabled;

			// Before the start, which is the only time the server takes one; null supplies nothing, which is what the
			// three cases that ask nothing resolve to. Whether it is applied is the server's own decision and not this
			// program's: only the start that creates the instance's catalog applies it, and a start that creates none
			// reports the password it could not apply in its own log.
			result.SupplyAdministratorPassword(administratorPassword);

			// The parameterless Start, which is the one that reads this machine's instance list and adds a default
			// configuration for a name it does not hold. That is the shipped host's behaviour and --help says so.
			result.Start();
			return result;
		}

		/// <summary>
		/// The administrator password to supply to the start, asking the operator for one where this run would create
		/// the instance and nothing on the command line answered the question.
		/// </summary>
		/// <returns>
		/// False where the operator was asked and never confirmed what they typed, which ends the command: an instance
		/// hosted after that would be one whose administrator has no password, and saying so in a line the operator
		/// scrolls past is how the problem this feature exists for was lived with in the first place. False too where this
		/// machine's instance list could not be read at all, which is reported here rather than left to escape as a stack
		/// trace: every other command of this group reports that file's own diagnosis and exits 1.
		/// </returns>
		private static bool TryResolveAdministratorPassword
		(
			ParseResult parseResult,
			string instanceName,
			Option<string> adminPassword,
			Option<bool> noAdminPassword,
			TextWriter output,
			TextWriter error,
			out string administratorPassword
		)
		{
			if (parseResult.GetResult(adminPassword) != null)
			{
				// Not empty: the command validator refused that.
				administratorPassword = parseResult.GetValue(adminPassword);
				return true;
			}

			administratorPassword = null;
			// NOTE: the value and not GetResult, as ConnectionOptions reads --in-process. A switch that takes no argument
			// carries a default, and the parser adds a result for every option that has one once the command line has been
			// validated - so GetResult answers a flag switch that was never given (measured 2026-12-17, with --admin-password
			// read the same way and answering null). The value is false unless the switch is there, which is the question.
			if (parseResult.GetValue(noAdminPassword))
				return true;

			// The case to be most careful about is the first: dataphor server run under a scheduler, a build step or
			// "start /b" must never block on a question nobody can answer, and a redirected standard input is the test
			// LineSource.New already makes for "is there a person here". The second is what makes this a creation: an
			// instance the list does not hold is added by the start below, and that start then creates its catalog.
			if (Console.IsInputRedirected)
				return true;

			bool alreadyInTheList;
			try
			{
				alreadyInTheList = InstanceListHolds(instanceName);
			}
			catch (Exception exception)
			{
				// An unreadable instance list - a malformed ServerConfigurations.config, a DATAPHOR_INSTANCE_DIRECTORY
				// pointing somewhere this account cannot read - would stop the start below in any case, with this same
				// message from Failure.Report. Reported here because this is now the first read of that file, and nothing
				// above this point catches anything: the program's contract is a diagnosis and exit 1, never a stack trace.
				Failure.Report(error, exception);
				return false;
			}

			if (alreadyInTheList)
				return true;

			output.WriteLine(String.Format("Instance {0} is not in this machine's instance list, so hosting it creates it.", instanceName));
			if (!TryAskForAPassword(output, String.Format("Password for its {0} account (Enter for none): ", Engine.AdminUserID), true, out administratorPassword))
			{
				error.WriteLine(String.Format("The password was not confirmed, so instance {0} was not created and nothing is being hosted. Run the command again, or pass the password with --admin-password.", instanceName));
				return false;
			}

			if (String.IsNullOrEmpty(administratorPassword))
				output.WriteLine(String.Format("Creating it with no password on {0}: anyone who can reach this instance's port can then log in with every right, the instance will say so in its log at every start, and \"dataphor server set-admin-password\" sets one later.", Engine.AdminUserID));
			return true;
		}

		/// <summary>Whether this machine's instance list already holds an instance of this name.</summary>
		/// <remarks>
		/// Read through <see cref="LoadInstanceList"/>, the read that creates nothing, for the reason recorded there.
		/// This is a question about the list and not about the catalog, and the two can disagree: an instance in the
		/// list whose catalog has never been created is created by this start, with no password, and warned about -
		/// because only the engine decides whether a start is a first run, and nothing can ask it before the start.
		/// <c>set-admin-password</c> is the remedy for that case, and the help text for <c>--admin-password</c> says so.
		/// </remarks>
		private static bool InstanceListHolds(string instanceName)
		{
			return LoadInstanceList().Instances.HasInstance(instanceName);
		}

		#endregion

		#region install and uninstall

		private static int Install(ParseResult parseResult, Option<string> instance, Option<string> image)
		{
			TextWriter output = parseResult.InvocationConfiguration.Output;
			TextWriter error = parseResult.InvocationConfiguration.Error;
			string instanceName = InstanceNameOf(parseResult, instance);
			string serviceName = ServiceUtility.GetServiceName(instanceName);
			string imagePath = parseResult.GetValue(image);

			try
			{
				// The single-argument overload is the 3.1-shaped registration - DAEService.exe from this program's own
				// folder with -name "<instance>" - which is what makes an in-place file replacement of an existing
				// installation need no re-registration. --image is for a caller with a binary of its own, an installer
				// being the one that wants it.
				if (String.IsNullOrEmpty(imagePath))
					ServiceUtility.Install(instanceName);
				else
					ServiceUtility.Install(instanceName, imagePath);
			}
			catch (Exception exception)
			{
				// The service control manager's own message is the diagnosis - not elevated, already registered - but it
				// names no service, and an operator managing several instances needs to know which one. Elevation is
				// deliberately not pre-checked: the manager's ERROR_ACCESS_DENIED is the better diagnosis than a guess,
				// and a check would be one more thing to be wrong.
				error.WriteLine(String.Format("The Windows service {0} could not be registered. {1}", serviceName, Failure.Describe(exception)));
				if (IsWin32Error(exception, ErrorServiceExists))
					error.WriteLine("Its existing registration was not changed. Remove it first with \"dataphor server uninstall\" if it is to be replaced.");
				return ExitCode.Failure;
			}

			output.WriteLine(String.Format("Registered the Windows service {0}.", serviceName));
			return ExitCode.Success;
		}

		private static int Uninstall(ParseResult parseResult, Option<string> instance)
		{
			TextWriter output = parseResult.InvocationConfiguration.Output;
			TextWriter error = parseResult.InvocationConfiguration.Error;
			string instanceName = InstanceNameOf(parseResult, instance);
			string serviceName = ServiceUtility.GetServiceName(instanceName);

			bool wasRunning;
			try
			{
				// Read before the removal, because afterwards there may be nothing left to ask: a service that is not
				// stopped is only marked for deletion, and the operator has to be told that rather than left believing
				// the service is gone.
				ServiceControllerStatus status;
				wasRunning = ServiceUtility.TryGetServiceStatus(instanceName, out status) && (status != ServiceControllerStatus.Stopped);

				ServiceUtility.Uninstall(instanceName);
			}
			catch (Exception exception)
			{
				error.WriteLine(String.Format("The Windows service {0} could not be removed. {1}", serviceName, Failure.Describe(exception)));
				return ExitCode.Failure;
			}

			output.WriteLine(String.Format("Removed the registration of the Windows service {0}.", serviceName));
			if (wasRunning)
				output.WriteLine("It was not stopped, so Windows has only marked it for deletion: it is still registered and still running until the last handle to it closes. Run \"dataphor server stop\" first to remove it outright.");
			return ExitCode.Success;
		}

		#endregion

		#region start and stop

		private static int Start(ParseResult parseResult, Option<string> instance, Option<int> timeout)
		{
			string instanceName = InstanceNameOf(parseResult, instance);
			return
				Control
				(
					parseResult,
					instanceName,
					timeout,
					ServiceControllerStatus.Running,
					ServiceControllerStatus.StartPending,
					// NOTE: -n <instance> is parity with the tray configuration utility, which starts the service with
					// exactly these two arguments. It decides nothing at all here, and not for the reason it may look
					// like: the service control manager hands a start's arguments to the service's own ServiceMain
					// rather than appending them to the registered command line, and this program's host has already
					// fixed its instance from that command line before the service starts - DataphorHost.RunServer
					// parses it and builds the host with the name, and nothing in the program reads a start's
					// arguments. So this can never override the instance a registration names, nor supply one to a
					// registration that carries none, which is the one case 3.1's own OnStart used it for (see the
					// Service-class entry in docs/migration-notes.md). It is passed because the shipped utility passes
					// it, and it would mean something again only if that fallback were ever restored.
					delegate(ServiceController serviceController) { serviceController.Start(new string[] { "-n", instanceName }); },
					"running",
					"started"
				);
		}

		private static int Stop(ParseResult parseResult, Option<string> instance, Option<int> timeout)
		{
			return
				Control
				(
					parseResult,
					InstanceNameOf(parseResult, instance),
					timeout,
					ServiceControllerStatus.Stopped,
					ServiceControllerStatus.StopPending,
					delegate(ServiceController serviceController) { serviceController.Stop(); },
					"stopped",
					"stopped"
				);
		}

		/// <summary>Drives the service towards <paramref name="wanted"/> and waits for it to report itself there.</summary>
		/// <param name="pending">The transitional state that means the service is already on its way there, so nothing is asked of it.</param>
		/// <param name="control">What asks the service to go there.</param>
		/// <param name="stateName">The state, for the line that says the service was already in it.</param>
		/// <param name="doneName">The state as a past participle, for the line that says the command did it.</param>
		/// <remarks>
		/// Starting a service that is running, and stopping one that is stopped, are successes that say nothing
		/// happened rather than errors: a deployment script runs them unconditionally. The transitional state is
		/// treated the same way - the service is already going where it was asked to go, so it is waited for and not
		/// asked again, which is what ServiceController would refuse.
		/// </remarks>
		private static int Control
		(
			ParseResult parseResult,
			string instanceName,
			Option<int> timeout,
			ServiceControllerStatus wanted,
			ServiceControllerStatus pending,
			Action<ServiceController> control,
			string stateName,
			string doneName
		)
		{
			TextWriter output = parseResult.InvocationConfiguration.Output;
			TextWriter error = parseResult.InvocationConfiguration.Error;
			string serviceName = ServiceUtility.GetServiceName(instanceName);
			int seconds = TimeoutOf(parseResult, timeout);

			try
			{
				using (ServiceController serviceController = new ServiceController(serviceName))
				{
					// One reading, so that both decisions below are made about the same moment. This is also the call
					// that fails where there is no such service, which is what names it in the message.
					ServiceControllerStatus status = serviceController.Status;
					if (status == wanted)
					{
						output.WriteLine(String.Format("The Windows service {0} is already {1}; nothing was done.", serviceName, stateName));
						return ExitCode.Success;
					}

					if (status != pending)
						control(serviceController);
					serviceController.WaitForStatus(wanted, TimeSpan.FromSeconds(seconds));
				}
			}
			catch (System.ServiceProcess.TimeoutException)
			{
				// Not "failed to start": the wait expired, and the service may well reach the state after this program
				// has gone. An operator needs to know which of the two they are looking at.
				error.WriteLine
				(
					String.Format
					(
						"The wait for the Windows service {0} to report itself {1} expired after {2} seconds. It may yet reach that state; ask again with \"dataphor server list\", and raise --timeout if this instance is simply slow to {3}.",
						serviceName,
						stateName,
						seconds,
						wanted == ServiceControllerStatus.Running ? "start" : "stop"
					)
				);
				return ExitCode.Failure;
			}
			catch (Exception exception)
			{
				error.WriteLine(String.Format("The Windows service {0} could not be {1}. {2}", serviceName, doneName, Failure.Describe(exception)));
				return ExitCode.Failure;
			}

			output.WriteLine(String.Format("The Windows service {0} is {1}.", serviceName, stateName));
			return ExitCode.Success;
		}

		#endregion

		#region list

		/// <summary>What is shown for a setting an instance leaves unset, so that an empty field is never ambiguous.</summary>
		private const string NotSetText = "(default)";

		private static int List(ParseResult parseResult, Option<string> output)
		{
			TextWriter error = parseResult.InvocationConfiguration.Error;
			try
			{
				InstanceConfiguration configuration = LoadInstanceList();
				// The same two format names the d4 commands take, from the same constants: "--output text|json" is one
				// convention across this program rather than one per command group.
				bool asJson = parseResult.GetValue(output) == ScriptResultWriter.JsonFormatName;
				TextWriter writer = parseResult.InvocationConfiguration.Output;

				if (asJson)
					writer.WriteLine(Serialize(configuration));
				else
					WriteAsText(writer, configuration);

				return ExitCode.Success;
			}
			catch (Exception exception)
			{
				return Failure.Report(error, exception);
			}
		}

		/// <summary>This machine's instance list, read without creating anything.</summary>
		/// <remarks>
		/// Deliberately not <see cref="InstanceManager.LoadConfiguration"/>, which reaches the file through
		/// <see cref="InstanceManager.GetInstanceDirectory"/> and so <em>creates</em> the instance folder. Listing is a
		/// read: a clean machine, or a DATAPHOR_INSTANCE_DIRECTORY pointing at a folder that is not there, must come
		/// back as an empty listing and leave the folder absent. <see cref="InstanceManager.InstanceDirectory"/>
		/// resolves the same path without creating it, and <see cref="InstanceConfiguration.Load"/> answers a file that
		/// does not exist with an empty configuration.
		/// </remarks>
		private static InstanceConfiguration LoadInstanceList()
		{
			return InstanceConfiguration.Load(Path.Combine(InstanceManager.InstanceDirectory, InstanceManager.InstanceConfigurationFileName));
		}

		// NOTE: two of an instance's settings are deliberately in neither format. catalogstoreconnectionstring is the
		// one that can carry a credential - a SQL Server or PostgreSQL store's connection string holds a password where
		// the deployment does not use integrated security - and a listing is the thing an operator pastes into a support
		// request. devicesettings is a list of per-device property values, which does not fit a field of a row at all.
		// Every other setting the user's guide documents is here. If a caller ever needs one of those two, give it a
		// switch of its own rather than adding it to the default listing.
		private static void WriteAsText(TextWriter writer, InstanceConfiguration configuration)
		{
			// A block per instance rather than a line: fourteen fields, one of them a semicolon-separated list of absolute
			// paths, do not fit a line anybody can read. --output json is the format for a script.
			bool first = true;
			foreach (ServerConfiguration instance in configuration.Instances.Values)
			{
				if (!first)
					writer.WriteLine();
				first = false;

				writer.WriteLine(instance.Name);
				WriteField(writer, "port", instance.PortNumber.ToString());
				WriteField(writer, "listens", instance.ShouldListen ? "yes" : "no");
				WriteField(writer, "listener port", instance.OverrideListenerPortNumber > 0 ? instance.OverrideListenerPortNumber.ToString() : NotSetText);
				WriteField(writer, "library directories", TextOrDefault(instance.LibraryDirectories));
				WriteField(writer, "instance directory", TextOrDefault(instance.InstanceDirectory));
				WriteField(writer, "catalog store class", TextOrDefault(instance.CatalogStoreClassName));
				// An instance carrying either requirement and serving unencrypted connections refuses to start, so a listing
				// is how an operator finds which instances carry one - read beside the certificate settings below.
				WriteField(writer, "secure connection", RequiredText(instance.RequireSecureConnection));
				WriteField(writer, "secure listener", RequiredText(instance.RequireSecureListenerConnection));
				// An operator reads this listing exactly when a server has refused to start over its certificate, so the
				// four settings that decide which certificate it looked for are here. None of them carries a secret - a
				// certificate's thumbprint and subject are public - so none needs a switch of its own to print.
				WriteField(writer, "secure transport", instance.SecureTransport ? "yes" : "no");
				WriteField(writer, "certificate store", instance.CertificateStoreLocation + "\\" + TextOrDefault(instance.CertificateStoreName));
				WriteField(writer, "certificate thumbprint", TextOrDefault(instance.CertificateThumbprint));
				WriteField(writer, "certificate subject", TextOrDefault(instance.CertificateSubjectName));
				WriteField(writer, "service", ServiceUtility.GetServiceName(instance.Name) + ": " + ServiceStateOf(instance.Name));
			}
		}

		/// <summary>One field of an instance's block: the name in a fixed column, then the value.</summary>
		/// <remarks>
		/// The column is wide enough for the longest field name plus a gap - "certificate thumbprint" is 22 characters, so
		/// 24. Widen it with the next longer name rather than letting a name run into its own value.
		/// </remarks>
		private static void WriteField(TextWriter writer, string name, string value)
		{
			writer.WriteLine(String.Format("  {0,-24}{1}", name, value));
		}

		private static string TextOrDefault(string value)
		{
			return String.IsNullOrEmpty(value) ? NotSetText : value;
		}

		/// <summary>A setting that asks for something, where the field names the thing and the value carries the verb.</summary>
		private static string RequiredText(bool required)
		{
			return required ? "required" : "not required";
		}

		/// <summary>The listing as one JSON array, written with a JSON writer so that the shape is stated here.</summary>
		private static string Serialize(InstanceConfiguration configuration)
		{
			using (MemoryStream stream = new MemoryStream())
			{
				using (Utf8JsonWriter writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false }))
				{
					writer.WriteStartArray();
					foreach (ServerConfiguration instance in configuration.Instances.Values)
					{
						writer.WriteStartObject();
						writer.WriteString("name", instance.Name);
						writer.WriteNumber("portNumber", instance.PortNumber);
						writer.WriteBoolean("shouldListen", instance.ShouldListen);
						writer.WriteNumber("overrideListenerPortNumber", instance.OverrideListenerPortNumber);
						WriteStringOrNull(writer, "libraryDirectories", instance.LibraryDirectories);
						WriteStringOrNull(writer, "instanceDirectory", instance.InstanceDirectory);
						WriteStringOrNull(writer, "catalogStoreClassName", instance.CatalogStoreClassName);
						writer.WriteBoolean("requireSecureConnection", instance.RequireSecureConnection);
						writer.WriteBoolean("requireSecureListenerConnection", instance.RequireSecureListenerConnection);
						writer.WriteBoolean("secureTransport", instance.SecureTransport);
						writer.WriteString("certificateStoreLocation", instance.CertificateStoreLocation.ToString());
						WriteStringOrNull(writer, "certificateStoreName", instance.CertificateStoreName);
						WriteStringOrNull(writer, "certificateThumbprint", instance.CertificateThumbprint);
						WriteStringOrNull(writer, "certificateSubjectName", instance.CertificateSubjectName);
						writer.WriteString("serviceName", ServiceUtility.GetServiceName(instance.Name));
						writer.WriteString("serviceState", ServiceStateOf(instance.Name));
						writer.WriteEndObject();
					}
					writer.WriteEndArray();
				}
				return Encoding.UTF8.GetString(stream.ToArray());
			}
		}

		private static void WriteStringOrNull(Utf8JsonWriter writer, string name, string value)
		{
			if (String.IsNullOrEmpty(value))
				writer.WriteNull(name);
			else
				writer.WriteString(name, value);
		}

		/// <summary>What a row says about an instance's Windows service.</summary>
		/// <remarks>
		/// Three answers that the shipped <see cref="ServiceUtility.GetServiceStatus"/> cannot tell apart: no service
		/// registered for the instance, the manager's own state (a transitional one included), and a service control
		/// manager that could not be read at all, which must still leave the instance in the listing.
		/// </remarks>
		private static string ServiceStateOf(string instanceName)
		{
			try
			{
				ServiceControllerStatus status;
				if (!ServiceUtility.TryGetServiceStatus(instanceName, out status))
					return "none";

				switch (status)
				{
					case ServiceControllerStatus.Stopped : return "stopped";
					case ServiceControllerStatus.StartPending : return "start-pending";
					case ServiceControllerStatus.StopPending : return "stop-pending";
					case ServiceControllerStatus.Running : return "running";
					case ServiceControllerStatus.ContinuePending : return "continue-pending";
					case ServiceControllerStatus.PausePending : return "pause-pending";
					case ServiceControllerStatus.Paused : return "paused";
					default : return "unknown";
				}
			}
			catch
			{
				// The service control manager could not be read (policy, or an account with no query right). The
				// instances are still listed: the instance list is a file this program read for itself.
				return "unknown";
			}
		}

		#endregion

		#region set-admin-password

		/// <summary>How many times the operator may mistype the confirmation before the command gives up.</summary>
		private const int PasswordAttempts = 3;

		/// <summary>
		/// Sets the password of the instance's administrator account, with the password as a parameter of the statement
		/// rather than as text inside it.
		/// </summary>
		/// <remarks>
		/// <c>CatalogCommands</c> has a <c>Quoted</c> helper for a D4 string literal and it is the wrong tool here. A
		/// parameter keeps the password out of statement text that something downstream could log, and it carries a
		/// password containing an apostrophe without the operator having to know that D4 doubles one.
		/// </remarks>
		private static int SetAdminPassword(ParseResult parseResult, ConnectionOptions connection, Option<string> adminPassword)
		{
			TextWriter output = parseResult.InvocationConfiguration.Output;
			TextWriter error = parseResult.InvocationConfiguration.Error;

			string password;
			if (parseResult.GetResult(adminPassword) != null)
			{
				// Not empty: the command validator refused that.
				password = parseResult.GetValue(adminPassword);
			}
			else if (!TryAskForAPassword(output, String.Format("New password for {0}: ", Engine.AdminUserID), false, out password))
			{
				error.WriteLine("The password was not confirmed, so nothing was changed.");
				return ExitCode.Failure;
			}

			try
			{
				// The session's teardown is a cleanup of the same nest as the stop, so it is not a using: a using's teardown that
				// failed would replace the error before it.
				ConnectedSession session = connection.Connect(parseResult);
				ExceptionUtility.RunThenCleanup
				(
					() =>
					{
						IServerProcess process = session.Session.StartProcess(new ProcessInfo(session.Session.SessionInfo));
						ExceptionUtility.RunThenCleanup
						(
							() =>
							{
								DataParams paramsValue = new DataParams();
								paramsValue.Add(DataParam.Create(process, "APassword", password));
								process.Execute(String.Format("SetPassword('{0}', APassword);", Engine.AdminUserID), paramsValue);
							},
							() => session.Session.StopProcess(process)
						);
					},
					session.Dispose
				);
			}
			catch (Exception exception)
			{
				return Failure.Report(error, exception);
			}

			// Where and not the --instance switch: an alias carries its own instance and wins over that switch, so naming
			// the switch would report a password set on an instance this command never reached.
			output.WriteLine(String.Format("The password of the {0} account of {1} was set. Sessions already open are not affected.", Engine.AdminUserID, connection.Where(parseResult)));
			return ExitCode.Success;
		}

		/// <summary>Asks for a password twice over, and answers it where the two agree.</summary>
		/// <param name="emptyIsAnAnswer">
		/// Whether an empty answer, confirmed empty, means "no password" - which it does where an instance is being
		/// created and must not where a password is being set, <c>set-admin-password</c> existing to set one.
		/// </param>
		/// <returns>False once <see cref="PasswordAttempts"/> answers have been unusable, with nothing to show for them.</returns>
		/// <remarks>
		/// Asked twice because nothing is echoed, so a typing mistake is otherwise found at the next login - and on a
		/// new instance's administrator account, by somebody who then has no way in at all.
		/// </remarks>
		private static bool TryAskForAPassword(TextWriter output, string prompt, bool emptyIsAnAnswer, out string password)
		{
			MaskedReader reader = new MaskedReader(new PlainConsoleKeySource(), output);
			for (int attempt = 1; attempt <= PasswordAttempts; attempt++)
			{
				string typed = reader.ReadSecret(prompt);
				string confirmation = reader.ReadSecret("Confirm it: ");

				// Said the same way on the last attempt as on the first: what happens after the last one is the caller's
				// to report, because only the caller knows what is not going to happen because of it.
				if (typed != confirmation)
					output.WriteLine("The two do not match.");
				else if (!emptyIsAnAnswer && (typed.Length == 0))
					output.WriteLine("A password is needed here.");
				else
				{
					password = typed;
					return true;
				}
			}

			password = null;
			return false;
		}

		#endregion

		#region Shared

		private static string InstanceNameOf(ParseResult parseResult, Option<string> instance)
		{
			string result = parseResult.GetValue(instance);
			return String.IsNullOrEmpty(result) ? Engine.DefaultServerName : result;
		}

		private static int TimeoutOf(ParseResult parseResult, Option<int> timeout)
		{
			return parseResult.GetResult(timeout) == null ? DefaultTimeoutInSeconds : parseResult.GetValue(timeout);
		}

		/// <summary>Whether <paramref name="exception"/> carries the given service control manager error code.</summary>
		private static bool IsWin32Error(Exception exception, int code)
		{
			for (Exception cause = exception; cause != null; cause = cause.InnerException)
			{
				Win32Exception win32 = cause as Win32Exception;
				if ((win32 != null) && (win32.NativeErrorCode == code))
					return true;
			}
			return false;
		}

		#endregion
	}
}
