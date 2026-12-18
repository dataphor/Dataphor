/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

using Alphora.Dataphor.DAE;
using Alphora.Dataphor.DAE.Client;
using Alphora.Dataphor.DAE.Compiling;
using Alphora.Dataphor.DAE.Debug;
using Alphora.Dataphor.DAE.Runtime;
using Alphora.Dataphor.DAE.Runtime.Data;

namespace Alphora.Dataphor.Cli
{
	/// <summary>Runs a D4 script on a session and writes what it produced, in one output format.</summary>
	/// <remarks>
	/// The seam is here rather than one step later - at "format a result that has already been read" - because the two
	/// formats need different things from the engine. The text format is the padded table that
	/// <see cref="ScriptExecutionUtility"/> already builds, which is the format this product's script output has always
	/// had and what Dataphoria's results pane shows, so it is produced by that code and not re-produced here. The
	/// machine-readable format needs the columns and the rows themselves, which that code does not hand out, so it
	/// walks the batches and reads the cursors itself.
	/// </remarks>
	internal interface IScriptResultWriter
	{
		/// <summary>Runs <paramref name="script"/> on <paramref name="session"/> and writes its result.</summary>
		/// <param name="locator">Where the script came from, for an error message that names a file and a line; null for a script that came from the command line or from standard input.</param>
		/// <returns>True when the script ran with no error. A script that raised only compiler warnings succeeded.</returns>
		bool Write(IServerSession session, string script, DebugLocator locator);

		/// <summary>
		/// <see cref="Write(IServerSession,string,DebugLocator)"/> on a process the caller keeps, rather than on one
		/// started and stopped around the script.
		/// </summary>
		/// <remarks>
		/// This is what <c>d4 repl</c> writes with: a prompt runs every submission on one process, which is what keeps
		/// a session table and an open transaction alive from one submission to the next.
		/// </remarks>
		bool Write(IServerProcess process, string script, DebugLocator locator);
	}

	/// <summary>The output formats <c>--output</c> chooses between.</summary>
	internal static class ScriptResultWriter
	{
		/// <summary>What a person reads: the format Dataphoria's results pane shows.</summary>
		public const string TextFormatName = "text";

		/// <summary>One JSON object on standard output and nothing else on standard output.</summary>
		public const string JsonFormatName = "json";

		/// <summary>Runs <paramref name="script"/> on a process of its own and writes what it produced.</summary>
		/// <remarks>
		/// One copy for both formats: the process a script of its own gets is this program's rule rather than
		/// either format's, and a second copy of it is a second place for the stop to go missing from.
		/// </remarks>
		public static bool WriteOnItsOwnProcess(IScriptResultWriter writer, IServerSession session, string script, DebugLocator locator)
		{
			IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
			return ExceptionUtility.RunThenCleanup(() => writer.Write(process, script, locator), () => session.StopProcess(process));
		}

		public static IScriptResultWriter New(string format, TextWriter output, TextWriter error, ScriptExecuteOption options)
		{
			return
				format == JsonFormatName
					? (IScriptResultWriter)new JsonScriptResultWriter(output, error)
					: new TextScriptResultWriter(output, error, options);
		}
	}

	/// <summary>The format a person reads, which is whatever <see cref="ScriptExecutionUtility"/> produces.</summary>
	internal sealed class TextScriptResultWriter : IScriptResultWriter
	{
		public TextScriptResultWriter(TextWriter output, TextWriter error, ScriptExecuteOption options)
		{
			_output = output;
			_error = error;
			_options = options;
		}

		private readonly TextWriter _output;
		private readonly TextWriter _error;
		private readonly ScriptExecuteOption _options;

		public bool Write(IServerSession session, string script, DebugLocator locator)
		{
			return ScriptResultWriter.WriteOnItsOwnProcess(this, session, script, locator);
		}

		public bool Write(IServerProcess process, string script, DebugLocator locator)
		{
			ErrorList errors;
			TimeSpan elapsed;
			ScriptExecutionUtility.ExecuteScript
			(
				process,
				script,
				_options,
				out errors,
				out elapsed,
				// Write rather than WriteLine: each batch's text already ends with a line break, and an expression
				// evaluated with no status option is then exactly its value and a line break.
				delegate(PlanStatistics statistics, string results) { _output.Write(results); },
				locator
			);

			foreach (Exception exception in errors)
				_error.WriteLine(Failure.Describe(exception));

			return !ScriptExecutionUtility.ContainsError(errors);
		}
	}

	/// <summary>The machine-readable format: one JSON object on standard output, with the errors on standard error as well.</summary>
	/// <remarks>
	/// The values are the display text D4 already produces for them - the same text the text format shows - and not
	/// typed JSON.
	/// </remarks>
	// NOTE: JSON values are D4 display text, not typed; if a caller needs typed values, System.Internet's
	// JSONObjectConveyor is the mapping to lift out of that library. It is not used here because it lives in a library,
	// so using it would mean this tool could only produce output against a server with System.Internet registered.
	internal sealed class JsonScriptResultWriter : IScriptResultWriter
	{
		public JsonScriptResultWriter(TextWriter output, TextWriter error)
		{
			_output = output;
			_error = error;
		}

		private readonly TextWriter _output;
		private readonly TextWriter _error;

		private const string StatementKind = "statement";
		private const string ExpressionKind = "expression";

		public bool Write(IServerSession session, string script, DebugLocator locator)
		{
			return ScriptResultWriter.WriteOnItsOwnProcess(this, session, script, locator);
		}

		public bool Write(IServerProcess process, string script, DebugLocator locator)
		{
			List<BatchResult> batches = new List<BatchResult>();
			List<ScriptError> errorDetails = new List<ScriptError>();

			// Two lists of the same errors: the exceptions themselves, because ContainsError is what decides whether
			// warnings alone count as a failure, and the flattened form that is written out.
			ErrorList errors = new ErrorList();

			Stopwatch scriptTimer = Stopwatch.StartNew();
			Read(process, script, locator, batches, errors, errorDetails);
			scriptTimer.Stop();

			bool succeeded = !ScriptExecutionUtility.ContainsError(errors);

			foreach (Exception exception in errors)
				_error.WriteLine(Failure.Describe(exception));

			_output.Write(Serialize(succeeded, scriptTimer.Elapsed, batches, errorDetails));
			_output.Write(Environment.NewLine);

			return succeeded;
		}

		/// <summary>
		/// Walks the script's batches the way <see cref="ScriptExecutionUtility.ExecuteScript"/> walks them - the same
		/// prepare, the same give-up-after-a-compiler-error rule, and the same single catch around the whole script, so
		/// that a run-time error ends the script here exactly as it does in the text format.
		/// </summary>
		// NOTE: this is the one place where the two output formats can drift apart: it restates ScriptExecutionUtility's
		// control flow rather than sharing it, because that code hands out formatted text and not columns and rows. The
		// flow it copies has not changed since 3.1; if it ever does, lift the batch walk into DAE.Client so that both
		// formats call one copy of it, rather than editing this one to match.
		// CliD4CommandTest.BothOutputFormatsStopAFailingScriptAtTheSameBatch is what notices the drift.
		private void Read(IServerProcess process, string script, DebugLocator locator, List<BatchResult> batches, ErrorList errors, List<ScriptError> errorDetails)
		{
			int? batchIndex = null;
			try
			{
				IServerScript localScript = process.PrepareScript(script, locator);
				try
				{
					ErrorList parserErrors = new ErrorList();
					bool parsed = ScriptExecutionUtility.ConvertParserErrors(localScript.Messages, parserErrors);
					Record(errors, errorDetails, null, parserErrors);
					if (parsed)
					{
						bool attemptExecute = true;
						int index = 0;
						foreach (IServerBatch batch in localScript.Batches)
						{
							batchIndex = index;

							// Added before it is run, so that a batch that raises a run-time error is still in the
							// output with its index, its kind and how long it took before it failed. The error ends
							// the script either way, as it does in the text format.
							BatchResult result = new BatchResult();
							result.Index = index;
							result.Kind = batch.IsExpression() ? ExpressionKind : StatementKind;
							batches.Add(result);

							ReadBatch(batch, result, ref attemptExecute, errors, errorDetails);
							batchIndex = null;
							index++;
						}
					}
				}
				finally
				{
					process.UnprepareScript(localScript);
				}
			}
			catch (Exception exception)
			{
				errors.Add(exception);
				errorDetails.Add(NewError(batchIndex, exception));
			}
		}

		private void ReadBatch(IServerBatch batch, BatchResult result, ref bool attemptExecute, ErrorList errors, List<ScriptError> errorDetails)
		{
			Stopwatch timer = Stopwatch.StartNew();
			try
			{
				if (batch.IsExpression())
				{
					IServerExpressionPlan plan = batch.PrepareExpression(null);
					try
					{
						attemptExecute &= RecordCompilerMessages(plan, result.Index, errors, errorDetails);
						if (attemptExecute)
							ReadExpression(plan, result);
					}
					finally
					{
						batch.UnprepareExpression(plan);
					}
				}
				else
				{
					IServerStatementPlan plan = batch.PrepareStatement(null);
					try
					{
						attemptExecute &= RecordCompilerMessages(plan, result.Index, errors, errorDetails);
						if (attemptExecute)
							plan.Execute(null);
					}
					finally
					{
						batch.UnprepareStatement(plan);
					}
				}
			}
			finally
			{
				result.Elapsed = timer.Elapsed;
			}
		}

		/// <returns>True when the plan compiled, so the script may go on; a warning alone does not stop it.</returns>
		private bool RecordCompilerMessages(IServerPlan plan, int index, ErrorList errors, List<ScriptError> errorDetails)
		{
			ErrorList compilerErrors = new ErrorList();
			bool compiled = ScriptExecutionUtility.ConvertCompilerErrors(plan.Messages, compilerErrors);
			Record(errors, errorDetails, index, compilerErrors);
			return compiled;
		}

		private void ReadExpression(IServerExpressionPlan plan, BatchResult result)
		{
			if (plan.DataType is DAE.Schema.ITableType)
			{
				IServerCursor cursor = plan.Open(null);
				try
				{
					ReadCursor(cursor, result);
				}
				finally
				{
					plan.Close(cursor);
				}
				return;
			}

			IDataValue value = plan.Evaluate(null);
			result.HasValue = true;
			if ((value == null) || value.IsNil)
				return; // Value stays null, which is what an expression that produced nothing is written as.

			if (plan.DataType is DAE.Schema.IRowType)
			{
				IRow row = (IRow)value;
				result.HasValue = false;
				result.Columns = ColumnNames(row.DataType);
				result.Rows = new List<string[]>();
				result.Rows.Add(ReadRow(row));
			}
			else if (plan.DataType is DAE.Schema.IListType)
			{
				ListValue list = (ListValue)value;
				result.HasValue = false;
				result.Columns = new List<string>();
				result.Columns.Add("Elements");
				result.Rows = new List<string[]>();
				for (int index = 0; index < list.Count(); index++)
					result.Rows.Add(new string[] { ValueText(list.GetValue(index)) });
			}
			else if (plan.DataType is DAE.Schema.IScalarType)
			{
				result.Value = ((IScalar)value).AsDisplayString;
			}
			else
			{
				// The same text the other format shows for a result nothing here knows how to render.
				result.Value = String.Format("<Unknown Result Type: {0}>", plan.DataType.Name);
			}
		}

		private void ReadCursor(IServerCursor cursor, BatchResult result)
		{
			DAE.Schema.IRowType rowType = ((DAE.Schema.TableType)cursor.Plan.DataType).RowType;
			result.Columns = ColumnNames(rowType);
			result.Rows = new List<string[]>();
			using (Row row = new Row(cursor.Plan.Process.ValueManager, rowType))
			{
				while (cursor.Next())
				{
					cursor.Select(row);
					result.Rows.Add(ReadRow(row));
				}
			}
		}

		private static List<string> ColumnNames(DAE.Schema.IRowType rowType)
		{
			List<string> result = new List<string>(rowType.Columns.Count);
			for (int index = 0; index < rowType.Columns.Count; index++)
				result.Add(rowType.Columns[index].Name);
			return result;
		}

		/// <summary>A row as one string per column, null where the column has no value.</summary>
		private static string[] ReadRow(IRow row)
		{
			string[] result = new string[row.DataType.Columns.Count];
			for (int index = 0; index < result.Length; index++)
				if (row.HasValue(index))
					result[index] = ValueText(row.GetValue(index));
			return result;
		}

		/// <summary>
		/// A value as its display text, substituting for one whose own rendering throws - the substitution
		/// <see cref="ScriptExecutionUtility"/> makes for the text format, where the method that makes it is private.
		/// A cell that cannot be read costs that cell and not the whole result.
		/// </summary>
		/// <remarks>
		/// Unlike the text format this keeps any line breaks the message carries, rather than replacing them with a
		/// symbol: JSON escapes them, and the padded table has nowhere to put a second line.
		/// </remarks>
		private static string ValueText(IDataValue value)
		{
			if (value == null)
				return null;
			try
			{
				return value.ToString();
			}
			catch (Exception exception)
			{
				return "<error retrieving value: " + exception.Message + ">";
			}
		}

		private static ScriptError NewError(int? batchIndex, Exception exception)
		{
			ScriptError result = new ScriptError();
			result.Batch = batchIndex;
			CompilerException compilerException = exception as CompilerException;
			result.IsWarning = (compilerException != null) && (compilerException.ErrorLevel == CompilerErrorLevel.Warning);
			result.Message = exception.Message;
			if (exception.InnerException != null)
			{
				// Left out where it only repeats the message, which is what the engine's wrapping of a framework
				// exception usually produces (Failure.Describe records the same thing for the readable format).
				string cause = Failure.Describe(exception.InnerException);
				if (cause != result.Message)
					result.Cause = cause;
			}
			return result;
		}

		private static void Record(ErrorList errors, List<ScriptError> errorDetails, int? batchIndex, ErrorList source)
		{
			foreach (Exception exception in source)
			{
				errors.Add(exception);
				errorDetails.Add(NewError(batchIndex, exception));
			}
		}

		/// <summary>
		/// The object written to standard output. Written with a JSON writer rather than serialized from a model,
		/// because which members a batch carries depends on what it produced - columns and rows for a table, row or
		/// list result, a single value for everything else - and the shape is then stated here rather than inferred
		/// from attributes.
		/// </summary>
		private static string Serialize(bool succeeded, TimeSpan elapsed, List<BatchResult> batches, List<ScriptError> errorDetails)
		{
			using (MemoryStream stream = new MemoryStream())
			{
				using (Utf8JsonWriter writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false }))
				{
					writer.WriteStartObject();
					writer.WriteBoolean("succeeded", succeeded);
					writer.WriteNumber("elapsedMilliseconds", Milliseconds(elapsed));

					writer.WriteStartArray("batches");
					foreach (BatchResult batch in batches)
						WriteBatch(writer, batch);
					writer.WriteEndArray();

					writer.WriteStartArray("errors");
					foreach (ScriptError error in errorDetails)
						WriteError(writer, error);
					writer.WriteEndArray();

					writer.WriteEndObject();
				}
				return Encoding.UTF8.GetString(stream.ToArray());
			}
		}

		private static void WriteBatch(Utf8JsonWriter writer, BatchResult batch)
		{
			writer.WriteStartObject();
			writer.WriteNumber("index", batch.Index);
			writer.WriteString("kind", batch.Kind);
			writer.WriteNumber("elapsedMilliseconds", Milliseconds(batch.Elapsed));
			if (batch.Columns != null)
			{
				writer.WriteStartArray("columns");
				foreach (string column in batch.Columns)
					writer.WriteStringValue(column);
				writer.WriteEndArray();

				writer.WriteStartArray("rows");
				foreach (string[] row in batch.Rows)
				{
					writer.WriteStartArray();
					foreach (string value in row)
						if (value == null)
							writer.WriteNullValue();
						else
							writer.WriteStringValue(value);
					writer.WriteEndArray();
				}
				writer.WriteEndArray();

				writer.WriteNumber("rowCount", batch.Rows.Count);
			}
			else if (batch.HasValue)
			{
				if (batch.Value == null)
					writer.WriteNull("value");
				else
					writer.WriteString("value", batch.Value);
			}
			writer.WriteEndObject();
		}

		private static void WriteError(Utf8JsonWriter writer, ScriptError error)
		{
			writer.WriteStartObject();
			if (error.Batch.HasValue)
				writer.WriteNumber("batch", error.Batch.Value);
			else
				writer.WriteNull("batch"); // The script did not get as far as a batch: a parse error, or a failure preparing it.
			writer.WriteString("severity", error.IsWarning ? "warning" : "error");
			writer.WriteString("message", error.Message ?? String.Empty);
			if (error.Cause != null)
				writer.WriteString("cause", error.Cause);
			writer.WriteEndObject();
		}

		private static double Milliseconds(TimeSpan elapsed)
		{
			return Math.Round(elapsed.TotalMilliseconds, 1);
		}

		/// <summary>What one batch of the script produced.</summary>
		private sealed class BatchResult
		{
			public int Index;
			public string Kind;
			public TimeSpan Elapsed;

			/// <summary>The column names of a table, row or list result; null for anything else, including a statement.</summary>
			public List<string> Columns;

			/// <summary>One entry per row, one string per column, null where a column has no value. Set with <see cref="Columns"/>.</summary>
			public List<string[]> Rows;

			/// <summary>True for an expression that produced a single value, which <see cref="Value"/> then holds - null where it produced none.</summary>
			public bool HasValue;

			public string Value;
		}

		/// <summary>One error or warning the script raised.</summary>
		private sealed class ScriptError
		{
			/// <summary>The batch it came from, or null where the script never reached one.</summary>
			public int? Batch;

			public bool IsWarning;
			public string Message;
			public string Cause;
		}
	}
}
