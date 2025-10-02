using HACS.Core;
using Newtonsoft.Json;
using System.ComponentModel;
using Utilities;

namespace HACS.Components
{
	public class OnOffDevice : HacsComponent, IOnOff
	{
		#region Component Implementation

		[HacsConnect]
		protected virtual void Connect()
        {
			Controller = Find<SwitchBank>(_controllerName);
            Controller?.Connect(this);
        }

		[HacsInitialize]
        protected virtual void Initialize()
        {
            // This shouldn't be necessary; the Switchbank should ensure the state automatically.
            //if (TargetState == OnOffStates.On)
            //    ForceOn();
            //else
            //    ForceOff();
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

		// Report Response:
		// CH S
		// ## #
		public static string ReportHeader = "CH S Error\r\n";

		public static int ReportLength = ReportHeader.Length;   // line terminator included

		[JsonProperty("Controller")]
		string controllerName { get => Controller?.Name; set => _controllerName = value; }
		string _controllerName;
		protected SwitchBank Controller
		{
			get { return _Controller; }
			set
			{
				if (_Controller != default)
					_Controller.ControllerReset -= OnReset;
				_Controller = value;
				if (_Controller != default)
					_Controller.ControllerReset += OnReset;
			}
		}
		SwitchBank _Controller;

		[JsonProperty, DefaultValue(-1)]
		public int Channel { get; set; }

		/// <summary>
		/// Whether the device is on or off.
		/// </summary>
		public bool IsOn => State == OnOffStates.On;

		public bool ActionNeeded => State != TargetState;

		[JsonProperty("State")]
		public OnOffStates TargetState { get; set; }
		
		public OnOffStates State
		{
			get => _State;
			set
			{
				if (_State != value)
				{
					_State = value;
					sw.Restart();
				}
			}

		}
		OnOffStates _State;

		[JsonProperty]
		public StopActions StopAction { get; set; }

		public Stopwatch sw = new Stopwatch();
		public long MillisecondsOn => IsOn ? MillisecondsInState : 0;
		public long MillisecondsOff => IsOn ? 0 : MillisecondsInState;
        public long MillisecondsInState => sw.ElapsedMilliseconds;

		public bool ReportValid;
		public int Errors;
		public string Report
		{
			get { return _Report; }
			set
			{
				_Report = value;
				ReportValid = InterpretReport();
				if (ReportValid)
					StateChanged?.Invoke();
			}
		}
		string _Report;

		public bool InterpretReport()
		{
			try
			{
				// parse the report values
				//           1         2         3         4         5         6
				// 0123456789012345678901234567890123456789012345678901234567890
				// CH S Error
				// ## # #####
				int rChannel = int.Parse(_Report.Substring(0, 2));	// also parsed by Controller
				bool rState = int.Parse(_Report.Substring(3, 1)) == 1;
				int rErrors = int.Parse(_Report.Substring(5, 5));

				// parsing succeeded
				if (rChannel != Channel) return false;
				State = rState ? OnOffStates.On : OnOffStates.Off;
				Errors = rErrors;

				return true;
			}
			catch { return false; }
		}

		void OnReset() => TargetState = State = OnOffStates.Off;

		void ForceOn()
		{
			TargetState = OnOffStates.On;
            Controller.RequestService(this);
            StateChanged?.Invoke();
        }

        void ForceOff()
		{
			TargetState = OnOffStates.Off;
            Controller.RequestService(this);
            StateChanged?.Invoke();
        }

        /// <summary>
        /// Turn on the device if on is true, otherwise turn it off. Returns false if
        /// no action is needed (i.e., the device is already in the requested state).
        /// </summary>
        /// <param name="on">true to turn the device On, false to turn it Off</param>
        public bool TurnOnOff(bool on) { if (on) return TurnOn(); return TurnOff(); }

		public bool TurnOn() { if (IsOn) return false; ForceOn(); return true; }

		public bool TurnOff() { if (!IsOn) return false; ForceOff(); return true; }

		public override string ToString()
		{
			return $"{Name}: {State}" +
				Utility.IndentLines($"\r\n({Controller.Name} Ch {Channel})");
		}
	}
}
