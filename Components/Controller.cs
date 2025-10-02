using HACS.Core;
using Newtonsoft.Json;
using System;
using System.ComponentModel;
using Utilities;

namespace HACS.Components
{
	public class Controller : HacsComponent
	{
		#region Component Implementation

        [HacsInitialize]
        protected virtual void Initialize()
        {
            if (LogEverything)
                SerialDevice.Log = Log;

            SerialDevice.ResponseReceived = ResponseReceivedHandler;
			SerialDevice.Initialize();
        }

		[HacsStop]
		protected virtual void Stop()
		{
            if (!Disconnected)
			    WaitForIdle();
		}

		[HacsPostStop]
		protected virtual void PostStop()
        {
            SerialDevice.Close();
            Log?.Close();
        }

		#endregion Component Implementation

		#region fields

		Stopwatch txrxStopwatch = new Stopwatch();
		
		#endregion fields

		#region Properties

		public override string Name
		{
			get { return base.Name; }
			set
			{
                base.Name = value;
				if (_log != null) Log = openLog();
			}
		}

		[JsonProperty]
		public SerialDevice SerialDevice { get; set; } = new SerialDevice();

		public virtual bool Disconnected => SerialDevice.Disconnected;
		public virtual void WaitForIdle() => SerialDevice.WaitForIdle();
		public virtual bool Idle => SerialDevice.Idle; 

		public Action<string> ResponseProcessor;

		[JsonProperty, DefaultValue(500)]
		public int IdleTimeout { get; set; } = 500;

		[JsonProperty, DefaultValue(200)]
		public int ResponseTimeout { get; set; } = 200;

		public long ResponseTime
		{
			get
			{
				long ms; lock (txrxStopwatch) ms = txrxStopwatch.ElapsedMilliseconds;
				if (ms > _ResponseTime) _ResponseTime = ms;
				return _ResponseTime;
			}
		}

		public bool ResponseTimedOut => ResponseTime > ResponseTimeout;

        public long LongestResponseTime
		{
			get  { long ms; lock (txrxStopwatch) ms = txrxStopwatch.Longest; return ms; }
			set { lock (txrxStopwatch) txrxStopwatch.Longest = value; }
		}
        long _ResponseTime;

        public uint CommandCount { get; private set; } = 0;

        public uint ResponseCount { get; private set; } = 0;

        string LogFileName => (string.IsNullOrEmpty(Name) ? "Controller" : Name) + " Log.txt";
        LogFile openLog() { return new LogFile(LogFileName); }
        public LogFile Log
		{
			get
			{
                if (_log == null)
                    _log = openLog();
                return _log;
			}
			set
			{
				_log = value;
			}
		}
        LogFile _log;

        string Escape(string s) => SerialDevice.Escape(s);

		[JsonProperty, DefaultValue(false)]
		public bool LogEverything
		{
			get { return _logEverything; }
			set
			{
				_logEverything = value;
                if (_logEverything)
                    SerialDevice.Log = Log;
                else
                    SerialDevice.Log = null;
			}
		}
        bool _logEverything = false;

        [JsonProperty, DefaultValue(false)]
        public bool LogCommands { get; set; }

        [JsonProperty, DefaultValue(false)]
        public bool LogResponses { get; set; }

       #endregion Properties

        public virtual void Reset() { SerialDevice.Reset(); lock (txrxStopwatch) txrxStopwatch.Stop(); }

		public virtual bool Command(string s)
		{
            if (LogCommands || LogEverything)
            {
                Log.Record($"{Name} Command {CommandCount}: {Escape(s.TrimEnd())}");
            }

            bool status = SerialDevice.Command(s);
			lock (txrxStopwatch) if (!txrxStopwatch.IsRunning) txrxStopwatch.Restart();
			CommandCount++;
			return status;
		}

		// This is SerialDevice's ResponseReceived delegate.
		// Forwards the Response to the ResponseProcessor delegate,
		// which has the responsiblity of marshalling if needed.
		// Runs in SerialDevice's prxThread.
		void ResponseReceivedHandler(string s)
		{
			if (LogResponses || LogEverything)
                Log.Record($"{Name} Response {ResponseCount}: {Escape(s.TrimEnd())}");

            lock (txrxStopwatch)
			{
				txrxStopwatch.Stop();
				_ResponseTime = txrxStopwatch.ElapsedMilliseconds;
			}
			
			ResponseCount++;
			ResponseProcessor?.Invoke(s);
		}
	}
}
