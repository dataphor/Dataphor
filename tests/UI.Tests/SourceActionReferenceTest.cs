/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System.Collections.Generic;
using System.Linq;
using System.Reflection;

using NUnit.Framework;

using Alphora.Dataphor.Frontend.Client;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The action properties of a <c>Source</c> (<c>OnChange</c>, <c>BeforeOpen</c>, ...) let go of an action when it is
	/// disposed, and take no notice of an action they no longer refer to.
	/// </summary>
	[TestFixture]
	public class SourceActionReferenceTest
	{
		private static IEnumerable<string> ActionProperties()
		{
			return typeof(Source).GetProperties().Where(property => property.PropertyType == typeof(IAction)).Select(property => property.Name);
		}

		[TestCaseSource(nameof(ActionProperties))]
		public void AnActionPropertyFollowsOnlyTheActionItRefersTo(string propertyName)
		{
			PropertyInfo property = typeof(Source).GetProperty(propertyName);
			using (Source source = new Source())
			using (BlockAction replaced = new BlockAction())
			using (BlockAction current = new BlockAction())
			{
				property.SetValue(source, replaced);
				property.SetValue(source, current);

				replaced.Dispose();
				Assert.That(property.GetValue(source), Is.SameAs(current), "disposing the action it used to refer to");

				current.Dispose();
				Assert.That(property.GetValue(source), Is.Null, "disposing the action it refers to");
			}
		}
	}
}
