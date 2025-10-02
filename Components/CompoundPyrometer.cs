using HACS.Core;
using Newtonsoft.Json;
using System.Text;
using Utilities;


namespace HACS.Components
{
    /// <summary>
    /// A virtual pyrometer composed of two physical devices.
    /// </summary>
    public class CompoundPyrometer : Pyrometer
    {
        #region HacsComponent Implementation

        [HacsConnect]
        protected virtual void Connect()
        {
            PyrometerLow = Find<Pyrometer>(_pyrometerLowName);
            PyrometerHigh = Find<Pyrometer>(_pyrometerHighName);

            if (PyrometerLow != null) PyrometerLow.StateChanged += UpdateFromLow;
            if (PyrometerHigh != null) PyrometerHigh.StateChanged += UpdateFromHigh;
        }

        #endregion HacsComponent Implementation

        #region Configuration properties

        [JsonProperty("PyrometerLow")]
        string pyrometerLowName { get => PyrometerLow?.Name; set => _pyrometerLowName = value; }
        string _pyrometerLowName;
        public Pyrometer PyrometerLow { get; set; }

        [JsonProperty("PyrometerHigh")]
        string pyrometerHighName { get => PyrometerHigh?.Name; set => _pyrometerHighName = value; }
        string _pyrometerHighName;
        public Pyrometer PyrometerHigh { get; set; }

        #endregion Configuration properties

        #region Class interface properties - Check the device state using these properties and methods
        //
        // These properties expose the state of the physical
        // device to the class user.
        //
        public override bool Ready => PyrometerLow.Ready && PyrometerHigh.Ready;
        public override double TemperatureRangeMinimum => PyrometerLow?.TemperatureRangeMinimum ?? PyrometerHigh?.TemperatureRangeMinimum ?? double.MaxValue;
        public override double TemperatureRangeMaximum => PyrometerHigh?.TemperatureRangeMaximum ?? PyrometerLow?.TemperatureRangeMaximum ?? double.MinValue;
        public override bool OverRange => Temperature >= TemperatureRangeMaximum;
        public override bool UnderRange => Temperature <= TemperatureRangeMinimum;
        public override bool IsOn => (PyrometerLow?.IsOn ?? true) && (PyrometerHigh?.IsOn ?? true);

        #endregion Class interface properties - Check the device state using these properties and methods


        #region Class interface methods -- Control the device using these functions
        //
        // These methods expose the functionality of the physical
        // device to the class user.
        //

        /// <summary>
        /// Turns the aiming laser(s) on.
        /// </summary>
        /// <returns>True if it wasn't already on.</returns>
        public override bool TurnOn()
        {
            if (IsOn) return false;
            PyrometerLow?.TurnOn();
            PyrometerHigh?.TurnOn();
            return true;
        }

        /// <summary>
        /// Turns the aiming laser off.
        /// </summary>
        /// <returns>True if it wasn't already off.</returns>
        public override bool TurnOff()
        {
            if (!IsOn) return false;
            PyrometerLow?.TurnOff();
            PyrometerHigh?.TurnOff();
            return true;
        }

        /// <summary>
        /// Turns the aiming laser on or off according to the parameter.
        /// </summary>
        /// <param name="on">true => on, false => off</param>
        public override bool TurnOnOff(bool on)
        {
            if (on) return TurnOn();
            return TurnOff();
        }

        /// <summary>
        /// What to do with the aiming laser when this instance is Stopped.
        /// </summary>
        [JsonProperty]
        public override StopActions StopAction { get; set; } = StopActions.TurnOff;


        public override string ToString()
        {
            var sb = new StringBuilder($"{Name}:");
            sb.Append($" {(UnderRange ? "<" : OverRange ? ">" : "")}{Temperature:0.0} {UnitSymbol}");
            sb.Append($", {(IsOn ? "Laser On" : "Laser Off")}");

            var sb2 = new StringBuilder();
            sb2.Append($"\r\n{PyrometerLow?.Name ?? "PyrometerLow"} temperature: {PyrometerLow?.Temperature:0} °C");
            sb2.Append($"\r\n{PyrometerHigh?.Name ?? "PyrometerHigh"} temperature: {PyrometerHigh?.Temperature:0} °C");
            sb2.Append($"\r\nTemperature range: {TemperatureRangeMinimum:0}..{TemperatureRangeMaximum:0} °C");

            return sb.Append(Utility.IndentLines(sb2.ToString())).ToString();
        }

        #endregion Class interface methods


        bool inRange(Pyrometer p) => !p.OverRange && !p.UnderRange;

        void UpdateFromLow() => UpdateTemperature(PyrometerLow);
        void UpdateFromHigh() => UpdateTemperature(PyrometerHigh);

        void UpdateTemperature(Pyrometer p)
        {
            if (!Initialized) return;

            var otherPyrometer = p == PyrometerLow ? PyrometerHigh : PyrometerLow;
            if (otherPyrometer == null || !otherPyrometer.Ready)
            {
                Update(p.Temperature);
            }
            else if (!inRange(otherPyrometer))
            {
                if ((p == PyrometerLow && PyrometerHigh.UnderRange) ||
                    (p == PyrometerHigh && PyrometerLow.OverRange))
                {
                    Update(p.Temperature);
                }
            }
            else if (inRange(p))
            {
                if (PyrometerLow.TemperatureRangeMaximum < PyrometerHigh.TemperatureRangeMinimum)
                {
                    // Hmm...there is no range overlap, so they shouldn't both be in range.
                    // Accept the latest value as correct.
                    Update(p.Temperature);
                }
                else
                {
                    var tLo = PyrometerLow.Temperature;
                    var tHi = PyrometerHigh.Temperature;

                    // "weight" the two readings to produce a composite temperature
                    var wLo = PyrometerLow.TemperatureRangeMaximum - tLo;
                    var wHi = tHi - PyrometerHigh.TemperatureRangeMinimum;
                    Update((wLo * tLo + wHi * tHi)/(wLo + wHi));
                }
            }
        }
    }
}
