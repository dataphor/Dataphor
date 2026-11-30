using System;
using System.Windows.Forms;
using Alphora.Dataphor.Dataphoria.Designers;

namespace Alphora.Dataphor.Dataphoria.ObjectTree.Nodes
{
    public class FormDocumentNode : DocumentNode
    {
        public FormDocumentNode(DocumentListNode parent, string documentName, string documentType) : base(parent, documentName, documentType) 
        {
            ImageIndex = 10;
            SelectedImageIndex = ImageIndex;
        }

        protected override ContextMenuStrip GetNodeMenu()
        {
            ContextMenuStrip menu = base.GetNodeMenu();

            menu.Items.Insert(2, new ToolStripMenuItem(Strings.ObjectTree_CustomizeMenuText, null, new EventHandler(CustomizeClicked)));
            menu.Items.Insert(3, new ToolStripMenuItem(Strings.ObjectTree_ShowMenuText, null, new EventHandler(StartClicked), Keys.F9));

            return menu;
        }

        private string GetDocumentExpression()
        {
            return 
                String.Format
                    (
                    ".Frontend.Form('{0}', '{1}')",
                    DAE.Schema.Object.EnsureRooted(LibraryName),
                    DAE.Schema.Object.EnsureRooted(DocumentName)
                    );
        }

        private void CustomizeClicked(object sender, EventArgs args)
        {
            Dataphor.Dataphoria.FormDesigner.CustomFormDesigner designer = new Dataphor.Dataphoria.FormDesigner.CustomFormDesigner(Dataphoria, "DFDX");
            try
            {
                BOP.Ancestors ancestors = new BOP.Ancestors();
                ancestors.Add(GetDocumentExpression());
                designer.New(ancestors);
                ((IDesigner)designer).Show();
            }
            catch
            {
                designer.Dispose();
                throw;
            }
			
        }

        private void StartClicked(object sender, EventArgs args)
        {
            Frontend.Client.Windows.Session session = Dataphoria.GetLiveDesignableFrontendSession();
            try
            {
                session.SetLibrary(LibraryName);
                session.StartCallback(GetDocumentExpression(), null);
            }
            catch
            {
                session.Dispose();
                throw;
            }
        }
    }
}