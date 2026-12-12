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

using Alphora.Dataphor.DAE.Server;
using Alphora.Dataphor.DAE.Service;

namespace Alphora.Dataphor.Cli
{
	/// <summary>
	/// <c>dataphor server</c>: host an instance in the foreground, and register, remove, start, stop and list the
	/// Windows services that run instances.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Every mechanism these six verbs reach already exists and is public: <see cref="DataphorHost.BuildHost"/> hosts
	/// an instance, <see cref="ServiceUtility"/> registers and removes the service, <see cref="ServiceController"/>
	/// starts and stops it, and <see cref="InstanceManager"/> holds the machine's instance list. This file is the
	/// command line over them and adds no mechanism of its own.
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
			Command result = new Command("server", "Host an instance, and manage the Windows service that runs one.");
			result.Subcommands.Add(NewRunCommand());
			result.Subcommands.Add(NewInstallCommand());
			result.Subcommands.Add(NewUninstallCommand());
			result.Subcommands.Add(NewStartCommand());
			result.Subcommands.Add(NewStopCommand());
			result.Subcommands.Add(NewListCommand());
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
			result.SetAction(delegate(ParseResult parseResult) { return Run(parseResult, instance, logging); });
			return result;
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
		private static int Run(ParseResult parseResult, Option<string> instance, Option<string> logging)
		{
			TextWriter error = parseResult.InvocationConfiguration.Error;
			string instanceName = InstanceNameOf(parseResult, instance);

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
				host = DataphorHost.BuildHost(instanceName, delegate { return StartServer(instanceName, loggingEnabled); }, loggingReport, loggingEnabled);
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

		private static DataphorServiceHost StartServer(string instanceName, bool loggingEnabled)
		{
			DataphorServiceHost result = new DataphorServiceHost();
			result.InstanceName = instanceName;
			result.LoggingEnabled = loggingEnabled;

			// The parameterless Start, which is the one that reads this machine's instance list and adds a default
			// configuration for a name it does not hold. That is the shipped host's behaviour and --help says so.
			result.Start();
			return result;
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
			// A block per instance rather than a line: ten fields, one of them a semicolon-separated list of absolute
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
				// Reported although nothing in this server acts on either - the instance's own log says so when one is
				// set, and tells the operator to take it out; a listing is how they find which instances carry one.
				WriteField(writer, "secure connection", RequiredText(instance.RequireSecureConnection));
				WriteField(writer, "secure listener", RequiredText(instance.RequireSecureListenerConnection));
				WriteField(writer, "service", ServiceUtility.GetServiceName(instance.Name) + ": " + ServiceStateOf(instance.Name));
			}
		}

		private static void WriteField(TextWriter writer, string name, string value)
		{
			writer.WriteLine(String.Format("  {0,-22}{1}", name, value));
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
