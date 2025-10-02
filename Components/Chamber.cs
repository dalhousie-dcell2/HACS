using HACS.Core;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;

namespace HACS.Components
{
	public class Chamber : HacsComponent, IChamber
	{
		#region Component Implementation
		[HacsConnect]
		protected virtual void Connect()
		{
			Pressure = Find<DynamicQuantity>(_pressureName);
			Temperature = Find<DynamicQuantity>(_temperatureName);
			Heater = Find<Heater>(_heaterName);
			Coldfinger = Find<FTColdfinger>(_coldfingerName);
			VTColdfinger = Find<VTColdfinger>(_vtColdfingerName);
		}

		#endregion Component Implementation

		/// <summary>
		/// The chamber volume in milliliters / cubic centimeters
		/// </summary>
		[JsonProperty]
		public double MilliLiters { get; set; }

		[JsonProperty("Pressure")]
		string pressureName { get => Pressure?.Name; set => _pressureName = value; }
		string _pressureName;
		public DynamicQuantity Pressure { get; set; }

		[JsonProperty("Temperature")]
		string temperatureName { get => Temperature?.Name; set => _temperatureName = value; }
		string _temperatureName;
		public DynamicQuantity Temperature { get; set; }

		[JsonProperty("Heater")]
		string heaterName { get => Heater?.Name; set => _heaterName = value; }
		string _heaterName;
		public Heater Heater { get; set; }

		[JsonProperty("Coldfinger")]
		string coldfingerName { get => Coldfinger?.Name; set => _coldfingerName = value; }
		string _coldfingerName;
		public FTColdfinger Coldfinger { get; set; }

		[JsonProperty("VTColdfinger")]
		string vtColdfingerName { get => VTColdfinger?.Name; set => _vtColdfingerName = value; }
		string _vtColdfingerName;
		public VTColdfinger VTColdfinger { get; set; }

		[JsonProperty]
		public bool Dirty { get; set; }

		public Action Clean { get; set; }
	}

	public class FlowChamber : Chamber
	{
		protected override void Connect()
		{
			base.Connect();
			FlowManager = Find<FlowManager>(_flowManagerName);
		}

		[JsonProperty("FlowManager")]
		string flowManagerName { get => FlowManager?.Name; set => _flowManagerName = value; }
		string _flowManagerName;
		public FlowManager FlowManager { get; set; }

		public RS232Valve FlowValve => FlowManager?.FlowValve;

		//[JsonProperty("BypassValve")]
		//string bypassValveName { get => BypassValve?.Name; set => _bypassValveName = value; }
		//string _bypassValveName;
		//public RS232Valve BypassValve { get; set; }

	}
}