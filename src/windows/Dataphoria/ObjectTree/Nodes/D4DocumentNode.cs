using System;
using System.Windows.Forms;

namespace Alphora.Dataphor.Dataphoria.ObjectTree.Nodes
{
    public class D4DocumentNode : DocumentNode
    {
        public D4DocumentNode(DocumentListNode parent, string documentName, string documentType) : base(parent, documentName, documentType) 
        {
            ImageIndex = 9;
            SelectedImageIndex = ImageIndex;
        }

        protected override ContextMenuStrip GetNodeMenu()
        {
            ContextMenuStrip menu = base.GetNodeMenu();

            menu.Items.Insert(2, new ToolStripMenuItem(Strings.ObjectTree_ExecuteMenuText, null, new EventHandler(ExecuteClicked), Keys.F9));

            return menu;
        }

        private void ExecuteClicked(object sender, EventArgs args)
        {
            using 
			(
				DAE.Runtime.Data.IScalar script = 
					Dataphoria.FrontendSession.Pipe.RequestDocument
					(
						String.Format
						(
							".Frontend.Load('{0}', '{1}')", 
							DAE.Schema.Object.EnsureRooted(LibraryName), 
							DAE.Schema.Object.EnsureRooted(DocumentName)
						)
					)
			)
            {
                Dataphoria.ExecuteScript(script.AsString);
            }
        }
    }
}