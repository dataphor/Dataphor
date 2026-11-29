/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.IO;
using System.Linq;
using System.Text;

using NUnit.Framework;

using Alphora.Dataphor.Frontend.Client;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// A form document turned into a node tree and back, through the assembly's own <see cref="Serializer"/> and
	/// <see cref="Deserializer"/>. This is what the Frontend client does with every document it opens, and it is all
	/// reflection: the deserializer looks each element's class up in a <see cref="NodeTypeTable"/>, constructs it, sets a
	/// property per attribute by name and type, and parents each child on its container. Nothing in a build checks any of
	/// that, so this case is the one place the whole path is exercised without a client.
	/// </summary>
	/// <remarks>
	/// Only the client-neutral node types, because the visual elements are in
	/// <c>Alphora.Dataphor.Frontend.Client.Windows</c>, which is not converted yet - <c>ui-windows-client-port</c> carries
	/// the pass over every form document in the repository, whose root element <c>interface</c> is one of that assembly's.
	/// The table here is written out rather than read from <c>libraries/Frontend/Documents/Windows.NodeTypes.dnt</c>: the
	/// shipped table is <see cref="NodeTypeRegistrationTest"/>'s subject, and loading it here would make a change to it
	/// break this case too.
	/// </remarks>
	[TestFixture]
	public class FrontendClientSerializationTest
	{
		private const string NodeTypes =
			"<?xml version=\"1.0\" encoding=\"utf-8\" ?>" +
			"<nodetypes xmlns=\"http://www.alphora.com/schemas/nodetypes\">" +
			"	<namespace name=\"Alphora.Dataphor.Frontend.Client\" assembly=\"Alphora.Dataphor.Frontend.Client\">" +
			"		<nodetype name=\"module\"/>" +
			"		<nodetype name=\"source\"/>" +
			"		<nodetype name=\"blockaction\"/>" +
			"		<nodetype name=\"datascriptaction\"/>" +
			"	</namespace>" +
			"</nodetypes>";

		/// <summary>
		/// Shaped like a real document: the <c>bop:name</c> attributes a node is referred to by, a property per attribute,
		/// and a container with a child. <c>TableDee</c> is the one-row table every D4 catalog has, so the expression is a
		/// real one - nothing here evaluates it, as deserializing a node only sets its properties.
		/// </summary>
		private const string Document =
			"<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n" +
			"<module xmlns:bop=\"www.alphora.com/schemas/bop\" bop:name=\"Test\">\r\n" +
			"  <source expression=\"TableDee\" bop:name=\"Main\" />\r\n" +
			"  <blockaction bop:name=\"Block\">\r\n" +
			"    <datascriptaction script=\"select 1;\" bop:name=\"Script\" />\r\n" +
			"  </blockaction>\r\n" +
			"</module>";

		private static NodeTypeTable Table()
		{
			NodeTypeTable table = new NodeTypeTable();
			table.LoadFromString(NodeTypes);
			return table;
		}

		private static INode Deserialize(string document)
		{
			Deserializer deserializer = new Deserializer(Table());
			INode node = (INode)deserializer.Deserialize(document, null);
			Assert.That(deserializer.Errors, Is.Empty, document);
			return node;
		}

		private static string Serialize(INode node)
		{
			using (MemoryStream stream = new MemoryStream())
			{
				new Serializer().Serialize(stream, node);
				return new UTF8Encoding(false).GetString(stream.ToArray()).TrimStart('﻿');
			}
		}

		/// <summary>
		/// Every node, its name, its properties and its place in the tree, so that a property the deserializer stops
		/// setting - a renamed property, a type it can no longer convert - is a failure here rather than a form that opens
		/// with a control bound to nothing.
		/// </summary>
		private static void AssertIsTheExpectedTree(INode root)
		{
			Assert.That(root, Is.InstanceOf<Module>());
			Assert.That(root.Name, Is.EqualTo("Test"));
			Assert.That(root.Children.Cast<INode>().Select(child => child.Name), Is.EqualTo(new[] { "Main", "Block" }));

			Source source = (Source)root.Children[0];
			Assert.That(source.Expression, Is.EqualTo("TableDee"));

			BlockAction block = (BlockAction)root.Children[1];
			Assert.That(block.Children.Count, Is.EqualTo(1));
			DataScriptAction script = (DataScriptAction)block.Children[0];
			Assert.That(script.Name, Is.EqualTo("Script"));
			Assert.That(script.Script, Is.EqualTo("select 1;"));
		}

		[Test]
		public void ADocumentRoundTripsThroughTheSerializer()
		{
			INode root = Deserialize(Document);
			try
			{
				AssertIsTheExpectedTree(root);

				// Serialized and read back rather than compared with the document as text: the writer orders attributes
				// its own way (bop:name first), so the tree is the contract and the text is not.
				INode rewritten = Deserialize(Serialize(root));
				try
				{
					AssertIsTheExpectedTree(rewritten);
				}
				finally
				{
					rewritten.Dispose();
				}
			}
			finally
			{
				root.Dispose();
			}
		}
	}
}
