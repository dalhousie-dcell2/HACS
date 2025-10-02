using HACS.Core;
using Newtonsoft.Json;
using System.Collections.Generic;

namespace HACS.Components
{
	public class TubeFurnace : Controller, IOven
	{
		#region Component Implementation

		public static CachedList<TubeFurnace> List
		{
			get
			{
				if (_List == null) _List = new CachedList<TubeFurnace>();
				return _List;

			}
		}
		public static CachedList<TubeFurnace> _List;

		#endregion Component Implementation

		public virtual double Setpoint { get; }
        public virtual double Temperature { get; }

        /// <summary>
        /// Sets the desired furnace temperature.
        /// </summary>
        /// <param name="setpoint"></param>
        public virtual void SetSetpoint(double setpoint) { }

        /// <summary>
        /// Sets the Setpoint rate limit (deg/minute; 0 means no limit).
        /// This driver thereafter ramps the Setpoint
        /// to programmed levels at the given rate.
        /// </summary>
        /// <param name="degreesPerMinute"></param>
        public virtual void SetRampRate(double degreesPerMinute) { }

        /// <summary>
        /// Turns off the furnace.
        /// </summary>
        public virtual bool TurnOff() { return false; }

        /// <summary>
        /// Turns the furnace on.
        /// </summary>
        public virtual bool TurnOn() { return false; }

        /// <summary>
        /// Turns the furnace on or off according to the parameter.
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
        [JsonProperty]
        public StopActions StopAction { get; set; } = StopActions.None;
        
        /// <summary>
        /// Sets the furnace temperature and turns it on.
        /// </summary>
        /// <param name="setpoint">Desired furnace temperature (°C)</param>
        public virtual void TurnOn(double setpoint) { }

        /// <summary>
        /// Sets the furnace temperature and turns it on.
        /// If the furnace is on when the specified time elapses, it is turned off.
        /// </summary>
        /// <param name="setpoint">Desired furnace temperature (°C)</param>
        /// <param name="minutes">Maximum number of minutes to remain on</param>
        public virtual void TurnOn(double setpoint, double minutes) { }

        public virtual bool UseTimeLimit { get; set; }
        public virtual double TimeLimit { get; set; }

        /// <summary>
        /// True if the furnace is on, except during system startup, 
        /// when the returned value indicates whether the furnace 
        /// is supposed to be on, instead.
        /// </summary>
        public virtual bool IsOn { get; set; }

        public virtual double MinutesOn { get; }
        public virtual double MinutesOff { get; }
        public virtual double MinutesInState { get; }
    }
}