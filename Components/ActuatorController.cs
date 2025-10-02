using HACS.Core;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using Utilities;

namespace HACS.Components
{
	public class ActuatorController : Controller
    {
		#region Component Implementation

		protected override void Initialize()
        {
            ResponseProcessor = ProcessControllerResponse;
            if (Actuator != null)
                Actuator.ResponseProcessor = ProcessActuatorResponse;

            base.Initialize();
        }

        [HacsStart]
        protected virtual void Start()
        {
            Stopping = false;
            sqThread = new Thread(serviceQ) { Name = $"{Name} serviceQ", IsBackground = true };
            sqThread.Start();
        }

        protected override void Stop()
        {
            Stopping = true;
            CRRSignal.Set();
            ARRSignal.Set();
            sqSignal.Set();
            stoppedSignal.WaitOne();
            base.Stop();
        }

        ManualResetEvent stoppedSignal = new ManualResetEvent(true);
        public bool Stopped => stoppedSignal.WaitOne(0);
        protected bool Stopping { get; set; }

        #endregion Component Implementation

        // This method is not a Component override. It is intended to be called by
        // the Actuators during their Connect() phase.
        public void Connect(CpwActuator a)
        {
            if (a == null) return;
            if (Actuators == null) Actuators = new CpwActuator[Channels];

            int ch = a.Channel;
            if (Actuators[ch] != null)
                Log.Record($"Replacing {Actuators[ch].Name} on channel {ch} with {a.Name}");
            Actuators[ch] = a;
        }

        public enum States { Free, Configuring, Confirming, Going, AwaitingMotion, AwaitingFinish, Aborting }

        [JsonProperty, DefaultValue(64)]
        public int Channels { get; set; }   // hardware limit

		/// <summary>
		// This SerialDevice Controller is for actuators with direct serial communications
		/// </summary>
		[JsonProperty]
		public Controller Actuator { get; set; }

		#region fields

		// for Actuator serial device
		Stopwatch actuatorTxRxStopwatch = new Stopwatch();

		Queue<ObjectPair> ServiceQ = new Queue<ObjectPair>();
        Thread sqThread;
        AutoResetEvent sqSignal = new AutoResetEvent(false);

        bool ControllerResponseExpected = false;
        AutoResetEvent CRRSignal = new AutoResetEvent(false);       // Controller ResponseRecieved

        bool ActuatorResponseExpected = false;
        AutoResetEvent ARRSignal = new AutoResetEvent(false);       // Actuator ResponseRecieved

        bool Aborting = false;

        public CpwActuator[] Actuators;

        public double Voltage;

        #endregion fields

        #region Properties

        public States State { get; private set; }

		
		public long ActuatorResponseTime
		{
			get
			{
				long ms; lock (actuatorTxRxStopwatch) ms = actuatorTxRxStopwatch.ElapsedMilliseconds;
				if (ms > _ActuatorResponseTime) _ActuatorResponseTime = ms;
				return _ActuatorResponseTime;
			}
		}
		long _ActuatorResponseTime;
		public bool ActuatorResponseTimedOut => ActuatorResponseTime > ResponseTimeout;

		#endregion Properties

		public override void Reset() { base.Reset(); Actuator.Reset(); lock (actuatorTxRxStopwatch) actuatorTxRxStopwatch.Stop(); }

		public bool Busy
		{
			get
			{
				bool busy = !base.Idle || CurrentActuator != null;
				if (!busy)
					lock (ServiceQ) busy = ServiceQ.Count > 0;
				return busy;
			}
		}

        public override void WaitForIdle()
        {
            while (Busy) Thread.Sleep(20);
        }

        public void RequestService(CpwActuator a, IActuatorOperation operation)
        {
            ObjectPair op = new ObjectPair(a, operation);
            lock (ServiceQ) ServiceQ.Enqueue(op);
            sqSignal.Set();
        }

        public void Abort()
        {
            if (Aborting) return;
            Aborting = true;
            lock (ServiceQ)
            {
                while (ServiceQ.Count > 0)
                {
                    ObjectPair op = ServiceQ.Dequeue();
                    (op.x as CpwActuator).Active = false;
                }
            }
        }

        public CpwActuator CurrentActuator = null;
        public ActuatorOperation CurrentOperation = null;

        // runs in sqThread
        void serviceQ()
        {
            stoppedSignal.Reset();
            try
            {
                while (!Stopping)
                {
                    if (CurrentActuator != null)
                    {
                        do
                        {
                            operate(CurrentActuator);

                            bool timedOut = false;
                            if (ControllerResponseExpected && ActuatorResponseExpected)
                                timedOut = !WaitHandle.WaitAll(new WaitHandle[] { CRRSignal, ARRSignal }, ResponseTimeout);
                            else if (ControllerResponseExpected)
                                timedOut = !CRRSignal.WaitOne(ResponseTimeout);
                            else if (ActuatorResponseExpected)
                                timedOut = !ARRSignal.WaitOne(ResponseTimeout);
                            if (LogEverything && timedOut)
                                Log.Record($"serviceQ: Actuator response timeout");

                        } while (!Stopping && State != States.Free);
                        CurrentActuator = null;
                        CurrentOperation = null;
                    }

                    int count;
                    lock (ServiceQ) count = ServiceQ.Count;
                    if (count > 0 && !SerialDevice.Disconnected)
                    {
                        ObjectPair op;
                        lock (ServiceQ) op = ServiceQ.Dequeue();
                        CurrentActuator = op.x as CpwActuator;
                        CurrentOperation = op.y as ActuatorOperation;
                    }
                    else
                    {
                        Aborting = false;
                        sqSignal.WaitOne();   // wait for an actuator to request service
                    }
                }
            }
            catch (Exception e) { Notice.Send(e.ToString()); }
            stoppedSignal.Set();
        }

        void operate(CpwActuator a)
		{
            var v = a as RS232Valve;

			bool done = false;
			if (Aborting) State = States.Aborting;
			if (a.Stopping)
				State = States.AwaitingFinish;

			ControllerResponseExpected = false;
			ActuatorResponseExpected = false;

			switch (State)
			{
				case States.Free:
                    initiateOperation(a);
					if (a.Operation == null)
						done = true;
					else
						State = States.Configuring;
					break;
				case States.Configuring:
					configureController(a);
					State = States.Confirming;
					break;
				case States.Confirming:
					if (!a.Configured)
					{ State = States.Configuring; }
					else
					{
						if (v == null || v.WaitingToGo)
							State = States.Going;
						else
							configureActuator(v);
					}
					break;
				case States.Going:
                    sendGoCommand(a);
					State = States.AwaitingMotion;
					break;
				case States.AwaitingMotion:
                    if (a.InMotion || a.MotionInhibited)
                        State = States.AwaitingFinish;
                    else
                        checkForMotion(a);
					break;
				case States.AwaitingFinish:
                    if (a.Stopped)
                        done = true;
                    else
                        checkForStopped(a);
					break;
				case States.Aborting:
                    if (a.Stopped)
                        done = true;
                    else
                        stopOperation(a);
					break;
				default:
					break;
			}
			if (done)
			{
				a.Active = false;
				Aborting = false;
                State = States.Free;
            }
        }

        void initiateOperation(CpwActuator a)
        {
			// Temporary: change channel, to zero Actuator controller-reported conditions
			// Modify firmware: add command to do the zeroing.
			ControllerCommand($"n{(a.Channel == 63 ? 62 : 63)} n{a.Channel}");
            a.Operation = CurrentOperation;
            a.Active = true;
        }

        void configureController(CpwActuator a)
        {
            if (!(a is RS232Valve))
                ControllerCommand($"p{a.Operation.Value}");
			if (CpwActuator.DefaultConfiguration is string defaultConfig)
				foreach (string cmd in defaultConfig.Split(' '))
					ControllerCommand(cmd);
			if (a.Operation?.Configuration is string config)
				foreach (string cmd in config.Split(' '))
					ControllerCommand(cmd);
            Thread.Sleep(40);   // give the device time to complete the commanded operations
			ControllerCommand("r");
        }

        void configureActuator(RS232Valve v)
        {
            // Issue a 'stop/zero' command to ensure the next position command can be detected
            ActuatorCommand("0");
            Thread.Sleep(10);	// give the device time to complete the 0 operation
            ActuatorCommand("r");
        }

        void sendGoCommand(CpwActuator a)
        {
			ControllerCommand("g");
            if (a is RS232Valve v)
                SendActuatorGoCommand(v);

			// well, now we are... is it a real problem?
			//SerialDevice.WaitForIdle(); // don't do this wait before SendActuatorGoCommand
            // after this, reports should indicate the commands were received, but the action should still be incomplete
        }

        int PriorMovement = 0;
        int CommandedMovement = 0;
        void SendActuatorGoCommand(RS232Valve v)
        {
            int tgtpos = v.Operation.Value + (v.Operation.Incremental ? v.Position : 0);
            if (tgtpos > v.PositionMax) tgtpos = v.PositionMax;
            if (tgtpos < v.PositionMin) tgtpos = v.PositionMin;

            PriorMovement = 0;
            CommandedMovement = tgtpos - v.Position;
            if (CommandedMovement != 0)
                ActuatorCommand($"g{CommandedMovement}");
        }

        void checkForMotion(CpwActuator a)
        {
            ControllerCommand("g r");
            if (a is RS232Valve)
                ActuatorCommand("r");
        }

        void checkForStopped(CpwActuator a)
        {
            var v = a as RS232Valve;
            var controllerStopped = v?.ControllerStopped ?? a.Stopped;

            if (a.Stopping || controllerStopped || (v != null && v.ActuatorStopped))
                stopOperation(a);
            else
            {
                ControllerCommand("r");
                if (v != null)
                    ActuatorCommand("r");
            }
        }

        void stopOperation(CpwActuator a)
        {
            var v = a as RS232Valve;
            var controllerStopped = v?.ControllerStopped ?? a.Stopped;
			var actuatorStopped = v?.ActuatorStopped ?? true;

            if (!controllerStopped)
                ControllerCommand("s r");    // stop the Controller

            if (!actuatorStopped)
                ActuatorCommand("s r");      // stop the Actuator

			if (controllerStopped && actuatorStopped)
				a.Stopping = false;
		}

		void ControllerCommand(string cmd)
		{
			Command(cmd);
			if (LogCommands || LogEverything) Log.Record($"{CurrentActuator.Name}: {cmd}");
			SerialDevice.WaitForIdle();
			if (cmd.EndsWith("r"))      // response expected
				ControllerResponseExpected = true;
		}

		void ActuatorCommand(string cmd)
		{
			Actuator?.Command(cmd);
			if (LogCommands || LogEverything) Log.Record($"{CurrentActuator.Name} Actuator: {cmd}");
			Actuator.WaitForIdle();
			if (cmd.EndsWith("r"))		// response expected
			{
				lock (actuatorTxRxStopwatch) if (!actuatorTxRxStopwatch.IsRunning) actuatorTxRxStopwatch.Restart();
				ActuatorResponseExpected = true;
			}
			else
			{
				lock (actuatorTxRxStopwatch) actuatorTxRxStopwatch.Reset();
			}
		}

		public override string ToString()
        {
            return $"{Name}: {State}";
        }

        void ProcessControllerResponse(string s)
		{
			if (s.Length == CpwActuatorState.ReportLength)
			{
				try
				{
					// channel # is in first 3 bytes of the report
					int ch = int.Parse(s.Substring(0, 3));
					if (ch >= 0 && ch <= Channels)
					{
                        CpwActuator a = Actuators[ch];
						if (a != null)
						{
							a.CpwActuatorState.Report = s.Substring(0, s.Length - 2);  // strip /r/n
							if (LogResponses || LogEverything) Log.Record($"{a.Name}: {a.CpwActuatorState.Report}");
							if (a.CpwActuatorState.ReportValid)
								Voltage = a.CpwActuatorState.ControllerVoltage;
						}
					}
					else Log.Record("Invalid ActuatorController Channel " + ch.ToString());
				}
				catch { Log.Record("Bad ActuatorController response: [" + s + "]"); }
			}
			else
				Log.Record("Unrecognized ActuatorController response: \r\n" + s + ";\r\n Length = " + s.Length.ToString());

			CRRSignal.Set();
		}

		void ProcessActuatorResponse(string s)
		{
			lock (actuatorTxRxStopwatch)
			{
				actuatorTxRxStopwatch.Stop();
				_ActuatorResponseTime = actuatorTxRxStopwatch.ElapsedMilliseconds;
			}

			if (s.Length == RS232ActuatorState.ReportLength)
			{
				if (CurrentActuator is RS232Valve v)
				{
					v.RS232ActuatorState.Report = s.Substring(0, s.Length - 2);  // strip /r/n
					if (LogResponses || LogEverything) Log.Record($"{v.Name}: {v.RS232ActuatorState.Report}");
					if (v.RS232ActuatorState.ReportValid && v.RS232ActuatorState.CommandedMovement == CommandedMovement)
						v.Position += (v.RS232ActuatorState.Movement - PriorMovement);
					PriorMovement = v.RS232ActuatorState.Movement;
				}
			}
			else
				Log.Record("Unrecognized Actuator response: \r\n" + s + ";\r\n Length = " + s.Length.ToString());

			ARRSignal.Set();
		}
	}
}
