/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Threading;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Client.Controls.Design;
using Alphora.Dataphor.DAE.Language.D4;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The metadata editor's tag list keeps the two columns it was built with when its metadata is cleared.
	/// </summary>
	/// <remarks>
	/// The reproduction of the second defect <c>bug-collection-browse-dialogs-show-no-columns</c> fixed: the branch of
	/// <c>MetaDataEditForm.Changed()</c> that runs when <c>MetaData</c> is set to null re-added the "Name" and "Value"
	/// columns the constructor had already built, so the list grew by two columns per clear. The path is dormant -
	/// nothing in the product sets that property, which is why no user has seen it - so this case is the only thing that
	/// would notice the two lines coming back.
	/// </remarks>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	public class MetaDataEditFormTest
	{
		[Test]
		public void ClearingTheMetaDataLeavesTheTagListTwoColumns()
		{
			using (MetaDataEditForm form = new MetaDataEditForm(new MetaData()))
			{
				Assert.That(form._listView.Columns.Count, Is.EqualTo(2), "the Name and Value columns the constructor builds");
				form.MetaData = null;
				Assert.That(form._listView.Columns.Count, Is.EqualTo(2), "still two columns after the list has been cleared");
			}
		}
	}
}
