/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Client.Controls.Design;
using Alphora.Dataphor.DAE.Language.D4;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The four collection browse dialogs the development environment's property grid opens - the keys, the orders, the
	/// constraints and an adorn's column expressions - show the collection they were given, under the headings each of
	/// them writes.
	/// </summary>
	/// <remarks>
	/// <para>
	/// This is the reproduction of <c>bug-collection-browse-dialogs-show-no-columns</c> and the guard for the two hooks
	/// that fixed it. Against the shipped code all four reported a column count of zero - their <c>InitColumns</c>
	/// overrides were methods nothing called - and three of the four held no rows either, because loading them was
	/// something each subclass did or did not do by accident. A list in <c>View.Details</c> with no headings draws
	/// nothing at all, so the user saw an empty white box whatever the object held.
	/// </para>
	/// <para>
	/// Plain construction shows all of it: no server, no window handle and no UI automation. What it cannot show is the
	/// refresh after Add, Edit and Delete, each of which opens a modal child editor that a test run has no way to close.
	/// </para>
	/// <para>
	/// The table is matched both ways against the subclasses reflection finds, so a fifth browse dialog with no entry
	/// here fails the run rather than being skipped. That is where the protection against the next subclass forgetting
	/// lives: making the two hooks abstract would force <c>AbstractCollectionBrowse</c> itself to be abstract, and it is
	/// a public class with a public parameterless constructor that <see cref="ControlConstruction"/> constructs.
	/// </para>
	/// </remarks>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	public class CollectionBrowseListTest
	{
		/// <summary>What one browse dialog shows over a collection of two elements.</summary>
		private sealed class BrowseCase
		{
			public BrowseCase(Type browse, Func<AbstractCollectionBrowse> construct, string[] headings, string[] rows)
			{
				Browse = browse;
				Construct = construct;
				Headings = headings;
				Rows = rows;
			}

			/// <summary>The dialog, matched against the subclasses of <c>AbstractCollectionBrowse</c> in the library.</summary>
			public readonly Type Browse;
			/// <summary>Builds the collection and the dialog over it.</summary>
			public readonly Func<AbstractCollectionBrowse> Construct;
			/// <summary>The column headings, in order, as the dialog's own <c>InitColumns</c> writes them.</summary>
			public readonly string[] Headings;
			/// <summary>The first-column text of each row, one row per collection element.</summary>
			public readonly string[] Rows;
		}

		private static readonly BrowseCase[] _cases =
		{
			new BrowseCase
			(
				typeof(AdornColumnExpressionBrowse),
				() => new AdornColumnExpressionBrowse(TwoColumnExpressions()),
				new string[] { "Column Name", "Default", "Constraint" },
				new string[] { "Alpha", "Beta" }
			),
			new BrowseCase
			(
				typeof(ConstraintsBrowse),
				() => new ConstraintsBrowse(TwoConstraints()),
				new string[] { "Constraint Name", "Expression" },
				new string[] { "AlphaConstraint", "BetaConstraint" }
			),
			// An order renders as its column names joined with ", ", a descending one carrying a "desc" suffix.
			new BrowseCase
			(
				typeof(OrderDefinitionsBrowse),
				() => new OrderDefinitionsBrowse(TwoOrders()),
				new string[] { "Order" },
				new string[] { "Alpha, Beta desc", "Gamma" }
			),
			// A key renders the same way without the suffix, a key having no per-column direction. The heading was a
			// verbatim copy of the order dialog's and read "Order" over a list of keys.
			new BrowseCase
			(
				typeof(KeyDefinitionsBrowse),
				() => new KeyDefinitionsBrowse(TwoKeys()),
				new string[] { "Key" },
				new string[] { "Alpha, Beta", "Gamma" }
			)
		};

		[Test]
		public void EveryBrowseShowsItsCollectionUnderItsOwnHeadings()
		{
			Assert.Multiple
			(
				() =>
				{
					foreach (BrowseCase browseCase in _cases)
						using (AbstractCollectionBrowse browse = browseCase.Construct())
						{
							ListView list = TheListOf(browse);
							string dialog = browseCase.Browse.Name + ": ";
							Assert.That(list.View, Is.EqualTo(View.Details), dialog + "the view that draws rows under column headings");
							Assert.That(HeadingsOf(list), Is.EqualTo(browseCase.Headings), dialog + "column headings, in order");
							Assert.That(RowsOf(list), Is.EqualTo(browseCase.Rows), dialog + "first-column text, one row per collection element");
							Assert.That(TagsOf(list), Is.All.Not.Null, dialog + "each row's Tag, which the Edit and Delete handlers read, carries its collection element");
						}
				}
			);
		}

		/// <summary>
		/// Every subclass of <c>AbstractCollectionBrowse</c> has an entry above. A new one that forgets a hook is then a
		/// failure here rather than a dialog nobody notices is empty.
		/// </summary>
		[Test]
		public void EveryBrowseDialogIsRecorded()
		{
			IEnumerable<string> found =
				typeof(AbstractCollectionBrowse).Assembly.GetTypes()
					.Where(type => typeof(AbstractCollectionBrowse).IsAssignableFrom(type) && (type != typeof(AbstractCollectionBrowse)))
					.Select(type => type.FullName);

			Assert.That
			(
				found,
				Is.EquivalentTo(_cases.Select(browseCase => browseCase.Browse.FullName)),
				"the browse dialogs deriving from AbstractCollectionBrowse"
			);
		}

		/// <summary>The dialog's list, read off its children rather than out of the protected field that holds it.</summary>
		private static ListView TheListOf(AbstractCollectionBrowse browse)
		{
			return browse.Controls.OfType<ListView>().Single();
		}

		private static string[] HeadingsOf(ListView list)
		{
			return list.Columns.Cast<ColumnHeader>().Select(column => column.Text).ToArray();
		}

		private static string[] RowsOf(ListView list)
		{
			return list.Items.Cast<ListViewItem>().Select(item => item.Text).ToArray();
		}

		private static object[] TagsOf(ListView list)
		{
			return list.Items.Cast<ListViewItem>().Select(item => item.Tag).ToArray();
		}

		private static AdornColumnExpressions TwoColumnExpressions()
		{
			AdornColumnExpressions expressions = new AdornColumnExpressions();
			foreach (string columnName in new string[] { "Alpha", "Beta" })
			{
				AdornColumnExpression expression = new AdornColumnExpression();
				expression.ColumnName = columnName;
				expressions.Add(expression);
			}
			return expressions;
		}

		private static ConstraintDefinitions TwoConstraints()
		{
			ConstraintDefinitions constraints = new ConstraintDefinitions();
			foreach (string name in new string[] { "AlphaConstraint", "BetaConstraint" })
			{
				ConstraintDefinition constraint = new ConstraintDefinition();
				constraint.ConstraintName = name;
				constraints.Add(constraint);
			}
			return constraints;
		}

		private static OrderDefinitions TwoOrders()
		{
			OrderDefinitions orders = new OrderDefinitions();
			OrderDefinition twoColumns = new OrderDefinition();
			twoColumns.Columns.Add(new OrderColumnDefinition("Alpha", true));
			twoColumns.Columns.Add(new OrderColumnDefinition("Beta", false));
			orders.Add(twoColumns);
			OrderDefinition oneColumn = new OrderDefinition();
			oneColumn.Columns.Add(new OrderColumnDefinition("Gamma", true));
			orders.Add(oneColumn);
			return orders;
		}

		private static KeyDefinitions TwoKeys()
		{
			KeyDefinitions keys = new KeyDefinitions();
			KeyDefinition twoColumns = new KeyDefinition();
			twoColumns.Columns.Add(new KeyColumnDefinition("Alpha"));
			twoColumns.Columns.Add(new KeyColumnDefinition("Beta"));
			keys.Add(twoColumns);
			KeyDefinition oneColumn = new KeyDefinition();
			oneColumn.Columns.Add(new KeyColumnDefinition("Gamma"));
			keys.Add(oneColumn);
			return keys;
		}
	}
}
