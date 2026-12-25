/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System.IO;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Runtime;
using Alphora.Dataphor.DAE.Runtime.Data;
using Alphora.Dataphor.DAE.Streams;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What an operator the engine implements in C# is given for a value a device has not fetched yet (Storage.Deferred).
	/// </summary>
	/// <remarks>
	/// The device puts a handle in the row, a <see cref="StreamID"/>, and the value is read when something opens it. Only the
	/// operators over Binary accepted one, so an expression the engine evaluated over a deferred text failed with an invalid
	/// cast (K84 in docs/modernization-plan/known-defects.md). A parameter can carry a handle, so nothing here needs a database;
	/// <see cref="DeviceDeferredReadProbe"/> asks the same of the two live devices.
	/// </remarks>
	[TestFixture]
	public class DeferredOperandTest : InProcessTestFixture
	{
		/// <summary>A device's part: it holds the text, counts how often it is asked for it, and can refuse.</summary>
		private sealed class DeferredText : MemoryStreamProvider
		{
			public int Reads;
			public bool Refuses;

			public override Stream Open(StreamID streamID)
			{
				if (Refuses)
					throw new IOException("The text could not be fetched.");
				Reads++;
				return base.Open(streamID);
			}
		}

		private const string TypeName = "DeferredTextType";
		private const string UnreadOperatorName = "LeavesItsParameterAlone";
		private const string ReplacingOperatorName = "ReplacesTheText";

		private DeferredText _provider;
		private StreamID _handle;

		[OneTimeSetUp]
		public void CreateTheTypeAndOperators()
		{
			Instance.ExecuteScript
			(
				"create type " + TypeName + " { representation " + TypeName + " { Value : String } };\r\n" +
				"create operator " + UnreadOperatorName + "(const AText : String) : Integer begin result := 1; end;\r\n" +
				"create operator " + ReplacingOperatorName + "(AText : " + TypeName + ") : String begin AText.Value := 'new'; result := AText.Value; end;\r\n"
			);
		}

		[SetUp]
		public void RegisterTheText()
		{
			_provider = new DeferredText();
			_handle = ((ServerProcess)Process).Register(_provider);
			_provider.Create(_handle);
			using (var text = new Scalar(((ServerProcess)Process).ValueManager, ((ServerProcess)Process).DataTypes.SystemString, _handle))
				text.AsNative = "cafe";
			_provider.Reads = 0;
		}

		[TearDown]
		public void ReleaseTheText()
		{
			((IStreamManager)Process).Deallocate(_handle);
			_provider.Dispose();
		}

		/// <summary>Evaluates an expression whose AText is the handle, declared with the given type, and asserts that no stream is left behind.</summary>
		private object Evaluate(string expression, string typeName = "System.String")
		{
			var process = (ServerProcess)Process;
			var parameters = new DataParams { new DataParam("AText", process.ValueManager.CompileTypeSpecifier(typeName), Language.Modifier.Const, _handle) };
			int before = StreamCount();
			try
			{
				return process.Evaluate(expression, parameters).AsNative;
			}
			finally
			{
				Assert.That(StreamCount(), Is.EqualTo(before), "the expression left a stream behind.");
			}
		}

		// One or two for each way the engine calls a C# operator: with one argument, two, three, any number, and by an aggregate.
		// The IfNil cases give the operator a handle the call owns and has to release. The aggregate's column is a computed one,
		// because filling an in-memory table already reads what its rows hold.
		[TestCase("Length(AText)", ExpectedResult = 4)]
		[TestCase("Upper(AText)", ExpectedResult = "CAFE")]
		[TestCase("Upper(IfNil(AText, ''))", ExpectedResult = "CAFE")]
		[TestCase("AText + 'x'", ExpectedResult = "cafex")]
		[TestCase("'x' + AText", ExpectedResult = "xcafe")]
		[TestCase("AText = 'cafe'", ExpectedResult = true)]
		[TestCase("AText + AText", ExpectedResult = "cafecafe")]
		[TestCase("SubString(AText, 1, 2)", ExpectedResult = "af")]
		[TestCase("Replace(AText, 'c', 's')", ExpectedResult = "safe")]
		[TestCase("Replace(IfNil(AText, ''), 'c', 's')", ExpectedResult = "safe")]
		[TestCase("GenericToString(AText)", ExpectedResult = "cafe")]
		[TestCase("Max(S from (table { row { 1 ID }, row { 2 ID } } add { AText S }))", ExpectedResult = "cafe")]
		public object AnOperatorIsGivenTheText(string expression)
		{
			return Evaluate(expression);
		}

		[TestCase("IsNil(AText)", "System.String", ExpectedResult = false)]
		[TestCase(UnreadOperatorName + "(AText)", "System.String", ExpectedResult = 1)]
		[TestCase(ReplacingOperatorName + "(AText)", TypeName, ExpectedResult = "new")]
		public object ATextNothingAsksForIsNotFetched(string expression, string typeName)
		{
			object result = Evaluate(expression, typeName);
			Assert.That(_provider.Reads, Is.Zero, "the text was fetched.");
			return result;
		}

		/// <summary>The handle the call owns is released when it cannot be read, as it is when the operator itself fails.</summary>
		[TestCase("Upper(IfNil(AText, ''))")]
		[TestCase("Replace('cafe', IfNil(AText, ''), IfNil(AText, ''))")]
		public void AReadThatFailsLeavesNoStreamBehind(string expression)
		{
			_provider.Refuses = true;
			Assert.That(() => Evaluate(expression), Throws.Exception.With.Message.Contains("could not be fetched"));
		}
	}
}
