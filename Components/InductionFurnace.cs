using HACS.Core;
using Newtonsoft.Json;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text;
using System.Threading;
using Utilities;

namespace HACS.Components
{
	// UltraFlex Power Technologies
	// UPT-W10/180 Power Supply
	//     PN 0UFX-754-100-01
	//     Rev A40
	//     SN 1920-008071
	//     Rated Voltage 230 VAC +/- 10% 3-phase
	//     Rated Current max 31 A
	//     Rated Power max 11 kVA
	//     (Front panel displays UPT. W8/180 Rev 2.08 at boot-up)
	// with HS-8 Heating Station
	//     PN 1ACC-722-100-00
	//     Rev A20
	//     SN 1825-007294
	//     Max Input Current 40 A
	//
	// First PID settings from step test on star susceptor in air.
	//	Nominal max PV: 1650 degC
	//	nominal CO at max PV: 21 (%)
	//	initial CO: 10 (%)
	//	step CO: 15 (%)
	//	initial PV: 1287 degC
	//	final PV: 1453 degC
	//	Kc = 0.023
	//	Ci = 1.71569
	//	Cd = 0.0
	//	Cpr = 0.009
	//
	// Second PID settings from step test on smaller radius star
	// susceptor in vacuum. There is an axial crack about 30%
	// through the susceptor.
	//	Nominal max PV: 1650 degC
	//	nominal CO at max PV: 21 (%)
	//	initial CO: 11 (%)
	//	step CO: 12 (%)
	//	initial PV: 884 degC
	//	final PV: 911 degC
	//	Kc = 0.111
	//	Ci = 0.51838
	//	Cd = 0.1
	//	Cpr = 0.016
	//

	/// <summary>
	/// UltraFlex UPT-W10/180 Power Supply with HS-8 Heating Station
	/// </summary>
	public class InductionFurnace : TubeFurnace
	{
		#region HacsComponent Implementation

		[HacsConnect]
		protected virtual void Connect()
		{
			Pyrometer = Find<Pyrometer>(_pyrometerName);
			Pyrometer.StateChanged += PyrometerStateChanged;

			setpointRamp.GetOnOffState = getOnOffState;
			setpointRamp.GetProcessVariable = getTemperature;
			setpointRamp.MinimumStartValue = MinimumControlledTemperature;

			pid.GetSetpoint = getWorkingSetpoint;
			pid.GetProcessVariable = getTemperature;
			pid.UpdateControlOutput = SetPowerLevel;
		}

		protected override void Initialize()
		{
			if (LogEverything) Log.Record("Initializing...");
			ControlMode = ControlModes.Local;		// needed to ensure takeControl happens, regardless of settings file value
			ResponseProcessor = GetResponse;
			base.Initialize();
			if (LogEverything) Log.Record("Initialization complete");
		}

		[HacsStart]
		protected virtual void Start()
		{
			Stopping = false;

			responseThread = new Thread(ProcessResponses) { Name = $"{Name} ProcessResponses", IsBackground = true };
			responseThread.Start();

			stateThread = new Thread(StateLoop) { Name = $"{Name} StateLoop", IsBackground = true };
			stateThread.Start();
		}

		protected override void Stop()
		{
			Stopping = true;
			AutoOff();
			responseSignal.Set();
			stateSignal.Set();
			stoppedSignal.WaitOne();
			base.Stop();
		}

		ManualResetEvent stoppedSignal = new ManualResetEvent(true);

		public bool Stopped => stoppedSignal.WaitOne(0);
		protected bool Stopping { get; set; }


		#endregion HacsComponent Implementation


		#region Configuration properties

		[JsonProperty("Pyrometer")]
		string pyrometerName { get => Pyrometer?.Name; set => _pyrometerName = value; }
		string _pyrometerName;
		public Pyrometer Pyrometer { get; set; }

		[JsonProperty("State")]
		public TargetState Target { get; set; }

		[JsonProperty]
		Ramp setpointRamp { get; set; }

		[JsonProperty]
		pidControl pid { get; set; }

		[JsonProperty]
		public bool ManualControl { get; set; }

		/// <summary>
		/// The minimum power level
		/// </summary>
		[JsonProperty, DefaultValue(0)]
		public int MinimumPowerLevel { get; set; } = 0;

		/// <summary>
		/// The maximum power level
		/// </summary>
		[JsonProperty, DefaultValue(100)]
		public int MaximumPowerLevel { get; set; } = 100;

		/// <summary>
		/// The constant PowerLevel to be used to raise the furnace 
		/// temperature enough to be measured by the Pyrometer.
		/// </summary>
		[JsonProperty, DefaultValue(5)]
		public int BlindPowerLevel { get; set; } = 5;

		#endregion Configuration properties


		#region Physical device constants

		public char DeviceAddress { get; private set; } = '3';  // address of interface board in heat station
		public char HostAddress { get; private set; } = '4';    // address of this computer on the device's RS-485 bus

		public enum CommandCodes
		{
			HeatOn = (byte)'2',
			HeatOff = (byte)'3',
			SetPwr = (byte)'4',
			/// <summary>
			/// reset control board (e.g., after an error)
			/// </summary>
			ResetCB = (byte)'9',
			ReadData = (byte)'A',
			GetPwr = (byte)'B',
			GetErr = (byte)'E',
			SetMode = (byte)'L',   // TypeMod2 in the manual
			GetVoltage = (byte)'v',
			GetCurrent = (byte)'i',
			GetFreq = (byte)'f'
		}

		public enum ControlModes
		{
			/// <summary>
			/// Host computer operates induction heater;
			/// called "Control mode" in manual.
			/// </summary>
			Remote = 0x0,
			/// <summary>
			/// PSU front panel operates induction heater;
			/// called "Listening mode" in manual.
			/// </summary>
			Local = 0x01
		}

		public enum DataBits
		{
			// DataByte1 bits
			ReadyAuxRelay = 0x0200,         // 0000 0010 0000 0000 = 512
			HeatOnRelay = 0x0100,           // 0000 0001 0000 0000 = 256
			// DataByte2 bits
			RemPanelControl = 0x0080,       // 0000 0000 1000 0000 = 128	// not visible to remote panel?
			AuxFaultCleared = 0x0040,		// 0000 0000 0100 0000 =  64
			RemoteHeatOn = 0x0020,          // 0000 0000 0010 0000 =  32	// not visible to remote panel?
			ExternalHeatOn = 0x0010,        // 0000 0000 0001 0000 =  16
			ExternalHeatOff = 0x0008,       // 0000 0000 0000 1000 =   8
			FootSwitchPresent = 0x0004,     // 0000 0000 0000 0100 =   4
			FootSwitchOn = 0x0002,          // 0000 0000 0000 0010 =   2
			FootSwitchOff = 0x0001,         // 0000 0000 0000 0001 =   1
		}

		public enum ErrorCodes
		{
			Phase = 1,
			Current = 2,
			AutoTune = 5,
			Communication = 9,
			HighFreq = 21,
			LowFreq = 22,
			DCReg = 23,
			EUTemp = 27,
			EUWater = 28,
			Coolant = 29,
			HSTemp = 30,
			MissingPhase = 32,
			PowerSupply = 34,
			InterfaceBoard = 36,
			HighFrequencyLimit = 38,
			TankCapOver = 39,
			WaterFault1 = 45,
			EmergencyStop = 66,
			NotPresent = -1
		}

		public Dictionary<ErrorCodes, string> ErrorMessages = new Dictionary<ErrorCodes, string>()
		{
			{ ErrorCodes.Phase , "Primary V & I out of phase"},
			{ ErrorCodes.Current , "Output current exceeds the limit"},
			{ ErrorCodes.AutoTune , "AutoTune failed. Resonant frequency not found"},
			{ ErrorCodes.Communication , "Communication error between Panel and Control Board"},
			{ ErrorCodes.HighFreq , "Resonant frequency of tank circuit is above the high limit"},
			{ ErrorCodes.LowFreq , "Resonant frequency of tank circuit is below the low limit"},
			{ ErrorCodes.DCReg , "DC current of chopper exceeds the limit"},
			{ ErrorCodes.EUTemp , "Chopper/inverter heatsink overheated (> 70 °C)"},
			{ ErrorCodes.EUWater , "Inadequate coolant flow (< 2 L/min)"},
			{ ErrorCodes.Coolant , "Inadequate coolant flow (< 3 L/min)"},
			{ ErrorCodes.HSTemp , "Heat station overheated (> 70 °C)"},
			{ ErrorCodes.MissingPhase , "A mains power phase is missing"},
			{ ErrorCodes.PowerSupply , "Low voltage SMPS module failed"},
			{ ErrorCodes.InterfaceBoard , "Communication error between Panel and Interface Board"},
			{ ErrorCodes.HighFrequencyLimit , "Resonant frequency of tank circuit is above the high limit"},
			{ ErrorCodes.TankCapOver , "Tank capacitor bank voltage is over limit"},
			{ ErrorCodes.WaterFault1 , "Inadequate coolant flow (< 3 L/min)"},
			{ ErrorCodes.EmergencyStop , "Emergency Stop button is pressed"},
			{ ErrorCodes.NotPresent , "Furnace not found. Is it disconnected or turned off?"},
		};

		public string ErrorMessage() => ErrorMessage(Error);
		public string ErrorMessage(int errorCode)
		{
			try
			{
				if (errorCode == 0) return "";
				return ErrorMessages[(ErrorCodes)errorCode];
			}
			catch { return $"Unknown error code: {errorCode:X2}"; }
		}

		#endregion Physical device constants


		#region Class interface properties - Check the device state using these properties
		//
		// These properties expose the state of the physical
		// device to the class user.
		//

		#region TubeFurnace properties - overrides and additions

		/// <summary>
		/// True if the furnace is on.
		/// </summary>
		public override bool IsOn => !Disconnected && Device.Status != -1 && ((Device.Status & (int)DataBits.HeatOnRelay) != 0);
		public override double Temperature => Pyrometer?.Value ?? -999;
		public double getTemperature() => Temperature;
		public bool getOnOffState() => Target.IsOn;
		public int MinimumControlledTemperature => (int)(Pyrometer?.TemperatureRangeMinimum ?? 800);
		public override double Setpoint => ManualControl ? Target.PowerLevel : setpointRamp.Setpoint;
		public double WorkingSetpoint => ManualControl ? Target.PowerLevel : setpointRamp?.WorkingSetpoint ?? Setpoint;
		public double getWorkingSetpoint() => WorkingSetpoint;
		public Stopwatch StateStopwatch { get; set; } = new Stopwatch();
		public override double MinutesOn => IsOn ? MinutesInState : 0;
		public override double MinutesOff => IsOn ? MinutesInState : 0;
		public override double MinutesInState => StateStopwatch.Elapsed.TotalMinutes;
		public override double TimeLimit { get; set; }
		public override bool UseTimeLimit { get; set; }

		#endregion TubeFurnace properties - overrides and additions

		public bool Ready => (Device.Status & (int)DataBits.ReadyAuxRelay) != 0;

		/// <summary>
		/// Control Output value, in %.
		/// </summary>
		public int PowerLevel => Device.PowerLevel;

		public int Error => Device.Error;

		/// <summary>
		/// In "remote" control mode, the host computer operates the induction heater.
		/// In "local" control mode, the heater is managed by the physical control panel
		/// on the front of the Power Supply unit.
		/// (Apparently, this bit is masked by the induction furnace and not visible 
		/// to the remote computer.)
		/// </summary>
		bool remoteControl => (Device.Status & (int)DataBits.RemPanelControl) != 0;

		/// <summary>
		/// In "remote" control mode, the host computer operates the induction heater.
		/// In "local" control mode, the heater is managed by the physical control panel
		/// on the front of the Power Supply unit.
		/// </summary>
		[JsonProperty]
		public ControlModes ControlMode { get; set; } = ControlModes.Local;
		// => remoteControl ? ControlModes.Remote : ControlModes.Local;

		/// <summary>
		/// Inductor coil voltage
		/// </summary>
		public double CoilVoltage => Device.Voltage;

		/// <summary>
		/// Inductor coil current
		/// </summary>
		public double CoilCurrent => Device.Current;

		/// <summary>
		/// Inductor coil frequency
		/// </summary>
		public double CoilFrequency => Device.Frequency;

		#endregion Class interface properties


		#region Class interface methods -- Control the device using these functions
		//
		// These methods expose the functionality of the physical
		// device to the class user.
		//

		#region TubeFurnace methods - overrides and additions

		/// <summary>
		/// Sets the desired furnace temperature.
		/// </summary>
		/// <param name="setpoint"></param>
		public override void SetSetpoint(double setpoint)
		{
			ManualControl = setpoint > 0 && setpoint < MaximumPowerLevel;
			if (ManualControl)
				SetPowerLevel(setpoint);        // Manual mode; interpret setpoint as power level
			else
				setpointRamp.Setpoint = setpoint;
		}

		/// <summary>
		/// Sets the Setpoint rate limit (deg/minute; 0 means no limit).
		/// This driver thereafter ramps the Setpoint
		/// to programmed levels at the given rate.
		/// </summary>
		/// <param name="degreesPerMinute"></param>
		public override void SetRampRate(double degreesPerMinute)
		{ setpointRamp.Rate = degreesPerMinute; }

		/// <summary>
		/// Turns off the furnace.
		/// </summary>
		public override bool TurnOff()
		{
			if (!Target.IsOn) return false;
			Target.IsOn = false;
			AutoOff();
			stateSignal.Set();
			StateChanged?.Invoke();
			return true;
		}

		/// <summary>
		/// Turns the furnace on.
		/// </summary>
		public override bool TurnOn()
		{
			if (Target.IsOn) return false;
			Target.IsOn = true;
			AutoOn();
			stateSignal.Set();
			StateChanged?.Invoke();
			return true;
		}

		/// <summary>
		/// Sets the furnace temperature and turns it on.
		/// </summary>
		/// <param name="setpoint">Desired furnace temperature (°C)</param>
		public override void TurnOn(double setpoint)
		{
			SetSetpoint(setpoint);
			if (Setpoint == setpoint)
				TurnOn();
		}

		/// <summary>
		/// Sets the furnace temperature and turns it on.
		/// If the furnace is on when the specified time elapses, it is turned off.
		/// </summary>
		/// <param name="setpoint">Desired furnace temperature (°C)</param>
		/// <param name="minutes">Maximum number of minutes to remain on</param>
		public override void TurnOn(double setpoint, double minutes)
		{
			TimeLimit = minutes;
			UseTimeLimit = true;
			TurnOn(setpoint);
		}

		#endregion TubeFurnace methods - overrides and additions

		public void SetPowerLevel(double powerLevel)
		{
			powerLevel = Math.Round(powerLevel);
			//if (powerLevel > MaximumPowerLevel) powerLevel = MaximumPowerLevel;
			if (powerLevel > MaximumPowerLevel) return;		// ignore over-range power level request
			if (powerLevel < MinimumPowerLevel) powerLevel = MinimumPowerLevel;
			if (Target.PowerLevel != powerLevel)
			{
				Target.PowerLevel = (int)powerLevel;
				stateSignal.Set();
				StateChanged?.Invoke();
			}
		}

		public void ResetControlMode()
		{
			ControlMode = ControlModes.Local;
		}

		public override string ToString()
		{
			var sb = new StringBuilder($"{Name}: ");
			if (Temperature <= (Pyrometer?.TemperatureRangeMinimum ?? 200))
				sb.Append("≤");
			sb.Append($"{Temperature:0} °C");

			int powerLevel = PowerLevel;
			if (powerLevel > 0)
			{
				if (Target.PowerLevel == 0)
					powerLevel = 0;		// Heat is commanded off
				else if (Target.PowerLevel < 10)
					powerLevel = Target.IsOn ? (int)Math.Round(10 * dutyCycle) : Target.PowerLevel;
			}
			sb.Append($", {(Target.IsOn ? "On" : "Off")}{(IsOn ? " (Heating)" : "")}: {powerLevel}%");

			//sb.Append($"\r\nPowerLevel: {PowerLevel}%");
			//sb.Append($"\r\nTarget.PowerLevel: {Target.PowerLevel}%");
			//sb.Append($"\r\nfractional: {(fractional ? "yes" : "no")}");
			//sb.Append($"\r\nduty cycle: {dutyCycle} of 10%");

			sb.Append($"\r\n{Response}");
			sb.Append($"\r\nSP: {Setpoint:0} WSP: {WorkingSetpoint:0} Status: {Device.Status:X4} Error: {Error:X2}");
			if (Error != 0) sb.Append($"\r\n{ErrorMessage()}");
			
			return sb.ToString();
		}

		#endregion Class interface methods

		void PyrometerStateChanged() => StateChanged?.Invoke();

		#region State Manager

		Thread stateThread;
		AutoResetEvent stateSignal = new AutoResetEvent(false);

		public DeviceState Device = new DeviceState();

		string command;
		CommandCodes priorCommand => (CommandCodes)command[2];
		bool awaitingResponse = false;


		Stopwatch messageTimer = new Stopwatch();
		double onTime = 0;
		double offTime = 0;
		double dutyCycle => onTime == 0 ? 0 : onTime / (onTime + offTime);
		bool fractional => Target.IsOn && Target.PowerLevel > 0 && Target.PowerLevel < 10;
		[JsonProperty, DefaultValue(500)]
		public int PulseWidthTarget { get; set; } = 500;

		// state manager loop
		protected virtual void StateLoop()
		{
			stoppedSignal.Reset();
			string takeControl = EncodeCommand(CommandCodes.SetMode, (byte)ControlModes.Remote);
			string heatOn = EncodeCommand(CommandCodes.HeatOn);
			string heatOff = EncodeCommand(CommandCodes.HeatOff);
			string resetCB = EncodeCommand(CommandCodes.ResetCB);

			string checkStatus = EncodeCommand(CommandCodes.ReadData);
			string checkError = EncodeCommand(CommandCodes.GetErr, 0);
			string checkPower = EncodeCommand(CommandCodes.GetPwr);
			string checkVoltage = EncodeCommand(CommandCodes.GetVoltage);
			string checkCurrent = EncodeCommand(CommandCodes.GetCurrent);
			string checkFrequency = EncodeCommand(CommandCodes.GetFreq);

			// first things first
			command = checkStatus;

			var pulseTimer = new Stopwatch();

			int errorState = 0;
			bool signalReceived = false;
			try
			{
				messageTimer.Restart();
				while (!Stopping)
				{
					int timeout = IdleTimeout;
					if (!SerialDevice.Disconnected && SerialDevice.Idle)
					{

						if (!awaitingResponse)
						{							
							if (IsOn && UseTimeLimit && MinutesOn >= TimeLimit)
							{
								UseTimeLimit = false;
								TurnOff();
							}

							// If the induction furnace is in Remote mode and does not receive 
							// a communication for more than 2 seconds, it automatically switches
							// to local mode. This check triggers a takeControl command if
							// it's been more than 1.5 seconds since the last command was issued.
							if (SerialDevice.MillisecondsSinceLastTx > 1500)
								ControlMode = ControlModes.Local;

							var powerLevel = Target.PowerLevel;
							var dtPowerLevel = fractional ? 10 : Target.PowerLevel;	// device target power level

							if (fractional && ControlMode == ControlModes.Remote && PowerLevel == 10)
							{
								// Running completely blind, send a 10% PowerLevel pulse with
								// a duration to create a duty cycle that approximates the
								// desired fractional (<10%) Target.PowerLevel.
								var dc = powerLevel / 100.0 / 0.1;
								var onOffRatio = dc / (1 - dc);
								offTime = PulseWidthTarget / (onOffRatio > 1 ? 1 : onOffRatio);
								busyWait(offTime);
								Command(command = heatOn);
								Device.Status = 0xF100;
								messageTimer.Restart();
								onTime = offTime * onOffRatio;
								busyWait(onTime);
								Command(command = heatOff);
								Device.Status = 0xF000;     // make sure to query status when fractional control ends
								messageTimer.Restart();
								continue;

								void busyWait(double milliseconds)
								{
									pulseTimer.Restart();
									while (pulseTimer.ElapsedMilliseconds < milliseconds - 200)
									{
										if (messageTimer.ElapsedMilliseconds > 1000)	// keepalive
										{
											Command(command = checkStatus);
											messageTimer.Restart();
										}
										Thread.Sleep(100);
									}
									int remaining = Math.Max(0, (int)(milliseconds - pulseTimer.ElapsedMilliseconds));
									Thread.Sleep(remaining);
								}
							}
							else if (Device.Status < 0) // initial status check is needed
								command = checkStatus;
							else if (Error == -1)   // initial error check is needed
								command = checkError;
							else if (Error != 0 || errorState != 0)    // there was an error
							{
								if (errorState == 0)
								{
									// This can be a "normal" condition, when the system 
									// is not currently using the induction furnace
									if (LogEverything)
										Log.Record($"{Name} Error {Error:X2} detected: {ErrorMessage()}");
									// When some errors occur, the control mode reverts to local
									ControlMode = ControlModes.Local;
									errorState = 1;
								}
								if (errorState == 1)
								{
										command = heatOff;
										errorState = 2;
									}
								else if (errorState == 2)
									{
										command = resetCB;
										errorState = 3;
									}
								else if (errorState == 3)
								{
									command = checkStatus;
									errorState = 4;
								}
								else if (errorState == 4)
								{
									command = checkError;
									errorState = 0;
								}
							}
							else if (PowerLevel == -1)   // initial power level check is needed
								command = checkPower;

							else if (ControlMode != ControlModes.Remote)
								command = priorCommand == CommandCodes.SetMode ? checkStatus : takeControl;

							// Note: If the induction furnace is ever commanded to change power level while
							// it is on, it complies and does change the power level to the requested
							// value, but thereafter it always erroneously reports its PowerLevel to be 100%.
							// To obtain reliable power level reports, the power level can only be changed
							// when the furnace power is off.
							else if (IsOn && (Target.PowerLevel == 0 || PowerLevel != dtPowerLevel || !Target.IsOn || Pyrometer == null || Pyrometer.OverRange))
								command = priorCommand == CommandCodes.HeatOff ? checkStatus : heatOff;

							else if (PowerLevel != dtPowerLevel)
								command = priorCommand == CommandCodes.SetPwr ? checkPower :
									EncodeCommand(CommandCodes.SetPwr, (byte)dtPowerLevel);

							else if (!fractional && Target.IsOn && !IsOn)
								command = priorCommand == CommandCodes.HeatOn ? checkStatus : heatOn;

							else               // cycle status checks
							{
								switch (priorCommand)
								{
									case CommandCodes.ReadData: // (command was checkStatus)
										command = checkError;
										break;
									case CommandCodes.GetPwr:
										command = IsOn ? checkVoltage : checkStatus;
										break;
									case CommandCodes.GetVoltage:
										command = IsOn ? checkCurrent : checkStatus;
										break;
									case CommandCodes.GetCurrent:
										command = IsOn ? checkFrequency : checkStatus;
										break;
									case CommandCodes.GetErr:
										command = checkPower;
										break;
									case CommandCodes.GetFreq:
									default:
										command = IsOn ? checkPower : checkStatus;
										break;
								}
							}
						}
						pulseTimer.Stop();
						Command(command);
						messageTimer.Restart();
						awaitingResponse = true;
					}
					signalReceived = stateSignal.WaitOne(timeout);
				}
			}
			catch (Exception e)
			{
				if (LogEverything)
					Log.Record($"{Name} Exception in StateLoop(): {e}");
				else
					Notice.Send(e.ToString());
			}
			stoppedSignal.Set();
		}


		[JsonObject(MemberSerialization.OptIn)]
		public class TargetState
		{
			public ControlModes ControlMode => ControlModes.Remote;
			public bool IsOn { get; set; } = false;
			[JsonProperty]
			public int PowerLevel { get; set; }
		}

		public class DeviceState
		{
			// use invalid initial values so state manager knows to check
			public int PowerLevel { get; set; } = -1;
			public int PowerLimit { get; set; } = -1;
			public int Error { get; set; } = -1;
			/// <summary>
			/// Coil voltage
			/// </summary>
			public int Voltage { get; set; } = -1;
			/// <summary>
			/// Coil current
			/// </summary>
			public double Current { get; set; } = -1;
			/// <summary>
			/// Coil frequency
			/// </summary>
			public int Frequency { get; set; } = -1;
			public int Status { get; set; } = -1;

			/// <summary>
			/// Interface board revision
			/// </summary>
			public string IBRev { get; set; } = "";
		}

		#endregion State Manager


		#region Controller commands
		string EncodeCommand(CommandCodes commandCode, byte data, byte data2) => EncodeCommand(commandCode, new byte[] { data, data2 });
		string EncodeCommand(CommandCodes commandCode, byte data) => EncodeCommand(commandCode, new byte[] { data });
		string EncodeCommand(CommandCodes commandCode) => EncodeCommand(commandCode, new byte[] { });
		string EncodeCommand(CommandCodes commandCode, byte[] data)
		{
			var sb = new StringBuilder();
			sb.Append('S');
			sb.Append(DeviceAddress);
			sb.Append((char)commandCode);
			foreach (byte b in data)
				sb.Append(b.ToString("X2"));
			sb.Append(crc(sb).ToString("X2"));
			sb.Append('K');
			return sb.ToString();
		}

		int crc(StringBuilder sb)
		{
			int crc = 0;
			for (int i = 0; i < sb.Length; ++i)
				crc -= sb[i];
			crc &= 0xFF;                // is this ever needed?
			return crc;
		}

		#endregion


		#region Controller responses

		public string Response
		{
			get { return _Response; }
			set
			{
				lock (Response)
				{
					_Response = value;
					awaitingResponse = !DecodeResponse();
				}
				if (/* still */ awaitingResponse && LogEverything)
					Log.Record("Couldn't interpret Report");
				StateChanged?.Invoke();         // if nothing else, _Response changed
			}
		}
		string _Response = "";

		bool crcError(string msg)
		{
			var crcPos = msg.Length - 3;
			return msg.Substring(crcPos, 2) != crc(new StringBuilder(msg.Substring(0, crcPos))).ToString("X2");
		}

		int word(int msb, int lsb) => (msb << 8) | lsb;


		public bool DecodeResponse()
		{
			try
			{
				if (fractional && ControlMode == ControlModes.Remote && PowerLevel == 10)
					return true;	// accept the response, but ignore it

				var response = Response;
				var len = response.Length;
				// minimum valid response is $"S{HostAddress}{CommandCode}{crc:X2}K"
				if (response.Length < 6 ||
						response[0] != 'S' ||
						response[1] != HostAddress ||
						response[len - 1] != 'K' ||
						(CommandCodes)response[2] != priorCommand ||
						crcError(response)
					)
					return false;

				if (len == 6) return true;      // done

				bool isOn = IsOn;

				// decode response data
				var dataLen = len - 6;
				var sdata = response.Substring(3, dataLen);
				var nbytes = dataLen / 2;
				int[] data = new int[nbytes];
				for (int i = 0; i < nbytes; i++)
					data[i] = int.Parse(sdata.Substring(i + i, 2), System.Globalization.NumberStyles.HexNumber);

				switch (priorCommand)
				{
					case CommandCodes.ReadData:
						Device.Status = word(data[0], data[1]);
						break;
					case CommandCodes.GetPwr:
						Device.PowerLevel = data[0];
						Device.PowerLimit = data[1];
						break;
					case CommandCodes.GetErr:
						Device.Error = data[0];
						break;
					case CommandCodes.SetMode:
						ControlMode = ControlModes.Remote;
						Device.IBRev = $"{data[0] / 10:0.0}";
						break;
					case CommandCodes.GetVoltage:
						Device.Voltage = word(data[0], data[1]);
						break;
					case CommandCodes.GetCurrent:
						Device.Current = word(data[0], data[1]) / 10.0;
						break;
					case CommandCodes.GetFreq:
						Device.Frequency = word(data[0], data[1]);
						break;
					default:
						return false;
				}
				if (isOn != IsOn)
					StateStopwatch.Restart();

				return true;
			}
			catch (Exception e)
			{
				if (LogEverything) Log.Record(e.ToString());
				return false;
			}
		}

		#endregion


		#region Communications management

		Thread responseThread;
		AutoResetEvent responseSignal = new AutoResetEvent(false);
		ConcurrentQueue<string> responseQ = new ConcurrentQueue<string>();
		protected virtual void ProcessResponses()
		{
			string response;
			try
			{
				bool responseReceived = false;
				while (!Stopping)
				{
					if (responseReceived)
					{
						lock (responseQ) responseQ.TryDequeue(out response);
						Response = response;        // this assignment does stuff
					}
					responseReceived = responseSignal.WaitOne(ResponseTimeout);
				}
			}
			catch { }
		}

		// this runs in a SerialDevice thread
		void GetResponse(string s)
		{
			lock (responseQ) responseQ.Enqueue(s);
			responseSignal.Set();
		}

		#endregion


		#region Setpoint Ramping

		// TODO where to house this class? (it's not a HacsComponent, as is...)
		[JsonObject(MemberSerialization.OptIn)]
		public class Ramp
		{
			[JsonProperty]
			public double MinimumSetpoint { get; set; }
			[JsonProperty]
			public double MaximumSetpoint { get; set; }
			[JsonProperty]
			public double Setpoint
			{
				get { return _Setpoint; }
				set
				{
					if (value < MinimumSetpoint)
						value = MinimumSetpoint;
					if (value <= MaximumSetpoint)
					{
						_Setpoint = value;
						startNeeded = true;
					}
				}
			}
			double _Setpoint;
			bool startNeeded = true;

			/// <summary>
			/// E.g., Process variable units per per minute. Default is 10.
			/// </summary>
			[JsonProperty, DefaultValue(10.0)]
			public double Rate { get; set; } = 10.0;

			/// <summary>
			/// If the process variable differs from the working setpoint by
			/// this amount or more, the ramp is recalculated.
			/// </summary>
			[JsonProperty, DefaultValue(30.0)]
			public double MaxError { get; set; } = 30.0; // default is 3 times ramp rate

			public Func<bool> GetOnOffState { get; set; }
			public Func<double> GetProcessVariable { get; set; }
			public double MinimumStartValue { get; set; }
			public double StartValue;
			public Stopwatch StateStopwatch = new Stopwatch();

			public double WorkingSetpoint
			{
				get
				{
					double wsp = workingSetpoint();
					bool isOn = GetOnOffState();
					startNeeded = startNeeded ||
						(isOn && Math.Abs(GetProcessVariable() - wsp) > MaxError);
					if (startNeeded)
						StartRamp();
					if (!isOn)
					{
						if (StateStopwatch.IsRunning)
							StateStopwatch.Stop();
					}
                    else if (!StateStopwatch.IsRunning)
                    {
						StateStopwatch.Start();
					}

					return wsp;
				}
			}
			double workingSetpoint()
			{
				int dT = (int)Math.Round(StateStopwatch.Elapsed.TotalMinutes * Math.Abs(Rate));
				if (Setpoint > StartValue)
					return Math.Min(Setpoint, StartValue + dT);
				else
					return Math.Max(Setpoint, StartValue - dT);
			}

			void StartRamp()
			{
				StartValue = Math.Max(MinimumStartValue, GetProcessVariable());
				StateStopwatch.Restart();
				startNeeded = false;
			}
		}

		#endregion Setpoint Ramping


		#region Auto control

		Thread autoThread;
		ManualResetEvent autoSignal = new ManualResetEvent(false);

		public void AutoOn()
		{
			if (autoThread != null && autoThread.IsAlive) return;
			autoSignal.Reset();
			autoThread = new Thread(autoLoop) { Name = $"{Name} Auto Update Loop", IsBackground = true };
			autoThread.Start();
		}

		public void AutoOff() => autoSignal.Set();

		protected void autoLoop()
		{
			try
			{
				bool blind = true;      // can't see temperature

				bool stopAuto = false;
				while (!Stopping && !stopAuto)
				{
					if (Setpoint < MaximumPowerLevel)
                    {
						// manual mode; interpret Setpoint as power level
						SetPowerLevel(Setpoint);
                    }
					else if (Temperature <= MinimumControlledTemperature)
                    {
                        SetPowerLevel(BlindPowerLevel);
                        blind = true;
                    }
                    else
                    {
                        if (blind) pid.Reset();
                        pid.Update();
                        blind = false;
                    }
                    stopAuto = autoSignal.WaitOne(pid.MillisecondsUpdate);
                }
			}
			catch { }
		}

		// TODO where to house this class? (it's not a HacsComponent, as is...)
		// ... and what about the "using" code above?
		/// <summary>
		/// This PID is intended for temperature control.
		/// </summary>
		[JsonObject(MemberSerialization.OptIn)]
		public class pidControl
		{
			[JsonProperty]
			public double Kc { get; set; }       // Kc = controller gain
			[JsonProperty]
			public double Ci { get; set; }       // Ci = 1 / Ti (note: no Kc)
			[JsonProperty]
			public double Cd { get; set; }       // Cd = Kc * Td
			[JsonProperty]
			public double Cpr { get; set; }      // Cpr = 1 / gp  (= step test dCO/dPV)
			[JsonProperty]
			public int MillisecondsUpdate { get; set; } // cycle time

			[JsonProperty, DefaultValue(100.0)]
			public double COLimit { get; set; } = 100.0;        // %

			/// <summary>
			/// The PV value the plant tends to when CO is 0.
			/// </summary>
			[JsonProperty, DefaultValue(0.0)]
			public double ReferencePoint { get; set; } = 0.0;

			public double priorPv;
			public double integral;

			public Func<double> GetSetpoint;
			public Func<double> GetProcessVariable;
			public Action<double> UpdateControlOutput;

			public void Reset()
			{
				priorPv = GetProcessVariable();
				integral = -1;      // trigger a preset
			}

			public void Update()
			{
				double pv = GetProcessVariable();
				double co = Kc * (GetSetpoint() - pv);        // the p term

				// The derivative term is meaningless on the first 
				// pass. Set priorPV = pv when entering auto mode.
				co += Cd * (priorPv - pv);               // add the d term

				// Ideally, the integral term always equals the co that
				// corresponds to the current pv.
				// Set integral to -1 when entering auto mode, to
				// trigger a preset.
				if (co > COLimit || integral < 0.0)
					integral = Cpr * (pv - ReferencePoint);
				else
					integral += Ci * co;     // Note: Kc is in co; Ci should not include it

				co += integral;                         // add the i term
				if (co < 0.0) co = 0.0;
				if (co > COLimit) co = COLimit;
				priorPv = pv;
				UpdateControlOutput?.Invoke(co);
			}
		}

		#endregion Auto control
	}
}
