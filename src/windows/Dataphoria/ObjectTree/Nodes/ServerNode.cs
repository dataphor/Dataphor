/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
using System;
using System.Windows.Forms;

using Alphora.Dataphor.Frontend.Client.Windows;
using Alphora.Dataphor.Dataphoria;
using Alphora.Dataphor.DAE;

namespace Alphora.Dataphor.Dataphoria.ObjectTree.Nodes
{
	public class ServerNode : DataNode
	{
		public ServerNode(bool inProcess)
		{
			ImageIndex = inProcess ? 0 : 1;
			SelectedImageIndex = ImageIndex;
			Build();
		}
		
		protected override void InternalReconcileChildren()
		{
			if (_applicationNode == null)
			{
				_applicationNode = new ApplicationListNode();
				AddBaseNode(_applicationNode);
			}

			if (_libraryNode == null)
			{
				_libraryNode = new LibraryListNode();
				AddBaseNode(_libraryNode);
			}

			if (_securityNode == null)
			{
				_securityNode = new SecurityListNode();
				AddBaseNode(_securityNode);
			}
		}

		private LibraryListNode _libraryNode;
		public LibraryListNode LibraryNode { get { return _libraryNode; } }

		private SecurityListNode _securityNode;
		public SecurityListNode SecurityNode { get { return _securityNode; } }

		private ApplicationListNode _applicationNode;
		public ApplicationListNode ApplicationNode { get { return _applicationNode; } }

		// NOTE: these six fields are assigned when the menu is built and never read again, as they were in 3.1 - this
		// node has no UpdateNodeMenu, so none of its items ever changes caption or enabled state. They are kept because
		// they are where a refresher would reach: if the server node ever needs Disconnect greyed out while
		// disconnected, or Upgrade Libraries greyed out with none registered, override UpdateNodeMenu and read them.
		private ToolStripMenuItem _disconnectMenuItem;
		private ToolStripMenuItem _newDesignerMenuItem;
		private ToolStripMenuItem _openFileMenuItem;
		private ToolStripMenuItem _openFileWithMenuItem;
		//private ToolStripMenuItem FSaveCatalogMenuItem;
		//private ToolStripMenuItem FBackupCatalogMenuItem;
		private ToolStripMenuItem _upgradeLibrariesMenuItem;
		private ToolStripMenuItem _viewLogMenuItem;

		protected override ContextMenuStrip GetNodeMenu()
		{
			ContextMenuStrip menu = new ContextMenuStrip();
			menu.Items.Add(_disconnectMenuItem = new ToolStripMenuItem(Strings.DisconnectMenuText, null, new EventHandler(DisconnectClicked)));
			menu.Items.Add(_viewLogMenuItem = new ToolStripMenuItem(Strings.ViewLogMenuText, null, new EventHandler(ViewLogClicked)));
			menu.Items.Add(new ToolStripSeparator());
			menu.Items.Add(_newDesignerMenuItem = new ToolStripMenuItem(Strings.NewDesignerMenuText, null, new EventHandler(NewDesignerClicked)));
			menu.Items.Add(_openFileMenuItem = new ToolStripMenuItem(Strings.OpenFileMenuText, null, new EventHandler(OpenFileClicked)));
			menu.Items.Add(_openFileWithMenuItem = new ToolStripMenuItem(Strings.OpenFileWithMenuText, null, new EventHandler(OpenFileWithClicked)));
			menu.Items.Add(new ToolStripSeparator());
			//LMenu.Items.Add(FSaveCatalogMenuItem = new ToolStripMenuItem(Strings.Get("SaveCatalogMenuText"), null, new EventHandler(SaveCatalogClicked)));
			//LMenu.Items.Add(FBackupCatalogMenuItem = new ToolStripMenuItem(Strings.Get("BackupCatalogMenuText"), null, new EventHandler(BackupCatalogClicked)));
			menu.Items.Add(_upgradeLibrariesMenuItem = new ToolStripMenuItem(Strings.UpgradeLibrariesMenuText, null, new EventHandler(UpgradeLibrariesClicked)));
			return menu;
		}

		private void DisconnectClicked(object sender, EventArgs args)
		{
			Dataphoria.Disconnect();
		}
		
		private void ViewLogClicked(object sender, EventArgs args)
		{
			using (Frontend.Client.Windows.IWindowsFormInterface form = (Frontend.Client.Windows.IWindowsFormInterface)Dataphoria.FrontendSession.CreateForm())
			{
				Dataphoria.FrontendSession.CreateHost().Load("Derive('System.ListLogs', 'List')", form);
				form.HostNode.Open();
				form.ShowModal(Frontend.Client.FormMode.None);
				Dataphoria.EvaluateAndEdit("ShowLog(" + form.MainSource["Sequence"].AsString + ")", "txt");
			}
		}

		private void NewDesignerClicked(object sender, EventArgs args)
		{
			Dataphoria.NewDesigner();
		}

		private void OpenFileClicked(object sender, EventArgs args)
		{
			Dataphoria.OpenFile();
		}

		private void OpenFileWithClicked(object sender, EventArgs args)
		{
			Dataphoria.OpenFileWith();
		}
		
		private void SaveCatalogClicked(object sender, EventArgs args)
		{
			Dataphoria.SaveCatalog();
			MessageBox.Show(Strings.SaveCatalogSuccess);
		}

		private void BackupCatalogClicked(object sender, EventArgs args)
		{
			Dataphoria.BackupCatalog();
			MessageBox.Show(Strings.BackupCatalogSuccess);
		}
		
		private void UpgradeLibrariesClicked(object sender, EventArgs args)
		{
			Dataphoria.UpgradeLibraries();
			_libraryNode.RefreshRegistered();
			MessageBox.Show(Strings.UpgradeLibrariesSuccess);
		}

		// TODO: Schema editor disabled until complete
//		private void EditSchemaClicked(object ASender, EventArgs AArgs)
//		{
//			Connect();
//
//			string LScript;
//
//			IServerProcess LProcess = Server.DataSession.ServerSession.StartProcess();
//			try
//			{
//				IServerExpressionPlan LPlan = LProcess.PrepareExpression("table { row { ScriptCatalog() Script } }", null);
//				try
//				{
//					IServerCursor LCursor = LPlan.Open(null);
//					try
//					{
//						LCursor.Next();
//						using (DAE.Runtime.Data.Row LRow = LCursor.Select())
//							LScript = LRow[0].EditConveyor.GetAsString(LRow[0]);
//					}
//					finally
//					{
//						LPlan.Close(LCursor);
//					}
//				}
//				finally
//				{
//					LProcess.UnprepareExpression(LPlan);
//				}
//			}
//			finally
//			{
//				Server.DataSession.ServerSession.StopProcess(LProcess);
//			}
//			
//			SchemaDesigner.SchemaForm LForm = new SchemaDesigner.SchemaForm(LScript);
//			try
//			{
//				Dataphoria.AttachForm(LForm, LForm.Text);
//			}
//			catch
//			{
//				LForm.Dispose();
//				throw;
//			}
//		}
	}
}
