using HACS.Core;
using Newtonsoft.Json;
using System;
using Utilities;

namespace HACS.Components
{
	public class DigitalOutput : HacsComponent, IOnOff
	{
		#region Component Implementation

		[HacsConnect]
		protected virtual void Connect() =>
			Daq = Find<IDaq>(_daqName);

		[HacsInitialize]
        protected virtual void Initialize() =>
            TurnOnOff(IsOn);

		#endregion Component Implementation
		
		[JsonProperty("Daq")]
		string daqName { get => Daq?.Name; set => _daqName = value; }
		string _daqName;
        IDaq Daq { get; set; }

		[JsonProperty]
		public string Dio { get; set; }

		public Stopwatch sw = new Stopwatch();
		public long MillisecondsOn => IsOn ? MillisecondsInState : 0;
		public long MillisecondsOff => IsOn ? 0 : MillisecondsInState;
		public long MillisecondsInState => sw.ElapsedMilliseconds;

		#region IOnOff

		/// <summary>
		/// Whether the device is on or off.
		/// </summary>
		[JsonProperty]
		public bool IsOn { get; set; }

		/// <summary>
		/// Turn the device on.
		/// </summary>
		public bool TurnOn() => TurnOnOff(true);

		/// <summary>
		/// Turn the device off.
		/// </summary>
		public bool TurnOff() => TurnOnOff(false);

		/// <summary>
		/// Turns the device on or off according to the parameter.
		/// </summary>
		/// <param name="on">true => on, false => off</param>
		public bool TurnOnOff(bool on)
		{
			try
			{
				Daq.SetDO(Dio, on);
				IsOn = on;
				sw.Restart();
				StateChanged?.Invoke();
			}
			catch (Exception e) { Notice.Send(e.Message + ", " + e.ToString()); }
            return true;    // the requested action is always asserted, regardless of prior state
        }

        /// <summary>
        /// What to do with the hardware device when this instance is Stopped.
        /// </summary>
        public StopActions StopAction { get; set; } = StopActions.TurnOff;

		#endregion IOnOff

		public override string ToString()
		{
			return $"{Name}: {(IsOn ? "On" : "Off")}" +
				Utility.IndentLines($"\r\n({Daq.Name} Ch {Dio}, {MillisecondsInState/1000:0} seconds)");
		}
	}
}
