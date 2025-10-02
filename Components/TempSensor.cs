using HACS.Core;
using Newtonsoft.Json;
using System.ComponentModel;
using Utilities;

namespace HACS.Components
{
	public class TempSensor : DynamicQuantity, ITemperature
	{
		#region Component Implementation

		[HacsConnect]
		protected virtual void Connect()
        {
			Controller = Find<ThermalController>(_controllerName);
            Controller?.Connect(this);
        }

		#endregion Component Implementation


		// Thermocouple Report
		//           1         2         3         4         5         6
		// 0123456789012345678901234567890123456789012345678901234567890
		// CH T __TEMP ___CJT Error
		// ## # ####.# ####.# #####
		public static string ReportHeader = "CH T __TEMP ___CJT Error\r\n";
		public static int ReportLength = ReportHeader.Length;	// line terminator included
		public int ReportsReceived { get; private set; }

		string _Report;
		
		public string Report
		{
			get { return _Report; } 
			set 
			{ 
				_Report = value; 
				interpretReport();
				ReportsReceived++;
				Update();
				StateChanged?.Invoke();
			}
		}

		[JsonProperty("Controller")]
		string controllerName { get => Controller?.Name; set => _controllerName = value; }
		string _controllerName;
		public ThermalController Controller { get; set; }

		[JsonProperty, DefaultValue(-1)]
		public int Channel { get; set; }

		[JsonProperty("TCType")]
		public ThermocoupleTypes TargetTCType { get; set; }

		#region Device State

		public double Temperature => Value;

		public ThermocoupleTypes TCType { get; private set; }

		public double MuxTemperature { get; private set; }
		public int Errors { get; private set; }

		#endregion Device State

		bool interpretReport()
		{
			try
			{
				// Thermocouple Report
				//           1         2         3         4         5         6
				// 0123456789012345678901234567890123456789012345678901234567890
				// CH T __TEMP ___CJT Error
				// ## # ####.# ####.# #####
				TCType = (ThermocoupleTypes)int.Parse(_Report.Substring(3, 1));
				Update(double.Parse(_Report.Substring(5, 6)));
				MuxTemperature = double.Parse(_Report.Substring(12, 6));
				Errors = int.Parse(_Report.Substring(19, 5));
				return true;
			}
			catch { return false; }
		}

		public void SetThermocoupleType(ThermocoupleTypes tcType)
		{
			TargetTCType = tcType;
			Update();
		}

		public void Update()
		{
			if (!Initialized || ReportsReceived == 0) return;

			if (TCType != TargetTCType)
				Controller.Command($"tn{Channel:0} tt{(int)TargetTCType:0}");
			else
				return;

			Controller.Command($"tn{Channel:0} r");
		}

		public override string ToString()
		{
			return $"{Name}: {Temperature} {UnitSymbol}" +
				Utility.IndentLines(
					$"\r\n{ReportHeader}{Report}" +
					$"\r\n({Controller.Name} Ch {Channel})"
				);
		}
	}
}
