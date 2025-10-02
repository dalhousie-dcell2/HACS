using HACS.Core;
using Newtonsoft.Json;
using System;
using System.ComponentModel;
using Utilities;

namespace HACS.Components
{
    public class LnManifold : StateManager<LnManifold.TargetStates, LnManifold.States>, IOnOff
    {
        #region Component Implementation
        [HacsConnect]
        protected virtual void Connect()
        {
            LNSupplyValve = Find<SolenoidValve>(_lnSupplyName);
            Liters = Find<DynamicQuantity>(_litersName);

            LevelSensor = Find<TempSensor>(_levelSensorName);
            OverflowSensor = Find<TempSensor>(_overflowSensorName);
            AmbientTemperature = Find<Chamber>("Ambient").Temperature;
        }

        [HacsPreStop]
        protected virtual void PreStop()
        {
            InhibitLN = true;
            switch (StopAction)
            {
                case StopActions.TurnOff:
                    LNSupplyValve.TurnOff();
                    break;
                case StopActions.TurnOn:
                    // really??;
                    break;
                case StopActions.None:
                default:
                    break;
            }
        }
        bool InhibitLN = false;

        #endregion Component Implementation


        [JsonProperty("LNSupplyValve")]
        string lnSupplyName { get => LNSupplyValve?.Name; set => _lnSupplyName = value; }
        string _lnSupplyName;
        public SolenoidValve LNSupplyValve { get; set; }

        [JsonProperty("Liters")]
        string litersName { get => Liters?.Name; set => _litersName = value; }
        string _litersName;
        public DynamicQuantity Liters { get; set; }

        [JsonProperty("LevelSensor")]
        string levelSensorName { get => LevelSensor?.Name; set => _levelSensorName = value; }
        string _levelSensorName;
        public TempSensor LevelSensor { get; set; }

        [JsonProperty("OverflowSensor")]
        string overflowSensorName { get => OverflowSensor?.Name; set => _overflowSensorName = value; }
        string _overflowSensorName;
        public TempSensor OverflowSensor { get; set; }

        /// <summary>
        /// Overflow is detected if the overflow sensor is this many
        /// degrees or more colder than ambient.
        /// </summary>
        [JsonProperty, DefaultValue(5)]
        int OverflowTrigger { get; set; } = 5;

        [JsonProperty, DefaultValue(10)]
        int LitersMin { get; set; } = 10;

        /// <summary>
        /// LN fill cycle stops when LevelSensor <= this temperature
        /// </summary>
        [JsonProperty, DefaultValue(-192)]
        public int TargetTemp { get; set; } = -192;

        [JsonProperty, DefaultValue(5)]
        public int FillTrigger { get; set; } = 5;

        [JsonProperty, DefaultValue(180)]
        public int SecondsSlowToFill { get; set; } = 180;

        [JsonProperty, DefaultValue(-150)]
        public int ReadyTemperature { get; set; } = -150;

        public bool Ready => LevelSensor < ReadyTemperature;
        public Action OverflowDetected { get; set; }
        public Action SlowToFill { get; set; }


        public enum TargetStates
        {
            /// <summary>
            /// Monitor dependent devices, activate as needed.
            /// </summary>
            Monitor,
            /// <summary>
            /// Keep reservoir filled, regardless of dependent devices.
            /// </summary>
            StayActive,
        }

        public enum States
        {
            /// <summary>
            /// Monitoring dependent devices for LN demand.
            /// </summary>
            Monitoring,
            /// <summary>
            /// Adding LN to the supply reservoir.
            /// </summary>
            Filling,
            /// <summary>
            /// Supply reservoir is full within limits.
            /// </summary>
            Full
        }



        public bool StayingActive => TargetState == TargetStates.StayActive;
        public bool OverflowIsDetected =>
            overflowTemperature < ambient - Math.Abs(OverflowTrigger);
        public int SecondsFilling => (int)sw.Elapsed.TotalSeconds;
        public bool IsSlowToFill
        {
            get
            {
                if (SecondsFilling > SecondsSlowToFill * (WarmStart ? 2 : 1))
                {
                    sw.Restart();
                    return true;
                }
                return false;
            }
        }
        public bool SupplyEmpty => (Liters?.Value ?? LitersMin) < LitersMin;

        double? AmbientTemperature;
        double ambient => AmbientTemperature ?? 22.0;
        double overflowTemperature => OverflowSensor?.Temperature ?? 25.0;
        protected bool WarmStart = true;
        Stopwatch sw = new Stopwatch();
        bool full => LevelSensor.Temperature <= TargetTemp;
        bool needed => TargetState == TargetStates.StayActive || FTColdfinger.AnyNeed(this);

        public override States State
        {
            get
            {
                if (LNSupplyValve.IsOn)
                    return States.Filling;
                if (TargetState == TargetStates.Monitor)
                    return States.Monitoring;
                else
                    return States.Full;
            }
        }


        /// <summary>
        /// Whether the LN valve is on or off.
        /// </summary>
        public bool IsOn => LNSupplyValve.IsOn;

        /// <summary>
        /// Turn on (Keep the reservoir full, i.e., StayActive.)
        /// </summary>
        public bool TurnOn() { StayActive(); return true; }

        /// <summary>
        /// Turn off (Don't stay active but monitor FTCs for demand.)
        /// </summary>
        public bool TurnOff() { Monitor(); return true; }

		public bool TurnOnOff(bool on)
		{
			if (on) return  TurnOn();
			return TurnOff();
		}

		/// <summary>
		/// What to do with the hardware device when this instance is Stopped.
		/// </summary>
		public StopActions StopAction { get; set; } = StopActions.TurnOff;



		public void Monitor() => ChangeState(TargetStates.Monitor);
		public void StayActive() => ChangeState(TargetStates.StayActive);


		/// <summary>
		/// Starts a fill cycle immediately, even if it's not needed. It will still turn off normally.
		/// </summary>
		public void ForceFill()
		{
			if (!LNSupplyValve.IsOn)
				startLN();
		}

		/// <summary>
		/// Start a fill cycle.
		/// </summary>
		void startLN()
		{
            if (InhibitLN) return;
            WarmStart = LevelSensor.Temperature > -100;
			LNSupplyValve.TurnOn();
			sw.Restart();
		}

		/// <summary>
		/// Stop the flow of LN into the reservoir.
		/// </summary>
		void stopLN()
		{
			LNSupplyValve.TurnOff();
			sw.Reset();
		}

		protected override void ManageState()
		{
			if (LNSupplyValve.IsOn)
			{
				if (OverflowIsDetected)
					OverflowDetected?.Invoke();
				if (IsSlowToFill)
					SlowToFill?.Invoke();
				if (OverflowIsDetected || full || !needed)
					stopLN();
			}
			else if (!OverflowIsDetected)
			{
				if (needed && !full)
					startLN();
			}
		}

		public override string ToString()
		{
			return $"{Name}: {State} " +
				$"{LevelSensor.Temperature} {LevelSensor.UnitSymbol}, {(LNSupplyValve.IsOn ? "On" : "Off")}" +
				Utility.IndentLines(
					$"\r\n{LevelSensor.ToString()}" +
					$"\r\n{LNSupplyValve.ToString()}");
		}
	}
}
