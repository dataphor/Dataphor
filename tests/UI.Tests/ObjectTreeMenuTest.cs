/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Debug;
using Alphora.Dataphor.Dataphoria;
using Alphora.Dataphor.Dataphoria.ObjectTree.Nodes;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The menus of the development environment's catalog browser, item by item. These cases hold the replacement of the
	/// removed Windows Forms menu types: on .NET 10 ContextMenu and MenuItem throw PlatformNotSupportedException from
	/// their constructors, so before ui-dataphoria-project every one of them failed on the first line of the node's menu
	/// builder. They are also the guard on a mechanical pass over 46 sites in 16 files - a separator left as a
	/// dash-captioned menu item, a shortcut dropped or a default item lost compiles perfectly well.
	/// </summary>
	/// <remarks>
	/// No node here needs a server: DataNode.Dataphoria returns null outside a tree and no menu builder or refresher
	/// reads it. Only the LibraryNode refresh case needs a tree at all, because setting Current makes the node measure
	/// its own caption against the tree's font.
	/// </remarks>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	public class ObjectTreeMenuTest
	{
		// The captions, spelled out rather than read from Strings: these are what the user sees, and asserting them
		// against the same resource the product reads would asssert nothing.
		private const string Refresh = "&Refresh";
		private const string Add = "&Add...";
		private const string View = "&View...";
		private const string Edit = "&Edit...";
		private const string Delete = "&Delete...";
		private const string Drop = "&Drop...";
		private const string ShowGenerated = "Show Generated Objects";
		private const string ShowSystem = "Show System Objects";
		private const string ViewDependencies = "View De&pendencies";
		private const string ViewDependents = "Vie&w Dependents";
		private const string EmitCreateScript = "Em&it Create Script";
		private const string EmitDropScript = "Emi&t Drop Script";
		private const string Attach = "A&ttach...";
		private const string AttachLibraries = "Attach &Libraries...";
		private const string Register = "&Register With Reconciliation";
		private const string Unregister = "Un&register With Reconciliation";
		private const string Load = "Register Without Reconci&liation";
		private const string Unload = "Unregister Without Reconci&liation";
		private const string Detach = "De&tach...";
		private const string SetAsCurrent = "&Set As Current";
		private const string OpenRegisterScript = "&Open Register Script";
		private const string Upgrades = "&Upgrades...";
		private const string UpgradeLibrary = "U&pgrade";
		private const string Start = "&Start";
		private const string Open = "&Open";
		private const string OpenWith = "Open &With...";
		private const string Execute = "&Execute";
		private const string Customize = "&New Customization";
		private const string Show = "&Show";
		private const string Browse = "&Browse";
		private const string Derive = "D&erive...";
		private const string ManageUsers = "Manage &Users";
		private const string ReconciliationMode = "Reconciliation &Mode";
		private const string Disconnect = "&Disconnect";
		private const string ViewLog = "&View Log...";
		private const string NewDesigner = "&New Designer...";
		private const string OpenFile = "&Open File...";
		private const string OpenFileWith = "Open File &With...";
		private const string UpgradeLibraries = "&Upgrade Libraries...";

		/// <summary>The positions in a LibraryNode's menu that its refresher reaches; pinned by TheLibraryNodeMenu.</summary>
		private const int RegisterIndex = 4;
		private const int LoadIndex = 5;
		private const int DetachIndex = 6;
		private const int SetAsCurrentIndex = 7;
		private const int UpgradeLibraryIndex = 11;

		/// <summary> One expected menu row: a menu item with its caption and shortcut, or a separator. </summary>
		private sealed class Row
		{
			private Row(string text, Keys shortcutKeys, bool separator, bool available)
			{
				Text = text;
				ShortcutKeys = shortcutKeys;
				IsSeparator = separator;
				Available = available;
			}

			public static Row Item(string text)
			{
				return new Row(text, Keys.None, false, true);
			}

			public static Row Item(string text, Keys shortcutKeys)
			{
				return new Row(text, shortcutKeys, false, true);
			}

			/// <summary>An item the node hid with Available = false, which stays in the collection.</summary>
			public static Row Unavailable(string text, Keys shortcutKeys)
			{
				return new Row(text, shortcutKeys, false, false);
			}

			public static Row Separator()
			{
				return new Row(String.Empty, Keys.None, true, true);
			}

			public static Row UnavailableSeparator()
			{
				return new Row(String.Empty, Keys.None, true, false);
			}

			public string Text { get; private set; }
			public Keys ShortcutKeys { get; private set; }
			public bool IsSeparator { get; private set; }
			public bool Available { get; private set; }
		}

		[Test]
		public void TheListNodeMenu()
		{
			AssertMenu(new UserListNode(), null, Row.Item(Refresh, Keys.F5));
		}

		[Test]
		public void TheBrowseNodeMenu()
		{
			AssertMenu
			(
				new ApplicationListNode(),
				null,
				Row.Item(Add, Keys.Insert),
				Row.Separator(),
				Row.Item(Refresh, Keys.F5)
			);
		}

		[Test]
		public void TheLibraryListNodeMenu()
		{
			AssertMenu
			(
				new LibraryListNode(),
				null,
				Row.Item(Add, Keys.Insert),
				Row.Item(Attach),
				Row.Item(AttachLibraries),
				Row.Separator(),
				Row.Item(Refresh, Keys.F5)
			);
		}

		[Test]
		public void TheItemNodeMenu()
		{
			AssertMenu(new UserNode("Admin"), null, Row.Item(View, Keys.Control | Keys.F2));
		}

		/// <summary>
		/// The schema list nodes' two filter toggles, which are the only Checked items outside the device node's
		/// reconciliation submenu. Generated objects are hidden and system objects shown, as in 3.1.
		/// </summary>
		[Test]
		public void TheSchemaListNodeMenu()
		{
			ScalarTypeListNode node = new ScalarTypeListNode("Sample");
			AssertMenu
			(
				node,
				null,
				Row.Item(ShowGenerated),
				Row.Item(ShowSystem),
				Row.Separator(),
				Row.Item(Refresh, Keys.F5)
			);
			Assert.That(((ToolStripMenuItem)node.NodeMenu.Items[0]).Checked, Is.False, ShowGenerated);
			Assert.That(((ToolStripMenuItem)node.NodeMenu.Items[1]).Checked, Is.True, ShowSystem);
		}

		[Test]
		public void TheSchemaItemNodeMenu()
		{
			AssertMenu
			(
				new ScalarTypeNode(new ScalarTypeListNode("Sample"), "Sample.Money"),
				null,
				Row.Item(View, Keys.Control | Keys.F2),
				Row.Item(Drop, Keys.Delete),
				Row.Item(ViewDependencies),
				Row.Item(ViewDependents),
				Row.Separator(),
				Row.Item(EmitCreateScript),
				Row.Item(EmitDropScript)
			);
		}

		[Test]
		public void TheRootSchemaNodeMenu()
		{
			AssertMenu
			(
				new RootSchemaNode("Sample"),
				null,
				Row.Item(EmitCreateScript),
				Row.Item(EmitDropScript)
			);
		}

		[Test]
		public void TheLibraryNodeMenu()
		{
			AssertMenu
			(
				new LibraryNode(new LibraryListNode(), "Sample"),
				SetAsCurrent,
				Row.Item(Delete, Keys.Delete),
				Row.Item(Edit, Keys.F2),
				Row.Item(View, Keys.Control | Keys.F2),
				Row.Separator(),
				Row.Item(Register),
				Row.Item(Load),
				Row.Item(Detach),
				Row.Item(SetAsCurrent),
				Row.Item(OpenRegisterScript),
				Row.Separator(),
				Row.Item(Upgrades),
				Row.Item(UpgradeLibrary)
			);
		}

		[Test]
		public void TheApplicationNodeMenu()
		{
			AssertMenu
			(
				new ApplicationNode(new ApplicationListNode(), "Shipping", "Shipping Sample"),
				Start,
				Row.Item(Start),
				Row.Item(EmitCreateScript),
				Row.Separator(),
				Row.Item(Delete, Keys.Delete),
				Row.Item(Edit, Keys.F2),
				Row.Item(View, Keys.Control | Keys.F2)
			);
		}

		[Test]
		public void TheServerNodeMenu()
		{
			AssertMenu
			(
				new ServerNode(false),
				null,
				Row.Item(Disconnect),
				Row.Item(ViewLog),
				Row.Separator(),
				Row.Item(NewDesigner),
				Row.Item(OpenFile),
				Row.Item(OpenFileWith),
				Row.Separator(),
				Row.Item(UpgradeLibraries)
			);
		}

		[Test]
		public void TheSecurityListNodeMenu()
		{
			AssertMenu(new SecurityListNode(), null, Row.Item(ManageUsers));
		}

		/// <summary>
		/// The document list does not offer Add: a document arrives by being dropped on the node. The two items
		/// BrowseNode built are still in the collection and reported unavailable, which is what Available means and
		/// Visible would not have shown.
		/// </summary>
		/// <remarks>
		/// The Add item is also disabled, which is the half that takes its Insert shortcut away: an item taken out of a
		/// menu with Available keeps the shortcut it registered on the strip and still runs its handler for it, so
		/// hiding alone would leave Insert opening the Add Document form this menu does not offer.
		/// </remarks>
		[Test]
		public void TheDocumentListNodeMenuDoesNotOfferAdd()
		{
			DocumentListNode node = new DocumentListNode("Sample");
			AssertMenu
			(
				node,
				null,
				Row.Unavailable(Add, Keys.Insert),
				Row.UnavailableSeparator(),
				Row.Item(Refresh, Keys.F5)
			);
			Assert.That(node.NodeMenu.Items[0].Enabled, Is.False, "the hidden Add item must not answer to Insert");
		}

		[Test]
		public void TheDocumentNodeMenu()
		{
			AssertMenu
			(
				new DocumentNode(new DocumentListNode("Sample"), "Notes", "txt"),
				Open,
				Row.Item(Open),
				Row.Item(OpenWith),
				Row.Separator(),
				Row.Item(Delete, Keys.Delete),
				Row.Item(Edit, Keys.F2),
				Row.Item(View, Keys.Control | Keys.F2)
			);
		}

		[Test]
		public void TheD4DocumentNodeMenu()
		{
			AssertMenu
			(
				new D4DocumentNode(new DocumentListNode("Sample"), "Register", "d4"),
				Open,
				Row.Item(Open),
				Row.Item(OpenWith),
				Row.Item(Execute, Keys.F9),
				Row.Separator(),
				Row.Item(Delete, Keys.Delete),
				Row.Item(Edit, Keys.F2),
				Row.Item(View, Keys.Control | Keys.F2)
			);
		}

		[Test]
		public void TheFormDocumentNodeMenu()
		{
			AssertMenu
			(
				new FormDocumentNode(new DocumentListNode("Sample"), "Browse", "dfd"),
				Open,
				Row.Item(Open),
				Row.Item(OpenWith),
				Row.Item(Customize),
				Row.Item(Show, Keys.F9),
				Row.Separator(),
				Row.Item(Delete, Keys.Delete),
				Row.Item(Edit, Keys.F2),
				Row.Item(View, Keys.Control | Keys.F2)
			);
		}

		[Test]
		public void TheTableNodeMenu()
		{
			AssertMenu
			(
				new TableNode(new TableListNode("Sample"), "Sample.Customer"),
				Browse,
				Row.Item(Browse),
				Row.Item(Derive),
				Row.Separator(),
				Row.Item(View, Keys.Control | Keys.F2),
				Row.Item(Drop, Keys.Delete),
				Row.Item(ViewDependencies),
				Row.Item(ViewDependents),
				Row.Separator(),
				Row.Item(EmitCreateScript),
				Row.Item(EmitDropScript)
			);
		}

		[Test]
		public void TheOperatorNodeMenu()
		{
			AssertMenu
			(
				new OperatorNode(new OperatorListNode("Sample"), "Sample.Total", "Total(System.Integer)", new DebugLocator("doc:Sample", 1, 1)),
				Open,
				Row.Item(Open),
				Row.Item(View, Keys.Control | Keys.F2),
				Row.Item(Drop, Keys.Delete),
				Row.Item(ViewDependencies),
				Row.Item(ViewDependents),
				Row.Separator(),
				Row.Item(EmitCreateScript),
				Row.Item(EmitDropScript)
			);
		}

		/// <summary>
		/// The one submenu in the object tree. 3.1 built it with MenuItem's (text, MenuItem[]) constructor; the
		/// equivalent is ToolStripMenuItem's (text, image, params ToolStripItem[]) one, and its four children keep the
		/// Checked state that reports the device's reconciliation mode.
		/// </summary>
		[Test]
		public void TheDeviceNodeMenuCarriesTheReconciliationSubmenu()
		{
			DeviceNode node =
				new DeviceNode
				(
					new DeviceListNode("Sample"),
					"Sample.Device",
					DAE.Language.D4.ReconcileMode.Startup | DAE.Language.D4.ReconcileMode.Command
				);

			AssertMenu
			(
				node,
				null,
				Row.Item(ReconciliationMode),
				Row.Item(View, Keys.Control | Keys.F2),
				Row.Item(Drop, Keys.Delete),
				Row.Item(ViewDependencies),
				Row.Item(ViewDependents),
				Row.Separator(),
				Row.Item(EmitCreateScript),
				Row.Item(EmitDropScript)
			);

			ToolStripMenuItem mode = (ToolStripMenuItem)node.NodeMenu.Items[0];
			Assert.That(mode.DropDownItems.Cast<ToolStripItem>().Select(item => item.Text), Is.EqualTo(new[] { "&None", "&Startup", "&Command", "&Automatic" }));
			Assert.That(((ToolStripMenuItem)mode.DropDownItems[0]).Checked, Is.False, "None");
			Assert.That(((ToolStripMenuItem)mode.DropDownItems[1]).Checked, Is.True, "Startup");
			Assert.That(((ToolStripMenuItem)mode.DropDownItems[2]).Checked, Is.True, "Command");
			Assert.That(((ToolStripMenuItem)mode.DropDownItems[3]).Checked, Is.False, "Automatic");
		}

		/// <summary>
		/// The one refresher in the object tree, which now runs on ContextMenuStrip.Opening where it ran on
		/// ContextMenu.Popup. It is what makes Register and Load read Unregister and Unload once a library is registered,
		/// and the only place the tree computes an enabled state from live catalog state.
		/// </summary>
		[Test]
		public void TheLibraryNodeMenuRefreshesFromTheLibrarysState()
		{
			using (BaseTree tree = new BaseTree())
			{
				LibraryNodeProbe node = new LibraryNodeProbe("Sample");
				tree.AddBaseNode(node);
				ToolStripItemCollection items = node.NodeMenu.Items;

				// Unregistered, loadable, no upgrade pending: Set As Current is unreachable, Detach is the only way out.
				Assert.That(items[RegisterIndex].Text, Is.EqualTo(Register));
				Assert.That(items[LoadIndex].Text, Is.EqualTo(Load));
				Assert.That(items[RegisterIndex].Enabled, Is.True);
				Assert.That(items[LoadIndex].Enabled, Is.True);
				Assert.That(items[DetachIndex].Enabled, Is.True);
				Assert.That(items[SetAsCurrentIndex].Enabled, Is.False);
				Assert.That(items[UpgradeLibraryIndex].Enabled, Is.False);

				node.Registered = true;
				node.UpdateMenu();
				Assert.That(items[RegisterIndex].Text, Is.EqualTo(Unregister));
				Assert.That(items[LoadIndex].Text, Is.EqualTo(Unload));
				Assert.That(items[DetachIndex].Enabled, Is.False, "a registered library cannot be detached");
				Assert.That(items[SetAsCurrentIndex].Enabled, Is.True);
				Assert.That(items[UpgradeLibraryIndex].Enabled, Is.False);

				node.UpgradeRequired = true;
				node.UpdateMenu();
				Assert.That(items[UpgradeLibraryIndex].Enabled, Is.True);

				node.Current = true;
				node.UpdateMenu();
				Assert.That(items[SetAsCurrentIndex].Enabled, Is.False, "the current library is already current");

				node.Registered = false;
				node.CanLoad = false;
				node.UpdateMenu();
				Assert.That(items[LoadIndex].Enabled, Is.False, "an unregistered library that cannot load");
			}
		}

		/// <summary> The four libraries the node refuses to unregister, hard-coded in UpdateNodeMenu. </summary>
		[TestCase("System")]
		[TestCase("General")]
		[TestCase("Frontend")]
		[TestCase("SimpleDevice")]
		public void TheFourBuiltInLibrariesCannotBeRegisteredOrUnregistered(string libraryName)
		{
			ToolStripItemCollection items = new LibraryNode(null, libraryName).NodeMenu.Items;
			Assert.That(items[RegisterIndex].Enabled, Is.False);
			Assert.That(items[LoadIndex].Enabled, Is.False, "Load follows Register");
		}

		/// <summary>
		/// Asserts a node's menu row by row, then which row the tree would run on a double-click or on Enter. The bold
		/// caption and BaseNode.DefaultMenuItem are the two halves of MenuItem.DefaultItem, which ToolStripMenuItem has
		/// no equivalent of, so both are checked here and nowhere else.
		/// </summary>
		private static void AssertMenu(BaseNode node, string expectedDefaultItemText, params Row[] expected)
		{
			ContextMenuStrip menu = node.NodeMenu;
			Assert.That(menu, Is.Not.Null);
			Assert.That(menu.Items.Cast<ToolStripItem>().Select(item => item.Text), Is.EqualTo(expected.Select(row => row.Text)));

			for (int index = 0; index < expected.Length; index++)
			{
				ToolStripItem item = menu.Items[index];
				string where = node.GetType().Name + " item " + index + " (" + expected[index].Text + ")";
				Assert.That(item, Is.TypeOf(expected[index].IsSeparator ? typeof(ToolStripSeparator) : typeof(ToolStripMenuItem)), where);
				Assert.That(item.Available, Is.EqualTo(expected[index].Available), where);
				Assert.That(item.Font.Bold, Is.EqualTo(!expected[index].IsSeparator && (expected[index].Text == expectedDefaultItemText)), where);

				ToolStripMenuItem menuItem = item as ToolStripMenuItem;
				if (menuItem != null)
					Assert.That(menuItem.ShortcutKeys, Is.EqualTo(expected[index].ShortcutKeys), where);
			}

			if (expectedDefaultItemText == null)
				Assert.That(node.DefaultMenuItem, Is.Null);
			else
			{
				Assert.That(node.DefaultMenuItem, Is.Not.Null);
				Assert.That(node.DefaultMenuItem.Text, Is.EqualTo(expectedDefaultItemText));
				Assert.That(menu.Items, Does.Contain(node.DefaultMenuItem));
			}
		}

		/// <summary> Reaches the protected UpdateNodeMenu, which the menu's Opening event calls. </summary>
		private sealed class LibraryNodeProbe : LibraryNode
		{
			public LibraryNodeProbe(string libraryName) : base(null, libraryName) { }

			public void UpdateMenu()
			{
				UpdateNodeMenu(NodeMenu);
			}
		}
	}
}
