using HACS.Core;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading;
using Utilities;

namespace HACS.Components
{
    // TODO derive from StateManager
    public class VacuumSystem : HacsComponent
	{
		#region Component Implementation

		[HacsConnect]
		protected virtual void Connect()
		{
			Pressure = Find<VSPressure>(_pressureName);
			// TODO this should be done inside the Pressure setter
			if (Pressure != null)
				Pressure.StateChanged += deviceStateChanged;

            pForeline = Find<DynamicQuantity>(_pForelineName);
			v_HighVacuum = Find<IValve>(_v_HighVacuumName);
            v_Roughing = Find<IValve>(_v_RoughingName);
            v_LowVacuum = Find<IValve>(_v_LowVacuumName);
            v_Backing = Find<IValve>(_v_BackingName);
 			SharesRoughingWith = Find<VacuumSystem>(sharesRoughingWithName);	// should probably be a list
			ManifoldSections = FindAll<Section>(_manifoldSectionNames);
		}

		[HacsStart]
		protected virtual void Start()
		{
            stateThread = new Thread(stateLoop) { Name = $"{Name} ManageState", IsBackground = true };
			stateThread.Start();
			StateStopwatch.Restart();
		}

		[HacsStop]
		protected virtual void Stop()
		{
			IGDisable();
			TargetState = TargetStates.Stop;
            Stopping = true;
            stateSignal.Set();
            stoppedSignal.WaitOne();
        }

        ManualResetEvent stoppedSignal = new ManualResetEvent(true);
        public bool Stopped => stoppedSignal.WaitOne(0);
        protected bool Stopping { get; set; }

        #endregion Component Implementation

        [JsonProperty("Pressure")]
		string pressureName { get => Pressure?.Name; set => _pressureName = value; }
		string _pressureName;
		/// <summary>
		/// The current vacuum system pressure (Torr).
		/// </summary>
		public VSPressure Pressure { get; set; }

		[JsonProperty("ForelinePressure")]
		string pForelineName { get => pForeline?.Name; set => _pForelineName = value; }
		string _pForelineName;
		public DynamicQuantity pForeline { get; set; }

		[JsonProperty("v_HighVacuum")]
		string v_HighVacuumName { get => v_HighVacuum?.Name; set => _v_HighVacuumName = value; }
		string _v_HighVacuumName;
		public IValve v_HighVacuum { get; set; }

        [JsonProperty("v_LowVacuum")]
        string v_LowVacuumName { get => v_LowVacuum?.Name; set => _v_LowVacuumName = value; }
        string _v_LowVacuumName;
        public IValve v_LowVacuum { get; set; }

        [JsonProperty("v_Backing")]
        string v_BackingName { get => v_Backing?.Name; set => _v_BackingName = value; }
        string _v_BackingName;
        public IValve v_Backing { get; set; }

        [JsonProperty("v_Roughing")]
        string v_RoughingName { get => v_Roughing?.Name; set => _v_RoughingName = value; }
        string _v_RoughingName;
        public IValve v_Roughing { get; set; }

		/// <summary>
		/// If this VacuumSystem shares a roughing pump.
		/// </summary>
        [JsonProperty("SharesRoughingWith")]
        string SharesRoughingWithName { get => SharesRoughingWith?.Name; set => sharesRoughingWithName = value; }
        string sharesRoughingWithName;
        public VacuumSystem SharesRoughingWith { get; set; }

		// Note: The last Section.Isolation.Valve always isolates the Section from the
		// Vacuum Manifold.
		[JsonProperty("ManifoldSections")]
		List<string> manifoldSectionNames { get => ManifoldSections?.Names(); set => _manifoldSectionNames = value; }
		List<string> _manifoldSectionNames;
		public List<Section> ManifoldSections { get; set; }

        // ion gauge operating mode
        public bool IonGaugeAuto { get => Pressure.IGAuto; set => Pressure.IGAuto = value; }

		public enum TargetStates { Standby, Isolate, Rough, Evacuate, Stop }
		[JsonProperty("State")]
		public TargetStates TargetState { get; set; }

		// pTarget can be altered dynamically while WaitForPressure is active; that's its intended use.
		[JsonProperty]
		public double pTarget { get; set; }

		[JsonProperty]
		
		public double pressure_baseline { get; set; }       // typical maximum pressure for auto-zeroing pressure gauges

        /// <summary>
        /// Open or close the backing valve when pForeline is less than this.
        /// </summary>
        [JsonProperty]
		public double pressure_good_backing { get; set; }   // open or close the turbopump backing valve when pForeline is less than this

        /// <summary>
        /// HV is preferred below this pressure
        /// </summary>
        [JsonProperty]
		public double pressure_HV_preferred { get; set; }   // HV is preferred below this pressure

        /// <summary>
        /// Do not use LV below this pressure.
        /// </summary>
        [JsonProperty]
		public double pressure_HV_required { get; set; }    // do not use LV below this pressure

        /// <summary>
        /// Do not use HV above this pressure.
        /// </summary>
        [JsonProperty]
		public double pressure_LV_required { get; set; }    // do not use HV above this pressure

        public bool ForelinePressureOkForBacking => pForeline <= pressure_good_backing;
        public bool LowVacuumRequired => Pressure >= pressure_LV_required;
        public bool HighVacuumPreferred => Pressure <= pressure_HV_preferred;
        public bool HighVacuumRequired => Pressure <= pressure_HV_required;


        public StepTracker ProcessStep;

		public enum States { Unknown, Isolated, Roughing, RoughingForeline, HighVacuum, Stopped }

        public bool SharedLowVacuumIsClosed => SharesRoughingWith?.v_LowVacuum.IsClosed ?? true;

		/// <summary>
		/// All LowVacuum valves are closed.
		/// </summary>
		public bool AllLowVacuumIsClosed => v_LowVacuum.IsClosed && SharedLowVacuumIsClosed;


		public bool SharedBackingIsClosed => SharesRoughingWith?.v_Backing.IsClosed ?? true;
        /// <summary>
        /// All Backing valves are closed.
        /// </summary>
        public bool AllBackingIsClosed => v_Backing.IsClosed && SharedBackingIsClosed;

        public bool HvIsOk => TargetState == TargetStates.Evacuate && HighVacuumPreferred;
        public bool SharedVsHvOk => SharesRoughingWith?.HvIsOk ?? true;
        public bool BackingIsOk => ForelinePressureOkForBacking &&
            AllLowVacuumIsClosed &&
            (SharedVsHvOk || !SharedBackingIsClosed) && 
            !((TargetState == TargetStates.Evacuate || TargetState == TargetStates.Rough) && LowVacuumRequired)
            ;
		public bool RoughingIsOpened => v_Roughing?.IsOpened ?? true;

        /// <summary>
        /// Whether this VacuumSystem disabled the ion gauge.
        /// </summary>
        bool igDisabler = true;

        public States State
		{
			get
			{
				if (Stopped)
					return States.Stopped;
				if (v_HighVacuum.IsClosed && v_LowVacuum.IsClosed && v_Backing.IsOpened && RoughingIsOpened)
					return States.Isolated;     // and backing
				if (v_HighVacuum.IsClosed && v_LowVacuum.IsOpened && v_Backing.IsClosed && RoughingIsOpened)
					return States.Roughing;
				if (v_HighVacuum.IsClosed && v_LowVacuum.IsClosed && v_Backing.IsClosed && RoughingIsOpened)
					return States.RoughingForeline;
				if (v_HighVacuum.IsOpened && v_LowVacuum.IsClosed && v_Backing.IsOpened && RoughingIsOpened)
					return States.HighVacuum;
				return States.Unknown;
			}
		}

		[JsonProperty]
		public Stopwatch StateStopwatch { get; set; } = new Stopwatch();
		public long MillisecondsInState => StateStopwatch.ElapsedMilliseconds;

		public Stopwatch BaselineTimer = new Stopwatch();

		public override string ToString()
		{
			return $"{Name}: {State}  P={Pressure.Pressure:0.0e0} {(Pressure.p_IG.IsOn ? "(ion)" : "")}";
		}

		#region Class Interface Methods -- Control the device using these functions

		/// <summary>
		/// Close the last valve in each ManifoldSection and Isolate the VacuumSystem.
		/// The last valve is supposed to be the one that connects the Section to 
		/// the Vacuum Manifold.
		/// </summary>
		public void IsolateManifold()
		{
			ManifoldSections.ForEach(s => { s.Isolation.CloseLast(); });
			Isolate();
		}

		/// <summary>
		/// IsolateManifold() but skip "ExceptThis" if it is supplied.
		/// </summary>
		/// <param name="ExceptThis">Skip this section</param>
		public void IsolateExcept(Section ExceptThis)
		{
			ManifoldSections.ForEach(s => { if (s != ExceptThis) s.Isolation.CloseLast(); });
			Isolate();
		}

		/// <summary>
		/// Isolate each of the main sections connected to the VacuumSystem manifold.
		/// </summary>
		public void IsolateSections()
		{
			ManifoldSections.ForEach(s => s.Isolate());
		}


		/// <summary>
		///  Disables all automatic control of VacuumSystem.
		/// </summary>
		public void Standby()
		{
			if (State == States.Stopped) Start();
			TargetState = TargetStates.Standby;
			targetStateChanged();
		}

		/// <summary>
		/// Isolates the pumps from the vacuum manifold.
		/// Returns only after isolation is complete.
		/// </summary>
		public void Isolate() => Isolate(true);

		/// <summary>
		/// Isolates the pumps from the vacuum manifold.
		/// </summary>
		/// <param name="waitForState">If true, returns only after isolation is complete.</param>
		public void Isolate(bool waitForState)
		{
            if (State == States.Stopped) Start();
            TargetState = TargetStates.Isolate;
			targetStateChanged();
			while (State != States.Isolated && waitForState)
				Wait();
		}

		/// <summary>
		/// Requests Evacuation mode. Initiates pumping on the vacuum manifold and attempts to bring it to high vacuum.
		/// </summary>
		public void Evacuate()
		{
            if (State == States.Stopped) Start();
            TargetState = TargetStates.Evacuate;
			targetStateChanged();
		}

		/// <summary>
		/// Requests Evacuate mode. Returns when the target pressure is reached.
		/// </summary>
		/// <param name="pressure">Target pressure</param>
		public void Evacuate(double pressure)
		{
            Evacuate();
			while (State < States.Roughing)
				Wait();
            WaitForPressure(pressure);
		}

        /// <summary>
        /// Waits 3 seconds, then until the given pressure is reached.
        /// Use 0 to wait for baseline, &lt;0 to just wait 3 seconds.
        /// </summary>
        /// <param name="pressure">Use 0 to wait for baseline, &lt;0 to just wait 3 seconds.</param>
        public void WaitForPressure(double pressure)
        {

            Thread.Sleep(3000);                 // always wait at least 3 seconds
            if (pressure < 0) return;   // don't wait for a specific pressure
            if (pressure == 0) pressure = pressure_baseline;
            pTarget = pressure;

            ProcessStep?.Start($"Wait for p_VM < {pTarget:0.0e0} Torr");
            while (Pressure > pTarget)
            {
                if (pTarget != pressure)
                {
                    pressure = pTarget;
                    if (ProcessStep != null)
                        ProcessStep.CurrentStep.Description = $"Wait for p_VM < {pTarget:0.0e0} Torr";
                }
                Thread.Sleep(35);
            }
            ProcessStep?.End();
        }

        /// <summary>
        /// Request to evacuate vacuum manifold using low-vacuum pump only.
        /// Vacuum Manifold will be roughed and isolated alternately
        /// to maintain VM pressure between pressure_HV_required
        /// and pressure_LV_required
        /// </summary>
        public void Rough()
		{
            if (State == States.Stopped) Start();
            TargetState = TargetStates.Rough;
			targetStateChanged();
		}

        public void SetTargetState(TargetStates targetState)
        {
            switch (targetState)
            {
                case TargetStates.Standby:
                    Standby();
                    break;
                case TargetStates.Isolate:
                    Isolate(false);
                    break;
                case TargetStates.Rough:
                    Rough();
                    break;
                case TargetStates.Evacuate:
                    Evacuate();
                    break;
                case TargetStates.Stop:
                    Stop();
                    break;
                default:
                    break;
            }
        }

		#endregion

		#region State Manager

		Thread stateThread;
		AutoResetEvent stateSignal = new AutoResetEvent(false);

		/// <summary>
		/// Maximum time (milliseconds) for idle state manager to wait before doing something.
		/// </summary>
		[JsonProperty, DefaultValue(50)]
		protected int IdleTimeout { get; set; } = 50;

		void targetStateChanged()
		{
			stateSignal.Set();
		}

		void deviceStateChanged()
		{
			stateSignal.Set();
		}

        bool valvesReady => v_HighVacuum.Ready && v_LowVacuum.Ready && v_Backing.Ready && (SharesRoughingWith?.v_Backing.Ready ?? true);

		// TODO: Add a timer to monitor how long Backing has been closed, and 
		// periodically empty the turbo pump exhaust?.
		void stateLoop()
		{
            stoppedSignal.Reset();
			try
			{
                while (!Stopping)
				{
					var idleTimeout = IdleTimeout;
					ManageIonGauge();
					if (valvesReady && TargetState != TargetStates.Standby)
					{
						if (ManageHighVacuum() || ManageLowVacuum() || ManageBacking() || ManageRoughing())
						{
							StateStopwatch.Restart();
							StateChanged?.Invoke();
							idleTimeout = 0;        // keep working until no action taken
						}
					}
                    MonitorBaseline();

					stateSignal.WaitOne(idleTimeout);
				}
			}
			catch (Exception e) { Notice.Send(e.ToString()); }
            stoppedSignal.Set();
		}

		public void IGDisable()
		{
            Pressure.IGDisable();
        }

        public void IGEnable()
		{
            Pressure.IGAuto = true;
        }

        protected void ManageIonGauge()
		{
			if (!(v_HighVacuum.IsOpened && v_Backing.IsOpened))
			{
				if (IonGaugeAuto)
				{
					IGDisable();
					igDisabler = true;      // this instance disabled the ion gauge
				}
			}
			else if (igDisabler)			// only return to Auto if this VS stopped it
			{
				if (!Pressure.IGAuto)
					IGEnable();
				else if (Pressure.p_IG.IsOn)
					igDisabler = false;
            }
        }

		protected void MonitorBaseline()
		{
			// monitor time at "baseline" (minimal pressure and steady foreline pressure)
			if (State == States.HighVacuum &&
				Pressure <= pressure_baseline &&
				Math.Abs(pForeline.RoC) < 20 * pForeline.Sensitivity
			)
			{
				if (!BaselineTimer.IsRunning)
					BaselineTimer.Restart();
			}
			else if (BaselineTimer.IsRunning)
				BaselineTimer.Reset();
		}

        /// <summary>
        /// If the the TargetState is Evacuate, open the HighVacuum valve when it is safe to do so. Otherwise, make sure it is closed.
        /// </summary>
        /// <returns>True if ManageHighVacuum() opened or closed the HighVacuum valve</returns>
        private bool ManageHighVacuum()
		{
			var moved = false;
			switch (TargetState)
			{
				case TargetStates.Isolate:
				case TargetStates.Rough:
					if (v_HighVacuum.IsOpened)
					{
						v_HighVacuum.CloseWait();
                        moved = true;
					}
					break;
				case TargetStates.Evacuate:
					if (v_HighVacuum.IsClosed)
					{
						if (RoughingIsOpened && v_Backing.IsOpened && v_LowVacuum.IsClosed && !LowVacuumRequired)
						{
							v_HighVacuum.OpenWait();
                            moved = true;
						}
					}
					else        // v_HighVacuum isn't closed
					{
						if (LowVacuumRequired)
						{
							v_HighVacuum.CloseWait();
                            moved = true;
                        }
					}
					break;
				default:
					break;
			}
			return moved;
		}

		/// <summary>
		/// Operate the LowVacuum valve to achieve the desired TargetState.
		/// </summary>
		/// <returns>True if ManageLowVacuum() opened or closed the LowVacuum valve.</returns>
		private bool ManageLowVacuum()
		{
            var moved = false;
            switch (TargetState)
			{
				case TargetStates.Isolate:
                    if (v_LowVacuum.IsOpened)
                    {
                        v_LowVacuum.CloseWait();
                        moved = true;
                    }
                    break;
                case TargetStates.Evacuate:
                case TargetStates.Rough:
                    if (v_LowVacuum.IsClosed)   // isolated
					{
						if (RoughingIsOpened && LowVacuumRequired && AllBackingIsClosed)
						{
							v_LowVacuum.OpenWait();
                            moved = true;    // roughing
						}
                    }
                    else    // currently roughing
                    {
						var closeCondition = TargetState == TargetStates.Rough ? HighVacuumRequired : HighVacuumPreferred;
                        if (closeCondition)
                        {
                            v_LowVacuum.CloseWait();
                            moved = true;    // isolated
                        }
                    }
                    break;
				default:
					break;
			}
			return moved;
		}

        /// <summary>
        /// Open Backing if possible; close it if necessary.
        /// </summary>
        /// <returns>True if ManageBacking() opened or closed the backing valve.</returns>
        public bool ManageBacking()
		{
			if (v_Backing.IsClosed && BackingIsOk)
				v_Backing.OpenWait();
			else if (v_Backing.IsOpened && (!BackingIsOk || TargetState == TargetStates.Evacuate && LowVacuumRequired))
				v_Backing.CloseWait();
			else
				return false;		// no action taken
			return true;			// moved the valve		
        }

		/// <summary>
		/// Make sure the roughing valve is opened.
		/// </summary>
		/// <returns>True if ManageRoughing() opened the roughing valve.</returns>
		private bool ManageRoughing()
		{
			if (v_Roughing != null && v_Roughing.IsClosed)
			{
				v_Roughing?.OpenWait();
				return true;
			}
			return false;
		}


		/// <summary>
		/// sleep for the given number of milliseconds
		/// </summary>
		/// <param name="milliseconds"></param>
		protected void Wait(int milliseconds) { Thread.Sleep(milliseconds); }

		/// <summary>
		/// wait for 35 milliseconds
		/// </summary>
		protected void Wait() { Wait(35); }

		#endregion
	}
}


