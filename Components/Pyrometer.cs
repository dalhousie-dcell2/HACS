using HACS.Core;
using Newtonsoft.Json;


namespace HACS.Components
{
    /// <summary>
    /// A base class for Pyrometers
    /// </summary>
    public class Pyrometer : DynamicQuantity, ITemperature, IOnOff
    {
        #region Class interface properties - Check the device state using these properties and methods
        //
        // These properties expose the state of the physical
        // device to the class user.
        //
        public virtual bool Ready => true;
        public double Temperature => Value;
        public virtual bool IsOn => false;
        public virtual double TemperatureRangeMinimum => -1;
        public virtual double TemperatureRangeMaximum => -1;

        #endregion Class interface properties - Check the device state using these properties and methods

        #region Class interface methods -- Control the device using these functions
        //
        // These methods expose the functionality of the physical
        // device to the class user.
        //

        /// <summary>
        /// Turns the aiming laser on.
        /// </summary>
        /// <returns>True if it wasn't already on.</returns>
        public virtual bool TurnOn() => false;

        /// <summary>
        /// Turns the aiming laser off.
        /// </summary>
        /// <returns>True if it wasn't already off.</returns>
        public virtual bool TurnOff() => false;

        /// <summary>
        /// Turns the aiming laser on or off according to the parameter.
        /// </summary>
        /// <param name="on">true => on, false => off</param>
        public virtual bool TurnOnOff(bool on)
        {
            if (on) return TurnOn();
            return TurnOff();
        }

        /// <summary>
        /// What to do with the aiming laser when this instance is Stopped.
        /// </summary>
        [JsonProperty]
        public virtual StopActions StopAction { get; set; } = StopActions.TurnOff;

        #endregion Class interface methods
    }
}
