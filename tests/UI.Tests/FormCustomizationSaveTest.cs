/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Linq;
using System.Threading;
using System.Xml.Linq;

using NUnit.Framework;

using Alphora.Dataphor.Frontend.Client;

// BOP's Serializer and Deserializer share their names with the client's overrides of them, which are what the
// designer uses; only the inheritance machinery and the shared constants are wanted from BOP itself.
using Inheritance = Alphora.Dataphor.BOP.Inheritance;
using Persistence = Alphora.Dataphor.BOP.Persistence;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The save the customization designer does, over a form whose load this session cannot read in full. A
	/// customization (<c>.dfdx</c>) is not stored as a document but as the difference between its merged ancestors and
	/// the tree the designer holds, so a save that serializes less than the ancestors hold does not merely write less:
	/// it writes an instruction to delete the rest. <c>Inheritance.Diff</c> emits
	/// <c>bop:default-&lt;name&gt;="True"</c> for an attribute the ancestor has and the serialized tree has not, and
	/// <c>Inheritance.Merge</c> acts on that marker by removing the attribute - so the content would be gone from every
	/// later load of a form whose own file still has it.
	/// </summary>
	/// <remarks>
	/// <c>CustomFormDesigner.RequestSave</c> asks the session for a serializer, hands it what the load of this document
	/// could not read, serializes the tree it has been editing, and diffs the result against its freshly merged
	/// ancestors. All four are reproduced here with no server, no session and no designer window: the ancestor is the
	/// text below rather than documents resolved through a server, which is all the diff needs.
	/// <see cref="FormDocumentRoundTripTest"/> is the same reproduction for the ordinary designer, whose save writes a
	/// whole document and so cannot carry a deletion.
	/// </remarks>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	public class FormCustomizationSaveTest
	{
		/// <summary>The class the node-type table has for a form document's root, which the deserializer is handed rather than finding.</summary>
		private const string RootClassName = "FormInterface";

		/// <summary>
		/// An ancestor form this session cannot read in full: a <c>statictext</c> naming an attribute no node has a
		/// member for, and an element whose class is not in the node-type table. That is what a form belonging to a
		/// library whose own assembly is not loaded here looks like.
		/// </summary>
		private const string Ancestor =
			"<interface xmlns:bop=\"www.alphora.com/schemas/bop\" bop:name=\"Ancestor\" text=\"Ancestor form\">\r\n" +
			"  <column bop:name=\"Root\">\r\n" +
			"    <statictext bop:name=\"Text\" text=\"Ancestor\" notarealattribute=\"surprise\" />\r\n" +
			"    <notarealnode bop:name=\"MissingClass\" caption=\"keep me\" />\r\n" +
			"  </column>\r\n" +
			"</interface>";

		private NodeTypeTable _nodeTypes;

		[OneTimeSetUp]
		public void LoadTheNodeTypeTable()
		{
			_nodeTypes = NodeTypes.Load();
		}

		/// <summary>
		/// A customization saved with no edits at all leaves its ancestors' content alone, including the parts this
		/// session could not read.
		/// </summary>
		[Test]
		public void ASaveOfACustomizationDeletesNothingTheLoadCouldNotRead()
		{
			XDocument content = new XDocument();
			Deserializer deserializer = new Deserializer(_nodeTypes);
			object root = null;
			try
			{
				root = deserializer.Deserialize(Ancestor, _nodeTypes.CreateInstance(RootClassName));
				Serializer serializer = new Serializer();
				serializer.UnreadContent = deserializer.UnreadContent;
				serializer.Serialize(content, root);
			}
			finally
			{
				((IDisposable)root)?.Dispose();
			}

			// A fresh parse for each: Diff reads the ancestor destructively and Merge writes into the document it is given.
			XDocument delta = Inheritance.Diff(XDocument.Parse(Ancestor), content);

			Assert.That
			(
				// The marker Inheritance.MergeAttrs acts on, spelled as that method spells it.
				delta.Root.DescendantsAndSelf().Attributes()
					.Where
					(
						attribute =>
							(attribute.Name.NamespaceName == Persistence.BOPNamespaceURI)
								&& attribute.Name.LocalName.StartsWith(Persistence.BOPDefault, StringComparison.Ordinal)
					)
					.Select(attribute => attribute.Name.LocalName),
				Is.Empty,
				String.Format("the delta tells a later merge to delete an attribute of the ancestor:{0}{1}", Environment.NewLine, delta)
			);

			XDocument merged = XDocument.Parse(Ancestor);
			Inheritance.Merge(merged, delta);

			Assert.That
			(
				(string)merged.Descendants("statictext").Single().Attribute("notarealattribute"), Is.EqualTo("surprise"),
				String.Format("the attribute no node has a member for is gone from the merged form:{0}{1}", Environment.NewLine, merged)
			);
			Assert.That
			(
				merged.Descendants("notarealnode").Count(), Is.EqualTo(1),
				String.Format("the element whose class is not in the table is gone from, or doubled in, the merged form:{0}{1}", Environment.NewLine, merged)
			);
		}
	}
}
