using HACS.Core;
using Newtonsoft.Json;
using System;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Utilities;

namespace HACS.Components
{
	/// <summary>
	/// An asyncronous 'Command/Response Controller'
	/// </summary>
	public class CRC : HacsComponent
	{
		#region Component Implementation

		public override string Name
		{
			get { return base.Name; }
			set
			{
				base.Name = value;
				if (Log != null) Log = openLog();
			}
		}

		[HacsInitialize]
		protected virtual void Initialize()
		{
			SerialDevice.Initialize();
		}

		[HacsStart]
		protected virtual void Start()
		{
			txrx = new CancellationTokenSource();
			token = txrx.Token;

			responseQ = new AsyncQueue<string>();
			commandQ = new AsyncQueue<string>();

			responseLoop = Task.Factory.StartNew(ResponseLoop);
			commandLoop = Task.Factory.StartNew(CommandLoop);
		}

		[HacsStop]
		protected virtual void Stop()
		{
			if (!Disconnected)
				WaitForIdle();
			if (!txrx.IsCancellationRequested)
				txrx.Cancel();
			Task.WaitAll(new Task[] { commandLoop, responseLoop });
		}

		[HacsPostStop]
		protected virtual void PostStop()
		{
			SerialDevice.Close();
			Log?.Close();
		}

		#endregion Component Implementation

		#region txrx

		CancellationTokenSource txrx;
		CancellationToken token;

		#region Timing

		Stopwatch txrxStopwatch = new Stopwatch();

		public long ResponseTime
		{
			get
			{
				long ms; lock (txrxStopwatch) ms = txrxStopwatch.ElapsedMilliseconds;
				if (ms > _ResponseTime) _ResponseTime = ms;
				return _ResponseTime;
			}
		}

		public long LongestResponseTime
		{
			get { long ms; lock (txrxStopwatch) ms = txrxStopwatch.Longest; return ms; }
			set { lock (txrxStopwatch) txrxStopwatch.Longest = value; }
		}
		long _ResponseTime;

		#endregion Timing

		Task commandLoop;
		AsyncQueue<string> commandQ;
		public uint CommandCount { get; set; } = 0;

		Task responseLoop;
		AsyncQueue<string> responseQ;
		public uint ResponseCount { get; set; } = 0;

		public Action<string> ResponseReceived;

		#endregion txrx

		#region Serial Device

		[JsonProperty]
		public SerialDevice SerialDevice
		{
			get => _SerialDevice;
			protected set
			{
				if (_SerialDevice != value)
				{
					_SerialDevice.ResponseReceived -= OnResponseReceived;
					_SerialDevice = value;
					_SerialDevice.ResponseReceived += OnResponseReceived;
				}
			}
		}
		SerialDevice _SerialDevice = new SerialDevice();

		public virtual bool Disconnected => SerialDevice.Disconnected;

		public virtual void WaitForIdle() => SerialDevice.WaitForIdle();

		public virtual bool Idle => responseQ.Count < 1 && commandQ.Count < 1 && SerialDevice.Idle;

		public virtual void Reset() { SerialDevice.Reset(); lock (txrxStopwatch) txrxStopwatch.Stop(); }

		#endregion Serial Device

		#region Logging

		string logFileName => $"{(string.IsNullOrEmpty(Name) ? "Controller" : Name)} Log.txt"; LogFile openLog() { return new LogFile(logFileName); }
		public LogFile Log
		{
			get
			{
				if (_log == null)
					Log = openLog();
				return _log;
			}
			set
			{
				_log = value;
			}
		}
		LogFile _log;

		[JsonProperty]
		public bool EscapeLoggedData
		{
			get { return _EscapeLoggedData; }
			set
			{
				_EscapeLoggedData = value;
				if (SerialDevice != null)
					SerialDevice.EscapeLoggedData = _EscapeLoggedData;
			}
		}
		bool _EscapeLoggedData = false;

		string Escape(string s)
		{
			if (EscapeLoggedData)
				return Regex.Escape(s);
			else
				return s;
		}

		[JsonProperty]
		public bool LogEverything
		{
			get { return _logEverything; }
			set
			{
				_logEverything = value;
				if (LogEverything && SerialDevice != null)
					SerialDevice.Log = Log;
			}
		}
		bool _logEverything = false;

		[JsonProperty]
		public bool LogCommands { get; set; }

		[JsonProperty]
		public bool LogResponses { get; set; }

		#endregion Logging

		~CRC()
		{
			if (!txrx.IsCancellationRequested)
				txrx.Cancel();
			Task.WaitAll(new Task[] { commandLoop, responseLoop });
		}

		#region Command Handling

		public virtual void Command(string command) =>
			commandQ?.Enqueue(command);

		async Task<string> GetCommand() =>
			await commandQ.DequeueAsync(token);

		protected virtual void SendCommand(string command)
		{
			if (LogCommands || LogEverything)
				Log?.Record($"{Name} Command: {Escape(command)}");

			SerialDevice.Command(command);

			lock (txrxStopwatch)
				if (!txrxStopwatch.IsRunning)
					txrxStopwatch.Restart();

			CommandCount++;
		}

		async void CommandLoop()
		{
			try
			{
				while (true)
				{
					var command = await GetCommand();
					token.ThrowIfCancellationRequested();
					SendCommand(command);
				}
			}
			catch (ObjectDisposedException) { } // Task Cancelled
		}

		#endregion Command Handling

		#region Response Handling

		protected virtual void OnResponseReceived(string response) =>
			responseQ?.Enqueue(response);

		async Task<string> GetResponse() =>
			await responseQ.DequeueAsync(token);

		protected virtual void ProcessResponse(string response)
		{
			if (LogResponses || LogEverything)
				Log?.Record($"{Name} Response: {Escape(response.TrimEnd())}");

			lock (txrxStopwatch)
			{
				txrxStopwatch.Stop();
				_ResponseTime = txrxStopwatch.ElapsedMilliseconds;
			}

			ResponseCount++;
			ResponseReceived?.Invoke(response);
		}

		async void ResponseLoop()
		{
			try
			{
				while (true)
				{
					var response = await GetResponse();
					token.ThrowIfCancellationRequested();
					ProcessResponse(response);
				}
			}
			catch (ObjectDisposedException) { } // Task Cancelled
		}

		#endregion Response Handling
	}
}
