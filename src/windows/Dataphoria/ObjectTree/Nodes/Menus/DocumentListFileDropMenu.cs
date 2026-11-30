using System;
using System.Windows.Forms;

namespace Alphora.Dataphor.Dataphoria.ObjectTree.Nodes.Menus
{
    public class DocumentListFileDropMenu : ContextMenuStrip
    {
        public DocumentListFileDropMenu(Array source, DocumentListNode target)
        {
            _source = source;
            _target = target;

            Items.Add(new ToolStripMenuItem(Strings.DropMenu_Copy, null, new EventHandler(CopyClick)));
            Items.Add(new ToolStripMenuItem(Strings.DropMenu_Move, null, new EventHandler(MoveClick)));
            Items.Add(new ToolStripSeparator());
            Items.Add(new ToolStripMenuItem(Strings.DropMenu_Cancel));
        }

        private Array _source;
        private DocumentListNode _target;

        private void CopyClick(object sender, EventArgs args)
        {
            _target.CopyFromFiles(_source);
        }

        private void MoveClick(object sender, EventArgs args)
        {
            _target.MoveFromFiles(_source);
        }
    }
}