/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Client.Controls;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The pop-up menus of the file and image controls. These are the cases that hold the replacement of the removed
	/// Windows Forms menu types: on .NET 10 ContextMenu and MenuItem throw PlatformNotSupportedException from their
	/// constructors, so before ui-controls-port both of these cases failed on the first line of BuildContextMenu.
	/// Neither needs a message loop - the menu is built lazily on first need, and building it is what these cases do.
	/// </summary>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	public class ContextMenuTest
	{
		/// <summary> One expected menu row: the item's type, its caption, whether its caption is bold, and its shortcut. </summary>
		private sealed class ExpectedItem
		{
			public ExpectedItem(Type itemType, string text, bool bold, Keys shortcutKeys)
			{
				ItemType = itemType;
				Text = text;
				Bold = bold;
				ShortcutKeys = shortcutKeys;
			}

			public Type ItemType { get; private set; }
			public string Text { get; private set; }
			public bool Bold { get; private set; }
			public Keys ShortcutKeys { get; private set; }
		}

		private static ExpectedItem Separator()
		{
			return new ExpectedItem(typeof(ToolStripSeparator), String.Empty, false, Keys.None);
		}

		/// <summary>
		/// The file control's menu. The bold caption is all there is to reproduce of MenuItem.DefaultItem, which Windows
		/// Forms drew bold and nothing more; opening the file on a double-click is the control's own OnDoubleClick.
		/// </summary>
		[Test]
		public void TheFileControlBuildsItsContextMenu()
		{
			ExpectedItem[] expected =
			{
				new ExpectedItem(typeof(DBFileMenuItem), "&Open", true, Keys.None),
				Separator(),
				new ExpectedItem(typeof(DBFileMenuItem), "&Save As...", false, Keys.None),
				new ExpectedItem(typeof(DBFileMenuItem), "&Load...", false, Keys.None),
				Separator(),
				new ExpectedItem(typeof(DBFileMenuItem), "Cl&ear", false, Keys.None)
			};

			using (FileControlProbe control = new FileControlProbe())
			{
				control.Build();
				AssertMenuIs(expected, control.ContextMenuStrip);
			}
		}

		/// <summary>
		/// The image control's menu, whose Copy and Paste items carry the accelerators that were MenuItem.Shortcut.
		/// Whether the framework delivers those keystrokes to a ContextMenuStrip item is a run-time question nothing in
		/// this repository has ever exercised, on either framework; it is on ui-windows-client-runs' manual checklist.
		/// </summary>
		[Test]
		public void TheImageControlBuildsItsContextMenu()
		{
			ExpectedItem[] expected =
			{
				new ExpectedItem(typeof(DBImageAspectMenuItem), "Ca&pture...", true, Keys.None),
				Separator(),
				new ExpectedItem(typeof(DBImageAspectMenuItem), "&Load...", false, Keys.None),
				new ExpectedItem(typeof(DBImageAspectMenuItem), "&Save As...", false, Keys.None),
				Separator(),
				new ExpectedItem(typeof(DBImageAspectMenuItem), "&Copy", false, Keys.Control | Keys.C),
				new ExpectedItem(typeof(DBImageAspectMenuItem), "&Paste", false, Keys.Control | Keys.V),
				new ExpectedItem(typeof(DBImageAspectMenuItem), "Cl&ear", false, Keys.None)
			};

			using (ImageControlProbe control = new ImageControlProbe())
			{
				control.Build();
				AssertMenuIs(expected, control.ContextMenuStrip);
			}
		}

		/// <summary>
		/// Asserts the items in order. Every menu item of an unbound control is disabled, which is the state
		/// UpdateEnabled computes for a control with no value and no data link, and is also what shows that
		/// UpdateMenuItems reached each one - a ToolStripItem starts out enabled, as the separators here still are. What
		/// an enabled item looks like needs a live DataView, which is test-ui-attached-data-view.
		/// </summary>
		private static void AssertMenuIs(ExpectedItem[] expected, ContextMenuStrip strip)
		{
			Assert.That(strip, Is.Not.Null);
			Assert.That(strip.Items.Cast<ToolStripItem>().Select(item => item.Text), Is.EqualTo(expected.Select(item => item.Text)));

			for (int index = 0; index < expected.Length; index++)
			{
				ToolStripItem item = strip.Items[index];
				string where = "item " + index + " (" + expected[index].Text + ")";
				Assert.That(item, Is.TypeOf(expected[index].ItemType), where);
				Assert.That(item.Font.Bold, Is.EqualTo(expected[index].Bold), where);
				Assert.That(item.Enabled, Is.EqualTo(!(item is ToolStripMenuItem)), where);

				ToolStripMenuItem menuItem = item as ToolStripMenuItem;
				if (menuItem != null)
				{
					Assert.That(menuItem.ShortcutKeys, Is.EqualTo(expected[index].ShortcutKeys), where);
					// Only where a shortcut is expected: ShowShortcutKeys is true by default, so asserting it on an item the
					// product never sets it on would assert the framework rather than the conversion.
					if (expected[index].ShortcutKeys != Keys.None)
						Assert.That(menuItem.ShowShortcutKeys, Is.True, where);
				}
			}
		}

		/// <summary>
		/// Which strip the control owns. Building the menu is the only thing ui-controls-port added rather than ported, so
		/// 3.1 behaviour cannot characterize it: the control disposes a strip it built itself, and leaves a strip assigned
		/// from outside alone - neither replacing its items nor disposing it. Assigning one from outside is what
		/// Dataphoria's debug views do to share one menu between a grid and its own rows.
		/// </summary>
		[Test]
		public void OnlyTheContextMenuStripTheControlBuiltIsDisposedWithIt()
		{
			ContextMenuStrip builtStrip;
			using (FileControlProbe control = new FileControlProbe())
			{
				control.Build();
				builtStrip = control.ContextMenuStrip;
				Assert.That(builtStrip, Is.Not.Null);
			}
			Assert.That(builtStrip.IsDisposed, Is.True, "a strip the control built");

			using (ContextMenuStrip assignedStrip = new ContextMenuStrip())
			{
				using (FileControlProbe control = new FileControlProbe())
				{
					control.ContextMenuStrip = assignedStrip;
					control.Build();
					Assert.That(control.ContextMenuStrip, Is.SameAs(assignedStrip));
					Assert.That(assignedStrip.Items, Is.Empty);
				}
				Assert.That(assignedStrip.IsDisposed, Is.False, "a strip assigned from outside");
			}
		}

		/// <summary> Reaches the protected BuildContextMenu, which is what a right-click or the focus would call. </summary>
		private sealed class FileControlProbe : DBFile
		{
			public void Build()
			{
				BuildContextMenu();
			}
		}

		private sealed class ImageControlProbe : DBImageAspect
		{
			public void Build()
			{
				BuildContextMenu();
			}
		}
	}
}
