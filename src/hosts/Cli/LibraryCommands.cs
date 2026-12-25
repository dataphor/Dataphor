/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.CommandLine;
using System.CommandLine.Parsing;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;

using Alphora.Dataphor.DAE;
using Alphora.Dataphor.DAE.Runtime;
using Alphora.Dataphor.DAE.Runtime.Data;
using Alphora.Dataphor.DAE.Server;

// Two namespaces are reached through an alias rather than imported, as the engine's own files spell them: the schema
// namespace holds Object, Library and Libraries, whose simple names would shadow System.Object and read as this file's
// own types, and the D4 language namespace holds Token, which System.CommandLine also has.
using Schema = Alphora.Dataphor.DAE.Schema;
using D4 = Alphora.Dataphor.DAE.Language.D4;

namespace Alphora.Dataphor.Cli
{
	/// <summary>
	/// <c>dataphor library list</c>, <c>register</c>, <c>validate</c> and <c>test</c>: the four verbs a deployment of a
	/// Dataphor application reaches for, a library being the unit an application ships in.
	/// </summary>
	/// <remarks>
	/// <para>
	/// <c>list</c> and <c>register</c> add no mechanism: they read the <c>Libraries</c>, <c>LoadedLibraries</c> and
	/// <c>LibraryVersions</c> system tables and evaluate <c>RegisterLibrary</c>, which is what an operator does by hand in
	/// the development environment. <c>validate</c> reaches no server at all - it reads the descriptors and documents of a
	/// library folder with the deserializer and the parser the server reads them with - and <c>test</c> runs a library's
	/// own documents through the Frontend library's <c>ExecuteScript</c> operator, which is how the repository's own
	/// coverage harness runs the 136 D4 scripts it holds this product to.
	/// </para>
	/// <para>
	/// Three of the four take the shared <see cref="ConnectionOptions"/>, so each runs against a server that is already
	/// running or against an engine started inside this process. <c>validate</c> takes <c>--library-directory</c> instead:
	/// it is a check of files, and the point of it is to run before a server is given them.
	/// </para>
	/// </remarks>
	// NOTE: four verbs in one file, which is the shape every command group of this program has (D4Commands,
	// ServerCommands, CatalogCommands). It is the largest of them; if a fifth verb arrives, split this group by verb -
	// one file per verb beside a small file holding the group - rather than growing this one.
	internal static class LibraryCommands
	{
		public static Command NewCommand()
		{
			Command result =
				new Command
				(
					"library",
					"List the libraries a server has registered and has available, register one, check a library folder on"
						+ " disk before a server is given it, and run a library's own D4 documents."
				);
			result.Subcommands.Add(NewListCommand());
			result.Subcommands.Add(NewRegisterCommand());
			result.Subcommands.Add(NewValidateCommand());
			result.Subcommands.Add(NewTestCommand());
			return result;
		}

		#region list

		/// <summary>
		/// Every library the server has available, with the version its descriptor carries, where it is, and whether the
		/// server marked it suspect. <c>ToString</c> on the version because a <c>VersionNumber</c> read as a string is the
		/// same text on both connection shapes, where the native value is a struct the client has to convert.
		/// </summary>
		private const string AvailableLibrariesExpression =
			"(Libraries add { ToString(Version) VersionText })"
				+ " over { Name, VersionText, DefaultDeviceName, Directory, IsSuspect, SuspectReason }";

		/// <summary>The libraries the server has registered, which is what <c>LoadedLibraries</c> holds - the name alone.</summary>
		private const string RegisteredLibrariesExpression = "LoadedLibraries over { Name }";

		/// <summary>
		/// The version each registered library was registered at, which is a table of its own: the engine records it when
		/// a library is registered or loaded, and an upgrade is what moves it to the descriptor's version.
		/// </summary>
		private const string RegisteredVersionsExpression =
			"(LibraryVersions add { ToString(Version) VersionText }) over { LibraryName, VersionText }";

		private static Command NewListCommand()
		{
			Option<bool> available =
				new Option<bool>("--available")
				{
					Description =
						"Read the library directories on this machine instead of asking a server. It connects to nothing"
							+ " and starts no engine, so it says which libraries are there and nothing about which are"
							+ " registered. The directories are the ones --instance is configured with, or the ones"
							+ " --library-directory names."
				};
			Option<string> output = NewOutputOption("listing");
			ConnectionOptions connection = new ConnectionOptions();

			Command result =
				new Command
				(
					"list",
					"List the libraries of an instance: each one the server has available, whether it is registered, the"
						+ " version its descriptor on disk carries and the version it was registered at. A library whose"
						+ " two versions differ needs an upgrade, and one that is available and not registered is the"
						+ " shape a stalled deployment leaves behind."
				);
			result.Options.Add(available);
			result.Options.Add(output);

			// The one command in the program that takes the directory switches with no --in-process: with --available it
			// reads those directories itself rather than handing them to an engine.
			connection.AddTo(result, delegate(CommandResult commandResult) { return commandResult.GetValue(available); });
			result.Validators.Add(delegate(CommandResult commandResult) { ValidateList(commandResult, connection, available); });
			result.SetAction(delegate(ParseResult parseResult) { return List(parseResult, connection, available, output); });
			return result;
		}

		/// <summary>
		/// Refuses <c>--available</c> beside a switch that names a server to connect to, or starts one. Each of these would
		/// otherwise be ignored in silence, and an operator who believes they listed the production server's libraries when
		/// they listed this machine's directories has no way to tell from the output.
		/// </summary>
		/// <remarks>
		/// <c>--user</c> and the two password switches are deliberately not refused: they name no server and start none, so
		/// a scripted wrapper that always passes credentials still means what it says, and an unused credential cannot make
		/// this listing look like another one.
		/// </remarks>
		private static void ValidateList(CommandResult result, ConnectionOptions connection, Option<bool> available)
		{
			if (!result.GetValue(available))
				return;

			if (result.GetResult(connection.Alias) != null)
				result.AddError("--available reads this machine's library directories and connects to nothing, so --alias, which names a server to connect to, cannot be given with it. Leave --available out to ask that server what it has available.");
			if (result.GetResult(connection.Host) != null)
				result.AddError("--available reads this machine's library directories and connects to nothing, so --host, which names a server to connect to, cannot be given with it. Leave --available out to ask that server what it has available.");
			if (result.GetResult(connection.Port) != null)
				result.AddError("--available reads this machine's library directories and connects to nothing, so --port cannot be given with it.");
			if (result.GetValue(connection.InProcess))
				result.AddError("--in-process starts an engine, and --available starts none: it reads the library directories themselves and asks nothing. Leave --in-process out to read the directories, or --available out to list what an engine this program starts has.");
			if (result.GetResult(connection.InstanceDirectory) != null)
				result.AddError("--instance-directory configures an engine, and --available starts none: it reads the library directories themselves. Name those with --library-directory, or leave --available out.");
		}

		/// <summary>One library in the listing. A member is null where this listing cannot say.</summary>
		private sealed class LibraryEntry
		{
			public string Name;

			/// <summary>Null where no server was asked, which is what <c>--available</c> is.</summary>
			public bool? Registered;

			/// <summary>The version the descriptor carries, or null for a library that is registered and no longer on disk.</summary>
			public string VersionOnDisk;

			/// <summary>The version it was registered at, or null where it is not registered.</summary>
			public string VersionRegistered;

			public string DefaultDevice;

			/// <summary>Where the library is: the folder for <c>--available</c>, and what the server recorded otherwise. Null where neither says.</summary>
			public string Directory;

			/// <summary>Why the server could not load the library, or null. Only a server knows this.</summary>
			public string SuspectReason;
		}

		private static int List(ParseResult parseResult, ConnectionOptions connection, Option<bool> available, Option<string> output)
		{
			TextWriter writer = parseResult.InvocationConfiguration.Output;
			TextWriter error = parseResult.InvocationConfiguration.Error;
			bool asJson = parseResult.GetValue(output) == ScriptResultWriter.JsonFormatName;

			try
			{
				List<LibraryEntry> entries;
				List<string> problems = new List<string>();
				if (parseResult.GetValue(available))
					entries = OnDisk(LibraryDirectoriesOf(parseResult, connection), problems);
				else
					entries = connection.OnASession(parseResult, FromTheServer);

				if (asJson)
					writer.WriteLine(SerializeListing(entries));
				else
					WriteListing(writer, entries, parseResult.GetValue(available));

				// A directory that is not there is reported and does not stop the listing: with several directories the
				// libraries in the others are still worth printing, and the exit code is what says something was wrong.
				if (problems.Count == 0)
					return ExitCode.Success;

				foreach (string problem in problems)
					error.WriteLine(problem);
				return ExitCode.Failure;
			}
			catch (Exception exception)
			{
				return Failure.Report(error, exception);
			}
		}

		/// <summary>The listing a server answers: everything it has available, merged with everything it has registered.</summary>
		/// <remarks>
		/// Three queries rather than one outer join, because the sets do not nest: a library can be registered and no
		/// longer be in any library directory (its folder was moved or deleted after it was registered), and that row -
		/// registered, with no version on disk - is exactly what an operator needs to see. The System library is always
		/// one of them.
		/// </remarks>
		private static List<LibraryEntry> FromTheServer(IServerSession session)
		{
			List<LibraryEntry> result = new List<LibraryEntry>();
			Dictionary<string, LibraryEntry> byName = new Dictionary<string, LibraryEntry>(StringComparer.Ordinal);

			OnAProcess
			(
				session,
				delegate(IServerProcess process)
				{
					ReadRows
					(
						process,
						AvailableLibrariesExpression,
						delegate(IRow row)
						{
							LibraryEntry entry = new LibraryEntry();
							entry.Name = (string)row["Name"];
							entry.Registered = false;
							entry.VersionOnDisk = (string)row["VersionText"];
							entry.DefaultDevice = TextOrNull(row, "DefaultDeviceName");
							entry.Directory = TextOrNull(row, "Directory");
							if (row.HasValue("IsSuspect") && (bool)row["IsSuspect"])
								entry.SuspectReason = TextOrNull(row, "SuspectReason") ?? "no reason was recorded";
							byName.Add(entry.Name, entry);
							result.Add(entry);
						}
					);

					ReadRows
					(
						process,
						RegisteredLibrariesExpression,
						delegate(IRow row)
						{
							string name = (string)row["Name"];
							LibraryEntry entry;
							if (!byName.TryGetValue(name, out entry))
							{
								entry = new LibraryEntry();
								entry.Name = name;
								byName.Add(name, entry);
								result.Add(entry);
							}
							entry.Registered = true;
						}
					);

					ReadRows
					(
						process,
						RegisteredVersionsExpression,
						delegate(IRow row)
						{
							LibraryEntry entry;
							if (byName.TryGetValue((string)row["LibraryName"], out entry) && (entry.Registered == true))
								entry.VersionRegistered = (string)row["VersionText"];
						}
					);
					return true;
				}
			);

			result.Sort(delegate(LibraryEntry left, LibraryEntry right) { return String.Compare(left.Name, right.Name, StringComparison.Ordinal); });
			return result;
		}

		/// <summary>The listing the library directories answer, with nothing started and nothing asked.</summary>
		private static List<LibraryEntry> OnDisk(IEnumerable<string> directories, List<string> problems)
		{
			List<LibraryEntry> result = new List<LibraryEntry>();
			foreach (LibraryFolder folder in ReadLibraryFolders(directories, problems))
			{
				LibraryEntry entry = new LibraryEntry();
				entry.Name = folder.Name;
				entry.Directory = folder.Directory;
				if (folder.Descriptor != null)
				{
					entry.VersionOnDisk = folder.Descriptor.Version.ToString();
					entry.DefaultDevice = String.IsNullOrEmpty(folder.Descriptor.DefaultDeviceName) ? null : folder.Descriptor.DefaultDeviceName;
				}
				else
				{
					problems.Add(String.Format("The descriptor \"{0}\" could not be read. {1}", folder.FileName, folder.Problem));
				}
				result.Add(entry);
			}
			result.Sort(delegate(LibraryEntry left, LibraryEntry right) { return String.Compare(left.Name, right.Name, StringComparison.Ordinal); });
			return result;
		}

		private static void WriteListing(TextWriter writer, List<LibraryEntry> entries, bool fromDiskAlone)
		{
			if (entries.Count == 0)
			{
				writer.WriteLine(fromDiskAlone ? "No libraries: the library directories hold no library folder." : "No libraries: the server has none available and none registered.");
				return;
			}

			List<string[]> rows = new List<string[]>();
			rows.Add
			(
				fromDiskAlone
					? new string[] { "Library", "Version", "Default device", "Directory" }
					: new string[] { "Library", "Registered", "On disk", "Registered at", "Default device" }
			);
			foreach (LibraryEntry entry in entries)
				rows.Add
				(
					fromDiskAlone
						? new string[] { entry.Name, Shown(entry.VersionOnDisk), Shown(entry.DefaultDevice), Shown(entry.Directory) }
						: new string[]
							{
								entry.Name,
								entry.Registered == true ? "yes" : "no",
								Shown(entry.VersionOnDisk),
								Shown(entry.VersionRegistered),
								Shown(entry.DefaultDevice)
							}
				);
			WriteTable(writer, rows);

			foreach (LibraryEntry entry in entries)
				if (entry.SuspectReason != null)
					writer.WriteLine(String.Format("{0} is marked suspect: {1}", entry.Name, entry.SuspectReason));

			if (fromDiskAlone)
			{
				writer.WriteLine(String.Format("{0} librar{1} in the library directories. No server was asked, so this says nothing about which of them are registered.", entries.Count, entries.Count == 1 ? "y" : "ies"));
				return;
			}

			int registered = 0;
			int needUpgrade = 0;
			foreach (LibraryEntry entry in entries)
			{
				if (entry.Registered == true)
					registered++;
				if ((entry.Registered == true) && (entry.VersionOnDisk != null) && (entry.VersionRegistered != null) && (entry.VersionOnDisk != entry.VersionRegistered))
					needUpgrade++;
			}

			writer.WriteLine
			(
				String.Format
				(
					"{0} librar{4}: {1} registered, {2} available and not registered{3}.",
					entries.Count,
					registered,
					entries.Count - registered,
					needUpgrade == 0 ? String.Empty : String.Format(", {0} registered at a version other than the one on disk", needUpgrade),
					entries.Count == 1 ? "y" : "ies"
				)
			);
		}

		private static string SerializeListing(List<LibraryEntry> entries)
		{
			return
				Serialized
				(
					delegate(Utf8JsonWriter writer)
					{
						writer.WriteStartArray();
						foreach (LibraryEntry entry in entries)
						{
							writer.WriteStartObject();
							writer.WriteString("name", entry.Name);
							// Null rather than false where no server was asked, so that "not registered" can be told from
							// "nobody was asked", which is the whole difference between the two listings.
							if (entry.Registered.HasValue)
								writer.WriteBoolean("registered", entry.Registered.Value);
							else
								writer.WriteNull("registered");
							WriteStringOrNull(writer, "versionOnDisk", entry.VersionOnDisk);
							WriteStringOrNull(writer, "versionRegistered", entry.VersionRegistered);
							WriteStringOrNull(writer, "defaultDevice", entry.DefaultDevice);
							WriteStringOrNull(writer, "directory", entry.Directory);
							WriteStringOrNull(writer, "suspectReason", entry.SuspectReason);
							writer.WriteEndObject();
						}
						writer.WriteEndArray();
					}
				);
		}

		#endregion

		#region register

		private static Command NewRegisterCommand()
		{
			Argument<string[]> libraries =
				new Argument<string[]>("library")
				{
					Arity = ArgumentArity.OneOrMore,
					Description =
						"The libraries to register, in the order given. The engine registers a library's requisites for"
							+ " it, so naming the application's top library is normally enough."
				};
			RejectSwitchShapedNames(libraries, "a library name");

			Option<bool> noReconciliation =
				new Option<bool>("--no-reconciliation")
				{
					Description =
						"Register without reconciling the library's devices against the databases behind them, which is"
							+ " RegisterLibrary(<name>, false). The default reconciles, as the development environment"
							+ " does."
				};
			ConnectionOptions connection = new ConnectionOptions();

			Command result =
				new Command
				(
					"register",
					"Register libraries with an instance, which runs each library's own registration script and loads its"
						+ " assemblies. Each registration is read back out of the catalog afterwards and the version now"
						+ " registered is reported, so a registration that did nothing is a failure here rather than a"
						+ " deployment that finished cleanly with the application not installed."
				);
			result.Arguments.Add(libraries);
			result.Options.Add(noReconciliation);
			connection.AddTo(result);
			result.SetAction(delegate(ParseResult parseResult) { return Register(parseResult, connection, libraries, noReconciliation); });
			return result;
		}

		/// <summary>
		/// Registers each library in turn and reports the version that is registered when it is done.
		/// </summary>
		/// <remarks>
		/// <para>
		/// <strong>The read-back is the point of this verb.</strong> It does not report success on the strength of the call
		/// not throwing, because this product had a defect of exactly that shape: <c>AttachLibrary</c> did nothing and
		/// raised nothing when the directory it was given held no descriptor for the name it was given, so a deployment
		/// script finished cleanly with the application not installed. That one is fixed - the operator raises error 113252
		/// now - but it is the shape of failure a deployment cannot see, and <c>RegisterLibrary</c> fails differently again:
		/// it raises <em>object not found</em> for a library it cannot find, and does nothing at all for one that is already
		/// registered. A deployment is the caller that would be misled, and this is where it would be misled, so the catalog
		/// is asked rather than trusted.
		/// </para>
		/// <para>
		/// A failure stops the run. The libraries after it are usually the ones that needed it: the engine registers
		/// requisites for a library, so a list of several names is nearly always most-required-first.
		/// </para>
		/// </remarks>
		private static int Register(ParseResult parseResult, ConnectionOptions connection, Argument<string[]> libraries, Option<bool> noReconciliation)
		{
			TextWriter output = parseResult.InvocationConfiguration.Output;
			TextWriter error = parseResult.InvocationConfiguration.Error;
			string[] names = parseResult.GetValue(libraries) ?? new string[0];
			bool withReconciliation = !parseResult.GetValue(noReconciliation);

			try
			{
				bool allRegistered =
					connection.OnASession
					(
						parseResult,
						session =>
						{
							for (int index = 0; index < names.Length; index++)
								if (!RegisterOne(session, names[index], withReconciliation, output, error))
								{
									if (names.Length > 1)
										output.WriteLine
										(
											index == 0
												? String.Format("Stopped at \"{0}\", the first of {1} libraries; the ones after it were not attempted.", names[index], names.Length)
												: String.Format("Stopped at \"{0}\", library {1} of {2}; the {3} before it {4} registered, and the ones after it were not attempted.", names[index], index + 1, names.Length, index, index == 1 ? "is" : "are")
										);
									return false;
								}
							return true;
						}
					);
				if (!allRegistered)
					return ExitCode.Failure;
			}
			catch (Exception exception)
			{
				return Failure.Report(error, exception);
			}

			output.WriteLine(names.Length == 1 ? "The library is registered." : String.Format("All {0} libraries are registered.", names.Length));
			return ExitCode.Success;
		}

		/// <returns>True where the library is registered on the server when this returns.</returns>
		private static bool RegisterOne(IServerSession session, string library, bool withReconciliation, TextWriter output, TextWriter error)
		{
			bool wasRegistered = IsRegistered(session, library);
			Stopwatch timer = Stopwatch.StartNew();
			try
			{
				// The operator does nothing for a library that is already registered rather than raising, so this is run
				// either way and the report says which it was.
				Execute
				(
					session,
					withReconciliation
						? String.Format("RegisterLibrary('{0}');", Quoted(library))
						: String.Format("RegisterLibrary('{0}', false);", Quoted(library))
				);
				timer.Stop();
			}
			catch (Exception exception)
			{
				timer.Stop();
				error.WriteLine(String.Format("Library \"{0}\" could not be registered. {1}", library, Failure.Describe(exception)));
				return false;
			}

			if (!IsRegistered(session, library))
			{
				// The call came back without raising and the library is still not registered. Nothing in the engine is
				// known to do this today - it is the shape the AttachLibrary defect had, and the reason this verb asks.
				error.WriteLine
				(
					String.Format
						(
							"Library \"{0}\" is still not registered, although RegisterLibrary did not report an error. {1}",
							library,
							IsAvailable(session, library)
								? "The server has it available, so this is not a library it could not find; ask the server's log what happened."
								: "The server has no library of that name available either; \"dataphor library list\" lists the ones it has."
						)
				);
				return false;
			}

			string version = RegisteredVersionOf(session, library);
			output.WriteLine
			(
				String.Format
				(
					wasRegistered
						? "Library \"{0}\" was already registered at version {1}; nothing was done."
						: "Registered library \"{0}\" at version {1} ({2} ms).",
					library,
					version ?? "(none recorded)",
					(long)timer.Elapsed.TotalMilliseconds
				)
			);
			return true;
		}

		#endregion

		#region validate

		/// <summary>The extension of a library's descriptor, which is also how a library folder is recognized.</summary>
		private const string DescriptorExtension = ".d4l";

		/// <summary>Where a library keeps its documents, and the extension of the ones <c>validate</c> parses and <c>test</c> runs.</summary>
		private const string DocumentsFolderName = "Documents";
		private const string ScriptDocumentExtension = ".d4";

		private static Command NewValidateCommand()
		{
			Option<string[]> libraryDirectory =
				new Option<string[]>("--library-directory")
				{
					Required = true,
					Description =
						"A directory holding library folders. Repeatable; a requisite is looked for in each of them, in"
							+ " the order given, which is the order a server reads its own library directories in."
				};
			Argument<string[]> libraries =
				new Argument<string[]>("library")
				{
					Arity = ArgumentArity.ZeroOrMore,
					Description = "The libraries to check. With none, every library found in the directories is checked."
				};
			RejectSwitchShapedNames(libraries, "a library name");

			Command result =
				new Command
				(
					"validate",
					"Check library folders on disk before a server is given them: that each library's descriptor is there"
						+ " and parses, that every file it lists is there, that every library it requires is there at a"
						+ " version it accepts, and that every D4 document in it carries a name a server can list and"
						+ " parses. It reaches no server and takes no"
						+ " connection options. PARSING IS NOT COMPILING: a library this verb passes can still fail to"
						+ " register, because what a registration script does needs a catalog to do it against. Every"
						+ " problem found is reported, not just the first."
				);
			result.Options.Add(libraryDirectory);
			result.Arguments.Add(libraries);
			result.SetAction(delegate(ParseResult parseResult) { return Validate(parseResult, libraryDirectory, libraries); });
			return result;
		}

		/// <summary>One library's findings: the folder it was found in, and what is wrong with it.</summary>
		private sealed class LibraryReport
		{
			public LibraryReport(string name)
			{
				Name = name;
			}

			public readonly string Name;
			public string Directory;
			public readonly List<string> Problems = new List<string>();
		}

		private static int Validate(ParseResult parseResult, Option<string[]> libraryDirectory, Argument<string[]> libraries)
		{
			TextWriter writer = parseResult.InvocationConfiguration.Output;
			TextWriter error = parseResult.InvocationConfiguration.Error;

			try
			{
				List<string> directoryProblems = new List<string>();
				List<string> directories = new List<string>(parseResult.GetValue(libraryDirectory) ?? new string[0]);

				// The index is built once over every directory, because a requisite of one library is another library of
				// the same set and a cycle is a walk over it.
				Dictionary<string, LibraryFolder> index = new Dictionary<string, LibraryFolder>(StringComparer.OrdinalIgnoreCase);
				foreach (LibraryFolder folder in ReadLibraryFolders(directories, directoryProblems))
				{
					LibraryFolder first;
					if (index.TryGetValue(folder.Name, out first))
					{
						directoryProblems.Add
						(
							String.Format
							(
								"Two of the library directories hold a library called \"{0}\": \"{1}\" and \"{2}\". A server given both directories cannot be told which one is meant.",
								folder.Name,
								first.Directory,
								folder.Directory
							)
						);
						continue;
					}
					index.Add(folder.Name, folder);
				}

				string[] named = parseResult.GetValue(libraries) ?? new string[0];
				List<string> toCheck = new List<string>(named);
				if (toCheck.Count == 0)
				{
					foreach (LibraryFolder folder in index.Values)
						toCheck.Add(folder.Name);
					toCheck.Sort(StringComparer.Ordinal);
				}

				List<LibraryReport> reports = new List<LibraryReport>();
				foreach (string name in toCheck)
					reports.Add(Check(name, index, directories));

				return WriteValidateReport(writer, error, directories, directoryProblems, reports);
			}
			catch (Exception exception)
			{
				return Failure.Report(error, exception);
			}
		}

		/// <summary>The five checks, every problem collected rather than the first.</summary>
		private static LibraryReport Check(string name, Dictionary<string, LibraryFolder> index, List<string> directories)
		{
			LibraryReport result = new LibraryReport(name);

			LibraryFolder folder;
			if (!index.TryGetValue(name, out folder))
			{
				result.Problems.Add(WhyThereIsNoLibrary(name, directories));
				return result;
			}

			result.Directory = folder.Directory;
			if (folder.Descriptor == null)
			{
				result.Problems.Add(String.Format("The descriptor \"{0}\" could not be read. {1}", folder.FileName, folder.Problem));
				return result;
			}

			// The server reads a library's name from the folder it is in, never from the descriptor: GetAvailableLibraries
			// walks the folders and looks for <folder>\<folder>.d4l, and LoadFromFile then overwrites the name the
			// descriptor declares with the file's own. So a descriptor declaring another name is not an error - it is
			// ignored - but it is nearly always a folder that was copied or renamed, and it is what makes
			// AttachLibrary('AcmeApp', '...\AcmeApp-v2') raise 113252 over a descriptor the folder does not hold.
			if (!String.Equals(folder.Declared, folder.Name, StringComparison.Ordinal))
				result.Problems.Add
				(
					String.Format
					(
						"The descriptor \"{0}\" declares the name \"{1}\", but a server reads this library's name from its folder, so it is the library \"{2}\". Rename the folder and the descriptor together, or correct the name in the descriptor.",
						folder.FileName,
						folder.Declared,
						folder.Name
					)
				);

			CheckFiles(folder, result);
			CheckRequisites(folder, index, directories, result);
			CheckForACycle(folder, index, result);
			CheckDocuments(folder, result);
			return result;
		}

		/// <summary>Why a name is not a library of these directories, said as specifically as the folders allow.</summary>
		/// <remarks>
		/// The case worth naming is a folder that is there and holds a descriptor under another name, which is the mistake
		/// <c>AttachLibrary</c> reports as error 113252: the descriptor's file name is built from the library's name, so
		/// <c>AcmeApp-v2\AcmeApp-v2.d4l</c> is not the library <c>AcmeApp</c> however much it looks like it.
		/// </remarks>
		private static string WhyThereIsNoLibrary(string name, List<string> directories)
		{
			foreach (string directory in directories)
			{
				string folder = Path.Combine(directory, name);
				if (!Directory.Exists(folder))
					continue;

				string[] descriptors;
				try
				{
					descriptors = Directory.GetFiles(folder, "*" + DescriptorExtension);
				}
				catch (Exception)
				{
					descriptors = new string[0];
				}

				return
					String.Format
					(
						"The folder \"{0}\" is there but holds no \"{1}\", which is the descriptor a server looks for in a folder of that name. {2}",
						folder,
						name + DescriptorExtension,
						descriptors.Length == 0
							? "It holds no library descriptor at all."
							: String.Format("It holds \"{0}\", which is the library \"{1}\" only in a folder of that name.", Path.GetFileName(descriptors[0]), Path.GetFileNameWithoutExtension(descriptors[0]))
					);
			}

			return
				String.Format
				(
					"There is no library \"{0}\": none of the library directories holds a folder \"{0}\" with a descriptor \"{1}\" in it. The directories searched were {2}.",
					name,
					name + DescriptorExtension,
					Listed(directories)
				);
		}

		/// <summary>
		/// Every file the descriptor lists is in the library folder. This is the check
		/// <c>tools/layout/Layout.csproj</c> makes over this repository's own libraries at build time, which is where it
		/// earned its place: it turns a registration-time file-not-found into something a deployment is told before it
		/// starts.
		/// </summary>
		private static void CheckFiles(LibraryFolder folder, LibraryReport report)
		{
			foreach (Schema.FileReference file in folder.Descriptor.Files)
			{
				if (String.IsNullOrEmpty(file.FileName))
				{
					report.Problems.Add("The descriptor lists a file with no name.");
					continue;
				}

				// A rooted path is taken as it is, which is what the engine does with one when it registers the library.
				string path = Path.IsPathRooted(file.FileName) ? file.FileName : Path.Combine(folder.Directory, file.FileName);
				if (!File.Exists(path))
					report.Problems.Add(String.Format("The descriptor lists the file \"{0}\", which is not there (looked for \"{1}\").", file.FileName, path));
			}
		}

		/// <summary>
		/// Every requisite is one of the libraries these directories hold, at a version the requisite accepts.
		/// <see cref="VersionNumber.Compatible"/> is the engine's own test, the one <c>LibraryUtility</c> applies when it
		/// registers or loads a library, so this verb accepts exactly what a registration would.
		/// </summary>
		private static void CheckRequisites(LibraryFolder folder, Dictionary<string, LibraryFolder> index, List<string> directories, LibraryReport report)
		{
			foreach (Schema.LibraryReference requisite in folder.Descriptor.Libraries)
			{
				LibraryFolder required;
				if (!index.TryGetValue(requisite.Name, out required))
				{
					// The System library is the engine's own and has no folder, so it is never missing.
					if (String.Equals(requisite.Name, Engine.SystemLibraryName, StringComparison.OrdinalIgnoreCase))
						continue;

					report.Problems.Add
					(
						String.Format
						(
							"It requires the library \"{0}\", which none of the library directories holds. The directories searched were {1}.",
							requisite.Name,
							Listed(directories)
						)
					);
					continue;
				}

				if (required.Descriptor == null)
					continue; // Reported against that library itself, where its own descriptor is the subject.

				if (!VersionNumber.Compatible(requisite.Version, required.Descriptor.Version))
					report.Problems.Add
					(
						String.Format
						(
							"It requires the library \"{0}\" at version {1}, and \"{2}\" carries version {3}.",
							requisite.Name,
							requisite.Version.ToString(),
							required.FileName,
							required.Descriptor.Version.ToString()
						)
					);
			}
		}

		/// <summary>
		/// A requisite cycle, reported as the path that closes it rather than walked for ever.
		/// </summary>
		/// <remarks>
		/// The engine refuses a cycle when it registers a library (<c>LibraryUtility.CheckCircularLibraryReference</c>),
		/// which is after the libraries are in its list; on disk there is nothing to refuse it, and a walk of the
		/// descriptors is what finds it.
		/// </remarks>
		private static void CheckForACycle(LibraryFolder folder, Dictionary<string, LibraryFolder> index, LibraryReport report)
		{
			List<string> path = new List<string>();
			string cycle = FindACycle(folder, index, path, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
			if (cycle != null)
				report.Problems.Add(String.Format("Its requisites are circular: {0}. A server cannot register any library on such a cycle.", cycle));
		}

		/// <returns>The cycle as "A requires B requires A", or null where there is none.</returns>
		private static string FindACycle(LibraryFolder folder, Dictionary<string, LibraryFolder> index, List<string> path, HashSet<string> onThePath)
		{
			if (onThePath.Contains(folder.Name))
				return String.Join(" requires ", path) + " requires " + folder.Name;

			if (folder.Descriptor == null)
				return null;

			path.Add(folder.Name);
			onThePath.Add(folder.Name);
			try
			{
				foreach (Schema.LibraryReference requisite in folder.Descriptor.Libraries)
				{
					LibraryFolder required;
					if (!index.TryGetValue(requisite.Name, out required))
						continue;
					string cycle = FindACycle(required, index, path, onThePath);
					if (cycle != null)
						return cycle;
				}
				return null;
			}
			finally
			{
				path.RemoveAt(path.Count - 1);
				onThePath.Remove(folder.Name);
			}
		}

		/// <summary>
		/// Every D4 document in the library is one a server will list, and parses. Parsing is not compiling, so this
		/// catches a truncated or mis-edited script and nothing deeper - which is also what the verb's own help text says,
		/// so that a clean validate is not read as a promise that a registration will work.
		/// </summary>
		private static void CheckDocuments(LibraryFolder folder, LibraryReport report)
		{
			string documents = Path.Combine(folder.Directory, DocumentsFolderName);
			if (!Directory.Exists(documents))
				return;

			foreach (string file in ScriptDocumentsOf(documents))
			{
				if (!IsANameableDocument(Path.GetFileNameWithoutExtension(file)))
					report.Problems.Add
					(
						String.Format
						(
							"The document \"{0}\" carries a name no server will give a document, so no server lists it and nothing will ever run it. A document's name is its file name without the extension, and it has to be a D4 identifier - letters, digits and underscores, beginning with a letter or an underscore - or dotted parts each of which is one.",
							Path.GetFileName(file)
						)
					);

				string text;
				try
				{
					// A plain StreamReader, as every other reader of a D4 file in this program is: it detects a
					// byte-order mark and UTF-16, so a file that registers works here.
					using (StreamReader reader = new StreamReader(file))
						text = reader.ReadToEnd();
				}
				catch (Exception exception)
				{
					report.Problems.Add(String.Format("The document \"{0}\" could not be read. {1}", file, Failure.Describe(exception)));
					continue;
				}

				try
				{
					new D4.Parser().ParseScript(text, null);
				}
				catch (Exception exception)
				{
					report.Problems.Add(String.Format("The document \"{0}\" does not parse. {1}", Path.GetFileName(file), Failure.Describe(exception)));
				}
			}
		}

		private static int WriteValidateReport
		(
			TextWriter writer,
			TextWriter error,
			List<string> directories,
			List<string> directoryProblems,
			List<LibraryReport> reports
		)
		{
			foreach (string problem in directoryProblems)
				error.WriteLine(problem);

			int failed = 0;
			foreach (LibraryReport report in reports)
			{
				if (report.Problems.Count == 0)
				{
					writer.WriteLine(String.Format("{0}: ok{1}", report.Name, report.Directory == null ? String.Empty : " (" + report.Directory + ")"));
					continue;
				}

				failed++;
				writer.WriteLine(String.Format("{0}: {1} problem{2}{3}", report.Name, report.Problems.Count, report.Problems.Count == 1 ? String.Empty : "s", report.Directory == null ? String.Empty : " (" + report.Directory + ")"));
				foreach (string problem in report.Problems)
					writer.WriteLine("  " + problem);
			}

			if (reports.Count == 0)
				writer.WriteLine(String.Format("No libraries to check: {0} holds no library folder.", Listed(directories)));
			else
				writer.WriteLine
				(
					String.Format
					(
						"{0} librar{1} checked: {2} passed, {3} with problems.",
						reports.Count,
						reports.Count == 1 ? "y" : "ies",
						reports.Count - failed,
						failed
					)
				);

			return ((failed == 0) && (directoryProblems.Count == 0)) ? ExitCode.Success : ExitCode.Failure;
		}

		#endregion

		#region test

		/// <summary>
		/// Seconds a document gets before the run gives up on it, matching the coverage harness's own default so that a
		/// script that passes there is not reported as a timeout here.
		/// </summary>
		private const int DefaultTimeoutInSeconds = 120;

		/// <summary>How long a timed-out document's thread gets to unwind once its process has been stopped.</summary>
		private static readonly TimeSpan AbortWait = TimeSpan.FromSeconds(10);

		/// <summary>The library whose document system this verb reads a library's documents through.</summary>
		private const string DocumentLibraryName = "Frontend";

		/// <summary>The documents of one library, by the document type a <c>.d4</c> file carries.</summary>
		private const string DocumentsExpressionFormat =
			"(Frontend.Documents where Library_Name = '{0}' and Type_ID = 'd4') over {{ Name }}";

		private static Command NewTestCommand()
		{
			Argument<string> library =
				new Argument<string>("library")
				{
					Arity = ArgumentArity.ExactlyOne,
					Description = "The library whose documents to run."
				};
			RejectSwitchShapedNames(library, "a library name");

			Option<string[]> document =
				new Option<string[]>("--document")
				{
					Description =
						"Run only this document. Repeatable; the name is the document's own, which is its file name"
							+ " without the extension, and it is matched exactly."
				};
			Option<int> timeout =
				new Option<int>("--timeout")
				{
					Description = "Seconds one document gets before the run gives up on it. The default is " + DefaultTimeoutInSeconds + "."
				};
			timeout.Validators.Add
			(
				delegate(OptionResult optionResult)
				{
					// The token rather than the converted value, so that this says nothing about a value the parser has
					// already refused as not a number.
					int seconds;
					if ((optionResult.Tokens.Count > 0) && Int32.TryParse(optionResult.Tokens[0].Value, out seconds) && (seconds < 1))
						optionResult.AddError("--timeout takes a whole number of seconds, one or more. Leave it out for the default of " + DefaultTimeoutInSeconds + ".");
				}
			);
			Option<bool> isolate =
				new Option<bool>("--isolate")
				{
					Description =
						"Give each document an engine of its own, newly started in a temporary instance directory, with"
							+ " the Frontend library and the library under test registered in it. Needs --in-process. The"
							+ " default shares one server and one session, which is cheaper and is what a quick run wants,"
							+ " but a document can then leave the catalog in a state that breaks the next one."
				};
			Option<string> output = NewOutputOption("report");
			ConnectionOptions connection = new ConnectionOptions();

			Command result =
				new Command
				(
					"test",
					"Run a library's D4 documents, one at a time, and report which of them raised an error. A D4 test"
						+ " script in this product is an ordinary document that runs: it creates what it needs, exercises"
						+ " it, and a failure is an error raised out of a batch - there are no assertions and no expected"
						+ " results. So nothing here is inferred from a document's name: EVERY .d4 document of the library"
						+ " is run, and pointing this verb at a shipped library would run that library's own registration"
						+ " and upgrade scripts. Against a server that is already running it runs the documents THAT"
						+ " SERVER holds in its own library directory, not files on this machine."
				);
			result.Arguments.Add(library);
			result.Options.Add(document);
			result.Options.Add(timeout);
			result.Options.Add(isolate);
			result.Options.Add(output);
			connection.AddTo(result);
			result.Validators.Add(delegate(CommandResult commandResult) { ValidateTest(commandResult, connection, isolate); });
			result.SetAction(delegate(ParseResult parseResult) { return Test(parseResult, connection, library, document, timeout, isolate, output); });
			return result;
		}

		private static void ValidateTest(CommandResult result, ConnectionOptions connection, Option<bool> isolate)
		{
			if (result.GetValue(isolate) && !result.GetValue(connection.InProcess))
				result.AddError("--isolate starts an engine of its own for each document, so it only means something for an engine this program starts. Add --in-process, or drop --isolate to run every document against the one server.");
		}

		/// <summary>What running one document produced.</summary>
		private sealed class DocumentResult
		{
			public string Name;
			public bool Succeeded;
			public bool TimedOut;
			public TimeSpan Elapsed;

			/// <summary>The error the document raised, or null where it passed.</summary>
			public string Message;
		}

		// NOTE: this verb is deliberately not the repository's own coverage harness
		// (tests/DAE.Server.Tests/CoverageScripts.cs and coverage-manifest.json), and "reuse the harness" is the first
		// thing a reader will propose. The harness carries a manifest, a known-failure list per ticket, expected-error
		// substrings and pass/fail bookkeeping across runs, because its job is to hold THIS codebase to a recorded
		// baseline; it is bound to NUnit, and a shipped tool that reported a library's scripts against a baseline would
		// need somewhere to keep the baseline, which is a product feature nobody has asked for. What the two do share is
		// the mechanism: every document is run as one call of the Frontend library's ExecuteScript operator, which is what
		// the harness does with the 136 coverage scripts, so "the library's scripts" means the same thing in both.
		private static int Test
		(
			ParseResult parseResult,
			ConnectionOptions connection,
			Argument<string> library,
			Option<string[]> document,
			Option<int> timeout,
			Option<bool> isolate,
			Option<string> output
		)
		{
			TextWriter writer = parseResult.InvocationConfiguration.Output;
			TextWriter error = parseResult.InvocationConfiguration.Error;
			bool asJson = parseResult.GetValue(output) == ScriptResultWriter.JsonFormatName;
			bool isolated = parseResult.GetValue(isolate);
			string libraryName = parseResult.GetValue(library);
			int seconds = parseResult.GetResult(timeout) == null ? DefaultTimeoutInSeconds : parseResult.GetValue(timeout);

			string isolationDirectory = null;
			try
			{
				List<DocumentResult> results = new List<DocumentResult>();
				if (isolated)
				{
					isolationDirectory = NewIsolationDirectory();
					int code = RunIsolated(parseResult, connection, libraryName, document, seconds, isolationDirectory, results, writer, error, asJson);
					if (code != ExitCode.Success)
						return code;
				}
				else
				{
					// DocumentsToRun's exit code where it refused, and null once the documents have run.
					int? exit =
						connection.OnASession
						(
							parseResult,
							session =>
							{
								List<string> documents;
								int code = DocumentsToRun(session, libraryName, parseResult.GetValue(document), out documents, error);
								if (code != ExitCode.Success)
									return (int?)code;

								if (!asJson)
									WriteRunHeader(writer, libraryName, documents.Count, false, null);
								foreach (string name in documents)
									results.Add(Run(session, libraryName, name, seconds, asJson ? null : writer, error));
								return null;
							}
						);
					if (exit.HasValue)
						return exit.Value;
				}

				if (asJson)
					writer.WriteLine(SerializeRun(libraryName, isolated, results));
				else
					WriteRunSummary(writer, results);

				foreach (DocumentResult result in results)
					if (!result.Succeeded)
						return ExitCode.Failure;
				return ExitCode.Success;
			}
			catch (Exception exception)
			{
				return Failure.Report(error, exception);
			}
			finally
			{
				if (isolationDirectory != null)
					DeleteTheIsolationDirectory(isolationDirectory, error);
			}
		}

		/// <summary>
		/// Runs each document on an engine of its own, newly started in a directory of its own.
		/// </summary>
		/// <remarks>
		/// The first document runs on the engine that discovered the document list, which has had nothing else run on it
		/// and is as fresh as the others: discovery needs a server, and starting one engine for discovery and then another
		/// for the first document would cost an engine start and prove nothing.
		/// </remarks>
		// NOTE: one engine start and one Frontend registration per document - a second or two each, measured on the slow
		// machine. That is what isolation costs and it is fine for a library of a few dozen documents; if a library's
		// document set ever makes it unbearable, the step to take is the one the coverage harness took: build a template
		// instance once and copy its catalog folder per document instead of registering into a fresh one.

		private static int RunIsolated
		(
			ParseResult parseResult,
			ConnectionOptions connection,
			string libraryName,
			Option<string[]> document,
			int seconds,
			string isolationDirectory,
			List<DocumentResult> results,
			TextWriter writer,
			TextWriter error,
			bool asJson
		)
		{
			List<string> documents = null;
			int index = 0;
			while ((documents == null) || (index < documents.Count))
			{
				ServerConfiguration configuration = connection.InProcessConfiguration(parseResult);
				configuration.InstanceDirectory = Path.Combine(isolationDirectory, IsolatedInstanceFolderName(index, documents));
				// An exit code where the run ends here, and null once a document has run.
				int? exit =
					connection.OnASessionInProcess
					(
						parseResult,
						configuration,
						session =>
						{
							// Registered in every engine, document by document, so that each document meets the same
							// catalog: the document system is the Frontend library's, and a library's test documents nearly
							// always need the library's own objects. The current library is put back afterwards for the
							// reason CatalogCommands.RestoreTheCurrentLibrary records - registering a library leaves the
							// session's current library set to it, and a document must not create its objects somewhere else
							// here than it would in the shared mode.
							string currentLibrary = EvaluateString(session, "LibraryName()");
							Execute(session, String.Format("EnsureLibraryRegistered('{0}');", Quoted(DocumentLibraryName)));
							Execute(session, String.Format("EnsureLibraryRegistered('{0}');", Quoted(libraryName)));
							if (EvaluateString(session, "LibraryName()") != currentLibrary)
								Execute(session, String.Format("SetLibrary('{0}');", Quoted(currentLibrary)));

							if (documents == null)
							{
								int code = DocumentsToRun(session, libraryName, parseResult.GetValue(document), out documents, error);
								if (code != ExitCode.Success)
									return (int?)code;
								if (!asJson)
									WriteRunHeader(writer, libraryName, documents.Count, true, isolationDirectory);
								if (documents.Count == 0)
									return ExitCode.Success;
							}

							results.Add(Run(session, libraryName, documents[index], seconds, asJson ? null : writer, error));
							index++;
							return null;
						}
					);
				if (exit.HasValue)
					return exit.Value;
			}
			return ExitCode.Success;
		}

		/// <summary>
		/// The folder one isolated engine keeps its catalog in: the document's own name, so that a catalog a run could not
		/// delete says which document left it, behind the index of the run.
		/// </summary>
		/// <remarks>
		/// The index is what makes the name unique. Without it the first engine - the one that discovers the document list
		/// and then runs the first document - would collide with a document actually called <c>discovery</c>, and that
		/// document would start on the catalog the first one left, which is the one thing <c>--isolate</c> promises not to
		/// happen. The collision is by folder, so a document called <c>Discovery</c> collides as readily on Windows.
		/// </remarks>
		private static string IsolatedInstanceFolderName(int index, List<string> documents)
		{
			return String.Format("{0}-{1}", index, (documents == null) ? "discovery" : documents[index]);
		}

		/// <summary>
		/// The documents to run, in ordinal order of name, or a usage failure where the command line named one the library
		/// has not got.
		/// </summary>
		/// <remarks>
		/// Ordinal order and exact matching, which is the rule the repository's coverage runner uses, so that the tool and
		/// the harness mean the same thing by "the library's scripts". Note that the document system only lists a document
		/// whose file name is a valid D4 identifier, so a file the coverage runner would pick up but the engine cannot name
		/// is not in this list; nothing can run it either.
		/// </remarks>
		private static int DocumentsToRun(IServerSession session, string libraryName, string[] named, out List<string> result, TextWriter error)
		{
			result = new List<string>();

			if (!IsRegistered(session, DocumentLibraryName))
			{
				error.WriteLine
				(
					String.Format
					(
						"The {0} library is not registered on this server. A library's documents are read through its document system, so \"dataphor library register {0}\" has to come first.",
						DocumentLibraryName
					)
				);
				return ExitCode.Failure;
			}

			if (!IsAvailable(session, libraryName) && !IsRegistered(session, libraryName))
			{
				error.WriteLine(String.Format("The server has no library \"{0}\" available. \"dataphor library list\" lists the ones it has.", libraryName));
				return ExitCode.Failure;
			}

			List<string> available = new List<string>();
			OnAProcess
			(
				session,
				delegate(IServerProcess process)
				{
					ReadRows
					(
						process,
						String.Format(DocumentsExpressionFormat, Quoted(libraryName)),
						delegate(IRow row) { available.Add((string)row["Name"]); }
					);
					return true;
				}
			);
			available.Sort(StringComparer.Ordinal);

			if ((named == null) || (named.Length == 0))
			{
				result = available;
				return ExitCode.Success;
			}

			foreach (string name in named)
			{
				if (available.Contains(name))
				{
					if (!result.Contains(name))
						result.Add(name);
					continue;
				}

				// A name that differs only by case is named outright: the document system's names are the file names, and
				// an operator who typed one in the wrong case is otherwise told only that nothing matched.
				string byCase = null;
				foreach (string candidate in available)
					if (String.Equals(candidate, name, StringComparison.OrdinalIgnoreCase))
						byCase = candidate;

				error.WriteLine
				(
					String.Format
					(
						"The library \"{0}\" has no document \"{1}\". {2}",
						libraryName,
						name,
						byCase != null
							? String.Format("It has \"{0}\"; a document name is matched exactly.", byCase)
							: String.Format("The documents it has are {0}.", available.Count == 0 ? "none" : Listed(available))
					)
				);
				result = new List<string>();
				return ExitCode.UsageError;
			}

			result.Sort(StringComparer.Ordinal);
			return ExitCode.Success;
		}

		/// <summary>Runs one document and records what it did.</summary>
		/// <param name="progress">Where to report each document as it finishes, or null for the machine-readable format.</param>
		private static DocumentResult Run(IServerSession session, string libraryName, string documentName, int seconds, TextWriter progress, TextWriter error)
		{
			DocumentResult result = new DocumentResult();
			result.Name = documentName;

			Worker worker = new Worker();
			worker.Session = session;
			worker.Statement = String.Format("ExecuteScript('{0}', '{1}');", Quoted(libraryName), Quoted(documentName));

			Stopwatch timer = Stopwatch.StartNew();
			Thread thread = new Thread(worker.Run);
			thread.IsBackground = true;
			thread.Name = "dataphor library test " + documentName;
			thread.Start();

			if (thread.Join(TimeSpan.FromSeconds(seconds)))
			{
				result.Elapsed = timer.Elapsed;
				result.Message = worker.Error;
				result.Succeeded = worker.Error == null;
			}
			else
			{
				StopTheDocument(session, worker, documentName, error);
				bool stopped = thread.Join(AbortWait);
				result.Elapsed = timer.Elapsed;
				result.TimedOut = true;
				result.Succeeded = false;
				result.Message =
					String.Format
					(
						stopped
							? "The document did not finish within {0} s and was stopped."
							: "The document did not finish within {0} s and could not be stopped, so it may still be running.",
						seconds
					);
			}

			if (progress != null)
				WriteDocumentResult(progress, result);
			return result;
		}

		/// <summary>The document's own run, on a thread of its own so that the timeout can be waited for.</summary>
		private sealed class Worker
		{
			public IServerSession Session;
			public string Statement;

			/// <summary>The process the document is running on, for the timeout path; volatile because that path is another thread.</summary>
			public volatile IServerProcess Process;

			public string Error;

			public void Run()
			{
				// Nothing may escape: an unhandled exception on this thread would end the program, and after a timeout
				// nobody is reading this object any more.
				try
				{
					IServerProcess process = Session.StartProcess(new ProcessInfo(Session.SessionInfo));
					Process = process;
					try
					{
						process.Execute(Statement, null);
					}
					finally
					{
						Process = null;
						try
						{
							Session.StopProcess(process);
						}
						catch (Exception)
						{
							// The timeout path has stopped this process already, which is the only way this is reached.
						}
					}
				}
				catch (Exception exception)
				{
					Error = Failure.Describe(exception);
				}
			}
		}

		/// <summary>Asks the server to stop the process a document is running on, which is how a run is cut short.</summary>
		/// <remarks>
		/// <para>
		/// The <c>StopProcess</c> operator on a second process of the same session, which is what this product's own
		/// development environment does when a user stops a running script
		/// (<c>Dataphoria/TextEditor/ScriptExecutor.AsyncStop</c>). It is also the only mechanism a client over a network
		/// has: the engine-side abort is a call on the engine object, and this verb runs against a server in another
		/// process as readily as against one in this one.
		/// </para>
		/// <para>
		/// What it does on the server is <c>Engine.TerminateProcess</c>: abort the process's executing thread - the
		/// mechanism the repository's coverage harness settled on, the engine checking <c>IsAborted</c> at every plan node
		/// so that a looping script ends cooperatively - and then stop the process. The harness learned that the second
		/// half races with the worker's own disposal, and reported it as a null dereference; that race was measured there
		/// rather than here, it was fixed in <c>ServerProcess.Dispose</c>, which now takes the process latch, and this side
		/// of it is why the worker above swallows what its own <c>StopProcess</c> raises.
		/// </para>
		/// </remarks>
		private static void StopTheDocument(IServerSession session, Worker worker, string documentName, TextWriter error)
		{
			IServerProcess process = worker.Process;
			if (process == null)
				return;

			try
			{
				Execute(session, String.Format("StopProcess({0});", process.ProcessID));
			}
			catch (Exception exception)
			{
				// Reported and not raised: the document has already failed, and what the report says about it is the
				// timeout rather than whatever stopping it ran into.
				error.WriteLine(String.Format("Stopping \"{0}\" after its timeout: {1}", documentName, Failure.Describe(exception)));
			}
		}

		private static void WriteRunHeader(TextWriter writer, string libraryName, int documents, bool isolated, string isolationDirectory)
		{
			writer.WriteLine
			(
				String.Format
				(
					"Running {0} document{1} of library \"{2}\" {3}.",
					documents,
					documents == 1 ? String.Empty : "s",
					libraryName,
					isolated
						? String.Format("on an engine of its own for each document, under \"{0}\"", isolationDirectory)
						: "against one server, one process per document"
				)
			);
		}

		private static void WriteDocumentResult(TextWriter writer, DocumentResult result)
		{
			writer.WriteLine
			(
				String.Format
				(
					"  {0}  {1} ({2} ms)",
					result.Succeeded ? "PASS" : "FAIL",
					result.Name,
					(long)result.Elapsed.TotalMilliseconds
				)
			);
			if (result.Message != null)
				foreach (string line in result.Message.Split('\n'))
					writer.WriteLine("          " + line.TrimEnd('\r'));
		}

		private static void WriteRunSummary(TextWriter writer, List<DocumentResult> results)
		{
			int failed = 0;
			foreach (DocumentResult result in results)
				if (!result.Succeeded)
					failed++;

			writer.WriteLine
			(
				String.Format
				(
					"{0} document{1}: {2} passed, {3} failed.",
					results.Count,
					results.Count == 1 ? String.Empty : "s",
					results.Count - failed,
					failed
				)
			);
		}

		private static string SerializeRun(string libraryName, bool isolated, List<DocumentResult> results)
		{
			int failed = 0;
			foreach (DocumentResult result in results)
				if (!result.Succeeded)
					failed++;

			return
				Serialized
				(
					delegate(Utf8JsonWriter writer)
					{
						writer.WriteStartObject();
						writer.WriteBoolean("succeeded", failed == 0);
						writer.WriteString("library", libraryName);
						// What the run shared, because a report of a failure in the shared mode may be about what an
						// earlier document left behind rather than about the document it names.
						writer.WriteString("mode", isolated ? "isolated" : "shared");
						writer.WriteNumber("documentCount", results.Count);
						writer.WriteNumber("passed", results.Count - failed);
						writer.WriteNumber("failed", failed);
						writer.WriteStartArray("documents");
						foreach (DocumentResult result in results)
						{
							writer.WriteStartObject();
							writer.WriteString("name", result.Name);
							writer.WriteBoolean("succeeded", result.Succeeded);
							writer.WriteBoolean("timedOut", result.TimedOut);
							writer.WriteNumber("elapsedMilliseconds", Math.Round(result.Elapsed.TotalMilliseconds, 1));
							WriteStringOrNull(writer, "message", result.Message);
							writer.WriteEndObject();
						}
						writer.WriteEndArray();
						writer.WriteEndObject();
					}
				);
		}

		/// <summary>A directory of this run's own for the engines <c>--isolate</c> starts, outside both of the operator's directories.</summary>
		/// <remarks>
		/// Under the temporary directory rather than under <c>--instance-directory</c>: the point of <c>--isolate</c> is
		/// that a document meets a catalog nothing else has touched, and writing a catalog per document into the instance
		/// directory an operator named would leave the thing it is isolating from behind. It is named in the report so
		/// that a catalog left behind by a run that could not clean up can be found.
		/// </remarks>
		private static string NewIsolationDirectory()
		{
			string result =
				Path.Combine
				(
					Path.GetTempPath(),
					String.Format("dataphor-library-test-{0}-{1:x}", Environment.ProcessId, DateTime.UtcNow.Ticks)
				);
			Directory.CreateDirectory(result);
			return result;
		}

		private static void DeleteTheIsolationDirectory(string directory, TextWriter error)
		{
			try
			{
				Directory.Delete(directory, true);
			}
			catch (Exception exception)
			{
				// Reported rather than raised: the documents have run and their report is the result of the command. A
				// folder that cannot be deleted is one whose assembly this process still has loaded, which only a
				// library with an assembly in it produces.
				error.WriteLine(String.Format("The temporary directory \"{0}\" could not be deleted. {1}", directory, Failure.Describe(exception)));
			}
		}

		#endregion

		#region Library folders on disk

		/// <summary>One library folder as the file system has it, read without a server and without writing anything.</summary>
		private sealed class LibraryFolder
		{
			/// <summary>The folder's name, which is the name a server reads the library as.</summary>
			public string Name;

			/// <summary>The name the descriptor itself declares, which the server ignores. Null where the descriptor could not be read.</summary>
			public string Declared;

			public string Directory;
			public string FileName;

			/// <summary>The descriptor, or null where it could not be read - <see cref="Problem"/> then says why.</summary>
			public Schema.Library Descriptor;

			public string Problem;
		}

		/// <summary>
		/// Every library folder of every directory, in the order the directories were given.
		/// </summary>
		/// <remarks>
		/// The rule is the engine's own, from <c>LibraryUtility.GetAvailableLibraries</c>: a folder of the library
		/// directory whose name is <c>&lt;Name&gt;</c> and which holds <c>&lt;Name&gt;.d4l</c> is the library
		/// <c>&lt;Name&gt;</c>, and a folder that holds no descriptor of its own name is not a library at all.
		/// </remarks>
		private static List<LibraryFolder> ReadLibraryFolders(IEnumerable<string> directories, List<string> problems)
		{
			List<LibraryFolder> result = new List<LibraryFolder>();
			foreach (string directory in directories)
			{
				if (File.Exists(directory))
				{
					problems.Add(String.Format("The library directory \"{0}\" is a file, not a directory.", directory));
					continue;
				}

				if (!Directory.Exists(directory))
				{
					problems.Add(String.Format("The library directory \"{0}\" is not there.", directory));
					continue;
				}

				string[] folders;
				try
				{
					folders = Directory.GetDirectories(directory);
				}
				catch (Exception exception)
				{
					problems.Add(String.Format("The library directory \"{0}\" could not be read. {1}", directory, Failure.Describe(exception)));
					continue;
				}

				Array.Sort(folders, StringComparer.Ordinal);
				foreach (string folder in folders)
				{
					string name = Path.GetFileName(folder);
					string fileName = Path.Combine(folder, name + DescriptorExtension);
					if (!File.Exists(fileName))
						continue;

					LibraryFolder current = new LibraryFolder();
					current.Name = name;
					current.Directory = folder;
					current.FileName = fileName;
					try
					{
						current.Descriptor = ReadDescriptor(fileName);
						current.Declared = current.Descriptor.Name;
					}
					catch (Exception exception)
					{
						current.Problem = Failure.Describe(exception);
					}
					result.Add(current);
				}
			}
			return result;
		}

		/// <summary>Reads one descriptor with the deserializer the server reads it with, and writes nothing at all.</summary>
		/// <remarks>
		/// <para>
		/// <c>LibraryUtility.LoadFromStream</c> and not <c>LibraryUtility.LoadFromFile</c>, although the file is what is
		/// being read. <c>LoadFromFile</c> does two more things that a read-only check must not do: it replaces the name
		/// the descriptor declares with the file's own, which is the difference this verb exists to report, and it reads
		/// the library's suspect-information file through <c>GetInstanceLibraryDirectory</c>, which <strong>creates</strong>
		/// that folder under the instance directory. The deserializer is the same one either way, so a descriptor this
		/// reads is one the server reads.
		/// </para>
		/// </remarks>
		private static Schema.Library ReadDescriptor(string fileName)
		{
			using (FileStream stream = new FileStream(fileName, FileMode.Open, FileAccess.Read))
			{
				Schema.Library result = Schema.LibraryUtility.LoadFromStream(stream);
				if (result == null)
					throw new InvalidOperationException("The file is well formed but is not a library descriptor.");
				return result;
			}
		}

		/// <summary>The library directories the command line names, or the ones the instance it names is configured with.</summary>
		/// <remarks>
		/// Deliberately not <see cref="ConnectionOptions.InProcessConfiguration(ParseResult)"/>, although it resolves the
		/// same thing for the engine that <c>--in-process</c> starts: it reads the instance list through
		/// <c>InstanceManager.LoadConfiguration</c>, which reaches the file through <c>GetInstanceDirectory</c> and so
		/// <strong>creates</strong> the instance folder. A listing must create nothing - the same reason
		/// <c>dataphor server list</c> reads the list the way this does. <c>InstanceManager.InstanceDirectory</c> resolves
		/// the path without creating it, and <c>InstanceConfiguration.Load</c> answers a file that is not there with an
		/// empty configuration, which leaves the default configuration's library directory.
		/// </remarks>
		private static List<string> LibraryDirectoriesOf(ParseResult parseResult, ConnectionOptions connection)
		{
			string[] named = parseResult.GetValue(connection.LibraryDirectory);
			if ((named != null) && (named.Length > 0))
				return Directories(named);

			string instanceName = connection.InstanceNameOf(parseResult);
			InstanceConfiguration list = InstanceConfiguration.Load(Path.Combine(InstanceManager.InstanceDirectory, InstanceManager.InstanceConfigurationFileName));
			ServerConfiguration instance =
				list.Instances.HasInstance(instanceName)
					? list.Instances.GetInstance(instanceName)
					: ServerConfiguration.DefaultInstance(instanceName);
			return Directories((instance.LibraryDirectories ?? String.Empty).Split(';'));
		}

		/// <summary>The paths of <paramref name="values"/> that are not blank, trimmed, in the order given.</summary>
		private static List<string> Directories(IEnumerable<string> values)
		{
			List<string> result = new List<string>();
			foreach (string value in values)
				if (!String.IsNullOrWhiteSpace(value))
					result.Add(value.Trim());
			return result;
		}

		/// <summary>
		/// Whether a server would give a document this name, which is what decides whether anything can ever run the file
		/// it belongs to.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The rule is the Frontend library's own, <c>Document.IsValidDocumentName</c>: the file's name without its
		/// extension is a D4 identifier, or dotted parts each of which is one. A file that fails it is invisible to
		/// <c>Frontend.Documents</c>, so a server never lists it and <c>library test</c> neither runs it nor reports it as
		/// skipped - against a server in another process it cannot see the file at all, which is why this verb, which
		/// reads the folder, is where it is reported.
		/// </para>
		/// <para>
		/// Spelled again here rather than called: that rule is in a library assembly the engine loads, and this program
		/// references no library. What both sides do share is the parser's own <see cref="D4.Parser.IsValidIdentifier"/>,
		/// which the rule is built out of - including its treatment of an empty part, which it accepts, so this agrees with
		/// the engine on an odd name like <c>Report..d4</c> rather than being stricter than it.
		/// </para>
		/// </remarks>
		private static bool IsANameableDocument(string name)
		{
			if (String.IsNullOrEmpty(name))
				return false;

			foreach (string part in name.Split('.'))
				if (!D4.Parser.IsValidIdentifier(part))
					return false;
			return true;
		}

		/// <summary>Every <c>.d4</c> file at the top level of a documents folder, in ordinal order of name.</summary>
		/// <remarks>The extension is compared as a whole, so a <c>.d4c</c> catalog document is not one of these.</remarks>
		private static List<string> ScriptDocumentsOf(string documents)
		{
			List<string> result = new List<string>();
			foreach (string file in Directory.GetFiles(documents))
				if (String.Equals(Path.GetExtension(file), ScriptDocumentExtension, StringComparison.OrdinalIgnoreCase))
					result.Add(file);
			result.Sort(StringComparer.Ordinal);
			return result;
		}

		#endregion

		#region Shared

		private static Option<string> NewOutputOption(string whatItWrites)
		{
			Option<string> result =
				new Option<string>("--output")
				{
					Description =
						"How to write the " + whatItWrites + ": " + ScriptResultWriter.TextFormatName + " (the default)"
							+ " for a person to read, or " + ScriptResultWriter.JsonFormatName + " for one JSON document"
							+ " on standard output and nothing else on standard output."
				};
			result.AcceptOnlyFromAmong(ScriptResultWriter.TextFormatName, ScriptResultWriter.JsonFormatName);
			return result;
		}

		/// <summary>Refuses a positional value that looks like a switch; see <see cref="D4Commands.IsSwitchShaped"/>.</summary>
		private static void RejectSwitchShapedNames<T>(Argument<T> argument, string whatItIs)
		{
			argument.Validators.Add
			(
				delegate(ArgumentResult result)
				{
					foreach (System.CommandLine.Parsing.Token token in result.Tokens)
						if (D4Commands.IsSwitchShaped(token.Value))
							result.AddError(String.Format("\"{0}\" looks like an option rather than {1}. Check the spelling.", token.Value, whatItIs));
				}
			);
		}

		/// <summary>A JSON document written with a JSON writer, so that its shape is stated where it is produced.</summary>
		private static string Serialized(Action<Utf8JsonWriter> write)
		{
			using (MemoryStream stream = new MemoryStream())
			{
				using (Utf8JsonWriter writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false }))
					write(writer);
				return Encoding.UTF8.GetString(stream.ToArray());
			}
		}

		private static void WriteStringOrNull(Utf8JsonWriter writer, string name, string value)
		{
			// Null rather than an empty string, so that "the server does not say" can be told from "it says nothing".
			if (value == null)
				writer.WriteNull(name);
			else
				writer.WriteString(name, value);
		}

		/// <summary>Writes rows as padded columns, the first row being the headings.</summary>
		private static void WriteTable(TextWriter writer, List<string[]> rows)
		{
			if (rows.Count == 0)
				return;

			int[] widths = new int[rows[0].Length];
			foreach (string[] row in rows)
				for (int index = 0; index < row.Length; index++)
					widths[index] = Math.Max(widths[index], (row[index] ?? String.Empty).Length);

			foreach (string[] row in rows)
			{
				StringBuilder line = new StringBuilder();
				for (int index = 0; index < row.Length; index++)
				{
					if (index > 0)
						line.Append("  ");
					// The last column is not padded: trailing spaces are noise in a redirected listing.
					if (index == (row.Length - 1))
						line.Append(row[index] ?? String.Empty);
					else
						line.Append((row[index] ?? String.Empty).PadRight(widths[index]));
				}
				writer.WriteLine(line.ToString().TrimEnd());
			}
		}

		/// <summary>What a text listing shows for something this listing cannot say.</summary>
		private static string Shown(string value)
		{
			return String.IsNullOrEmpty(value) ? String.Empty : value;
		}

		private static string Listed(IEnumerable<string> values)
		{
			List<string> quoted = new List<string>();
			foreach (string value in values)
				quoted.Add("\"" + value + "\"");
			return String.Join(", ", quoted);
		}

		/// <summary>The column's text, or null where the row has no value there or it is empty.</summary>
		private static string TextOrNull(IRow row, string columnName)
		{
			if (!row.HasValue(columnName))
				return null;
			string result = (string)row[columnName];
			return String.IsNullOrEmpty(result) ? null : result;
		}

		/// <summary><paramref name="value"/> as the body of a D4 string literal.</summary>
		/// <remarks>
		/// Every name this file puts into an expression comes from a command line or from a system table, so doubling the
		/// quote is what keeps a name carrying one from changing the expression it is put into.
		/// </remarks>
		private static string Quoted(string value)
		{
			return (value ?? String.Empty).Replace("'", "''");
		}

		/// <summary>Runs <paramref name="work"/> on a process of this session's, and stops that process however it ends.</summary>
		private static T OnAProcess<T>(IServerSession session, Func<IServerProcess, T> work)
		{
			IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
			return ExceptionUtility.RunThenCleanup(() => work(process), () => session.StopProcess(process));
		}

		/// <summary>Opens a cursor over <paramref name="expression"/> and hands each row to <paramref name="read"/>.</summary>
		/// <remarks>
		/// The rows are read out into the caller's own objects inside the cursor, because every D4 value belongs to the
		/// process that produced it - some of them over a stream it owns - so nothing of a row outlives this call.
		/// </remarks>
		private static void ReadRows(IServerProcess process, string expression, Action<IRow> read)
		{
			IServerCursor cursor = process.OpenCursor(expression, null);
			try
			{
				while (cursor.Next())
					using (IRow row = cursor.Select())
						read(row);
			}
			finally
			{
				process.CloseCursor(cursor);
			}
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

		/// <summary>Whether the server has registered the named library.</summary>
		private static bool IsRegistered(IServerSession session, string library)
		{
			return EvaluateBoolean(session, String.Format("exists (LoadedLibraries where Name = '{0}')", Quoted(library)));
		}

		/// <summary>Whether the named library is in the server's library directories, registered or not.</summary>
		private static bool IsAvailable(IServerSession session, string library)
		{
			return EvaluateBoolean(session, String.Format("exists (Libraries where Name = '{0}')", Quoted(library)));
		}

		/// <summary>The version a registered library was registered at, or null where the catalog records none.</summary>
		private static string RegisteredVersionOf(IServerSession session, string library)
		{
			string result = null;
			OnAProcess
			(
				session,
				delegate(IServerProcess process)
				{
					ReadRows
					(
						process,
						String.Format("((LibraryVersions where LibraryName = '{0}') add {{ ToString(Version) VersionText }}) over {{ VersionText }}", Quoted(library)),
						delegate(IRow row) { result = (string)row["VersionText"]; }
					);
					return true;
				}
			);
			return result;
		}

		#endregion
	}
}
