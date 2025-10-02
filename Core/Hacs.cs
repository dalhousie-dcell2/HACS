using System;
using System.Threading;

namespace HACS.Core
{
	public static class Hacs
	{
        public static bool Connected;
        public static bool Initialized;
        public static bool Started;
        public static bool Stopped;

		public static Action OnPreConnect;
		public static Action OnConnect;
		public static Action OnPostConnect;

		public static Action OnPreInitialize;
		public static Action OnInitialize;
		public static Action OnPostInitialize;

		public static Action OnPreStart;
		public static Action OnStart;
		public static Action OnPostStart;

		public static Action OnPreStop;
		public static Action OnStop;
		public static Action OnPostStop;

		public static void Connect()
		{
			OnPreConnect?.Invoke();
			OnConnect?.Invoke();
			OnPostConnect?.Invoke();
            Connected = true;
		}

		public static void Initialize()
		{
			OnPreInitialize?.Invoke();
			OnInitialize?.Invoke();
			OnPostInitialize?.Invoke();
			Initialized = true;
		}

		public static void Start()
		{
			OnPreStart?.Invoke();
			OnStart?.Invoke();
			OnPostStart?.Invoke();
            Started = true;
		}

		public static void Stop()
		{
			OnPreStop?.Invoke();
			OnStop?.Invoke();
			OnPostStop?.Invoke();
			Stopped = true;
		}

	}
}
