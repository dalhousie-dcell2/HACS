using HACS.Core;
using Newtonsoft.Json;
using System.ComponentModel;
using Utilities;

namespace HACS.Components
{
	public class VTColdfinger : StateManager<VTColdfinger.TargetStates, VTColdfinger.States>, IOnOff, ISetpoint
	{
		#region Component Implementation

		[HacsConnect]
		protected virtual void Connect()
		{
			Heater = Find<Heater>(_heaterName);
			Coldfinger = Find<FTColdfinger>(_coldfingerName);
			WireTempSensor = Find<TempSensor>(_wireTempSensorName);
			TopTempSensor = Find<TempSensor>(_topTempSensorName);
			AmbientTemperature = Find<Chamber>("Ambient").Temperature;
		}

		[HacsPostConnect]
		protected virtual void PostConnect()
		{
			trickleOperation = (Coldfinger?.LNValve as CpwValve)?.FindOperation("Trickle");
		}

        [HacsPreStop]
        protected virtual void PreStop()
        {
            switch (StopAction)
            {
                case StopActions.TurnOff:
                    HeaterOff();
                    Coldfinger.Standby();
                    break;
                case StopActions.TurnOn:
                    // not wise
                    break;
                case StopActions.None:
                    break;
                default:
                    break;
            }
        }

		#endregion Component Implementation

		[JsonProperty("Heater")]
		string heaterName { get => Heater?.Name; set => _heaterName = value; }
		string _heaterName;
		public Heater Heater { get; set; }

		[JsonProperty("Coldfinger")]
		string coldfingerName { get => Coldfinger?.Name; set => _coldfingerName = value; }
		string _coldfingerName;
		public FTColdfinger Coldfinger { get; set; }

		[JsonProperty("TopTempSensor")]
		string topTempSensorName { get => TopTempSensor?.Name; set => _topTempSensorName = value; }
		string _topTempSensorName;
		public TempSensor TopTempSensor { get; set; }

		[JsonProperty("WireTempSensor")]
		string wireTempSensorName { get => WireTempSensor?.Name; set => _wireTempSensorName = value; }
		string _wireTempSensorName;
		public TempSensor WireTempSensor { get; set; }

		[JsonProperty, DefaultValue(60)]
		public int WireTempLimit { get; set; } = 60;      // degC

		public double Setpoint => Heater.Setpoint;
		public void SetSetpoint(double setpoint) => Heater.SetSetpoint(setpoint);

		[JsonProperty, DefaultValue(16.67)]
		public double MaxHeaterPower { get; set; } = 16.67;
		[JsonProperty, DefaultValue(3.0)]
		public double MaxWarmHeaterPower { get; set; } = 3.0;

        /// <summary>
        /// Maximum temperature at which to use the trap for collecting CO2.
        /// </summary>
        [JsonProperty, DefaultValue(-170)]
        public int TemperatureCold { get; set; } = -170;

        /// <summary>
        /// Temperature to use for cleaning (drying) the VTT.
        /// </summary>
        [JsonProperty, DefaultValue(50)]
        public int TemperatureCleanup { get; set; } = 50;

		[JsonProperty]
		public int HeaterOnTrickleValue { get; set; }

		[JsonProperty]
		public int HeaterOffTrickleValue { get; set; }

        public enum TargetStates
		{
			/// <summary>
			/// Turn off active warming and cooling.
			/// </summary>
			Standby,
			/// <summary>
			/// Warm coldfinger until thawed, then switch to Standby.
			/// </summary>
			Thaw,
			/// <summary>
			/// Freeze if needed and raise the LN, to the level of a trickling overflow if possible.
			/// </summary>
			Freeze,
			/// <summary>
			/// Control the temperature using the Heater and FTColdinger as needed.
			/// </summary>
			Regulate
		}
		public enum States
		{
			/// <summary>
			/// Coldfinger temperature is not being actively controlled.
			/// </summary>
			Standby,
			/// <summary>
			/// Warming coldfinger to ambient temperature.
			/// </summary>
			Thawing,
			/// <summary>
			/// Cooling the coldfinger using liquid nitrogen, workinig to reach Maintaining the maximum level liquid nitrogen.
			/// </summary>
			Freezing,
			/// <summary>
			/// Maintaining the maximum liquid nitrogen level, with a trickling overflow if possible.
			/// </summary>
			Frozen,
			/// <summary>
			/// Raising the LN level on the coldfinger.
			/// </summary>
			Regulating
		}


		public bool Frozen => State == States.Frozen;
		public double Temperature => Heater.Temperature;
		public double CFTemperature => Coldfinger.Temperature;


		double? AmbientTemperature;
		double ambient => AmbientTemperature ?? 22.0;



		public override States State
		{
			get
			{
				if (TargetState == TargetStates.Standby)
					return States.Standby;
				if (TargetState == TargetStates.Thaw)
					return States.Thawing;
				if (TargetState == TargetStates.Regulate)
					return States.Regulating;

				//else TargetState is Freeze
				if (Coldfinger.State == FTColdfinger.States.Raised)
					return States.Frozen;
				else
					return States.Freezing;
			}
		}


		/// <summary>
		/// Whether the heater is on or off.
		/// </summary>
		public bool IsOn => Heater.IsOn;

        /// <summary>
        /// Turn the device on.
        /// </summary>
        public bool TurnOn() { Regulate(); return true; }

        /// <summary>
        /// Turn the device off.
        /// </summary>
        public bool TurnOff()
        {
			if (Coldfinger.IsActivelyCooling)
				Freeze();
			else
				Standby();
            return true;
        }

        /// <summary>
        /// Turns the device on or off according to the parameter.
        /// </summary>
        /// <param name="on">true => on, false => off</param>
        public bool TurnOnOff(bool on)
        {
            if (on) return TurnOn();
            return TurnOff();
        }

        /// <summary>
        /// What to do with the hardware device when this instance is Stopped.
        /// </summary>
        public StopActions StopAction { get; set; } = StopActions.TurnOff;



		public void Standby()
		{
            HeaterOff();
            Coldfinger.Standby(); 
			ChangeState(TargetStates.Standby);
		}

		public void Thaw() => ChangeState(TargetStates.Thaw);

		public void Freeze() => ChangeState(TargetStates.Freeze);

		public void Regulate() => Regulate(Heater.Target.Setpoint);
		public void Regulate(double setpoint)
		{
			// override heater setpoint.
			Heater.SetSetpoint(setpoint);
			ChangeState(TargetStates.Regulate);
		}

		public void EnsureState(TargetStates state)
		{
			switch (state)
			{
				case TargetStates.Standby:
					Standby();
					break;
				case TargetStates.Thaw:
					Thaw();
					break;
				case TargetStates.Freeze:
					Freeze();
					break;
				case TargetStates.Regulate:
					Regulate();
					break;
			}
		}


		double heaterMax()
		{
			return Heater.Temperature < 0 & WireTempSensor.Temperature < WireTempLimit - 20 ?
				MaxHeaterPower :
				MaxWarmHeaterPower;

		}

		Heater.Devices heaterDevice()
		{
			return Setpoint > ambient ?
				Heater.Devices.VTC_WARM :
				Heater.Devices.VTC;
		}

		void configureHeater()
		{
			if (Heater.Target.DeviceType != heaterDevice())
				Heater.SetDevice(heaterDevice());
			if (Heater.Target.PowerMax != heaterMax())
				Heater.SetPowerMax(heaterMax());
		}

		bool heaterConfigured() => Heater.DeviceType == heaterDevice() && Heater.PowerMax == heaterMax();

		void HeaterOff()
		{
			if (Heater.IsOn)
			{
				Heater.TurnOff();
				updateTrickleValue(false);
			}
		}

		void manageHeaterAndColdfinger()
		{
			bool safeToOperateHeater = heaterConfigured();

			if (!Heater.Target.ManualMode)
			{
				if (Heater.Setpoint < Coldfinger.AirTemperature)
				{
                    Coldfinger.Raise();
					if (Coldfinger.Temperature > -150)
						safeToOperateHeater = false;
				}
				else
				{
					if (!Coldfinger.Thawed)
                        Coldfinger.Thaw();
				}
			}

			if (WireTempSensor.Temperature > WireTempLimit ||
				Temperature > WireTempLimit ||
				TopTempSensor.Temperature > WireTempLimit)
				safeToOperateHeater = false;

			if (!safeToOperateHeater)
			{
				HeaterOff();
			}
			else if (!Heater.IsOn)
			{
				Heater.TurnOn();
				updateTrickleValue(true);
			}
		}

		IActuatorOperation trickleOperation;
		void updateTrickleValue(bool heaterOn)
		{
			if (trickleOperation != null)
				trickleOperation.Value = heaterOn ? HeaterOnTrickleValue : HeaterOffTrickleValue;
		}

		protected override void ManageState()
		{
			configureHeater();

			switch (TargetState)
			{
				case TargetStates.Regulate:
					manageHeaterAndColdfinger();
					break;
				case TargetStates.Freeze:
					HeaterOff();
					Coldfinger.Raise();
					break;
				case TargetStates.Thaw:
					HeaterOff();
					if (Coldfinger.Thawed)
					{
						Coldfinger.Standby();
						Standby();
					}
					else
						Coldfinger.Thaw();
					break;
				case TargetStates.Standby:
					break;
				default:
					break;
			}
		}

		public override string ToString()
		{
			return $"{Name}: {State}" +
				Utility.IndentLines(
					$"\r\n{Heater}" +
					$"\r\n{Coldfinger}" +
					$"\r\n{WireTempSensor}" +
					$"\r\n{TopTempSensor}"
				);
		}
	}

	public class VTFlowChamber : VTColdfinger
	{
		protected override void Connect()
		{
			base.Connect();
			FlowChamber = Find<FlowChamber>(_flowChamberName);
		}

		[JsonProperty("FlowChamber")]
		string flowChamberName { get => FlowChamber?.Name; set => _flowChamberName = value; }
		string _flowChamberName;
		public FlowChamber FlowChamber { get; set; }
	}
}
