/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml;
using System.Xml.Linq;

using Alphora.Dataphor.Frontend.Client;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The repository this test assembly was built from. Fixtures here read source files - the shipped node-type table,
	/// the form documents - because those are compatibility surfaces rather than build outputs, and none of them may
	/// spell a path: the project file records the root in an <see cref="AssemblyMetadataAttribute"/> and this reads it
	/// back. <c>TestEnvironment</c> in <c>DAE.Server.Tests</c> is the same mechanism for that assembly.
	/// </summary>
	internal static class TestRepository
	{
		/// <summary>The AssemblyMetadata key UI.Tests.csproj records the repository root under.</summary>
		private const string DirectoryMetadataKey = "DataphorRepositoryDir";

		private static readonly Lazy<string> _directory = new Lazy<string>(FindDirectory);

		public static string Directory
		{
			get { return _directory.Value; }
		}

		/// <summary>A repository-relative path, forward slashes and all, as a path on this machine.</summary>
		public static string Resolve(string relativePath)
		{
			return Path.Combine(Directory, relativePath.Replace('/', Path.DirectorySeparatorChar));
		}

		/// <summary>
		/// The C# this product is built from, as checked in, under each repository-relative root given. Ordinal order,
		/// so that a fixture recording what it found records the same order on every machine.
		/// </summary>
		/// <remarks>
		/// A copy under obj or bin is a build output and would be counted twice. The enumeration is qualified because
		/// <see cref="Directory"/> here is this class's own string property, which hides System.IO.Directory.
		/// </remarks>
		public static IEnumerable<string> CheckedInSources(params string[] roots)
		{
			char separator = Path.DirectorySeparatorChar;
			return
				roots
					.SelectMany(root => System.IO.Directory.EnumerateFiles(Resolve(root), "*.cs", SearchOption.AllDirectories))
					.Where(path => !path.Contains(separator + "obj" + separator) && !path.Contains(separator + "bin" + separator))
					.OrderBy(path => path, StringComparer.Ordinal);
		}

		/// <summary>A path on this machine as the repository-relative path a fixture reports it by.</summary>
		public static string RelativePath(string path)
		{
			return Path.GetRelativePath(Directory, path).Replace(Path.DirectorySeparatorChar, '/');
		}

		/// <remarks>
		/// Thrown rather than asserted, as the sibling in DAE.Server.Tests throws: an unrecorded root is a project built
		/// the wrong way rather than a failed expectation, and this is reached from a TestCaseSource, where an assertion
		/// failure is reported as a discovery error with no case to name.
		/// </remarks>
		private static string FindDirectory()
		{
			string directory =
				typeof(TestRepository).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
					.Where(attribute => attribute.Key == DirectoryMetadataKey)
					.Select(attribute => attribute.Value)
					.FirstOrDefault();
			if (String.IsNullOrEmpty(directory))
				throw new InvalidOperationException(String.Format("The test assembly does not record the repository directory (AssemblyMetadata \"{0}\"). Build it through its project file: dotnet build Dataphor.slnx", DirectoryMetadataKey));
			return directory;
		}
	}

	/// <summary>
	/// The shipped node-type table, which maps the short element names a form document uses to classes in the two
	/// Frontend client assemblies. Read from the repository rather than the runtime layout because it is a source file
	/// and a compatibility surface - an application's form documents name its entries.
	/// </summary>
	/// <remarks>
	/// The document holds <c>&lt;namespace&gt;</c> elements with no root, because the server composes the per-library
	/// documents: <c>Frontend.GetNodeTypes</c> concatenates them inside one <c>&lt;nodetypes&gt;</c> element before a
	/// client loads the result. So anything reading the file has to add that element, and the two spellings must not
	/// drift apart - which is why they are here and not in a fixture.
	/// </remarks>
	internal static class NodeTypes
	{
		public const string DocumentPath = "libraries/Frontend/Documents/Windows.NodeTypes.dnt";

		private const string RootOpen =
			"<?xml version=\"1.0\" encoding=\"utf-8\" ?> <nodetypes xmlns=\"http://www.alphora.com/schemas/nodetypes\">";

		private const string RootClose = "</nodetypes>";

		/// <summary>The document's own text, without the root element.</summary>
		public static string ReadDocument()
		{
			string path = TestRepository.Resolve(DocumentPath);
			if (!File.Exists(path))
				throw new InvalidOperationException(String.Format("The shipped node-type table \"{0}\" is not in the repository.", path));
			return File.ReadAllText(path);
		}

		/// <summary>The document inside the root element, which is the XML a client loads.</summary>
		public static string ReadWrappedDocument()
		{
			return RootOpen + ReadDocument() + RootClose;
		}

		/// <summary>The table, loaded the way a client loads it.</summary>
		public static NodeTypeTable Load()
		{
			NodeTypeTable table = new NodeTypeTable();
			table.LoadFromString(ReadWrappedDocument());
			return table;
		}
	}

	/// <summary>
	/// The form documents the repository ships, as repository-relative paths. Three fixtures walk them and this is the
	/// walk: <see cref="FormDocumentNodeTreeTest"/> turns each document into a node tree,
	/// <see cref="FormDocumentRoundTripTest"/> puts each tree back through the serializer the form designer saves with,
	/// and <see cref="FormDocumentScriptTest"/> compiles the C# every scripted document carries. The corpus counts stay
	/// in the node-tree fixture, so that there is still exactly one place which notices a document arriving or leaving;
	/// the scripted counts are the script fixture's own, being a different question about the same walk.
	/// </summary>
	/// <remarks>
	/// The same walk as <c>FormDocumentCorpusTest.EnumerateFormDocuments</c> in <c>DAE.Server.Tests</c>, duplicated
	/// rather than shared because a test assembly must not reference another one. <c>tests/TestFixtures</c>
	/// (<c>Dataphor.TestFixtures</c>) is where it goes if a third consumer wants it; it holds the server fixtures the two
	/// test projects share and nothing that reads the repository, so moving the walk there would be the first of its kind
	/// rather than a tidy-up.
	/// </remarks>
	internal static class FormDocumentCorpus
	{
		public const string FormExtension = ".dfd";

		public const string CustomizationExtension = ".dfdx";

		public static bool IsCustomization(string path)
		{
			return path.EndsWith(CustomizationExtension, StringComparison.OrdinalIgnoreCase);
		}

		/// <summary>
		/// The form documents and customizations of every library folder directly under <c>libraries</c>,
		/// <c>samples</c> and <c>tests/libraries</c>, as repository-relative paths with forward slashes.
		/// </summary>
		public static List<string> Enumerate()
		{
			string repository = TestRepository.Directory;
			List<string> result = new List<string>();
			foreach (string root in new[] { "libraries", "samples", Path.Combine("tests", "libraries") })
			{
				string rootDirectory = Path.Combine(repository, root);
				if (!Directory.Exists(rootDirectory))
					continue;
				foreach (string libraryDirectory in Directory.EnumerateDirectories(rootDirectory))
				{
					string documentsDirectory = Path.Combine(libraryDirectory, "Documents");
					if (!Directory.Exists(documentsDirectory))
						continue;
					foreach (string file in Directory.EnumerateFiles(documentsDirectory, "*", SearchOption.AllDirectories))
					{
						string extension = Path.GetExtension(file);
						if (String.Equals(extension, FormExtension, StringComparison.OrdinalIgnoreCase) || String.Equals(extension, CustomizationExtension, StringComparison.OrdinalIgnoreCase))
							result.Add(Path.GetRelativePath(repository, file).Replace('\\', '/'));
					}
				}
			}
			result.Sort(StringComparer.OrdinalIgnoreCase);
			return result;
		}

		/// <summary>
		/// The form documents alone. A customization is a different format - a <c>&lt;dilx&gt;</c> wrapper over an
		/// ancestor expression and a difference document - and merging one needs a server to resolve the expression, so
		/// neither fixture here opens one. <c>FormCustomizationTest</c> in <c>DAE.Server.Tests</c> merges all of them
		/// against a real server.
		/// </summary>
		public static List<string> EnumerateForms()
		{
			return Enumerate().Where(path => !IsCustomization(path)).ToList();
		}

		/// <summary>
		/// The element names a document carries a client-compiled script under. A <c>datascriptaction</c> and a
		/// <c>dataconditionalaction</c> carry <strong>D4</strong>, which a server process prepares and the client never
		/// compiles, so neither is here - and neither can be looked for with a substring search, <c>dataconditionalaction</c>
		/// ending in <c>conditionalaction</c>.
		/// </summary>
		public static readonly string[] ScriptElementNames = new[] { "scriptaction", "conditionalaction" };

		/// <summary>
		/// The elements of a document that carry a script the client compiles, found by matching element
		/// <em>local</em> names against <see cref="ScriptElementNames"/>.
		/// </summary>
		/// <remarks>
		/// Read as text rather than through an XML reader over the path, for the reason
		/// <see cref="FormDocumentNodeTreeTest"/> records: all but two documents in the tree declare
		/// <c>encoding="utf-16"</c> while holding single-byte text, so a reader that honours the declaration refuses
		/// the file. A document this cannot parse is reported as carrying none, which would drop it out of
		/// <see cref="FormDocumentScriptTest"/> silently were that fixture's census not counted and asserted;
		/// <c>FormDocumentCorpusTest</c> in
		/// <c>DAE.Server.Tests</c> is the pass that holds every document to parsing at all.
		/// </remarks>
		public static List<XElement> ScriptElements(string relativePath)
		{
			XDocument document;
			try
			{
				document = XDocument.Parse(File.ReadAllText(TestRepository.Resolve(relativePath)));
			}
			catch (XmlException)
			{
				return new List<XElement>();
			}
			return document.Descendants().Where(element => ScriptElementNames.Contains(element.Name.LocalName, StringComparer.OrdinalIgnoreCase)).ToList();
		}

		/// <summary>Whether a document in the corpus carries a script the client compiles.</summary>
		public static bool CarriesScript(string relativePath)
		{
			return CountScripts(relativePath) > 0;
		}

		/// <summary>How many client-compiled scripts a document carries.</summary>
		public static int CountScripts(string relativePath)
		{
			return ScriptElements(relativePath).Count;
		}
	}
}
