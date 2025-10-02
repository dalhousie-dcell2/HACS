using HACS.Core;
using Newtonsoft.Json;
using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using Utilities;

namespace HACS.Components
{
	public class StateManager : HacsComponent
	{
		[HacsStart]
		protected virtual void Start()
		{
			Stopping = false;
			stateThread = new Thread(StateLoop) { Name = $"{Name} StateLoop", IsBackground = true };
			stateThread.Start();
			StateStopwatch.Restart();
		}

		[HacsStop]
		protected virtual void Stop()
		{
			Stopping = true;
			stateSignal.Set();
			stoppedSignal.WaitOne();
		}
		
		ManualResetEvent stoppedSignal = new ManualResetEvent(true);
		public bool Stopped => stoppedSignal.WaitOne(0);
		protected bool Stopping { get; set; }

		[JsonProperty]
		public Stopwatch StateStopwatch { get; set; }
		public long MillisecondsInState => StateStopwatch.ElapsedMilliseconds;

		#region State Manager

		Thread stateThread;
		AutoResetEvent stateSignal = new AutoResetEvent(false);

		/// <summary>
		/// Maximum time (milliseconds) for idle state manager to wait before doing something.
		/// </summary>
		[JsonProperty, DefaultValue(500)]
		protected int IdleTimeout { get; set; } = 500;

		protected virtual void TargetStateChanged()
		{
			stateSignal.Set();
		}

		protected virtual void DeviceStateChanged()
		{
			stateSignal.Set();
		}

		/// <summary>
		/// Maximum time (milliseconds) for idle state manager to wait before doing something.
		/// This can be changed in ManageState(). Reset to IdleTimeout at the beginning of each loop.
		/// </summary>
		protected int idleTimeout;
		protected virtual void StateLoop()
		{
			stoppedSignal.Reset();
			try
			{
				while (!Stopping)
				{
					idleTimeout = IdleTimeout;
					ManageState();
					stateSignal.WaitOne(idleTimeout);
				}
			}
			catch (Exception e) { Notice.Send(e.ToString()); }
			stoppedSignal.Set();
		}

		protected virtual void ManageState() { }

		#endregion

		protected void Wait() =>
			Thread.Sleep(35);

		public override string ToString()
		{
			return $"{Name}: {(Stopped ? "Stopped" : (Stopping ? "Stopping" : "Running"))}";
		}
	}

	public class StateManager<TargetStates, States> : StateManager
	{
		[JsonProperty("State")]
		public TargetStates TargetState { get; set; }

		public virtual States State { get; }

		#region Class Interface Methods -- Control the device using these functions

		public virtual void ChangeState(TargetStates targetState)
		{
			ChangeState(targetState, null);
		}

		public void ChangeState(TargetStates targetState, Predicate<StateManager<TargetStates, States>> predicate)
		{
			if (Stopped) Start();
			TargetState = targetState;
			TargetStateChanged();
			while (!predicate?.Invoke(this) ?? false)
				Wait();
		}

		#endregion

		public override string ToString()
		{
			return $"{Name}{(Stopped ? " (Stopped)" : Stopping ? " (Stopping)" : "")}: {State}";
		}
	}
}