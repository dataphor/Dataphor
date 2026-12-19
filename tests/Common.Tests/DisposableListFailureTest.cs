/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Linq;
using System.Runtime.CompilerServices;

using NUnit.Framework;

namespace Alphora.Dataphor.Common.Tests
{
	/// <summary>
	/// Disposing a list whose items fail to dispose disposes every item, empties the list, and raises the first failure
	/// with the stack it was thrown with and the later failures attached (docs/architecture/how-an-error-is-reported/when-cleanup-fails-too.md).
	/// </summary>
	[TestFixture]
	public class DisposableListFailureTest
	{
		[TestCase(false, TestName = "{m}(DisposableList)")]
		[TestCase(true, TestName = "{m}(DisposableList<T>)")]
		public void DisposingRaisesTheFirstFailureWithTheLaterOnesAttached(bool generic)
		{
			InvalidOperationException first = new InvalidOperationException("first");
			InvalidOperationException third = new InvalidOperationException("third");
			FailingItem[] items = { new FailingItem(first), new FailingItem(null), new FailingItem(third) };

			IDisposable list;
			Func<int> count;
			if (generic)
			{
				DisposableList<FailingItem> genericList = new DisposableList<FailingItem>();
				foreach (FailingItem item in items)
					genericList.Add(item);
				list = genericList;
				count = () => genericList.Count;
			}
			else
			{
				DisposableList objectList = new DisposableList();
				foreach (FailingItem item in items)
					objectList.Add(item);
				list = objectList;
				count = () => objectList.Count;
			}

			Exception caught = Assert.Catch(list.Dispose);

			Assert.That(caught, Is.SameAs(first));
			Assert.That(ExceptionUtility.GetCleanupFailures(caught), Is.EqualTo(new[] { third }));
			Assert.That(items.Select(item => item.IsDisposed), Is.All.True);
			Assert.That(count(), Is.Zero);
			Assert.That(caught.StackTrace, Does.Contain(nameof(FailingItem) + "." + nameof(FailingItem.Dispose)));
		}

		private sealed class FailingItem : IDisposable
		{
			public FailingItem(Exception failure)
			{
				_failure = failure;
			}

			private readonly Exception _failure;

			public bool IsDisposed { get; private set; }

			// Kept out of line, so that the stack the failure was thrown with names it.
			[MethodImpl(MethodImplOptions.NoInlining)]
			public void Dispose()
			{
				IsDisposed = true;
				if (_failure != null)
					throw _failure;
			}
		}
	}
}
