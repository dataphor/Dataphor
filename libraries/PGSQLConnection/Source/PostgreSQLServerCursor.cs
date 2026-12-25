/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Data;

namespace Alphora.Dataphor.DAE.Connection.PGSQL
{
	/// <summary>Reads a query through a cursor on the server, a batch of rows at a time.</summary>
	/// <remarks>
	/// A search or a page of a browse reads a few rows and closes, and then costs one small batch. The batches grow so that a result read
	/// to its end does not cost a trip to the server for every few rows.
	/// </remarks>
	public class PostgreSQLServerCursor : DotNetCursor
	{
		internal const int FirstFetchCount = 20;
		private const int MaximumFetchCount = 10000;

		public PostgreSQLServerCursor(PostgreSQLCommand command, IDataReader cursor) : base(command, cursor) { }

		private int _fetchCount = FirstFetchCount;
		private int _rowsRead;	// from the current batch

		protected override bool InternalNext()
		{
			// A batch that came back short was the last
			if (!_cursor.Read() && ((_rowsRead < _fetchCount) || !FetchNextBatch()))
				return false;

			_rowsRead++;
			return true;
		}

		/// <returns>Whether the batch has a row, which the cursor is then on.</returns>
		private bool FetchNextBatch()
		{
			// Let go of first: the driver hands the same reader object out again for the next statement
			IDataReader reader = _cursor;
			_cursor = null;
			_record = null;
			reader.Dispose();

			_rowsRead = 0;
			_fetchCount = Math.Min(_fetchCount * 2, MaximumFetchCount);
			_cursor = ((PostgreSQLCommand)_command).FetchFromServerCursor(_fetchCount);
			_record = _cursor;
			return _cursor.Read();
		}
	}
}
