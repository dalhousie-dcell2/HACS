using HACS.Core;
using Newtonsoft.Json;
using System;
using System.ComponentModel;
using System.Linq;
using Utilities;

namespace HACS.Components
{
	/// <summary>
	/// Converts a DAQ-measured voltage to a meaningful value
	/// </summary>
	public class Meter : DynamicQuantity, IMeter
	{
		#region Component Implementation

		[HacsConnect]
		protected virtual void Connect()
        {
			Daq = Find<IDaq>(_daqName);
            Daq?.Connect(this);
        }

		protected virtual void PostInitialize()
		{
			// LabJack.ScanFreq requires LabJack to be streaming
			if (Filter is ButterworthFilter f)
				f.SamplingFrequency = Daq.ScanFrequency;
		}

		#endregion Component Implementation

		[JsonProperty("Daq")]
		string daqName { get => Daq?.Name; set => _daqName = value; }
		string _daqName;
        public IDaq Daq { get; set; }

		[JsonProperty, DefaultValue(-1)]
		public int Channel { get; set; }

		[JsonProperty]
        public AiModes AiMode { get; set; } = AiModes.SingleEnded;

		public virtual double Voltage { get; protected set; }

		[JsonProperty, DefaultValue(10.0)]
		public double MaxVoltage { get; set; } = 10;

		[JsonProperty("MinVoltage")]
		double? _MinVoltage;
		public double MinVoltage
		{
			get => _MinVoltage ?? -MaxVoltage;
			set => _MinVoltage = value;
		}

		public override bool OverRange => base.OverRange || Voltage > MaxVoltage;
		public override bool UnderRange => base.UnderRange || Voltage < MinVoltage;

	public virtual double UpdateVoltage(double voltage)
		{
			Update(voltage);						// update Meter's voltage input
			Voltage = Filter?.Value ?? voltage;     // retrieve the filtered voltage
			return Voltage;
		}

		public override string ToString()
		{
            return base.ToString() + 
				Utility.IndentLines($"\r\n({Daq.Name} Ch {Channel} = {Voltage:0.0000} V)");
        }
    }
}
