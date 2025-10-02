using HACS.Core;
using Newtonsoft.Json;

namespace HACS.Components
{
	public class Port : Chamber
	{
		#region Component Implementation

		protected override void Connect()
		{
			base.Connect();
			Valve = Find<IValve>(_valveName);
		}

		#endregion Component Implementation

		[JsonProperty("Valve")]
		string valveName { get => Valve?.Name; set => _valveName = value; }
		string _valveName;
        public IValve Valve { get; set; }

		public void Open() => Valve?.OpenWait();
		public void Close() => Valve?.CloseWait();
		public bool IsOpened => Valve?.IsOpened ?? true;
		public bool IsClosed => Valve?.IsClosed ?? false;
    }
}