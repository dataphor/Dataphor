/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.CommandLine;
using System.CommandLine.Parsing;
using System.Data.Common;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

using Alphora.Dataphor.DAE;
using Alphora.Dataphor.DAE.Client;
using Alphora.Dataphor.DAE.Debug;
using Alphora.Dataphor.DAE.Runtime;
using Alphora.Dataphor.DAE.Runtime.Data;
using Alphora.Dataphor.DAE.Server;

// The engine class itself. Spelled through an alias for the reason ConnectionOptions records: the simple name Server
// resolves to the namespace here, while every other file in the product reads Server.Server as namespace-then-type.
using EmbeddedEngine = Alphora.Dataphor.DAE.Server.Server;

namespace Alphora.Dataphor.Cli
{
	/// <summary>
	/// <c>dataphor catalog rebuild</c>, <c>export</c> and <c>verify</c>: the three verbs that make this product's
	/// upgrade path - a deployment rebuilds its catalog from its own scripts rather than migrating one - scriptable from
	/// a command line.
	/// </summary>
	/// <remarks>
	/// <para>
	/// No mechanism is added here. <c>export</c> evaluates one of the three script operators the engine already ships
	/// (<c>ScriptCatalog</c>, <c>ScriptLibrary</c>, <c>ScriptServerState</c>), <c>verify</c> evaluates <c>Script</c> once
	/// per catalog object, and <c>rebuild</c> evaluates <c>RegisterLibrary</c> and then runs each script through the same
	/// <see cref="ScriptExecutionUtility"/> path <c>dataphor d4 run</c> uses. Everything these verbs do, an operator can
	/// also do by hand in Dataphoria; what they add is that a deployment can do it from a script.
	/// </para>
	/// <para>
	/// Every verb takes the shared <see cref="ConnectionOptions"/>, so each runs against a server that is already
	/// running or against an engine started inside this process.
	/// </para>
	/// </remarks>
	internal static class CatalogCommands
	{
		public static Command NewCommand()
		{
			Command result =
				new Command
				(
					"catalog",
					"Rebuild an instance's catalog from an application's scripts, write parts of a catalog out as a"
						+ " script, and check that every object a catalog holds can still be loaded."
				);
			result.Subcommands.Add(NewRebuildCommand());
			result.Subcommands.Add(NewExportCommand());
			result.Subcommands.Add(NewVerifyCommand());
			return result;
		}

		#region export

		/// <summary>The three selections <c>export</c> chooses between, each one operator the engine already ships.</summary>
		/// <remarks>
		/// What <c>ScriptCatalog()</c> emits was measured 2026-11-30, because the 3.x reference page for it says it
		/// "returns a D4 script that would create the entire catalog" and it does not: it emits a
		/// <c>LoadLibrary(...)</c> statement for each loaded library and then the System library's own non-system
		/// objects, of which a catalog has none. That is coherent rather than broken - registering a library runs its
		/// own <c>Register.d4</c>, which creates its objects, so restating them would create everything twice - but it
		/// means the default selection does not carry the objects an application's own scripts created outside any
		/// library's registration. <c>ScriptLibrary</c> is what carries those, <c>General</c> included, and the help
		/// text and the user's guide say so rather than repeating the reference page's claim.
		/// </remarks>
		private const string ScriptCatalogExpression = "ScriptCatalog()";
		private const string ScriptServerStateExpression = "ScriptServerState()";
		private const string ScriptLibraryExpressionFormat = "ScriptLibrary('{0}')";

		/// <summary>What --include-secrets evaluates instead: the same script with each recoverable secret in the clear.</summary>
		/// <remarks>
		/// A second overload of the same operator rather than a second operator, and granted to no role as the first one is. What
		/// it changes is the device-user statements: the sealed form only replays on the instance that sealed it, so a rebuild on
		/// another machine needs the password itself. Server.ScriptServerState records what the switch does not cover.
		/// </remarks>
		private const string ScriptServerStateWithSecretsExpression = "ScriptServerState(true)";

		/// <summary>The statement a device user takes in a script written with --include-secrets, which is how one is recognized.</summary>
		/// <remarks>
		/// So that the warning reports what the switch actually put in the clear rather than that it was asked for: a server with no
		/// device user writes the same script with the switch as without it, and a warning that a credential had been written
		/// would be false. The sealed form calls a different operator, for the reason Server.DeviceUserStatement records, and its
		/// name begins with this one's - the opening parenthesis is what tells the two apart.
		/// </remarks>
		private const string PlainDeviceUserStatement = "CreateDeviceUser(";

		private static Command NewExportCommand()
		{
			Option<string> library =
				new Option<string>("--library")
				{
					Description =
						"Write this registered library's objects as they are now, instead of the library loads. This is"
							+ " the selection that carries the tables, views, roles and operators an application's own"
							+ " scripts created, which for a rebuilt catalog are usually in " + Engine.GeneralLibraryName + "."
				};
			Option<bool> serverState =
				new Option<bool>("--server-state")
				{
					Description =
						"Write the server's own state instead of the catalog: its settings, its device settings, and its"
							+ " users, roles, rights and device users."
				};
			// NOTE: accepted tradeoff - the secrets this switch includes are written in the clear, rather than sealed to a passphrase
			// the operator supplies on export and again on import. The passphrase is the better artifact and was declined for now as
			// the worse thing to ship: it needs a prompt at both ends, a key-derivation format of its own and an answer for an
			// unattended rebuild, and the plain form is not a new exposure - a state script already carried every back-end credential
			// in a form the product itself would accept. Revisit when a release wants a transportable encrypted export; it can be
			// added over this switch without changing what it means.
			Option<bool> includeSecrets =
				new Option<bool>("--include-secrets")
				{
					Description =
						"Write the back-end passwords this server can recover in the clear, instead of in the form its own key sealed"
							+ " them into. This is what a rebuild on a *different* machine needs, a sealed value being refused by any"
							+ " other instance; a rebuild of this instance in place needs nothing of the sort. It applies to --server-state"
							+ " only, and only to a device user's password: an account's own is a one-way hash, which cannot be put in the"
							+ " clear and does not need to be because it already replays anywhere, and a device's own password is in the"
							+ " script with or without this switch. A server link user's password is in the catalog script rather than this"
							+ " one and is not covered either; recreate the link user with CreateServerLinkUser on the machine being rebuilt"
							+ " onto. The script this writes holds working credentials for the back ends this server federates - protect it"
							+ " accordingly."
				};
			Option<string> outputFile =
				new Option<string>("--output-file")
				{
					Description =
						"Write the script to this file instead of to standard output. A directory that does not exist is"
							+ " created and a file that does exist is replaced, both without asking - this verb is for"
							+ " scripts."
				};
			Option<string> output = NewRefusedOutputOption("export", "one D4 script");
			ConnectionOptions connection = new ConnectionOptions();

			Command result =
				new Command
				(
					"export",
					"Write part of a catalog as a D4 script, in the form \"dataphor catalog rebuild\" runs. With no"
						+ " selection it writes a LoadLibrary statement for each library the server has registered,"
						+ " which is what recreates a catalog whose objects all come from libraries - registering a"
						+ " library runs its own Register.d4 - and which says nothing about the objects created outside"
						+ " any library's registration. Those are what --library writes. It takes no --output, because"
						+ " its result is one D4 script rather than a table."
				);
			result.Options.Add(library);
			result.Options.Add(serverState);
			result.Options.Add(includeSecrets);
			result.Options.Add(outputFile);
			result.Options.Add(output);
			connection.AddTo(result);
			result.Validators.Add(delegate(CommandResult commandResult) { ValidateExportSelection(commandResult, library, serverState, includeSecrets, outputFile); });
			result.SetAction(delegate(ParseResult parseResult) { return Export(parseResult, connection, library, serverState, includeSecrets, outputFile); });
			return result;
		}

		/// <summary>At most one of the three selections, --include-secrets only with the one it applies to, and neither switch given as nothing.</summary>
		/// <remarks>
		/// An empty value is refused for the reason an unregistered library is refused below: a deployment that wrote
		/// <c>--library "%APP_LIBRARY%"</c> with that variable unset would otherwise get the library loads, exit 0, and
		/// carry a file forward as its application's catalog that names none of its objects (measured 2026-11-30, before
		/// this was refused). A switch given nothing is a command line that lost its value, not a request for the
		/// default.
		/// </remarks>
		private static void ValidateExportSelection(CommandResult result, Option<string> library, Option<bool> serverState, Option<bool> includeSecrets, Option<string> outputFile)
		{
			if ((result.GetResult(library) != null) && (result.GetResult(serverState) != null))
				result.AddError("--library writes one library's objects and --server-state writes the server's own state; these are two different scripts, so give one of them, or neither for the library loads.");

			// Refused rather than quietly doing nothing: the switch names a secret, and a deployment that asked for one and was
			// handed a script without it would find that out on the machine it was rebuilding onto.
			if (result.GetValue(includeSecrets) && !result.GetValue(serverState))
				result.AddError("--include-secrets applies to --server-state, which is the selection that writes the device users whose passwords it puts in the clear; give both, or leave --include-secrets out.");

			if ((result.GetResult(library) != null) && String.IsNullOrEmpty(result.GetValue(library)))
				result.AddError("--library was given no library name. Name the library whose objects to write, or leave --library out to write the library loads.");

			if ((result.GetResult(outputFile) != null) && String.IsNullOrEmpty(result.GetValue(outputFile)))
				result.AddError("--output-file was given no path. Name the file to write, or leave --output-file out to write the script to standard output.");
		}

		private static int Export(ParseResult parseResult, ConnectionOptions connection, Option<string> library, Option<bool> serverState, Option<bool> includeSecrets, Option<string> outputFile)
		{
			TextWriter output = parseResult.InvocationConfiguration.Output;
			TextWriter error = parseResult.InvocationConfiguration.Error;
			try
			{
				string expression = ScriptCatalogExpression;
				string libraryName = parseResult.GetValue(library);
				if (!String.IsNullOrEmpty(libraryName))
					expression = String.Format(ScriptLibraryExpressionFormat, Quoted(libraryName));
				else if (parseResult.GetValue(serverState))
					expression = parseResult.GetValue(includeSecrets) ? ScriptServerStateWithSecretsExpression : ScriptServerStateExpression;

				// Null where there is nothing to write, which the server's answer never is: EvaluateString turns a nil into
				// an empty string.
				string script =
					connection.OnASession
					(
						parseResult,
						session =>
						{
							// ScriptLibrary of a library the server has not registered does not raise: it emits the objects of
							// the named library, and a library that is not loaded has none, so it answers with an empty script
							// (measured 2026-11-30). An export that wrote an empty file and exited 0 is exactly the silent
							// success this verb must not have - a deployment would carry that file forward as its
							// application's catalog.
							if (!String.IsNullOrEmpty(libraryName) && !IsLoaded(session, libraryName))
							{
								error.WriteLine
								(
									String.Format
									(
										"Library \"{0}\" is not registered on this server, so there is nothing to write. {1}",
										libraryName,
										IsAvailable(session, libraryName)
											? String.Format("The server has it available; register it first, with \"dataphor catalog rebuild --register {0}\".", libraryName)
											: "The server has no library of that name either; \"dataphor d4 eval Libraries\" lists the ones it has available."
									)
								);
								return null;
							}

							return EvaluateString(session, expression);
						}
					);
				if (script == null)
					return ExitCode.Failure;

				string path = parseResult.GetValue(outputFile);
				int exitCode;
				string destination;
				if (String.IsNullOrEmpty(path))
				{
					// Write rather than WriteLine, and nothing added or trimmed: the script is a file a person will read
					// in Dataphoria and feed back to "catalog rebuild", so what reaches the stream is exactly what the
					// server emitted, carriage-return/line-feed pairs and all.
					output.Write(script);
					exitCode = ExitCode.Success;
					destination = "standard output";
				}
				else
				{
					exitCode = WriteScriptFile(path, script, output);
					destination = String.Format("\"{0}\"", Path.GetFullPath(path));
				}

				if (parseResult.GetValue(includeSecrets))
					ReportIncludedSecrets(script, destination, error);

				return exitCode;
			}
			catch (Exception exception)
			{
				return Failure.Report(error, exception);
			}
		}

		/// <summary>What --include-secrets says, on standard error, about the script it has just written.</summary>
		/// <remarks>
		/// Standard error and not the script. With no --output-file the script <em>is</em> standard output, and a warning written
		/// into the D4 would be a comment nobody reads that had changed the file's bytes as well - the one thing
		/// <see cref="WriteScriptFile"/> exists to avoid. It names the destination because that is the file the operator now has to
		/// protect.
		/// </remarks>
		private static void ReportIncludedSecrets(string script, string destination, TextWriter error)
		{
			if (script.Contains(PlainDeviceUserStatement))
				error.WriteLine
				(
					String.Format
					(
						"WARNING: --include-secrets wrote every device user's back-end password to {0} in readable form. Treat that"
							+ " script as a credential: anybody who can read it can log in to the back ends this server federates.",
						destination
					)
				);
			else
				error.WriteLine("--include-secrets put nothing in the clear: this server has no device user. The script is the one --server-state writes without it.");
		}

		/// <summary>Writes the emitted script to <paramref name="path"/> and says what it did to the file system.</summary>
		/// <remarks>
		/// UTF-8 with no byte-order mark and the emitter's own line endings left alone, so that the file round-trips: a
		/// script file is read with a plain <see cref="StreamReader"/> here, in <c>dataphor d4 run</c> and in
		/// <c>D4Runner.exe</c>, and that reader takes a file with no mark as UTF-8. <see cref="File.WriteAllText(string,string,Encoding)"/>
		/// translates no line endings, so the carriage-return/line-feed pairs <c>D4TextEmitter</c> wrote survive.
		/// </remarks>
		private static int WriteScriptFile(string path, string script, TextWriter output)
		{
			string fullPath = Path.GetFullPath(path);
			string directory = Path.GetDirectoryName(fullPath);
			if (!String.IsNullOrEmpty(directory) && !Directory.Exists(directory))
			{
				Directory.CreateDirectory(directory);
				output.WriteLine(String.Format("Created the directory \"{0}\".", directory));
			}

			bool replaced = File.Exists(fullPath);
			File.WriteAllText(fullPath, script, new UTF8Encoding(false));

			output.WriteLine
			(
				String.Format
				(
					"{0} {1} characters of D4 to \"{2}\".",
					replaced ? "Replaced the file that was there, writing" : "Wrote",
					script.Length,
					fullPath
				)
			);
			return ExitCode.Success;
		}

		#endregion

		#region verify

		/// <summary>
		/// The objects <c>verify</c> asks for, in object-identifier order: every catalog object that is not a session or
		/// application-transaction object.
		/// </summary>
		/// <remarks>
		/// <para>
		/// Measured against a bare in-process engine on 2026-11-30. <c>Objects</c> holds 1,704 rows and
		/// <c>CatalogObjects</c> 1,251 of them; the 453 difference is the objects that belong to another object - 238
		/// table-variable columns, 79 properties, 70 keys, 52 representations, 3 orders, and the defaults, constraints
		/// and event handlers. Such a row's <c>Name</c> is the bare name of a part (a column row reads <c>ID</c>), and
		/// <c>Script</c> of one raises <em>Unknown identifier "ID"</em> - so walking <c>Objects</c> would report 453
		/// failures that are not failures. <c>Script(Name)</c> succeeds on all 1,251 <c>CatalogObjects</c> rows of a bare
		/// catalog, which is what <c>CliCatalogCommandTest.VerifyOfABareEngineWalksEveryCatalogObjectAndFindsNoFailure</c>
		/// pins.
		/// </para>
		/// <para>
		/// Session and application-transaction objects are left out because they are not this session's. A session object
		/// <em>is</em> a catalog object: a <c>create session table</c> added a row to <c>CatalogObjects</c> (1,252),
		/// under a generated name of the form <c>Object_&lt;guid&gt;</c>. That name resolves only from the session that
		/// made it, so another session's session object would be reported as a failure when nothing is wrong with it.
		/// </para>
		/// </remarks>
		private const string ObjectsToVerifyExpression =
			"(((CatalogObjects join (Objects over { ID, IsSessionObject, IsATObject }))"
				+ " where not IsSessionObject and not IsATObject)"
				+ " over { ID, Name, Library_Name }) order by { ID }";

		/// <summary>
		/// What is asked of each object. <c>Length</c> wraps the call so that what crosses the wire is the emitted
		/// script's length rather than the script: the emitting still happens on the server, which is the whole point,
		/// and a verify of a deployed catalog over a network does not carry thousands of scripts back to be dropped.
		/// </summary>
		private const string VerifyObjectExpressionFormat = "Length(Script('{0}'))";

		/// <summary>How often the readable format says how far it has got. Nothing is printed for a catalog smaller than this.</summary>
		private const int VerifyProgressInterval = 250;

		private static Command NewVerifyCommand()
		{
			Option<string> output =
				new Option<string>("--output")
				{
					Description =
						"How to write the report: " + ScriptResultWriter.TextFormatName + " (the default) for a person to"
							+ " read, or " + ScriptResultWriter.JsonFormatName + " for one JSON object on standard output"
							+ " and nothing else on standard output."
				};
			output.AcceptOnlyFromAmong(ScriptResultWriter.TextFormatName, ScriptResultWriter.JsonFormatName);
			ConnectionOptions connection = new ConnectionOptions();

			Command result =
				new Command
				(
					"verify",
					"Ask the server for every object in its catalog, so that one that cannot be loaded is found now"
						+ " rather than when a user opens a form. Exits 0 when every object loaded and 1 when any did"
						+ " not. Run it as an administrator: the engine's rights checks apply, so an account that may"
						+ " not read part of the catalog reports those objects as failures."
				);
			result.Options.Add(output);
			connection.AddTo(result);
			result.SetAction(delegate(ParseResult parseResult) { return Verify(parseResult, connection, output); });
			return result;
		}

		/// <summary>One object to ask for, and the error it answered with where it could not be loaded.</summary>
		private sealed class CatalogObjectEntry
		{
			public int ID;
			public string Name;
			public string Library;
			public string Message;
		}

		// NOTE: ScriptCatalog() would also force every object loaded, in one call, and it is the first thing to reach
		// for. It is the wrong shape for this verb: it stops at the first object it cannot emit and tells an operator one
		// name, where a verify pass is run precisely to get the list of them. So this walks the objects instead and
		// collects every failure.
		// NOTE: one prepare and evaluate per object; if verify becomes slow on a real catalog, a single ScriptCatalog()
		// pass is the fast path that gives one failure instead of a list.
		private static int Verify(ParseResult parseResult, ConnectionOptions connection, Option<string> output)
		{
			TextWriter writer = parseResult.InvocationConfiguration.Output;
			TextWriter error = parseResult.InvocationConfiguration.Error;
			bool asJson = parseResult.GetValue(output) == ScriptResultWriter.JsonFormatName;

			try
			{
				List<CatalogObjectEntry> failures = new List<CatalogObjectEntry>();
				int objectsChecked = 0;
				// Started inside the connection rather than around it: what the report says is how long the walk took, and an
				// engine that --in-process starts in this process costs seconds of its own before the walk begins.
				Stopwatch timer = null;
				connection.OnASession
				(
					parseResult,
					session =>
					{
						timer = Stopwatch.StartNew();
						objectsChecked = Walk(session, failures, asJson ? null : writer);
						timer.Stop();
					}
				);

				if (asJson)
					writer.WriteLine(Serialize(objectsChecked, timer.Elapsed, failures));
				else
					WriteVerifyReport(writer, objectsChecked, timer.Elapsed, failures);

				return failures.Count == 0 ? ExitCode.Success : ExitCode.Failure;
			}
			catch (Exception exception)
			{
				// A failure of the walk itself rather than of an object: the connection, or the query over the system
				// tables. Standard output then carries nothing, which the machine-readable format documents.
				return Failure.Report(error, exception);
			}
		}

		/// <summary>Asks for every object and collects the ones that could not be loaded.</summary>
		/// <param name="progress">Where to report how far the walk has got, or null for no progress at all.</param>
		/// <returns>How many objects were asked for.</returns>
		/// <remarks>
		/// The names are read into a list before any of them is scripted, rather than scripted as the cursor is read:
		/// scripting an object loads it, which writes to the catalog's own caches, and a cursor held open over the
		/// catalog tables across all of that is a lock held for the length of the walk. The list is one row of three
		/// small columns per object, so a catalog of tens of thousands of objects still costs a few megabytes, where
		/// holding the emitted scripts would cost whatever the catalog itself is worth.
		/// </remarks>
		private static int Walk(IServerSession session, List<CatalogObjectEntry> failures, TextWriter progress)
		{
			return OnAProcess(session, delegate(IServerProcess process) { return WalkOn(process, failures, progress); });
		}

		private static int WalkOn(IServerProcess process, List<CatalogObjectEntry> failures, TextWriter progress)
		{
			List<CatalogObjectEntry> objects = ReadObjects(process);
			for (int index = 0; index < objects.Count; index++)
			{
				CatalogObjectEntry current = objects[index];
				try
				{
					// Evaluated and dropped. One process for the whole walk, because each Evaluate is its own prepare
					// and execute - its own batch - and no transaction is open, so an object that raises leaves
					// nothing behind on the process.
					Discard(process.Evaluate(String.Format(VerifyObjectExpressionFormat, Quoted(current.Name)), null));
				}
				catch (Exception exception)
				{
					current.Message = Failure.Describe(exception);
					failures.Add(current);
				}

				if ((progress != null) && (((index + 1) % VerifyProgressInterval) == 0) && ((index + 1) < objects.Count))
					progress.WriteLine(String.Format("Checked {0} of {1} objects.", index + 1, objects.Count));
			}
			return objects.Count;
		}

		/// <summary>The identifier, name and library of every object to ask for.</summary>
		private static List<CatalogObjectEntry> ReadObjects(IServerProcess process)
		{
			List<CatalogObjectEntry> result = new List<CatalogObjectEntry>();
			IServerCursor cursor = process.OpenCursor(ObjectsToVerifyExpression, null);
			try
			{
				while (cursor.Next())
					using (IRow row = cursor.Select())
					{
						CatalogObjectEntry entry = new CatalogObjectEntry();
						entry.ID = (int)row["ID"];
						entry.Name = (string)row["Name"];
						entry.Library = (string)row["Library_Name"];
						result.Add(entry);
					}
			}
			finally
			{
				process.CloseCursor(cursor);
			}
			return result;
		}

		private static void WriteVerifyReport(TextWriter writer, int objectsChecked, TimeSpan elapsed, List<CatalogObjectEntry> failures)
		{
			foreach (CatalogObjectEntry failure in failures)
			{
				writer.WriteLine();
				writer.WriteLine(String.Format("{0} (library {1}, object {2})", failure.Name, failure.Library, failure.ID));
				foreach (string line in failure.Message.Split('\n'))
					writer.WriteLine("  " + line.TrimEnd('\r'));
			}

			if (failures.Count > 0)
				writer.WriteLine();
			writer.WriteLine
			(
				String.Format
				(
					"Checked {0} objects in {1} ms: {2}.",
					objectsChecked,
					(long)elapsed.TotalMilliseconds,
					failures.Count == 0 ? "every one loaded" : String.Format("{0} could not be loaded", failures.Count)
				)
			);
		}

		/// <summary>The report as one JSON object, written with a JSON writer so that the shape is stated here.</summary>
		private static string Serialize(int objectsChecked, TimeSpan elapsed, List<CatalogObjectEntry> failures)
		{
			using (MemoryStream stream = new MemoryStream())
			{
				using (Utf8JsonWriter writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false }))
				{
					writer.WriteStartObject();
					writer.WriteBoolean("succeeded", failures.Count == 0);
					writer.WriteNumber("objectsChecked", objectsChecked);
					writer.WriteNumber("elapsedMilliseconds", Math.Round(elapsed.TotalMilliseconds, 1));
					writer.WriteNumber("failureCount", failures.Count);
					writer.WriteStartArray("failures");
					foreach (CatalogObjectEntry failure in failures)
					{
						writer.WriteStartObject();
						writer.WriteNumber("id", failure.ID);
						writer.WriteString("name", failure.Name ?? String.Empty);
						writer.WriteString("library", failure.Library ?? String.Empty);
						writer.WriteString("message", failure.Message ?? String.Empty);
						writer.WriteEndObject();
					}
					writer.WriteEndArray();
					writer.WriteEndObject();
				}
				return Encoding.UTF8.GetString(stream.ToArray());
			}
		}

		#endregion

		#region rebuild

		private static Command NewRebuildCommand()
		{
			Option<string[]> script =
				new Option<string[]>("--script")
				{
					Description = "A D4 script file to run. Repeatable; the files are run in the order given."
				};
			Option<string[]> register =
				new Option<string[]>("--register")
				{
					Description =
						"A library to register before the scripts run. Repeatable, in the order given. The engine"
							+ " registers a library's requisites for it, so naming the application's top library is"
							+ " normally enough. A library that is already registered is reported as a step that did"
							+ " nothing."
				};
			Option<bool> fresh =
				new Option<bool>("--fresh")
				{
					Description =
						"Delete the instance's existing catalog store before starting the engine. THIS DESTROYS THE"
							+ " CATALOG, including every user, role, right and device user in it. Needs --in-process, and"
							+ " needs --yes where this program's standard input is not a console. Only for an instance"
							+ " whose catalog is a file, which is the default SQLite store."
				};
			Option<bool> yes =
				new Option<bool>("--yes")
				{
					Description = "Answer yes to the confirmation --fresh asks for."
				};
			Option<bool> stopOnError =
				new Option<bool>("--stop-on-error")
				{
					Description =
						"Stop at the first script that fails. The default runs every script and then exits 1 if any of"
							+ " them failed, because a rebuild script set is usually independent enough that an operator"
							+ " wants the whole list of failures."
				};
			ConnectionOptions connection = new ConnectionOptions();

			Command result =
				new Command
				(
					"rebuild",
					"Register the libraries an application needs and run its own scripts against an instance's catalog,"
						+ " in the order given. With --fresh the catalog is emptied first, which is what makes this the"
						+ " command a deployment rebuilds a catalog with. Clients must reconnect afterwards: a rebuilt"
						+ " catalog numbers its objects again from the beginning, and a client holding a cached catalog"
						+ " across the rebuild would read the new one wrongly."
				);
			result.Options.Add(script);
			result.Options.Add(register);
			result.Options.Add(fresh);
			result.Options.Add(yes);
			result.Options.Add(stopOnError);
			connection.AddTo(result);
			result.Validators.Add(delegate(CommandResult commandResult) { ValidateRebuild(commandResult, connection, script, register, fresh, yes); });
			result.SetAction(delegate(ParseResult parseResult) { return Rebuild(parseResult, connection, script, register, fresh, yes, stopOnError); });
			return result;
		}

		/// <summary>Refuses a rebuild that could not do what it says, before anything is deleted or registered.</summary>
		private static void ValidateRebuild
		(
			CommandResult result,
			ConnectionOptions connection,
			Option<string[]> script,
			Option<string[]> register,
			Option<bool> fresh,
			Option<bool> yes
		)
		{
			bool freshGiven = result.GetValue(fresh);
			if (freshGiven && !result.GetValue(connection.InProcess))
				result.AddError("--fresh deletes a catalog store file on this machine, which only makes sense for an engine this program starts itself. Add --in-process, or stop the server that is running on the instance and run the rebuild with --in-process.");

			if (!freshGiven && (result.GetResult(yes) != null))
				result.AddError("--yes answers the confirmation that --fresh asks for, and nothing else here asks for one. Add --fresh, or drop --yes.");

			if (!freshGiven && (result.GetResult(script) == null) && (result.GetResult(register) == null))
				result.AddError("A rebuild with no --fresh, no --register and no --script would do nothing. Give at least one of them.");
		}

		/// <summary>One of the <c>--script</c> files, read before anything is changed.</summary>
		private sealed class RebuildScript
		{
			public string Path;
			public string Text;
		}

		private static int Rebuild
		(
			ParseResult parseResult,
			ConnectionOptions connection,
			Option<string[]> script,
			Option<string[]> register,
			Option<bool> fresh,
			Option<bool> yes,
			Option<bool> stopOnError
		)
		{
			TextWriter output = parseResult.InvocationConfiguration.Output;
			TextWriter error = parseResult.InvocationConfiguration.Error;

			List<RebuildScript> scripts;
			try
			{
				// Every file is read before anything else happens - before --fresh deletes a catalog and before a library
				// is registered. A rebuild that empties a catalog and then stops at a file it cannot open leaves the
				// instance worse off than it started, and a file that is not there is nearly always a mistyped command
				// line. An empty file is not an error: it is a script with no batches, and a success.
				scripts = ReadScripts(parseResult.GetValue(script));
			}
			catch (Exception exception)
			{
				return Failure.Report(error, exception);
			}

			if (parseResult.GetValue(fresh))
			{
				int code = EmptyTheCatalog(parseResult, connection, parseResult.GetValue(yes), output, error);
				if (code != ExitCode.Success)
					return code;
			}

			string[] libraries = parseResult.GetValue(register) ?? new string[0];

			// --fresh on its own, which has happened by here: there is nothing to connect for, so no engine is started and
			// the instance is left with an empty catalog directory for the next rebuild to fill.
			if ((libraries.Length == 0) && (scripts.Count == 0))
				return ExitCode.Success;

			int scriptsRun = 0;
			int failedScripts = 0;
			bool stopped = false;
			try
			{
				// An exit code where the run ended early, and null where it went on to the scripts and the summary below.
				int? exit =
					connection.OnASession
					(
						parseResult,
						session =>
						{
							// Read before the first registration and put back after the last one; see
							// RestoreTheCurrentLibrary. Only where there is a script to run, because with none there is nothing
							// the current library can affect: the session is closed as soon as the registrations are done.
							string libraryForTheScripts = ((libraries.Length > 0) && (scripts.Count > 0)) ? CurrentLibraryOf(session) : null;

							for (int index = 0; index < libraries.Length; index++)
								// A registration that failed stops the run whether --stop-on-error was given or not, where a
								// script that failed stops it only with that switch. The difference is independence: a rebuild
								// script set is usually independent enough that an operator wants the whole list of failures,
								// where a script set missing a library it needs is not independent of anything and would give
								// a list of failures that all say the same thing.
								if (!Register(session, libraries[index], connection, parseResult, output, error))
								{
									output.WriteLine(String.Format("Rebuild failed: {0} of {1} libraries were registered and no script was run.", index, libraries.Length));
									return (int?)ExitCode.Failure;
								}

							RestoreTheCurrentLibrary(session, libraryForTheScripts, output);

							foreach (RebuildScript current in scripts)
							{
								scriptsRun++;
								if (!RunScript(session, current, output, error))
								{
									failedScripts++;
									if (parseResult.GetValue(stopOnError))
									{
										stopped = true;
										break;
									}
								}
							}
							return null;
						}
					);
				if (exit.HasValue)
					return exit.Value;
			}
			catch (Exception exception)
			{
				return Failure.Report(error, exception);
			}

			if (failedScripts == 0)
			{
				output.WriteLine(String.Format("Rebuild finished: {0} libraries registered, {1} scripts ran.", libraries.Length, scripts.Count));
				return ExitCode.Success;
			}

			// How many ran as well as how many failed, because with --stop-on-error the ones after the failure did not
			// run at all and an operator reading "1 of 3 failed" would otherwise think the other two were fine.
			output.WriteLine
			(
				String.Format
				(
					"Rebuild failed: {0} libraries registered, {1} of {2} scripts ran, {3} failed{4}.",
					libraries.Length,
					scriptsRun,
					scripts.Count,
					failedScripts,
					stopped ? "; --stop-on-error stopped the run there" : String.Empty
				)
			);
			return ExitCode.Failure;
		}

		/// <summary>Reads every <c>--script</c> file, or raises naming the first one it could not read.</summary>
		/// <remarks>
		/// A plain <see cref="StreamReader"/>, as <c>dataphor d4 run</c> and <c>D4Runner.exe</c> read one: it detects a
		/// byte-order mark and UTF-16, so a file that works with either of those works here.
		/// </remarks>
		private static List<RebuildScript> ReadScripts(string[] fileNames)
		{
			List<RebuildScript> result = new List<RebuildScript>();
			if (fileNames == null)
				return result;

			foreach (string fileName in fileNames)
			{
				RebuildScript current = new RebuildScript();
				current.Path = Path.GetFullPath(fileName);
				try
				{
					using (StreamReader reader = new StreamReader(current.Path))
						current.Text = reader.ReadToEnd();
				}
				catch (Exception exception)
				{
					throw new InvalidOperationException(String.Format("The script file \"{0}\" could not be read, so nothing was registered and nothing was run.", current.Path), exception);
				}
				result.Add(current);
			}
			return result;
		}

		/// <summary>Registers one library, or reports that it was already registered and did nothing.</summary>
		/// <returns>True where the library is registered when this returns.</returns>
		private static bool Register(IServerSession session, string library, ConnectionOptions connection, ParseResult parseResult, TextWriter output, TextWriter error)
		{
			try
			{
				// Asked before registering, for the report rather than for correctness: SystemRegisterLibraryNode does
				// nothing for a library that is already loaded, so a second RegisterLibrary is not an error (measured
				// 2026-11-30). What an operator re-running a rebuild needs to see is which steps did nothing.
				if (IsLoaded(session, library))
				{
					output.WriteLine(String.Format("Library \"{0}\" was already registered; nothing was done.", library));
					return true;
				}

				Stopwatch timer = Stopwatch.StartNew();
				Execute(session, String.Format("RegisterLibrary('{0}');", Quoted(library)));
				timer.Stop();
				output.WriteLine(String.Format("Registered library \"{0}\" ({1} ms).", library, (long)timer.Elapsed.TotalMilliseconds));
				return true;
			}
			catch (Exception exception)
			{
				// The engine's own message for a library it cannot find is Object "<name>" not found, which names no
				// directory - and an operator whose rebuild named the wrong library folder needs the directories that
				// were searched. They are known for an engine this program configured; a server that is already running
				// has library directories of its own that nothing a client can ask reports.
				error.WriteLine(String.Format("Library \"{0}\" could not be registered. {1}", library, Failure.Describe(exception)));
				error.WriteLine(SearchedDirectoriesText(connection, parseResult));
				return false;
			}
		}

		private static string SearchedDirectoriesText(ConnectionOptions connection, ParseResult parseResult)
		{
			if (!parseResult.GetValue(connection.InProcess))
				return "The server's own library directories were searched; \"dataphor d4 eval Libraries\" lists the libraries it has available.";

			string directories = connection.InProcessConfiguration(parseResult).LibraryDirectories;
			return
				String.Format
				(
					"The library directories searched were \"{0}\".",
					String.IsNullOrEmpty(directories) ? "this instance's default" : directories
				);
		}

		/// <summary>
		/// Puts the session's current library back to what it was before the libraries were registered, so that the
		/// scripts create their objects where they would have if no registration had run first.
		/// </summary>
		/// <remarks>
		/// <para>
		/// Measured 2026-11-30: registering a library leaves the session's current library set to that library.
		/// <c>LibraryUtility.RegisterLibrary</c> sets it so that the library's own <c>Register.d4</c> creates its objects
		/// in it, and puts it back only on the failure path - which is the behaviour an operator registering a library in
		/// the development environment gets, and is not changed here.
		/// </para>
		/// <para>
		/// What it costs a rebuild is reproducibility, which is the whole point of this verb: with one session for the
		/// run, <c>--register MyApp --script tables.d4</c> would create the tables in <c>MyApp</c> and the same
		/// <c>--script tables.d4</c> on its own would create them in <c>General</c>. So the registrations are made not to
		/// decide where the scripts put things. A script's own <c>SetLibrary</c> is left alone and still carries to the
		/// scripts after it, as it does across one session in the development environment: that one the operator wrote.
		/// </para>
		/// </remarks>
		private static void RestoreTheCurrentLibrary(IServerSession session, string library, TextWriter output)
		{
			if (String.IsNullOrEmpty(library) || (CurrentLibraryOf(session) == library))
				return;

			Execute(session, String.Format("SetLibrary('{0}');", Quoted(library)));
			output.WriteLine(String.Format("Current library set back to \"{0}\" for the scripts; registering a library leaves it set to that library.", library));
		}

		private static string CurrentLibraryOf(IServerSession session)
		{
			return EvaluateString(session, "LibraryName()");
		}

		/// <summary>Runs one script and reports what it did.</summary>
		/// <returns>True where the script ran with no error; a script that raised only compiler warnings succeeded.</returns>
		private static bool RunScript(IServerSession session, RebuildScript current, TextWriter output, TextWriter error)
		{
			ErrorList errors;
			TimeSpan elapsed;

			// The same path dataphor d4 run takes, with no progress handler: ScriptExecutionUtility still builds each
			// batch's result text and drops it, which is deliberate - it is what keeps a script's behaviour here
			// identical to the same script's under d4 run - but what a rebuild reports is the step and not the results.
			ScriptExecutionUtility.ExecuteScript
			(
				session,
				current.Text,
				ScriptExecuteOption.None,
				out errors,
				out elapsed,
				null,
				new DebugLocator("file:" + current.Path, 1, 1)
			);

			bool succeeded = !ScriptExecutionUtility.ContainsError(errors);
			output.WriteLine
			(
				String.Format
				(
					"{0} \"{1}\" ({2} ms).",
					succeeded ? "Ran" : "FAILED",
					current.Path,
					(long)elapsed.TotalMilliseconds
				)
			);
			foreach (Exception exception in errors)
				error.WriteLine(Failure.Describe(exception));
			return succeeded;
		}

		#endregion

		#region --fresh

		/// <summary>The files a SQLite catalog store leaves beside its own, which have to go with it.</summary>
		/// <remarks>
		/// The write-ahead log and its shared-memory file, which the store runs in (<c>SQLiteStore</c> forces
		/// <c>Journal Mode=Wal</c>), and the rollback journal a store that was not in that mode would have left. A
		/// delete that took the catalog file and left a sidecar behind would start a server on a half-deleted catalog,
		/// which is why <c>StoreRebuildWorkflowTest</c> asserts a stopped instance's catalog directory holds only the
		/// catalog file.
		/// </remarks>
		private static readonly string[] CatalogStoreSidecarSuffixes = new string[] { "-wal", "-shm", "-journal" };

		/// <summary>Deletes the named instance's catalog store, with the confirmation the switch asks for.</summary>
		/// <returns>An exit code: success, or the code to leave the program with.</returns>
		private static int EmptyTheCatalog(ParseResult parseResult, ConnectionOptions connection, bool confirmed, TextWriter output, TextWriter error)
		{
			string instanceName = connection.InstanceNameOf(parseResult);
			ServerConfiguration configuration;
			try
			{
				configuration = connection.InProcessConfiguration(parseResult);
			}
			catch (Exception exception)
			{
				return Failure.Report(error, exception);
			}

			// Before the path is resolved, so that an instance on a store this cannot empty is refused without creating
			// anything and without needing that store's database server to be reachable.
			string storeClassName = configuration.CatalogStoreClassName;
			if (!IsFileStore(storeClassName))
			{
				error.WriteLine
				(
					String.Format
					(
						"Instance \"{0}\" keeps its catalog in the store \"{1}\", which is a database on a server rather than a file, so --fresh cannot empty it: deleting that catalog means dropping tables on that server. Empty the catalog's database there, or point the instance at a fresh one, and then run this rebuild without --fresh.",
						instanceName,
						storeClassName
					)
				);
				return ExitCode.UsageError;
			}

			string catalogFile;
			try
			{
				catalogFile = CatalogStoreFileOf(configuration, instanceName);
			}
			catch (Exception exception)
			{
				return Failure.Report(error, exception);
			}

			if (String.IsNullOrEmpty(catalogFile))
			{
				error.WriteLine(String.Format("Instance \"{0}\" has a catalog store connection string that names no data source, so --fresh cannot tell which file to delete. Delete the catalog by hand and run this rebuild without --fresh.", instanceName));
				return ExitCode.UsageError;
			}

			// Printed before the confirmation and before the delete, and printed even where there is nothing to delete:
			// an operator has to be able to see that the path is the one they meant.
			output.WriteLine(String.Format("--fresh will delete the catalog store of instance \"{0}\": \"{1}\".", instanceName, catalogFile));

			if (!confirmed && !Confirmed(output, error))
				return ExitCode.UsageError;

			try
			{
				output.WriteLine(Delete(catalogFile));
			}
			catch (Exception exception)
			{
				error.WriteLine(String.Format("The catalog store \"{0}\" could not be deleted. {1}", catalogFile, Failure.Describe(exception)));

				// Added only for the failure that means it: a file another process has open cannot be deleted on Windows,
				// the framework reports that as a sharing violation, which says nothing an operator can act on, and the one
				// thing that holds a catalog store open is a server running on the instance. Every other failure here - a
				// read-only file, an account with no right to the folder, a sidecar still there after the delete - keeps its
				// own message and gets no guess added to it.
				if (exception is IOException)
					error.WriteLine(String.Format("A server running on instance \"{0}\" is what holds a catalog store open; stop it first.", instanceName));
				return ExitCode.Failure;
			}

			return ExitCode.Success;
		}

		/// <summary>Deletes the catalog file and every sidecar beside it, and says what went.</summary>
		private static string Delete(string catalogFile)
		{
			List<string> deleted = new List<string>();
			if (File.Exists(catalogFile))
			{
				File.Delete(catalogFile);
				deleted.Add(Path.GetFileName(catalogFile));
			}

			foreach (string suffix in CatalogStoreSidecarSuffixes)
			{
				string sidecar = catalogFile + suffix;
				if (File.Exists(sidecar))
				{
					File.Delete(sidecar);
					deleted.Add(Path.GetFileName(sidecar));
				}
			}

			// Asked again rather than trusted: a delete that reported success and left a write-ahead log behind would
			// start the server on a half-deleted catalog, and that is worse than a failure here.
			List<string> left = new List<string>();
			if (File.Exists(catalogFile))
				left.Add(Path.GetFileName(catalogFile));
			foreach (string suffix in CatalogStoreSidecarSuffixes)
				if (File.Exists(catalogFile + suffix))
					left.Add(Path.GetFileName(catalogFile + suffix));
			if (left.Count > 0)
				throw new InvalidOperationException(String.Format("These files are still there after the delete: {0}.", String.Join(", ", left.ToArray())));

			return
				deleted.Count == 0
					? "There was no catalog store to delete; the rebuild starts from an empty catalog."
					: String.Format("Deleted {0}.", String.Join(", ", deleted.ToArray()));
		}

		/// <summary>Asks the operator to confirm a delete, where there is anybody there to ask.</summary>
		/// <remarks>
		/// A redirected standard input is a script rather than a person, and a prompt a script cannot answer would hang
		/// a deployment; so a non-interactive run has to carry <c>--yes</c> and is refused without it.
		/// </remarks>
		private static bool Confirmed(TextWriter output, TextWriter error)
		{
			if (Console.IsInputRedirected)
			{
				error.WriteLine("--fresh destroys this instance's catalog, so it has to be confirmed. This program's standard input is not a console, so there is nobody to ask: add --yes to confirm it.");
				return false;
			}

			output.Write("Delete it? Type yes to confirm: ");
			string answer = Console.In.ReadLine();
			if (String.Equals((answer ?? String.Empty).Trim(), "yes", StringComparison.OrdinalIgnoreCase))
				return true;

			error.WriteLine("Not confirmed; nothing was deleted and nothing was run.");
			return false;
		}

		/// <summary>Whether the named catalog store keeps the catalog in a file, which is the one kind <c>--fresh</c> can empty.</summary>
		/// <remarks>
		/// An empty class name means the default, which is the SQLite store. The type name alone is compared, as
		/// <c>ServerCatalogDevice.CheckNotSQLCEStore</c> compares it, so that a name carrying an assembly version
		/// matches; and it is compared against the engine's own default rather than against a literal of this file, so
		/// that there is one spelling of that class name in the product.
		/// </remarks>
		private static bool IsFileStore(string className)
		{
			if (String.IsNullOrEmpty(className))
				return true;
			return String.Equals(TypeNameOf(className), TypeNameOf(EmbeddedEngine.DefaultCatalogStoreClassName), StringComparison.OrdinalIgnoreCase);
		}

		private static string TypeNameOf(string className)
		{
			return className.Trim().Split(',')[0].Trim();
		}

		/// <summary>The catalog store file of a configured instance that nothing has started, or null where its connection string names none.</summary>
		/// <remarks>
		/// <para>
		/// The engine's own <see cref="EmbeddedEngine.GetCatalogStoreConnectionString"/> answers this, so that the
		/// default file name and the <c>%CatalogPath%</c> substitution have one implementation. Only the catalog settings
		/// are put on the engine, deliberately: <see cref="ServerConfiguration.ApplyTo"/> would also set the library
		/// directory, whose setter creates every directory it names, and resolving a path must not do that.
		/// </para>
		/// <para>
		/// The data source is read with the framework's own <see cref="DbConnectionStringBuilder"/> rather than with the
		/// SQLite provider's, as <c>TestEnvironment</c> reads a PostgreSQL connection string, so that this does not
		/// track a driver's keyword table. Both spellings the provider accepts are looked for.
		/// </para>
		/// </remarks>
		private static string CatalogStoreFileOf(ServerConfiguration configuration, string instanceName)
		{
			using (EmbeddedEngine engine = new EmbeddedEngine())
			{
				engine.Name = instanceName;
				// Absolute before anything reads it: Server.InstanceDirectory defaults an empty setting and roots a
				// relative one only once the server has left the Stopped state, so GetCatalogDirectory on a stopped
				// server would otherwise combine "Catalog" onto a relative path and create it under the current
				// directory. Resolving it does create the instance's catalog directory, which the server creates anyway.
				engine.InstanceDirectory = InstanceDirectoryOf(configuration, instanceName);
				engine.CatalogStoreClassName = configuration.CatalogStoreClassName;
				engine.CatalogStoreConnectionString = configuration.CatalogStoreConnectionString;

				DbConnectionStringBuilder builder = new DbConnectionStringBuilder();
				builder.ConnectionString = engine.GetCatalogStoreConnectionString();

				object dataSource;
				if (!builder.TryGetValue("Data Source", out dataSource) && !builder.TryGetValue("DataSource", out dataSource))
					return null;
				string result = Convert.ToString(dataSource);
				return String.IsNullOrEmpty(result) ? null : Path.GetFullPath(result);
			}
		}

		/// <summary>Where an instance keeps its own data.</summary>
		// NOTE: this repeats Server.InstanceDirectory's own resolution - an empty setting means the instance's name, and
		// a relative path is relative to the machine's instance folder - because that property resolves only once the
		// server has left the Stopped state, and --fresh runs before anything is started. InstanceManager
		// .InstanceDirectory is read rather than GetInstanceDirectory, because resolving a path must not create a folder.
		// If the engine's rule ever changes, this is the second place to change.
		private static string InstanceDirectoryOf(ServerConfiguration configuration, string instanceName)
		{
			string result = configuration.InstanceDirectory;
			if (String.IsNullOrEmpty(result))
				result = instanceName;
			if (!Path.IsPathRooted(result))
				result = Path.Combine(InstanceManager.InstanceDirectory, result);
			return result;
		}

		#endregion

		#region Shared

		/// <summary>
		/// <c>--output</c> on a verb whose result is not a table, declared only so that giving it is answered with the
		/// reason rather than with the parser's "unrecognized argument".
		/// </summary>
		/// <remarks>
		/// Hidden, so that <c>--help</c> does not list it as though it were a choice, and zero-or-one so that
		/// <c>--output</c> with no value after it reaches the validator rather than being refused for a missing argument.
		/// </remarks>
		private static Option<string> NewRefusedOutputOption(string verb, string whatItWrites)
		{
			Option<string> result = new Option<string>("--output");
			result.Hidden = true;
			result.Arity = ArgumentArity.ZeroOrOne;
			result.Validators.Add
			(
				delegate(OptionResult optionResult)
				{
					optionResult.AddError
					(
						String.Format
						(
							"\"dataphor catalog {0}\" writes {1} rather than a table, so --output does not apply to it. Use --output-file to write the script to a file, or leave both out to write it to standard output.",
							verb,
							whatItWrites
						)
					);
				}
			);
			return result;
		}

		/// <summary><paramref name="value"/> as the body of a D4 string literal.</summary>
		/// <remarks>
		/// A library name and a catalog object's name are both read out of the command line or out of a system table, so
		/// neither is a literal of this file; doubling the quote is what keeps a name carrying one from changing the
		/// expression it is put into.
		/// </remarks>
		private static string Quoted(string value)
		{
			return (value ?? String.Empty).Replace("'", "''");
		}

		/// <summary>Runs <paramref name="work"/> on a process of this session's, and stops that process however it ends.</summary>
		/// <remarks>
		/// The one place in this file that starts and stops a process. A process rather than a shared one per verb
		/// because each of these is a batch of its own with no transaction open, so nothing of one is left on the process
		/// for the next; the walk in <c>verify</c> is the exception and says why at its own site.
		/// </remarks>
		private static T OnAProcess<T>(IServerSession session, Func<IServerProcess, T> work)
		{
			IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
			return ExceptionUtility.RunThenCleanup(() => work(process), () => session.StopProcess(process));
		}

		/// <summary>Evaluates an expression on a process of its own and reads its value, or answers <paramref name="whereNil"/>.</summary>
		/// <remarks>
		/// The value is read and let go of inside the process that produced it: every D4 value is disposable, some of
		/// them over a stream the process owns, so one that outlived its process would be read from a stream that has
		/// gone. Only what <paramref name="read"/> took out of it leaves here.
		/// </remarks>
		private static T Evaluate<T>(IServerSession session, string expression, T whereNil, Func<IScalar, T> read)
		{
			return
				OnAProcess
				(
					session,
					delegate(IServerProcess process)
					{
						IDataValue value = process.Evaluate(expression, null);
						try
						{
							return ((value == null) || value.IsNil) ? whereNil : read((IScalar)value);
						}
						finally
						{
							if (value != null)
								value.Dispose();
						}
					}
				);
		}

		/// <summary>Evaluates an expression whose value is a string, on a process of its own.</summary>
		private static string EvaluateString(IServerSession session, string expression)
		{
			return Evaluate(session, expression, String.Empty, delegate(IScalar scalar) { return scalar.AsString; });
		}

		private static bool EvaluateBoolean(IServerSession session, string expression)
		{
			return Evaluate(session, expression, false, delegate(IScalar scalar) { return scalar.AsBoolean; });
		}

		/// <summary>Executes one statement on a process of its own.</summary>
		private static void Execute(IServerSession session, string statement)
		{
			OnAProcess
			(
				session,
				delegate(IServerProcess process)
				{
					process.Execute(statement, null);
					return true;
				}
			);
		}

		/// <summary>Whether the server has registered the named library, which is what makes its objects scriptable.</summary>
		private static bool IsLoaded(IServerSession session, string library)
		{
			return EvaluateBoolean(session, String.Format("exists (LoadedLibraries where Name = '{0}')", Quoted(library)));
		}

		/// <summary>Whether the named library is in the server's library directories, registered or not.</summary>
		private static bool IsAvailable(IServerSession session, string library)
		{
			return EvaluateBoolean(session, String.Format("exists (Libraries where Name = '{0}')", Quoted(library)));
		}

		/// <summary>Lets go of a value whose content is of no interest. Every D4 value is disposable, some of them over a stream.</summary>
		private static void Discard(IDataValue value)
		{
			if (value != null)
				value.Dispose();
		}

		#endregion
	}
}
