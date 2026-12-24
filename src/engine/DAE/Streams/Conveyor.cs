/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
namespace Alphora.Dataphor.DAE.Streams
{
    using System;
    using System.IO;
	using System.Text;
    using System.Collections;

    using Alphora.Dataphor;
	using Alphora.Dataphor.BOP;
	using Alphora.Dataphor.DAE.Runtime.Data;
	using System.Runtime.Serialization;
	using Alphora.Dataphor.DAE.Contracts;
	
	/// <remarks>    
    /// A Conveyor provides host language access to the physical representation of Dataphor values stored in streams
    /// All Conveyors must descend from this base and provide a parameterless constructor: the class loader builds one
    /// with ClassLoader.CreateObject(classDefinition, null), which passes no arguments
    /// A Conveyor implements one of the two sets of methods below - the byte-buffer trio or the stream pair - and its
    /// IsStreaming must name the set it implements: every method a subclass does not override throws, so a flag that
    /// disagrees with the overrides throws from every call site that trusts it
    /// All reading and writing of Dataphor values in the host language should be done through these Conveyors, 
    /// although it is not strictly necessary to do so (physical access could occur in instruction implementations, but is not recommended)
    /// The intent of the Conveyor is to provide a single access point for host language access to Dataphor values.
    /// </remarks>
    public abstract class Conveyor : IConveyor
    {
		public Conveyor() {}

		/// <summary>Indicates whether this conveyor uses the streaming read/write methods, or the byte[] read/write and GetSize methods.</summary>
		public virtual bool IsStreaming { get { return false; } }

		/// <summary>Returns the size in bytes required to store the given value.</summary>		
		public virtual int GetSize(object tempValue)
		{
			throw new NotSupportedException();
		}

		/// <summary>Returns the native representation of the value stored in the buffer given by ABuffer, beginning at the offset given by offset.</summary>
		public virtual object Read(byte[] buffer, int offset)
		{
			throw new NotSupportedException();
		}
		
		/// <summary>Writes the physical representation of AValue into the buffer given by ABuffer beginning at the offset given by offset</summary>		
		public virtual void Write(object tempValue, byte[] buffer, int offset)
		{
			throw new NotSupportedException();
		}

		/// <summary>Returns the native representation of the value stored in the stream given by AStream.</summary>
		public virtual object Read(Stream stream)
		{
			throw new NotSupportedException();
		}
		
		/// <summary>Writes the physical representation of the value given by AValue into the stream given by AStream.</summary>
		public virtual void Write(object tempValue, Stream stream)
		{
			throw new NotSupportedException();
		}
    }
    
    public class BooleanConveyor : Conveyor
    {
		public BooleanConveyor() : base() {}
		
		public override int GetSize(object tempValue)
		{
			return (sizeof(bool));
		}

		public override object Read(byte[] buffer, int offset)
		{
			return buffer[offset] != 0;
		}

		public override void Write(object tempValue, byte[] buffer, int offset)
		{
			buffer[offset] = (byte)((bool)tempValue ? 1 : 0);
		}
    }
    
    public class ByteConveyor : Conveyor
    {
		public ByteConveyor() : base() {}
		
		public override int GetSize(object tempValue)
		{
			return (sizeof(byte));
		}

		public override object Read(byte[] buffer, int offset)
		{
			return buffer[offset];
		}

		public override void Write(object tempValue, byte[] buffer, int offset)
		{
			buffer[offset] = (byte)tempValue;
		}
    }
    
    public class Int16Conveyor : Conveyor
    {
		public Int16Conveyor() : base() {}
		
		public override int GetSize(object tempValue)
		{
			return (sizeof(short));
		}

		#if USE_UNSAFE
		
		public unsafe override object Read(byte[] ABuffer, int offset)
		{
			fixed (byte* LBufferPtr = &(ABuffer[offset]))
			{
				return *((short*)LBufferPtr);
			}
		}

		public unsafe override void Write(object AValue, byte[] ABuffer, int offset)
		{
			fixed (byte* LBufferPtr = &(ABuffer[offset]))
			{
				*((short*)LBufferPtr) = (short)AValue;
			}
		}
		
		#else
		
		public override object Read(byte[] buffer, int offset)
		{
			return ByteArrayUtility.ReadInt16(buffer, offset);
		}

		public override void Write(object tempValue, byte[] buffer, int offset)
		{
			ByteArrayUtility.WriteInt16(buffer, offset, (short)tempValue);
		}
		
		#endif		
    }
    
    public class Int32Conveyor : Conveyor
    {
		public Int32Conveyor() : base() {}
		
		public override int GetSize(object tempValue)
		{
			return (sizeof(int));
		}

		#if USE_UNSAFE
		
		public unsafe override object Read(byte[] ABuffer, int offset)
		{
			fixed (byte* LBufferPtr = &(ABuffer[offset]))
			{
				return *((int*)LBufferPtr);
			}
		}

		public unsafe override void Write(object AValue, byte[] ABuffer, int offset)
		{
			fixed (byte* LBufferPtr = &(ABuffer[offset]))
			{
				*((int*)LBufferPtr) = (int)AValue;
			}
		}
		
		#else

		public override object Read(byte[] buffer, int offset)
		{
			return ByteArrayUtility.ReadInt32(buffer, offset);
		}

		public override void Write(object tempValue, byte[] buffer, int offset)
		{
			ByteArrayUtility.WriteInt32(buffer, offset, (int)tempValue);
		}

		#endif
	}
    	
    public class Int64Conveyor : Conveyor
    {
		public Int64Conveyor() : base() {}
		
		public override int GetSize(object tempValue)
		{
			return (sizeof(long));
		}

		#if USE_UNSAFE
		
		public unsafe override object Read(byte[] ABuffer, int offset)
		{
			fixed (byte* LBufferPtr = &(ABuffer[offset]))
			{
				return *((long*)LBufferPtr);
			}
		}

		public unsafe override void Write(object AValue, byte[] ABuffer, int offset)
		{
			fixed (byte* LBufferPtr = &(ABuffer[offset]))
			{
				*((long*)LBufferPtr) = (long)AValue;
			}
		}
		
		#else

		public override object Read(byte[] buffer, int offset)
		{
			return ByteArrayUtility.ReadInt64(buffer, offset);
		}

		public override void Write(object tempValue, byte[] buffer, int offset)
		{
			ByteArrayUtility.WriteInt64(buffer, offset, (long)tempValue);
		}

		#endif
	}
    
    public class DecimalConveyor : Conveyor
    {
		public DecimalConveyor() : base() {}
		
		public override int GetSize(object tempValue)
		{
			return (sizeof(decimal));
		}

		#if USE_UNSAFE
		
		public unsafe override object Read(byte[] ABuffer, int offset)
		{
			fixed (byte* LBufferPtr = &(ABuffer[offset]))
			{
				return *((decimal*)LBufferPtr);
			}
		}

		public unsafe override void Write(object AValue, byte[] ABuffer, int offset)
		{
			fixed (byte* LBufferPtr = &(ABuffer[offset]))
			{
				*((decimal*)LBufferPtr) = (decimal)AValue;
			}
		}
		
		#else

		public override object Read(byte[] buffer, int offset)
		{
			return ByteArrayUtility.ReadDecimal(buffer, offset);
		}

		public override void Write(object tempValue, byte[] buffer, int offset)
		{
			ByteArrayUtility.WriteDecimal(buffer, offset, (decimal)tempValue);
		}

		#endif
	}
    
    public class StringConveyor : Conveyor
    {
		public StringConveyor() : base() {}
		
		public override int GetSize(object tempValue)
		{
			return sizeof(int) + (((string)tempValue).Length * 2); 
		}

		#if USE_UNSAFE
		
		public unsafe override object Read(byte[] ABuffer, int offset)
		{
			int LLength = 0;
			fixed (byte* LBufferPtr = &(ABuffer[offset]))
			{
				LLength = *((int*)LBufferPtr);				
			}
			
			if (LLength > 0)
			{
				fixed (byte* LBufferPtr = &(ABuffer[offset + sizeof(int)]))
				{
					return new String((char*)LBufferPtr, 0, LLength);
				}
			}

			return String.Empty;
		}

		public unsafe override void Write(object AValue, byte[] ABuffer, int offset)
		{
			string LString = (String)AValue;
			fixed (byte* LBufferPtr = &(ABuffer[offset]))
			{
				*((int*)LBufferPtr) = LString.Length;
			}
			
			if (LString.Length > 0)
			{
				fixed (byte* LBufferPtr = &(ABuffer[offset + sizeof(int)]))
				{
					char* LCurrentPtr = (char*)LBufferPtr;
					for (int LIndex = 0; LIndex < LString.Length; LIndex++)
					{
						*LCurrentPtr = LString[LIndex];
						LCurrentPtr++;
					}
				}
			}
		}
		
		#else

		public override object Read(byte[] buffer, int offset)
		{
			return ByteArrayUtility.ReadString(buffer, offset);
		}

		public override void Write(object tempValue, byte[] buffer, int offset)
		{
			ByteArrayUtility.WriteString(buffer, offset, (String)tempValue);
		}
		
		#endif
    }
    
    public class DateTimeConveyor : Conveyor
    {
		public DateTimeConveyor() : base() {}
		
		public override int GetSize(object tempValue)
		{
			return (sizeof(long));
		}

		#if USE_UNSAFE
		
		public unsafe override object Read(byte[] ABuffer, int offset)
		{
			fixed (byte* LBufferPtr = &(ABuffer[offset]))
			{
				return new DateTime(*((long*)LBufferPtr));
			}
		}

		public unsafe override void Write(object AValue, byte[] ABuffer, int offset)
		{
			fixed (byte* LBufferPtr = &(ABuffer[offset]))
			{
				*((long*)LBufferPtr) = ((DateTime)AValue).Ticks;
			}
		}
	
		#else
		
		public override object Read(byte[] buffer, int offset)
		{
			return new DateTime(ByteArrayUtility.ReadInt64(buffer, offset));
		}

		public override void Write(object tempValue, byte[] buffer, int offset)
		{
			ByteArrayUtility.WriteInt64(buffer, offset, ((DateTime)tempValue).Ticks);
		}

		#endif		
    }
    
    public class TimeSpanConveyor : Conveyor
    {
		public TimeSpanConveyor() : base() {}
		
		public override int GetSize(object tempValue)
		{
			return sizeof(long);
		}

		#if USE_UNSAFE
		
		public unsafe override object Read(byte[] ABuffer, int offset)
		{
			fixed (byte* LBufferPtr = &(ABuffer[offset]))
			{
				return new TimeSpan(*((long*)LBufferPtr));
			}
		}

		public unsafe override void Write(object AValue, byte[] ABuffer, int offset)
		{
			fixed (byte* LBufferPtr = &(ABuffer[offset]))
			{
				*((long*)LBufferPtr) = ((TimeSpan)AValue).Ticks;
			}
		}

		#else

		public override object Read(byte[] buffer, int offset)
		{
			return new TimeSpan(ByteArrayUtility.ReadInt64(buffer, offset));
		}

		public override void Write(object tempValue, byte[] buffer, int offset)
		{
			ByteArrayUtility.WriteInt64(buffer, offset, ((TimeSpan)tempValue).Ticks);
		}

		#endif
	}
    
    public class GuidConveyor : Conveyor
    {
		public GuidConveyor() : base() {}
		
		public override int GetSize(object tempValue)
		{
			return 16;
		}

		#if USE_UNSAFE
		
		public unsafe override object Read(byte[] ABuffer, int offset)
		{
			fixed (byte* LBufferPtr = &(ABuffer[offset]))
			{
				return *((Guid*)LBufferPtr);
			}
		}

		public unsafe override void Write(object AValue, byte[] ABuffer, int offset)
		{
			fixed (byte* LBufferPtr = &(ABuffer[offset]))
			{
				*((Guid*)LBufferPtr) = (Guid)AValue;
			}
		}

		#else

		public override object Read(byte[] buffer, int offset)
		{
			return ByteArrayUtility.ReadGuid(buffer, offset);
		}

		public override void Write(object tempValue, byte[] buffer, int offset)
		{
			ByteArrayUtility.WriteGuid(buffer, offset, (Guid)tempValue);
		}

		#endif
    }
    
	public class BOPObjectConveyor : Conveyor
	{
		public BOPObjectConveyor() : base() {}
		
		public override bool IsStreaming { get { return true; } }
		
		private Serializer _serializer = new Serializer();
		private Deserializer _deserializer = new Deserializer();
		
		public override object Read(Stream stream)
		{
			// NOTE: the deserializer collects what it could not read in Deserializer.Errors and this discards the list, so a
			// half-read value comes back with members missing and no complaint. Dormant: the three D4 types left on this
			// conveyor - System.LibraryReference, System.FileReference and System.LibraryDescriptor, declared in
			// SystemCatalog.d4 over the host classes Schema.LibraryReference, Schema.FileReference and Schema.Library -
			// each round trip with that list empty. If a fourth type is declared with it, or one of these three gains a
			// read-only or nested-immutable member, raise what the list holds rather than returning the partial value.
			return _deserializer.Deserialize(stream, null);
		}
		
		public override void Write(object tempValue, Stream stream)
		{
			_serializer.Serialize(stream, tempValue);
		}
	}

	/// <summary>Conveys a System.Error value - a .NET exception - as the DataphorFault the network layer already uses for one.</summary>
	/// <remarks>
	/// BOP, which this type was declared with until 4.0, cannot represent an exception: Exception.Message and
	/// Exception.InnerException are read-only, so BOP publishes neither, and DataphorException has no parameterless
	/// constructor for the deserializer to call - so every client that read a System.Error value got a BOPException
	/// instead of the value, and an exception type that does have one came back with a fabricated message.
	/// 
	/// DataphorFault carries what an error value's D4 representation exposes - severity, code, message and the inner
	/// error, recursively - plus the details, server context and located-exception extras, which is exactly the
	/// information a raised error already crosses the wire as. So a client's view of an error value and of a raised
	/// error are now the same thing. A fault is larger than BOP's XML (measured 946 bytes for a two-level error against
	/// BOP's ~200). Like the wire path, it carries a server-side stack trace in ServerContext only for a level that was
	/// copied into a DataphorException, as a foreign one is; a level that was one already usually has none.
	/// 
	/// A foreign exception type does not survive as itself: ExceptionToFault wraps anything that is not a
	/// DataphorException in one, keeping its message and taking code 500000 (ApplicationError) and severity
	/// Application - which is what the D4 accessors report for such a value anyway, and what the wire path has always
	/// done with a raised one. One thing that wrap loses: the constructor it uses does not carry the inner exception, so
	/// a value whose *outermost* exception is foreign arrives with no cause below its message. That is the fault
	/// utility's behaviour on the raised-error path as well and is filed separately
	/// (bug-an-errors-underlying-cause-is-lost-reaching-a-client); a foreign exception one level down, which is the
	/// ordinary caught-host-error shape, is described correctly.
	/// </remarks>
	public class ErrorConveyor : Conveyor
	{
		public ErrorConveyor() : base() {}
		
		public override bool IsStreaming { get { return true; } }
		
		// One per conveyor instance, as BOPObjectConveyor's serializers are: a ValueManager builds one conveyor per
		// scalar type and caches it for the life of its process, so a conveyor's fields are that process's own.
		private DataContractSerializer _serializer = new DataContractSerializer(typeof(DataphorFault));
		
		public override object Read(Stream stream)
		{
			// NOTE: this requires the stream to end with the value, and is one of the conveyors the note on
			// ScalarValue.ReadFromPhysical warns about. DataContractSerializer reads one node past the root element's end
			// (ClassDataContract.ReadXmlValue calls ReadEndElement, which calls Read), so bytes after the fault are parsed
			// and fail with "The data at the root level is invalid." - measured 2026-11-30 against a padded buffer. Every
			// caller today ends the buffer here: RowValue and ListValue bound their stream to the value's own length, and
			// the scalar callers write one value and nothing else. Bound the stream if a caller appears that does not.
			return DataphorFaultUtility.FaultToException((DataphorFault)_serializer.ReadObject(stream));
		}
		
		public override void Write(object tempValue, Stream stream)
		{
			// The cast is the whole guard: a System.Error value is an Exception by construction - every node in SystemNodes
			// that builds or alters one builds an Exception - so a value that is not fails here, naming both types, rather
			// than as a serializer complaint about an unexpected object.
			_serializer.WriteObject(stream, DataphorFaultUtility.ExceptionToFault((Exception)tempValue));
		}
	}

	public class BinaryConveyor : Conveyor
	{
		public override bool IsStreaming { get { return true; } }
		
		public override object Read(Stream stream)
		{
			byte[] data = new byte[stream.Length];
			stream.Read(data, 0, (int)stream.Length);
			return data;
		}
		
		public override void Write(object tempValue, Stream stream)
		{
			byte[] localTempValue = (byte[])tempValue;
			stream.Write(localTempValue, 0, localTempValue.Length);
		}
	}
}

