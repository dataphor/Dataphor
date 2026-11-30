using System;
using System.Collections;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Alphora.Dataphor.DAE.Runtime.Data;
using Alphora.Dataphor.Frontend.Client;
using Alphora.Dataphor.Frontend.Client.Windows;
using Image=System.Drawing.Image;
using Session=Alphora.Dataphor.Frontend.Client.Windows.Session;

namespace Alphora.Dataphor.Dataphoria.FormDesigner.ToolBox
{
    public partial class ToolBox : UserControl, IErrorSource
    {
        /// <summary> The palette: every category in one list, each category a <see cref="ListViewGroup"/>. </summary>
        private ListView _paletteList;
        /// <summary> The fixed "no element armed" row above the palette, on an image list of its own. </summary>
        private ListView _pointerList;
        /// <summary>
        /// Drawn on the armed item while multi-drop is on. A font and not a colour: the armed item is also the list's
        /// selected one, and the selection highlight paints over <see cref="ListViewItem.ForeColor"/> whether the list
        /// is focused or not - measured on screen, which is the only place it shows.
        /// </summary>
        /// <remarks>
        /// NOTE: derived once, from the ambient font the list is about to inherit - the same font today, nothing here
        /// or above it setting one of its own. If a bold palette entry is ever seen at the wrong size, this is why:
        /// moving the window to a display of a different resolution replaces the list's font and not this one. The fix
        /// then is to rebuild it from <c>OnFontChanged</c>, not to chase it at the call sites.
        /// </remarks>
        private Font _multiDropFont;



        public ToolBox()
        {
            InitializeComponent();
            // The palette's icons and the pointer row's one icon, stretched to the display's resolution.  An ImageList
            // does not scale itself - measured 2026-11-30, ImageSize stays 16 by 16 at 192 dots per inch - and assigning
            // ImageSize to a list whose native handle exists empties it, which the ImageStream assignment above is
            // enough to do, so the helper takes the icons out and puts them back stretched.  Before InitializeGroupView
            // rather than after, so that each list is its final size when the list view that draws it first sees it.
            // Exactly once per list: these two are this control's own, and the form designer's same-named list is a
            // different one that its own InitializeDocking scales.
            DAE.Client.Controls.DisplayScale.ScaleImageList(FNodesImageList);
            DAE.Client.Controls.DisplayScale.ScaleImageList(FPointerImageList);
            InitializeGroupView();
        }

        #region IErrorSource Members

        public void ErrorHighlighted(Exception exception)
        {
        }

        public void ErrorSelected(Exception exception)
        {
            throw new NotImplementedException();
        }

        #endregion

        private EventHandler<StatusEventArgs> _statusChanged;
        
        private void SetStatus(string description)
        {
            EventHandler<StatusEventArgs> changed = _statusChanged;
            if (changed != null) changed(this, new StatusEventArgs(description));
        }

        public event EventHandler<StatusEventArgs> StatusChanged
        {
            add { _statusChanged += value; }
            remove { _statusChanged -= value; }
        }        


        /// <remarks>
        /// Both lists are built after this control's own scale pass and so get none of it, which makes every fixed
        /// number here a site rather than a designer value.  Only one of them turns out to be read: the palette list is
        /// docked Fill and the layout assigns all four of its bounds - measured 2026-11-30, it came out 175 by 149
        /// against the 163 by 163 it used to be given, and 325 by 345 at 192 dots per inch - so its Location and Size
        /// are gone rather than converted, as is the pointer list's Location, which a top dock assigns as well.  The
        /// pointer list's height is the one the layout leaves alone; see the comment at it.
        /// </remarks>
        private void InitializeGroupView()
        {
            //
            // FPaletteList
            //
            _paletteList = new ListView
                               {
                                   BorderStyle = BorderStyle.None,
                                   BackColor = SystemColors.Window,
                                   Dock = DockStyle.Fill,
                                   // Details with one column and no header is the only view Windows draws groups in:
                                   // View.List, which this file used while it was half-migrated, ignores ShowGroups.
                                   View = View.Details,
                                   HeaderStyle = ColumnHeaderStyle.None,
                                   ShowGroups = true,
                                   FullRowSelect = true,
                                   MultiSelect = false,
                                   // SelectPaletteItem ends by focusing the designer tree, and the armed item's
                                   // highlight is the only sign that the next click in the tree will insert something -
                                   // the palette is not a drag source. FormDesigner sets this on the tree for the same
                                   // reason.
                                   HideSelection = false,
                                   SmallImageList = FNodesImageList,
                                   Name = "FPaletteList",
                                   TabIndex = 1
                               };
            // The one column the Details view needs; LoadPalette sizes it to the longest class name, which is wider
            // than the pane the palette docks into.
            _paletteList.Columns.Add(new ColumnHeader());
            _paletteList.ItemSelectionChanged += PaletteList_ItemSelectionChanged;
            _multiDropFont = new Font(_paletteList.Font, FontStyle.Bold);
            //
            // FPointerList
            //
            _pointerList = new ListView
                               {
                                   BorderStyle = BorderStyle.None,
                                   View = View.List,
                                   Dock = DockStyle.Top,
                                   MultiSelect = false,
                                   LargeImageList = null,
                                   SmallImageList = FPointerImageList,
                                   // Drawn as the armed row whenever no palette item is, and it never holds focus,
                                   // so its highlight has to survive losing it.
                                   HideSelection = false,
                                   Name = "FPointerList",
                                   // The one number in this method that is read: a list docked to the top keeps the
                                   // height it is given and takes its width from the pane.  24 design dots for one row,
                                   // and the only height here the layout does not assign - measured 2026-11-30, it
                                   // stayed 24 at 192 dots per inch while the row inside it grew from 17 to 33, so the
                                   // pointer row was cut off.  Taken from the design dot count rather than from the
                                   // row's own bounds, which are not available until the list has a native handle and
                                   // which at 96 would shrink the row from 24 to 17 - the seven dots of slack the 24
                                   // leaves over a row are part of what this pane looks like today.
                                   Height = DAE.Client.Controls.DisplayScale.Dots(24),
                                   TabIndex = 0
                               };
            _pointerList.Items.Add(new ListViewItem("Pointer", 0));
            _pointerList.Items[0].Selected = true;
            // Click rather than ItemSelectionChanged: this row stays selected the whole time nothing is armed, so a
            // selection change is exactly what clicking it does not raise - and SelectPaletteItem deselects it when an
            // element is armed, which through that event would re-enter here and disarm what was just picked.
            _pointerList.Click += PointerList_Click;

            Controls.Add(_paletteList);
            Controls.Add(_pointerList);
        }



        internal void ClearPalette()
        {
            // Disarm first: the armed item is about to leave the list and the designer tree holds a reference to it.
            // A no-op when nothing is armed, which is the case on the disposal path.
            SelectPaletteItem(null, false);
            // Both collections: clearing items alone leaves the old categories behind as empty headers, and clearing
            // groups alone leaves items in no group, which Windows shows under a synthesized default header.
            _paletteList.Items.Clear();
            _paletteList.Groups.Clear();
        }

        /// <summary>
        /// The group for a category, created on first use, so that a category no node type belongs to never appears -
        /// and so that a node type registered after the first load still gets one.
        /// </summary>
        private ListViewGroup EnsureCategory(string categoryName)
        {
            foreach (ListViewGroup existing in _paletteList.Groups)
            {
                if (String.Compare(existing.Header, categoryName, true) == 0)
                    return existing;
            }

            // Expanded rather than the default: CollapsedState.Default means a header the user cannot collapse.
            var group = new ListViewGroup(categoryName) { CollapsedState = ListViewGroupCollapsedState.Expanded };
            _paletteList.Groups.Add(group);
            return group;
        }



        internal void LoadPalette()
        {
            PaletteItem item;
            Type type;

            foreach (String name in FrontendSession.NodeTypeTable.Keys)
            {
                type = FrontendSession.NodeTypeTable.GetClassType(name);

                if (IsTypeListed(type))
                {
                    item = new PaletteItem
                                {
                                    ClassName = type.Name,
                                    Text = type.Name,
                                    Description = GetDescription(type),
                                    ImageIndex = GetDesignerImage(type)
                                };
                    item.Group = EnsureCategory(GetDesignerCategory(type));
                    _paletteList.Items.Add(item);
                }
            }

            // To the content rather than to the pane: the longest shipped class name is half as wide again as the
            // palette's docked width, so a column sized to the pane would clip it with nowhere to scroll, and one
            // sized to a guess would clip it or scroll past the end of every other row.
            // NOTE: this measures every row, once per palette load - 67 rows for the shipped node types, which is
            // nothing. If an application assembly ever registers node types by the hundred and opening a designer
            // starts to feel slow, this line is where to look first.
            if (_paletteList.Items.Count > 0)
                _paletteList.AutoResizeColumn(0, ColumnHeaderAutoResizeStyle.ColumnContent);
        }

        public void SelectPaletteItem(PaletteItem item, bool isMultiDrop)
        {
            if (item != _selectedPaletteItem)
            {
                _isMultiDrop = isMultiDrop && (item != null);

                if (_selectedPaletteItem != null)
                {
                    _selectedPaletteItem.Font = _paletteList.Font;
                    // Clear the list's own selection when disarming, or the item stays selected and clicking it again
                    // raises no selection change - so the same element could not be picked twice in a row after a drop.
                    if (item == null)
                        _selectedPaletteItem.Selected = false;
                }

                _selectedPaletteItem = item;

                if (_selectedPaletteItem != null)
                {
                    _selectedPaletteItem.Selected = true;

                    // Multi-drop keeps the element armed across drops, so it has to look different from a plain pick.
                    // The control suite this replaced drew that with the whole view's selected-text colour.
                    if (_isMultiDrop)
                        _selectedPaletteItem.Font = _multiDropFont;

                    NodesTree.PaletteItem = _selectedPaletteItem;
                    SetStatus(_selectedPaletteItem.Description);
                    SetPointerArmed(false);
                }
                else
                {
                    NodesTree.PaletteItem = null;
                    SetStatus(String.Empty);
                    SetPointerArmed(true);
                }

                NodesTree.Select();
            }
        }

        /// <summary> Keeps the Pointer row drawn as armed exactly when no palette item is. </summary>
        private void SetPointerArmed(bool armed)
        {
            _pointerList.Items[0].Selected = armed;
        }


        public void PaletteItemDropped()
        {
            if (!IsMultiDrop)
                SelectPaletteItem(null, false);
        }

        /// <summary>
        /// Escape disarms the palette while the focus is inside the tool box, which is the case only before the first
        /// pick (picking moves focus to the designer tree) and while the palette is floated out of the designer
        /// window. <c>FormDesigner.ProcessDialogKey</c> is the one that catches it the rest of the time.
        /// </summary>
        protected override bool ProcessDialogKey(Keys key)
        {
            if
                (
                ((key & Keys.Modifiers) == Keys.None) &&
                ((key & Keys.KeyCode) == Keys.Escape) &&
                (_selectedPaletteItem != null)
                )
            {
                SelectPaletteItem(null, false);
                return true;
            }
            return base.ProcessDialogKey(key);
        }

        private void PointerList_Click(object sender, EventArgs args)
        {
            SelectPaletteItem(null, false);
        }

        private void PaletteList_ItemSelectionChanged(object sender, ListViewItemSelectionChangedEventArgs args)
        {
            // Only the arriving selection: a single-select list reports the outgoing item first, and arming that one
            // again would undo the pick.
            if (args.IsSelected)
                SelectPaletteItem((PaletteItem)args.Item, ModifierKeys == Keys.Shift);
        }

        #region Palette

        private readonly Hashtable FImageIndex = new Hashtable();
        private bool _isMultiDrop;
        private PaletteItem _selectedPaletteItem;

        [Browsable(false)]
        public PaletteItem SelectedPaletteItem
        {
            get { return _selectedPaletteItem; }
        }

        [Browsable(false)]
        public bool IsMultiDrop
        {
            get { return _isMultiDrop; }
        }
        


        private bool IsTypeListed(Type type)
        {
            var listIn =
                (ListInDesignerAttribute) ReflectionUtility.GetAttribute(type, typeof (ListInDesignerAttribute));
            if (listIn != null)
                return listIn.IsListed;
            return true;
        }

        private string GetDescription(Type type)
        {
            var description =
                (DescriptionAttribute) ReflectionUtility.GetAttribute(type, typeof (DescriptionAttribute));
            if (description != null)
                return description.Description;
            return String.Empty;
        }

        private string GetDesignerCategory(Type type)
        {
            var category =
                (DesignerCategoryAttribute) ReflectionUtility.GetAttribute(type, typeof (DesignerCategoryAttribute));
            if (category != null)
                return category.Category;
            return Strings.UnspecifiedCategory;
        }

        private Image LoadImage(string imageExpression)
        {
            try
            {
                using (IDataValue imageData = FrontendSession.Pipe.RequestDocument(imageExpression))
                {
                    var streamCopy = new MemoryStream();
                    Stream stream = imageData.OpenStream();
                    try
                    {
                        StreamUtility.CopyStream(stream, streamCopy);
                    }
                    finally
                    {
                        stream.Close();
                    }
                    return Image.FromStream(streamCopy);
                }
            }
            catch (Exception exception)
            {
                Program.DataphoriaInstance.Warnings.AppendError(this, exception, true);
                // Don't rethrow
            }
            return null;
        }

        public int GetDesignerImage(Type type)
        {
            var imageAttribute =
                (DesignerImageAttribute) ReflectionUtility.GetAttribute(type, typeof (DesignerImageAttribute));
            if (imageAttribute != null)
            {
                object indexResult = FImageIndex[imageAttribute.ImageExpression];
                if (indexResult == null)
                {
                    Image image = LoadImage(imageAttribute.ImageExpression);
                    if (image != null)
                    {
                        if (image is Bitmap)
                            ((Bitmap) image).MakeTransparent();
                        FNodesImageList.Images.Add(image);
                        int index = FNodesImageList.Images.Count - 1;
                        FImageIndex.Add(imageAttribute.ImageExpression, index);
                        return index;                        
                    }
                    FImageIndex.Add(imageAttribute.ImageExpression, 0);
                }
                else
                    return (int) indexResult;
            }
            return 0; // Zero is the reserved index for the default image
        }

        #endregion

        #region FrontendSession

        [Browsable(false)]
        public Session FrontendSession { get; set; }

        public DesignerTree.DesignerTree NodesTree { get; set; }

        #endregion
    }
}
