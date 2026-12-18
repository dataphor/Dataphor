/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

using NUnit.Framework;

namespace Alphora.Dataphor.Common.Tests
{
	/// <summary>
	/// When work and the cleanup after it both fail, the work's error is the one reported and the cleanup's is attached
	/// to it; when only the cleanup fails, its error is reported as it is (docs/architecture/how-an-error-is-reported/when-cleanup-fails-too.md).
	/// </summary>
	[TestFixture]
	public class CleanupFailureTest
	{
		[Test]
		public void WhenBothFailTheWorksErrorPropagatesWithTheCleanupsAttached()
		{
			InvalidOperationException workFailure = new InvalidOperationException("work");
			InvalidOperationException cleanupFailure = new InvalidOperationException("cleanup");
			List<Exception> reported = new List<Exception>();

			Exception caught = Assert.Catch(() => ExceptionUtility.RunThenCleanup(() => FailTheWork(workFailure), () => throw cleanupFailure, reported.Add));

			Assert.That(caught, Is.SameAs(workFailure));
			Assert.That(caught.StackTrace, Does.Contain(nameof(FailTheWork)));
			Assert.That(ExceptionUtility.GetCleanupFailures(caught), Is.EqualTo(new[] { cleanupFailure }));
			Assert.That(reported, Is.EqualTo(new[] { cleanupFailure }));
		}

		[Test]
		public void WhenOnlyTheCleanupFailsItsErrorPropagatesAsItIs()
		{
			InvalidOperationException cleanupFailure = new InvalidOperationException("cleanup");
			List<Exception> reported = new List<Exception>();

			Exception caught = Assert.Catch(() => ExceptionUtility.RunThenCleanup(() => { }, () => throw cleanupFailure, reported.Add));

			Assert.That(caught, Is.SameAs(cleanupFailure));
			Assert.That(ExceptionUtility.GetCleanupFailures(caught), Is.Empty);
			Assert.That(reported, Is.Empty);
		}

		[Test]
		public void WhenOnlyTheWorkFailsItsErrorPropagatesWithNothingAttached()
		{
			InvalidOperationException workFailure = new InvalidOperationException("work");
			bool cleanedUp = false;

			Exception caught = Assert.Catch(() => ExceptionUtility.RunThenCleanup(() => FailTheWork(workFailure), () => cleanedUp = true));

			Assert.That(caught, Is.SameAs(workFailure));
			Assert.That(cleanedUp, Is.True);
			Assert.That(ExceptionUtility.GetCleanupFailures(caught), Is.Empty);
		}

		[Test]
		public void ASequenceRunsEveryStepAndReportsTheFirstFailureWithTheLaterOnesAttached()
		{
			InvalidOperationException first = new InvalidOperationException("first");
			InvalidOperationException third = new InvalidOperationException("third");
			List<string> ran = new List<string>();
			CleanupErrors errors = new CleanupErrors();

			errors.Run(() => { ran.Add("first"); FailTheWork(first); });
			errors.Run(() => ran.Add("second"));
			errors.Run(() => { ran.Add("third"); throw third; });

			Assert.That(ran, Is.EqualTo(new[] { "first", "second", "third" }));
			Exception caught = Assert.Catch(errors.ThrowIfAny);
			Assert.That(caught, Is.SameAs(first));
			Assert.That(caught.StackTrace, Does.Contain(nameof(FailTheWork)));
			Assert.That(ExceptionUtility.GetCleanupFailures(caught), Is.EqualTo(new[] { third }));
		}

		[Test]
		public void TheDetailedDescriptionShowsAttachmentsAndEndsOnACycle()
		{
			InvalidOperationException failure = new InvalidOperationException("the failure");
			InvalidOperationException cleanupFailure = new InvalidOperationException("the cleanup failure");
			ExceptionUtility.AttachCleanupFailure(failure, failure);
			ExceptionUtility.AttachCleanupFailure(failure, cleanupFailure);
			ExceptionUtility.AttachCleanupFailure(cleanupFailure, failure);

			string description = ExceptionUtility.DetailedDescription(failure);

			Assert.That(ExceptionUtility.GetCleanupFailures(failure), Is.EqualTo(new[] { cleanupFailure }));
			Assert.That(description, Does.Contain("the failure\r\n---- While cleaning up afterwards ----\r\nInvalidOperationException --->\r\nthe cleanup failure"));
			Assert.That(description.Split("---- While cleaning up afterwards ----").Length, Is.EqualTo(2));
		}

		// A method of its own, kept out of line, so that the stack the failure was thrown with names it.
		[MethodImpl(MethodImplOptions.NoInlining)]
		private static void FailTheWork(Exception failure)
		{
			throw failure;
		}
	}
}
