/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Data;

namespace Alphora.Dataphor.DAE.Connection
{
	public class MSSQLServerCursor : MSSQLCursor
	{
		public MSSQLServerCursor(MSSQLCommand command, IDataReader cursor) : base(command, cursor) { }

		// base.Dispose runs in a finally because it is what detaches this cursor from its command and from the
		// connection (SQLCursor.Dispose), and a teardown that raises used to skip it: the connection was then left
		// believing it was still reading this cursor, which is enough to refuse the next command opened on it with
		// ConnectionBusy unless the connection string turned on multiple active result sets
		// (bug-a-failed-device-query-breaks-the-next-statement).
		protected override void Dispose(bool disposing)
		{
			try
			{
				if (_cursor != null)
				{
					// If most recent open or fetch indicates EOF, then the server cursor is already closed.  In order to determine this, 
					//  however, we must get the result param which can only be obtained after closing the current reader.  Additionally,
					//  if the current reader is from the open, we must fetch the server cursor handle so that we have a handle to close.
					CloseAndProcessFetchResult(false);

					if (!_eOF)
					{
						// The most recent open or fetch did not indicate EOF, so the server cursor remains open.  Use "our" connection 
						//  to close the server cursor now that the latest reader is closed.
						if (_cursorHandle != 0)
						{
							((MSSQLCommand)_command).CloseServerCursor(_cursorHandle);
							_cursorHandle = 0;
						}
					}
				}
			}
			finally
			{
				base.Dispose(disposing);
			}
		}

		private int _cursorHandle;
		private bool _eOF;	// Indicates that the end of the current fetch cursor is know to be the end of the entire dataset

		protected override bool InternalNext()
		{
			bool gotRow = _cursor.Read();
			if (!gotRow)
			{
				// Either we are at the end of the data set or we are just at the end of the current fetch buffer.  We must close the
				//  current reader so that we can get the output params and determine the server cursor handle and the EOF flag.
				CloseAndProcessFetchResult(true);

				// The EOF flag has been updated, so we can tell whether or not to proceed with a fetch
				if (!_eOF)
				{
					_cursor = ((MSSQLCommand)_command).FetchServerCursor(_cursorHandle);
					_record = (IDataRecord)_cursor;

					// Attempt to read the first row
					gotRow = _cursor.Read();
				}
			}
			return gotRow;
		}

		/// <summary> Closes the current reader and examines the EOF and server cursor handle output parameters. </summary>
		/// <param name="reportARefusedFetch">
		/// Whether a return code that is neither "there is more" nor "that was the end" is raised. True while reading, where
		/// such a code is the only sign that the fetch did not work. False while tearing the cursor down, where the fetch that
		/// was refused has already raised the server's own error: a second error raised from here belongs to no statement in
		/// particular - the teardown runs under whatever statement needed this connection next - and destroying that statement
		/// is what it did (bug-a-failed-device-query-breaks-the-next-statement).
		/// </param>
		private void CloseAndProcessFetchResult(bool reportARefusedFetch)
		{
			if (_cursor != null)
			{
				_cursor.Dispose();
				_cursor = null;
			}

			// Indicate to the command that now is the time to read any output (user) parameters
			MSSQLCommand command = (MSSQLCommand)_command;
			command.ParametersAreAvailable();	

			// Determine if there are additional fetches to do, or if this is it
			if (command.ContainsParameter("@retval"))
			{
				object returnCode = command.GetParameterValue("@retval");
				switch (returnCode)
				{
					case 16: _eOF = true; break;
					case 0: _eOF = false; break;
					// A batch the server aborted returns no output parameters, and leaves no server cursor to close. While reading, a
					// missing code is a refused fetch like any other: taking it for the end would shorten the result in silence.
					case null or DBNull when !reportARefusedFetch: _eOF = true; break;
					// The return code is in the message because an error that says only "Unable to open cursor." names nothing a
					// reader can act on: it cost the device-coverage corpus 125 verdicts of its own.
					default:
						if (reportARefusedFetch)
							throw new ConnectionException(ConnectionException.Codes.UnableToOpenCursor, returnCode ?? "nothing");
						break;
				}
			}
			
			// If we have not yet obtained the cursor, retrieve it (should only happen after reading the row of the open cursor call).
			if ((_cursorHandle == 0) && command.ContainsParameter("@cursor") && (command.GetParameterValue("@cursor") is int cursorHandle))
				_cursorHandle = cursorHandle;
		}

/*
		TODO: Implement cursor updates?

		protected override void InternalInsert(string[] ANames, object[] AValues)
		{
		}

		protected override void InternalUpdate(string[] ANames, object[] AValues)
		{
		}

		protected override void InternalDelete()
		{
		}
*/
	}

	public enum SQLServerCursorScrollOptions : int
	{
		Keyset = 0x0001,
		Dynamic = 0x0002,
		ForwardOnly = 0x0004,
		Static = 0x0008,
		FastForward = 0x0010,
		Parameterized = 0x1000,
		AutoFetch = 0x2000,
		AutoClose = 0x4000,
		CheckAcceptable = 0x8000,
		KeysetAcceptable = 0x10000,
		DynamicAcceptable = 0x20000,
		ForwardOnlyAcceptable = 0x40000,
		StaticAcceptable = 0x80000,
		FastForwardAcceptable = 0x100000
	}

	public enum SQLServerCursorConcurrencyOptions : int
	{
		ReadOnly = 0x0001,
		ScrollLocks = 0x0002,
		OptimisticTimeStamps = 0x0004,
		OptimisticValues = 0x0008,
		OpenOnAnySQL = 0x2000,
		OpenKeysetInPlace = 0x4000,
		ReadOnlyAcceptable = 0x10000,
		LocksAcceptable = 0x20000,
		OptimisticAcceptable = 0x40000
	}
}
