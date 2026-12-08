/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Xml.Linq;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Language;
using Alphora.Dataphor.DAE.Runtime;
using Alphora.Dataphor.Frontend.Client;
using Alphora.Dataphor.Frontend.Client.Windows;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// A form document holds what an author wrote; a running form also holds state nobody authored. The form designer
	/// edits a live node tree and <em>Save</em> serializes that same tree, so a member carrying run-time state is
	/// written into the document unless the serializer is told to skip it. This fixture holds the members that were
	/// being written and the report an author gets for a document that already carries one.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Two members were reaching the file. <c>FormInterface.ErrorList</c> is whatever went wrong while the form loaded
	/// and activated: <c>Node.AfterActivate</c> collects each child's exception and the Windows session hands the list
	/// to <c>EmbedErrors</c>, so a form that opened and looks fine still carries the list. <c>Source.Params</c> is the
	/// programmatic parameter surface the running client sets - authors write <c>&lt;dataargument&gt;</c> children
	/// instead. Neither has ever been authorable and no document in the repository contains either.
	/// </para>
	/// <para>
	/// Both were published because BOP's <c>GetPublishMethod</c> checks <c>IList</c> before it checks whether a
	/// property can be written, and an <c>ErrorList</c> is a <c>List&lt;Exception&gt;</c> while a <c>DataParams</c> is
	/// a list of parameters. That ordering is how a node's <c>Children</c> are published, so the fix is to mark the two
	/// members rather than to change the serializer.
	/// </para>
	/// <para>
	/// No server, no session and no window, for the same reason <see cref="FormDocumentRoundTripTest"/> needs none:
	/// deserializing only sets properties, a node's setters guard on <c>Active</c>, and <c>EmbedErrors</c> reaches the
	/// window only when the interface is active. A host must not be given one either - the Windows session's
	/// <c>ReportErrors</c> falls through to a modal <c>ErrorListForm</c> under <c>#if DEBUG</c> when it cannot find a
	/// form interface, and nothing in a test run would close that dialog.
	/// </para>
	/// </remarks>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	public class FormSaveRuntimeStateTest
	{
		// NOTE: this fixture names its two members outright, and nothing in the suite would find a third. The corpus
		// walk in FormDocumentRoundTripTest never activates a form, so a run-time-only public list added to a node type
		// is invisible until someone saves a live form. If a third one turns up, the generalization is a walk over the
		// node-type table asserting that every published list is one a document can hold - which needs a way to tell
		// "authorable" from "only has a value while the form runs" that nothing in the code currently carries.

		/// <summary>The class the node-type table has for a form document's root, which the deserializer is handed rather than finding.</summary>
		private const string RootClassName = "FormInterface";

		private NodeTypeTable _nodeTypes;

		[OneTimeSetUp]
		public void LoadTheNodeTypeTable()
		{
			_nodeTypes = NodeTypes.Load();
		}

		/// <summary>
		/// A form that reported errors while it opened does not write them into the document the designer saves. The
		/// errors belong to one session's attempt at one form; the document is what the next author opens.
		/// </summary>
		[Test]
		public void ASaveDoesNotWriteTheFormsErrorList()
		{
			const string Document =
				"<interface xmlns:bop=\"www.alphora.com/schemas/bop\" bop:name=\"Probe\" text=\"Probe form\">\r\n" +
				"  <column bop:name=\"Root\"><statictext bop:name=\"Text\" text=\"Probe\" /></column>\r\n" +
				"</interface>";

			Deserializer deserializer = new Deserializer(_nodeTypes);
			object root = null;
			try
			{
				root = deserializer.Deserialize(Document, _nodeTypes.CreateInstance(RootClassName));
				FormInterface form = (FormInterface)root;

				// The gesture Session.ReportErrors performs on the form it found, which is how the list is filled in
				// the product: a node that threw while the form was activating, with the form still open.
				form.EmbedErrors(new ErrorList { new Exception("a node threw while this form was activating") });
				Assert.That(form.ErrorList, Is.Not.Null, "the form did not take the errors, so this case proves nothing");

				XElement saved = Save(root, deserializer);
				Assert.That
				(
					QualifiedElementNames(saved, "errorlist"), Is.Empty,
					String.Format("the save wrote the form's error list into the document:{0}{1}", Environment.NewLine, saved)
				);
			}
			finally
			{
				((IDisposable)root)?.Dispose();
			}
		}

		/// <summary>
		/// A source whose parameters the running client supplied does not write them into the document the designer
		/// saves. Authored parameters are <c>&lt;dataargument&gt;</c> and <c>&lt;userargument&gt;</c> children;
		/// <c>Params</c> holds the values one caller passed on one occasion.
		/// </summary>
		[Test]
		public void ASaveDoesNotWriteASourcesRuntimeParameters()
		{
			const string Document =
				"<interface xmlns:bop=\"www.alphora.com/schemas/bop\" bop:name=\"Probe\" text=\"Probe form\">\r\n" +
				"  <source bop:name=\"Source1\" expression=\"TableDee\" />\r\n" +
				"  <column bop:name=\"Root\"><statictext bop:name=\"Text\" text=\"Probe\" /></column>\r\n" +
				"</interface>";

			Deserializer deserializer = new Deserializer(_nodeTypes);
			object root = null;
			try
			{
				root = deserializer.Deserialize(Document, _nodeTypes.CreateInstance(RootClassName));

				// The tree, not the deserializer's name table: EndFixups discards that table before Deserialize
				// returns, so a caller that wants an instance by name has to walk for it.
				ISource source = ((INode)root).Children.OfType<ISource>().Single();
				// A null data type and value: the parameter the client passes carries both, and neither reaches the
				// document - the serializer writes the two public fields it can convert, Name and Modifier. Nothing
				// here needs a server, which is the point of asserting at this layer.
				source.Params = new DataParams { new DataParam("AID", null, Modifier.In) };

				XElement saved = Save(root, deserializer);
				Assert.That
				(
					saved.Descendants().Select(element => element.Name.LocalName), Does.Contain("source"),
					String.Format("the save did not write the source at all, so this case proves nothing:{0}{1}", Environment.NewLine, saved)
				);
				Assert.That
				(
					QualifiedElementNames(saved, "params"), Is.Empty,
					String.Format("the save wrote the source's run-time parameters into the document:{0}{1}", Environment.NewLine, saved)
				);
			}
			finally
			{
				((IDisposable)root)?.Dispose();
			}
		}

		/// <summary>
		/// The report an author gets for a document a past save already spoiled. Such documents exist in the field and
		/// the two cases above cannot reach them, so this one is written against a literal document rather than against
		/// one a save produced - and it outlives the fix, because the deserializer honours no publish attribute and
		/// <c>BOP.UnreadContent</c> now keeps such an element and writes it back on every later save. An author's way
		/// out is to delete the element by hand, so the report has to say which element and which member.
		/// </summary>
		[Test]
		public void ADocumentCarryingRuntimeStateReportsWhichElementAndMember()
		{
			const string Document =
				"<interface xmlns:bop=\"www.alphora.com/schemas/bop\" bop:name=\"Probe\" text=\"Probe form\">\r\n" +
				"  <errorlist.exception message=\"a node threw while this form was activating\" />\r\n" +
				"  <column bop:name=\"Root\"><statictext bop:name=\"Text\" text=\"Probe\" /></column>\r\n" +
				"</interface>";

			Deserializer deserializer = new Deserializer(_nodeTypes);
			object root = null;
			try
			{
				root = deserializer.Deserialize(Document, _nodeTypes.CreateInstance(RootClassName));

				List<Exception> errors = deserializer.Errors.ToList();
				Assert.That(errors, Has.Count.EqualTo(1), String.Join(" / ", errors.Select(error => error.ToString())));
				Assert.That
				(
					errors[0], Is.Not.InstanceOf<NullReferenceException>(),
					"the load reports a bare null reference, which names neither the element nor the member"
				);
				foreach (string expected in new[] { "errorlist", "FormInterface", "errorlist.exception" })
					Assert.That(errors[0].Message, Does.Contain(expected));
			}
			finally
			{
				((IDisposable)root)?.Dispose();
			}
		}

		/// <summary>
		/// The three things <c>FormDesigner.RequestSave</c> does that can lose or add content: a serializer, the
		/// content the load could not read handed to it, and a serialization of the tree.
		/// <see cref="FormDocumentRoundTripTest"/> records the reasoning at greater length.
		/// </summary>
		private static XElement Save(object root, Deserializer deserializer)
		{
			XDocument saved = new XDocument();
			Serializer serializer = new Serializer();
			serializer.UnreadContent = deserializer.UnreadContent;
			serializer.Serialize(saved, root);
			return saved.Root;
		}

		/// <summary>
		/// Every element in the saved document whose name is the given member, qualified or not. BOP writes a published
		/// list as one element per item named <c>&lt;member.itemclass&gt;</c>, and a list of a type with a default list
		/// member would be written as the bare <c>&lt;member&gt;</c>, so both spellings are looked for.
		/// </summary>
		private static IEnumerable<string> QualifiedElementNames(XElement saved, string memberName)
		{
			return
				saved.DescendantsAndSelf()
					.Select(element => element.Name.LocalName)
					.Where
					(
						name =>
							String.Equals(name, memberName, StringComparison.OrdinalIgnoreCase)
								|| name.StartsWith(memberName + ".", StringComparison.OrdinalIgnoreCase)
					);
		}
	}
}
