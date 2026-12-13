/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;

using NUnit.Framework;

using Alphora.Dataphor.BOP;
using Alphora.Dataphor.DAE.Device.Catalog;
using Alphora.Dataphor.DAE.Runtime;
using Alphora.Dataphor.DAE.Runtime.Data;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>One registered class: what a D4 <c>class "..."</c> string names, and where it comes from.</summary>
	public sealed class RegisteredClassRow
	{
		public RegisteredClassRow(string name, string library, string assembly)
		{
			Name = name;
			Library = library;
			Assembly = assembly;
		}

		/// <summary>The name a D4 class definition resolves against, for example <c>System.MemoryDevice</c>.</summary>
		public string Name { get; }

		/// <summary>The D4 library whose registration adds it.</summary>
		public string Library { get; }

		/// <summary>The simple name of the assembly whose <c>GetClasses()</c> declares it.</summary>
		public string Assembly { get; }

		/// <summary>The row as the inventory file carries it.</summary>
		public string Text => String.Join("\t", Name, Library, Assembly);
	}

	/// <summary>What one sweep of the runtime layout found.</summary>
	public sealed class RegisteredClassInventory
	{
		public readonly List<RegisteredClassRow> Rows = new List<RegisteredClassRow>();

		/// <summary>What went wrong while sweeping: an assembly that would not load, a <c>GetClasses()</c> that threw, a
		/// registering assembly in <c>bin/</c> or under <c>Libraries/</c> that this sweep's rules do not account for.</summary>
		public readonly List<string> Problems = new List<string>();

		/// <summary>Files looked at, which is every <c>.dll</c> in the layout - most of them third-party and most of the rest not registering.</summary>
		public int FilesScanned;

		/// <summary>Assemblies whose <c>GetClasses()</c> was invoked.</summary>
		public int AssembliesRead;

		public long Milliseconds;
	}

	/// <summary>
	/// The record of which plug-in class names the product accepts: <c>tests/goldens/registered-classes.txt</c>, one row
	/// per class the runtime layout's assemblies register, and the two cases that keep it true.
	/// </summary>
	/// <remarks>
	/// <para>
	/// D4 names a plug-in class as a string - <c>class "System.MemoryDevice"</c>, <c>class "MSSQLDevice.MSSQLDevice"</c>.
	/// The engine resolves that string against one list, <c>ClassLoader.Classes</c>, and the only thing that ever adds to
	/// that list is <c>ClassLoader.RegisterAssembly</c>, which invokes a static <c>GetClasses()</c> on the type an
	/// assembly's <c>DAERegisterAttribute</c> names. A running server publishes the result as the system table
	/// <c>System.RegisteredClasses</c>, and before this fixture that running server was the only place the list existed:
	/// every check that wanted to ask "is this a real class name?" needed a built product and a started engine, which
	/// ruled out the cheap ones - the documentation workflow is standard-library Python on Ubuntu with no .NET at all.
	/// </para>
	/// <para>
	/// The first case writes the list down and compares it character for character, so that a class added or removed
	/// anywhere in the engine or a library is a reviewable diff in a tracked file. The second case pins the part of it a
	/// running engine can confirm: a server with no library at all registers the two engine assemblies against the System
	/// library, so its <c>System.RegisteredClasses</c> must equal the generated System rows exactly. That is what makes
	/// the reflection route trustworthy rather than merely plausible.
	/// </para>
	/// <para>
	/// The remaining rows - the libraries' - cannot be pinned that way, and why not is the reason this inventory is built
	/// from assemblies and not from a server: registering every library the layout carries against a real engine does not
	/// work on a machine without a database. <c>SamplesCorpusTest</c> records the three samples whose registration needs
	/// a running SQL Server, <c>Sample.Shipping</c> among them, each because its registration script starts a device that
	/// opens a connection to a server the sample names. The assembly route reaches the eight classes
	/// <c>Sample.Shipping</c> registers (<c>Shipping.CoordinateSelector</c> and its siblings, measured by this fixture);
	/// a server on a bare machine does not get that far.
	/// </para>
	/// </remarks>
	// NOTE: the inventory covers the layout the suite runs against, so the test-only libraries (LibraryLoadingProbe,
	// TestFramework.Coverage.Base, TestFramework.SQLRecorder) are in it although no installed product carries them. A
	// documentation example naming one of their classes would therefore check out here and fail for a customer. If a page
	// ever names a TestFramework.* or LibraryLoadingProbe.* class, the consumer needs a shipped-only view of this file -
	// installer/image carries which libraries ship.
	// Not [Parallelizable]: this fixture starts a server, and two engines in one process share the engine's static state
	// (see the note on TestServerInstance).
	[TestFixture]
	public class RegisteredClassInventoryTest : InProcessTestFixture
	{
		/// <summary>Set to 1 to write the inventory instead of comparing it; see AGENTS.md "Build and test".</summary>
		public const string UpdateVariable = "DATAPHOR_UPDATE_REGISTERED_CLASSES";

		/// <summary>The inventory's file name under <see cref="TestEnvironment.GoldensDirectory"/>.</summary>
		public const string InventoryFileName = "registered-classes.txt";

		/// <summary>
		/// The header the file carries. A line starting with <c>#</c> is a comment and a blank line is ignored, the shape
		/// <c>installer/image/installed-docs.txt</c> already uses, so a consumer skips the header with one rule.
		/// </summary>
		private const string Header =
			"# The classes the runtime layout's assemblies register: the list ClassLoader.Classes holds, which is what a\n" +
			"# D4 `class \"...\"` string resolves against. Tab separated - the class name, the library whose registration\n" +
			"# adds it, the assembly whose GetClasses() declares it. A line starting with # is a comment; blank lines are\n" +
			"# ignored. Only the first column is needed to check a name; the other two turn \"that name is not registered\"\n" +
			"# into \"that name is not registered, and the library you would expect it from registers these instead\".\n" +
			"# Generated. Do not edit by hand - see RegisteredClassInventoryTest and AGENTS.md \"Build and test\".\n";

		/// <summary>How many of a set a failure message names before it stops.</summary>
		private const int ReportLimit = 20;

		private static bool Updating
		{
			get { return Environment.GetEnvironmentVariable(UpdateVariable) == "1"; }
		}

		private static string InventoryPath
		{
			get { return Path.Combine(TestEnvironment.GoldensDirectory, InventoryFileName); }
		}

		/// <summary>
		/// The two assemblies the System library registers, asked of the product rather than spelled:
		/// <c>Engine.LoadSystemAssemblies</c> registers <c>typeof(Engine).Assembly</c> and
		/// <c>Server.LoadSystemAssemblies</c> adds <c>typeof(Server).Assembly</c>, and those two calls are the whole of
		/// the System library's registration.
		/// </summary>
		/// <remarks>
		/// Read through the default context, where this test process already runs on them, rather than out of the layout:
		/// the same assembly reached both ways is two loaded images (<see cref="EngineResourceTest"/>'s remarks say why
		/// that matters), and the layout's copies are the same build. It also means the System rows this fixture
		/// generates and the ones the engine case reads back come from one image, which is what lets that case compare
		/// them for equality rather than for similarity.
		/// </remarks>
		private static Assembly[] EngineAssemblies => new Assembly[] { typeof(Engine).Assembly, typeof(Server).Assembly };

		#region Generation

		// One sweep for the whole fixture: both cases read the same result, and Lazy<T> caches a failure as well, so a
		// run whose runtime layout was not built fails both cases with the one reason.
		private static readonly Lazy<RegisteredClassInventory> _inventory = new Lazy<RegisteredClassInventory>(Sweep);

		private static RegisteredClassInventory Inventory => _inventory.Value;

		/// <summary>
		/// Every registering assembly in the runtime layout, and the classes each declares.
		/// </summary>
		/// <remarks>
		/// The filter is the attribute, not a list of names, because a library folder is named after the D4 library and
		/// need not match the assembly in it - MSSQLDevice carries AlphoraMSSQLDevice.dll, TestFramework.Coverage.Base
		/// carries Alphora.Dataphor.DAE.Diagnostics.dll - and because several library folders hold third-party assemblies
		/// beside their own. The attribute is read out of the file's metadata rather than by loading every assembly - see
		/// <see cref="DeclaresARegistration"/> for why - because the layout holds 240 .dll files (measured 2026-12-13,
		/// the same count in both configurations) and all but seventeen of them are third-party or native.
		/// </remarks>
		private static RegisteredClassInventory Sweep()
		{
			// Touched once, before anything else, so that a run whose runtime layout was not built fails with the reason
			// TestFixtureEnvironment gives rather than with a sweep that found nothing. EngineResourceTest does it so.
			Assert.That(TestEnvironment.LibrariesDirectory, Is.Not.Null);

			System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
			RegisteredClassInventory result = new RegisteredClassInventory();

			foreach (Assembly assembly in EngineAssemblies)
				Collect(result, assembly, Engine.SystemLibraryName);

			foreach (string path in LayoutAssemblyFiles(TestEnvironment.LibrariesDirectory))
			{
				result.FilesScanned++;
				if (!DeclaresARegistration(path))
					continue;
				Assembly assembly;
				try
				{
					assembly = LayoutAssemblies.Load(path);
				}
				catch (Exception exception)
				{
					// Reported rather than thrown, so that one run says this about every assembly rather than only the
					// first - and never swallowed, because a short inventory makes a consumer of this file report class
					// names as unregistered that the product accepts.
					result.Problems.Add(String.Format("{0}: will not load: {1}", path, Describe(exception)));
					continue;
				}
				string library = LibraryOf(path);
				CheckTheLibraryDescriptor(result, path, library);
				Collect(result, assembly, library);
			}

			CheckTheBinFolder(result);

			result.Milliseconds = watch.ElapsedMilliseconds;
			TestContext.Progress.WriteLine
			(
				"Registered class inventory: {0} class(es) from {1} assembl(ies), {2} .dll file(s) scanned, {3} problem(s), {4} ms.",
				result.Rows.Count, result.AssembliesRead, result.FilesScanned, result.Problems.Count, result.Milliseconds
			);
			return result;
		}

		/// <summary>Every <c>.dll</c> under <paramref name="directory"/>, ordinal by path so that a sweep is the same on every machine.</summary>
		/// <remarks>
		/// Only <c>.dll</c>: a registration lives in managed code and the layout's programs are an apphost beside a
		/// <c>.dll</c> of their own, so an <c>.exe</c> here is the native host.
		/// </remarks>
		private static IEnumerable<string> LayoutAssemblyFiles(string directory)
		{
			return
				Directory.GetFiles(directory, "*.dll", SearchOption.AllDirectories)
					.OrderBy(path => path, StringComparer.Ordinal);
		}

		/// <summary>The library a layout file belongs to: the <c>Libraries/&lt;folder&gt;</c> it is in.</summary>
		private static string LibraryOf(string path)
		{
			string librariesDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(TestEnvironment.LibrariesDirectory));
			string relative = Path.GetRelativePath(librariesDirectory, Path.GetFullPath(path));
			return relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
		}

		/// <summary>
		/// Checks the sweep's rule for <c>bin/</c> against the layout: a registering assembly there is one of the two the
		/// System library registers, or a copy of a library's assembly that a program beside it needs.
		/// </summary>
		/// <remarks>
		/// <c>bin/</c> is not swept for rows, because the engine does not register what is in it: it registers the two
		/// assemblies <see cref="EngineAssemblies"/> names and nothing else, and a library registers the assemblies its
		/// <c>.d4l</c> names out of its own folder. The one registering assembly in <c>bin/</c> that is neither is
		/// <c>Alphora.Dataphor.DAE.Connection.PGSQL</c>, which the layout puts there as well because the PostgreSQL
		/// catalog store needs it - its classes are in the inventory through <c>Libraries/PGSQLConnection</c>, where the
		/// library registers them from. So the rule is checked rather than assumed: a registering assembly appearing in
		/// <c>bin/</c> with no counterpart under <c>Libraries/</c> would be one the inventory silently leaves out.
		/// </remarks>
		private static void CheckTheBinFolder(RegisteredClassInventory inventory)
		{
			HashSet<string> engineFileNames =
				new HashSet<string>(EngineAssemblies.Select(assembly => assembly.GetName().Name + ".dll"), StringComparer.OrdinalIgnoreCase);

			foreach (string path in LayoutAssemblyFiles(TestEnvironment.BinDirectory))
			{
				inventory.FilesScanned++;
				if (!DeclaresARegistration(path))
					continue;
				string fileName = Path.GetFileName(path);
				if (engineFileNames.Contains(fileName))
					continue;
				if (Directory.GetFiles(TestEnvironment.LibrariesDirectory, fileName, SearchOption.AllDirectories).Length == 0)
					inventory.Problems.Add
					(
						String.Format
						(
							"{0} registers classes, is in the layout's bin folder, is neither of the engine assemblies the System library registers ({1}) and has no copy under Libraries - so no library registers it and this inventory leaves its classes out. Decide which library owns it and give this sweep the rule.",
							fileName, String.Join(", ", engineFileNames.OrderBy(name => name, StringComparer.Ordinal))
						)
					);
			}
		}

		/// <summary>
		/// Checks the sweep's rule for a library folder against the library's own descriptor: an assembly whose classes
		/// this inventory attributes to a library is one that library registers.
		/// </summary>
		/// <remarks>
		/// The sweep finds a registering assembly by where the file sits and what attribute it carries; a server registers
		/// the files the library's <c>.d4l</c> marks <c>isassembly</c> whose environments admit <c>WindowsServer</c>, and
		/// nothing else (<c>LibraryUtility.RegisterLibraryAssemblies</c>). The two agree for all fifteen library assemblies
		/// in the layout today, and this is what says so on the day they stop. An assembly a build drops into a library
		/// folder - or into a folder beneath one - without the descriptor declaring it would otherwise put classes in this
		/// file that no server registers, which is the one error the file must not make: a consumer would accept a class
		/// name the product rejects, and answering that question without a server is what the file is for. The descriptor
		/// is read with the product's own deserializer rather than as XML, for the same reason the System library's two
		/// assemblies are asked of the product rather than spelled.
		/// </remarks>
		private static void CheckTheLibraryDescriptor(RegisteredClassInventory inventory, string path, string library)
		{
			string descriptorName = Schema.LibraryUtility.GetFileName(library);
			string descriptor = Path.Combine(TestEnvironment.LibrariesDirectory, library, descriptorName);
			if (!File.Exists(descriptor))
			{
				inventory.Problems.Add(String.Format("{0} registers classes and this sweep attributes them to library {1}, which has no {2} - so there is no library to register it and those rows do not belong in the file.", path, library, descriptorName));
				return;
			}

			Schema.Library declared;
			try
			{
				using (FileStream stream = File.OpenRead(descriptor))
					declared = Schema.LibraryUtility.LoadFromStream(stream);
			}
			catch (Exception exception)
			{
				// Reported rather than thrown, as the load and the invoke above are, so that one run says this about every
				// library rather than only the first.
				inventory.Problems.Add(String.Format("{0}: will not read: {1}", descriptor, Describe(exception)));
				return;
			}
			if (declared == null)
			{
				inventory.Problems.Add(String.Format("{0}: is not a library descriptor.", descriptor));
				return;
			}

			List<string> serverAssemblies = new List<string>();
			foreach (Schema.FileReference file in declared.Files)
				if (file.IsAssembly && ((file.Environments.Count == 0) || file.Environments.Contains(Schema.Environments.WindowsServer)))
					serverAssemblies.Add(Path.GetFileName(file.FileName));

			string fileName = Path.GetFileName(path);
			if (!serverAssemblies.Contains(fileName, StringComparer.OrdinalIgnoreCase))
				inventory.Problems.Add
				(
					String.Format
					(
						"{0} registers classes, and library {1}'s descriptor does not declare it as an assembly a server loads - it declares {2} - so a server registers nothing from it, while this sweep put its classes in the file against that library. Either the build put the file there without declaring it, or this sweep's rule has to change.",
						fileName, library, serverAssemblies.Count == 0 ? "no server assembly at all" : String.Join(", ", serverAssemblies.OrderBy(name => name, StringComparer.Ordinal))
					)
				);
		}

		/// <summary>Whether the file at <paramref name="path"/> carries an assembly-level <see cref="DAERegisterAttribute"/>.</summary>
		/// <remarks>
		/// Read out of the metadata rather than by loading the assembly, so that the 200-odd third-party and native files
		/// in the layout are never loaded into this process at all: most of them would load, but each one loaded is an
		/// image this process holds and a dependency graph it has to resolve, for a question the metadata answers.
		/// </remarks>
		private static bool DeclaresARegistration(string path)
		{
			try
			{
				using (FileStream stream = File.OpenRead(path))
					using (PEReader peReader = new PEReader(stream))
					{
						if (!peReader.HasMetadata)
							return false;
						MetadataReader reader = peReader.GetMetadataReader();
						if (!reader.IsAssembly)
							return false;
						foreach (CustomAttributeHandle handle in reader.GetAssemblyDefinition().GetCustomAttributes())
							if (String.Equals(AttributeTypeName(reader, reader.GetCustomAttribute(handle)), typeof(DAERegisterAttribute).FullName, StringComparison.Ordinal))
								return true;
						return false;
					}
			}
			catch (BadImageFormatException)
			{
				// Not a PE file at all, which HasMetadata throws on rather than answering false: the layout carries the
				// Linux (ELF) and macOS (Mach-O) builds of SQLite.Interop.dll under bin\runtimes\. ThirdPartyResourceTest
				// in tests/UI.Tests catches the same thing in the same place for the same reason.
				return false;
			}
		}

		/// <summary>The full name of the type one custom attribute is of, or null if its metadata does not say directly.</summary>
		/// <remarks>
		/// An attribute whose type is in another assembly reaches its constructor through a member reference; one whose
		/// type is in this assembly reaches it through a method definition. Nothing else is expected, and an attribute of
		/// any other shape is not the one being looked for.
		/// </remarks>
		private static string AttributeTypeName(MetadataReader reader, CustomAttribute attribute)
		{
			switch (attribute.Constructor.Kind)
			{
				case HandleKind.MemberReference:
					MemberReference reference = reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor);
					if (reference.Parent.Kind != HandleKind.TypeReference)
						return null;
					TypeReference typeReference = reader.GetTypeReference((TypeReferenceHandle)reference.Parent);
					return Qualify(reader.GetString(typeReference.Namespace), reader.GetString(typeReference.Name));

				case HandleKind.MethodDefinition:
					MethodDefinition definition = reader.GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor);
					TypeDefinition typeDefinition = reader.GetTypeDefinition(definition.GetDeclaringType());
					return Qualify(reader.GetString(typeDefinition.Namespace), reader.GetString(typeDefinition.Name));

				default:
					return null;
			}
		}

		private static string Qualify(string namespaceName, string name)
		{
			return String.IsNullOrEmpty(namespaceName) ? name : namespaceName + "." + name;
		}

		/// <summary>Adds every class <paramref name="assembly"/> declares to <paramref name="inventory"/>, against <paramref name="library"/>.</summary>
		private static void Collect(RegisteredClassInventory inventory, Assembly assembly, string library)
		{
			string assemblyName = assembly.GetName().Name;
			SettingsList classes;
			try
			{
				classes = GetClasses(assembly);
			}
			catch (Exception exception)
			{
				// Reported, never swallowed: see the sweep above. An assembly whose GetClasses() throws here is one whose
				// registration would fail in a server too, so a short inventory would be hiding a broken library.
				inventory.Problems.Add(String.Format("{0} (library {1}): its GetClasses() failed: {2}", assemblyName, library, Describe(exception)));
				return;
			}

			inventory.AssembliesRead++;
			foreach (SettingsItem setting in classes.Values)
				inventory.Rows.Add(new RegisteredClassRow(setting.Name, library, assemblyName));
		}

		/// <summary>
		/// What an assembly's registration declares, reached the way <c>ClassLoader.RegisterAssembly</c> reaches it: the
		/// type its <see cref="DAERegisterAttribute"/> names, and that type's static <c>GetClasses()</c>.
		/// </summary>
		/// <remarks>
		/// The two halves of <c>ClassLoader</c> this mirrors (<c>GetRegisterClassName</c> and <c>GetClassList</c>) are
		/// private and take a running catalog's assemblies, so they cannot be called from here; the method name is the
		/// product's own constant all the same, so a rename moves both together.
		/// </remarks>
		private static SettingsList GetClasses(Assembly assembly)
		{
			object[] attributes = assembly.GetCustomAttributes(typeof(DAERegisterAttribute), false);
			if (attributes.Length != 1)
				throw new InvalidOperationException(String.Format("It carries {0} DAERegister attributes; the metadata sweep found one.", attributes.Length));

			string className = ((DAERegisterAttribute)attributes[0]).RegisterClassName;
			Type type = assembly.GetType(className, true);
			MethodInfo method = type.GetMethod(ClassLoader.DAERegisterGetClassesMethodName);
			if (method == null)
				throw new InvalidOperationException(String.Format("Its registration type {0} has no {1} method.", className, ClassLoader.DAERegisterGetClassesMethodName));

			try
			{
				SettingsList classes = (SettingsList)method.Invoke(null, new object[] { });
				if (classes == null)
					throw new InvalidOperationException(String.Format("Its registration type {0}'s {1} answered null.", className, ClassLoader.DAERegisterGetClassesMethodName));
				return classes;
			}
			catch (TargetInvocationException exception)
			{
				// Unwrapped: the reason is the inner exception, and a reader of the failure wants that rather than
				// "Exception has been thrown by the target of an invocation".
				throw exception.InnerException ?? exception;
			}
		}

		/// <summary>An exception and its chain in one line, with the per-type reasons a failed GetTypes() keeps out of its own message.</summary>
		private static string Describe(Exception exception)
		{
			StringBuilder builder = new StringBuilder();
			for (Exception current = exception; current != null; current = current.InnerException)
			{
				if (builder.Length > 0)
					builder.Append(" -> ");
				builder.AppendFormat("{0}: {1}", current.GetType().Name, current.Message);

				// GetTypes() on an assembly whose dependencies cannot be found says nothing in its own message: the reason
				// is one per type in LoaderExceptions, and they repeat, so the distinct ones are what is worth printing.
				ReflectionTypeLoadException typeLoad = current as ReflectionTypeLoadException;
				if (typeLoad != null)
					foreach (string reason in typeLoad.LoaderExceptions.Where(inner => inner != null).Select(inner => inner.GetType().Name + ": " + inner.Message).Distinct(StringComparer.Ordinal).Take(3))
						builder.AppendFormat(" [{0}]", reason);
			}
			return builder.ToString();
		}

		#endregion

		#region The file

		/// <summary>The inventory as the file carries it: the header, then one row per class, sorted by name and then by library.</summary>
		/// <remarks>
		/// Ordinal sorting and an explicit newline, rather than a culture-aware comparison and the platform's line ending:
		/// either of those would make the file churn when it is generated on a different machine. LF and no byte-order
		/// mark is the convention of the golden tree (<c>.gitattributes</c> checks <c>tests/goldens/**</c> out with LF)
		/// and what a Python consumer reads without thinking about it.
		/// </remarks>
		private static string Render(RegisteredClassInventory inventory)
		{
			StringBuilder builder = new StringBuilder(Header);
			foreach (RegisteredClassRow row in Sorted(inventory.Rows))
				builder.Append(row.Text).Append('\n');
			return builder.ToString();
		}

		private static IEnumerable<RegisteredClassRow> Sorted(IEnumerable<RegisteredClassRow> rows)
		{
			return
				rows
					.OrderBy(row => row.Name, StringComparer.Ordinal)
					.ThenBy(row => row.Library, StringComparer.Ordinal);
		}

		/// <summary>The rows of a rendered inventory, header and blank lines dropped: the shape a consumer reads.</summary>
		private static List<string> RowLines(string text)
		{
			return
				text
					.Split('\n')
					.Where(line => line.Length > 0 && !line.StartsWith("#", StringComparison.Ordinal))
					.ToList();
		}

		/// <summary>
		/// The inventory file is what the runtime layout registers, character for character.
		/// </summary>
		/// <remarks>
		/// One case rather than one per assembly: the sweep answers every question in one walk, and the soundness checks
		/// below are about the sweep as a whole. The soundness checks come first, because a sweep that went short would
		/// otherwise be reported as a file that needs rewriting.
		/// </remarks>
		[Test]
		public void TheInventoryIsWhatTheRuntimeLayoutRegisters()
		{
			RegisteredClassInventory inventory = Inventory;
			List<string> problems = new List<string>(inventory.Problems);

			// A sweep that found nothing, or one that missed an engine assembly, would compare an empty file with an
			// empty file and report a pass. Asserted rather than assumed for that reason.
			if (inventory.Rows.Count == 0)
				problems.Add("the sweep found no registered class at all.");
			foreach (Assembly assembly in EngineAssemblies)
				if (!inventory.Rows.Any(row => String.Equals(row.Assembly, assembly.GetName().Name, StringComparison.Ordinal)))
					problems.Add(String.Format("the sweep found no class registered by {0}, which the System library registers.", assembly.GetName().Name));

			// A name registered twice would be rejected by a server - BaseObjects.Validate raises DuplicateObjectName -
			// so the generator must report the conflict rather than write a duplicate row. There is none today; this is
			// what says so on the day one appears, instead of a customer's server failing to start.
			foreach (IGrouping<string, RegisteredClassRow> duplicate in inventory.Rows.GroupBy(row => row.Name, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1).Take(ReportLimit))
				problems.Add
				(
					String.Format
					(
						"the class name \"{0}\" is registered {1} times, by {2}. A server would reject the second.",
						duplicate.Key, duplicate.Count(), String.Join(" and ", duplicate.Select(row => row.Assembly + " (library " + row.Library + ")"))
					)
				);

			string generated = Render(inventory);
			if (Updating)
			{
				Directory.CreateDirectory(Path.GetDirectoryName(InventoryPath));
				File.WriteAllText(InventoryPath, generated, new UTF8Encoding(false));
				Assert.Fail(String.Format("{0}=1: wrote {1} with {2} row(s). An update run always fails, so that it cannot be mistaken for a passing one - the diff is the review, so read it before committing it.{3}", UpdateVariable, InventoryFileName, inventory.Rows.Count, Report(problems)));
			}

			if (!File.Exists(InventoryPath))
				problems.Add(String.Format("there is no \"{0}\". Create it by running with {1}=1.", InventoryFileName, UpdateVariable));
			else
			{
				string existing = File.ReadAllText(InventoryPath);
				if (!String.Equals(existing, generated, StringComparison.Ordinal))
					problems.AddRange(Differences(RowLines(existing), RowLines(generated)));
			}

			Assert.That(problems, Is.Empty, String.Format("{0} does not say what the runtime layout registers. Run with {1}=1 to rewrite it, then read the diff before committing it.{2}", InventoryFileName, UpdateVariable, Report(problems)));
		}

		/// <summary>How the file's rows and the generated rows differ, as lines for a failure message.</summary>
		/// <remarks>
		/// Reported as rows gained and rows lost rather than as the first differing character: the file is a sorted list,
		/// so one class added at the top would otherwise be reported as every line after it differing.
		/// </remarks>
		private static IEnumerable<string> Differences(List<string> existing, List<string> generated)
		{
			List<string> result = new List<string>();
			string[] onlyInTheFile = existing.Except(generated, StringComparer.Ordinal).ToArray();
			string[] onlyGenerated = generated.Except(existing, StringComparer.Ordinal).ToArray();

			foreach (string row in onlyInTheFile.Take(ReportLimit))
				result.Add(String.Format("the file has a row the layout does not register: {0}", row.Replace("\t", " | ")));
			if (onlyInTheFile.Length > ReportLimit)
				result.Add(String.Format("...and {0} more row(s) the layout does not register.", onlyInTheFile.Length - ReportLimit));

			foreach (string row in onlyGenerated.Take(ReportLimit))
				result.Add(String.Format("the layout registers a class the file does not have: {0}", row.Replace("\t", " | ")));
			if (onlyGenerated.Length > ReportLimit)
				result.Add(String.Format("...and {0} more class(es) the file does not have.", onlyGenerated.Length - ReportLimit));

			// Equal sets, different text: the order or the header changed, which is still a file that is not what this
			// fixture writes.
			if (result.Count == 0)
				result.Add("the file holds the same rows in a different order, or its header differs.");
			return result;
		}

		#endregion

		#region The running engine

		/// <summary>
		/// The System-library rows are what a running engine registers, exactly.
		/// </summary>
		/// <remarks>
		/// This fixture's server carries no library at all (<c>InProcessTestFixture.Libraries</c> is empty), so
		/// everything its <c>System.RegisteredClasses</c> holds was registered by the two engine assemblies against the
		/// System library - which is the part of the inventory the reflection route can be held against a real one. One
		/// engine start, no library registration, no library folder to copy.
		/// </remarks>
		[Test]
		public void TheSystemLibraryRowsAreWhatARunningEngineRegisters()
		{
			RegisteredClassInventory inventory = Inventory;
			Assert.That(inventory.Problems, Is.Empty, String.Format("the sweep of the runtime layout did not complete, so there is nothing to compare.{0}", Report(inventory.Problems)));

			List<string> problems = new List<string>();
			List<RegisteredClassRow> engineRows = EngineRegisteredClasses();

			// Every row, not only the System ones, so that a row against some other library - which this server has none
			// of - is reported rather than filtered away.
			foreach (RegisteredClassRow row in engineRows.Where(row => !String.Equals(row.Library, Engine.SystemLibraryName, StringComparison.Ordinal)).Take(ReportLimit))
				problems.Add(String.Format("the engine registers {0} against library {1}, but this server carries no library.", row.Name, row.Library));

			string[] expected = Sorted(inventory.Rows.Where(row => String.Equals(row.Library, Engine.SystemLibraryName, StringComparison.Ordinal))).Select(row => row.Text).ToArray();
			string[] actual = Sorted(engineRows).Select(row => row.Text).ToArray();

			foreach (string row in expected.Except(actual, StringComparer.Ordinal).Take(ReportLimit))
				problems.Add(String.Format("the sweep says the System library registers {0}, and the engine does not.", row.Replace("\t", " | ")));
			foreach (string row in actual.Except(expected, StringComparer.Ordinal).Take(ReportLimit))
				problems.Add(String.Format("the engine registers {0}, and the sweep does not.", row.Replace("\t", " | ")));

			Assert.That(problems, Is.Empty, String.Format("the generated System-library rows ({0}) are not what a bare engine registers ({1}).{2}", expected.Length, actual.Length, Report(problems)));
		}

		/// <summary>What this fixture's server says it has registered, as the same rows the inventory is made of.</summary>
		private List<RegisteredClassRow> EngineRegisteredClasses()
		{
			List<RegisteredClassRow> result = new List<RegisteredClassRow>();
			IServerCursor cursor = Process.OpenCursor("select System.RegisteredClasses", null);
			try
			{
				while (cursor.Next())
					using (IRow row = cursor.Select())
						result.Add
						(
							new RegisteredClassRow
							(
								(string)row["Name"],
								(string)row["Library_Name"],
								// The table carries the assembly's full name; the inventory's column is the simple name,
								// which is what a reader recognizes and what a file name in the layout matches.
								AssemblyNameUtility.GetName((string)row["Assembly_Name"])
							)
						);
			}
			finally
			{
				Process.CloseCursor(cursor);
			}
			return result;
		}

		#endregion

		/// <summary>The problems a failure message names, one per line, up to <see cref="ReportLimit"/> of them.</summary>
		private static string Report(IEnumerable<string> problems)
		{
			List<string> listed = problems.Take(ReportLimit).ToList();
			int total = problems.Count();
			StringBuilder builder = new StringBuilder();
			foreach (string problem in listed)
				builder.Append(Environment.NewLine).Append("  ").Append(problem);
			if (total > listed.Count)
				builder.Append(Environment.NewLine).AppendFormat("  ...and {0} more.", total - listed.Count);
			return builder.ToString();
		}
	}
}
