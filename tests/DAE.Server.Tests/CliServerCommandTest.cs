/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.CommandLine;
using System.IO;
using System.Runtime.Versioning;
using System.Text.Json;

using NUnit.Framework;

using Alphora.Dataphor.Cli;
using Alphora.Dataphor.TestFixtures;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What <c>dataphor server</c> refuses before it does anything, what <c>dataphor server list</c> reports for an
	/// instance list of this run's own, and what the reader behind its two password prompts draws.
	/// </summary>
	/// <remarks>
	/// <para>
	/// No case here creates machine state: none registers, starts or stops a Windows service, and none reads or writes
	/// this machine's instance list - the listing cases point DATAPHOR_INSTANCE_DIRECTORY at a folder under the run
	/// folder, as every other fixture that touches that list does. <c>install</c>, <c>uninstall</c>, <c>start</c> and
	/// <c>stop</c> all need an elevated session and change machine state, so they are checked by hand from an elevated
	/// prompt and have no case here; a mock of the service control manager would test the mock.
	/// </para>
	/// <para>
	/// The refusals matter because each of them is a command that would otherwise run: a wait of zero seconds reports a
	/// timeout for a service that is starting perfectly well, and an unrecognized verb or output format that fell
	/// through to a default would look like success.
	/// </para>
	/// </remarks>
	// The commands register and inspect a Windows service, so ServerCommands is Windows-only and so is this fixture, as
	// ServiceUtilityTest and HostProgramTest are.
	[SupportedOSPlatform("windows")]
	[TestFixture]
	// Not [Parallelizable]: the listing cases redirect the instance directory, which is process-wide state that another
	// fixture's server would otherwise see mid-run.
	public class CliServerCommandTest
	{
		/// <summary>An instance name no service can be registered under, so that a listing case reads a real "none".</summary>
		private const string FirstInstanceName = "CliServerCommandTestA";
		private const string SecondInstanceName = "CliServerCommandTestB";

		/// <summary>Stands in for the password a catalog store connection string can carry, so that a leak of it is visible.</summary>
		private const string ConnectionStringMarker = "ThisMustNeverBeListed";

		/// <summary>Whatever the machine or the build agent had in the environment variable, so that teardown restores it exactly.</summary>
		private string _savedVariable;

		[SetUp]
		public void SaveTheRedirection()
		{
			_savedVariable = Environment.GetEnvironmentVariable(InstanceManager.InstanceDirectoryVariableName);

			// Cleared so that the variable each case sets is what resolves: a value set in the process wins over it.
			InstanceManager.InstanceDirectory = null;
		}

		[TearDown]
		public void RestoreTheRedirection()
		{
			InstanceManager.InstanceDirectory = null;
			Environment.SetEnvironmentVariable(InstanceManager.InstanceDirectoryVariableName, _savedVariable);
		}

		private sealed class Refused
		{
			public Refused(string[] args, string messageFragment)
			{
				Args = args;
				MessageFragment = messageFragment;
			}

			public readonly string[] Args;

			/// <summary>Part of the diagnosis the caller must be given, so that a refusal says what to do instead.</summary>
			public readonly string MessageFragment;

			public override string ToString()
			{
				return String.Join(" ", Args);
			}
		}

		private static readonly Refused[] _refused =
			new Refused[]
			{
				// The group with no verb, and a verb that does not exist.
				new Refused(new string[] { "server" }, "Required command was not provided"),
				new Refused(new string[] { "server", "nope" }, "nope"),

				// A wait that is not a number, and one that is a number no wait can be: a deadline already past reports
				// a timeout for a service that is starting perfectly well.
				new Refused(new string[] { "server", "start", "--timeout", "soon" }, "--timeout"),
				new Refused(new string[] { "server", "start", "--timeout", "0" }, "one or more"),
				new Refused(new string[] { "server", "stop", "--timeout", "-5" }, "one or more"),

				// Logging is on or off and nothing else: a third spelling must not fall through to one of the two.
				new Refused(new string[] { "server", "run", "--logging", "maybe" }, "off"),

				// An output format that does not exist, rather than falling back to one that does.
				new Refused(new string[] { "server", "list", "--output", "xml" }, "text"),

				// The two answers to one question about the new instance's administrator password.
				new Refused(new string[] { "server", "run", "--admin-password", "x", "--no-admin-password" }, "one of them"),

				// A switch that lost its value, on either verb: an unset "%ADMIN_PASSWORD%" must not quietly become an
				// instance whose administrator has no password, nor an attempt to clear one.
				new Refused(new string[] { "server", "run", "--admin-password", "" }, "no value"),
				new Refused(new string[] { "server", "set-admin-password", "--admin-password", "" }, "no value"),

				// Nothing to type at and no switch: there is then no password to be had, and a deployment script that
				// lost the switch must not hang at a prompt nobody can see. This is the one case below that depends on
				// the test host's standard input being redirected, which the assertion in the case states.
				new Refused(new string[] { "server", "set-admin-password" }, "--admin-password")
			};

		[Test]
		public void EveryRefusedCommandLineExitsWithTheUsageCodeAndSaysWhy()
		{
			Assert.That
			(
				Console.IsInputRedirected,
				Is.True,
				"one of these command lines is refused because there is no console to ask for a password at; run this"
					+ " fixture under a host whose standard input is redirected, as dotnet test does"
			);

			Assert.Multiple
			(
				() =>
				{
					foreach (Refused refused in _refused)
					{
						StringWriter output = new StringWriter();
						StringWriter error = new StringWriter();
						int exitCode = Program.Run(refused.Args, NewConfiguration(output, error));

						Assert.That(exitCode, Is.EqualTo(ExitCode.UsageError), String.Format("\"{0}\" was not refused with the usage exit code", refused));

						// Both streams: System.CommandLine splits its own usage diagnostics across them, and this suite
						// deliberately does not fight that (the exit code is the contract).
						Assert.That
						(
							output.ToString() + error.ToString(),
							Does.Contain(refused.MessageFragment),
							String.Format("\"{0}\" was refused without saying what is wrong", refused)
						);
					}
				}
			);
		}

		private static readonly string[][] _accepted =
			new string[][]
			{
				// The other side of the boundary the two refused waits sit on: one second is a wait.
				new string[] { "server", "start", "--instance", FirstInstanceName, "--timeout", "1" },
				new string[] { "server", "stop", "--instance", FirstInstanceName, "--timeout", "600" },

				// Both spellings of --logging, and the instance switch every verb takes.
				new string[] { "server", "run", "--logging", "on" },
				new string[] { "server", "run", "--instance", FirstInstanceName, "--logging", "off" },

				// A registration of a caller's own binary, which is the overload an installer wants.
				new string[] { "server", "install", "--instance", FirstInstanceName, "--image", "\"C:\\Program Files\\Alphora\\bin\\DAEService.exe\" -name \"X\"" },
				new string[] { "server", "uninstall", "--instance", FirstInstanceName },

				// Both output formats of the listing.
				new string[] { "server", "list" },
				new string[] { "server", "list", "--output", "json" },

				// Each answer to the administrator-password question on its own, which is what the refusal above is the
				// other side of.
				new string[] { "server", "run", "--instance", FirstInstanceName, "--admin-password", "a password" },
				new string[] { "server", "run", "--instance", FirstInstanceName, "--no-admin-password" },

				// The new verb, with the connection switches every verb that reaches a server takes.
				new string[] { "server", "set-admin-password", "--admin-password", "a password" },
				new string[] { "server", "set-admin-password", "--admin-password", "a password", "--host", "appserver", "--instance", FirstInstanceName }
			};

		[Test]
		public void EveryAcceptedCommandLineParsesWithNoError()
		{
			// Parsed and not invoked: invoking one of these would host a server or change this machine's services, and
			// what the parser makes of the command line is the whole question here.
			Assert.Multiple
			(
				() =>
				{
					foreach (string[] args in _accepted)
					{
						ParseResult parseResult = CommandLine.NewRootCommand().Parse(args);
						Assert.That
						(
							parseResult.Errors,
							Is.Empty,
							String.Format("\"{0}\" was refused: {1}", String.Join(" ", args), Diagnosis(parseResult))
						);
					}
				}
			);
		}

		/// <summary>
		/// The reader both password prompts are read through, over a scripted sequence of key presses: what it answers,
		/// that Backspace takes a character off, that nothing is trimmed, and - the property it exists for - that the
		/// writer it was given carries none of what was typed.
		/// </summary>
		/// <remarks>
		/// Neither prompt is driven end to end anywhere: both need a console, which a test host has not got.
		/// <c>set-admin-password</c>'s refusal above is the guard that keeps it from asking where it cannot, and the
		/// prompts themselves were checked by hand from a console.
		/// </remarks>
		[Test]
		public void TheMaskedReaderAnswersWhatWasTypedAndDrawsNoneOfIt()
		{
			StringWriter drawing = new StringWriter();
			Keys keys = new Keys();
			MaskedReader reader = new MaskedReader(keys, drawing);

			keys.Type("secretX");
			keys.Press(ConsoleKey.Backspace);
			keys.Press(ConsoleKey.Enter);
			Assert.That(reader.ReadSecret("Password: "), Is.EqualTo("secret"));

			// The prompt, and the line break the operator's Enter did not echo. Nothing else: not the characters, not
			// one asterisk each, not a count of them. A prompt that draws what is typed at it is the whole failure this
			// reader exists to prevent, so it is asserted exactly rather than by absence of the text.
			Assert.That(drawing.ToString(), Is.EqualTo("Password: " + Environment.NewLine));

			// Nothing is trimmed and nothing is normalized: a password is the characters it is made of, a leading or
			// trailing space included, and a reader that tidied one would set a password its owner cannot type again.
			keys.Type(" a b ");
			keys.Press(ConsoleKey.Enter);
			Assert.That(reader.ReadSecret(String.Empty), Is.EqualTo(" a b "));
		}

		[Test]
		public void TheListingCarriesTheSettingsOfEveryInstanceAndTheStateOfItsService()
		{
			string directory = TestEnvironment.NewDirectory("CliServerList");
			try
			{
				WriteInstanceList(directory);
				Environment.SetEnvironmentVariable(InstanceManager.InstanceDirectoryVariableName, directory);

				Invocation asText = Invoke("server", "list");
				Assert.That(asText.ExitCode, Is.EqualTo(ExitCode.Success), asText.Diagnosis);
				Assert.That(asText.Error, Is.Empty, asText.Diagnosis);
				Assert.That(asText.Output, Does.Contain(FirstInstanceName), asText.Diagnosis);
				Assert.That(asText.Output, Does.Contain(SecondInstanceName), asText.Diagnosis);
				Assert.That(asText.Output, Does.Contain("18061"), asText.Diagnosis);
				Assert.That(asText.Output, Does.Contain("MSSQLStore"), asText.Diagnosis);
				// Matched rather than contained: "required" is a substring of "not required", so a plain containment
				// assertion would pass even if the field reported the wrong one of the two. The carriage return is
				// matched explicitly because the listing's lines end CRLF and a multiline $ anchors before the newline
				// alone.
				Assert.That(asText.Output, Does.Match("(?m)^  secure connection +required\r?$"), asText.Diagnosis);
				Assert.That(asText.Output, Does.Match("(?m)^  secure listener +not required\r?$"), asText.Diagnosis);
				// The one setting that can carry a password is in neither format, which is what the NOTE at WriteAsText
				// records: a listing is what an operator pastes into a support request.
				Assert.That(asText.Output, Does.Not.Contain(ConnectionStringMarker), asText.Diagnosis);
				// A service name nothing has registered: the state the listing exists to tell apart from a transitional
				// one, which the shipped GetServiceStatus cannot.
				Assert.That(asText.Output, Does.Contain("none"), asText.Diagnosis);

				Invocation asJson = Invoke("server", "list", "--output", "json");
				Assert.That(asJson.ExitCode, Is.EqualTo(ExitCode.Success), asJson.Diagnosis);
				using (JsonDocument document = JsonDocument.Parse(asJson.Output))
				{
					Assert.That(document.RootElement.GetArrayLength(), Is.EqualTo(2), asJson.Diagnosis);

					// Found by name rather than by index: the instance list is a dictionary, so the order it hands its
					// entries back in is not something this fixture should depend on.
					JsonElement first = Entry(document, FirstInstanceName);
					Assert.That(first.GetProperty("portNumber").GetInt32(), Is.EqualTo(18061), asJson.Diagnosis);
					Assert.That(first.GetProperty("shouldListen").GetBoolean(), Is.False, asJson.Diagnosis);
					Assert.That(first.GetProperty("overrideListenerPortNumber").GetInt32(), Is.EqualTo(18060), asJson.Diagnosis);
					Assert.That(first.GetProperty("libraryDirectories").GetString(), Does.Contain("Libraries"), asJson.Diagnosis);
					Assert.That(first.GetProperty("instanceDirectory").GetString(), Is.Not.Null, asJson.Diagnosis);
					Assert.That(first.GetProperty("catalogStoreClassName").GetString(), Does.Contain("MSSQLStore"), asJson.Diagnosis);
					Assert.That(first.GetProperty("requireSecureConnection").GetBoolean(), Is.True, asJson.Diagnosis);
					Assert.That(first.GetProperty("requireSecureListenerConnection").GetBoolean(), Is.True, asJson.Diagnosis);
					Assert.That(first.GetProperty("serviceName").GetString(), Is.EqualTo("Alphora Dataphor (" + FirstInstanceName + ")"), asJson.Diagnosis);
					Assert.That(first.GetProperty("serviceState").GetString(), Is.EqualTo("none"), asJson.Diagnosis);

					// The instance that sets nothing but its name and port: every setting it leaves alone is JSON null
					// rather than an empty string, so a reader can tell "not set" from "set to nothing".
					JsonElement second = Entry(document, SecondInstanceName);
					Assert.That(second.GetProperty("shouldListen").GetBoolean(), Is.True, asJson.Diagnosis);
					Assert.That(second.GetProperty("instanceDirectory").ValueKind, Is.EqualTo(JsonValueKind.Null), asJson.Diagnosis);
					Assert.That(second.GetProperty("catalogStoreClassName").ValueKind, Is.EqualTo(JsonValueKind.Null), asJson.Diagnosis);
					Assert.That(second.GetProperty("requireSecureConnection").GetBoolean(), Is.False, asJson.Diagnosis);
				}

				Assert.That(asJson.Output, Does.Not.Contain(ConnectionStringMarker), asJson.Diagnosis);
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void AnInstanceListThatIsNotThereIsAnEmptyListingAndIsNotCreated()
		{
			// The whole point of reading the list through InstanceManager.InstanceDirectory rather than through
			// LoadConfiguration, which reaches it through GetInstanceDirectory and so creates the folder. A listing is
			// a read: on a clean machine it must answer nothing and leave nothing behind.
			string parent = TestEnvironment.NewDirectory("CliServerListAbsent");
			try
			{
				string absent = Path.Combine(parent, "NoSuchInstanceFolder");
				Environment.SetEnvironmentVariable(InstanceManager.InstanceDirectoryVariableName, absent);

				Invocation listed = Invoke("server", "list");

				Assert.That(listed.ExitCode, Is.EqualTo(ExitCode.Success), listed.Diagnosis);
				Assert.That(listed.Output, Is.Empty, listed.Diagnosis);
				Assert.That(listed.Error, Is.Empty, listed.Diagnosis);
				Assert.That(Directory.Exists(absent), Is.False, "listing the instances created the instance folder; reading the list must not create anything");
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(parent);
			}
		}

		/// <summary>Writes an instance list of this run's own: one instance that sets everything, one that sets almost nothing.</summary>
		private static void WriteInstanceList(string directory)
		{
			InstanceConfiguration configuration = new InstanceConfiguration();

			ServerConfiguration configured = new ServerConfiguration();
			configured.Name = FirstInstanceName;
			configured.PortNumber = 18061;
			configured.ShouldListen = false;
			configured.OverrideListenerPortNumber = 18060;
			// Paths that exist nowhere: nothing here starts a server, and a listing must not touch what it reports.
			configured.LibraryDirectories = Path.Combine(directory, "Libraries") + ";" + Path.Combine(directory, "MoreLibraries");
			configured.InstanceDirectory = Path.Combine(directory, "Instance");
			configured.CatalogStoreClassName = "Alphora.Dataphor.DAE.Store.MSSQL.MSSQLStore,Alphora.Dataphor.DAE.MSSQL";
			configured.CatalogStoreConnectionString = "Data Source=NoSuchHost;Password=" + ConnectionStringMarker;
			// Set here and false on the other instance, which is the difference the listing cases read. Nothing here starts
			// a server - an instance carrying one of these and serving unencrypted connections would refuse to start - and a
			// listing is how an operator finds which instances carry one.
			configured.RequireSecureConnection = true;
			configured.RequireSecureListenerConnection = true;
			configuration.Instances.Add(configured);

			ServerConfiguration bare = new ServerConfiguration();
			bare.Name = SecondInstanceName;
			bare.PortNumber = 18062;
			configuration.Instances.Add(bare);

			configuration.Save(Path.Combine(directory, InstanceManager.InstanceConfigurationFileName));
		}

		private static JsonElement Entry(JsonDocument document, string instanceName)
		{
			foreach (JsonElement entry in document.RootElement.EnumerateArray())
				if (entry.GetProperty("name").GetString() == instanceName)
					return entry;

			Assert.Fail(String.Format("the listing has no entry named {0}", instanceName));
			return default(JsonElement);
		}

		/// <summary>What one run of the program produced.</summary>
		private sealed class Invocation
		{
			public int ExitCode;
			public string Output;
			public string Error;
			public string CommandLine;

			/// <summary>What to put in a failing assertion: the command line, and both streams.</summary>
			public string Diagnosis
			{
				get { return String.Format("dataphor {0}\r\nexit code {1}\r\nstandard output:\r\n{2}\r\nstandard error:\r\n{3}", CommandLine, ExitCode, Output, Error); }
			}
		}

		/// <summary>
		/// Runs the program's entry point with the parser's output streams supplied, so that the exit code under test is
		/// the one an operator's script sees and nothing has to redirect the console.
		/// </summary>
		private static Invocation Invoke(params string[] args)
		{
			StringWriter output = new StringWriter();
			StringWriter error = new StringWriter();

			Invocation result = new Invocation();
			result.CommandLine = String.Join(" ", args);
			result.ExitCode = Program.Run(args, NewConfiguration(output, error));
			result.Output = output.ToString();
			result.Error = error.ToString();
			return result;
		}

		private static InvocationConfiguration NewConfiguration(TextWriter output, TextWriter error)
		{
			InvocationConfiguration result = new InvocationConfiguration();
			result.Output = output;
			result.Error = error;
			return result;
		}

		/// <summary>A sequence of key presses for <see cref="MaskedReader"/> to read, in the order they were added.</summary>
		/// <remarks>
		/// The same shape as the one <c>CliReplTest</c> drives <c>LineReader</c> with, which is where the key source
		/// seam comes from; it is small enough that a fixture holds its own rather than the two sharing one.
		/// </remarks>
		private sealed class Keys : IKeySource
		{
			private readonly Queue<ConsoleKeyInfo> _keys = new Queue<ConsoleKeyInfo>();

			public void Type(string text)
			{
				foreach (char character in text)
					_keys.Enqueue(new ConsoleKeyInfo(character, ConsoleKey.NoName, false, false, false));
			}

			public void Press(ConsoleKey key)
			{
				_keys.Enqueue(new ConsoleKeyInfo('\0', key, false, false, false));
			}

			public ConsoleKeyInfo ReadKey()
			{
				// A reader that asks for a key the case did not supply is a bug in the reader, not an end of input:
				// reported here rather than left to hang or to return a key nobody pressed.
				if (_keys.Count == 0)
					throw new InvalidOperationException("the reader asked for a key press the case did not supply");
				return _keys.Dequeue();
			}
		}

		private static string Diagnosis(ParseResult parseResult)
		{
			string[] messages = new string[parseResult.Errors.Count];
			for (int index = 0; index < messages.Length; index++)
				messages[index] = parseResult.Errors[index].Message;
			return String.Join("; ", messages);
		}
	}
}
