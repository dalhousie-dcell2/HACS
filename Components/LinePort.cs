using Newtonsoft.Json;

namespace HACS.Components
{
	public class LinePort : Port
	{
		#region Component Implementation

		#endregion Component Implementation

		// TODO add Empty?
		public enum States { Loaded, Prepared, InProcess, Complete }

		[JsonProperty]
		public virtual States State { get; set; }

		public Aliquot Aliquot { get; set; }

		public virtual string Contents => Aliquot?.Name ?? "";

		public override string ToString()
		{
			string s = Name + ": " + State.ToString();
			if (!string.IsNullOrEmpty(Contents))
				s += " (" + Contents + ")";
			return s;
		}
	}
}
