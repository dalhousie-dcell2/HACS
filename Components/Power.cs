using HACS.Core;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using Utilities;

namespace HACS.Components
{
	public class Power : HacsComponent
	{
		#region Component Implementation
		[HacsConnect]
		protected virtual void Connect()
		{
			DC5V = Find<DynamicQuantity>(_dc5VName);
			MainsDetect = Find<DynamicQuantity>(_mainsDetectName);
		}

		#endregion Component Implementation

		[JsonProperty("DC5V")]
		string dc5VName { get => DC5V?.Name; set => _dc5VName = value; }
		string _dc5VName;
		public DynamicQuantity DC5V { get; set; }

		[JsonProperty("MainsDetect")]
		string mainsDetectName { get => MainsDetect?.Name; set => _mainsDetectName = value; }
		string _mainsDetectName;
		public DynamicQuantity MainsDetect { get; set; }

		[JsonProperty, DefaultValue(4.0)]
		public double MainsDetectMinimum { get; set;} = 4.0;

		public bool MainsIsDown => MainsDetect < MainsDetectMinimum;
		public Stopwatch MainsDownTimer = new Stopwatch();

		[JsonProperty]
		int milliSecondsMainsDownLimit { get; set; }
		public bool MainsHasFailed => MainsDownTimer.ElapsedMilliseconds > milliSecondsMainsDownLimit;

		public Action MainsDown { get; set; }
		public Action MainsRestored { get; set; }
		public Action MainsFailed { get; set; }

        bool failureHandled = false;
		public void Update()
		{
			// Power monitoring is not possible if we can't read voltages.
			if (MainsDetect is IMeter m && !m.Daq.IsUp)
				return;

			if (MainsIsDown)
			{
				if (!MainsDownTimer.IsRunning)
				{
					MainsDownTimer.Restart();
					MainsDown?.Invoke();
                    failureHandled = false;
				}
				else if (MainsHasFailed && !failureHandled)
				{
					MainsFailed?.Invoke();
                    failureHandled = true;
				}
			}
			else if (MainsDownTimer.IsRunning)
			{
				MainsDownTimer.Stop();
				MainsDownTimer.Reset();
				MainsRestored?.Invoke();
			}
		}
	}
}