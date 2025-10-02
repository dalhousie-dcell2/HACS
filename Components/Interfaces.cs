using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Utilities;
using HACS.Core;
using System.Drawing;

namespace HACS.Components
{
	public interface IValue : INamedObject
	{
		/// <summary>
		/// A numeric representation of an object.
		/// </summary>
		double Value { get; }
	}

	public interface ITemperature : INamedObject
	{
		double Temperature { get; }
	}
	public interface IPressure : INamedObject
	{
		double Pressure { get; }
	}

	public interface IThermometer : INamedObject
	{
		/// <summary>
		/// The device temperature.
		/// </summary>
		DynamicQuantity Temperature { get; }
	}

	public interface IManometer : INamedObject
	{
		/// <summary>
		/// The pressure detected by the device.
		/// </summary>
		DynamicQuantity Pressure { get; }
	}

	public interface IOnOff
	{
		/// <summary>
		/// Whether the device is on or off.
		/// </summary>
		bool IsOn { get; }

		/// <summary>
		/// Turn the device on.
		/// </summary>
		bool TurnOn();

		/// <summary>
		/// Turn the device off.
		/// </summary>
		bool TurnOff();

		/// <summary>
		/// Turns the device on or off according to the parameter.
		/// </summary>
		/// <param name="on">true => on, false => off</param>
		bool TurnOnOff(bool on);

		/// <summary>
		/// What to do with the hardware device when this instance is Stopped.
		/// </summary>
		StopActions StopAction { get; set; }
	}

	public interface ISetpoint
	{
		/// <summary>
		/// A target value for an automatically controlled device.
		/// </summary>
		double Setpoint { get; }

		/// <summary>
		/// Sets the device's setpoint to the given value.
		/// </summary>
		/// <param name="setpoint"></param>
		void SetSetpoint(double setpoint);
	}

	public interface IControlOutput
	{
		/// <summary>
		/// The device's controlled output, e.g., power level.
		/// </summary>
		double ControlOutput { get; } // Control Output
	}

	/// <summary>
	/// A device that autonomously controls an output to maintain a sensed value at a given setpoint.
	/// </summary>
	public interface IAuto : IOnOff, ISetpoint
	{
		/// <summary>
		/// Turns the device on with the given setpoint.
		/// </summary>
		/// <param name="setpoint"></param>
		void TurnOn(double setpoint);
	}

	/// <summary>
	/// An automatic device that can be operated in manual mode.
	/// </summary>
	public interface IAutoManual : IAuto, IControlOutput
	{
		/// <summary>
		/// Set the operating mode to Auto.
		/// The ControlOutput is managed by the device to produce a desired setpoint.
		/// </summary>
		void Auto();

		/// <summary>
		/// Set the operating mode to Manual.
		/// The ControlOutput is set to a fixed value by the operator.
		/// </summary>
		void Manual();

		/// <summary>
		/// Set the control output to the provided setting and enter Manual mode. 
		/// </summary>
		/// <param name="controlOutput">control output value</param>
		void Manual(double controlOutput);

		/// <summary>
		/// Enter Manual mode, keeping the control output at its current value.
		/// </summary>
		void Hold();
	}

	/// <summary>
	/// A device capable of automatic temperature control.
	/// </summary>
	public interface IOven : ITemperature, IAuto { }

	public interface IHeater : IOven, IAutoManual { }

	public interface IOperatable : IHacsComponent
	{
		/// <summary>
		/// A list of the operations or actions a device can perform.
		/// </summary>
		List<string> Operations { get; }

		/// <summary>
		/// Make the device do the requested operation.
		/// </summary>
		/// <param name="operation"></param>
		void DoOperation(string operation);
	}

	public interface IActuatorOperation : INamedObject
	{
		/// <summary>
		/// Actuator position or movement amount.
		/// </summary>
		int Value { get; set; }

		/// <summary>
		/// Whether Value is a movement amount (i.e., not a position).
		/// </summary>
		bool Incremental { get; set; }

		/// <summary>
		/// A space-delimited list of controller commands.
		/// </summary>
		string Configuration { get; set; }
	}

	public interface IActuator : IOperatable
	{
		/// <summary>
		/// Whether the actuator is currently being operated by the controller.
		/// </summary>
		bool Active { get; set; }

		/// <summary>
		/// The currently requested actuator operation.
		/// </summary>
		IActuatorOperation Operation { get; set; }

		/// <summary>
		/// Whether the actuator has been configured for the current operation.
		/// </summary>
		bool Configured { get; }

		/// <summary>
		/// Whether the actuator is currently moving.
		/// </summary>
		bool InMotion { get; }

		/// <summary>
		/// Whether actuator motion is inhibited by a programmed stop condition (e.g., limit detected, overcurrent, etc.).
		/// </summary>
		bool MotionInhibited { get; }

		/// <summary>
		/// The actuator has received a stop request while performing an operation.
		/// </summary>
		bool Stopping { get; }

		/// <summary>
		/// The actuator motion is complete.
		/// </summary>
		bool Stopped { get; }

		/// <summary>
		/// The actuator has no pending operations.
		/// </summary>
		bool Idle { get; }

		/// <summary>
		/// Wait until the actuator has no pending operations.
		/// </summary>
		void WaitForIdle();
	}

	public interface IValve : IOperatable
	{
		/// <summary>
		/// The state of the valve (e.g., Opened, Closed, Unknown, etc.).
		/// </summary>
		ValveStates ValveState { get; }

		/// <summary>
		/// Whether the valve's controller is ready to accept commands.
		/// </summary>
		bool Ready { get; }

		/// <summary>
		/// Whether the valve is fully open.
		/// </summary>
		bool IsOpened { get; }

		/// <summary>
		/// Whether the valve is fully closed.
		/// </summary>
		bool IsClosed { get; }

		/// <summary>
		/// Issue an open command for the valve.
		/// </summary>
		void Open();

		/// <summary>
		/// Issue a close command for the valve.
		/// </summary>
		void Close();

		/// <summary>
		/// Wait until the valve has no pending operations.
		/// </summary>
		void WaitForIdle();

		/// <summary>
		/// Open the valve and wait for the operation to complete.
		/// </summary>
		void OpenWait();

		/// <summary>
		/// Close the valve and wait for the operation to complete.
		/// </summary>
		void CloseWait();

		/// <summary>
		/// Give the valve a light workout.
		/// </summary>
		void Exercise();
	}

	/// <summary>
	/// A valve with a more precise actuator (e.g., a flow metering valve).
	/// </summary>
	public interface IXValve : IValve
	{
		/// <summary>
		/// Absolute position "Value"
		/// </summary>
		int Position { get; }

		/// <summary>
		/// Lowest valid position value.
		/// </summary>
		int PositionMin { get; set; }

		/// <summary>
		/// Highest valid position value.
		/// </summary>
		int PositionMax { get; set; }

		/// <summary>
		/// Position at which the valve is in the opened state.
		/// </summary>
		int OpenedValue { get; set; }

		/// <summary>
		/// Position at which the valve is in the closed state.
		/// </summary>
		int ClosedValue { get; set; }

		/// <summary>
		/// Number of distinct positions in one turn.
		/// </summary>
		int OneTurn { get; set; }

		/// <summary>
		/// Positional difference between Closed and the current-limited stop.
		/// </summary>
		int ClosedOffset { get; set; }

		/// <summary>
		/// Current limit, in milliamps, used for coarse movements during calibration.
		/// </summary>
		int CoarseCurrentLimit { get; set; }

		/// <summary>
		/// Current limit, in milliamps, used for fine movements during calibration.
		/// </summary>
		int FineCurrentLimit { get; set; }

		/// <summary>
		/// Automatically determine the valve's closed position.
		/// </summary>
		void Calibrate();
	}

	public interface IDynamicQuantity : IHacsComponent, IValue
	{
		/// <summary>
		/// The symbol representation of the value's units.
		/// </summary>
		string UnitSymbol { get; set; }

		/// <summary>
		///  The smallest meaningful (detectable) difference from zero.
		/// </summary>
		double Sensitivity { get; set; }

		/// <summary>
		/// The rate at which the value is changing (units per second).
		/// </summary>
		RateOfChange RoC { get; set; }

		/// <summary>
		/// Whether the value is stable.
		/// </summary>
		bool IsStable { get; }

		/// <summary>
		/// Whether the value is falling.
		/// </summary>
		bool IsFalling { get; }

		/// <summary>
		/// Whether the value is rising.
		/// </summary>
		bool IsRising { get; }

        /// <summary>
        /// Updates Value by incorporating a new reading.
        /// </summary>
        /// <param name="value">The new value.</param>
        /// <returns></returns>
        double Update(double value);
	}

    public interface IMeter : IDynamicQuantity
    {
		IDaq Daq { get; }

        #region required by DAQ device

        /// <summary>
        /// DAQ analog input channel number.
        /// </summary>
        int Channel { get; }

        /// <summary>
        /// Analog input mode (single-ended or differential).
        /// </summary>
        AiModes AiMode { get; }

        /// <summary>
        /// Method for receiving the voltage values acquired from the DAQ channel.
        /// </summary>
        /// <param name="voltage"></param>
        /// <returns></returns>
        double UpdateVoltage(double voltage);

        /// <summary>
        /// Maximum positive voltage the connected device will deliver to the DAQ channel.
        /// Must not exceed DAQ's analog input voltage limits.
        /// Negative input voltages require Differential analog input mode. (TODO: right?)
        /// </summary>
        double MaxVoltage { get; }

        #endregion required by DAQ device

        /// <summary>
        /// The voltage detected at the associated DAQ analog input, after any digital filter is applied.
        /// </summary>
        double Voltage { get; }
	}

    public interface IDaq : INamedObject
    {
        /// <summary>
        /// The DAQ is initialized, all threads are alive, data has been received, and there is no error.
        /// </summary>
        bool IsUp { get; }

        /// <summary>
        /// The DAQ stream thread is running.
        /// </summary>
        bool IsStreaming { get; }

        /// <summary>
        /// DAQ stream data has been received.
        /// </summary>
        bool DataAcquired { get; }

        /// <summary>
        /// Full channel scans per second.
        /// </summary>
        int ScanFrequency { get; }

        /// <summary>
        /// Sets the specified analog output voltage to the given value.
        /// </summary>
        /// <param name="channel"></param>
        /// <param name="outputVoltage"></param>
        void SetAO(int channel, double outputVoltage);

        /// <summary>
        /// Sets the specified digital output to the requested state.
        /// </summary>
        void SetDO(string channelID, bool on);

        /// <summary>
        /// Configures a DAQ analog input, adds it to the scan list, 
        /// and links it to the meter's UpdateVoltage method.
        /// </summary>
        /// <param name="meter"></param>
        void Connect(IMeter meter);

		/// <summary>
		/// A string describing the error, or null if there is no error. This 
		/// value persists until cleared, even if the fault is gone before then.
		/// </summary>
		string Error { get; }

        /// <summary>
        /// Resets Error to default.
        /// </summary>
        void ClearError();
    }

    public interface IAnalogOutput
    {
        /// <summary>
        /// Programs the associated DAQ analog output voltage to the given value.
        /// </summary>
        /// <param name="voltage"></param>
        void SetOutput(double voltage);
    }

    public interface IDigitalOutput : IOnOff
	{
		IDaq Daq { get; }
	}

	public interface IChamber : IHacsComponent, IManometer, IThermometer
	{
		double MilliLiters { get; }
	}
	public interface IController
    {
    }

    public interface ISampleOwner : INamedObject
    {
        Dictionary<string, Sample> Samples { get; set; }
        Dictionary<string, ProcessSequence> ProcessSequences { get; set; }
        InletPort SelectedInletPort { get; set; }
    }

    public interface IIonGauge : IDynamicQuantity, IOnOff
    {
        bool Valid { get; }
        int Error { get; }
        bool Auto { get; set; }

    }


}
