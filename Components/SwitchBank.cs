using HACS.Core;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using Utilities;

namespace HACS.Components
{
	public class SwitchBank : Controller
	{
		#region Component Implementation

		protected override void Initialize()
        {
            if (LogEverything) Log.Record("Initializing...");

            ResponseProcessor = ProcessResponse;

            sqThread = new Thread(serviceQ)
            {
                Name = $"{Name} ProcessCommands",
                IsBackground = true
            };
            sqThread.Start();

            base.Initialize();
        }

        [HacsStart]
        protected virtual void Start()
        {
            Stopping = false;
            stateThread = new Thread(stateLoop) { Name = $"{Name} stateLoop", IsBackground = true };
            stateThread.Start();
            CheckAll();
        }

        protected override void Stop()
        {
            Stopping = true;
            stateSignal.Set();
            stoppedSignal.WaitOne();
            base.Stop();
        }

        ManualResetEvent stoppedSignal = new ManualResetEvent(true);
        public bool Stopped => stoppedSignal.WaitOne(0);
        protected bool Stopping { get; set; }


        #endregion Component Implementation


        // This method is not a Component override. It is intended to be called by
        // the OnOffDevices during their Connect() phase.
        public void Connect(OnOffDevice s)
        {
            if (s == null) return;
            if (Switches == null) Switches = new OnOffDevice[Channels];

            int ch = s.Channel;
            if (Switches[ch] != null)
                Log.Record($"Replacing {Switches[ch].Name} on channel {ch} with {s.Name}");
            Switches[ch] = s;
        }


        public Action ControllerReset;

		[JsonProperty]
		public int Channels { get; set; }   // hardware limit/config
		public OnOffDevice[] Switches;

		public void ResetAll()
		{
			Command("x");
			ControllerReset?.Invoke();
		}

		public void CheckAll()
		{
			foreach(OnOffDevice s in Switches)
			{
				if (s != null && s.ActionNeeded)
					Command(command(s));
			}
        }

        string oneZeroString(OnOffStates state) => state == OnOffStates.On ? "1" : "0";
        string command(OnOffDevice s) => 
            s.State == OnOffStates.Unknown ?  $"n{s.Channel} r" :
            command(s, oneZeroString(s.TargetState));
        string command(OnOffDevice s, string oneZero) => $"n{s.Channel} {oneZero} r";

        public void RequestService(OnOffDevice s)
		{
            ObjectPair op = new ObjectPair(s, oneZeroString(s.TargetState));
            lock (ServiceQ) ServiceQ.Enqueue(op);
            sqThreadSignal.Set();
        }

        Thread stateThread;
		AutoResetEvent stateSignal = new AutoResetEvent(false);

		void stateLoop()
		{
            stoppedSignal.Reset();
            bool signalReceived = false;
			try
			{
				while (!Stopping)
				{
					if (ServiceQ.Count == 0)
						CheckAll();

                    signalReceived = stateSignal.WaitOne(IdleTimeout);
                    if (LogEverything)
                        Log.Record(signalReceived ? "Signal received" : $"{IdleTimeout} ms timeout");
				}
			}
			catch (Exception e)
			{
				if (LogEverything)
					Log.Record("Exception in {Name} stateLoop: " + e.ToString());
				else
					Notice.Send(e.ToString());
			}
            stoppedSignal.Set();
        }

		Queue<ObjectPair> ServiceQ = new Queue<ObjectPair>();
		Thread sqThread;
		AutoResetEvent sqThreadSignal = new AutoResetEvent(false);

		AutoResetEvent responseSignal = new AutoResetEvent(false);

		void serviceQ()
		{
            SolenoidValve sv = null;
            bool onOff;

			try
			{
                while (true)
				{
                    if (sv != null)
                    {
                        // wait until the switch is in the requested state
                        while (sv.IsOn != sv.ActiveState)
                            responseSignal.WaitOne(10);

                        // then wait until any motion is complete
                        var timeleft = sv.MillisecondsToChangeState - sv.MillisecondsInState;
                        if (timeleft > 0)
                            Thread.Sleep((int)timeleft);
                        sv.Active = false;
                        sv = null;
                    }

                    int count;
                    lock (ServiceQ) count = ServiceQ.Count;
                    if (count > 0 && !SerialDevice.Disconnected)
                    {
                        ObjectPair op;
                        lock (ServiceQ) op = ServiceQ.Dequeue();
                        var device = op.x as OnOffDevice;
                        var oneZeroStr = op.y as string;

                        var cmd = command(device, oneZeroStr);

                        if (LogCommands || LogEverything) Log.Record("out: " + cmd);
						if (!Command(cmd))
							Log.LogParsimoniously("Couldn't transmit command: [" + cmd + "]");

                        sv = device as SolenoidValve;
                        if (sv != null)
                        {
                            onOff = oneZeroStr == "1";
                            sv.ActiveState = onOff;
                            sv.Active = true;
                        }
						responseSignal.WaitOne(50);
					}
					else
						sqThreadSignal.WaitOne(500);
				}
			}
			catch (Exception e)
			{
				if (LogEverything)
					Log.Record(Name + ": Exception in ProcessCommands(): " + e.ToString());
				else
					Notice.Send(e.ToString());
			}
		}

		void ProcessResponse(string report)
		{
			if (report.Length == OnOffDevice.ReportLength)
			{
				try
				{
					// channel # is in first 2 bytes of the report
					int ch = int.Parse(report.Substring(0, 2));
					if (ch >= 0 && ch <= Channels)
					{
						OnOffDevice s = Switches[ch];
						if (s != null)
							s.Report = report.Substring(0, report.Length - 2);  // strip /r/n
					}
					else Log.Record("Invalid SwitchBank Channel " + ch.ToString());
				}
				catch { Log.Record("Bad SwitchBank Controller response: [" + report + "]"); }
			}
			else
				Log.Record("Unrecognized SwitchBank response: \r\n" + report + ";\r\n Length = " + report.Length.ToString());

			responseSignal.Set();
			stateSignal.Set();
		}


		public override string ToString()
		{
			if (Switches == null) return "";
			StringBuilder sb = new StringBuilder(Name);
			sb.Append(": ");
			foreach (OnOffDevice s in Switches)
			{
				if (s != null)	// TODO: or should we show all, with state?
				{
					sb.Append("\r\n   ");
					sb.Append(s.ToString().Replace($"{Name}:", ""));
				}
			}
			return sb.ToString();
		}
	}
}
