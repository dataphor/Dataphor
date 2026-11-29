/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.IO;
using System.Linq;
using System.Reflection;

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
}
