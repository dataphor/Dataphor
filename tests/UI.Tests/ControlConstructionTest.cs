/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System.Threading;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Client.Controls;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// Constructs every control the library ships and creates its window handle. On .NET 10 a control can compile and
	/// then fail at run time - the removed Windows Forms types throw from their constructors - so this is the pass that
	/// asks whether the library is usable at all, rather than only whether it builds. The mechanics are in
	/// <see cref="ControlConstruction"/>, shared with <see cref="WindowsFormConstructionTest"/>.
	/// </summary>
	/// <remarks>
	/// It also calls <see cref="ControlConstruction.AssertEveryChildFitsWhereItIsDrawn"/>, which records the library's
	/// geometry at 96 dots per inch so that the high-resolution work after it has something to be diffed against. What
	/// that pass sees in a library of composite controls is not what it sees in a set of forms. The library does hold
	/// dialogs laid out by absolute coordinates - the designers' own, which <c>ui-dataphoria-dpi-mode</c> is to give
	/// scaling baselines - but of the seventeen public forms here, fourteen take the object they edit and so are out of
	/// this pass's reach, leaving three it constructs: <c>NameValueEdit</c>, <c>AbstractCollectionBrowse</c> and
	/// <c>PasswordEdit</c>. Their captions fit in the font the library actually draws, which is why the captions list is
	/// empty - not for want of anything to measure, and those three are exactly what would move if a baseline here were
	/// wrong. The children it reports are the two composite controls that size themselves around an inner control at
	/// construction, before any parent has given them a size. Controls built by the designer of a hosting form - every
	/// data-aware box in the library - are laid out by that form rather than here, and the pass covers them only through
	/// what it constructs in isolation.
	/// </remarks>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	public class ControlConstructionTest
	{
		/// <summary>
		/// The public concrete controls with no public parameterless constructor, recorded with their signatures rather
		/// than silently skipped so that a control losing or changing its constructor is a diff here. All fourteen are
		/// forms that take the object they edit.
		/// </summary>
		private static readonly string[] _controlsWithoutAParameterlessConstructor =
		{
			"Alphora.Dataphor.DAE.Client.Controls.CalendarPopup(System.Windows.Forms.Control)",
			"Alphora.Dataphor.DAE.Client.Controls.DBFileForm(Alphora.Dataphor.DAE.Client.FieldDataLink, Alphora.Dataphor.DAE.Client.FieldDataLink, Alphora.Dataphor.DAE.Client.FieldDataLink)",
			"Alphora.Dataphor.DAE.Client.Controls.Design.AdornColumnExpressionBrowse(Alphora.Dataphor.DAE.Language.D4.AdornColumnExpressions)",
			"Alphora.Dataphor.DAE.Client.Controls.Design.ConstraintEdit(Alphora.Dataphor.DAE.Language.D4.ConstraintDefinition)",
			"Alphora.Dataphor.DAE.Client.Controls.Design.ConstraintsBrowse(Alphora.Dataphor.DAE.Language.D4.ConstraintDefinitions)",
			"Alphora.Dataphor.DAE.Client.Controls.Design.DefaultDefinitionEditForm(Alphora.Dataphor.DAE.Language.D4.DefaultDefinition)",
			"Alphora.Dataphor.DAE.Client.Controls.Design.KeyColumnDefinitionEdit(Alphora.Dataphor.DAE.Language.D4.KeyColumnDefinition)",
			"Alphora.Dataphor.DAE.Client.Controls.Design.KeyDefinitionEdit(Alphora.Dataphor.DAE.Language.D4.KeyDefinition)",
			"Alphora.Dataphor.DAE.Client.Controls.Design.KeyDefinitionsBrowse(Alphora.Dataphor.DAE.Language.D4.KeyDefinitions)",
			"Alphora.Dataphor.DAE.Client.Controls.Design.MetaDataEditForm(Alphora.Dataphor.DAE.Language.D4.MetaData)",
			"Alphora.Dataphor.DAE.Client.Controls.Design.MultiLineEditForm(System.String)",
			"Alphora.Dataphor.DAE.Client.Controls.Design.OrderColumnDefinitionEdit(Alphora.Dataphor.DAE.Language.D4.OrderColumnDefinition)",
			"Alphora.Dataphor.DAE.Client.Controls.Design.OrderDefinitionEdit(Alphora.Dataphor.DAE.Language.D4.OrderDefinition)",
			"Alphora.Dataphor.DAE.Client.Controls.Design.OrderDefinitionsBrowse(Alphora.Dataphor.DAE.Language.D4.OrderDefinitions)"
		};

		/// <summary>
		/// The children that fall outside the parent drawing them, recorded rather than tolerated. Measured 2026-11-30 at
		/// 96 dots per inch. All three belong to the two composite controls that size themselves around an inner control
		/// at construction, and each is an artefact of measuring one of those in isolation rather than an overhang a user
		/// would see; the comment beside each entry says which.
		/// </summary>
		private static readonly string[] _childrenOutsideTheirParent =
		{
			// An artefact of the control being measured before it is laid out. DateLookup's constructor sets Size to the
			// text box's size less the lookup button's width - the DisplayRectangle override subtracts that width - and
			// then calls ResumeLayout(false), so the control keeps that too-narrow size until a layout runs, and the text
			// box at the origin hangs over its right edge by the button's width. LookupBox.OnLayout, once it runs, widens
			// the client area to the text box plus the button, which is why no form shows this.
			"DateLookup.DBDateTextBox",
			// The same artefact at the same kind of site: NumericScrollBox's constructor sets Size to the text box's size
			// less the scroll box's width, and OnLayout widens the client area to the text box plus the scroll box once it
			// runs. Both the inner text box and the scroll box carrying the up and down buttons hang over the right edge
			// until then.
			"NumericScrollBox.DBNumericTextBox",
			"NumericScrollBox.Panel"
		};

		/// <summary>
		/// The fixed-size captions too narrow for their own text. Empty because the three dialogs this pass can construct
		/// (named in the remarks above) have captions that fit in the font the library draws, not because nothing here is
		/// measured: recorded rather than left off so that one appearing is a diff.
		/// </summary>
		private static readonly string[] _captionsNarrowerThanTheirText = new string[0];

		[Test]
		public void EveryControlConstructsAndCreatesItsHandle()
		{
			ControlConstruction.AssertEveryControlConstructsAndCreatesItsHandle(typeof(DBFile).Assembly, _controlsWithoutAParameterlessConstructor);
		}

		[Test]
		public void EveryChildFitsWhereItIsDrawn()
		{
			ControlConstruction.AssertEveryChildFitsWhereItIsDrawn(typeof(DBFile).Assembly, _childrenOutsideTheirParent, _captionsNarrowerThanTheirText);
		}
	}
}
