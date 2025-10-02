using HACS.Core;
using Newtonsoft.Json;
using System;
using System.ComponentModel;
using System.Text;
using Utilities;

namespace HACS.Components
{
	public class Heater : DynamicQuantity, IHeater
	{
		#region Component Implementation
        
		[HacsConnect]
		protected virtual void Connect()
        {
			Controller = Find<ThermalController>(_controllerName);
            Controller?.Connect(this);
        }

		#endregion Component Implementation

		public enum Devices { CFFurnace, VTC, VTC_WARM, HT470  }
		public enum Modes { Off, Manual, Auto }
		public enum Error
		{
			None = 0,			// No Error
			PV = 1,				// PV out of range
			Channel = 2,		// invalid heater number
			Command = 4,		// unrecognized command from rs232
			Setpoint= 8,		// setpoint out of range
			CO = 16,			// control output power level out of range
			DataLog = 32,		// datalogging time interval out of range
			BufOvfl = 64,		// RS232 input buffer overflow
			TCChannel = 128,	// invalid thermocouple selected
			TCType = 256,		// invalid thermocouple type
			DevType = 512,		// invalid device type
			CRC = 1024,			// RS232 CRC error
			ADC = 2048,			// adc out of range
			COMAX = 4096,		// control output limit out of range
			NoTC = 8092			// PID commanded on heater with no thermocouple
		}

		// Heater Report
		//           1         2         3         4         5         6
		// 0123456789012345678901234567890123456789012345678901234567890
		// C DM TCT _POWER POWMAX SETP __TEMP ___CJT Error
		// # ## ### ###.## ###.## #### ####.# ####.# #####
		public static string ReportHeader = "C DM TCT _POWER POWMAX SETP __TEMP ___CJT Error\r\n";
		public static int ReportLength = ReportHeader.Length;	// line terminator included
		public int ReportsReceived { get; private set; }

		string _Report;
		
		public string Report
		{
			get { return _Report; }
			set
			{
				_Report = value;
				interpretReport();
				ReportsReceived++;
				Update();
				StateChanged?.Invoke();
			}
		}

		[JsonProperty("Controller")]
		string controllerName { get => Controller?.Name; set => _controllerName = value; }
		string _controllerName;
		public ThermalController Controller { get; set; }

		[JsonProperty, DefaultValue(-1)]
		public int Channel { get; set; }

		[JsonProperty("Configuration")]
		public HeaterConfig Target { get; set; }

		#region Device State

		public Devices DeviceType { get; private set; }
		public Modes Mode { get; private set; }

		public double PowerMax { get; private set; }
		public double ControlOutput { get; private set; }
		public double Setpoint { get; private set; }

		public double Temperature => Value;

		public int TCChannel { get; private set; }
		public ThermocoupleTypes TCType { get; private set; }

		public double MuxTemperature { get; private set; }
		public int Errors { get; private set; }

		#endregion Device State

		bool interpretReport()
		{
			try
			{
				//           1         2         3         4         5         6
				// 0123456789012345678901234567890123456789012345678901234567890
				// C DM TCT _POWER POWMAX SETP __TEMP ___CJT Error
				// # ## ### ###.## ###.## #### ####.# ####.# #####
				DeviceType = (Heater.Devices)int.Parse(_Report.Substring(2, 1));
				Mode = (Heater.Modes)int.Parse(_Report.Substring(3, 1));
				ControlOutput = double.Parse(_Report.Substring(9, 6));
				PowerMax = double.Parse(_Report.Substring(16, 6));
				Setpoint = int.Parse(_Report.Substring(23, 4));
				base.Update(double.Parse(_Report.Substring(28, 6)));
				TCChannel = int.Parse(_Report.Substring(5, 2));
				TCType = (ThermocoupleTypes)int.Parse(_Report.Substring(7, 1));
				MuxTemperature = double.Parse(_Report.Substring(35, 6));
				Errors = int.Parse(_Report.Substring(42, 5));
				return true;
			}
			catch { return false; }
		}

		public void SetDevice(Heater.Devices deviceType)
		{
			Target.DeviceType = deviceType;
			Update();
		}

		public void SelectThermocouple(int tCChannel)
		{
			Target.TCChannel = tCChannel;
			Update();
		}

		public void SetThermocoupleType(ThermocoupleTypes tcType)
		{
			Target.TCType = tcType;
			Update();
		}

		public void SetPowerMax(double powerMax)
		{
			Target.PowerMax = powerMax;
			Update();
		}

		public void SetSetpoint(double setpoint)
		{
			Target.Setpoint = setpoint;
			Update();
		}

		#region IOnOff

		public bool IsOn => Mode != Modes.Off;

		public bool TurnOn()
		{
			Target.On = true;
			Update();
            return true;
		}

		public void TurnOn(double setpoint)
		{
			Target.Setpoint = setpoint;
			Target.On = true;
			Update();
		}

		public bool TurnOff()
		{
			Target.On = false;
			Update();
            return true;
		}

        /// <summary>
        /// Turns the heater on or off according to the parameter.
        /// </summary>
        /// <param name="on">true => on, false => off</param>
        public virtual bool TurnOnOff(bool on)
        {
            if (on) return TurnOn();
            return TurnOff();
        }

        /// <summary>
        /// What to do with the hardware device when this instance is Stopped.
        /// </summary>
        public StopActions StopAction { get; set; } = StopActions.None;

		#endregion IOnOff

		/// <summary>
		/// Set the operating mode to Auto.
		/// </summary>
		public void Auto()
		{
			Target.ManualMode = false;
			Update();
		}

        /// <summary>
        /// Set the operating mode to Manual.
        /// </summary>
		public void Manual()
		{
			Target.ManualMode = true;
			Update();
		}

		public void Manual(double powerLevel)
		{
			Target.Setpoint = powerLevel;
			Target.ManualMode = true;
			Update();
		}

		public void Hold()
		{
			Manual(ControlOutput);
		}

		public void Update()
		{
			if (!Initialized || ReportsReceived == 0) return;

			if (DeviceType != Target.DeviceType)
				Controller.Command($"n{Channel} d{(int)Target.DeviceType}");
			else if (TCChannel != Target.TCChannel)
				Controller.Command($"n{Channel} tc{Target.TCChannel}");
			else if (TCType != Target.TCType)
				Controller.Command($"tn{Target.TCChannel} tt{(int)Target.TCType}");
			else if (PowerMax != Target.PowerMax)
				Controller.Command($"n{Channel} x{Target.PowerMax:0.00}");
			else if (!Target.On && Mode != Modes.Off)
				Controller.Command($"n{Channel} 0");
			else if (Target.ManualMode && Math.Round(ControlOutput - Target.Setpoint, 2) != 0)
				Controller.Command($"n{Channel} m{Target.Setpoint:0.00}{(Target.On ? "" : " 0")}");
			else if (Target.ManualMode && Target.On && Mode != Modes.Manual)
				Controller.Command($"n{Channel} m");
			else if (!Target.ManualMode && Setpoint != (int)Target.Setpoint)
				Controller.Command($"n{Channel} s{(int)Target.Setpoint}");
			else if (!Target.ManualMode && Target.On && Mode != Modes.Auto)
				Controller.Command($"n{Channel} a");
			else
				return;

			Controller.Command($"n{Channel} r");
		}

		public override string ToString()
		{
			var sb = new StringBuilder($"{Name}:");
			if (Target.ManualMode)
				sb.Append($" {ControlOutput} %");
			else
				sb.Append($" {Temperature} {UnitSymbol}");
			sb.Append($", {(IsOn ? "On" : "Off")}");

			var sb2 = new StringBuilder();
			sb2.Append($"\r\n{ReportHeader}{Report}");
			sb2.Append($"\r\n({Controller.Name} Ch {Channel})");
			return sb.Append(Utility.IndentLines(sb2.ToString())).ToString();
		}
	}

    [JsonObject(MemberSerialization.OptIn)]
	public class HeaterConfig
	{
        [JsonProperty]
		public Heater.Devices DeviceType { get; set; }

		[JsonProperty, DefaultValue(-1)]
		public int TCChannel { get; set; }

        [JsonProperty]
        public ThermocoupleTypes TCType { get; set; }

        [JsonProperty]
        public double PowerMax { get; set; }

        [JsonProperty]
        public double Setpoint { get; set; }

        [JsonProperty]
        public bool On { get; set; }

        [JsonProperty]
        public bool ManualMode { get; set; }
	}
}
