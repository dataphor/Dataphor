/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Data;

namespace Alphora.Dataphor.DAE.Connection
{
	/// <summary>
	/// The cursor of the SQL Server connection class: a DotNetCursor that reads a geography or geometry column as the bytes
	/// SQL Server stores for the value, and describes it as byte[].
	/// </summary>
	/// <remarks>
	/// Microsoft.Data.SqlClient can turn such a column into an object only through the Microsoft.SqlServer.Types assembly,
	/// which Dataphor does not ship: without it GetValue throws FileNotFoundException - for a null value too - and
	/// GetFieldType answers null. The rule lives here rather than in DotNetCursor because that class is also the cursor of the
	/// PostgreSQL and ODBC connections, and Npgsql names a PostGIS column's type plain "geometry".
	/// </remarks>
	public class MSSQLCursor : DotNetCursor
	{
		public MSSQLCursor(MSSQLCommand command, IDataReader cursor) : base(command, cursor) { }

		/// <summary> One flag per field of the reader, by ordinal, set where that column is read as bytes. </summary>
		/// <remarks>
		/// Worked out once, from the first reader this cursor is asked about, because the value read is on the path of every
		/// column of every row and GetDataTypeName builds a string. MSSQLServerCursor replaces the reader on every fetch of its
		/// server cursor, and the flags of the first reader still hold for those: every fetch returns the columns of the same
		/// statement.
		/// </remarks>
		private bool[] _readAsBytes;

		private bool IsReadAsBytes(int index)
		{
			if (_readAsBytes == null)
			{
				bool[] readAsBytes = new bool[_record.FieldCount];
				for (int fieldIndex = 0; fieldIndex < readAsBytes.Length; fieldIndex++)
					readAsBytes[fieldIndex] = IsReadAsBytesTypeName(_record.GetDataTypeName(fieldIndex));
				_readAsBytes = readAsBytes;
			}
			return _readAsBytes[index];
		}

		// NOTE: hierarchyid is the third type SQL Server implements in .NET and GetValue fails on it the same way, but it is
		// deliberately not read as bytes: it has an ordering and a comparison of its own that opaque bytes would lose, so it
		// wants a type designed for it. Until one is, a pass-through query over a hierarchyid column still fails; the query
		// can say cast(col as varbinary(max)) or col.ToString() instead.
		private static bool IsReadAsBytesTypeName(string dataTypeName)
		{
			// The name of a type SQL Server implements in .NET is three-part with the database's name first
			// (tempdb.sys.geography), so the type is what follows the last dot.
			string typeName = dataTypeName.Substring(dataTypeName.LastIndexOf('.') + 1);
			return
				String.Equals(typeName, "geography", StringComparison.OrdinalIgnoreCase)
					|| String.Equals(typeName, "geometry", StringComparison.OrdinalIgnoreCase);
		}

		protected override object InternalGetColumnValue(int index)
		{
			if (!IsReadAsBytes(index))
				return base.InternalGetColumnValue(index);

			// DBNull rather than null because it is what GetValue answers for a null of any other type.
			if (_record.IsDBNull(index))
				return DBNull.Value;

			long length = _record.GetBytes(index, 0, null, 0, 0);
			if (length > Int32.MaxValue)
				throw new ConnectionException(ConnectionException.Codes.DeferredOverflow);

			byte[] data = new byte[(int)length];
			_record.GetBytes(index, 0, data, 0, data.Length);
			return data;
		}

		protected override Type GetColumnFieldType(int index)
		{
			return IsReadAsBytes(index) ? typeof(byte[]) : base.GetColumnFieldType(index);
		}
	}
}
