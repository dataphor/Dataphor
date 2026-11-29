using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;
using Alphora.Dataphor.DAE.Language;
using Alphora.Dataphor.DAE.Runtime;
using Data = Alphora.Dataphor.DAE.Runtime.Data;
using Schema = Alphora.Dataphor.DAE.Schema;
using System.ComponentModel;

namespace Alphora.Dataphor.Frontend.Client.Windows
{
	public class CopyAction : Action, ICopyAction
	{
		// Do not locallize
		public const string DefaultClipboardFormatName = "DataphorData";
		
		private string _clipboardFormatName = DefaultClipboardFormatName;
		[Description("The identifier to use when storing or retrieving information from the clipboard.")]
		[DefaultValue(DefaultClipboardFormatName)]
		public string ClipboardFormatName
		{
			get { return _clipboardFormatName; }
			set { _clipboardFormatName = value; }
		}
		
		public override bool IsValidChild(Type childType)
		{
			return typeof(DataArgument).IsAssignableFrom(childType) || base.IsValidChild(childType);
		}

		protected override void InternalExecute(INode sender, EventParams paramsValue)
		{
			// Collect the params
			DataParams localParamsValue = BaseArgument.CollectArguments(this);
			
			// Encode the params and place them on the clipboard. A block of bytes, not the SerializableParamData object
			// itself: an object under a private clipboard format is carried by BinaryFormatter, which .NET 9 and later
			// refuse - see DataParamSerializer.SerializableParamDataToBytes.
			if (localParamsValue != null)
				Clipboard.SetData
				(
					ClipboardFormatName, 
					DataParamSerializer.SerializableParamDataToBytes
					(
						DataParamSerializer.DataParamsToSerializableParamData
						(
							HostNode.Session.DataSession.UtilityProcess, 
							localParamsValue
						)
					)
				);
		}
	}
	
	public class PasteAction : Action
	{
		private string _clipboardFormatName = CopyAction.DefaultClipboardFormatName;
		[Description("The identifier to use when storing or retrieving information from the clipboard.")]
		[DefaultValue(CopyAction.DefaultClipboardFormatName)]
		public string ClipboardFormatName
		{
			get { return _clipboardFormatName; }
			set 
			{ 
				if (_clipboardFormatName != value)
				{
					_clipboardFormatName = value; 
					EnabledChanged();
				}
			}
		}

		public override bool IsValidChild(Type childType)
		{
			return typeof(DataArgument).IsAssignableFrom(childType) || base.IsValidChild(childType);
		}

		protected override void InternalExecute(INode sender, EventParams paramsValue)
		{
			// Fetch the payload from the clipboard and decode it. Anything but a block of bytes under our format name is
			// not ours - and that includes what a 3.1 client leaves there, because .NET hands back a NotSupportedException
			// object rather than throwing where BinaryFormatter would have been needed to read it.
			object payload = Clipboard.GetData(ClipboardFormatName);
			if (!(payload is byte[]))
				throw new ClientException(ClientException.Codes.InvalidClipboardPayload);

			DataParams localParamsValue =
				DataParamSerializer.SerializableParamDataToDataParams
				(
					HostNode.Session.DataSession.UtilityProcess,
					DataParamSerializer.BytesToSerializableParamData((byte[])payload)
				);

			// A payload carrying no params has nothing to apply, and SerializableParamDataToDataParams answers null for
			// one. Not reachable from the shipped path today - a copyaction either puts nothing on the clipboard or puts
			// at least one param there - so this guards the hand-written payload.
			if (localParamsValue == null)
				return;
			
			// Change the params to be out
			foreach (DataParam param in localParamsValue)
				param.Modifier = Modifier.Out;
			
			// Apply the params	
			BaseArgument.ApplyArguments(this, localParamsValue);
		}

		public override bool GetEnabled()
		{
			return base.GetEnabled() && Clipboard.ContainsData(ClipboardFormatName);
		}

		private vbAccelerator.Components.Clipboard.ClipboardChangeNotifier _notifier;

		protected override void Activate()
		{
			base.Activate();
			_notifier = new vbAccelerator.Components.Clipboard.ClipboardChangeNotifier();
			_notifier.ClipboardChanged += new EventHandler(ClipboardChanged);

			// The notifier is a NativeWindow and notifies nothing until it has a window to receive WM_DRAWCLIPBOARD on
			// and has joined the clipboard viewer chain. Nothing ever gave it either - its own remarks say AssignHandle
			// must be called first and no caller did - so the trigger bound to this action kept whatever enabled state
			// it had when the form opened: disabled, unless the clipboard already held this format. A window of its own
			// rather than the form's, because AssignHandle would subclass a window this node does not own, and because
			// the chain has to be left exactly as it was found when the form closes.
			// NOTE: the viewer chain is the pre-Vista mechanism, only as sound as every other viewer in it, and this costs
			// one window per pasteaction node. Both were measured acceptable on a form with one such node; if a form ever
			// needs many, or the trigger stops enabling on a working machine, move to AddClipboardFormatListener.
			_notifier.CreateHandle(new System.Windows.Forms.CreateParams());
			_notifier.Install();
		}

		private void ClipboardChanged(object sender, EventArgs e)
		{
			EnabledChanged();
		}

		protected override void Deactivate()
		{
			try
			{
				// Dispose leaves the viewer chain; the window it was receiving on is this node's to destroy.
				_notifier.Dispose();
				_notifier.DestroyHandle();
			}
			finally
			{
				base.Deactivate();
			}
		}
	}
		

	/// <summary> Converts DataParams to and from the block of bytes that crosses the clipboard. </summary>
	/// <remarks> This is an adaptation of the logic in the local and remote servers to serialize and deserialize DataParams.
	/// The reduction to SerializableParamData is that adaptation; what carries it from one client to another is this class's
	/// own byte layout rather than .NET serialization, which .NET 9 and later refuse under a private clipboard format - see
	/// <see cref="SerializableParamDataToBytes"/>. </remarks>
	public static class DataParamSerializer
	{
		public static DataParams SerializableParamDataToDataParams(Alphora.Dataphor.DAE.IServerProcess process, SerializableParamData paramsValue)
		{
			if ((paramsValue.Params != null) && (paramsValue.Params.Length > 0))
			{
				DataParams localParamsValue = new DataParams();
				Schema.RowType rowType = new Schema.RowType();
				for (int index = 0; index < paramsValue.Params.Length; index++)
					rowType.Columns.Add(new Schema.Column(paramsValue.Params[index].Name, (Schema.ScalarType)process.Session.Server.Catalog[paramsValue.Params[index].TypeName]));

				Data.Row row = new Data.Row(process.ValueManager, rowType);
				try
				{
					row.ValuesOwned = false;
					row.AsPhysical = paramsValue.Data.Data;

					for (int index = 0; index < paramsValue.Params.Length; index++)
						if (row.HasValue(index))
							localParamsValue.Add(new DataParam(row.DataType.Columns[index].Name, row.DataType.Columns[index].DataType, SerializableModifierToModifier(paramsValue.Params[index].Modifier), Data.DataValue.CopyValue(process.ValueManager, row[index])));
						else
							localParamsValue.Add(new DataParam(row.DataType.Columns[index].Name, row.DataType.Columns[index].DataType, SerializableModifierToModifier(paramsValue.Params[index].Modifier), null));

					return localParamsValue;
				}
				finally
				{
					row.Dispose();
				}
			}
			else
				return null;
		}

		public static SerializableParamData DataParamsToSerializableParamData(Alphora.Dataphor.DAE.IServerProcess process, DataParams paramsValue)
		{
			int paramCount = paramsValue != null ? paramsValue.Count : 0;
			if (paramCount > 0)
			{
				Schema.RowType rowType = new Schema.RowType();
				if (paramsValue != null)
					foreach (DataParam param in paramsValue)
						rowType.Columns.Add(new Schema.Column(param.Name, param.DataType));
				using (Data.Row row = new Data.Row(process.ValueManager, rowType))
				{
					row.ValuesOwned = false;
					SerializableParamData localParamsValue = new SerializableParamData();
					localParamsValue.Params = new SerializableParam[paramCount];
					for (int index = 0; index < paramCount; index++)
					{
						localParamsValue.Params[index].Name = paramsValue[index].Name;
						localParamsValue.Params[index].TypeName = paramsValue[index].DataType.Name;
						localParamsValue.Params[index].Modifier = ModifierToSerializableModifier(paramsValue[index].Modifier);
						if (paramsValue[index].Value != null)
							row[index] = paramsValue[index].Value;
					}
					// TODO: Not able to adapt this without adding a common StreamManager public property
					//EnsureOverflowReleased(AProcess, LRow);
					// NOTE: because that call is missing, a value large enough for the row to hold it as an overflow stream
					// rather than inline may not be inside the physical bytes the payload carries - so a copyaction on a
					// multi-megabyte value is the place to look first if one ever comes back empty. True of 3.1 as well, so
					// it is not something the port changed, and it has not been measured here.
					localParamsValue.Data.Data = row.AsPhysical;
					return localParamsValue;
				}
			}
			else	// optimization
			{
				return new SerializableParamData();
			}
		}

		/// <summary> The first four bytes of every clipboard payload this client writes. </summary>
		/// <remarks> Do not localize. Written raw, with no length prefix, so that a block of bytes left under the same
		/// clipboard format name by something else is rejected rather than misread. </remarks>
		private static readonly byte[] PayloadMagic = new byte[] { (byte)'D', (byte)'P', (byte)'H', (byte)'4' };

		/// <summary> The layout version the payload carries, so that a later change to the layout can say so rather than fail obscurely. </summary>
		private const int PayloadVersion = 1;

		/// <summary> Encodes param data as the self-describing block of bytes that crosses the clipboard. </summary>
		/// <remarks>
		/// <para>
		/// The layout: the four magic bytes; an int32 version; an int32 param count; then, per param, a length-prefixed
		/// UTF-8 name, the same for its type name, and one byte of modifier; then an int32 length of the row's physical
		/// bytes, -1 when the row carries none, and those bytes. <see cref="BinaryWriter"/>'s little-endian order and its
		/// own string prefixing are the format - two copies of the same client never disagree about either.
		/// </para>
		/// <para>
		/// A byte array rather than the object itself, because putting an object under a private clipboard format means
		/// BinaryFormatter and .NET 9 and later refuse it - silently, in the one way that matters here: SetData succeeds,
		/// the clipboard afterwards reports the format, and GetData hands back a NotSupportedException object, so the copy
		/// looks as if it worked and the paste fails. And a byte array rather than a string, because the row's physical
		/// bytes are already bytes and Base64 would cost a third more for nothing. Measured: a byte array under a private
		/// format still reads back after Clipboard.Flush(), so it is carried at the format level rather than held as a
		/// managed reference, which is what makes it survive the journey to another process.
		/// </para>
		/// </remarks>
		public static byte[] SerializableParamDataToBytes(SerializableParamData paramsValue)
		{
			using (MemoryStream stream = new MemoryStream())
			{
				// leaveOpen, so that the array is taken from a stream the writer has flushed but not closed.
				using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
				{
					writer.Write(PayloadMagic);
					writer.Write(PayloadVersion);
					int paramCount = paramsValue.Params != null ? paramsValue.Params.Length : 0;
					writer.Write(paramCount);
					for (int index = 0; index < paramCount; index++)
					{
						writer.Write(paramsValue.Params[index].Name);
						writer.Write(paramsValue.Params[index].TypeName);
						writer.Write((byte)paramsValue.Params[index].Modifier);
					}
					if (paramsValue.Data.Data == null)
						writer.Write(-1);
					else
					{
						writer.Write(paramsValue.Data.Data.Length);
						writer.Write(paramsValue.Data.Data);
					}
				}
				return stream.ToArray();
			}
		}

		/// <summary> Decodes a clipboard payload written by <see cref="SerializableParamDataToBytes"/>. </summary>
		/// <remarks>
		/// Throws a client exception for a block that is not one of ours, carries a version this client does not know, or
		/// ends part way through - one clear error rather than a half-decoded row. The length guards are what keeps a
		/// corrupt or forged block from asking for an allocation the block itself could not possibly describe, and from
		/// describing params the inverse conversion could not build.
		/// </remarks>
		public static SerializableParamData BytesToSerializableParamData(byte[] payload)
		{
			if ((payload == null) || (payload.Length < PayloadMagic.Length))
				throw new ClientException(ClientException.Codes.InvalidClipboardPayload);
			for (int index = 0; index < PayloadMagic.Length; index++)
				if (payload[index] != PayloadMagic[index])
					throw new ClientException(ClientException.Codes.InvalidClipboardPayload);

			SerializableParamData result = new SerializableParamData();
			try
			{
				using (MemoryStream stream = new MemoryStream(payload, false))
				using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
				{
					stream.Position = PayloadMagic.Length;
					if (reader.ReadInt32() != PayloadVersion)
						throw new ClientException(ClientException.Codes.InvalidClipboardPayload);

					int paramCount = reader.ReadInt32();
					// Each param costs at least three bytes - a length-prefixed empty name, the same for its type name and
					// one modifier byte - so a count beyond a third of what is left cannot be describing this block.
					if ((paramCount < 0) || (paramCount > ((payload.Length - stream.Position) / 3)))
						throw new ClientException(ClientException.Codes.InvalidClipboardPayload);
					result.Params = new SerializableParam[paramCount];
					for (int index = 0; index < paramCount; index++)
					{
						result.Params[index].Name = reader.ReadString();
						result.Params[index].TypeName = reader.ReadString();
						SerializableParamModifier modifier = (SerializableParamModifier)reader.ReadByte();
						if (modifier > SerializableParamModifier.Const)
							throw new ClientException(ClientException.Codes.InvalidClipboardPayload);
						result.Params[index].Modifier = modifier;
					}

					// -1 says the row carries no physical bytes, which only a payload carrying no params can mean: the inverse
					// conversion sets Row.AsPhysical from these bytes, and does so for any param count above zero.
					int dataLength = reader.ReadInt32();
					if ((dataLength < -1) || (dataLength > (payload.Length - stream.Position)) || ((dataLength < 0) && (paramCount > 0)))
						throw new ClientException(ClientException.Codes.InvalidClipboardPayload);
					if (dataLength >= 0)
						result.Data.Data = reader.ReadBytes(dataLength);
				}
			}
			// IOException is the block that ends part way through, EndOfStreamException being one; FormatException is what
			// BinaryReader raises for a malformed string length prefix. Both say the same thing about these bytes - they are
			// not a payload this client wrote - so both arrive as the one error rather than as the reader's own.
			catch (Exception exception) when ((exception is IOException) || (exception is FormatException))
			{
				throw new ClientException(ClientException.Codes.InvalidClipboardPayload, exception);
			}
			return result;
		}

		public static Modifier SerializableModifierToModifier(SerializableParamModifier serializableModifier)
		{
			switch (serializableModifier)
			{
				case SerializableParamModifier.In: return Modifier.In;
				case SerializableParamModifier.Out: return Modifier.Out;
				case SerializableParamModifier.Var: return Modifier.Var;
				case SerializableParamModifier.Const: return Modifier.Const;
				default: throw new ArgumentOutOfRangeException("ASerializableModifier");
			}
		}

		public static SerializableParamModifier ModifierToSerializableModifier(Modifier modifier)
		{
			switch (modifier)
			{
				case Modifier.In: return SerializableParamModifier.In;
				case Modifier.Out: return SerializableParamModifier.Out;
				case Modifier.Var: return SerializableParamModifier.Var;
				case Modifier.Const: return SerializableParamModifier.Const;
				default: throw new ArgumentOutOfRangeException("AModifier");
			}
		}
	}

	public enum SerializableParamModifier : byte { In, Var, Out, Const }

	[Serializable]
	public struct SerializableParam
	{
		public string Name;

		public string TypeName;

		public SerializableParamModifier Modifier;
	}

	/// <nodoc/>
	// NOTE: [Serializable] is no longer how this crosses the clipboard - DataParamSerializer encodes it as bytes, because
	// an object under a private clipboard format needs BinaryFormatter and .NET 9 and later refuse it. The attribute stays
	// because removing it from a public type buys nothing and an extension may serialize one of these itself; do not put
	// the object back on the clipboard.
	[Serializable]
	public struct SerializableParamData
	{
		public SerializableParam[] Params;

		public SerializableRowBody Data;
	}

	[Serializable]
	public struct SerializableRowBody
	{
		public byte[] Data;
	}
}
