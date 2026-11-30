/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
using System;
using System.Windows.Forms;
using System.Collections;

using Alphora.Dataphor.Dataphoria;

namespace Alphora.Dataphor.Dataphoria.ObjectTree.Nodes
{
	public abstract class ListNode : DataNode
	{
		public override BuildMode BuildMode
		{
			get { return BuildMode.OnExpand; }
		}

		protected override ContextMenuStrip GetNodeMenu()
		{
			ContextMenuStrip menu = new ContextMenuStrip();
			menu.Items.Add(new ToolStripMenuItem(Strings.ObjectTree_RefreshMenuText, null, new EventHandler(RefreshClicked), Keys.F5));
			return menu;
		}

		private void RefreshClicked(object sender, EventArgs args)
		{
			Refresh();
		}
		
		protected virtual bool SortChildren
		{
			get { return true; }
		}

		protected abstract string GetChildExpression();

		protected virtual DAE.Runtime.DataParams GetParams()
		{
			return null;
		}
		
		protected abstract BaseNode CreateChildNode(DAE.Runtime.Data.IRow row);

        // NOTE: quadratic in the number of children, and the tree redraws on every one of them - there is no
        // BeginUpdate/EndUpdate pair anywhere in this path. Each row scans the existing nodes (FindByKey), removes
        // from an ArrayList by identity, and inserts by a backwards insertion sort, and each stale node is removed
        // from the tree one at a time at the end. Measured by hand 2026-11-29 (ui-dataphoria-port) on the System
        // library's operator list: about 10 s to show its 1,078 operators and about 35 s to drop back to 843. That is
        // the original behaviour, unchanged by the modernization, it only happens when a human asks for a list this
        // large, and the window stays responsive while it runs - so it is left alone. If a list this size stops being
        // the worst case, or someone has to wait on it, the cheap half is a BeginUpdate/EndUpdate pair around the
        // whole reconcile and a dictionary keyed the way FindByKey compares.
        protected override void InternalReconcileChildren()
        {
            ArrayList items = new ArrayList(Nodes.Count);
            foreach (TreeNode node in Nodes)
                items.Add(node);
            Dataphoria.Execute(GetChildExpression(), GetParams(), ARow =>
                                                                      {
                                                                          TreeNode node = FindByKey(ARow);
                                                                          if (node != null)
                                                                          {
                                                                              items.Remove(node);
                                                                              ReconcileNode((BaseNode)node, ARow);
                                                                          }
                                                                          else
                                                                              AddNode(CreateChildNode(ARow));
                                                                      });
            foreach (TreeNode node in items)
                Nodes.Remove(node);
        }

 		/// <summary> Finds the first node using the specified row. </summary>
		/// <returns> The matching node reference or null (if not found). </returns>
		public BaseNode FindByKey(DAE.Runtime.Data.IRow row)
		{
			ItemNode itemNode;
			foreach (TreeNode node in Nodes)
			{
				itemNode = node as ItemNode;
				if ((itemNode != null) && itemNode.IsEqual(row))
					return itemNode;
			}
			return null;
		}

 		/// <summary> Finds the first node using the specified text. </summary>
		/// <returns> The matching node reference or null (if not found). </returns>
		public BaseNode FindByText(string text)
		{
			foreach (TreeNode node in Nodes)
			{
				if (node.Text.Trim() == text)
					return node as BaseNode;
			}
			return null;
		}

		public void AddNode(BaseNode node)
		{
			if (SortChildren)
			{
				// Insertion sort
				for (int i = Nodes.Count - 1; i >= 0; i--)
				{
					if (String.Compare(node.Text, Nodes[i].Text) > 0)
					{
						InsertBaseNode(i + 1, node);
						return;
					}
				}
				InsertBaseNode(0, node);
			}
			else
				AddBaseNode(node);
		}
		
		protected virtual void ReconcileNode(BaseNode node, DAE.Runtime.Data.IRow row)
		{
			// Stub for node-level reconciliation
		}
	}
	
	public abstract class BrowseNode : ListNode
	{
		protected ToolStripSeparator _addSeparator;
		protected ToolStripMenuItem _addMenuItem;

		protected override ContextMenuStrip GetNodeMenu()
		{
			ContextMenuStrip menu = base.GetNodeMenu();
			_addSeparator = new ToolStripSeparator();
			menu.Items.Insert(0, _addSeparator);
			_addMenuItem = new ToolStripMenuItem(Strings.ObjectTree_AddMenuText, null, new EventHandler(AddClicked), Keys.Insert);
			menu.Items.Insert(0, _addMenuItem);
			return menu;
		}

		protected void SetInsertOpenState(Frontend.Client.IFormInterface form)
		{
			form.MainSource.OpenState = DAE.Client.DataSetState.Insert;
		}

		protected virtual void AddClicked(object sender, EventArgs args)
		{
			Frontend.Client.Windows.IWindowsFormInterface form = Dataphoria.FrontendSession.LoadForm(null, AddDocument(), new Frontend.Client.FormInterfaceHandler(SetInsertOpenState));
			try
			{
				if (form.ShowModal(Frontend.Client.FormMode.Insert) != DialogResult.OK)
					throw new AbortException();
				BaseNode node = CreateChildNode(form.MainSource.DataView.ActiveRow);
				AddNode(node);
				TreeView.SelectedNode = node;
			}
			finally
			{
				form.HostNode.Dispose();
			}
		}

		protected abstract string AddDocument();
	}

	public abstract class ItemNode : DataNode
	{
		public override BuildMode BuildMode
		{
			get { return BuildMode.Never; }
		}

		protected override ContextMenuStrip GetNodeMenu()
		{
			ContextMenuStrip menu = new ContextMenuStrip();
			menu.Items.Add(new ToolStripMenuItem(Strings.ObjectTree_ViewMenuText, null, new EventHandler(ViewClicked), Keys.Control | Keys.F2));
			return menu;
		}

		public ListNode ParentList
		{
			get { return (ListNode)Parent; }
		}

		protected abstract string ViewDocument();

		protected virtual void UpdateText()
		{
		}

		public abstract string GetFilter();

		public abstract bool IsEqual(DAE.Runtime.Data.IRow row);

		public virtual void View()
		{
			using (Frontend.Client.Windows.IWindowsFormInterface form = (Frontend.Client.Windows.IWindowsFormInterface)Dataphoria.FrontendSession.CreateForm())
			{
				Dataphoria.FrontendSession.CreateHost().Load(ViewDocument(), form);
				form.MainSource.Filter = GetFilter();
				form.HostNode.Open();
				form.ShowModal(Frontend.Client.FormMode.None);
			}
		}

		private void ViewClicked(object sender, EventArgs args)
		{
			View();
		}
	}

	public abstract class EditableItemNode : ItemNode
	{
		protected override ContextMenuStrip GetNodeMenu()
		{
			ContextMenuStrip menu = base.GetNodeMenu();
			menu.Items.Insert(0, new ToolStripMenuItem(Strings.ObjectTree_EditMenuText, null, new EventHandler(EditClicked), Keys.F2));
			menu.Items.Insert(0, new ToolStripMenuItem(Strings.ObjectTree_DeleteMenuText, null, new EventHandler(DeleteClicked), Keys.Delete));
			return menu;
		}

		protected virtual string EditDocument()
		{
			return String.Empty;
		}
		
		protected virtual string DeleteDocument()
		{
			return String.Empty;
		}
		
		private string _newText;
		
		protected virtual string KeyColumnName()
		{
			return null;
		}

		private void EditDataViewOnValidate(object sender, EventArgs args)
		{
			string AKey = KeyColumnName();
			if (AKey != null)
				_newText = ((DAE.Client.DataView)sender)[AKey].AsDisplayString;
			else
				_newText = Text;
		}

		protected virtual void PrepareEditForm(Frontend.Client.Windows.IWindowsFormInterface form)
		{
			form.MainSource.Filter = GetFilter();
		}

		public virtual void Edit()
		{
			using (Frontend.Client.Windows.IWindowsFormInterface form = (Frontend.Client.Windows.IWindowsFormInterface)Dataphoria.FrontendSession.CreateForm())
			{
				Dataphoria.FrontendSession.CreateHost().Load(EditDocument(), form);
				PrepareEditForm(form);
				form.HostNode.Open();
				form.MainSource.DataView.OnValidate += new EventHandler(EditDataViewOnValidate);
				if (form.ShowModal(Frontend.Client.FormMode.Edit) != DialogResult.OK)
					throw new AbortException();
				if (_newText != Text.Trim())
					NameChanged(_newText);
			}
		}

		protected virtual void NameChanged(string newName)
		{
			ListNode parent = ParentList;
			Parent.Nodes.Remove(this);
			UpdateText();
			parent.AddNode(this);
			TreeView.SelectedNode = this;
		}

		private void EditClicked(object sender, EventArgs args)
		{
			Edit();
		}
		
		public virtual void Delete()
		{
			using (Frontend.Client.Windows.IWindowsFormInterface form = (Frontend.Client.Windows.IWindowsFormInterface)Dataphoria.FrontendSession.CreateForm())
			{
				Dataphoria.FrontendSession.CreateHost().Load(DeleteDocument(), form);
				form.MainSource.Filter = GetFilter();
				form.HostNode.Open();
				if (form.ShowModal(Frontend.Client.FormMode.Delete) != DialogResult.OK)
					throw new AbortException();
			}
			Remove();
		}

		private void DeleteClicked(object sender, EventArgs args)
		{
			Delete();
		}
	}

	public abstract class SchemaListNode : ListNode
	{
		protected const string SchemaListFilter = 
			@"
				where (Library_Name = ALibraryName) 
				where (AShowGenerated or not(IsGenerated)) 
					and (AShowSystem or not(IsSystem))
			";

		public SchemaListNode(string libraryName)
		{
			_libraryName = libraryName;
		}

		protected override ContextMenuStrip GetNodeMenu()
		{
			ContextMenuStrip menu = base.GetNodeMenu();
			ToolStripMenuItem menuItem = new ToolStripMenuItem(Strings.ObjectTree_ShowGeneratedObjects, null, new EventHandler(ShowGeneratedObjectsClicked));
			menuItem.Checked = false;
			menu.Items.Insert(0, menuItem);
			menuItem = new ToolStripMenuItem(Strings.ObjectTree_ShowSystemObjects, null, new EventHandler(ShowSystemObjectsClicked));
			menuItem.Checked = true;
			menu.Items.Insert(1, menuItem);
			menu.Items.Insert(2, new ToolStripSeparator());
			return menu;
		}

		private bool _showGeneratedObjects;
		public bool ShowGeneratedObjects { get { return _showGeneratedObjects; } }
		
		private bool _showSystemObjects = true;
		public bool ShowSystemObjects { get { return _showSystemObjects; } }

		protected override Alphora.Dataphor.DAE.Runtime.DataParams GetParams()
		{
			DAE.Runtime.DataParams paramsValue = new DAE.Runtime.DataParams();
			paramsValue.Add(DAE.Runtime.DataParam.Create(Dataphoria.UtilityProcess, "AShowGenerated", _showGeneratedObjects));
			paramsValue.Add(DAE.Runtime.DataParam.Create(Dataphoria.UtilityProcess, "AShowSystem", _showSystemObjects));
			paramsValue.Add(DAE.Runtime.DataParam.Create(Dataphoria.UtilityProcess, "ALibraryName", _libraryName));
			return paramsValue;
		}
		
		private void ShowGeneratedObjectsClicked(object sender, EventArgs args)
		{
			ToolStripMenuItem menuItem = (ToolStripMenuItem)sender;
			menuItem.Checked = !menuItem.Checked;
			_showGeneratedObjects = menuItem.Checked;
			Refresh();
		}

		private void ShowSystemObjectsClicked(object sender, EventArgs args)
		{
			ToolStripMenuItem menuItem = (ToolStripMenuItem)sender;
			menuItem.Checked = !menuItem.Checked;
			_showSystemObjects = menuItem.Checked;
			Refresh();
		}
		
		private string _libraryName;
		public string LibraryName
		{
			get { return _libraryName; }
		}

		public string QualifyObjectName(string name)
		{
			if (name.StartsWith("."))
				return name;
			else
				return _libraryName + "." + name;
		}

		public string UnqualifyObjectName(string name)
		{
			if (name.IndexOf(_libraryName) == 0)
				return name.Substring(_libraryName.Length + 1);
			else
				return "." + name;
		}
	}

	public abstract class SchemaItemNode : ItemNode
	{
		protected override ContextMenuStrip GetNodeMenu()
		{
			ContextMenuStrip menu = base.GetNodeMenu();
			menu.Items.Add(new ToolStripMenuItem(Strings.ObjectTree_DropMenuText, null, new EventHandler(DropClicked), Keys.Delete));
			menu.Items.Add(new ToolStripMenuItem(Strings.ObjectTree_ViewDependencies, null, new EventHandler(ViewDependenciesClicked)));
			menu.Items.Add(new ToolStripMenuItem(Strings.ObjectTree_ViewDependents, null, new EventHandler(ViewDependentsClicked)));
			menu.Items.Add(new ToolStripSeparator());
			menu.Items.Add(new ToolStripMenuItem(Strings.ObjectTree_EmitCreateScriptMenuText, null, new EventHandler(EmitCreateScriptClicked)));
			menu.Items.Add(new ToolStripMenuItem(Strings.ObjectTree_EmitDropScriptMenuText, null, new EventHandler(EmitDropScriptClicked)));
			return menu;
		}

		private SchemaListNode _parentSchemaList;
		public SchemaListNode ParentSchemaList
		{
			get { return _parentSchemaList; }
			set { _parentSchemaList = value; }
		}

		private string _objectName;
		public string ObjectName
		{
			get { return _objectName; }
			set
			{
				_objectName = value;
				UpdateText();
			}
		}

		public override bool IsEqual(DAE.Runtime.Data.IRow row)
		{
			return ((string)row["Name"] == _objectName);
		}

		public override string GetFilter()
		{
			return String.Format("Name = '{0}'", _objectName);
		}

		protected override void UpdateText()
		{
			Text = ParentSchemaList.UnqualifyObjectName(_objectName);
		}

		private void ViewDependentsClicked(object sender, EventArgs args)
		{
			ViewDependents();
		}
		
		private void ViewDependenciesClicked(object sender, EventArgs args)
		{
			ViewDependencies();
		}

		private void DropClicked(object sender, EventArgs args)
		{
			Drop();
		}

		private void EmitCreateScriptClicked(object sender, EventArgs args)
		{
			EmitCreate();
		}

		private void EmitDropScriptClicked(object sender, EventArgs args)
		{
			EmitDrop();
		}

		protected virtual void Drop()
		{
			// Confirm the deletion
			Frontend.Client.Windows.IWindowsFormInterface form = 
				Dataphoria.FrontendSession.LoadForm
				(
					null,
					".Frontend.Form('Frontend', 'DropDependents')"
				);
			try
			{
				Frontend.Client.ISource source = (Frontend.Client.ISource)form.FindNode("Dependents");
				source.Expression = 
					String.Format
					(
						@"	
							DependentObjects('{0}')
								over {{ Level, Sequence, Object_Description }}
								rename {{ Object_Description Description }}
								order by {{ Level desc, Sequence }}
						",
						ObjectName
					);
				source.Enabled = true;
				if (form.ShowModal(Frontend.Client.FormMode.Query) != DialogResult.OK)
					throw new AbortException();
			}
			finally
			{
				form.HostNode.Dispose();
			}

			// Emit and execute the drop script
			using (DAE.Runtime.Data.Scalar script = (DAE.Runtime.Data.Scalar)Dataphoria.EvaluateQuery(GetScriptDropExpression()))
				Dataphoria.ExecuteScript(script.AsString);

			ParentList.Refresh();
		}

		private string GetScriptDropExpression()
		{
			return String.Format(".System.ScriptDrop('{0}')", ObjectName);
		}

		protected virtual void EmitCreate()
		{
			Dataphoria.EvaluateAndEdit(String.Format(".System.Script('{0}')", ObjectName), "d4");
		}

		protected virtual void EmitDrop()
		{
			Dataphoria.EvaluateAndEdit(GetScriptDropExpression(), "d4");
		}

		protected virtual void ViewDependents()
		{
			Frontend.Client.Windows.IWindowsFormInterface form = 
				Dataphoria.FrontendSession.LoadForm
				(
					null,
					String.Format
					(
						@"
							Frontend.Derive
							(
								'
									DependentObjects(''{0}'')
										over {{ Level, Sequence, Object_Description }}
										rename {{ Object_Description Description }}
										adorn
										{{
											Description tags {{ Frontend.Priority = ''50'', Frontend.Width = ''60'' }},
											Level tags {{ Frontend.Priority = ''100'', Frontend.Width = ''7'' }},
											Sequence tags {{ Frontend.Priority = ''150'', Frontend.Width = ''12'' }}
										}}
											tags {{ Frontend.Title = ''{1}'' }}
										order by {{ Level desc, Sequence }}
								', 
								'List'
							)
						",
						ObjectName,
						Strings.DependentObjects
					)
				);
			try
			{
				if (form.ShowModal(Frontend.Client.FormMode.Query) != DialogResult.OK)
					throw new AbortException();
			}
			finally
			{
				form.HostNode.Dispose();
			}
		}

		protected virtual void ViewDependencies()
		{
			Frontend.Client.Windows.IWindowsFormInterface form = 
				Dataphoria.FrontendSession.LoadForm
				(
					null,
					String.Format
					(
						@"
							Frontend.Derive
							(
								'
									RequiredObjects(''{0}'')
										over {{ Level, Sequence, Object_Description }}
										rename {{ Object_Description Description }}
										adorn
										{{
											Description tags {{ Frontend.Priority = ''50'', Frontend.Width = ''60'' }},
											Level tags {{ Frontend.Priority = ''100'', Frontend.Width = ''7'' }},
											Sequence tags {{ Frontend.Priority = ''150'', Frontend.Width = ''12'' }}
										}}
											tags {{ Frontend.Title = ''{1}'' }}
										order by {{ Level desc, Sequence }}
								', 
								'List'
							)
						",
						ObjectName,
						Strings.RequiredObjects
					)
				);
			try
			{
				if (form.ShowModal(Frontend.Client.FormMode.Query) != DialogResult.OK)
					throw new AbortException();
			}
			finally
			{
				form.HostNode.Dispose();
			}
		}

		protected abstract string GetViewExpression();

		protected override string ViewDocument()
		{
			return String.Format(".Frontend.Derive('{0} adorn tags {{ Frontend.Title = ''{1}'' }}', 'View', false)", GetViewExpression(), Text);
		}
	}
}
