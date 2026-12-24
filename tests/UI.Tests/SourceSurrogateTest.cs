/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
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

		/// <remarks>
		/// The second half disables the shared source while it is linked, which is the one way a linked source comes to
		/// open a view of its own.
		/// </remarks>
		[Test]
		public void ASharingSourceClosesItsOwnView()
		{
			const string Document =
				"<interface xmlns:bop=\"www.alphora.com/schemas/bop\" bop:name=\"Probe\" text=\"Probe form\">\r\n" +
				"  <source bop:name=\"Shared\" expression=\"TableDee\" />\r\n" +
				"  <source bop:name=\"Sharing\" expression=\"TableDum\" />\r\n" +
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
						INode root = (INode)new Deserializer(nodeTypes).Deserialize(Document, nodeTypes.CreateInstance("FormInterface"));
						root.Owner = host;
						host.Open();

						ISource shared = (ISource)root.FindNode("Shared");
						ISource sharing = (ISource)root.FindNode("Sharing");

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
					finally
					{
						host.Dispose();
					}
				}
			}
		}
	}
}
