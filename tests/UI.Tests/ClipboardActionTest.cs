/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.IO;
using System.Text;
using System.Threading;

using NUnit.Framework;

using Alphora.Dataphor.DAE;
using Alphora.Dataphor.DAE.Client;
using Alphora.Dataphor.DAE.Language;
using Alphora.Dataphor.DAE.Runtime;
using Alphora.Dataphor.Frontend.Client.Windows;
using Alphora.Dataphor.TestFixtures;
// Aliased rather than imported: Alphora.Dataphor.DAE.Client, which this fixture also uses, has a ClientException of its
// own and the two names are otherwise ambiguous here.
using FrontendClientException = Alphora.Dataphor.Frontend.Client.ClientException;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The payload a form's <c>copyaction</c> leaves on the clipboard for its <c>pasteaction</c> to read: it survives the
	/// real clipboard, and a row's values come back as they went in.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The reproduction of <c>bug-clipboard-actions-need-binaryformatter</c>. Before the fix the payload was the
	/// <see cref="SerializableParamData"/> object itself under a private clipboard format name, which means
	/// BinaryFormatter - and .NET 9 and later refuse it in the one way that hides the fault: <c>SetData</c> succeeds, the
	/// clipboard afterwards reports the format, and <c>GetData</c> hands back a <see cref="NotSupportedException"/>
	/// <em>object</em>, so the copy looks as if it worked and the paste fails casting it. Running
	/// <see cref="ParamDataSurvivesTheClipboard"/> against the old code failed on exactly that.
	/// </para>
	/// <para>
	/// The clipboard here is <see cref="System.Windows.Clipboard"/>, the WPF one, because that is what
	/// <c>ClipboardAction.cs</c> uses; it needs a single-threaded apartment, hence the attribute. These cases write to
	/// this machine's real clipboard - there is no clipboard to stand in for it, and the fault being reproduced is about
	/// the real one - so they do replace whatever a person had on it. What they do not do is write under the format name a
	/// running client uses: <see cref="TestClipboardFormatName"/> is this fixture's own.
	/// </para>
	/// <para>
	/// NOTE: these are the first cases in the repository to use the clipboard, and they need a window station that can
	/// open it. That holds on a desktop and is expected to hold on the continuous-integration runner, which already
	/// creates and shows real windows in this assembly - but it was not measured there, the run for the commit that added
	/// these cases having been queued behind another. If they ever fail in continuous integration with
	/// <c>CLIPBRD_E_CANT_OPEN</c> or an <see cref="System.Runtime.InteropServices.ExternalException"/> out of
	/// <c>SetData</c>, the clipboard is what is missing rather than the payload: report those two cases Inconclusive
	/// there, and keep <see cref="ABlockThatIsNotOursIsRejected"/>, which touches no clipboard.
	/// </para>
	/// </remarks>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	// Not [Parallelizable]: the server one case needs runs in this process and the client stack starts a LocalServer of
	// its own, so the fixture has two engines in one process sharing whatever engine statics are left. AttachedDataViewTest
	// records the same reason at greater length.
	public class ClipboardActionTest
	{
		/// <summary>This fixture's own clipboard format name, never the <c>DataphorData</c> a running client writes under.</summary>
		private const string TestClipboardFormatName = "DataphorDataClipboardActionTest";

		private const string InstanceName = "UIClipboardAction";

		private HostedInstance _instance;
		private DataSession _session;

		/// <summary>
		/// The session the end-to-end case runs through, started on first use rather than in a one-time setup.
		/// </summary>
		/// <remarks>
		/// Deliberately lazy: the two cases that need no server are the reproduction of the defect, and a server that
		/// failed to start in a one-time setup would fail them too - reporting a clipboard defect that was never measured.
		/// </remarks>
		private DataSession Session
		{
			get
			{
				if (_session == null)
				{
					// No listener: the alias below is handed the port outright. AttachedDataViewTest records why.
					_instance = new HostedInstance(InstanceName, false, 0);
					try
					{
						_session = new DataSession();
						_session.Alias = NewAlias();
						_session.Open();
					}
					catch
					{
						TearDownFixture();
						throw;
					}
				}
				return _session;
			}
		}

		[OneTimeTearDown]
		public void TearDownFixture()
		{
			try
			{
				if (_session != null)
				{
					_session.Dispose();
					_session = null;
				}
			}
			finally
			{
				if (_instance != null)
				{
					_instance.Dispose();
					_instance = null;
				}
			}
		}

		/// <summary>An alias object carrying the instance's host name, instance name and port - never an alias name.</summary>
		/// <remarks>
		/// A name would resolve through this machine's and this user's Aliases.config, and resolving those paths creates
		/// both folders; see the remarks on <c>AttachedDataViewTest.NewAlias</c>.
		/// </remarks>
		private ConnectionAlias NewAlias()
		{
			ConnectionAlias alias = new ConnectionAlias();
			alias.Name = "ClipboardActionCase";
			alias.InstanceName = _instance.InstanceName;
			alias.HostName = HostedInstance.LoopbackAddress;
			alias.OverridePortNumber = _instance.PortNumber;
			return alias;
		}

		/// <summary>
		/// The payload crosses the real clipboard and comes back as the param data that was written, which is what the old
		/// serialized-object payload could not do on .NET 10.
		/// </summary>
		[Test]
		public void ParamDataSurvivesTheClipboard()
		{
			SerializableParamData data = new SerializableParamData();
			data.Params = new SerializableParam[1];
			data.Params[0].Name = "AValue";
			data.Params[0].TypeName = "System.String";
			data.Params[0].Modifier = SerializableParamModifier.In;
			data.Data.Data = new byte[] { 1, 2, 3, 4 };

			System.Windows.Clipboard.SetData(TestClipboardFormatName, DataParamSerializer.SerializableParamDataToBytes(data));

			Assert.That
			(
				System.Windows.Clipboard.ContainsData(TestClipboardFormatName),
				Is.True,
				"The clipboard does not report the format the payload was just written under."
			);

			object back = System.Windows.Clipboard.GetData(TestClipboardFormatName);
			Assert.That(back, Is.InstanceOf<byte[]>(), "what came back off the clipboard: " + Describe(back));

			SerializableParamData result = DataParamSerializer.BytesToSerializableParamData((byte[])back);
			Assert.That(result.Params, Is.Not.Null, "The decoded payload carries no params.");
			Assert.That(result.Params.Length, Is.EqualTo(1));
			Assert.That(result.Params[0].Name, Is.EqualTo("AValue"));
			Assert.That(result.Params[0].TypeName, Is.EqualTo("System.String"));
			Assert.That(result.Params[0].Modifier, Is.EqualTo(SerializableParamModifier.In));
			Assert.That(result.Data.Data, Is.EqualTo(new byte[] { 1, 2, 3, 4 }));
		}

		/// <summary>
		/// A row with a string and a binary value goes the whole way a copyaction and a pasteaction take it - params to
		/// param data, encode, the clipboard, decode, param data back to params - and both values come back unchanged.
		/// </summary>
		/// <remarks>
		/// What this adds to <see cref="ParamDataSurvivesTheClipboard"/> is the one step that case never reaches:
		/// <c>Row.AsPhysical</c>, which turns real column values into the bytes the payload carries, and needs a process
		/// with a catalog to build a row type against. The binary value is three bytes deliberately: a value large enough
		/// for the row to hold it as an overflow stream may not be inside the physical bytes at all, which the NOTE at
		/// <c>DataParamSerializer.DataParamsToSerializableParamData</c> records and which nothing here measures.
		/// </remarks>
		[Test]
		public void ARowWithAStringAndABinaryValueSurvivesTheWholePath()
		{
			IServerProcess process = Session.UtilityProcess;
			byte[] binaryValue = new byte[] { 9, 8, 7 };

			DataParams source = new DataParams();
			source.Add(new DataParam("AName", process.DataTypes.SystemString, Modifier.In, "Joe"));
			source.Add(new DataParam("APicture", process.DataTypes.SystemBinary, Modifier.In, binaryValue));

			System.Windows.Clipboard.SetData
			(
				TestClipboardFormatName,
				DataParamSerializer.SerializableParamDataToBytes
				(
					DataParamSerializer.DataParamsToSerializableParamData(process, source)
				)
			);

			object back = System.Windows.Clipboard.GetData(TestClipboardFormatName);
			Assert.That(back, Is.InstanceOf<byte[]>(), "what came back off the clipboard: " + Describe(back));

			DataParams result =
				DataParamSerializer.SerializableParamDataToDataParams
				(
					process,
					DataParamSerializer.BytesToSerializableParamData((byte[])back)
				);

			Assert.That(result, Is.Not.Null, "The decoded payload produced no params.");
			Assert.That(result.Count, Is.EqualTo(2));
			Assert.That(result[0].Name, Is.EqualTo("AName"));
			Assert.That(result[0].DataType.Name, Is.EqualTo("System.String"));
			Assert.That(result[0].Value, Is.EqualTo("Joe"));
			Assert.That(result[1].Name, Is.EqualTo("APicture"));
			Assert.That(result[1].DataType.Name, Is.EqualTo("System.Binary"));
			Assert.That(result[1].Value, Is.EqualTo(binaryValue));
		}

		/// <summary>
		/// A block of bytes that is not a payload this client wrote is rejected with the error a user can act on, rather
		/// than decoded into a row that was never written or surfacing as the reader's own exception.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The first block is the path a 4.0 client takes when it is asked to paste what a 3.1 client left on the clipboard:
		/// that payload cannot be read on .NET 10 whatever it is named, and the default format name stays
		/// <c>DataphorData</c>, so the recognition has to happen here. It also reads the message back out of
		/// ClientException.resx, which is the only thing that proves the new code's entry is there.
		/// </para>
		/// <para>
		/// The rest are the other ways a block can fail to be one of ours, each of which the decode promises to answer with
		/// that same one error: it ends part way through, it carries a layout version this client does not know, a param's
		/// length prefix is malformed, or it claims params with no row bytes for the inverse conversion to build them from.
		/// The four marker bytes are spelled out here rather than read from the product, so that a change to the layout has
		/// to be made twice to go unnoticed.
		/// </para>
		/// </remarks>
		[Test]
		public void ABlockThatIsNotOursIsRejected()
		{
			AssertRejected(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }, "somebody else's first four bytes");
			AssertRejected(Payload(null), "nothing after the marker");
			AssertRejected(Payload(writer => writer.Write(2)), "a layout version this client does not know");
			AssertRejected
			(
				Payload
				(
					writer =>
					{
						writer.Write(1);
						writer.Write(1);
						writer.Write(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF });
					}
				),
				"a param whose name length prefix is malformed"
			);
			AssertRejected
			(
				Payload
				(
					writer =>
					{
						writer.Write(1);
						writer.Write(1);
						writer.Write("AValue");
						writer.Write("System.String");
						writer.Write((byte)SerializableParamModifier.In);
						writer.Write(-1);
					}
				),
				"a param with no row bytes to build it from"
			);
		}

		/// <summary>The decode answers this block with the one error, carrying the message ClientException.resx holds for it.</summary>
		private static void AssertRejected(byte[] payload, string because)
		{
			FrontendClientException exception =
				Assert.Throws<FrontendClientException>
				(
					() => DataParamSerializer.BytesToSerializableParamData(payload),
					because
				);

			Assert.That(exception.Code, Is.EqualTo((int)FrontendClientException.Codes.InvalidClipboardPayload), because);
			Assert.That(exception.Message, Is.EqualTo("The clipboard does not hold Dataphor data from this version of the client."), because);
		}

		/// <summary>The four marker bytes every payload begins with, followed by whatever the caller writes after them.</summary>
		private static byte[] Payload(Action<BinaryWriter> rest)
		{
			using (MemoryStream stream = new MemoryStream())
			{
				using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
				{
					writer.Write(new byte[] { (byte)'D', (byte)'P', (byte)'H', (byte)'4' });
					if (rest != null)
						rest(writer);
				}
				return stream.ToArray();
			}
		}

		/// <summary>What came off the clipboard, for a failure message - the type as well as the text, because the fault this fixture reproduces showed up as an unexpected type.</summary>
		private static string Describe(object value)
		{
			return value == null ? "null" : value.GetType().FullName + " - " + value.ToString();
		}
	}
}
