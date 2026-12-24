/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using System.Xml.Linq;

using NUnit.Framework;

using Alphora.Dataphor.DAE;
using Alphora.Dataphor.DAE.Client;
using Alphora.Dataphor.DAE.Debug;
using Alphora.Dataphor.DAE.Runtime;
using Alphora.Dataphor.DAE.Runtime.Data;
using Alphora.Dataphor.DAE.Service;
using Alphora.Dataphor.Dataphoria;
using Alphora.Dataphor.Dataphoria.Designers;
using Alphora.Dataphor.Dataphoria.FormDesigner.DesignerTree;
using Alphora.Dataphor.Frontend.Client;
using Alphora.Dataphor.Frontend.Client.Windows;
using Alphora.Dataphor.TestFixtures;

using CustomDesignerForm = Alphora.Dataphor.Dataphoria.FormDesigner.CustomFormDesigner;
using DesignerForm = Alphora.Dataphor.Dataphoria.FormDesigner.FormDesigner;
using DilxDocument = Alphora.Dataphor.BOP.DilxDocument;
using DropLinePosition = Alphora.Dataphor.Dataphoria.FormDesigner.DropLinePosition;
using PaletteItem = Alphora.Dataphor.Dataphoria.FormDesigner.PaletteItem;
using Inheritance = Alphora.Dataphor.BOP.Inheritance;
using Persistence = Alphora.Dataphor.BOP.Persistence;
using WindowsSession = Alphora.Dataphor.Frontend.Client.Windows.Session;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The form designer's copy gesture: an element dropped onto another one with the drag menu's <em>Copy</em>, or
	/// dragged with Control held, is copied into the tree. Both gestures end in
	/// <c>DesignerNode.CopyFromNode</c>, which is what this fixture calls.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The copy is made by serializing the element and reading it straight back through the client's own serializer, so
	/// what the gesture needs is a frontend session - hence a real server, the <c>Frontend</c> library registered, and a
	/// form designer over a stand-in development environment. <see cref="FormSaveRuntimeStateTest"/> builds the session
	/// the same way and records the reasoning about ports and aliases.
	/// </para>
	/// <para>
	/// No drag and no window: <c>CopyFromNode</c> is public, the two gestures differ only in how they reach it, and
	/// driving a real drag needs a shown form and a message loop, which is a hang rather than a failure when a step does
	/// not complete.
	/// </para>
	/// </remarks>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	public class FormDesignerCopyNodeTest
	{
		private const string InstanceName = "UIFormDesignerCopy";

		/// <summary>The class the node-type table has for a form document's root, which the deserializer is handed rather than finding.</summary>
		private const string RootClassName = "FormInterface";

		/// <summary>The libraries the server carries: the node-type table and the designer's images are the Frontend library's documents, and its own descriptor requires SimpleDevice.</summary>
		private static readonly string[] _libraries = new string[] { "Frontend", "SimpleDevice" };

		private const string Document =
			"<interface xmlns:bop=\"www.alphora.com/schemas/bop\" bop:name=\"Probe\" text=\"Probe form\">\r\n" +
			"  <column bop:name=\"Root\">\r\n" +
			"    <statictext bop:name=\"Text\" text=\"probe\" />\r\n" +
			"    <column bop:name=\"Target\" />\r\n" +
			"  </column>\r\n" +
			"</interface>";

		/// <summary>
		/// A form holding a source and a grid bound to it, with a sibling container to copy the grid onto: the
		/// settings a copy can lose are the ones naming an element outside the copy, and a grid's source is one.
		/// </summary>
		private const string BoundDocument =
			"<interface xmlns:bop=\"www.alphora.com/schemas/bop\" bop:name=\"Bound\" text=\"Bound form\">\r\n" +
			"  <source bop:name=\"Source1\" expression=\"table { row { 1 ID } }\" />\r\n" +
			"  <column bop:name=\"Root\">\r\n" +
			"    <grid bop:name=\"Grid\" source=\"Source1\" />\r\n" +
			"    <column bop:name=\"Target\" />\r\n" +
			"  </column>\r\n" +
			"</interface>";

		/// <summary>
		/// A form holding a container of two elements whose names differ only by a trailing number, and a sibling
		/// container to copy that container onto: naming a copied element walks back over trailing numbers, so this is
		/// the shape in which two copied elements can both arrive at the same name.
		/// </summary>
		private const string SiblingDocument =
			"<interface xmlns:bop=\"www.alphora.com/schemas/bop\" bop:name=\"Siblings\" text=\"Siblings form\">\r\n" +
			"  <column bop:name=\"Root\">\r\n" +
			"    <column bop:name=\"Group\">\r\n" +
			"      <statictext bop:name=\"Text\" text=\"first\" />\r\n" +
			"      <statictext bop:name=\"Text1\" text=\"second\" />\r\n" +
			"    </column>\r\n" +
			"    <column bop:name=\"Target\" />\r\n" +
			"  </column>\r\n" +
			"</interface>";

		/// <summary>
		/// A form whose <c>Group</c> carries what this session cannot read: an attribute no node has a member for, and
		/// elements whose class is not in the node-type table. The second of those has the name a copy of <c>Text</c>
		/// would be given if only the elements in the tree were asked.
		/// </summary>
		private const string UnreadDocument =
			"<interface xmlns:bop=\"www.alphora.com/schemas/bop\" bop:name=\"Unread\" text=\"Unread form\">\r\n" +
			"  <column bop:name=\"Root\">\r\n" +
			"    <column bop:name=\"Group\" notarealattribute=\"surprise\">\r\n" +
			"      <notarealnode bop:name=\"Missing\" caption=\"keep me\"><notarealnode bop:name=\"Inner\" /></notarealnode>\r\n" +
			"      <statictext bop:name=\"Text\" text=\"probe\" />\r\n" +
			"      <notarealnode bop:name=\"Text1\" />\r\n" +
			"    </column>\r\n" +
			"    <column bop:name=\"Target\" />\r\n" +
			"  </column>\r\n" +
			"</interface>";

		private HostedInstance _instance;
		private DataSession _dataSession;
		private WindowsSession _frontendSession;
		private StandInDataphoria _dataphoria;
		private DesignerForm _designer;

		[OneTimeSetUp]
		public void SetUpFixture()
		{
			_instance = new HostedInstance(InstanceName, false, 0, NativeSessionManager.IdleTimeInSeconds, _libraries);
			try
			{
				_dataSession = new DataSession();
				_dataSession.Alias = _instance.NewAlias("FormDesignerCopyCase");
				_dataSession.Open();
				_dataSession.Execute("EnsureLibraryRegistered('Frontend');");

				// False: the fixture keeps the data session, because the form designer disposes the frontend session it
				// is given when it is disposed and the teardown below must not depend on the order of the two.
				_frontendSession = new WindowsSession(_dataSession, false);
				_dataphoria = new StandInDataphoria(_frontendSession);

				// The constructor the program uses, which prepares the session the designer serializes with and loads
				// the palette - both of which read the Frontend library's documents.
				_designer = new DesignerForm(_dataphoria, "FormDesignerCopyCase");
			}
			catch
			{
				// NUnit does not run the one-time teardown of a fixture whose one-time setup threw, and the server is
				// already up by here.
				TearDownFixture();
				throw;
			}
		}

		[OneTimeTearDown]
		public void TearDownFixture()
		{
			try
			{
				if (_designer != null)
				{
					_designer.Dispose();
					_designer = null;
				}
			}
			finally
			{
				try
				{
					if (_dataphoria != null)
					{
						_dataphoria.Dispose();
						_dataphoria = null;
					}
				}
				finally
				{
					try
					{
						if (_dataSession != null)
						{
							_dataSession.Dispose();
							_dataSession = null;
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
			}
		}

		/// <summary>
		/// An element dropped onto another one with <em>Copy</em> is copied: the target gains a copy of the element,
		/// carrying its author's settings and a name of its own, and nothing is reported to the errors pane.
		/// </summary>
		[Test]
		public void CopyingAnElementOntoAnotherCopiesTheElement()
		{
			IHost host = _frontendSession.CreateHost();
			try
			{
				Deserializer deserializer = _frontendSession.CreateDeserializer();
				INode root = (INode)deserializer.Deserialize(Document, _frontendSession.NodeTypeTable.CreateInstance(RootClassName));
				root.Owner = host;

				DesignerTree tree = new DesignerTree();
				try
				{
					tree.FormDesigner = _designer;
					DesignerNode rootNode = tree.AddNode(root);

					DesignerNode source = FindNode(rootNode, "Text");
					DesignerNode target = FindNode(rootNode, "Target");
					int warningsBefore = _dataphoria.ReportedWarnings();

					target.CopyFromNode(source, DropLinePosition.OnNode);

					Assert.That(target.Node.Children.Count, Is.EqualTo(1), "the target did not gain the copy");
					INode copy = target.Node.Children[0];
					Assert.That(copy, Is.InstanceOf<IStaticText>(), "the copy is not the element that was copied");
					Assert.That(((IStaticText)copy).Text, Is.EqualTo("probe"), "the copy did not keep the element's own settings");
					Assert.That(copy.Name, Is.Not.EqualTo(source.Node.Name), "the copy has the name of the element it was copied from");
					Assert.That(copy.Name, Is.Not.Null.And.Not.Empty, "the copy was not given a name");
					Assert.That(target.Nodes.Count, Is.EqualTo(1), "the designer's tree does not show the copy");
					Assert.That
					(
						_dataphoria.ReportedWarnings(), Is.EqualTo(warningsBefore),
						"the copy was reported to the errors pane"
					);
				}
				finally
				{
					tree.Dispose();
				}
			}
			finally
			{
				host.Dispose();
			}
		}

		/// <summary>
		/// The copy keeps the settings that name elements outside it: a grid copied onto another container is still
		/// bound to the form's source, and nothing is reported to the errors pane.
		/// </summary>
		/// <remarks>
		/// The serializer deletes such attributes unless told not to, which left a dragged copy of a grid unbound and
		/// silent while the same copy made through <em>Copy</em> and <em>Paste</em> arrived bound.
		/// </remarks>
		[Test]
		public void CopyingAnElementKeepsWhatItPointsAt()
		{
			IHost host = _frontendSession.CreateHost();
			try
			{
				Deserializer deserializer = _frontendSession.CreateDeserializer();
				INode root = (INode)deserializer.Deserialize(BoundDocument, _frontendSession.NodeTypeTable.CreateInstance(RootClassName));

				// The copy resolves the names it keeps by searching the host, so the form has to be in the host's tree.
				root.Owner = host;

				DesignerTree tree = new DesignerTree();
				try
				{
					tree.FormDesigner = _designer;
					DesignerNode rootNode = tree.AddNode(root);

					DesignerNode source = FindNode(rootNode, "Grid");
					DesignerNode target = FindNode(rootNode, "Target");
					ISource bound = ((IGrid)source.Node).Source;
					Assert.That(bound, Is.Not.Null, "the grid this case copies is not bound to the form's source");
					int warningsBefore = _dataphoria.ReportedWarnings();

					target.CopyFromNode(source, DropLinePosition.OnNode);

					Assert.That(target.Node.Children.Count, Is.EqualTo(1), "the target did not gain the copy");
					INode copy = target.Node.Children[0];
					Assert.That(((IGrid)copy).Source, Is.SameAs(bound), "the copy lost the source its author bound it to");
					Assert.That
					(
						_dataphoria.ReportedWarnings(), Is.EqualTo(warningsBefore),
						"the copy was reported to the errors pane"
					);
				}
				finally
				{
					tree.Dispose();
				}
			}
			finally
			{
				host.Dispose();
			}
		}

		/// <summary>
		/// Every element in a copied container is given a name of its own: a form cannot carry two elements of the same
		/// name, because a setting naming one of them - and the designer's own search - resolves to whichever comes
		/// first in the tree.
		/// </summary>
		[Test]
		public void CopyingAContainerGivesEveryCopiedElementItsOwnName()
		{
			IHost host = _frontendSession.CreateHost();
			try
			{
				Deserializer deserializer = _frontendSession.CreateDeserializer();
				INode root = (INode)deserializer.Deserialize(SiblingDocument, _frontendSession.NodeTypeTable.CreateInstance(RootClassName));
				root.Owner = host;

				DesignerTree tree = new DesignerTree();
				try
				{
					tree.FormDesigner = _designer;
					DesignerNode rootNode = tree.AddNode(root);

					DesignerNode source = FindNode(rootNode, "Group");
					DesignerNode target = FindNode(rootNode, "Target");

					target.CopyFromNode(source, DropLinePosition.OnNode);

					List<string> names = new List<string>();
					CollectNames(root, names);
					Assert.That
					(
						names, Is.Unique,
						"the copy gave two elements the same name, so a setting naming one of them resolves to the wrong element"
					);
				}
				finally
				{
					tree.Dispose();
				}
			}
			finally
			{
				host.Dispose();
			}
		}

		/// <summary>
		/// An element dropped from the palette is given a name too: the drop and the copy share the step that puts a new
		/// element into the tree, and the row the user is about to type a name into shows the name it was given.
		/// </summary>
		[Test]
		public void DroppingAPaletteItemNamesTheNewElement()
		{
			IHost host = _frontendSession.CreateHost();
			try
			{
				Deserializer deserializer = _frontendSession.CreateDeserializer();
				INode root = (INode)deserializer.Deserialize(Document, _frontendSession.NodeTypeTable.CreateInstance(RootClassName));
				root.Owner = host;

				DesignerTree tree = new DesignerTree();
				try
				{
					tree.FormDesigner = _designer;
					DesignerNode rootNode = tree.AddNode(root);
					DesignerNode target = FindNode(rootNode, "Target");

					PaletteItem item = new PaletteItem();
					item.ClassName = "StaticText";

					target.AddNew(item, DropLinePosition.OnNode);

					Assert.That(target.Node.Children.Count, Is.EqualTo(1), "the target did not gain the element");
					INode added = target.Node.Children[0];
					Assert.That(added.Name, Is.Not.Null.And.Not.Empty, "the new element was not given a name");
					Assert.That(target.Nodes.Count, Is.EqualTo(1), "the designer's tree does not show the new element");
					Assert.That
					(
						((DesignerNode)target.Nodes[0]).Text, Does.Contain(added.Name),
						"the row the user types into does not show the name the element was given"
					);
				}
				finally
				{
					tree.Dispose();
				}
			}
			finally
			{
				host.Dispose();
			}
		}

		/// <summary>
		/// Designing a form that is already running and saving it unchanged keeps what the client's own load of that
		/// form could not read, where it was.
		/// </summary>
		[Test]
		public void SavingARunningFormKeepsWhatItsLoadCouldNotRead()
		{
			XElement saved = SaveRunningForm(designer => { });

			XElement group = Named(saved, "Group");
			Assert.That((string)group.Attribute("notarealattribute"), Is.EqualTo("surprise"), saved.ToString());
			Assert.That(NamesOf(group.Elements()), Is.EqualTo(new string[] { "Missing", "Text", "Text1" }), saved.ToString());
			Assert.That((string)Named(group, "Missing").Attribute("caption"), Is.EqualTo("keep me"), saved.ToString());
		}

		/// <summary>
		/// A copied element brings its unread content along, and no name is in the document twice - neither one the copy
		/// brought nor one an element in the tree was given.
		/// </summary>
		[Test]
		public void CopyingAnElementCopiesWhatTheLoadCouldNotReadOfIt()
		{
			XElement saved =
				SaveRunningForm
				(
					designer => designer.Node("Target").CopyFromNode(designer.Node("Group"), DropLinePosition.OnNode)
				);

			XElement copy = Named(saved, "Target").Elements().Single();
			Assert.That((string)copy.Attribute("notarealattribute"), Is.EqualTo("surprise"), saved.ToString());
			Assert.That
			(
				copy.Elements().Select(element => element.Name.LocalName),
				Is.EqualTo(new string[] { "notarealnode", "statictext", "notarealnode" }),
				saved.ToString()
			);
			Assert.That(NamesOf(saved.DescendantsAndSelf()), Is.Unique.IgnoreCase, saved.ToString());
			Assert.That(NamesOf(Named(saved, "Group").Elements()), Is.EqualTo(new string[] { "Missing", "Text", "Text1" }), "the original was renamed");
		}

		/// <summary>
		/// Cutting an element and pasting it elsewhere moves its unread content with it, under the names it had.
		/// </summary>
		/// <remarks> Replaces what is on this machine's clipboard, as <see cref="ClipboardActionTest"/> does. </remarks>
		[Test]
		public void CuttingAndPastingAnElementMovesWhatTheLoadCouldNotReadOfIt()
		{
			XElement saved =
				SaveRunningForm
				(
					designer =>
					{
						designer.Node("Group").CutToClipboard();
						designer.Node("Target").PasteFromClipboard();
					}
				);

			XElement moved = Named(saved, "Target").Elements().Single();
			Assert.That((string)moved.Attribute("notarealattribute"), Is.EqualTo("surprise"), saved.ToString());
			Assert.That
			(
				NamesOf(moved.DescendantsAndSelf()),
				Is.EqualTo(new string[] { "Group", "Missing", "Inner", "Text", "Text1" }),
				saved.ToString()
			);
		}

		/// <summary>
		/// Customizing a form that is already running, with an element copied: the saved difference, merged back into the
		/// form it customizes, deletes nothing the load could not read and adds the copy with what it carries.
		/// </summary>
		/// <remarks>
		/// The save that can do more than lose content: for an attribute the ancestor has and the designer does not, the
		/// difference holds an instruction to remove it from every later load.
		/// </remarks>
		[Test]
		public void CustomizingARunningFormKeepsWhatItsLoadCouldNotRead()
		{
			DilxDocument saved = new DilxDocument();
			DesignRunningForm
			(
				dataphoria => new RunningCustomFormDesigner(dataphoria),
				(designer, host) =>
				{
					designer.New(host);
					designer.Node("Target").CopyFromNode(designer.Node("Group"), DropLinePosition.OnNode);
					saved.Read(designer.SavedText());
				}
			);

			XDocument merged = XDocument.Parse(UnreadDocument);
			Inheritance.Merge(merged, XDocument.Parse(saved.Content));

			XElement group = Named(merged.Root, "Group");
			Assert.That((string)group.Attribute("notarealattribute"), Is.EqualTo("surprise"), saved.Content);
			Assert.That(NamesOf(group.Elements()), Is.EqualTo(new string[] { "Missing", "Text", "Text1" }), saved.Content);
			XElement copy = Named(merged.Root, "Target").Elements().Single();
			Assert.That((string)copy.Attribute("notarealattribute"), Is.EqualTo("surprise"), saved.Content);
			Assert.That
			(
				copy.Elements().Select(element => element.Name.LocalName),
				Is.EqualTo(new string[] { "notarealnode", "statictext", "notarealnode" }),
				saved.Content
			);
		}

		/// <summary>
		/// Typing a name that an unread element of the form has is refused, as typing one the tree shows is: the save
		/// would write the name twice.
		/// </summary>
		[Test]
		public void RenamingAnElementToTheNameOfAnUnreadOneIsRefused()
		{
			XElement saved =
				SaveRunningForm
				(
					designer =>
						// What the tree raises when the user finishes typing; editing a label for real needs a shown window.
						typeof(DesignerTree).GetMethod("OnAfterLabelEdit", BindingFlags.Instance | BindingFlags.NonPublic).Invoke
						(
							designer.Tree,
							new object[] { new NodeLabelEditEventArgs(designer.Node("Text"), "missing") }
						)
				);

			Assert.That(NamesOf(saved.DescendantsAndSelf()), Is.Unique.IgnoreCase, saved.ToString());
		}

		/// <summary>An element whose name ends in more digits than an integer holds can be copied: the copy is numbered after the whole name.</summary>
		[Test]
		public void ANameEndingInALongNumberIsMadeUnique()
		{
			// No session: naming an element only searches the host's tree.
			Host host = new Host(null);
			try
			{
				StaticText original = new StaticText();
				original.Name = "Text20261224123456";
				host.Children.Add(original);
				StaticText copy = new StaticText();
				copy.Name = original.Name;
				host.Children.Add(copy);

				host.GetUniqueName(copy);

				Assert.That(copy.Name, Is.EqualTo("Text202612241234561"));
			}
			finally
			{
				host.Dispose();
			}
		}

		/// <summary>
		/// What a save writes for <see cref="UnreadDocument"/> after the given gesture, in a designer attached to a form
		/// the client itself loaded and is running.
		/// </summary>
		/// <remarks>
		/// <c>New(IHost)</c>, which is <em>Edit Copy...</em>, rather than the <c>Open(IHost)</c> of <em>Edit...</em>: the
		/// second needs a stored document and an environment that registers designers, and both attach the host alike.
		/// </remarks>
		private XElement SaveRunningForm(Action<RunningFormDesigner> gesture)
		{
			XElement saved = null;
			DesignRunningForm
			(
				dataphoria => new RunningFormDesigner(dataphoria),
				(designer, host) =>
				{
					designer.New(host);
					gesture(designer);
					saved = XDocument.Parse(designer.SavedText()).Root;
				}
			);
			return saved;
		}

		/// <summary>Runs an action over a designer and a host the client itself loaded <see cref="UnreadDocument"/> into and opened.</summary>
		/// <remarks>The session is this call's own, because disposing a designer disposes the session it was given.</remarks>
		private void DesignRunningForm<T>(Func<IDataphoria, T> createDesigner, Action<T, IHost> action) where T : DesignerForm
		{
			WindowsSession session = new WindowsSession(_dataSession, false);
			StandInDataphoria dataphoria = new StandInDataphoria(session);
			try
			{
				IHost host = session.CreateHost();
				try
				{
					// Before the load, because constructing a designer is what loads the session's node types here, and
					// disposed before the host, whose form it detaches itself from. Not a using statement: the designer
					// implements IDisposable.Dispose explicitly, as a method that does nothing.
					T designer = createDesigner(dataphoria);
					try
					{
						// A D4 string literal, which the host evaluates without asking the server.
						host.Load("'" + UnreadDocument + "'", session.CreateForm());
						host.Open();
						action(designer, host);
					}
					finally
					{
						designer.Dispose();
					}
				}
				finally
				{
					host.Dispose();
				}
			}
			finally
			{
				dataphoria.Dispose();
			}
		}

		private static XElement Named(XElement root, string name)
		{
			return root.DescendantsAndSelf().Single(element => (string)element.Attribute(Persistence.XmlBOPName) == name);
		}

		private static string[] NamesOf(IEnumerable<XElement> elements)
		{
			return elements.Select(element => (string)element.Attribute(Persistence.XmlBOPName)).ToArray();
		}

		/// <summary>The names of the element and of everything under it, in tree order.</summary>
		private static void CollectNames(INode node, List<string> names)
		{
			names.Add(node.Name);
			foreach (INode child in node.Children)
				CollectNames(child, names);
		}

		/// <summary>The designer node for the element of the given name, which is the row a user would drag.</summary>
		private static DesignerNode FindNode(DesignerNode node, string name)
		{
			if (node.Node.Name == name)
				return node;
			foreach (DesignerNode child in node.Nodes)
			{
				DesignerNode found = FindNode(child, name);
				if (found != null)
					return found;
			}
			return null;
		}

		/// <summary>The form designer, with the node tree a user works in and the text a save would write open to a case.</summary>
		private sealed class RunningFormDesigner : DesignerForm
		{
			public RunningFormDesigner(IDataphoria dataphoria) : base(dataphoria, "FormDesignerCopyCase") { }

			public DesignerTree Tree { get { return FNodesTree; } }

			public DesignerNode Node(string name)
			{
				return FindNode((DesignerNode)FNodesTree.Nodes[0], name);
			}

			public string SavedText()
			{
				CapturingBuffer buffer = new CapturingBuffer(Dataphoria);
				RequestSave((DesignService)Service, buffer);
				// The designer writes a byte-order mark into the text itself, which only a reader of bytes skips.
				return buffer.Text.TrimStart('\uFEFF');
			}
		}

		/// <summary>The same of the designer that saves a customization.</summary>
		private sealed class RunningCustomFormDesigner : CustomDesignerForm
		{
			public RunningCustomFormDesigner(IDataphoria dataphoria) : base(dataphoria, "FormDesignerCopyCase") { }

			public DesignerNode Node(string name)
			{
				return FindNode((DesignerNode)FNodesTree.Nodes[0], name);
			}

			public string SavedText()
			{
				CapturingBuffer buffer = new CapturingBuffer(Dataphoria);
				RequestSave((DesignService)Service, buffer);
				return buffer.Text;
			}
		}

		/// <summary>Where a save writes to, keeping the text.</summary>
		private sealed class CapturingBuffer : DesignBuffer
		{
			public CapturingBuffer(IDataphoria dataphoria) : base(dataphoria, null) { }

			public string Text { get; private set; }

			public override void SaveData(string data) { Text = data; }

			public override string GetDescription() { return "captured"; }
			public override bool LocatorNameMatches(string name) { return false; }
			public override void SaveBinaryData(Stream data) { throw new NotSupportedException(); }
			public override string LoadData() { throw new NotSupportedException(); }
			public override void LoadData(Stream data) { throw new NotSupportedException(); }
		}

		/// <summary>
		/// What the development environment looks like to a form designer: an errors pane that counts what is reported
		/// to it, the frontend session the fixture opened, and a throw for everything else.
		/// </summary>
		/// <remarks>
		/// A throw rather than a null answer, so that a designer gesture growing a dependency on the rest of the
		/// environment says so here rather than failing somewhere further away. <c>DebuggerPauseWaitTest</c> carries a
		/// second stand-in of this interface, for the debugger's own members; the two overlap in the errors pane alone
		/// and are deliberately separate, each answering only what its subject reaches.
		/// </remarks>
		private sealed class StandInDataphoria : IDataphoria
		{
			public StandInDataphoria(WindowsSession frontendSession)
			{
				_frontendSession = frontendSession;
				_warnings = new ErrorListView();
				_warnings.OnWarningsAdded += delegate { Interlocked.Increment(ref _reportedWarnings); };
				_warnings.OnErrorsAdded += delegate { Interlocked.Increment(ref _reportedWarnings); };
			}

			private readonly WindowsSession _frontendSession;
			private ErrorListView _warnings;
			private int _reportedWarnings;

			/// <summary>How many times something has been reported to the errors pane.</summary>
			public int ReportedWarnings()
			{
				return Volatile.Read(ref _reportedWarnings);
			}

			public void Dispose()
			{
				if (_warnings != null)
				{
					_warnings.Dispose();
					_warnings = null;
				}
				if (Disposed != null)
					Disposed(this, EventArgs.Empty);
			}

			public event EventHandler Disposed;

			// The members a form designer reaches

			/// <summary>None: the property grid asks for services of its own when an element is selected, and does without.</summary>
			public object GetService(Type serviceType) { return null; }

			public ErrorListView Warnings { get { return _warnings; } }

			public WindowsSession FrontendSession { get { return _frontendSession; } }

			public WindowsSession GetLiveDesignableFrontendSession() { return _frontendSession; }

			public bool IsConnected { get { return true; } }

			public object Invoke(Delegate method)
			{
				return Invoke(method, null);
			}

			public object Invoke(Delegate method, params object[] args)
			{
				return method.DynamicInvoke(args);
			}

			// Accessors that do nothing rather than fields: this stand-in is handed an open session and never connects,
			// disconnects or changes its designer libraries, so there is nothing to raise them from.
			public event EventHandler Connected { add { } remove { } }
			public event EventHandler Disconnected { add { } remove { } }
			public event EventHandler OnFormDesignerLibrariesChanged { add { } remove { } }

			// Everything else: present because the interface declares it, and reached by nothing a copy does.

			private static Exception NotUsed()
			{
				return new NotSupportedException("a form designer copy does not use this member of IDataphoria");
			}

			public IServerProcess UtilityProcess { get { throw NotUsed(); } }
			public DataSession DataSession { get { throw NotUsed(); } }
			public BOP.Settings Settings { get { throw NotUsed(); } }
			public Dataphoria.Debugger Debugger { get { throw NotUsed(); } }

			public FileDesignBuffer PromptForFileBuffer(IDesigner designer, string fileName) { throw NotUsed(); }
			public DocumentDesignBuffer PromptForDocumentBuffer(IDesigner designer, string libraryName, string documentName) { throw NotUsed(); }
			public void RefreshDocuments(string libraryName) { throw NotUsed(); }
			public void OpenFiles(string[] args) { throw NotUsed(); }
			public IDesigner GetDesigner(DesignBuffer buffer) { throw NotUsed(); }
			public IDesigner OpenDesigner(DesignerInfo info, DesignBuffer buffer) { throw NotUsed(); }
			public DesignBuffer DesignBufferFromLocator(out DesignerInfo info, DebugLocator locator) { throw NotUsed(); }
			public void OpenLocator(DebugLocator locator) { throw NotUsed(); }
			public DesignerInfo GetDefaultDesigner(string documentTypeID) { throw NotUsed(); }
			public IServerCursor OpenCursor(string query) { throw NotUsed(); }
			public IServerCursor OpenCursor(string query, DataParams paramsValue) { throw NotUsed(); }
			public void CloseCursor(IServerCursor cursor) { throw NotUsed(); }
			public IDataValue EvaluateQuery(string query) { throw NotUsed(); }
			public IDataValue EvaluateQuery(string query, DataParams paramsValue) { throw NotUsed(); }
			public void ExecuteScript(string script) { throw NotUsed(); }
			public void Execute(string query, DataParams paramsValue, Action<DAE.Runtime.Data.IRow> action) { throw NotUsed(); }
			public Dataphoria.TextEditor.TextEditor EvaluateAndEdit(string expression, string documentTypeID) { throw NotUsed(); }
			public void RefreshLibraries() { throw NotUsed(); }
			public void EnsureSecurityRegistered() { throw NotUsed(); }
			public void AttachForm(Dataphoria.BaseForm form) { throw NotUsed(); }
			public void InvokeHelp(string keyword) { throw NotUsed(); }
			public bool DocumentExists(string libraryName, string documentName) { throw NotUsed(); }
			public void CheckDocumentOverwrite(string libraryName, string documentName) { throw NotUsed(); }
			public void EnsureServerConnection() { throw NotUsed(); }
			public void Disconnect() { throw NotUsed(); }
			public IDesigner NewDesigner() { throw NotUsed(); }
			public void OpenFile() { throw NotUsed(); }
			public void OpenFileWith() { throw NotUsed(); }
			public void SaveCatalog() { throw NotUsed(); }
			public void BackupCatalog() { throw NotUsed(); }
			public void UpgradeLibraries() { throw NotUsed(); }
			public string GetCurrentLibraryName() { throw NotUsed(); }
			public void AddDesignerForm(IFormInterface interfaceValue, IDesigner designer) { throw NotUsed(); }
			public DesignerInfo ChooseDesigner(string documentTypeID) { throw NotUsed(); }
			public void RegisterDesigner(DesignBuffer buffer, IDesigner designer) { throw NotUsed(); }
			public void UnregisterDesigner(DesignBuffer buffer) { throw NotUsed(); }
			public void CheckNotRegistered(DesignBuffer buffer) { throw NotUsed(); }
			public bool LocateToError(Exception exception) { throw NotUsed(); }
			public void ErrorHighlighted(Exception exception) { throw NotUsed(); }
			public void ErrorSelected(Exception exception) { throw NotUsed(); }
		}
	}
}
