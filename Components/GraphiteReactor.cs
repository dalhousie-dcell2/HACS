using Newtonsoft.Json;
using System;
using System.ComponentModel;
using System.Text;
using Utilities;

namespace HACS.Components
{
	public class GraphiteReactor : Port
	{
		#region Component Implementation
		#endregion Component Implementation

		public enum States { InProcess, Start, WaitTemp, WaitFalling, WaitFinish, Stop, WaitService, WaitPrep, Ready, Disabled }

		public bool Busy => _State < States.WaitService;
		public bool Ready => _State == States.Ready;

		// Get magic numbers into settings; load from external source
		// in class initializer.

		States _State = States.WaitService;
		[JsonProperty]
		public States State
		{
			get { return _State; }
			set { _State = value; if (Initialized) StateStopwatch.Reset(); }
		}

		[JsonProperty]
		public Aliquot Aliquot { get; set; }
		public string Contents => Aliquot?.Name ?? "";
		[JsonProperty, DefaultValue(580)]
		public int GraphitizingTemp { get; set; } = 580;
		[JsonProperty]
        public Stopwatch StateStopwatch { get; set; } = new Stopwatch();
		[JsonProperty]
        public Stopwatch ProgressStopwatch { get; set; } = new Stopwatch();

		[JsonProperty, DefaultValue(2000)]
        public double pMin { get; set; } = 2000;
		[JsonProperty, DefaultValue(0)]
        public int pPeak { get; set; } = 0; // clips (double) Pressure to detect only significant (1 Torr) change

		public double FeTemperature => Heater.Temperature;
		public double CFTemperature => Coldfinger.Temperature;

		// Error conditions (note magic numbers)
		// Use AND'd error coding system? List<>? Throw exceptions?
		public bool FurnaceUnresponsive =>
		    _State == States.WaitTemp && StateStopwatch.Elapsed.TotalMinutes > 10;

		public bool ReactionNotStarting =>
		    _State == States.WaitFalling && StateStopwatch.Elapsed.TotalMinutes > 45;

		public bool ReactionNotFinishing =>
		    _State == States.WaitFinish && StateStopwatch.Elapsed.TotalMinutes > 4 * 60;

		public void Start() { if (Aliquot != null) Aliquot.Tries++; State = States.Start; }
		public void Stop() { State = States.Stop; }
		public void Reserve(Aliquot aliquot) { Aliquot = aliquot; State = States.InProcess; }
		public void Reserve(string contents) { Reserve(new Aliquot(contents)); }
		public void ServiceComplete() { State = States.WaitPrep; Aliquot = null; }
		public void PreparationComplete() { State = States.Ready; }

		public void Update()
		{
			switch (_State)
			{
				case States.Ready:
				case States.InProcess:
					break;
				case States.Start:
					Heater.TurnOn(GraphitizingTemp);
					State = States.WaitTemp;
					break;
				case States.WaitTemp:
					if (!Heater.IsOn) _State = States.Start;
					if (!StateStopwatch.IsRunning) StateStopwatch.Restart();
					if (Math.Abs(GraphitizingTemp - Heater.Temperature) < 10)
						State = States.WaitFalling;
					break;
				case States.WaitFalling:	// wait for 15 minutes past the end of the peak pressure
					if (!StateStopwatch.IsRunning)
					{
						StateStopwatch.Restart();	// mark start of WaitFalling
						pPeak = (int)Pressure;
						ProgressStopwatch.Restart();	// mark pPeak updated
					}
					else if (Pressure >= pPeak)
					{
						pPeak = (int)Pressure;
						ProgressStopwatch.Restart();	// mark pPeak updated
					}
					else if (ProgressStopwatch.Elapsed.TotalMinutes > 15)  // 15 min since pPeak
						State = States.WaitFinish;
					break;
				case States.WaitFinish:
					// Considers graphitization complete when the pressure
					// decline slows to between 0.6 and 0.8 Torr / min.
					// The AC cycle may perturb the pressure reading by
					// as much as +0.8 Torr/min over 3 minutes worst case.
					// +0.6 Torr/min over 6 minutes
					// +0.4 Torr/min over 10 minutes
					// +0.2 Torr/min over 20 minutes
					// In 3 minutes, with the worst-case AC cycle perturbation,
					// some decline should still be observed if the true
					// pressure has declined faster than 0.6 Torr/min.
					// In 6 minutes, with the worst-case AC cycle perturbation,
					// a decline >= 1.2 Torr should be observable.
					if (!StateStopwatch.IsRunning)
					{
						StateStopwatch.Restart();	// mark start of WaitFinish
						pMin = Pressure;
						ProgressStopwatch.Restart();	// mark pMin updated
					}
					else if (Pressure < pMin)
					{
						pMin = Pressure;
						ProgressStopwatch.Restart();	// mark pMin updated
					}
					else if (ProgressStopwatch.Elapsed.TotalMinutes > 5 || Pressure > pMin + 5)
						State = States.Stop;
					break;
				case States.Stop:
					Heater.TurnOff();
					State = States.WaitService;
					break;
				case States.WaitService:
					// state changed by ServiceComplete();
					break;
				case States.WaitPrep:
				// changed by PreparationComplete();
				default:
					break;
			}

			if (Busy)
			{
				if (Coldfinger.IsActivelyCooling && _State >= States.Start)     // don't wait for graphitizing temp
					Coldfinger.Thaw();
				else if (Coldfinger.Thawing && Coldfinger.IsNearAirTemperature)
					Coldfinger.Standby();
			}
		}

		public override string ToString()
		{
			var sb = new StringBuilder($"{Name}: {State}, {Pressure.Value} {Pressure.UnitSymbol}, {Temperature.Value} {Temperature.UnitSymbol}");
			if (StateStopwatch.IsRunning)
			{
				sb.Append($" ({StateStopwatch.Elapsed:h:mm:ss}");
				if (ProgressStopwatch.IsRunning)
					sb.Append($", {ProgressStopwatch.Elapsed:h:mm:ss}");
				sb.Append(")");
			}
			sb.Append(Utility.IndentLines(
				$"\r\n{Pressure}" +
				$"\r\n{Heater}" +
				$"\r\n{Coldfinger}"
			));
			return sb.ToString();
		}
	}
}