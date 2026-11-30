using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.ComponentModel;
using Alphora.Dataphor.DAE.Debug;
using Alphora.Dataphor.DAE.Runtime.Data;

namespace Alphora.Dataphor.Dataphoria
{
	public class Debugger : IDisposable, INotifyMultiPropertyChanged, Frontend.Client.Windows.IErrorSource
	{
		public Debugger(IDataphoria dataphoria)
		{
			InitializeBreakpoints();
			_dataphoria = dataphoria;
			_dataphoria.Connected += new EventHandler(DataphoriaConnected);
			_dataphoria.Disconnected += new EventHandler(DataphoriaDisconnected);
			UpdateDebuggerState();
		}
		
		public void Dispose()
		{
			InternalClearState();
			if (_dataphoria != null)
			{
				_dataphoria.Connected -= new EventHandler(DataphoriaConnected);
				_dataphoria.Disconnected -= new EventHandler(DataphoriaDisconnected);
				_dataphoria = null;
			}
			if (Disposed != null)
				Disposed(this, EventArgs.Empty);
		}

		public event EventHandler Disposed;

		// TODO: Improve the debugger performance by implementing a property notification service which 
		//  allows multiple properties to be included in a single notification.
		
		public event MultiPropertyChangedEventHandler PropertyChanged;

		protected void NotifyPropertyChanged(string[] propertyNames)
		{
			try
			{
				if (PropertyChanged != null)
					PropertyChanged(this, propertyNames);
			}
			catch (Exception exception)
			{
				if (_dataphoria.IsConnected)
					_dataphoria.Invoke(new ThreadStart(delegate { _dataphoria.Warnings.AppendError(null, exception, false); }));
			}
		}

		private IDataphoria _dataphoria;

		public IDataphoria Dataphoria
		{
			get { return _dataphoria; }
		}

		private void DataphoriaDisconnected(object sender, EventArgs e)
		{
			InternalClearState();
		}

		private void DataphoriaConnected(object sender, EventArgs e)
		{
			UpdateDebuggerState();
		}

		private void UpdateDebuggerState()
		{
			if (_dataphoria.IsConnected)
			{
				var debugger = _dataphoria.EvaluateQuery(DebuggerStateQuery) as IRow;
				if (debugger != null)
					InternalInitializeState((bool)debugger["IsPaused"], (bool)debugger["BreakOnException"], (bool)debugger["BreakOnStart"]);
				else
					InternalClearState();
			}
			else
				InternalClearState();
		}

		private void InternalInitializeState(bool isPaused, bool breakOnException, bool breakOnStart)
		{
			_isStarted = true;
			_isPaused = isPaused;
			_breakOnException = breakOnException;
			_breakOnStart = breakOnStart;
			_selectedProcessID = -1;
			_selectedCallStackIndex = -1;
			_currentLocation = null;

			NotifyPropertyChanged(new string[] { "IsStarted", "IsPaused", "BreakOnException", "BreakOnStart", "SelectedProcessID", "SelectedCallStackIndex", "CurrentLocation" });

			if (!isPaused)
				InternalUnpause();
			
			ResetSelectedProcess();
			
			if (((IScalar)Dataphoria.EvaluateQuery("exists(.System.Debug.GetBreakpoints())")).AsBoolean)
				RefreshBreakpoints();
		}

		private void InternalClearState()
		{
			StopPauseWait();
			_isStarted = false;
			_isPaused = false;
			_breakOnException = false;
			_breakOnStart = false;
			_selectedProcessID = -1;
			_selectedCallStackIndex = -1;
			_currentLocation = null;

			NotifyPropertyChanged(new string[] { "IsStarted", "IsPaused", "BreakOnException", "BreakOnStart", "SelectedProcessID", "SelectedCallStackIndex", "CurrentLocation" });

			RefreshBreakpoints();
			ClearSelectedError();
		}

		// IsStarted
		
		private bool _isStarted;

		public bool IsStarted
		{
			get { return _isStarted; }
			set
			{
				if (_isStarted != value)
				{
					if (value)
						Start();
					else
						Stop();
				}
			}
		}
		
		private void InternalSetIsStarted(bool tempValue)
		{
				_isStarted = tempValue;
				NotifyPropertyChanged(new string[] { "IsStarted" });
		}
		
		public void Start()
		{
			if (!_isStarted && _dataphoria.IsConnected)
			{
				_dataphoria.ExecuteScript(@".System.Debug.Start();");
				UpdateDebuggerState();
			}
		}

		public void Stop()
		{
			if (_isStarted)
			{
				_dataphoria.ExecuteScript(@".System.Debug.Stop();");
				InternalClearState();
			}
		}

		// IsPaused
		
		private bool _isPaused;
		
		public bool IsPaused { get { return _isPaused; } }
		
		private void InternalSetIsPaused(bool tempValue)
		{
			if (tempValue != _isPaused)
			{
				_isPaused = tempValue;
				NotifyPropertyChanged(new string[] { "IsPaused" });
			}
		}

		public void Run()
		{
			if (IsStarted && IsPaused && _dataphoria.IsConnected)
			{
				_dataphoria.ExecuteScript(@".System.Debug.Run();");
				InternalUnpause();
			}
		}

		/// <summary> Requests that the debugger pause. </summary>
		/// <remarks> IsPaused will not in general be set immediately following this call.  
		///  IsPaused is set when the debugger indicates that all debugged processes are fully paused. </remarks>
		public void Pause()
		{
			if (!IsPaused)
			{
				Start();
				// Note: Pause is asynchronous, so we aren't actually paused until the pause wait reads the debugger's own row and finds it paused
				_dataphoria.ExecuteScript(@".System.Debug.Pause();");
			}
		}

		private void InternalUnpause()
		{
			SelectedProcessID = -1;
			InternalSetIsPaused(false);
			ClearSelectedError();
			StartPauseWait();
		}

		// The pause wait

		/// <summary> How often the pause wait asks the server whether the debugger has paused. </summary>
		/// <remarks> This does give up latency against the operator it replaces, and 500 ms is the judgement of how much:
		///  Debugger.WaitForPause in src/engine/DAE/Debug/Debugger.cs waits on a handle that is signalled as each attached
		///  process parks, so it sees a pause within instants of the last one parking, where this notices it up to one
		///  interval later. What that delays is the Debug tool strip switching to its paused set, which is not a delay a
		///  person distinguishes from the gesture that caused it; and the same 500 ms is what that operator's own re-test
		///  period is when no signal arrives. </remarks>
		public const int PauseWaitIntervalMilliseconds = 500;

		/// <summary> This session's own debugger, as a row; no row at all when this session has no debugger. </summary>
		private const string DebuggerStateQuery = "(.System.Debug.GetDebuggers() where Session_ID = SessionID())[]";

		/// <summary> The thread that is watching for a pause, or null when none is. </summary>
		/// <remarks> This reference is also what ends that thread: the loop runs only while this still refers to the thread
		///  running it, so clearing or replacing it ends the previous one within one interval, with no handle to dispose and
		///  nothing for the stopping thread to wait on. Written on the user-interface thread and read by the wait thread,
		///  hence volatile; the wait thread writes it only to clear its own identity as it ends. </remarks>
		private volatile Thread _pauseWaitThread;

		/// <summary> Whether a thread is currently watching for the debugger to pause. </summary>
		/// <remarks> One is enough, and two would read the debugger's row twice as often; see <see cref="PauseWaitLoop"/>.
		///  Public because that is the invariant and nothing else makes it observable - DebuggerPauseWaitTest asserts on it -
		///  and the repository has no InternalsVisibleTo convention to use instead. </remarks>
		public bool IsWaitingForPause
		{
			get { return _pauseWaitThread != null; }
		}

		/// <summary> Starts watching for a pause, unless something is watching already. </summary>
		private void StartPauseWait()
		{
			if (_pauseWaitThread == null)
			{
				// A background thread, and never joined: the loop can be blocked marshalling to the user-interface thread,
				// which is the thread that stops it, so waiting for it to end would be waiting for ourselves.
				var thread = new Thread(new ThreadStart(PauseWaitLoop));
				thread.IsBackground = true;
				thread.Name = "Dataphoria debugger pause wait";
				_pauseWaitThread = thread;
				thread.Start();
			}
		}

		/// <summary> Ends the pause wait; the thread notices within one interval, and never polls again. </summary>
		private void StopPauseWait()
		{
			_pauseWaitThread = null;
		}

		/// <summary> Watches for the debugger pausing, by reading its own row every <see cref="PauseWaitIntervalMilliseconds"/>. </summary>
		/// <remarks>
		/// <para>
		/// Polled rather than waited on, and that is the whole point of this thread. .System.Debug.WaitForPause() answers
		/// only once the debugger reports itself paused, so a client call that issues it is outstanding from the moment the
		/// debugger starts until something stops it - which, before the first break, is never - and the connection's send
		/// and receive time-outs are infinite (see the note at DataphorServiceUtility.DefaultBuildBinding), so nothing on
		/// either side recovers it. A program with a window must not hold open a request that by design has no answer. The
		/// IsPaused read here is the same flag that operator waits on, so what the environment learns does not change.
		/// </para>
		/// <para>
		/// The read is marshalled to the user-interface thread rather than issued from this one, because every query
		/// IDataphoria answers goes through the single utility process that the user-interface thread is already using for
		/// everything else, and nothing says that process may be called from two threads at once - the thread this replaces
		/// started a server process of its own for exactly that reason. One row read twice a second costs that thread about
		/// what the property notifications it already does cost it.
		/// </para>
		/// </remarks>
		private void PauseWaitLoop()
		{
			var self = Thread.CurrentThread;
			var errorReported = false;
			try
			{
				while (ReferenceEquals(_pauseWaitThread, self))
				{
					Thread.Sleep(PauseWaitIntervalMilliseconds);
					if (!ReferenceEquals(_pauseWaitThread, self))
						break;
					var dataphoria = _dataphoria;
					// The only condition other than being replaced that ends this thread: a null environment is a disposed
					// one, which never comes back. Everything else below skips the interval and tries the next.
					if (dataphoria == null)
						break;
					if (!dataphoria.IsConnected)
						continue;
					try
					{
						dataphoria.Invoke(new ThreadStart(CheckForPause));
					}
					catch (Exception exception)
					{
						// NOTE: reported once and then tried again, never reported per interval - a read that keeps failing
						// would otherwise bury the first error under one copy of it every 500 ms. Reported and then *kept*
						// rather than ended, because a read can fail for a reason the next one will not see: anything
						// DebuggerPaused goes on to do runs inside this call too, so one throw out of the views that read a
						// stopped program would otherwise leave the environment with nothing watching for a pause until the
						// next Run - the silent half of the defect this whole thread exists to remove. Ending the wait is
						// StopPauseWait's to do, and the disconnect handler, Stop and Dispose all go through it.
						if (!errorReported)
						{
							errorReported = true;
							ReportPauseWaitError(exception);
						}
					}
				}
			}
			finally
			{
				if (ReferenceEquals(_pauseWaitThread, self))
					_pauseWaitThread = null;
			}
		}

		private void ReportPauseWaitError(Exception exception)
		{
			var dataphoria = _dataphoria;
			if ((dataphoria == null) || !dataphoria.IsConnected)
				return;
			try
			{
				dataphoria.Invoke(new ThreadStart(delegate { dataphoria.Warnings.AppendError(null, exception, false); }));
			}
			catch
			{
				// Nothing is left to report through: marshalling is what just failed, so the window is going away.
			}
		}

		/// <summary> Reports a pause that has not been reported yet; runs on the user-interface thread. </summary>
		/// <remarks> _isPaused is what makes this the rising edge of a pause rather than a report per poll: it is set by
		///  DebuggerPaused and cleared by InternalUnpause, both on this thread. </remarks>
		private void CheckForPause()
		{
			if (!_isStarted || _isPaused || !_dataphoria.IsConnected)
				return;
			// NOTE: this read goes through the member the environment answers user-initiated queries on, which shows the
			// wait cursor for the duration of the call (Dataphoria.EvaluateQuery). So while the debugger is started and
			// running, the cursor is the wait cursor for however long a prepare, an evaluate and an unprepare take, twice
			// a second - unmeasured, and no flicker was reported in the by-hand pass of 2026-11-30. If one is ever seen,
			// read through IDataphoria.UtilityProcess here instead, which is the same process without the cursor.
			using (var state = _dataphoria.EvaluateQuery(DebuggerStateQuery))
			{
				var debugger = state as IRow;
				// No row means the debugger has been stopped from somewhere else; UpdateDebuggerState owns noticing that.
				if ((debugger != null) && (bool)debugger["IsPaused"])
					DebuggerPaused();
			}
		}

		/// <summary> Invoked when the debugger pauses or breaks. </summary>
		private void DebuggerPaused()
		{
			if (IsStarted)
			{
				InternalSetIsPaused(true);
				ResetSelectedProcess();
			}
		}

		// BreakOnException
		
		private bool _breakOnException;
		
		public bool BreakOnException 
		{ 
			get { return _breakOnException; } 
			set 
			{
				if (_breakOnException != value)
				{
					_breakOnException = value;
					if (_isStarted)
						ApplyBreakOnException();
					NotifyPropertyChanged(new string[] { "BreakOnException" });
				}
			}
		}

		private void ApplyBreakOnException()
		{
			_dataphoria.ExecuteScript(".System.Debug.SetBreakOnException(" + _breakOnException.ToString().ToLowerInvariant() + ")");
		}

		// BreakOnStart

		private bool _breakOnStart;

		public bool BreakOnStart
		{
			get { return _breakOnStart; }
			set
			{
				if (_breakOnStart != value)
				{
					_breakOnStart = value;
					if (_isStarted)
						ApplyBreakOnStart();
					NotifyPropertyChanged(new string[] { "BreakOnStart" });
				}
			}
		}

		private void ApplyBreakOnStart()
		{
			_dataphoria.ExecuteScript(".System.Debug.SetBreakOnStart(" + _breakOnStart.ToString().ToLowerInvariant() + ")");
		}

		// SelectedProcessID
		
		private int _selectedProcessID = -1;
		
		public int SelectedProcessID
		{
			get { return _selectedProcessID; }
			set 
			{ 
				if (value != _selectedProcessID)
				{
					_selectedProcessID = value; 
					NotifyPropertyChanged(new string[] { "SelectedProcessID" });
					ResetSelectedCallStackIndex();
				}
			}
		}

		/// <summary> Sets the selected process to a debugged process, preferrably the one that broke. </summary>
		private void ResetSelectedProcess()
		{
			var processes = _dataphoria.OpenCursor(".System.Debug.GetProcesses() where IsPaused");
			try
			{
				ClearSelectedError();
				int candidateID = -1;
				IRow row = null;
				while (processes.Next())
				{
					if (row == null)
						row = processes.Select();
					else
						processes.Select(row);
					candidateID = (int)row["Process_ID"];
					if (row.HasValue("DidBreak") && (bool)row["DidBreak"])
					{
						if (row.HasValue("Error"))
						{
							var error = (Exception)row["Error"];
							if (error != null)
								SetSelectedError(error);
						}
						break;
					}
				}
				SelectedProcessID = candidateID;
			}
			finally
			{
				_dataphoria.CloseCursor(processes);
			}
		}

		// SelectedError
		
		private void SetSelectedError(Exception error)
		{
			Dataphoria.Warnings.AppendError(this, error, false);
		}

		private void ClearSelectedError()
		{
			if ((Dataphoria != null) && (Dataphoria.Warnings != null))
				Dataphoria.Warnings.ClearErrors(this);
		}

		// SelectedCallStackIndex
		
		private int _selectedCallStackIndex = -1;
		
		public int SelectedCallStackIndex
		{
			get { return _selectedCallStackIndex; }
			set
			{
				if (value != _selectedCallStackIndex)
					InternalSetCallStackIndex(value);
			}
		}

		private void InternalSetCallStackIndex(int tempValue)
		{
			_selectedCallStackIndex = tempValue;
			NotifyPropertyChanged(new string[] { "SelectedCallStackIndex" });
			UpdateCurrentLocation();
		}

		private void ResetSelectedCallStackIndex()
		{
			// Don't check that it's different in a reset
			if (_selectedProcessID >= 0)
				InternalSetCallStackIndex(0);
			else
				InternalSetCallStackIndex(-1);
		}

		// CurrentLocation
		
		private DebugLocator _currentLocation;
		
		public DebugLocator CurrentLocation
		{
			get { return _currentLocation; }
		}
		
		private void UpdateCurrentLocation()
		{
			if (_selectedProcessID >= 0)
			{
				DebugLocator location = null;
				var window = _dataphoria.EvaluateQuery(String.Format("(.System.Debug.GetCallStack({0}) where Index = {1})[]", _selectedProcessID, _selectedCallStackIndex)) as IRow;
				if (window != null)
				{
				    location = 
						new DebugLocator
						(
							(string)window["Locator"], 
							(int)window["Line"], 
							(int)window["LinePos"]
						);
				}
				InternalSetCurrentLocation(location);
			}
			else
				if (_currentLocation != null)
					InternalSetCurrentLocation(null);
		}

		private void InternalSetCurrentLocation(DebugLocator LLocation)
		{
			if 
			(
				((LLocation == null) != (_currentLocation == null)) 
					|| (LLocation == null 
					|| _currentLocation == null 
					|| !LLocation.Equals(_currentLocation))
			)
			{
				_currentLocation = LLocation;
				NotifyPropertyChanged(new string[] { "CurrentLocation" });
			}
		}
		
		// Breakpoints

		private bool _settingBreakpoint;
		
		private NotifyingBaseList<DebugLocator> _breakpoints;

		public NotifyingBaseList<DebugLocator> Breakpoints
		{
			get { return _breakpoints; }
		}

		private void InitializeBreakpoints()
		{
			_breakpoints = new NotifyingBaseList<DebugLocator>();
			_breakpoints.Changed += new NotifyingListChangeEventHandler<DebugLocator>(BreakpointsChanged);
		}

		private void BreakpointsChanged(NotifyingBaseList<DebugLocator> sender, bool isAdded, DebugLocator item, int index)
		{
			if (!_settingBreakpoint)
			{
				// Assumption: AIsAdded should always be in sync with the toggle
				InternalToggleBreakpoint(item);
			}
		}

		public void ToggleBreakpoint(DebugLocator locator)
		{
			if (locator != null && !String.IsNullOrEmpty(locator.Locator))
			{
				InternalToggleBreakpoint(locator);
				RefreshBreakpoints();
			}
		}

		private void InternalToggleBreakpoint(DebugLocator locator)
		{
			if (locator != null && !String.IsNullOrEmpty(locator.Locator))
			{
				Start();
				_dataphoria.ExecuteScript(String.Format(".System.Debug.ToggleBreakpoint('{0}', {1}, {2});", locator.Locator.Replace("'", "''"), locator.Line, locator.LinePos));
			}
		}

		private void RefreshBreakpoints()
		{
			_settingBreakpoint = true;
			try
			{
				if (IsStarted)
				{
					Set<DebugLocator> remaining = new Set<DebugLocator>(_breakpoints);
					
					var breakpoints = _dataphoria.OpenCursor(".System.Debug.GetBreakpoints()");
					try
					{
						IRow row = null;
						while (breakpoints.Next())
						{
							if (row == null)
								row = breakpoints.Select();
							else
								breakpoints.Select(row);
							
							var locator = new DebugLocator((string)row["Locator"], (int)row["Line"], (int)row["LinePos"]);
							if (!remaining.Remove(locator))
								_breakpoints.Add(locator);
						}
					}
					finally
					{
						_dataphoria.CloseCursor(breakpoints);
					}
					
					foreach (var locator in remaining)
						_breakpoints.Remove(locator);
				}
				else
					_breakpoints.Clear();
			}
			finally
			{
				_settingBreakpoint = false;
			}
		}

		// Functions

		public event EventHandler SessionAttached;
		
		public void AttachSession(int sessionID)
		{
			Start();
			_dataphoria.ExecuteScript(String.Format(".System.Debug.AttachSession({0});", sessionID));
			if (SessionAttached != null)
				SessionAttached(this, EventArgs.Empty);
		}

		public event EventHandler SessionDetached;

		public void DetachSession(int sessionID)
		{
			Start();
			_dataphoria.ExecuteScript(String.Format(".System.Debug.DetachSession({0});", sessionID));
			if (SessionDetached != null)
				SessionDetached(this, EventArgs.Empty);
		}

		public event EventHandler ProcessAttached;

		public void AttachProcess(int processID)
		{
			Start();
			_dataphoria.ExecuteScript(String.Format(".System.Debug.AttachProcess({0});", processID));
			if (ProcessAttached != null)
				ProcessAttached(this, EventArgs.Empty);
		}

		public event EventHandler ProcessDetached;

		public void DetachProcess(int processID)
		{
			Start();
			_dataphoria.ExecuteScript(String.Format(".System.Debug.DetachProcess({0});", processID));
			if (ProcessDetached != null)
				ProcessDetached(this, EventArgs.Empty);
		}
		
		public void StepOver()
		{
			if (IsPaused && _selectedProcessID >= 0)
			{
				_dataphoria.ExecuteScript(String.Format(".System.Debug.StepOver({0});", _selectedProcessID));
				InternalUnpause();
			}
		}
		
		public void StepInto()
		{
			if (IsPaused && _selectedProcessID >= 0)
			{
				_dataphoria.ExecuteScript(String.Format(".System.Debug.StepInto({0});", _selectedProcessID));
				InternalUnpause();
			}
		}

		#region IErrorSource Members

		public void ErrorHighlighted(Exception exception)
		{
			// Nothing
		}

		public void ErrorSelected(Exception exception)
		{
			// Nothing
		}

		#endregion
	}
	
	public interface INotifyMultiPropertyChanged
	{
		event MultiPropertyChangedEventHandler PropertyChanged;
	}
	
	public delegate void MultiPropertyChangedEventHandler(object ASender, string[] APropertyNames);
}
