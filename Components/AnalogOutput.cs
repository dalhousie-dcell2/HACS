using HACS.Core;
using Newtonsoft.Json;
using System;
using System.ComponentModel;
using Utilities;

namespace HACS.Components
{
	public class AnalogOutput : HacsComponent, IAnalogOutput
    {
		#region Component Implementation

		[HacsConnect]
		protected virtual void Connect() =>
			Daq = Find<IDaq>(_daqName);

		[HacsInitialize]
        protected virtual void Initialize() =>
            SetOutput(OutputVoltage);

		#endregion Component Implementation

		[JsonProperty("Daq")]
		string daqName { get => Daq?.Name; set => _daqName = value; }
		string _daqName;
        IDaq Daq { get; set; }

		[JsonProperty, DefaultValue(-1)]
		public int Channel { get; set; }

		[JsonProperty]
		public double OutputVoltage { get; set; }

        public Stopwatch sw = new Stopwatch();
        public long MillisecondsInState => sw.ElapsedMilliseconds;

        public void SetOutput(double voltage)
        {
            if (Initialized && OutputVoltage == voltage) return;
            try
            {
                OutputVoltage = voltage;
                Daq.SetAO(Channel, OutputVoltage);
                sw.Restart();
            }
            catch (Exception e) { Notice.Send(e.Message + ", " + e.ToString()); }
        }

        public override string ToString()
        {
            return $"{Name}: {OutputVoltage:0.00} V" +
				Utility.IndentLines($"\r\n({Daq.Name} Ch {Channel}, {MillisecondsInState / 1000:0} seconds)");
			;
		}
    }
}
