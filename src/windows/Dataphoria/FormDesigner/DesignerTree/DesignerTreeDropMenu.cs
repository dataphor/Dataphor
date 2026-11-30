using System;
using System.Windows.Forms;

namespace Alphora.Dataphor.Dataphoria.FormDesigner.DesignerTree
{
    public class DesignerTreeDropMenu : ContextMenuStrip
    {
        public DesignerTreeDropMenu(DesignerNode source, DesignerNode target, DropLinePosition position, DropOperation supportedOperations)
        {
            _source = source;
            _target = target;
            _position = position;

            if ((supportedOperations & DropOperation.Copy) != 0)
                Items.Add(new ToolStripMenuItem(Strings.DropMenu_Copy, null, new EventHandler(CopyClick)));
            if ((supportedOperations & DropOperation.Move) != 0)
                Items.Add(new ToolStripMenuItem(Strings.DropMenu_Move, null, new EventHandler(MoveClick)));
            Items.Add(new ToolStripSeparator());
            Items.Add(new ToolStripMenuItem(Strings.DropMenu_Cancel));
        }

        private DesignerNode _source;
        private DesignerNode _target;
        DropLinePosition _position;

        private void CopyClick(object sender, EventArgs args)
        {
            _target.CopyFromNode(_source, _position);
        }

        private void MoveClick(object sender, EventArgs args)
        {
            _target.MoveFromNode(_source, _position);
        }
    }
}