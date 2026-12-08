/*
	Alphora Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections;
using System.Drawing;
using System.ComponentModel;
using WinForms = System.Windows.Forms;

using Alphora.Dataphor.BOP;
using Alphora.Dataphor.Frontend.Client;

namespace Alphora.Dataphor.Frontend.Client.Windows
{

	/// <remarks> 
	///		The Notebook class depends on a BaseNotebookPage descendant 
	///		class as a child.  This class does not only depend on the interfaces of the children.
	///	</remarks>
	[DesignerImage("Image('Frontend', 'Nodes.Notebook')")]
	[DesignerCategory("Static Controls")]
	public class Notebook : ControlContainer, INotebook
	{
		protected override void Dispose(bool disposing)
		{
			try
			{
				OnActivePageChange = null;
			}
			finally
			{
				base.Dispose(disposing);
			}
		}

		[Browsable(false)]
		[Publish(PublishMethod.None)]
		public EnhancedTabControl TabControl
		{
			get { return (EnhancedTabControl)Control; }
		}

		private void SelectionChanged(object sender, EventArgs args)
		{
			if (Active)
			{
				if (TabControl.Selected != null)
					SetActive((IBaseNotebookPage)TabControl.Selected.Tag);
				else
					SetActive(null);
				if (OnActivePageChange != null)
					OnActivePageChange.Execute(this, new EventParams());
			}
		}

		/// <summary> Records which page the tab control is showing, and tells the two pages so. </summary>
		/// <remarks>
		/// Writes <see cref="SelectedPage"/> rather than <see cref="ActivePage"/>: a user clicking a tab is not the
		/// author choosing the page the form opens on, and the form designer shows a live form whose tree it saves.
		/// </remarks>
		private void SetActive(IBaseNotebookPage page)
		{
			if (page != _selectedPage)
			{
				IBaseNotebookPage oldPage = _selectedPage;
				_selectedPage = page;

				BeginUpdate();
				try
				{
					if (oldPage != null)
						((BaseNotebookPage)oldPage).Unselected();
					if (_selectedPage != null)
						((BaseNotebookPage)_selectedPage).Selected();
				}
				finally
				{
					if (Active)
						UpdateLayout();
					EndUpdate(true);
				}
			}
		}

		// ActivePage

		private IBaseNotebookPage _activePage;
		/// <summary> The page the form opens on: the author's setting, and the only one a document holds. </summary>
		/// <remarks>
		/// <para>
		/// The getter answers what the author chose, not which page is on top - <see cref="SelectedPage"/> answers
		/// that.  Assigning this member is a choice about the document, so it is recorded whether the form is running
		/// or not: the form designer's property grid edits a tree that is already active, and recording only while
		/// inactive would leave an author unable to set the opening page at all.  What must not be recorded is the
		/// user clicking a tab, and that reaches <see cref="SetActive"/> through the tab control, never this setter.
		/// </para>
		/// <para>
		/// The getter answers only a page that is still one of this notebook's children, so that a save can never write
		/// a name the document cannot resolve - a page may have been deleted or dragged into another notebook since.
		/// The field is kept rather than cleared, because the form designer moves a node by disowning it and
		/// re-inserting it: clearing on the removal would lose the author's opening page every time that page was
		/// dragged into a new position, and the gap between the two is a gap nothing reads.
		/// </para>
		/// </remarks>
		[TypeConverter(typeof(NodeReferenceConverter))]
		[Description("The notebook page the form opens on.  Defaults to the first page.")]
		public IBaseNotebookPage ActivePage
		{
			get { return ((_activePage == null) || IsChildNode(_activePage)) ? _activePage : null; }
			set
			{
				if ((value != null) && (!IsChildNode(value)))
					throw new ClientException(ClientException.Codes.InvalidActivePage);
				_activePage = value;
				// Driven through the control rather than assigned to SelectedPage, so that the pages are told and the
				// layout runs; the control answers with the selection-changed event SetActive listens to.
				if (Active && (value != _selectedPage))
				{
					if (value == null)
						TabControl.Selected = null;
					else
						TabControl.Selected = ((BaseNotebookPage)value).TabPageControl;
				}
			}
		}

		// SelectedPage

		private IBaseNotebookPage _selectedPage;
		/// <summary> The page that is showing: run-time state, kept out of the document. </summary>
		/// <remarks>
		/// On this class rather than on <c>INotebook</c>: adding a member to a published interface breaks every
		/// extension that implements it, a script action's field for a node is declared with the node's own class, and
		/// Dataphoria holds this class too.  Not cleared on deactivation, so that a caller can read which page the user
		/// ended on after a modal form has closed.
		/// </remarks>
		[Browsable(false)]
		[Publish(PublishMethod.None)]
		public IBaseNotebookPage SelectedPage
		{
			get { return _selectedPage; }
		}

		private bool IsChildNode(INode node)
		{
			foreach (INode localNode in Children)
				if (localNode == node)
					return true;
			return false;
		}

		// OnActivePageChange

		private IAction _onActivePageChange;
		[TypeConverter(typeof(NodeReferenceConverter))]
		[Description("Action triggered when the page showing changes.")]
		public IAction OnActivePageChange
		{
			get { return _onActivePageChange; }
			set
			{
				if (_onActivePageChange != null)
					_onActivePageChange.Disposed -= new EventHandler(OnActivePageChangeDisposed);
				_onActivePageChange = value;
				if (_onActivePageChange != null)
					_onActivePageChange.Disposed += new EventHandler(OnActivePageChangeDisposed);
			}
		}

		private void OnActivePageChangeDisposed(object sender, EventArgs args)
		{
			OnActivePageChange = null;
		}

		// Node

		protected override void Activate()
		{
			// The page to show is the one the author named, or the first child.  Computed into SelectedPage rather than
			// recorded in ActivePage, so that a notebook the author gave no activepage does not gain one in the document
			// the form designer saves.  Done before calling base so the child will know that it will be active.
			_selectedPage = ActivePage;
			if ((_selectedPage == null) && (Children.Count > 0))
				_selectedPage = (IBaseNotebookPage)Children[0];

			base.Activate();

			if (_selectedPage != null)
			{
				((BaseNotebookPage)_selectedPage).Selected();
				TabControl.Selected = ((BaseNotebookPage)_selectedPage).TabPageControl;
			}
		}

		public override bool IsValidChild(Type childType)
		{
			if (typeof(BaseNotebookPage).IsAssignableFrom(childType))
				return true;
			return base.IsValidChild(childType);
		}

		protected override void ChildrenChanged()
		{
			base.ChildrenChanged();
			// A page that has left the tree is not one to show or lay out.  Only the showing page is dropped here: a
			// removal is as often a move as a deletion, and the author's page is filtered by its own getter instead.
			if ((_selectedPage != null) && !IsChildNode(_selectedPage))
				_selectedPage = null;
			if ((_selectedPage == null) && (Children.Count > 0))
				_selectedPage = (IBaseNotebookPage)Children[0];
		}


		// Element

		public override bool GetDefaultTabStop()
		{
			return true;
		}

		internal protected void LayoutPage(BaseNotebookPage page)
		{
			LayoutChild(page, Rectangle.Empty);
		}

		protected override void InternalLayout(Rectangle bounds)
		{
			LayoutControl(bounds);

			foreach (BaseNotebookPage page in Children)
			{
				if (page == _selectedPage)
					LayoutPage(page);
				else
					((BaseNotebookPage)page).InvalidateLaidOut();
			}
		}

		/// <remarks> The maximum of all minimum child sizes. </remarks>
		protected override Size InternalMinSize
		{
			get
			{
				Size minSize = Size.Empty;
				foreach (BaseNotebookPage page in Children)
					ConstrainMin(ref minSize, page.MinSize);
				return minSize;
			}
		}

		/// <remarks> The maximum of all maximum child sizes. </remarks>
		protected override Size InternalMaxSize
		{
			get
			{
				Size maxSize = Size.Empty;
				foreach (BaseNotebookPage page in Children)
					ConstrainMin(ref maxSize, page.MaxSize);
				return maxSize;
			}
		}

		/// <remarks> The maximum of all natural child sizes. </remarks>
		protected override Size InternalNaturalSize
		{
			get
			{
				Size naturalSize = Size.Empty;
				foreach (BaseNotebookPage page in Children)
					ConstrainMin(ref naturalSize, page.NaturalSize);
				return naturalSize;
			}
		}

		// ContainerElement

		protected override void UpdateColor()
		{
			// TODO: support for transparent colors
		}

		// ControlContainer

		protected override System.Windows.Forms.Control CreateControl()
		{
			return new EnhancedTabControl();
		}

		protected override void InitializeControl()
		{
			Theme theme = ((Session)HostNode.Session).Theme;
			TabControl.TabColor = theme.TabColor;
			TabControl.TabOriginColor = theme.TabOriginColor;
			TabControl.LineColor = theme.TabLineColor;
			TabControl.BodyColor = theme.ContainerColor;
			TabControl.OnSelectionChanged += new EventHandler(SelectionChanged);
		}
	}

	public abstract class BaseNotebookPage : ControlContainer
	{
		protected bool _laidOut;

		internal protected virtual void InvalidateLaidOut() 
		{
			_laidOut = false;
		}

		public virtual void Selected() 
		{
			if (!_laidOut)
				((Notebook)Parent).LayoutPage(this);
		}

		public virtual void Unselected() {}

		// ControlContainer

		protected override void LayoutControl(Rectangle bounds)
		{
			// Do nothing... tab pages auto-size themselves within the tab notebook
		}

		/// <remarks> Ensure that the pages are in the same order as the nodes. </remarks>
		protected override void SetParent()
		{
			EnhancedTabControl parent = ((Notebook)Parent).TabControl;
			
			int thisIndex = 0;
			for (int i = 0; i < Parent.Children.Count; i++)
				if (Parent.Children[i] == this)
					break;
				else
					if (((IElement)Parent.Children[i]).Visible)	// Don't use GetVisible() - we don't care if the page's parent is visible for inclusion purposes
						thisIndex++;

			if (!parent.Pages.Contains(TabPageControl))
				parent.Pages.Insert(thisIndex, TabPageControl);
		}

		protected override System.Windows.Forms.Control CreateControl()
		{
			return new EnhancedTabPage();
		}

		protected override void InitializeControl()
		{
			TabPageControl.Tag = this;
		}

		protected override void SetControlText(string title)
		{
			TabPageControl.Text = title;
		}

		protected override void InternalUpdateTitle()
		{
			base.InternalUpdateTitle();
			if (_title == String.Empty)
				TabPageControl.Text = Strings.CDefaultNotebookPageTitle;
		}

		protected override void InternalUpdateVisible()
		{
			if (Visible)		// Don't use GetVisible() - we don't care if the page's parent is visible for inclusion purposes
				SetParent();
			else
				Control.Parent = null;
		}

		[Browsable(false)]
		[Publish(PublishMethod.None)]
		public EnhancedTabPage TabPageControl
		{
			get { return (EnhancedTabPage)Control; }
		}

		// Element

		protected override void InternalLayout(Rectangle bounds)
		{
			base.InternalLayout(bounds);
			_laidOut = true;
		}

		// Node

		protected override void Activate()
		{
			base.Activate();
			InvalidateLaidOut();
		}

		protected override void Deactivate()
		{
			base.Deactivate();
		}

		public override bool IsValidOwner(Type ownerType)
		{
			return typeof(INotebook).IsAssignableFrom(ownerType);
		}
	}

	[DesignerImage("Image('Frontend', 'Nodes.NotebookPage')")]
	[DesignerCategory("Static Controls")]
	public class NotebookPage : BaseNotebookPage, INotebookPage
	{
	}

	[DesignerImage("Image('Frontend', 'Nodes.NotebookFramePage')")]
	[DesignerCategory("Static Controls")]
	[PublishDefaultConstructor("Alphora.Dataphor.Frontend.Client.SourceLinkType")]
	public class NotebookFramePage : BaseNotebookPage, IFrame, IWindowsMenuHost, INotebookFramePage
	{
		public NotebookFramePage() {}

		public NotebookFramePage([PublishSource("SourceLinkType")] SourceLinkType sourceLinkType): base()
		{
			SourceLinkType = sourceLinkType;
		}

		protected override void Dispose(bool disposing)
		{
			BeforeCloseEmbedded = null;
			base.Dispose(disposing);
		}

		// this link must be set first when deserializing.
		// which is why it is set in the constructor
		private SourceLinkType _sourceLinkType;
		[DefaultValue(SourceLinkType.None)]
		[RefreshProperties(RefreshProperties.All)]
		[Description("Determines the data relationship between this document one that will be shown.")]
		public SourceLinkType SourceLinkType
		{
			get { return _sourceLinkType; }
			set
			{
				if (_sourceLinkType != value)
				{
					if (_sourceLink != null)
						_sourceLink.Dispose();
					_sourceLinkType = value;
					if (_sourceLinkType == SourceLinkType.None)
						_sourceLink = null;
					else 
					{
						if (_sourceLinkType == SourceLinkType.Surrogate)
							_sourceLink = new SurrogateSourceLink(this);
						else if (_sourceLinkType == SourceLinkType.Detail)
							_sourceLink = new DetailSourceLink(this);
						if (_frameInterfaceNode != null)
							_sourceLink.TargetSource = _frameInterfaceNode.MainSource;
					}
				}
			}
		}

		private SourceLink _sourceLink;
		[BOP.Publish(BOP.PublishMethod.Inline)]
		[Description("Contains the specific settings based on the SourceLinkType.")]
		public SourceLink SourceLink
		{
			get { return _sourceLink; }
		}

		// PostBeforeClosingEmbedded

		private bool _postBeforeClosingEmbedded = true;
		[DefaultValue(true)]
		[Description("Determines whether the frame will automatically request a post of an embedded interface before closing it.")]
		public bool PostBeforeClosingEmbedded
		{
			get { return _postBeforeClosingEmbedded; }
			set { _postBeforeClosingEmbedded = value; }
		}

		// BeforeCloseEmbedded

		private IAction _beforeCloseEmbedded;
		[TypeConverter(typeof(NodeReferenceConverter))]
		[Description("An action that will be executed before closing an embedded interface (AInterface).")]
		public IAction BeforeCloseEmbedded
		{
			get { return _beforeCloseEmbedded; }
			set
			{
				if (_beforeCloseEmbedded != value)
				{
					if (_beforeCloseEmbedded != null)
						_beforeCloseEmbedded.Disposed -= new EventHandler(BeforeCloseEmbeddedActionDisposed);
					_beforeCloseEmbedded = value;
					if (_beforeCloseEmbedded != null)
						_beforeCloseEmbedded.Disposed += new EventHandler(BeforeCloseEmbeddedActionDisposed);
				}
			}
		}

		private void BeforeCloseEmbeddedActionDisposed(object sender, EventArgs args)
		{
			BeforeCloseEmbedded = null;
		}

		// Document

		private string _document = String.Empty;
		[DefaultValue("")]
		[Description("Specifies the Document of the form interface to embed.")]
		[Editor("Alphora.Dataphor.Dataphoria.DocumentExpressionUIEditor,Dataphoria", typeof(System.Drawing.Design.UITypeEditor))]
		[DocumentExpressionOperator("Form")]
		public string Document
		{
			get { return _document; }
			set
			{
				if (_document != value)
				{
					_document = value;
					UpdateFrameInterface(true);
				}
			}
		}

        // Filter

        private string _filter = String.Empty;
        [DefaultValue("")]
        [Description("Filter to apply to the main source of the target frame.")]
        [Editor(typeof(Alphora.Dataphor.DAE.Client.Controls.Design.MultiLineEditor), typeof(System.Drawing.Design.UITypeEditor))]
        [DAE.Client.Design.EditorDocumentType("d4")]
        public string Filter
        {
            get { return _filter; }
			set
			{
				if (_filter != value)
				{
					_filter = value;
					UpdateFrameInterface(true);
				}
			}
		}

		// FrameInterface

		private FrameInterface _frameInterfaceNode;
		[Publish(PublishMethod.None)]
		[Browsable(false)]
		public IFrameInterface FrameInterfaceNode
		{
			get { return _frameInterfaceNode; }
		}

		private void UpdateFrameInterface(bool force)
		{
			// If the frame should be loaded and it is not, or vise versa... then fix it
			if 
			(
				Active && 
				(
					(ShouldLoad() == (_frameInterfaceNode == null)) || 
					force
				)
			)
				ResetFrameInterfaceNode(Active);
		}

		private bool IsSelected()
		{
			return ((Notebook)Parent).SelectedPage == this;
		}

		private bool ShouldLoad()
		{
			return (_document != String.Empty) && (IsSelected() || !_loadAsSelected);
		}

		// This is based the Frame code
		private void ResetFrameInterfaceNode(bool build)
		{
			BeginUpdate();
			try
			{
				// Clean up the old frame if there is one
				if (_frameInterfaceNode != null)
				{
					// Optionally post the data changes
					if (_postBeforeClosingEmbedded)
						_frameInterfaceNode.PostChanges();

					// Invoke the before close embedded handler
					if (_beforeCloseEmbedded != null)
						_beforeCloseEmbedded.Execute(this, new EventParams("AInterface", _frameInterfaceNode));

					try
					{
						_frameInterfaceNode.HostNode.BroadcastEvent(new DisableSourceEvent());
						if (_sourceLink != null)
							_sourceLink.TargetSource = null;
					}
					finally
					{
						try
						{
							_frameInterfaceNode.HostNode.Dispose();
						}
						finally
						{
							_frameInterfaceNode = null;
							RemoveMenu();
						}
						InvalidateLaidOut();
					}
				}
				// Create the new frame
				if 
				(
					build && 
					ShouldLoad()
				)
				{
					IHost host = HostNode.Session.CreateHost();
					try
					{
						_frameInterfaceNode = new FrameInterface(this);
						try
						{
							host.Load(_document, _frameInterfaceNode);
							if (_sourceLink != null)
								_sourceLink.TargetSource = _frameInterfaceNode.MainSource;
							if (_frameInterfaceNode.MainSource != null && !String.IsNullOrEmpty(_filter))
								_frameInterfaceNode.MainSource.Filter = _filter;
							host.Open(!Active);
							if (Active)
								BroadcastEvent(new FormShownEvent());
						}
						catch
						{
							_frameInterfaceNode.Dispose();
							_frameInterfaceNode = null;
							throw;
						}
					}
					catch
					{
						host.Dispose();
						throw;
					}
				}
			}
			finally
			{
				if (Active)
					UpdateLayout();
				EndUpdate(Active);
			}
		}

		// IWindowsMenuHost

		private IWindowsBarContainer _menuContainer;
		[Browsable(false)]
		public IWindowsBarContainer MenuContainer
		{
			get 
			{ 
				EnsureMenu();
				return _menuContainer; 
			}
		}

		private void EnsureMenu()
		{
			if (_menuContainer == null)
			{
				IWindowsMenuHost windowsMenuHost = (IWindowsMenuHost)FindParent(typeof(IWindowsMenuHost));
				if (windowsMenuHost != null)
				{
					_menuContainer = windowsMenuHost.MenuContainer.CreateContainer();
					((IWindowsBarButton)_menuContainer).Text = GetMenuText();
					_menuContainer.Visible = IsSelected();
					windowsMenuHost.MenuContainer.AddBarItem(_menuContainer, null);
				}
			}
		}

		private void RemoveMenu()
		{
			if (_menuContainer != null)
			{
				IWindowsMenuHost windowsMenuHost = (IWindowsMenuHost)FindParent(typeof(IWindowsMenuHost));
				if (windowsMenuHost != null)
					windowsMenuHost.MenuContainer.RemoveBarItem(_menuContainer);
				_menuContainer.Dispose();
				_menuContainer = null;
			}
		}

		// MenuText

		private string _menuText = String.Empty;
		[DefaultValue("")]
		[Description("The menu name under which the frames' menus will be available.")]
		public string MenuText
		{
			get { return _menuText; }
			set
			{
				_menuText = value;
				UpdateMenuText();
			}
		}

		public string GetMenuText()
		{
			if (_menuText == String.Empty)
				if (Title != String.Empty)
					return Title;
				else
					return (new System.Resources.ResourceManager("Alphora.Dataphor.Frontend.Client.Windows.Strings", typeof(Frame).Assembly).GetString("CFrameDefaultMenuText"));
			else
				return _menuText;
		}

		public void UpdateMenuText()
		{
			if (Active && (_menuContainer != null))
				((IWindowsBarButton)_menuContainer).Text = GetMenuText();
		}

		protected override void InternalUpdateTitle()
		{
			base.InternalUpdateTitle();
			UpdateMenuText();
		}

		// LoadAsSelected

		private bool _loadAsSelected = true;
		[DefaultValue(true)]
		[Description("When true, the frame will only be loaded when the tab is selected; otherwise the frame is loaded when activated.")]
		public bool LoadAsSelected
		{
			get { return _loadAsSelected; }
			set
			{
				if (_loadAsSelected != value)
				{
					try
					{
						// Set the property before updating so the update function appropriately
						_loadAsSelected = value;
						UpdateFrameInterface(false);
					}
					catch
					{
						_loadAsSelected = !value;
						throw;
					}
				}
			}
		}

		// BaseNotebookPage

		public override void Selected()
		{
			UpdateFrameInterface(false);
			if (_menuContainer != null)
				_menuContainer.Visible = GetVisible();
			base.Selected();
		}

		public override void Unselected()
		{
			// no need to call base
			try
			{
				UpdateFrameInterface(false);
			}
			finally
			{
				if (_menuContainer != null)
					_menuContainer.Visible = false;
			}
		}

		// Node

		protected override void Activate()
		{
			base.Activate();
			ResetFrameInterfaceNode(true);
		}

		protected override void AfterActivate()
		{
			if (_frameInterfaceNode != null)
				_frameInterfaceNode.HostNode.AfterOpen();
			base.AfterActivate();
		}

		protected override void Deactivate()
		{
			try
			{
				ResetFrameInterfaceNode(false);
			}
			finally
			{
				base.Deactivate();
			}
		}

		public override void BroadcastEvent(NodeEvent eventValue)
		{
			if (FrameInterfaceNode != null)
				FrameInterfaceNode.BroadcastEvent(eventValue);
		}

		// Element

		protected override void InternalUpdateVisible() 
		{
			base.InternalUpdateVisible();
			if (_menuContainer != null)
				_menuContainer.Visible = (GetVisible() && IsSelected());
		}

		public override void VisibleChanged()
		{
			base.VisibleChanged();
			if (_frameInterfaceNode != null)
				_frameInterfaceNode.VisibleChanged();
		}

		protected override void InternalLayout(Rectangle bounds)
		{
			LayoutChild(_frameInterfaceNode, Rectangle.Empty);
		}

		private Size _priorMinSize = Size.Empty;
		
		protected override Size InternalMinSize
		{
			get
			{
				if (_frameInterfaceNode != null)
					_priorMinSize = _frameInterfaceNode.MinSize;
				
				return _priorMinSize;
			}
		}
		
		private Size _priorMaxSize = Size.Empty;
		
		protected override Size InternalMaxSize
		{
			get
			{
				if (_frameInterfaceNode != null)
					_priorMaxSize = _frameInterfaceNode.MaxSize;

				return _priorMaxSize;
			}
		}

		// Remember the natural size so that if we are not loaded we can use what the size was when we were loaded
		private Size _priorNaturalSize = Size.Empty;

		protected override Size InternalNaturalSize
		{
			get
			{
				if (_frameInterfaceNode != null)
					_priorNaturalSize = _frameInterfaceNode.NaturalSize;

				return _priorNaturalSize;
			}
		}
	}

	public class EnhancedTabControl : Alphora.Dataphor.DAE.Client.Controls.Notebook
	{
		public EnhancedTabControl()
		{
		}
	}

	public class EnhancedTabPage : Alphora.Dataphor.DAE.Client.Controls.NotebookPage
	{
		public EnhancedTabPage()
		{
		}
	}
}