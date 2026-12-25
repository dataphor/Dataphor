/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Threading;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Client;
using Alphora.Dataphor.Frontend.Client;
using Alphora.Dataphor.Frontend.Client.Windows;
using Alphora.Dataphor.TestFixtures;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// <c>Source.Surrogate</c>: a source that shows another source's data instead of opening its own, which is what a
	/// form element with <c>sourcelinktype="Surrogate"</c> sets. It must stop following the other source when the link
	/// ends, and must not leave a view of its own open while the link lasts.
	/// </summary>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	public class SourceSurrogateTest
	{
		/// <summary>
		/// A source that counts its rebuilds and is active without a form. It has no expression, so a rebuild opens
		/// nothing and needs no server.
		/// </summary>
		private class ProbeSource : Source
		{
			public int Updates;

			public override bool Active { get { return true; } }

			protected override void InternalUpdateView()
			{
				Updates++;
				base.InternalUpdateView();
			}
		}

		/// <summary>How many times <paramref name="sharing"/> rebuilds when <paramref name="shared"/> does once.</summary>
		private static int UpdatesCausedBy(ProbeSource shared, ProbeSource sharing)
		{
			sharing.Updates = 0;
			shared.UseBrowse = !shared.UseBrowse;
			return sharing.Updates;
		}

		[Test]
		public void ASourceFollowsOnlyTheSourceItIsSharing()
		{
			using (ProbeSource first = new ProbeSource())
			using (ProbeSource second = new ProbeSource())
			using (ProbeSource sharing = new ProbeSource())
			{
				sharing.Surrogate = first;
				Assert.That(UpdatesCausedBy(first, sharing), Is.EqualTo(1), "while linked");

				sharing.Surrogate = null;
				Assert.That(UpdatesCausedBy(first, sharing), Is.EqualTo(0), "after the link was removed");

				sharing.Surrogate = first;
				sharing.Surrogate = second;
				Assert.That(UpdatesCausedBy(first, sharing), Is.EqualTo(0), "after the link was moved to another source");
				Assert.That(UpdatesCausedBy(second, sharing), Is.EqualTo(1), "the source the link was moved to");

				for (int index = 0; index < 3; index++)
				{
					sharing.Surrogate = first;
					sharing.Surrogate = null;
				}
				sharing.Surrogate = first;
				Assert.That(UpdatesCausedBy(first, sharing), Is.EqualTo(1), "linked again after several links and unlinks");
			}
		}

		/// <summary>
		/// A running form over a hosted server, holding the source <c>Sharing</c> and then the source <c>Shared</c>, so
		/// that <c>Shared</c> is the later of the two to open.
		/// </summary>
		/// <param name="sharedAttributes">What <c>Shared</c> says besides its name.</param>
		/// <param name="beforeOpening">Runs on the loaded form before it is opened. May be null.</param>
		/// <param name="whileOpen">Runs on the open form.</param>
		private static void OnAForm(string sharedAttributes, Action<ISource, ISource> beforeOpening, Action<ISource, ISource> whileOpen)
		{
			string document =
				"<interface xmlns:bop=\"www.alphora.com/schemas/bop\" bop:name=\"Probe\" text=\"Probe form\">\r\n" +
				"  <source bop:name=\"Sharing\" expression=\"TableDum\" />\r\n" +
				"  <source bop:name=\"Shared\" " + sharedAttributes + " />\r\n" +
				"  <column bop:name=\"Root\"><statictext bop:name=\"Text\" text=\"Probe\" /></column>\r\n" +
				"</interface>";

			using (HostedInstance instance = new HostedInstance("UISourceSurrogate", false, 0))
			using (DataSession dataSession = new DataSession())
			{
				dataSession.Alias = instance.NewAlias("SourceSurrogateCase");
				dataSession.Open();
				using (Alphora.Dataphor.Frontend.Client.Windows.Session session = new Alphora.Dataphor.Frontend.Client.Windows.Session(dataSession, false))
				{
					IHost host = session.CreateHost();
					try
					{
						NodeTypeTable nodeTypes = NodeTypes.Load();
						INode root = (INode)new Deserializer(nodeTypes).Deserialize(document, nodeTypes.CreateInstance("FormInterface"));
						root.Owner = host;
						ISource shared = (ISource)root.FindNode("Shared");
						ISource sharing = (ISource)root.FindNode("Sharing");

						beforeOpening?.Invoke(shared, sharing);
						host.Open();
						whileOpen(shared, sharing);
					}
					finally
					{
						host.Dispose();
					}
				}
			}
		}

		/// <remarks>
		/// The second half disables the shared source while it is linked, which makes the linked source open a view of its
		/// own.
		/// </remarks>
		[Test]
		public void ASharingSourceClosesItsOwnView()
		{
			OnAForm
			(
				"expression=\"TableDee\"",
				null,
				(shared, sharing) =>
				{
					DataView viewBeforeLinking = sharing.DataView;
					Assert.That(viewBeforeLinking?.Active, Is.True, "the source did not open, so this case proves nothing");

					sharing.Surrogate = shared;
					Assert.That(sharing.DataView, Is.Not.Null.And.SameAs(shared.DataView));

					shared.Enabled = false;
					DataView viewWhileSharedIsDisabled = sharing.DataView;
					Assert.That(viewWhileSharedIsDisabled?.Active, Is.True, "the source did not open a view of its own, so the second half proves nothing");
					sharing.UseBrowse = !sharing.UseBrowse;

					Assert.Multiple(() =>
					{
						Assert.That(viewBeforeLinking.Active, Is.False, "the view the source had before it was linked was left open");
						Assert.That(viewWhileSharedIsDisabled.Active, Is.False, "the view the source had while the shared one was disabled was left open");
					});
				}
			);
		}

		/// <summary>
		/// A shared source that is enabled but has nothing to show, because its query failed or it has none, leaves the
		/// sharing source to its own query, whichever of opening and linking comes first; and it is shared once it does
		/// have a view.
		/// </summary>
		[TestCase("expression=\"NoSuchTableInThisCatalog\"")]
		[TestCase("")]
		public void ASharingSourceOpensItsOwnViewWhileTheSharedOneHasNone(string sharedAttributes)
		{
			OnAForm
			(
				sharedAttributes,
				(shared, sharing) => sharing.Surrogate = shared,
				(shared, sharing) =>
				{
					Assert.That(shared.DataView, Is.Null, "the shared source opened a view, so this case proves nothing");
					Assert.That(sharing.DataView?.Active, Is.True, "linked before the form opened");

					sharing.Surrogate = null;
					sharing.Surrogate = shared;
					Assert.That(sharing.DataView?.Active, Is.True, "linked while the form was open");

					shared.Expression = "TableDee";
					Assert.That(sharing.DataView, Is.Not.Null.And.SameAs(shared.DataView), "after the shared source was given a query that works");
					Assert.That(new[] { shared.Enabled, sharing.Enabled }, Is.All.True, "the author's Enabled setting was written");
				}
			);
		}

		/// <summary>
		/// A shared source that has not opened yet is waited for: opening a query in the meantime would run it, and any
		/// <c>BeginScript</c>, for nothing.
		/// </summary>
		[Test]
		public void ASharingSourceWaitsForASharedOneThatHasNotOpenedYet()
		{
			List<DataView> views = new List<DataView>();
			OnAForm
			(
				"expression=\"TableDee\"",
				(shared, sharing) =>
				{
					sharing.Surrogate = shared;
					sharing.OnUpdateView += (sender, args) => views.Add(sharing.DataView);
				},
				(shared, sharing) =>
				{
					Assert.That(shared.DataView?.Active, Is.True, "the shared source did not open, so this case proves nothing");
					List<string> shown = views.ConvertAll(view => view == null ? "nothing" : ReferenceEquals(view, shared.DataView) ? "shared" : "its own");
					Assert.That(shown, Is.EqualTo(new[] { "nothing", "shared" }));
				}
			);
		}
	}
}
