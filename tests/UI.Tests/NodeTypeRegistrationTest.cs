/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;

using NUnit.Framework;

using Alphora.Dataphor.BOP;
using Alphora.Dataphor.Frontend.Client;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// Holds the shipped node-type table to the assemblies it names. A form document names its elements by the short
	/// names in libraries/Frontend/Documents/Windows.NodeTypes.dnt, and nothing in a build checks that those names still
	/// have classes behind them: a renamed, moved or deleted node class leaves a form that used to open failing at run
	/// time with "Class (x) not found in node type list", and a typo in the table leaves an element nobody can name.
	/// These cases are what makes either one a diff here.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Half of the table is covered. Of its 70 entries, 26 are in <c>Alphora.Dataphor.Frontend.Client</c>, which this
	/// project references, and 44 in <c>Alphora.Dataphor.Frontend.Client.Windows</c>, which is not converted yet
	/// (<c>ui-windows-client-port</c>): that item extends <see cref="EveryClientNeutralNodeTypeResolvesToANode"/> to the
	/// other namespace and adds the pass this one cannot have - instantiating a node tree from every form document in
	/// the repository, whose root element <c>interface</c> is one of the 44.
	/// </para>
	/// <para>
	/// The document is read from the repository rather than the runtime layout, because it is a source file and a
	/// compatibility surface; the layout carries a copy of it because <c>tools/layout/Layout.csproj</c> assembles the
	/// Frontend library's tracked files.
	/// </para>
	/// </remarks>
	[TestFixture]
	public class NodeTypeRegistrationTest
	{
		private const string NodeTypesDocumentPath = "libraries/Frontend/Documents/Windows.NodeTypes.dnt";

		private const string ClientNeutralNamespace = "Alphora.Dataphor.Frontend.Client";
		private const string WindowsClientNamespace = "Alphora.Dataphor.Frontend.Client.Windows";

		/// <summary>
		/// What <c>Frontend.GetNodeTypes</c> (libraries/Frontend/Documents/Register.d4) wraps the concatenated
		/// per-library documents in before a client reads them. Each .dnt file is a fragment of <c>namespace</c>
		/// elements with no root of its own, so reading one on its own means supplying this.
		/// </summary>
		private const string NodeTypesRootOpen =
			"<?xml version=\"1.0\" encoding=\"utf-8\" ?> <nodetypes xmlns=\"http://www.alphora.com/schemas/nodetypes\">";

		private const string NodeTypesRootClose = "</nodetypes>";

		/// <summary>
		/// Every element name the client-neutral half of the table carries, in document order. Checked in so that an
		/// entry which is dropped or renamed fails here rather than passing quietly - a form document naming one of
		/// these is an application's source, so the set is a compatibility surface and not an implementation detail.
		/// </summary>
		private static readonly string[] _clientNeutralNodeTypes =
		{
			"module",
			"source",
			"sourceaction",
			"datascriptaction",
			"dataargument",
			"userstateargument",
			"setpropertyaction",
			"blockaction",
			"dataconditionalaction",
			"conditionalaction",
			"formaction",
			"findaction",
			"setnextrequestaction",
			"clearnextrequestaction",
			"callaction",
			"helpaction",
			"executemoduleaction",
			"showformaction",
			"lookupaction",
			"scriptaction",
			"timer",
			"datasourcedefault",
			"datavaluedefault",
			"dataparamdefault",
			"setargumentsfromparamsaction",
			"setargumentsfromformmainsourceaction"
		};

		/// <summary>
		/// The Windows client's half. Only the count: the classes are in an assembly this project cannot reference yet,
		/// so the number is here to make a lost entry a failure while <c>ui-windows-client-port</c> is still outstanding.
		/// </summary>
		private const int WindowsClientNodeTypeCount = 44;

		/// <summary>
		/// Every element in the document must be spelled <c>nodetype</c>. The reader does not require it - measured
		/// 2026-11-29, <c>NodeTypeTable</c> takes the <c>name</c> attribute of every child element of a
		/// <c>namespace</c> whatever its tag, which is how the <c>notetype</c> that stood on the <c>helpaction</c> entry
		/// registered that node type anyway - so nothing but this case notices a misspelled tag, and the next one may
		/// land on a reader that is stricter.
		/// </summary>
		[Test]
		public void TheShippedTableIsSpelledTheWayItReads()
		{
			XElement root = XDocument.Parse(NodeTypesRootOpen + ReadNodeTypesDocument() + NodeTypesRootClose).Root;
			XNamespace ns = root.Name.Namespace;

			Assert.That
			(
				root.Elements().Select(element => element.Name.LocalName).Distinct(),
				Is.EqualTo(new[] { "namespace" }),
				"the table's top-level elements"
			);

			foreach (XElement namespaceElement in root.Elements())
			{
				string name = (string)namespaceElement.Attribute("name");
				Assert.That(name, Is.Not.Null.And.Not.Empty, "a namespace element carries no name");
				Assert.That((string)namespaceElement.Attribute("assembly"), Is.Not.Null.And.Not.Empty, name);
				Assert.That
				(
					namespaceElement.Elements().Select(element => element.Name.LocalName).Distinct(),
					Is.EqualTo(new[] { "nodetype" }),
					name
				);
				foreach (XElement nodeType in namespaceElement.Elements())
					Assert.That((string)nodeType.Attribute("name"), Is.Not.Null.And.Not.Empty, name);
			}

			Assert.That
			(
				NodeTypeNamesOf(root, ns, ClientNeutralNamespace),
				Is.EqualTo(_clientNeutralNodeTypes),
				ClientNeutralNamespace
			);
			Assert.That
			(
				NodeTypeNamesOf(root, ns, WindowsClientNamespace).Count,
				Is.EqualTo(WindowsClientNodeTypeCount),
				WindowsClientNamespace
			);
		}

		/// <summary>
		/// Each client-neutral entry resolves, through the table the client itself uses, to a public concrete node class
		/// in the namespace and assembly the table names, and can be constructed the way the deserializer constructs it.
		/// </summary>
		[Test]
		public void EveryClientNeutralNodeTypeResolvesToANode()
		{
			NodeTypeTable table = new NodeTypeTable();
			table.LoadFromString(NodeTypesRootOpen + ReadNodeTypesDocument() + NodeTypesRootClose);

			// The reader adds each name to a dictionary, so a name repeated anywhere in the document would have thrown
			// above; the count is the whole table because that load is what a client does with the whole table.
			Assert.That(table.Count, Is.EqualTo(_clientNeutralNodeTypes.Length + WindowsClientNodeTypeCount));

			foreach (string nodeTypeName in _clientNeutralNodeTypes)
			{
				NodeTypeEntry entry;
				Assert.That(table.TryGetValue(nodeTypeName, out entry), Is.True, nodeTypeName);
				Assert.That(entry.Namespace, Is.EqualTo(ClientNeutralNamespace), nodeTypeName);
				Assert.That(entry.Assembly, Is.EqualTo(ClientNeutralNamespace), nodeTypeName);

				Type type = table.GetClassType(nodeTypeName);
				Assert.That(type, Is.Not.Null, nodeTypeName);
				Assert.That(type.Assembly, Is.EqualTo(typeof(INode).Assembly), nodeTypeName);
				Assert.That(type.Namespace, Is.EqualTo(ClientNeutralNamespace), nodeTypeName);
				Assert.That(type.IsPublic, Is.True, nodeTypeName);
				Assert.That(type.IsAbstract, Is.False, nodeTypeName);
				Assert.That(typeof(INode).IsAssignableFrom(type), Is.True, nodeTypeName);

				AssertTheDeserializerCouldConstruct(type, nodeTypeName);
			}
		}

		/// <summary>
		/// BOP's deserializer builds a node either with its parameterless constructor or, where the class carries
		/// <see cref="PublishDefaultConstructorAttribute"/> with a signature, with the constructor that signature names
		/// (it fills that one's arguments from the form document, so only its existence can be asserted here). A class
		/// offering neither is unreachable from a form document however well it resolves.
		/// </summary>
		private static void AssertTheDeserializerCouldConstruct(Type type, string nodeTypeName)
		{
			PublishDefaultConstructorAttribute published =
				(PublishDefaultConstructorAttribute)ReflectionUtility.GetAttribute(type, typeof(PublishDefaultConstructorAttribute));
			bool constructed = false;

			ConstructorInfo parameterless = type.GetConstructor(Type.EmptyTypes);
			if (parameterless != null)
			{
				// Constructed for real, not just found: a node that compiles and then throws from its constructor is the
				// failure mode this whole suite exists for.
				object node = null;
				Assert.DoesNotThrow(() => { node = Activator.CreateInstance(type, new object[] { }); }, nodeTypeName);
				try
				{
					Assert.That(node, Is.InstanceOf<INode>(), nodeTypeName);
				}
				finally
				{
					((IDisposable)node)?.Dispose();
				}
				constructed = true;
			}

			if ((published != null) && (published.ConstructorSignature != String.Empty))
			{
				Type[] signature =
					published.ConstructorSignature.Split(';')
						.Select(name => ReflectionUtility.GetType(name, type.Assembly))
						.ToArray();
				Assert.That(type.GetConstructor(signature), Is.Not.Null, nodeTypeName + ": " + published.ConstructorSignature);
				constructed = true;
			}

			Assert.That(constructed, Is.True, nodeTypeName + ": no constructor the deserializer can use");
		}

		private static List<string> NodeTypeNamesOf(XElement root, XNamespace ns, string namespaceName)
		{
			return
				root.Elements(ns + "namespace")
					.Where(element => (string)element.Attribute("name") == namespaceName)
					.Elements(ns + "nodetype")
					.Select(element => (string)element.Attribute("name"))
					.ToList();
		}

		/// <summary>
		/// The repository root is recorded by the project file (AssemblyMetadata "DataphorRepositoryDir"), as it is for
		/// the corpus passes in DAE.Server.Tests, so that no path is spelled in code.
		/// </summary>
		private static string ReadNodeTypesDocument()
		{
			string repository =
				typeof(NodeTypeRegistrationTest).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
					.Where(attribute => attribute.Key == "DataphorRepositoryDir")
					.Select(attribute => attribute.Value)
					.FirstOrDefault();
			Assert.That
			(
				repository,
				Is.Not.Null.And.Not.Empty,
				"the test assembly does not record the repository directory; build it through its project file"
			);

			string path = Path.Combine(repository, NodeTypesDocumentPath.Replace('/', Path.DirectorySeparatorChar));
			Assert.That(File.Exists(path), Is.True, path);
			return File.ReadAllText(path);
		}
	}
}
