/*
	Dataphor
	© Copyright 2000-2010 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>Deleting the last or the first row of a browse cursor, recovering from the crack it leaves, and leaving a cursor open at the end of a process.</summary>
	/// <remarks>
	/// The same two cases, against the same expressions and with the same assertions, were also in
	/// tests/DAE.Client.Tests/CLI/CLITest.cs, over a connection to a server in another program. That project was deleted
	/// (test-client-server-cursors) and these were not duplicated: what they establish is cursor-at-boundary behaviour, not
	/// wire behaviour, and in process is the lowest layer that shows it. The one case of that project worth having over the
	/// wire - a cursor over more rows than the client buffers at a time - is
	/// <see cref="OutOfProcessProtocolTest.ACursorCrossesFetchBatchesAndChangesThroughItself"/>.
	/// </remarks>
	[TestFixture]
	public class CursorTest : InProcessTestFixture
	{
		[Test]
		public void TestDeleteAtEOF()
		{
			ExecuteScript("create table TestDeleteAtEOF { ID : Integer, Name : String, key { ID } };");
			ExecuteScript("insert row { 1 ID, 'Joe' Name } into TestDeleteAtEOF;");
			ExecuteScript("insert row { 2 ID, 'John' Name } into TestDeleteAtEOF;");
			
			IServerCursor LCursor = Process.OpenCursor("select TestDeleteAtEOF browse by { ID } capabilities { navigable, backwardsnavigable, bookmarkable, searchable, updateable } isolation browse", null);
			try
			{
				var LRow = LCursor.Plan.RequestRow();
				try
				{
					LCursor.Next();
					LCursor.Next();
					LCursor.Delete();
					if (LCursor.EOF() && !LCursor.Prior())
						throw new Exception("Delete At EOF Failed");
				}
				finally
				{
					LCursor.Plan.ReleaseRow(LRow);
				}
			}
			finally
			{
				Process.CloseCursor(LCursor);
			}
		}

		[Test]
		public void TestDeleteAtBOF()
		{
			ExecuteScript("create table TestDeleteAtBOF { ID : Integer, Name : String, key { ID } };");
			ExecuteScript("insert row { 1 ID, 'Joe' Name } into TestDeleteAtBOF;");
			ExecuteScript("insert row { 2 ID, 'John' Name } into TestDeleteAtBOF;");
			
			IServerCursor LCursor = Process.OpenCursor("select TestDeleteAtBOF browse by { ID } capabilities { navigable, backwardsnavigable, bookmarkable, searchable, updateable } isolation browse", null);
			try
			{
				var LRow = LCursor.Plan.RequestRow();
				try
				{
					LCursor.Last();
					LCursor.Prior();
					LCursor.Prior();
					LCursor.Delete();
					if (LCursor.BOF() && !LCursor.Next())
						throw new Exception("Delete At BOF Failed");
				}
				finally
				{
					LCursor.Plan.ReleaseRow(LRow);
				}
			}
			finally
			{
				Process.CloseCursor(LCursor);
			}
		}

		/// <summary>
		/// A script that opens a D4 cursor and never closes it. The cursor belongs to the session's cursor manager,
		/// which the session disposes after its processes, so the cursor used to be disposed with the process that
		/// opened it already torn down - and a cursor holds a copy of that process's stack values, which it releases
		/// through that process's managers, so releasing them there dereferenced the process's nulled session. The
		/// process now closes its own cursors while it is still usable
		/// (bug-a-cursor-copies-the-stack-and-never-gives-it-back).
		/// </summary>
		/// <remarks>
		/// The assertion is the fixture's teardown, which stops the process and disconnects the session: an exception
		/// from either fails the test. The body asserts nothing itself, and the Binary is what gives the cursor's
		/// snapshot a value to release.
		/// </remarks>
		[Test]
		public void ACursorLeftOpenAtTheEndOfAProcessDoesNotFailTheTeardown()
		{
			ExecuteScript
			(
				@"
					begin
						var LB : Binary := Binary('00FF');
						var LC : cursor(table { ID : Integer }) := cursor(table { row { 1 ID } });
					end;
				"
			);
		}

		/// <summary>
		/// A browse leaves out the rows with no value in a column of its order that is not told to include nils, and goes on
		/// leaving them out after a search by the first of the order's columns, which is how a grid's incremental search finds a row.
		/// </summary>
		[Test]
		public void ASearchByPartOfABrowsesOrderLeavesOutTheSameNils()
		{
			ExecuteScript
			(
				@"
					create table TestPartialSearch { G : Integer, S : String { nil }, V : Integer, key { G, S } };
					insert table
					{
						row { 1 G, 'a' S, 1 V }, row { 1 G, nil as String S, 2 V },
						row { 2 G, nil as String S, 3 V }, row { 2 G, 'b' S, 4 V },
						row { 3 G, nil as String S, 5 V }, row { 3 G, 'c' S, 6 V }
					} into TestPartialSearch;
					begin
						var LC : cursor(typeof(TestPartialSearch)) :=
							cursor(TestPartialSearch browse by { G, S } capabilities { navigable, backwardsnavigable, bookmarkable, searchable });
						var LFound : String := '';
						LC.FindNearest(row { 2 G });
						while not LC.EOF() do
						begin
							LFound := LFound + LC.Select().V.ToString();
							LC.Next();
						end;
						LC.Close();
						if LFound <> '46' then
							raise Error('The search found ' + LFound);
					end;
				"
			);
		}

		/// <summary>
		/// A search lands on the same row wherever the cursor stood before it. The key searched for falls between two of the
		/// tree's data nodes (100 rows fill one, which then splits after the 50th), so the search steps from one node to the next.
		/// </summary>
		[Test]
		public void ASearchLandsOnTheSameRowFromEitherEnd()
		{
			ExecuteScript
			(
				@"
					create table TestSearchFromAnEnd { ID : Integer, key { ID }, order { ID desc } };
					begin
						for var LI : Integer := 1 to 150 do
							insert row { LI * 10 ID } into TestSearchFromAnEnd;
						var LFound : String := '';
						var LUp : cursor(typeof(TestSearchFromAnEnd)) :=
							cursor(TestSearchFromAnEnd order by { ID } capabilities { navigable, backwardsnavigable, searchable });
						LUp.FindNearest(row { 505 ID });
						LFound := LFound + LUp.Select().ID.ToString() + ' ';
						LUp.Last();
						LUp.FindNearest(row { 505 ID });
						LFound := LFound + LUp.Select().ID.ToString() + ' ';
						LUp.Close();
						var LDown : cursor(typeof(TestSearchFromAnEnd)) :=
							cursor(TestSearchFromAnEnd order by { ID desc } capabilities { navigable, backwardsnavigable, searchable });
						LDown.FindNearest(row { 505 ID });
						LFound := LFound + LDown.Select().ID.ToString() + ' ';
						LDown.Last();
						LDown.FindNearest(row { 505 ID });
						LFound := LFound + LDown.Select().ID.ToString();
						LDown.Close();
						if LFound <> '510 510 500 500' then
							raise Error('The searches found ' + LFound);
					end;
				"
			);
		}

		/// <summary>A search reads each value of the row it is given by name, so the row's columns can be in any order.</summary>
		[Test]
		public void ASearchTakesItsRowsColumnsInAnyOrder()
		{
			ExecuteScript
			(
				@"
					create table TestSearchByName { A : Integer, B : Integer, C : Integer { nil }, key { A, B, C } };
					insert table { row { 1 A, 1 B, 1 C }, row { 2 A, 1 B, 1 C }, row { 3 A, 1 B, 1 C } } into TestSearchByName;
					begin
						var LC : cursor(typeof(TestSearchByName)) :=
							cursor(TestSearchByName browse by { A, B, C asc include nil } capabilities { navigable, backwardsnavigable, bookmarkable, searchable });
						LC.FindNearest(row { nil as Integer C, 2 A, 1 B });
						var LFound : String := if LC.BOF() then 'the start' else LC.Select().A.ToString();
						LC.Close();
						if LFound <> '2' then
							raise Error('The search found ' + LFound);
					end;
				"
			);
		}

		/// <summary>
		/// What a cursor can do does not decide which rows it returns. To go backwards over an outer join the engine adds a
		/// browse of its own, whose order has the key of the optional side in it, and that key has no value in a row with no match.
		/// </summary>
		[Test]
		public void ACursorThatGoesBothWaysOverAnOuterJoinKeepsTheRowsWithNoMatch()
		{
			ExecuteScript
			(
				@"
					create table TestOuterMaster in System.Temp { ID : Integer, key { ID } };
					create table TestOuterDetail in System.Temp { ID : Integer, Line : Integer, key { ID, Line } };
					insert table { row { 1 ID }, row { 2 ID }, row { 3 ID } } into TestOuterMaster;
					insert table { row { 2 ID, 1 Line }, row { 2 ID, 2 Line } } into TestOuterDetail;
					begin
						var LC : cursor(typeof(TestOuterMaster left join TestOuterDetail)) :=
							cursor(TestOuterMaster left join TestOuterDetail capabilities { navigable, backwardsnavigable, bookmarkable, searchable });
						var LFound : String := '';
						while LC.Next() do
							LFound := LFound + LC.Select().ID.ToString();
						while LC.Prior() do
							LFound := LFound + LC.Select().ID.ToString();
						LC.Close();
						if LFound <> '12233221' then
							raise Error('The cursor read ' + LFound);
					end;
				"
			);
		}
	}
}
