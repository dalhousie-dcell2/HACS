using HACS.Core;
using Newtonsoft.Json;
using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using Utilities;
using System.Linq;

namespace HACS.Components
{
	public class FTColdfinger : StateManager<FTColdfinger.TargetStates, FTColdfinger.States>
	{
		#region Component Implementation
		static CachedList<FTColdfinger> List { get; set; }

		/// <summary>
		/// Whether any FTCs supplied by the given LnManifold currently need it.
		/// </summary>
		public static bool AnyNeed(LnManifold lnManifold)
		{
			if (List == null) List = new CachedList<FTColdfinger>();
			return List.FirstOrDefault(ftc =>
				ftc.LnManifold == lnManifold &&
				ftc.IsActivelyCooling) != null;
		}
		

		[HacsConnect]
		protected virtual void Connect()
		{
			LevelSensor = Find<TempSensor>(_levelSensorName);
			LNValve = Find<IValve>(_lnValveName);
			AirSupply = Find<OnOffDevice>(_airSupplyName);
			LnManifold = Find<LnManifold>(_lnManifoldName);
			AirTemperatureSensor = Find<HacsComponent>(_airTemperatureSensorName);
			trickleSupported = LNValve.Operations.Contains("Trickle");
		}

		[HacsInitialize]
		protected virtual void Initialize()
		{
			airTarget = AirTemperature - NearAirTemperature;
			EnsureState(TargetState);
		}

		#endregion Component Implementation

		[JsonProperty("LevelSensor")]
		string levelSensorName { get => LevelSensor?.Name; set => _levelSensorName = value; }
		string _levelSensorName;
		TempSensor LevelSensor { get; set; }

		[JsonProperty("LNValve")]
		string lnValveName { get => LNValve?.Name; set => _lnValveName = value; }
		string _lnValveName;
		public IValve LNValve { get; set; }		// TODO make private?

		[JsonProperty("AirSupply")]
		string airSupplyName { get => AirSupply?.Name; set => _airSupplyName = value; }
		string _airSupplyName;
		public OnOffDevice AirSupply { get; set; }      // TODO make private?

		//TODO should this be capital 'LN'? if not we should make everything match.
		[JsonProperty("LnManifold")]
		string lnManifoldName { get => LnManifold?.Name; set => _lnManifoldName = value; }
		string _lnManifoldName;
		public LnManifold LnManifold { get; set; }      // TODO make private?

		[JsonProperty("AirTemperatureSensor")]
		string airTemperatureSensorName { get => AirTemperatureSensor?.Name; set => _airTemperatureSensorName = value; }
		string _airTemperatureSensorName;
		public HacsComponent AirTemperatureSensor { get; set; }     // TODO make private?

		// "xTrigger" is the temperature error that initiates LN flow.
		// The LN valve is opened when the temperature is <trigger> or more
		// degrees warmer than <Target>.
		[JsonProperty, DefaultValue(-192)]
		public int FrozenTemperature { get; set; } = -192;

		[JsonProperty, DefaultValue(5)]
		public int FreezeTrigger { get; set; } = 5;

		[JsonProperty, DefaultValue(2)]
		public int RaiseTrigger { get; set; } = 2;

		[JsonProperty, DefaultValue(20)]
		public int SecondsMaxLNFlowing { get; set; } = 20;
		
		/// <summary>
		/// When waiting for equilibrium.
		/// </summary>
		[JsonProperty, DefaultValue(15)]
		public int SecondsToWaitAfterRaised { get; set; } = 15;

		// FTC within this many degrees of ambient is "Near"
		[JsonProperty, DefaultValue(5.0)]
		public double NearAirTemperature { get; set; } = 7.0;


		public enum TargetStates
		{
			/// <summary>
			/// Turn off active warming and cooling.
			/// </summary>
			Standby,
			/// <summary>
			/// Warm coldfinger until thawed, then switch to Standby.
			/// </summary>
			Thaw,
			/// <summary>
			/// Immerse the coldfinger in LN, and maintain a minimal level of liquid there.
			/// </summary>
			Freeze,
			/// <summary>
			/// Freeze if needed and raise the LN, to the level of a trickling overflow if possible.
			/// </summary>
			Raise
		}
		public enum States
		{
			/// <summary>
			/// Coldfinger temperature is not being actively controlled.
			/// </summary>
			Standby,
			/// <summary>
			/// Warming coldfinger to ambient temperature.
			/// </summary>
			Thawing,
			/// <summary>
			/// Cooling the coldfinger using liquid nitrogen.
			/// </summary>
			Freezing,
			/// <summary>
			/// Maintaining a minimal level of liquid nitrogen on the coldfinger.
			/// </summary>
			Frozen,
			/// <summary>
			/// Raising the LN level on the coldfinger.
			/// </summary>
			Raising,
			/// <summary>
			/// Maintaining a maximum level liquid nitrogen, with a trickling overflow if possible.
			/// </summary>
			Raised
		}

		public bool Thawing => State == States.Thawing;
		public bool Frozen => State == States.Frozen;
		public bool Raised => State == States.Raised;

		/// <summary>
		/// Whether the coldfinger temperature is within a specified range of air temperature
		/// </summary>
		public bool IsNearAirTemperature =>
			Math.Abs(Temperature - AirTemperature) <= Math.Abs(NearAirTemperature);

		public bool IsActivelyCooling =>
			TargetState == TargetStates.Freeze ||
			TargetState == TargetStates.Raise;

		/// <summary>
		/// Whether the coldfinger temperature is warmer than a specified amount (NearAirTemperature)
		/// below air temperature.
		/// </summary>
		public bool Thawed =>
			Temperature > AirTemperature - NearAirTemperature;


		public double Temperature => LevelSensor.Temperature;
		public double AirTemperature
		{
			get
			{
				if (AirTemperatureSensor is ITemperature t)
					return t.Temperature;
				if (AirTemperatureSensor is IThermometer th)
					return th.Temperature;
				if (AirTemperatureSensor is DynamicQuantity m)
					return m;
				if (Find<Chamber>("Ambient") is Chamber c)
					return c.Temperature;
				return 22;      // room temperature?
			}
		}



		/// <summary>
		/// Whether the LN valve has a Trickle operation;
		/// </summary>
		bool trickleSupported;
		Stopwatch valveOpenStopwatch = new Stopwatch();
		TargetStates priorState = TargetStates.Standby;
		double coldestLNSensorTemperature;
		double target;
		double airTarget;



		public override States State
		{
			get
			{
				if (TargetState == TargetStates.Standby)
					return States.Standby;
				if (TargetState == TargetStates.Thaw)
					return States.Thawing;

				//else TargetState is Freeze or Raise

				if (Temperature >= FrozenTemperature + FreezeTrigger)
					return States.Freezing;

				if (TargetState == TargetStates.Freeze)
					return States.Frozen;

				// Target state is Raise
				if (Temperature <= FrozenTemperature + RaiseTrigger)
					return States.Raised;
				else
					return States.Raising;
			}
		}


		public override void ChangeState(TargetStates state)
		{
			if (TargetState != state)
				EnsureState(state);
		}

		public void Standby()
		{
			LNOff();
			AirOff();
			ChangeState(TargetStates.Standby);
		}

		public void Freeze() => ChangeState(TargetStates.Freeze);

		public void Raise() => ChangeState(TargetStates.Raise);

		public void Thaw() => ChangeState(TargetStates.Thaw);

		public void EnsureState(TargetStates state)
		{
			priorState = TargetState;

			switch (state)
			{
				case TargetStates.Standby:
					target = AirTemperature;
					break;
				case TargetStates.Thaw:
					LNOff();
					target = airTarget;
					break;
				case TargetStates.Freeze:
				case TargetStates.Raise:
					target = FrozenTemperature;
					coldestLNSensorTemperature = target + 3;
					break;
				default:
					break;
			}

			base.ChangeState(state);
		}


		// whether overflow trickling is presently preferred
		bool trickling =>
			trickleSupported &&
			TargetState == TargetStates.Raise;

		int trigger =>
			TargetState == TargetStates.Freeze ? FreezeTrigger : RaiseTrigger;

		public void manageLNLevel()
		{
			if (valveOpenStopwatch.IsRunning)
			{
				// Track the coldest temperature observed since the valve was opened
				if (Temperature < coldestLNSensorTemperature)
					coldestLNSensorTemperature = Temperature;

				if (valveOpenStopwatch.Elapsed.TotalSeconds > SecondsMaxLNFlowing)
				{
					LNOff();			// cycle the valve periodically to avoid sticking
					//target = FrozenTemperature;	// reset Target to default on timeout
				}
				else if (Temperature <= target && !trickling)
				{
					LNOff();
				}
			}
			else
			{
				if (Temperature > target + trigger || trickling)
				{
					// adjust Target to 2 degrees warmer than coldest observed temperature
					//target = coldestLNSensorTemperature + 2;
					// but no warmer than 3 degrees over the default
					//if (target > FrozenTemperature + 3) target = FrozenTemperature + 3;
					LNOn();
				}
			}
		}

		public void LNOn()
		{
			coldestLNSensorTemperature = Temperature;       // reset tracking
			if (!LnManifold.Ready)
				return;
			if (trickling && Temperature < target + RaiseTrigger)
				LNValve.DoOperation("Trickle");
			else
				LNValve.Open();
			valveOpenStopwatch.Restart();
		}

		public void LNOff()
		{
			if (!LNValve.IsClosed) LNValve.Close();
			valveOpenStopwatch.Reset();
		}

		public void AirOn()
		{
			if (AirSupply.TargetState == OnOffStates.Off)
                AirSupply.TurnOn();
            else if (AirSupply.IsOn && Temperature > airTarget)
				AirSupply.TurnOff();
		}

		public void AirOff()
		{
			AirSupply.TurnOff();
		}



		protected override void ManageState()
		{
			if (!Initialized) return;
			switch (TargetState)
			{
				case TargetStates.Standby:
					break;
				case TargetStates.Thaw:
					AirOn();
					if (!(AirSupply.TargetState == OnOffStates.On)) Standby();
					break;
				case TargetStates.Freeze:
				case TargetStates.Raise:
					AirOff();
					manageLNLevel();
					break;
				default:
					break;
			}			
		}

		/// <summary>
		/// Freezes the coldfinger and waits for it to reach the Frozen state.
		/// </summary>
		/// <param name="st">A StepTracker to receive process status updates</param>
		public void FreezeWait(StepTracker st = null)
		{
			Freeze();
			st?.Start($"Wait for {Name} < {FrozenTemperature} °C");
			while (State != States.Frozen) Wait();
			st?.End();
		}


		/// <summary>
		/// Raises the LN level, and once it has reached it, waits a few seconds for equilibrium.
		/// </summary>
		/// <param name="st">A StepTracker to receive process status updates</param>
		public void RaiseLN(StepTracker st = null)
		{
			Raise();
			st?.Start($"Wait for {Name} LN level to raise");
			while (State != States.Raised) Wait();
			st?.End();

			st?.Start($"Wait {SecondsToWaitAfterRaised} seconds with LN raised");
			Thread.Sleep(SecondsToWaitAfterRaised * 1000);
			st?.End();
		}


		/// <summary>
		/// Raises the LN level, and once it has reached it, waits a few seconds for equilibrium.
		/// This process is shortcut if the FTC supports an overflow-trickle mode.
		/// </summary>
		/// <param name="st">A StepTracker to receive process status updates</param>
		public void WaitForLNpeak(StepTracker st = null)
		{
			Raise();

			// Trickle-capable FTC's maintain the LN peak condition
			if (trickling && Temperature < target + RaiseTrigger)
			{
				while (!LNValve.IsOpened) Wait();
				return;
			}

			st?.Start($"Wait until {Name} LN level is at max");
			while (!LNValve.IsOpened) Wait();
			while (State != States.Raised || !LNValve.IsClosed) Wait();
			st?.End();
			st?.Start("Wait for 5 seconds for equilibrium");
			Thread.Sleep(5000);     // TODO Could this actually cause a ShuttingDown delay?
			st?.End();
		}

		public override string ToString()
		{
			return $"{Name}: {State}, Target = {target} °C" +
				Utility.IndentLines(
					$"\r\n{LevelSensor}" +
					$"\r\n{LNValve}" +
					$"\r\n{AirSupply}"
				);
		}
	}
}
