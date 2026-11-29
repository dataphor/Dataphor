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

		[Test]
		public void EveryControlConstructsAndCreatesItsHandle()
		{
			ControlConstruction.AssertEveryControlConstructsAndCreatesItsHandle(typeof(DBFile).Assembly, _controlsWithoutAParameterlessConstructor);
		}
	}
}
