using HACS.Core;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text;
using Utilities;

namespace HACS.Components
{
	public class InletPort : LinePort
	{
		#region Component Implementation

		protected override void Connect()
		{
			base.Connect();
			QuartzFurnace = Find<Heater>(_quartzFurnaceName);
			SampleFurnace = Find<Heater>(_sampleFurnaceName);
			Fan = Find<OnOffDevice>(_fanName);
			PathToVTT = FindAll<IValve>(_pathToVTTValveNames);
		}

		#endregion Component Implementation

		public enum Types { Combustion, Needle, Manual, GasSupply }

		[JsonProperty]
		public virtual List<Types> PortTypes { get; set; }

		[JsonProperty]
		public virtual Types PortType { get; set; }

		[JsonProperty("SampleInfo")]
		public SampleInfo SampleInfo { get; set; }

		public override string Contents => SampleInfo?.ID ?? "";

		// TODO Change this SampleFurnaceRaised or similar behavior?
		[JsonProperty]
		public bool NotifyCC_S { get; set; }

		[JsonProperty, DefaultValue(40)]
		public int TemperatureWarm { get; set; } = 40;

		[JsonProperty("QuartzFurnace")]
		string quartzFurnaceName { get => QuartzFurnace?.Name; set => _quartzFurnaceName = value; }
		string _quartzFurnaceName;
		public Heater QuartzFurnace { get; set; }

		[JsonProperty("SampleFurnace")]
		string sampleFurnaceName { get => SampleFurnace?.Name; set => _sampleFurnaceName = value; }
		string _sampleFurnaceName;
		public Heater SampleFurnace { get; set; }

		[JsonProperty("Fan")]
		string fanName { get => Fan?.Name; set => _fanName = value; }
		string _fanName;
		public OnOffDevice Fan { get; set; }

		[JsonProperty("PathToVTT")]
		List<string> pathToVTTValveNames { get => PathToVTT?.Names(); set => _pathToVTTValveNames = value; }
		List<string> _pathToVTTValveNames;
		public List<IValve> PathToVTT { get; set; }

		public virtual void TurnOffFurnaces()
		{
			QuartzFurnace?.TurnOff();
			SampleFurnace?.TurnOff();
		}

		public virtual void Update()
		{
			if (Fan is null)
				return;
			if ((QuartzFurnace?.IsOn ?? false) || SampleFurnace?.Temperature >= TemperatureWarm)
				Fan.TurnOn();
			else
				Fan.TurnOff();
		}

		public override string ToString()
		{
			var sb = new StringBuilder($"{Name}: {State}");
			if (SampleInfo != null)
				sb.Append($", {SampleInfo.ID}, {SampleInfo.grams} g");
			var sb2 = new StringBuilder();
			if (SampleFurnace != null) sb2.Append($"\r\n{SampleFurnace}");
			if (QuartzFurnace != null) sb2.Append($"\r\n{QuartzFurnace}");
			if (Fan != null) sb2.Append($"\r\n{Fan}");
			return sb.Append(Utility.IndentLines(sb2.ToString())).ToString();
		}
	}
}
