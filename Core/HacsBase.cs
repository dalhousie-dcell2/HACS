using HACS.Components;
using System;

namespace HACS.Core
{
	public abstract class HacsBase : HacsComponent
	{
		public Action SaveSettings;
		public Action<string> SaveSettingsToFile;

		public HacsLog EventLog;
	}
}
