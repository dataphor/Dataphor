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
using Alphora.Dataphor.TestFixtures;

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
	/// The first three cases need no server, no session and no window, for the same reason
	/// <see cref="FormDocumentRoundTripTest"/> needs none: deserializing only sets properties, a node's setters guard on
	/// <c>Active</c>, and <c>EmbedErrors</c> reaches the window only when the interface is active.
	/// </para>
	/// <para>
	/// The three after them cover members an author does use - <c>Source.Enabled</c> and <c>Notebook.ActivePage</c> -
	/// which no attribute can suppress, so each has to keep the author's value while the run time carries its own state
	/// elsewhere. Activation is the step that introduces that state, so those three need a real server, a session and a
	/// form that builds its window. Their root must be a form interface: the Windows session's <c>ReportErrors</c> falls
	/// through to a modal <c>ErrorListForm</c> under <c>#if DEBUG</c> when it cannot find one, and nothing in a test run
	/// would close that dialog.
	/// </para>
	/// <para>
	/// The last case needs no server again: keeping the author's page is a question about the node tree rather than
	/// about a running form, and the two gestures that reach it - a page moved and a page deleted - are a change to the
	/// notebook's children either way.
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

		/// <summary>One server for the fixture, started by the first case that needs one.</summary>
		/// <remarks>
		/// Lazily rather than in the one-time setup, so that the three cases which need no server do not pay for a server
		/// start and a catalog store creation. <see cref="AttachedDataViewTest"/> starts one in its setup because every
		/// case there needs it, and the reasoning about ports and aliases is recorded there.
		/// </remarks>
		private HostedInstance _instance;

		/// <summary>The client session a host belongs to: the Windows one, which is the client that has these nodes.</summary>
		private Alphora.Dataphor.Frontend.Client.Windows.Session _frontendSession;

		[OneTimeSetUp]
		public void LoadTheNodeTypeTable()
		{
			_nodeTypes = NodeTypes.Load();
		}

		[OneTimeTearDown]
		public void TearDownFixture()
		{
			try
			{
				if (_frontendSession != null)
				{
					// Owns the data session, so this disposes that too.
					_frontendSession.Dispose();
					_frontendSession = null;
				}
			}
			finally
			{
				if (_instance != null)
				{
					_instance.Dispose();
					_instance = null;
				}
			}
		}

		/// <summary>A host on the fixture's session, starting the server and the session if this is the first caller.</summary>
		/// <remarks>
		/// The session's own node-type table is left empty: the deserializer each case builds is given the table read from
		/// the repository, and nothing on the activation path asks the session for one - <c>ScriptAction</c> is the only
		/// member that does, and no document here has a script action.
		/// </remarks>
		private IHost NewHost()
		{
			if (_frontendSession == null)
			{
				_instance = new HostedInstance("UIFormSaveRuntimeState", false, 0);
				DAE.Client.DataSession dataSession = new DAE.Client.DataSession();
				try
				{
					dataSession.Alias = NewAlias();
					dataSession.Open();
					// True: the frontend session takes the data session with it when it is disposed.
					_frontendSession = new Alphora.Dataphor.Frontend.Client.Windows.Session(dataSession, true);
				}
				catch
				{
					dataSession.Dispose();
					throw;
				}
			}
			return _frontendSession.CreateHost();
		}

		/// <summary>An alias carrying the instance's host name, instance name and port - never an alias name.</summary>
		/// <remarks>
		/// A name would resolve through this machine's and this user's Aliases.config and create both folders;
		/// <see cref="AttachedDataViewTest"/>'s NewAlias records that at length (known defect K18).
		/// </remarks>
		private DAE.Client.ConnectionAlias NewAlias()
		{
			DAE.Client.ConnectionAlias alias = new DAE.Client.ConnectionAlias();
			alias.Name = "FormSaveRuntimeStateCase";
			alias.InstanceName = _instance.InstanceName;
			alias.HostName = HostedInstance.LoopbackAddress;
			alias.OverridePortNumber = _instance.PortNumber;
			return alias;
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
		/// Neither of two sources on a running form is saved as disabled: not the one whose view could not be opened, and
		/// not the one that was given its expression after the form was already up. The second one is open, too.
		/// </summary>
		/// <remarks>
		/// <para>
		/// <c>Source.Enabled</c> is an ordinary published setting - the shipped <c>DropDependents</c> form carries
		/// <c>enabled="False"</c> deliberately - so it cannot be suppressed; what had to go is the run time writing it.
		/// A failed open latched the source off, and so did activation when the source had no expression yet. Both
		/// reached the saved document as <c>enabled="False"</c>, which is permanent: the source then stays off on every
		/// later load, with nothing in the document saying why.
		/// </para>
		/// <para>
		/// The second write is an everyday designer gesture rather than a failure. A source dropped into the tree of a
		/// live form is activated at once - a child added to an active node is activated by the child collection - and at
		/// that moment it has no expression. Every property setter on a source guarded on <c>Enabled</c>, so typing the
		/// expression afterwards did nothing at all and the save wrote a source that was dead from the moment it was
		/// created. Hence the assertion that the second source has a view: the saved document being clean is not enough.
		/// </para>
		/// <para>
		/// <c>host.Open()</c> does not throw for the failing source. <c>Node.AfterActivate</c> collects each child's
		/// exception and hands the list to the session, which embeds it in the form - so the case must not be written as
		/// if the open reports itself.
		/// </para>
		/// </remarks>
		[Test]
		public void ASaveDoesNotWriteWhyASourceCouldNotOpen()
		{
			const string Document =
				"<interface xmlns:bop=\"www.alphora.com/schemas/bop\" bop:name=\"Probe\" text=\"Probe form\">\r\n" +
				"  <source bop:name=\"Failing\" expression=\"NoSuchTableInThisCatalog\" />\r\n" +
				"  <source bop:name=\"Added\" />\r\n" +
				"  <column bop:name=\"Root\"><statictext bop:name=\"Text\" text=\"Probe\" /></column>\r\n" +
				"</interface>";

			IHost host = NewHost();
			try
			{
				Deserializer deserializer = new Deserializer(_nodeTypes);
				INode root = (INode)deserializer.Deserialize(Document, _nodeTypes.CreateInstance(RootClassName));
				root.Owner = host;
				host.Open();

				ISource failing = (ISource)root.FindNode("Failing");
				ISource added = (ISource)root.FindNode("Added");
				Assert.That
				(
					failing.DataView, Is.Null,
					"the source named a table that is not there and opened a view anyway, so this case proves nothing"
				);

				// The designer gesture: the expression typed into a source that was created a moment ago.
				added.Expression = "TableDee";
				Assert.That
				(
					added.DataView, Is.Not.Null,
					"the source did not open once it had an expression, so it is still latched off and dead for the session"
				);

				XElement saved = Save(root, deserializer);
				Assert.That
				(
					SourceNames(saved), Is.EqualTo(new[] { "Failing", "Added" }),
					String.Format("the save did not write both sources, so this case proves nothing:{0}{1}", Environment.NewLine, saved)
				);
				Assert.That
				(
					EnabledAttributes(saved), Is.Empty,
					String.Format("the save wrote why the run time disabled a source:{0}{1}", Environment.NewLine, saved)
				);
			}
			finally
			{
				host.Dispose();
			}
		}

		/// <summary>
		/// A notebook the author gave no opening page does not gain one when the form it is on is saved - not from being
		/// activated, and not from the tab the designer's user was looking at last.
		/// </summary>
		/// <remarks>
		/// <para>
		/// <c>Notebook.ActivePage</c> is the page a tabbed form opens on, which authors do set: all 15 notebook elements
		/// in this repository carry <c>activepage</c>. It used to double as the page that is showing, so activation wrote
		/// the first child into it and a tab click wrote whatever the user clicked - and the designer shows a live form,
		/// so the tab the designer's user last looked at became every user's opening page. <c>SelectedPage</c> carries
		/// the showing page now, and is not published.
		/// </para>
		/// <para>
		/// The tab is changed through the tab control rather than through <c>ActivePage</c>, because the control is what a
		/// click reaches: it raises the selection-changed event the notebook listens to. Driving a real click would need a
		/// shown form and a message loop, which is a hang rather than a failure when a step does not complete.
		/// </para>
		/// </remarks>
		[Test]
		public void ASaveDoesNotWriteWhichNotebookPageWasBeingLookedAt()
		{
			const string Document =
				"<interface xmlns:bop=\"www.alphora.com/schemas/bop\" bop:name=\"Probe\" text=\"Probe form\">\r\n" +
				"  <notebook bop:name=\"Tabs\">\r\n" +
				"    <notebookpage bop:name=\"First\" title=\"First\"><statictext bop:name=\"Text1\" text=\"one\" /></notebookpage>\r\n" +
				"    <notebookpage bop:name=\"Second\" title=\"Second\"><statictext bop:name=\"Text2\" text=\"two\" /></notebookpage>\r\n" +
				"  </notebook>\r\n" +
				"</interface>";

			IHost host = NewHost();
			try
			{
				Deserializer deserializer = new Deserializer(_nodeTypes);
				INode root = (INode)deserializer.Deserialize(Document, _nodeTypes.CreateInstance(RootClassName));
				root.Owner = host;
				host.Open();

				Notebook notebook = (Notebook)root.FindNode("Tabs");
				Assert.That
				(
					notebook.SelectedPage, Is.SameAs(notebook.Children[0]),
					"the notebook is not showing its first page, so neither assertion below means anything"
				);
				Assert.That
				(
					notebook.ActivePage, Is.Null,
					"activating the notebook gave it an opening page the author never wrote"
				);

				// What a user clicking the second tab reaches.
				Assert.That(notebook.TabControl.SelectNextPage(), Is.True, "the tab control did not change pages");
				Assert.That
				(
					notebook.SelectedPage, Is.SameAs(notebook.Children[1]),
					"the notebook did not follow the tab control, so the case below is not testing a tab change"
				);
				Assert.That
				(
					notebook.ActivePage, Is.Null,
					"looking at a tab made it the page the form opens on"
				);

				XElement saved = Save(root, deserializer);
				Assert.That
				(
					saved.Descendants().Select(element => element.Name.LocalName), Does.Contain("notebook"),
					String.Format("the save did not write the notebook at all, so this case proves nothing:{0}{1}", Environment.NewLine, saved)
				);
				Assert.That
				(
					ActivePageAttributes(saved), Is.Empty,
					String.Format("the save wrote an opening page the author never chose:{0}{1}", Environment.NewLine, saved)
				);
			}
			finally
			{
				host.Dispose();
			}
		}

		/// <summary>
		/// The opening page an author sets in the designer survives the designer's user then clicking another tab to
		/// look at it: the save writes the page the author chose, not the page that was showing.
		/// </summary>
		/// <remarks>
		/// The other half of the notebook fix, and the reason assigning <c>ActivePage</c> records the value even while
		/// the form is running. The designer's tree <em>is</em> running - <c>FormDesigner.HostFromDocumentData</c> calls
		/// <c>host.Open()</c> and the property grid is bound straight to the node - so a member that recorded only while
		/// inactive would leave an author no way to set an opening page at all. The author's gesture and the user's are
		/// told apart by the path rather than by a flag: a property set reaches the setter, a tab click reaches the tab
		/// control. Before the fix this case could not be written at all, the two being the same member.
		/// </remarks>
		[Test]
		public void ASaveWritesTheOpeningPageTheAuthorChoseAfterAnotherTabWasLookedAt()
		{
			const string Document =
				"<interface xmlns:bop=\"www.alphora.com/schemas/bop\" bop:name=\"Probe\" text=\"Probe form\">\r\n" +
				"  <notebook bop:name=\"Tabs\">\r\n" +
				"    <notebookpage bop:name=\"First\" title=\"First\"><statictext bop:name=\"Text1\" text=\"one\" /></notebookpage>\r\n" +
				"    <notebookpage bop:name=\"Second\" title=\"Second\"><statictext bop:name=\"Text2\" text=\"two\" /></notebookpage>\r\n" +
				"  </notebook>\r\n" +
				"</interface>";

			IHost host = NewHost();
			try
			{
				Deserializer deserializer = new Deserializer(_nodeTypes);
				INode root = (INode)deserializer.Deserialize(Document, _nodeTypes.CreateInstance(RootClassName));
				root.Owner = host;
				host.Open();

				Notebook notebook = (Notebook)root.FindNode("Tabs");

				// The author's gesture, which is what the designer's property grid performs on the live node.
				notebook.ActivePage = (IBaseNotebookPage)notebook.Children[1];
				Assert.That
				(
					notebook.SelectedPage, Is.SameAs(notebook.Children[1]),
					"setting the opening page did not bring that page to the front, which is what an author is shown"
				);

				// The designer's user, looking at the other tab afterwards.
				Assert.That(notebook.TabControl.SelectPriorPage(), Is.True, "the tab control did not change pages");
				Assert.That(notebook.SelectedPage, Is.SameAs(notebook.Children[0]), "the notebook did not follow the tab control");
				Assert.That
				(
					notebook.ActivePage, Is.SameAs(notebook.Children[1]),
					"looking at another tab overwrote the opening page the author chose"
				);

				XElement saved = Save(root, deserializer);
				Assert.That
				(
					ActivePageAttributes(saved), Is.EqualTo(new[] { "notebook=Second" }),
					String.Format("the save did not write the opening page the author chose:{0}{1}", Environment.NewLine, saved)
				);
			}
			finally
			{
				host.Dispose();
			}
		}

		/// <summary>
		/// Dragging a notebook page into a new position does not throw away the opening page the author chose, and
		/// deleting the page that <em>is</em> the opening page does clear the setting rather than leaving the save a
		/// name no document can resolve.
		/// </summary>
		/// <remarks>
		/// <para>
		/// Both gestures reach the notebook as a removal from its children, so a reference dropped on removal cannot
		/// tell them apart. <c>DesignerNode.InternalMoveNode</c> moves a node by disowning it from its parent and
		/// re-inserting it, so a move arrives as a removal followed by an addition and the page is the same page
		/// afterwards; <c>Delete</c> and <c>Cut</c> call <c>Node.Dispose</c>, and the child collection disowns a child
		/// that reports itself disposed, which is a removal with nothing coming back. What tells them apart is reading
		/// the member rather than watching the children: the getter answers a page that is still a child of this
		/// notebook, and the gap in the middle of a move is a gap nothing reads.
		/// </para>
		/// <para>
		/// No server: the removal reaches <c>ChildrenChanged</c> whether the tree is running or not, and the assertion
		/// that matters is on the saved document. The designer's tree is running, and the two cases above cover what
		/// activation does to this member.
		/// </para>
		/// </remarks>
		[Test]
		public void MovingANotebookPageKeepsTheOpeningPageAndDeletingItClearsIt()
		{
			const string Document =
				"<interface xmlns:bop=\"www.alphora.com/schemas/bop\" bop:name=\"Probe\" text=\"Probe form\">\r\n" +
				"  <notebook activepage=\"Second\" bop:name=\"Tabs\">\r\n" +
				"    <notebookpage bop:name=\"First\" title=\"First\"><statictext bop:name=\"Text1\" text=\"one\" /></notebookpage>\r\n" +
				"    <notebookpage bop:name=\"Second\" title=\"Second\"><statictext bop:name=\"Text2\" text=\"two\" /></notebookpage>\r\n" +
				"  </notebook>\r\n" +
				"</interface>";

			Deserializer deserializer = new Deserializer(_nodeTypes);
			object root = null;
			try
			{
				root = deserializer.Deserialize(Document, _nodeTypes.CreateInstance(RootClassName));
				Notebook notebook = (Notebook)((INode)root).FindNode("Tabs");
				IBaseNotebookPage second = (IBaseNotebookPage)notebook.Children[1];
				Assert.That(notebook.ActivePage, Is.SameAs(second), "the document's activepage did not reach the notebook, so this case proves nothing");

				// The designer's drag, which is a disown and a re-insert of the very node the author named.
				notebook.Children.DisownAt(1);
				notebook.Children.Insert(0, second);
				Assert.That
				(
					notebook.ActivePage, Is.SameAs(second),
					"moving the page the author chose threw away the opening page"
				);
				Assert.That
				(
					ActivePageAttributes(Save(root, deserializer)), Is.EqualTo(new[] { "notebook=Second" }),
					"the save lost the opening page the author chose because the page had been moved"
				);

				// The designer's delete, which disposes the node.
				second.Dispose();
				Assert.That
				(
					notebook.ActivePage, Is.Null,
					"deleting the page the author chose left the notebook naming a page that is gone"
				);
				Assert.That
				(
					ActivePageAttributes(Save(root, deserializer)), Is.Empty,
					"the save named a page the document no longer contains"
				);
			}
			finally
			{
				((IDisposable)root)?.Dispose();
			}
		}

		/// <summary>The names of the saved document's source elements, in document order.</summary>
		private static IEnumerable<string> SourceNames(XElement saved)
		{
			return
				saved.Descendants()
					.Where(element => String.Equals(element.Name.LocalName, "source", StringComparison.OrdinalIgnoreCase))
					.Select(element => (string)element.Attribute(XName.Get("name", "www.alphora.com/schemas/bop")));
		}

		/// <summary>Every <c>enabled</c> attribute in the saved document, as "&lt;element&gt;=&lt;value&gt;".</summary>
		private static IEnumerable<string> EnabledAttributes(XElement saved)
		{
			return AttributeValues(saved, "enabled");
		}

		/// <summary>Every <c>activepage</c> attribute in the saved document, as "&lt;element&gt;=&lt;value&gt;".</summary>
		private static IEnumerable<string> ActivePageAttributes(XElement saved)
		{
			return AttributeValues(saved, "activepage");
		}

		private static IEnumerable<string> AttributeValues(XElement saved, string attributeName)
		{
			return
				saved.DescendantsAndSelf()
					.SelectMany(element => element.Attributes())
					.Where(attribute => String.Equals(attribute.Name.LocalName, attributeName, StringComparison.OrdinalIgnoreCase))
					.Select(attribute => ((XElement)attribute.Parent).Name.LocalName + "=" + attribute.Value);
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
