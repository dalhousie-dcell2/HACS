using HACS.Core;
using Newtonsoft.Json;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Threading;
using Utilities;
using static HACS.Components.CEGS;

namespace HACS.Components
{
	//Whether, where, when certain valves should appear in ValveLists.
	//
	// In general:
	//
	// If HV or LV appears and ValveList.Close() or .Open() is invoked, the vacuum
	// system state is changed to Isolate or Evacuate instead of opening or closing
	// that valve directly.
	//
	// Exclude (physically present) port valves (at the IP, VP, GRs, etc.) to have
	// them ignored by general-purpose ValveList methods. This enables and requires
	// their inclusion or exclusion to be controlled by the code that invokes those
	// methods, which is normally the desired functionality.
	//
	// Gas supply valves usually may be included or omitted without affecting general-
	// purpose functionality. It normally doesn't hurt to include them, but their 
	// absence normally does not matter, either, because they are essentially always
	// closed (except briefly to admit gas). If a gas supply valve is included
	// in an Isolation list (i.e., a volume perimeter), and that list is ever 
	// Open()ed, the gas supply valve will be opened along with everything else. This
	// most probably would be undesired; however, Isolation lists are never Open()ed
	// as a whole in the general-purpose code.
	public static class ValveList
	{
		static CachedList<VacuumSystem> vsList;

		// If v is the v_HighVacuum or v_LowVacuum of a VacuumSystem, return the VacuumSystem; otherwise null.
		static VacuumSystem vacuumSystem(IValve v)
		{
			if (vsList == null) vsList = new CachedList<VacuumSystem>();
			return vsList.Find(vs => vs.v_HighVacuum == v || vs.v_LowVacuum == v);
		}

		/// <summary>
		/// Open the valve. If v is a VacuumSystem HV or LV, VacuumSystem.Evacuate() instead.
		/// </summary>
		/// <param name="v">the valve</param>
		/// <param name="wait">optionally, wait for valve motion to finish</param>
		public static void Open<T>(this List<T> valves, IValve v, bool wait = false) where T : IValve
		{
			if (vacuumSystem(v) is VacuumSystem vs)
			{
				vs.Evacuate();      // don't directly control v_HV or v_LV
				while (vs.State != VacuumSystem.States.Roughing &&
					   vs.State != VacuumSystem.States.HighVacuum)
					Thread.Sleep(35);
			}
			else
				v?.Open();

			if (wait) v?.WaitForIdle();
		}

		/// <summary>
		/// Close the valve. If v is a VacuumSystem HV or LV, VacuumSystem.Isolate() instead.
		/// </summary>
		/// <param name="v">the valve</param>
		/// <param name="wait">optionally, wait for valve motion to finish</param>
		public static void Close<T>(this List<T> valves, IValve v, bool wait = false) where T : IValve
		{
			if (vacuumSystem(v) is VacuumSystem vs)
			{
				vs.Isolate();      // don't directly control v_HV or v_LV
				while (vs.State != VacuumSystem.States.Isolated)
					Thread.Sleep(35);
			}
			else
				v?.Close();
			if (wait) v?.WaitForIdle();
		}

		/// <summary>
		/// Open the last valve on the list.
		/// </summary>
		public static void OpenLast<T>(this List<T> valves) where T : IValve =>
			valves.Open(valves.Last(), true);

		/// <summary>
		/// Close the last valve on the list.
		/// </summary>
		public static void CloseLast<T>(this List<T> valves) where T : IValve =>
			valves.Close(valves.Last(), true);

		/// <summary>
		/// Open all the valves on the list.
		/// </summary>
		public static void Open<T>(this List<T> valves) where T : IValve
		{
			valves?.ForEach(v => valves.Open(v));
			valves.Last()?.WaitForIdle();
		}

		/// <summary>
		/// Close all the valves on the list.
		/// </summary>
		public static void Close<T>(this List<T> valves) where T : IValve
		{
			valves?.ForEach(v => valves.Close(v));
			valves.Last()?.WaitForIdle();
		}

		public static bool IsOpened<T>(this List<T> valves) where T : IValve => valves?.Any(v => !v.IsOpened) ?? false ? false : true;

		public static bool IsClosed<T>(this List<T> valves) where T : IValve => valves?.Any(v => !v.IsClosed) ?? false ? false : true;
	}

	/// <summary>
	/// A Switchbank-controlled valve.
	/// </summary>
	public class SolenoidValve : OnOffDevice, IValve
    {
        public static int SolenoidValveDelay = 750;

		#region Component Implementation

        #endregion Component Implementation

        public bool Ready => !Controller.Disconnected;

		/// <summary>
		/// The powered valve state; either Closed or Opened. A "Normally Closed"
		/// valve will have PoweredState == Opened;
		/// </summary>
		[JsonProperty, DefaultValue(ValveStates.Opened)]
		public ValveStates PoweredState { get; set; } = ValveStates.Opened;

        /// <summary>
        /// The valve never takes longer than this to physically change states.
        /// With no means to check the physical valve state, this time is treated as
        /// if required to assure the requested state has been reached.
        /// </summary>
        [JsonProperty, DefaultValue(30)]
        public int MillisecondsToChangeState { get; set; } = 30;

        /// <summary>
        /// The valve could potentially be in motion if this value is true.
        /// </summary>
        public bool InMotion => Active;
		/// <summary>
		/// The valve motion state, i.e., "Opening" or "Closing", that produces the given valve state.
		/// </summary>
		/// <param name="vstate">Opened or Closed</param>
		ValveStates motionState(ValveStates vstate) => 
			vstate == ValveStates.Opened ? ValveStates.Opening :
			vstate == ValveStates.Closed ? ValveStates.Closing :
			vstate;

		/// <summary>
		/// The motion state that corresponds with vstate, if the valve is
		/// presently moving; otherwise, vstate is returned unchanged.
		/// </summary>
		/// <param name="vstate"></param>
		ValveStates presentState(ValveStates vstate) => InMotion ? motionState(vstate) : vstate;

        public ValveStates ValveState => presentState((PoweredState == ValveStates.Opened) == ActiveState ? ValveStates.Opened : ValveStates.Closed);
         
		
        public List<string> Operations { get; } = new List<string> {"Stop", "Close", "Open" };

        /// <summary>
        /// The number of operations which have been submitted 
        /// to the Controller for this valve, but which have
        /// not been completed.
        /// </summary>
        public int PendingOperations = 0;

        public void DoOperation(string operation)
        {
            if (operation == "Open")
                Open();
            else if (operation == "Close")
                Close();
            else if (operation == "Stop")
                Stop();
        }

        /// <summary>
        /// Whether this actuator is currently being operated by the controller.
        /// </summary>
        /// 

        public virtual bool Active
        {
            get { return _Active; }
            set
            {
                if (_Active && !value)
                    operationStopping();
                _Active = value;
				StateChanged?.Invoke();
            }
        }
        bool _Active = false;

        /// <summary>
        /// True if the solenoid is on or is presently being turned on.
        /// </summary>
        public bool ActiveState { get { return Active ? _ActiveState : IsOn; } set { _ActiveState = value; } }
        bool _ActiveState;

		/// <summary>
		/// Whether this actuator currently has any actions pending
		/// </summary>
		public virtual bool Idle => PendingOperations == 0;

        public virtual void WaitForIdle() { while (!Idle) Thread.Sleep(5); }

        void operationStarting() { lock (this) PendingOperations++; }
        void operationStopping() { lock (this) if (PendingOperations > 0) PendingOperations--; }

        void actuate(ValveStates state)
        {
            operationStarting();
            if (!TurnOnOff(PoweredState == state))
                operationStopping();    // already in state
        }
        public void Close()
        {
            var wasClosed = IsClosed;
            actuate(ValveStates.Closed);
            if (!wasClosed) Thread.Sleep(SolenoidValveDelay);
        }
        public void Open()
        {
            var wasOpened = IsOpened;
            actuate(ValveStates.Opened);
            if (!wasOpened) Thread.Sleep(SolenoidValveDelay);
        }
        public void Stop() => PendingOperations = 0;

        public void CloseWait() { Close(); WaitForIdle(); }
        public void OpenWait() { Open(); WaitForIdle(); }
        public bool IsClosed => ValveState == ValveStates.Closed;
        public bool IsOpened => ValveState == ValveStates.Opened;

        public void Exercise()
        {
            if (Idle)
            {
                if (IsOpened)
                { Close(); OpenWait(); }
                else if (IsClosed)
                { Open(); CloseWait(); }
            }
        }

        public override string ToString()
        {
            return $"{Name}: {ValveState}" +
				Utility.IndentLines($"\r\n({Controller.Name} Ch {Channel})");
		}
    }


    /// <summary>
    /// A valve moved pneumatically via an air solenoid valve,
    /// controlled by a Switchbank.
    /// In instances of this class, the PoweredState property must reflect 
    /// the valve state of the pneumatic valve when the solenoid valve is
    /// powered, and not the valve state of the solenoid valve (i.e., regardless
    /// of whether the powered solenoid valve is opened or closed, the consequent
    /// state of the pneumatic valve is what matters).
    /// </summary>
    public class PneumaticValve : SolenoidValve
	{
		#region Component Implementation

		#endregion Component Implementation
	}

    /// <summary>
    /// A valve whose Open and Close operations are implemented by two distinct
    /// pnuematic valves.
    /// </summary>
    public class DualActionValve : HacsComponent, IValve
    {
        #region Component Implementation

        [HacsConnect]
        protected virtual void Connect()
        {
            OpenValve = Find<PneumaticValve>(_openValveName);
            CloseValve = Find<PneumaticValve>(_closeValveName);
        }

        [HacsInitialize]
        protected virtual void Initialize()
        {
            StateChanged.Invoke();
        }

        #endregion Component Implementation

        [JsonProperty("OpenValve")]
        string openValveName { get => OpenValve?.Name; set => _openValveName = value; }
        string _openValveName;
        public PneumaticValve OpenValve { get; set; }

        [JsonProperty("CloseValve")]
        string closeValveName { get => CloseValve?.Name; set => _closeValveName = value; }
        string _closeValveName;
        public PneumaticValve CloseValve { get; set; }

        public List<string> Operations { get; } = new List<string> {"Stop", "Close", "Open" };

        public void DoOperation(string operation)
        {
            if (operation == "Open")
                Open();
            else if (operation == "Close")
                Close();
            else if (operation == "Stop")
                Stop();
        }

        /// <summary>
        /// The state of the valve (e.g., Opened, Closed, Unknown, etc.).
        /// </summary>
        public ValveStates ValveState
        {
            get { return _ValveState; }
            set { _ValveState = value; StateChanged?.Invoke(); }
        }
        [JsonProperty("ValveState"), DefaultValue(ValveStates.Unknown)]
        ValveStates _ValveState = ValveStates.Unknown;

        /// <summary>
        /// Whether the valve's controller is ready to accept commands.
        /// </summary>
        public bool Ready => OpenValve.Ready && CloseValve.Ready;

        /// <summary>
        /// Whether the valve is fully open.
        /// </summary>
        public bool IsOpened => ValveState == ValveStates.Opened;

        /// <summary>
        /// Whether the valve is fully closed.
        /// </summary>
        public bool IsClosed => ValveState == ValveStates.Closed;

        /// <summary>
        /// Issue an open command for the valve.
        /// </summary>
        public void Open() => OpenWait();

        /// <summary>
        /// Issue a close command for the valve.
        /// </summary>
        public void Close() => CloseWait();
        public void Stop()
        {
            OpenValve.Stop();
            CloseValve.Stop();
        }

        /// <summary>
        /// Wait until the valve has no pending operations.
        /// </summary>
        public void WaitForIdle()
        {
            while (!OpenValve.Idle || !CloseValve.Idle)
                Thread.Sleep(5);
        }

        /// <summary>
        /// Open the valve and wait for the operation to complete.
        /// </summary>
        public void OpenWait()
        {
            ValveState = ValveStates.Opening;
            CloseValve.CloseWait();
            OpenValve.OpenWait();
            ValveState = ValveStates.Opened;
            OpenValve.CloseWait();
        }

        /// <summary>
        /// Close the valve and wait for the operation to complete.
        /// </summary>
        public void CloseWait()
        {
            ValveState = ValveStates.Closing;
            OpenValve.CloseWait();
            CloseValve.OpenWait();
            ValveState = ValveStates.Closed;
            CloseValve.CloseWait();
        }

        /// <summary>
        /// Does nothing; method is present to comply with IValve interface.
        /// </summary>
        public void Exercise()
        {
            // do nothing
        }
    }


    /// <summary>
    /// A valve whose position is determined by a 
    /// control pulse width signal, like an RC servo.
    /// </summary>
    public class CpwValve : CpwActuator, IValve
    {
		#region Component Implementation

        protected override void Connect()
        {
			base.Connect();
			CpwActuatorState.StateChanged = ValveStateChanged;
        }

        protected override void Initialize()
        {
            //base.Initialize();
            OpenedValue = FindOperation("Open")?.Value ?? 1750;
            ClosedValue = FindOperation("Close")?.Value ?? 1250;
            ValveStateChanged();
        }

        #endregion Component Implementation

        public bool Ready => !Controller?.Disconnected ?? false;
        public int OpenedValue { get; set; }
        public int ClosedValue { get; set; }
        public int Center => (OpenedValue + ClosedValue) / 2;
        public bool OpenIsPositive => OpenedValue >= ClosedValue;

        protected virtual ValveStates cmdDirection(int cmd, int refcmd)
        {
            if (cmd == refcmd) // they match; return the abolute direction
                refcmd = Center;

            if (cmd == refcmd)                  // both command and ref are center
                return ValveStates.Unknown;      // direction can't be determined
            else if ((cmd > refcmd) == OpenIsPositive)
                return ValveStates.Opening;
            else
                return ValveStates.Closing;
        }

        public virtual ValveStates OperationDirection(IActuatorOperation operation)
        {
            if (operation == null)
            {
                if (Operation == null)
                    return ValveStates.Unknown;
                else
                    return OperationDirection(Operation);
            }

            if (operation.Incremental)
            {
                if (operation.Value == 0)
                    return ValveStates.Unknown;
                return cmdDirection(operation.Value, 0);
            }

            if (Operation == null)
                return cmdDirection(operation.Value, Center);

            return cmdDirection(operation.Value, Operation.Value);
        }

        public ValveStates LastMotion => OperationDirection(null);
        
        public override IActuatorOperation ValidateOperation(IActuatorOperation operation)
        {
            var dir = OperationDirection(operation);
            if ((dir == ValveStates.Closing && IsClosed) || (dir == ValveStates.Opening && IsOpened))
                return null;
            else
                return operation;
        }

        // called whenever the valve is "Active" and a report is received,
        // and also once when the valve becomes inactive
        public virtual void ValveStateChanged()
        {
            if (Operation != null)
            {
                var dir = OperationDirection(Operation);  // normally "Opening" or "Closing"

                ValveState =
                    Active ?
                        dir :
                    (PositionDetectable ? !LimitDetected : !ActionSucceeded) ? ValveStates.Unknown :
                    dir == ValveStates.Opening ? ValveStates.Opened :
                    dir == ValveStates.Closing ? ValveStates.Closed :
                    ValveStates.Unknown;
            }
            StateChanged?.Invoke();
        }

		[JsonProperty]
		public virtual ValveStates ValveState { get; set; }

        /// <summary>
        /// Opens the valve.
        /// </summary>
        public virtual void Open() => DoOperation("Open");

        /// <summary>
        /// Closes the valve.
        /// </summary>
        public virtual void Close() => DoOperation("Close");

        
        public virtual bool IsOpened => ValveState == ValveStates.Opened;

        
        public virtual bool IsClosed => ValveState == ValveStates.Closed;

        /// <summary>
        /// Command the valve to Open() and then WaitForIdle(),
        /// i.e., until it has no commanded operations pending.
        /// </summary>
        public void OpenWait() { Open(); WaitForIdle(); }

        /// <summary>
        /// Command the valve to Close() and then WaitForIdle(),
        /// i.e., until it has no commanded operations pending.
        /// </summary>
        public void CloseWait() { Close(); WaitForIdle(); }

        /// <summary>
        /// Cycles the valve state, provided that it is idle.
        /// </summary>
        public virtual void Exercise()
        {
            if (Idle)
            {
                if (IsOpened)
                { Close(); OpenWait(); }
                else if (IsClosed)
                { Open(); CloseWait(); }
            }
        }


        public override string ToString()
        {
			var sb = new StringBuilder($"{Name}: {ValveState}");
			var sb2 = new StringBuilder();
			if (!string.IsNullOrEmpty(CpwActuatorState.Report))
				sb2.Append($"\r\n{CpwActuatorState.ReportHeader}{CpwActuatorState.Report}");
			sb2.Append($"\r\n{CpwActuatorState}");
			sb2.Append($"\r\nPendingOperations:{PendingOperations} LastMotion:{LastMotion} Succeeded:{ActionSucceeded}");
			sb2.Append($"\r\n({Controller.Name} Ch {Channel})");

			return sb.Append(Utility.IndentLines(sb2.ToString())).ToString();
        }
    }


    /// <summary>
    /// A valve that receives commands and responds using
    /// RS232 serial communications.
    /// </summary>
    public class RS232Valve : CpwValve, IXValve
    {
		#region Component Implementation

        #endregion Component Implementation

        public RS232ActuatorState RS232ActuatorState = new RS232ActuatorState();

        public bool WaitingToGo => RS232ActuatorState.WaitingToGo;

        public override bool InMotion => base.InMotion && RS232ActuatorState.InMotion;

        
        public override bool Active
        {
            get { return base.Active; }
            set
            {
                base.Active = value;
                RS232ActuatorState.Active = value;
                RS232ActuatorState.StateChanged?.Invoke();
            }
        }

        public bool ControllerStopped => (Controller?.Disconnected ?? true) || Controller.ResponseTimedOut || CpwActuatorState.Stopped;
        public bool ActuatorStopped => (Controller?.Actuator?.Disconnected ?? true) || Controller.ActuatorResponseTimedOut || RS232ActuatorState.Stopped;
        public override bool Stopped => ControllerStopped && ActuatorStopped;

		[JsonProperty]
		public int Position { get; set; } = 0;          // "Value"?
		[JsonProperty]
		public int PositionMin { get; set; } = 0;
		[JsonProperty]
		public int PositionMax { get; set; } = 0;
		[JsonProperty]//, DefaultValue(96)]
		public int OneTurn { get; set; } = 96;          // unique Positions per turn
		[JsonProperty]//, DefaultValue(10)]
		public int ClosedOffset { get; set; } = 10;     // Closed position is this much open from the current-limited stop
		[JsonProperty]
		public int CoarseCurrentLimit { get; set; }     // milliamps
		[JsonProperty]
		public int FineCurrentLimit { get; set; }


		public override bool ConfigurationMatches()
		{
			if (Operation == null || Operation.Name == "Select")
				return true;
			else
			{
				return
					LimitsMatch(Operation.Configuration);
			}
		}

		public override IActuatorOperation ValidateOperation(IActuatorOperation operation)
        {
            if (isCalibrating) return operation;       // trust the calibration routine
            return base.ValidateOperation(operation);
        }

        public override void DoOperation(string operationName)
        {
            if (operationName == "Calibrate")
                Calibrate();
            else
                base.DoOperation(operationName);
        }


        // called whenever the valve is "Active" and a report is received,
        // and also once when the valve becomes inactive
        public override void ValveStateChanged()
        {
            StateChanged?.Invoke();
        }

        public override ValveStates ValveState =>
            Active ? OperationDirection(Operation) :
            Position == OpenedValue ? ValveStates.Opened :
            Position == ClosedValue ? ValveStates.Closed :
            ValveStates.Unknown;

        /// <summary>
        /// Disable exercising these valves.
        /// </summary>
        public override void Exercise() { }

        private bool isCalibrating = false;
        /// <summary>
        /// Calibrates the valve position based on the torque required to turn it.
        /// Returns with the valve in the calibrated closed position.
        /// </summary>
        public void Calibrate()
        {
            WaitForIdle();

            isCalibrating = true;

            // Every valve should have a "Close" command, intended to close it as fully as possible
            int closedPosition = FindOperation("Close")?.Value ?? PositionMax - ClosedOffset;

            // PositionMax integrity check? (in case calibrate is aborted with PositionMax altered)
            if (PositionMax != closedPosition + ClosedOffset)
                PositionMax = closedPosition + ClosedOffset;

            int openOneTurn = -OneTurn;
            int coarseCommand = 5;
            int fineCommand = 1;
            int restMilliseconds = 400;

            ActuatorOperation operation = new ActuatorOperation()
            {
                Name = "Move",
                Value = openOneTurn,
                Incremental = true
            };

            if (Position > closedPosition + 2 * openOneTurn)
            {
                CpwActuatorState.Clear();
                DoOperation(operation);
                WaitForIdle();
                Thread.Sleep(restMilliseconds);
            }

            operation.Value = coarseCommand;
            operation.Configuration = $"i{CoarseCurrentLimit} t{0.25:0.00}";
            CpwActuatorState.Clear(); RS232ActuatorState.Clear();
            do
            {
                ClosedValue = PositionMax = Position + operation.Value + 1;
                DoOperation(operation);
                WaitForIdle();
                Thread.Sleep(restMilliseconds);
            } while (!CpwActuatorState.CurrentLimitDetected && !CpwActuatorState.TimeLimitDetected);

            operation.Value = -3 * coarseCommand;
            operation.Configuration = "";       // no current limit
            DoOperation(operation);
            WaitForIdle();
            Thread.Sleep(3 * restMilliseconds);

            operation.Value = fineCommand;
            operation.Configuration = $"i{FineCurrentLimit} t{0.25:0.00}";
            CpwActuatorState.Clear(); RS232ActuatorState.Clear();
            do
            {
                ClosedValue = PositionMax = Position + operation.Value + 1;
                DoOperation(operation);
                WaitForIdle();
                Thread.Sleep(restMilliseconds);
            } while (!CpwActuatorState.CurrentLimitDetected && !CpwActuatorState.TimeLimitDetected);

            PositionMax = closedPosition + ClosedOffset;
            Position = PositionMax + 1;
            ClosedValue = closedPosition;
            CloseWait();

            isCalibrating = false;
        }

		public override bool ActionSucceeded => Position == (Operation?.Value ?? Position);

		public override string ToString()
		{
			var sb = new StringBuilder($"{Name}: {ValveState}, Position = {Position}");
			var sb2 = new StringBuilder();
			if (!string.IsNullOrEmpty(CpwActuatorState.Report))
				sb2.Append($"\r\n{CpwActuatorState.ReportHeader}{CpwActuatorState.Report}");
            sb2.Append($"\r\n{CpwActuatorState}");
			sb2.Append($"\r\nPendingOperations:{PendingOperations} LastMotion:{LastMotion} Succeeded:{ActionSucceeded}");

            if (!string.IsNullOrEmpty(RS232ActuatorState.Report))
				sb2.Append($"\r\n{RS232ActuatorState.ReportHeader}{RS232ActuatorState.Report}");
			sb2.Append($"\r\n{RS232ActuatorState}");
			sb2.Append($"\r\n({Controller.Name} Ch {Channel})");

			return sb.Append(Utility.IndentLines(sb2.ToString())).ToString();
		}
    }    
}