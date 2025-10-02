using HACS.Core;
using Newtonsoft.Json;
using System.Threading;
using Utilities;

namespace HACS.Components
{
	public class MassFlowController : HacsComponent, ISetpoint
	{
		#region Component Implementation

		[HacsConnect]
		protected virtual void Connect() =>
			FlowMeter = Find<Meter>(_flowMeterName);

		[HacsInitialize]
        protected virtual void Initialize()
        {
            flowTrackingThread = new Thread(TrackFlow)
            {
                Name = $"{Name} TrackFlow",
                IsBackground = true
            };
            flowTrackingThread.Start();
        }

		[HacsStart]
		protected virtual void Start() =>
            TurnOn(Setpoint);

		#endregion Component Implementation


		AnalogOutput ControlSignal { get; set; }
		public double OutputVoltage { get; set; }

        public OperationSet OutputConverter { get; set; }

        double _Setpoint;
		public double Setpoint
		{
			get { return _Setpoint; }
			set
			{
                if (!Initialized)
                {
                    _Setpoint = value;
                    return;
                }
				if (value < SetpointMin)
					_Setpoint = SetpointMin;
				else if (value > SetpointMax)
					_Setpoint = SetpointMax;
				else
					_Setpoint = value;
				TurnOn(_Setpoint);
			}
		}

		public void SetSetpoint(double setpoint)
		{
			Setpoint = setpoint;
		}

		[JsonProperty("FlowMeter")]
		string flowMeterName { get => FlowMeter?.Name; set => _flowMeterName = value; }
		string _flowMeterName;
        Meter FlowMeter { get; set; }

		public double FlowRate => FlowMeter;

        object flowTrackingLock = new object();
		public double TrackedFlow { get; set; }
		Stopwatch flowTrackingStopwatch = new Stopwatch();
		Thread flowTrackingThread;
		AutoResetEvent flowTrackingSignal = new AutoResetEvent(false);

        public double SetpointMin { get; set; }
        public double SetpointMax { get; set; }

		void TrackFlow()
		{
			flowTrackingStopwatch.Restart();
			while (true)
			{
				lock (flowTrackingLock)
				{
					TrackedFlow += FlowRate * flowTrackingStopwatch.ElapsedMilliseconds / 60000;
					flowTrackingStopwatch.Restart();
				}

				flowTrackingSignal.WaitOne(500);
			}
		}

		public void ResetTrackedFlow()
		{
			lock (flowTrackingLock)
			{
				TrackedFlow = 0;
				flowTrackingStopwatch.Restart();
			}
		}


        /// <summary>
        /// Set the flow rate to the given value in standard cubic centimeters per minute.
        /// </summary>
        /// <param name="sccm"></param>
		public void TurnOn(double sccm)
		{
			if (!Initialized) return;

			if (OutputConverter != null)
				OutputVoltage = OutputConverter.Execute(sccm);

            ControlSignal.SetOutput(OutputVoltage);
		}

        public void TurnOff()
        {
            TurnOn(0);
        }

		public override string ToString()
		{

            return $"{Name}:" +
                Utility.IndentLines(
                    $"\r\n{FlowMeter}" +
                    $"\r\nSP: {OutputVoltage:0.000} DAC: {ControlSignal.OutputVoltage:0.000} V"
				);
		}
	}
}
