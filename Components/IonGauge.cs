using System;
using System.ComponentModel;
using System.Threading.Tasks;
using HACS.Core;
using Newtonsoft.Json;
using Utilities;

namespace HACS.Components
{
	public class Edwards_AIM_X : Meter, IIonGauge
	{
		#region Component Implementation

		protected override void Connect()
		{
			base.Connect();
			IonGaugeEnable = Find<DigitalOutput>(_ionGaugeEnableName);
		}

		[HacsInitialize]
		protected virtual void Initialize()
		{
			if (IonGaugeEnable != null)
				IonGaugeEnable.StateChanged += NotifyStateChanged;
		}

		[HacsPreStop]
		protected virtual void PreStop()
		{
			switch (StopAction)
			{
				case StopActions.TurnOff:
					TurnOff();
					break;
				case StopActions.TurnOn:
					TurnOn();
					break;
				case StopActions.None:
				default:
					break;
			}
		}

		#endregion Component Implementation

		[JsonProperty("IonGaugeEnable")]
		string ionGaugeEnableName { get => IonGaugeEnable?.Name; set => _ionGaugeEnableName = value; }
		string _ionGaugeEnableName;
		public DigitalOutput IonGaugeEnable { get; set; }

		public long MillisecondsOn => IonGaugeEnable?.MillisecondsOn ?? 0;
		public long MillisecondsOff => IonGaugeEnable?.MillisecondsOff ?? 0;
		public long MillisecondsInState => IonGaugeEnable?.MillisecondsInState ?? 0;

		[JsonProperty, DefaultValue(5000)]
		public int MillisecondsToStabilize { get; set; } = 5000;
		[JsonProperty, DefaultValue(2000)]
		public int MillisecondsOffMin { get; set; } = 2000;

		public bool Valid => MillisecondsOn >= MillisecondsToStabilize;

		public double Pressure => Value;
		public int Error { get; set; } = 0;

		public bool Auto { get; set; } = true;

		#region IOnOff

		/// <summary>
		/// Whether the device is on or off.
		/// </summary>
		public bool IsOn => IonGaugeEnable?.IsOn ?? false;

		/// <summary>
		/// Turn the device on.
		/// </summary>
		public bool TurnOn() { if (IsOn || MillisecondsInState <= MillisecondsOffMin) return false; IonGaugeEnable.TurnOn(); return true; }

		/// <summary>
		/// Turn the device off.
		/// </summary>
		public bool TurnOff() { if (!IsOn) return false; IonGaugeEnable.TurnOff(); return true; }

		/// <summary>
		/// Turns the device on or off according to the parameter.
		/// </summary>
		/// <param name="on">true => on, false => off</param>
		public bool TurnOnOff(bool on)
		{
			if (on) return TurnOn();
			return TurnOff();
		}

		/// <summary>
		/// What to do with the hardware device when this instance is Stopped.
		/// </summary>
		public StopActions StopAction { get; set; } = StopActions.TurnOff;

		#endregion IOnOff

		public override double UpdateVoltage(double voltage)
		{
			base.UpdateVoltage(voltage);
			if (Valid)
			{
				Error = Voltage < 2.0 ? 1 : 0;     // magic value for AIM-X
				NotifyStateChanged();
			}
			return Voltage;
		}

		protected void NotifyStateChanged()
		{
			StateChanged?.Invoke();
		}

		public override string ToString()
		{
			var s = base.ToString().Replace(UnitSymbol, $"{UnitSymbol}, {(IonGaugeEnable.IsOn ? "On" : "Off")}");
			if (Error != 0)
				s += $"\r\nError Detected: Service Required?";
			return s;
		}
	}
	
	public class IMG_100 : DynamicQuantity, IIonGauge
	{
		#region Component Implementation

		[HacsConnect]
		protected virtual void Connect()
		{
			Controller = Find<XGS_600>(_controllerName);
		}

		[HacsInitialize]
		protected virtual void Intialize()
		{
			sw.Start();
			//Defer(CheckState, 7 + new Random().Next(5));
		}

        [HacsStart]
		protected virtual void Start()
        {
			requestTimer.Restart();
		}

		[HacsPreStop]
		protected virtual void PreStop()
		{
			switch (StopAction)
			{
				case StopActions.TurnOff:
					TurnOff();
					break;
				case StopActions.TurnOn:
					TurnOn();
					break;
				case StopActions.None:
				default:
					break;
			}
		}

		#endregion Component Implementation

		public bool Valid => MillisecondsOn >= MillisecondsToStabilize;

		public int Error { get; set; } = 0;

        public bool Auto { get; set; } = true;

		[JsonProperty("Controller")]
		string controllerName { get => Controller?.Name; set => _controllerName = value; }
		string _controllerName;
		public XGS_600 Controller { get; set; }

		[JsonProperty]
		public string UserLabel { get; set; }

		#region IOnOff

		/// <summary>
		/// Whether the device is on or off.
		/// </summary>
		public bool IsOn
		{
			get { return _IsOn; }
			protected set
			{
				if (_IsOn != value)
				{
					_IsOn = value;
					sw.Restart();
				}
			}
		}
		bool _IsOn = false;

		/// <summary>
		/// This gauge's OnOff state has been received from the controller
		/// </summary>
		bool stateConfirmed = false;

		Stopwatch requestTimer = new Stopwatch();

        /// <summary>
        /// Returns immediately, then executes the action secondsToDefer later.
        /// </summary>
        /// <param name="action">What to do after secondsToDefer</param>
        /// <param name="secondsToDefer">Seconds to defer the action</param>
        protected virtual void Defer(Action action, int secondsToDefer)
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(secondsToDefer));
                action();
            });
        }

        /// <summary>
        /// The controller is responsive and it's been awhile since this instance issued a service request
        /// </summary>
        public bool OkToRequestService(int waitPeriod) => Controller.ResponseCount > 0 && requestTimer.ElapsedMilliseconds > waitPeriod;

		void processResponse(string response)
		{
			if (response == "00")
			{
                if (Controller.LogEverything || Controller.LogResponses)
				{
                    Controller.Log.Record($"{Name} is off. ({response})");
                }
                IsOn = false;
			}
			else if (response == "01")
			{
				if (Controller.LogEverything || Controller.LogResponses)
				{
					Controller.Log.Record($"{Name} is on. ({response})");
                }
                IsOn = true;
			}
			else if (response == "")
			{
				if (Controller.LogEverything || Controller.LogResponses)
				{
					Controller.Log.Record($"{Name}: acknowleged command: (empty response)");
                }
                return;
			}
			else
			{
				if (Controller.LogEverything || Controller.LogResponses)
				{
					Controller.Log.Record($"{Name}: unrecognized reponse: {response}");
                }
                return;
			}
			stateConfirmed = true;            
		}

		// unnecessary, really, since on/off state is inferred from pressure dump report
		public void CheckState()
        {
			if (stateConfirmed) return;

			if (OkToRequestService(5000))
			{
				if (Controller.LogEverything || Controller.LogCommands)
				{
					Controller.Log.Record($"{Name} ({UserLabel}): Check state...");
				}
                Controller.CheckState(UserLabel, processResponse);
				requestTimer.Restart();
            }
			else
			{
				if (Controller.LogEverything)
					Controller.Log.Record($"{Name}: {Controller.Name} is not ready for a service request.");
                Defer(CheckState, 7 + new Random().Next(5));
            }   
        }

		static TimeSpan TenSeconds = TimeSpan.FromSeconds(10);
        DateTime TurnOnLastRequested = DateTime.Now - TenSeconds;
        /// <summary>
        /// Turn the device on.
        /// </summary>
        public bool TurnOn()
		{
			// Do nothing if:
			//   The controller's not ready, or
			//   the gauge is already on, or
			//   it's been off for less than MillisecondsOffMin, or
			//   it's been less than 10 seconds since the last TurnOn request
			//        (It can take that long for the gauge to start responding)
			if (Controller.ResponseCount < 1 || IsOn || MillisecondsInState <= MillisecondsOffMin || DateTime.Now - TurnOnLastRequested < TenSeconds) 
				return false;

            if (Controller.LogEverything || Controller.LogCommands)
            {
                Controller.Log.Record($"{Name} ({UserLabel}): Turn on...");
            }
            Controller.TurnOn(UserLabel, processResponse);
			TurnOnLastRequested = DateTime.Now;
            requestTimer.Restart();
            return true;
		}


		/// <summary>
		/// Turn the device off.
		/// </summary>
		public bool TurnOff()
		{
			if (!IsOn || !OkToRequestService(2000))
				return false;

            if (Controller.LogEverything || Controller.LogCommands)
            {
                Controller.Log.Record($"{Name} ({UserLabel}): Turn off...");
            }
            Controller.TurnOff(UserLabel, processResponse);
            requestTimer.Restart(); 
			return true;
		}

		/// <summary>
		/// Turns the device on or off according to the parameter.
		/// </summary>
		/// <param name="on">true => on, false => off</param>
		public bool TurnOnOff(bool on)
		{
			if (on) return TurnOn();
			return TurnOff();
		}

		/// <summary>
		/// What to do with the hardware device when this instance is Stopped.
		/// </summary>
		public StopActions StopAction { get; set; } = StopActions.None;

		#endregion IOnOff

		public override double Update(double value)
		{
			if (IsOn != (value != 0)) IsOn = value != 0;    // infer on or off based on the value received
			if (value == 0)
			{
				Value = 1e-9;		// The gauge is off, so the pressure unknown. NaN confounds Data Visualizer. (TODO: fix DV)
				return Value;
			}
			else
				return base.Update(value);
            //return base.Update(Valid ? value : 0);  // ignore invalid values
        }

        public Stopwatch sw = new Stopwatch();
		public long MillisecondsOn => IsOn ? MillisecondsInState : 0;
		public long MillisecondsOff => IsOn ? 0 : MillisecondsInState;
		public long MillisecondsInState => sw.ElapsedMilliseconds;

		[JsonProperty, DefaultValue(5000)]
		public int MillisecondsToStabilize { get; set; } = 5000;
		[JsonProperty, DefaultValue(2000)]
		public int MillisecondsOffMin { get; set; } = 2000;
	}
}
