using HACS.Core;
using Newtonsoft.Json;
using System.Collections.Generic;
using System.Text;

namespace HACS.Components
{
	/// <summary>
	/// Derives from HacsComponent (TODO: should it?), but does not belong to NamedObject dictionary
	/// The ProcessSequence Dictionary belongs to the ProcessManager that uses it.
	/// </summary>
	public class ProcessSequence : HacsComponent
	{
		#region Component Implementation

		#endregion Component Implementation

		[JsonProperty] public InletPort.Types PortType { get; set; }

		[JsonProperty] public List<string> CheckList { get; set; }

		[JsonProperty] public List<ProcessSequenceStep> Steps { get; set; }

		public ProcessSequence() { }

        public ProcessSequence(string name) : this(name, InletPort.Types.Combustion) { }

		public ProcessSequence(string name, InletPort.Types source)
		{
			Name = name;
			PortType = source;
			Steps = new List<ProcessSequenceStep>();
		}

		public ProcessSequence Clone()
		{
			ProcessSequence ps = new ProcessSequence(Name, PortType);
            Steps.ForEach(pss => ps.Steps.Add(pss.Clone()));
			return ps;
		}

        public override string ToString() => Name;
	}

    public class ProcessSequenceStep : INamedObject
    {
		
		public virtual string Name { get; set; }

        public ProcessSequenceStep() { }

		public ProcessSequenceStep(string name) { Name = name; }

		public virtual ProcessSequenceStep Clone() => new ProcessSequenceStep(Name);

		public override string ToString()
		{
			if (Name.EndsWith("_"))
				return Name.Substring(0, Name.Length - 1);
			return Name;
		}
	}

	public class CombustionStep : ProcessSequenceStep
	{
		public int Temperature;
		public int Minutes;
		public bool AdmitO2;
		public bool OpenLine;
		public bool WaitForSetpoint;

        public CombustionStep() : this(25, 0, false, false, false) { }

        public CombustionStep(int temperature, int minutes, bool admitO2, bool openLine, bool waitForSetpoint)
            : this("Combust", temperature, minutes, admitO2, openLine, waitForSetpoint) { }

		public CombustionStep(string name, int temperature, int minutes, bool admitO2, bool openLine, bool waitForSetpoint)
		{
			Name = name;
			Temperature = temperature;
			Minutes = minutes;
			AdmitO2 = admitO2;
			OpenLine = openLine;
			WaitForSetpoint = waitForSetpoint;
		}

		public override ProcessSequenceStep Clone() =>
            new CombustionStep(Name, Temperature, Minutes, AdmitO2, OpenLine, WaitForSetpoint);

		public override string ToString()
		{
            var sb = new StringBuilder($"{Name} at {Temperature} for {Minutes} minutes.");
			if (AdmitO2)
				sb.Append(" Admit O2.");
			if (OpenLine)
				sb.Append(" Open Line.");
			if (WaitForSetpoint)
				sb.Append(" Wait For Setpoint.");
			return sb.ToString();
		}
	}

	public class WaitMinutesStep : ProcessSequenceStep
	{
		public int Minutes;

        public WaitMinutesStep() : this(0) { }

        public WaitMinutesStep(int minutes) : this("Wait Minutes", minutes) { }

		public WaitMinutesStep(string name, int minutes)
		{
			Name = name;
			Minutes = minutes;
		}

		public override ProcessSequenceStep Clone() => new WaitMinutesStep(Name, Minutes);

		public override string ToString() => $"Wait for {Minutes} minutes.";
	}
}
