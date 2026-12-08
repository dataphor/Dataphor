/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
#define NILPROPOGATION

using System;
using System.IO;

using Alphora.Dataphor.DAE;
using Alphora.Dataphor.DAE.Server;
using Alphora.Dataphor.DAE.Streams;
using Alphora.Dataphor.DAE.Language;
using Alphora.Dataphor.DAE.Language.D4;
using Alphora.Dataphor.DAE.Runtime;
using Alphora.Dataphor.DAE.Runtime.Data;
using Alphora.Dataphor.DAE.Runtime.Instructions;
using Alphora.Dataphor.DAE.Device.Catalog;
using Schema = Alphora.Dataphor.DAE.Schema;

namespace Alphora.Dataphor.DAE.Runtime.Instructions
{
	// operator Length(const ABinary : Binary) : Long
	public class BinaryLengthNode : UnaryInstructionNode
	{
		public override object InternalExecute(Program program, object argument1)
		{
			#if NILPROPOGATION
			if (argument1 == null)
				return null;
			#endif

			if (argument1 is byte[])
				return (long)((byte[])argument1).Length;
			if (argument1 is StreamID)
			{
				Stream stream = program.StreamManager.Open((StreamID)argument1, LockMode.Exclusive);
				try
				{
					return stream.Length;
				}
				finally
				{
					stream.Close();
				}
			}
			
			IScalar scalar = (IScalar)DataValue.FromNative(program.ValueManager, Nodes[0].DataType, argument1);
			if (scalar.IsNative)
				return scalar.AsByteArray.Length;
			else
			{
				Stream stream = scalar.OpenStream();
				try
				{
					return stream.Length;
				}
				finally
				{
					stream.Close();
				}
			}
		}
	}

	/// <remarks> operator iEqual(Binary, Binary) : Boolean; </remarks>
	public class BinaryEqualNode : BinaryInstructionNode
	{
		public override object InternalExecute(Program program, object argument1, object argument2)
		{
			#if NILPROPOGATION
			if (argument1 == null || argument2 == null)
				return null;
			else
			#endif
			{
				if ((argument1 is byte[]) && (argument2 is byte[]))
				{
					byte[] leftByteArray = (byte[])argument1;
					byte[] rightByteArray = (byte[])argument2;
					
					if (leftByteArray.Length != rightByteArray.Length)
						return false;
						
					for (int index = 0; index < leftByteArray.Length; index++)
						if (leftByteArray[index] != rightByteArray[index])
							return false;
						
					return true;
				}
				
				Stream leftStream = null;
				Stream rightStream = null;
				
				if (argument1 is StreamID)
					leftStream = program.StreamManager.Open((StreamID)argument1, LockMode.Exclusive);
				else
					leftStream = ((IScalar)DataValue.FromNative(program.ValueManager, Nodes[0].DataType, argument1)).OpenStream();
				try
				{
					if (argument2 is StreamID)
						rightStream = program.StreamManager.Open((StreamID)argument2, LockMode.Exclusive);
					else
						rightStream = ((IScalar)DataValue.FromNative(program.ValueManager, Nodes[0].DataType, argument2)).OpenStream();
					try
					{
						#if USESTREAMLENGTHWHENCOMPARINGSTREAMS
						bool equal = leftStream.Length == rightStream.Length; // TODO: Will this force a full read of the stream
						#else
						bool equal = true;
						#endif
						int leftByte;
						int rightByte;
						while (equal)
						{
							leftByte = leftStream.ReadByte();
							rightByte = rightStream.ReadByte();
							
							if (leftByte != rightByte)
							{
								equal = false;
								break;
							}
							
							if (leftByte == -1)
								break;
						}
						
						return equal;
					}
					finally
					{
						rightStream.Close();
					}
				}
				finally
				{
					leftStream.Close();
				}	
			}
		}
	}

	/// <remarks>
	///	operator iCompare(Binary, Binary) : Integer;
	///	operator iCompare(Graphic, Graphic) : Integer;
	/// </remarks>
	/// <remarks>
	///	The ordering is unsigned bytewise with a shorter prefix first. That is not a choice made here: it is what
	///	SQL Server's varbinary and PostgreSQL's bytea order by, what the SQL Server device's own binary type has
	///	always used (MSSQLMSSQLBinaryCompareNode), and - the constraint that matters most - it agrees with
	///	BinaryEqualNode, because the compiler infers a key from every column that has an iCompare and the key check
	///	is made with iEqual, so a pair iCompare called 0 and iEqual called unequal would make a table that could
	///	hold a row it then could not find.
	/// </remarks>
	public class BinaryCompareNode : BinaryInstructionNode
	{
		/// <summary>Orders two binary values, each a byte array, a stream identifier or a non-native scalar.</summary>
		/// <remarks>
		///	The five nodes below call this rather than walking the bytes themselves. The two shapes a value arrives
		///	in are the ones BinaryEqualNode handles: a byte array for a value held inline, and a stream for one the
		///	stream manager owns. Stream.ReadByte answers -1 past the end of the shorter value, which compares below
		///	any byte, so a prefix orders before what it is a prefix of; the byte-array path's closing length
		///	comparison is that same rule written out.
		/// </remarks>
		public static int Compare(Program program, Schema.IDataType dataType, object leftValue, object rightValue)
		{
			if ((leftValue is byte[]) && (rightValue is byte[]))
			{
				byte[] leftByteArray = (byte[])leftValue;
				byte[] rightByteArray = (byte[])rightValue;

				int commonLength = Math.Min(leftByteArray.Length, rightByteArray.Length);
				for (int index = 0; index < commonLength; index++)
					if (leftByteArray[index] != rightByteArray[index])
						return leftByteArray[index] > rightByteArray[index] ? 1 : -1;

				if (leftByteArray.Length == rightByteArray.Length)
					return 0;
				return leftByteArray.Length > rightByteArray.Length ? 1 : -1;
			}

			Stream leftStream;
			if (leftValue is StreamID)
				leftStream = program.StreamManager.Open((StreamID)leftValue, LockMode.Exclusive);
			else
				leftStream = ((IScalar)DataValue.FromNative(program.ValueManager, dataType, leftValue)).OpenStream();
			try
			{
				Stream rightStream;
				if (rightValue is StreamID)
					rightStream = program.StreamManager.Open((StreamID)rightValue, LockMode.Exclusive);
				else
					rightStream = ((IScalar)DataValue.FromNative(program.ValueManager, dataType, rightValue)).OpenStream();
				try
				{
					while (true)
					{
						int leftByte = leftStream.ReadByte();
						int rightByte = rightStream.ReadByte();

						if (leftByte != rightByte)
							return leftByte > rightByte ? 1 : -1;

						if (leftByte == -1)
							return 0;
					}
				}
				finally
				{
					rightStream.Close();
				}
			}
			finally
			{
				leftStream.Close();
			}
		}

		public override object InternalExecute(Program program, object argument1, object argument2)
		{
			#if NILPROPOGATION
			if (argument1 == null || argument2 == null)
				return null;
			#endif

			return Compare(program, Nodes[0].DataType, argument1, argument2);
		}
	}

	/// <remarks> operator iNotEqual(Binary, Binary) : Boolean; operator iNotEqual(Graphic, Graphic) : Boolean; </remarks>
	public class BinaryNotEqualNode : BinaryInstructionNode
	{
		public override object InternalExecute(Program program, object argument1, object argument2)
		{
			#if NILPROPOGATION
			if (argument1 == null || argument2 == null)
				return null;
			#endif

			return BinaryCompareNode.Compare(program, Nodes[0].DataType, argument1, argument2) != 0;
		}
	}

	/// <remarks> operator iLess(Binary, Binary) : Boolean; operator iLess(Graphic, Graphic) : Boolean; </remarks>
	public class BinaryLessNode : BinaryInstructionNode
	{
		public override object InternalExecute(Program program, object argument1, object argument2)
		{
			#if NILPROPOGATION
			if (argument1 == null || argument2 == null)
				return null;
			#endif

			return BinaryCompareNode.Compare(program, Nodes[0].DataType, argument1, argument2) < 0;
		}
	}

	/// <remarks> operator iInclusiveLess(Binary, Binary) : Boolean; operator iInclusiveLess(Graphic, Graphic) : Boolean; </remarks>
	public class BinaryInclusiveLessNode : BinaryInstructionNode
	{
		public override object InternalExecute(Program program, object argument1, object argument2)
		{
			#if NILPROPOGATION
			if (argument1 == null || argument2 == null)
				return null;
			#endif

			return BinaryCompareNode.Compare(program, Nodes[0].DataType, argument1, argument2) <= 0;
		}
	}

	/// <remarks> operator iGreater(Binary, Binary) : Boolean; operator iGreater(Graphic, Graphic) : Boolean; </remarks>
	public class BinaryGreaterNode : BinaryInstructionNode
	{
		public override object InternalExecute(Program program, object argument1, object argument2)
		{
			#if NILPROPOGATION
			if (argument1 == null || argument2 == null)
				return null;
			#endif

			return BinaryCompareNode.Compare(program, Nodes[0].DataType, argument1, argument2) > 0;
		}
	}

	/// <remarks> operator iInclusiveGreater(Binary, Binary) : Boolean; operator iInclusiveGreater(Graphic, Graphic) : Boolean; </remarks>
	public class BinaryInclusiveGreaterNode : BinaryInstructionNode
	{
		public override object InternalExecute(Program program, object argument1, object argument2)
		{
			#if NILPROPOGATION
			if (argument1 == null || argument2 == null)
				return null;
			#endif

			return BinaryCompareNode.Compare(program, Nodes[0].DataType, argument1, argument2) >= 0;
		}
	}

	/// <remarks> operator ToBase64String(AGraphic : Graphic) : string </remarks>
	/// <remarks> operator ToBase64String(ABinary : Binary) : string </remarks>
	public class BinaryToBase64StringNode : UnaryInstructionNode
	{
		public override object InternalExecute(Program program, object argument1)
		{
			#if NILPROPOGATION
			if (argument1 == null)
				return null;
			#endif

			if (argument1 is byte[])
				return Convert.ToBase64String(((byte[])argument1));
			if (argument1 is StreamID)
			{
				Stream stream = program.StreamManager.Open((StreamID)argument1, LockMode.Exclusive);				 				
				try
				{
					byte[] buffer = new byte[stream.Length];
					stream.Read(buffer, 0, (int)stream.Length);
					return Convert.ToBase64String(buffer);
				}
				finally
				{
					stream.Close();
				}
			}

			IScalar scalar = (IScalar)DataValue.FromNative(program.ValueManager, Nodes[0].DataType, argument1);
			if (scalar.IsNative)
				return scalar.AsBase64String;
			else
			{
				Stream stream = scalar.OpenStream();
				try
				{
					byte[] buffer = new byte[stream.Length];
					stream.Read(buffer, 0, (int)stream.Length);
					return Convert.ToBase64String(buffer);
				}
				finally
				{
					stream.Close();
				}
			}
		}
	}
}


