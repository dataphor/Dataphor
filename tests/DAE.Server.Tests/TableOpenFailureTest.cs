/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Runtime;
using Alphora.Dataphor.DAE.Runtime.Data;

using Schema = Alphora.Dataphor.DAE.Schema;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// Table.Open releases what a cursor had taken when the cursor's InternalOpen throws part-way, by calling its
	/// InternalClose before the error reaches the caller. This case pins the branching of that one handler: the teardown
	/// runs exactly once, the cursor is left inactive so the Dispose every caller then makes does not run it again, and the
	/// caller gets the open's error even when the teardown throws as well.
	/// </summary>
	/// <remarks>CursorOpenFailure.d4 is the D4-visible half: that the engine's own cursors give back what they took.</remarks>
	[TestFixture]
	public class TableOpenFailureTest : InProcessTestFixture
	{
		[Test]
		public void AFailedOpenIsTornDownOnceAndKeepsItsOwnError()
		{
			FailingTable table = new FailingTable(Process.ValueManager);
			try
			{
				InvalidOperationException error = Assert.Throws<InvalidOperationException>(table.Open);
				Assert.That(error, Is.SameAs(table.OpenError), "The teardown's error replaced the open's.");
				Assert.That(table.CloseCount, Is.EqualTo(1), "InternalClose did not run exactly once after the open failed.");
				Assert.That(table.Active, Is.False, "A cursor whose open failed was left active.");
			}
			finally
			{
				table.Dispose();
			}

			Assert.That(table.CloseCount, Is.EqualTo(1), "Disposing a cursor whose open failed ran its teardown a second time.");
		}

		/// <summary>A cursor whose open throws and whose teardown, run over what the open left, throws a second error.</summary>
		private sealed class FailingTable : Table
		{
			public FailingTable(IValueManager manager) : base(manager, new Schema.TableType()) { }

			public readonly InvalidOperationException OpenError = new InvalidOperationException("The open failed.");

			public int CloseCount;

			protected override void InternalOpen()
			{
				throw OpenError;
			}

			protected override void InternalClose()
			{
				CloseCount++;
				throw new InvalidOperationException("The teardown failed as well.");
			}

			protected override void InternalSelect(IRow row)
			{
				throw new NotSupportedException();
			}

			protected override bool InternalNext()
			{
				throw new NotSupportedException();
			}

			protected override bool InternalBOF()
			{
				throw new NotSupportedException();
			}

			protected override bool InternalEOF()
			{
				throw new NotSupportedException();
			}
		}
	}
}
