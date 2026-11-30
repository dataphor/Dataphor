/*
	Alphora Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.ComponentModel;
using System.Windows.Forms;
using System.Drawing;

namespace Alphora.Dataphor.Dataphoria
{
	public class BaseTree : TreeView
	{
		public BaseTree()
		{
			AllowDrop = true;
			BorderStyle = BorderStyle.None;
			LabelEdit = false;
			ShowRootLines = false;
			CausesValidation = false;
			HideSelection = false;
		}

		/// <remarks>
		/// The selected node's menu goes on the tree *control*, as the node's ContextMenu did in 3.1, and not on the
		/// TreeNode: measured 2026-11-29, a ContextMenuStrip assigned to a control gets its items' ShortcutKeys
		/// processed and scoped to that control, while one assigned to a TreeNode gets no shortcut processing at all.
		/// That is what keeps F5 Refresh, Del Delete/Drop, F2 Edit, Ins Add, Ctrl+F2 View and F9 Execute/Show working,
		/// and what keeps a right-click on empty tree space showing the selected node's menu.
		/// </remarks>
		protected override void OnAfterSelect(TreeViewEventArgs args)
		{
			base.OnAfterSelect(args);
			if (args.Node != null)
				ContextMenuStrip = ((BaseNode)args.Node).NodeMenu;
			else
				ContextMenuStrip = null;
		}

		protected override void OnMouseDown(MouseEventArgs args)
		{
			base.OnMouseDown(args);
			TreeNode node = GetNodeAt(args.X, args.Y);
			if (node != null)
				SelectedNode = node;
		}

		/// <remarks>
		/// 3.1 scanned the tree's menu for the item with MenuItem.DefaultItem set; ToolStripMenuItem has no such
		/// property, so the node carries the item instead. Like 3.1 this reads the enabled state as of the menu's last
		/// build or opening and does not refresh the menu first.
		/// </remarks>
		private bool ExecuteDefaultMenuItem()
		{
			BaseNode node = SelectedNode as BaseNode;
			if (node != null)
			{
				ToolStripMenuItem item = node.DefaultMenuItem;
				if ((item != null) && item.Enabled)
				{
					item.PerformClick();
					return true;
				}
			}
			return false;
		}

		public BaseNode GetNodeAtScreen(Point point)
		{
			point = PointToClient(point);
			return (BaseNode)GetNodeAt(point.X, point.Y);
		}

		protected override void OnDoubleClick(EventArgs args)
		{
			TreeNode node = GetNodeAtScreen(Control.MousePosition);
			if (node != null)
				ExecuteDefaultMenuItem();
			else
				base.OnDoubleClick(args);
		}

		protected override bool ProcessDialogKey(Keys key)
		{
			if (key == Keys.Enter)
				return ExecuteDefaultMenuItem() || base.ProcessDialogKey(key);
			else
				return base.ProcessDialogKey(key);
		}

		public static void ProcessMode(BaseNode node)
		{
			switch (node.BuildMode)
			{
				case BuildMode.OnDisplay :
					node.Build();
					break;
				case BuildMode.OnExpand :
					if (!node.Built)
						node.Nodes.Add(new TreeNode());	// HACK: to show an expansion indicator, a child node must be present
					break;
			}
		}

		protected override void OnBeforeExpand(TreeViewCancelEventArgs args)
		{
			BaseNode node = (BaseNode)args.Node;
			node.Build();
			foreach (BaseNode childNode in node.Nodes)
				ProcessMode(childNode);
		}

		public void AddBaseNode(BaseNode node)
		{
			Nodes.Add(node);
			ProcessMode(node);
		}

		public void InsertBaseNode(int index, BaseNode node)
		{
			Nodes.Insert(index, node);
			ProcessMode(node);
		}
	}

	public class BaseNode : TreeNode
	{
		private ContextMenuStrip _nodeMenu;
		/// <summary> The node's menu: built on first use, refreshed whenever it opens. </summary>
		/// <remarks>
		/// <para>
		/// Not an override of TreeNode.ContextMenuStrip - that member is not virtual - and deliberately not named after
		/// it either, a lazily-building getter hiding a framework member being a trap. BaseTree.OnAfterSelect assigns
		/// this to the tree control, which is where the items' shortcut keys are processed.
		/// </para>
		/// <para>
		/// NOTE: nothing disposes a node's strip, as nothing disposed its menu in 3.1 - TreeNode is not IDisposable and
		/// TreeNode.Remove is not virtual, so there is no hook. A ListNode refresh that removes and re-creates children
		/// drops their strips for the garbage collector, and ToolStripManager holds tool strips weakly, so they are
		/// collectable. The bold font the DefaultMenuItem setter below makes is on the same account - one per node that
		/// has a default item, and a ToolStripItem does not dispose a font set on it either. If the object tree is ever
		/// refreshed often enough for this to show up as handles or memory, give BaseNode an explicit teardown and call
		/// it from wherever children are removed.
		/// </para>
		/// </remarks>
		public ContextMenuStrip NodeMenu
		{
			get
			{
				if (_nodeMenu == null)
				{
					_nodeMenu = GetNodeMenu();
					if (_nodeMenu != null)
					{
						_nodeMenu.Opening += new CancelEventHandler(NodeMenuOpening);
						UpdateNodeMenu(_nodeMenu);
					}
				}
				return _nodeMenu;
			}
		}

		protected virtual ContextMenuStrip GetNodeMenu()
		{
			return null;
		}

		/// <remarks> Never cancels: the handler exists only to refresh the menu, as ContextMenu.Popup did. </remarks>
		private void NodeMenuOpening(object sender, CancelEventArgs args)
		{
			UpdateNodeMenu((ContextMenuStrip)sender);
		}

		protected virtual void UpdateNodeMenu(ContextMenuStrip menu)
		{
			// nothing
		}

		private ToolStripMenuItem _defaultMenuItem;
		/// <summary>
		/// The item the tree runs on a double-click and on Enter, and the one Windows Forms drew bold: the two halves of
		/// MenuItem.DefaultItem, which ToolStripMenuItem has no equivalent of. Setting it makes the item's caption bold.
		/// </summary>
		public ToolStripMenuItem DefaultMenuItem
		{
			get { return _defaultMenuItem; }
			set
			{
				_defaultMenuItem = value;
				if (value != null)
					value.Font = new Font(value.Font, FontStyle.Bold);
			}
		}

		// Child node building

		protected virtual void InternalRefresh()
		{
			ReconcileChildren();
		}

		/// <summary> Refreshes the child nodes if the node is built. </summary>
		public void Refresh()
		{
			if (Built)
				InternalRefresh();
		}

		protected virtual void InternalReconcileChildren()
		{
			// abstract
		}

		public virtual BuildMode BuildMode
		{
			get { return BuildMode.OnDisplay; }
		}

		/// <summary> Builds or refreshes (unconditionally) the child nodes. </summary>
		public void ReconcileChildren()
		{
			if (!_built)
				Build();
			else
				InternalReconcileChildren();
		}
		
		private bool _built;
		/// <summary> Indicates that the node has built its children. </summary>
		public bool Built
		{
			get { return _built; }
		}

		/// <summary> Builds the node's children if they are not already built. </summary>
		public void Build()
		{
			if (!_built)
			{
				if (BuildMode == BuildMode.OnExpand)
					Nodes.Clear();
				InternalReconcileChildren();
				_built = true;
			}
		}

		public void AddBaseNode(BaseNode node)
		{
			Nodes.Add(node);
			if (IsExpanded)
				BaseTree.ProcessMode(node);
		}

		public void InsertBaseNode(int index, BaseNode node)
		{
			Nodes.Insert(index, node);
			if (IsExpanded)
				BaseTree.ProcessMode(node);
		}
	}

	public enum BuildMode { Never, OnExpand, OnDisplay };
}
