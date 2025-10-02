using HACS.Core;
using Newtonsoft.Json;
using System.Collections.Generic;

namespace HACS.Components
{
	[JsonObject(MemberSerialization.OptIn)]
	public class SampleInfo
	{
		/// <summary>
		/// Populated automatically by the software when it creates a Sample object using this SampleInfo.
		/// </summary>
		[JsonProperty]
		public string Name { get; set; }

		/// <summary>
		/// Typically assigned by the laboratory to identify and track the sample.
		/// </summary>
		[JsonProperty]
		public string ID { get; set; }

		[JsonProperty]
		public string Process { get; set; }

		[JsonProperty]
		public bool SulfurSuspected { get; set; }

		[JsonProperty]
		public bool Take_d13C { get; set; }

		[JsonProperty]
		public double grams { get; set; }

		[JsonProperty]
		public int nAliquots { get; set; } = 0;

		public SampleInfo() { }

		public SampleInfo(SampleInfo info)
		{
			if (info is null) return;
			Name = info.Name;
			ID = info.ID;
			Process = info.Process;
			SulfurSuspected = info.SulfurSuspected;
			Take_d13C = info.Take_d13C;
			grams = info.grams;
			nAliquots = info.nAliquots;
		}

		public override string ToString()
		{
			return $"{ID}: {grams} g";
		}
	}

	public class Sample : HacsComponent
	{
		#region Component Implementation

		#endregion Component Implementation

		/// <summary>
		/// Typically assigned by the laboratory to identify and track the sample.
		/// </summary>
		[JsonProperty]
		public string ID { get; set; }

		[JsonProperty]
		public string Process { get; set; }

		[JsonProperty]
		public bool SulfurSuspected { get; set; }

		[JsonProperty]
		public bool Take_d13C { get; set; }

		[JsonProperty]
		public double grams { get; set; }		// Sample size

		public double milligrams { get { return grams * 1000; } set { grams = value / 1000; } }

		public double micrograms { get { return grams * 1000000; } set { grams = value / 1000000; } }

		[JsonProperty]
		public double ugDC { get; set; }		// micrograms of dilution (dead) carbon added

		[JsonProperty]
		public double ugC { get; set; }			// total micrograms carbon (C from the sample + ugDC)

		[JsonProperty]
		public double d13C_ugC { get; set; }

		[JsonProperty]
		public double d13C_ppm { get; set; }

		[JsonProperty]
		public int nAliquots { get; set; } = 0;

		[JsonProperty]
		public List<Aliquot> Aliquots = new List<Aliquot>();

		public Sample() { }

		public Sample(SampleInfo info)
		{
			Name = info.Name = CEGS.AssignSampleName;
			Update(info);
		}

		public void Update(SampleInfo info)
		{
			ID = info.ID;
			Process = info.Process;
			SulfurSuspected = info.SulfurSuspected;
			Take_d13C = info.Take_d13C;
			grams = info.grams;
			nAliquots = info.nAliquots;
		}
	}

	[JsonObject(MemberSerialization.OptIn)]
    public class Aliquot
    {
		[JsonProperty]
		public virtual string Name { get; set; }
		public Sample Sample { get; set; }
		[JsonProperty]
        public string GR { get; set; }
		[JsonProperty]
        public double ugC { get; set; }
		[JsonProperty]
        public double pH2Initial { get; set; }
		[JsonProperty]
        public double pH2Final { get; set; }
		[JsonProperty]
        public double ResidualExpected { get; set; }
		[JsonProperty]
        public double Residual { get; set; }
		[JsonProperty]
        public bool ResidualMeasured { get; set; }
		[JsonProperty]
        public int Tries { get; set; }

        /// <summary>
        /// Returns a clone of the given aliquot
        /// </summary>
        /// <param name="cloneMe">The aliquot to clone</param>
        public Aliquot(Aliquot cloneMe)
        {
            Name = cloneMe.Name;
            Sample = cloneMe.Sample;
            GR = cloneMe.GR;
            ugC = cloneMe.ugC;
            pH2Initial = cloneMe.pH2Initial;
            pH2Final = cloneMe.pH2Final;
            ResidualExpected = cloneMe.ResidualExpected;
            Residual = cloneMe.Residual;
            ResidualMeasured = cloneMe.ResidualMeasured;
            Tries = cloneMe.Tries;
        }

        public Aliquot()
        {
            Name = "";
            Sample = null;
            GR = "";
            ugC = 0;
            pH2Initial = 0;
            pH2Final = 0;
            ResidualExpected = 0;
            Residual = 0;
            ResidualMeasured = false;
            Tries = 0;
        }

        public Aliquot(string name) : this()
        {
            Name = name;
        }
    }
}
