using HACS.Core;
using Newtonsoft.Json;
using System;
using Utilities;

namespace HACS.Components
{
	// vacuum system pressure monitor
	public class VSPressure : DynamicQuantity
	{
		#region Component Implementation

		[HacsConnect]
		protected virtual void Connect()
        {
			p_HP = Find<Meter>(_p_HPName);
			p_IG = Find<IIonGauge>(_igName);

			// TODO these should be in their respective setters
            if (p_HP != null) p_HP.StateChanged += Update;
            if (p_IG != null) p_IG.StateChanged += Update;
        }

		#endregion Component Implementation

		public static implicit operator double(VSPressure x)
		{ return x?.Pressure ?? 0; }

		// for pressures > high vacuum
		[JsonProperty("HighPressure")]
		string p_HPName { get => p_HP?.Name; set => _p_HPName = value; }
		string _p_HPName;
        public DynamicQuantity p_HP { get; set; }

		// for pressures <= "high vacuum"
		[JsonProperty("IonGauge")]
		string igName { get => p_IG?.Name; set => _igName = value; }
		string _igName;
        public IIonGauge p_IG { get; set; }

		[JsonProperty]
		public double pressure_VM_max_IG;       // max pressure to read exclusively from ion gauge
		[JsonProperty]
		public double pressure_VM_min_HP;       // min pressure to read exclusively from HP gauge
		[JsonProperty]
		public double pressure_VM_switchpoint;  // ion gauge on/off switchpoint pressure

		public double Pressure => Value;

        // not a HacsComponent Update operation
		// triggered by change in either p_HP or p_IG; might be called twice for a single DAQ read...
		public void Update()
		{
			if (!Initialized) return;

			double pressure;
			double pHP = Math.Max(p_HP, p_HP.Sensitivity);
			double pIG = Math.Max(p_IG.Value, p_IG.Sensitivity);    // can't use implicit double conversion because p_IG is an interface, not a class

			if (pHP > pressure_VM_min_HP || !p_IG.Valid)
				pressure = pHP;
			else if (pIG < pressure_VM_max_IG)
				pressure = pIG;
			else if (pIG > pHP)
				pressure = pHP;
			else    // pressure_VM_max_IG <= pIG <= pHP <= pressure_VM_min_HP
			{
				// high pressure reading weight coefficient
				double whp = (pHP - pressure_VM_max_IG) / (pressure_VM_min_HP - pressure_VM_max_IG);
				pressure = whp * pHP + (1 - whp) * pIG;
			}

			if (pressure < 0) pressure = 0;         // this should never happen

			double oldPressure = Pressure;
			Value = pressure;

            manageIonGauge();

			if (Pressure != oldPressure)
				StateChanged?.Invoke();
		}

		public bool IGAuto
		{ 
			get => p_IG.Auto;
			set => p_IG.Auto = value;
		}

        public void IGDisable()
        {
            IGAuto = false;
            p_IG.TurnOff();
        }

        void manageIonGauge()
        {
            if (p_IG.Auto)
            {
                bool pressureHigh = p_HP > pressure_VM_switchpoint;
                if (pressureHigh && p_IG.IsOn)
                    p_IG.TurnOff();
                else if (!pressureHigh && !p_IG.IsOn)
                    p_IG.TurnOn();
            }
        }

        public static bool SignificantChange(double pFrom, double pTo)
		{
			if (pFrom <= 0 || pTo <= 0) return pFrom != pTo;
			var change = Math.Abs(pTo - pFrom);
			var scale = Math.Min(Math.Abs(pFrom), Math.Abs(pTo));
            double significant;

			// TODO: is this whole idea dumb? 
			// Is there a better way to characterize a signficant difference?
            if (scale >= 10)
                significant = 1;                // 1 Torr (10% at 10; 1% at 100; 0.1% at 1000)
            else if (scale >= 0.01)
                significant = 0.05 * scale;     // 5%
            else
                significant = 0.02 * scale;     // 2%

            return change >= significant;
		}


        public override string ToString()
        {
			return base.ToString() +
				Utility.IndentLines(
					$"\r\n{p_IG}" +
					$"\r\n{p_HP}");
        }
	}
}
