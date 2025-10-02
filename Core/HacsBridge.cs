using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Resources;
using Utilities;

namespace HACS.Core
{
	public static class HacsBridge
	{
		public static ResourceManager Resources { get; set; }
	}

	/// <summary>
	/// Coordinates the startup and shutdown of a user interface and a hacs implementation
	/// </summary>
	/// <typeparam name="T"></typeparam>
	public class HacsBridge<T> where T : HacsBase, new()    // require parameterless constructor, needed for bootstrapping a new implementation
	{
		public IHacsUI _UserInterface;
		public IHacsUI UserInterface
		{
			get { return _UserInterface; }
			set { _UserInterface = value; Start(); }
		}
		public T HACSImplementation;

		public bool Initialized { get; set; }

		JsonSerializer defaultsSerializer;
		protected JsonSerializer JsonSerializer { get; set; }
		
		public string SettingsFilename
		{
			get => settingsFilename;
			set
			{
				if (!string.IsNullOrWhiteSpace(value))
				{
					settingsFilename = value;
					int period = settingsFilename.LastIndexOf('.');
					if (period < 0) period = settingsFilename.Length;
					backupSettingsFilename = settingsFilename.Insert(period, ".backup");
				}
			}
		}
		string settingsFilename = "settings.json";
		string backupSettingsFilename = "settings.backup.json";
		string defaultsFilename = "defaults.json";
		string backupDefaultsFilename = "defaults.backup.json";

        bool BootstrapNewSystem = false;
        public HacsBridge(): this(false)  {}

        public HacsBridge(bool bootstrapNewSystem)
		{
            BootstrapNewSystem = bootstrapNewSystem;
            defaultsSerializer = new JsonSerializer()
			{
				Converters = { new StringEnumConverter() },
				DefaultValueHandling = DefaultValueHandling.Include,
				Formatting = Formatting.Indented,
				TypeNameHandling = TypeNameHandling.Auto
			};

            if (bootstrapNewSystem)
            {
                JsonSerializer = new JsonSerializer()
                {
                    ContractResolver = new IgnoreDefaultsContractResolver(),
                    Converters = { new StringEnumConverter() },
                    DefaultValueHandling = DefaultValueHandling.Populate,
                    Formatting = Formatting.Indented,
                    NullValueHandling = NullValueHandling.Include,
                    TypeNameHandling = TypeNameHandling.Auto
                };
            }
            else
            {
                JsonSerializer = new JsonSerializer()
                {
                    ContractResolver = new IgnoreDefaultsContractResolver(),
                    Converters = { new StringEnumConverter() },
                    DefaultValueHandling = DefaultValueHandling.Populate,   // TODO: temporary, for debugging
                    //DefaultValueHandling = DefaultValueHandling.IgnoreAndPopulate,
                    Formatting = Formatting.Indented,
                    NullValueHandling = NullValueHandling.Include,          // TODO: temporary, for debugging
                    //NullValueHandling = NullValueHandling.Ignore,
                    TypeNameHandling = TypeNameHandling.Auto
                };
            }
        }

		void Start()
		{
            if (BootstrapNewSystem)
            {
                HACSImplementation = new T();
                SaveSettings("bootstrap.json");
                UserInterface.Close();
                return;
            }
            else
            {
                LoadDefaults();
                LoadSettings("settings.json");
                if (HACSImplementation == null)
                {
                    UserInterface.Close();
                    return;
                }
                SaveSettings("loaded.json");
            }
            Hacs.Connect();
		}

		private void loadJson(string settingsFile)
		{
			using (var reader = new StreamReader(settingsFile))
				HACSImplementation = (T)JsonSerializer.Deserialize(reader, typeof(T));
		}

		protected virtual void LoadDefaults()
		{
			var defaults = new Dictionary<string, NamedObject>();

			try
			{
				if (File.Exists(defaultsFilename))
					using (var reader = new StreamReader(defaultsFilename))
						defaults = (Dictionary<string, NamedObject>)defaultsSerializer.Deserialize(reader, typeof(Dictionary<string, NamedObject>));
			}
			catch { Notice.Send($"Failed to load '{defaultsFilename}'."); }

			for (int i = 0; i < defaults.Count; i++)
			{
				var d = defaults.ElementAt(i).Value;
				d.GetType().Default()?.SetValue(null, d);
			}
		}

		protected virtual void LoadSettings(string settingsFile)
		{
			try
			{
				loadJson(settingsFile);
			}
			catch (Exception e)
			{
				Notice.Send(e.ToString());
				HACSImplementation = default(T);
				return;
			}
			HACSImplementation.SaveSettings = SaveSettings;
			HACSImplementation.SaveSettingsToFile = SaveSettings;
		}

		private void saveJson(string filename)
		{
			using (var stream = File.CreateText(filename))
				JsonSerializer?.Serialize(stream, HACSImplementation);
		}

		protected virtual void SaveDefaults()
		{
			var types = (from assembly in AppDomain.CurrentDomain.GetAssemblies()
									  from type in assembly.GetTypes()
									  where type.IsSubclassOf(typeof(NamedObject))
									  select type);
			var defaults = new Dictionary<string, NamedObject>();

			foreach (var type in types)
			{
				if (type.Default()?.GetValue(null) is NamedObject d)
				{
					defaults.Add(d.GetType().Name, d);
				}
			}

			if (defaults?.Count > 0)
			{
				File.Delete(backupDefaultsFilename);
				File.Move(defaultsFilename, backupDefaultsFilename);

				using (var stream = File.CreateText(defaultsFilename))
					defaultsSerializer?.Serialize(stream, defaults);
			}
		}

		protected virtual void SaveSettings() { SaveSettings(SettingsFilename); }

		protected virtual void SaveSettings(string filename)
		{
			if (String.IsNullOrWhiteSpace(filename))
				throw new NullReferenceException("Settings filename can not be null or whitespace.");

			// TODO
			//try
			//{
			if (filename == SettingsFilename)
			{
				File.Delete(backupSettingsFilename);
				File.Move(settingsFilename, backupSettingsFilename);
			}

			saveJson(filename);
			//}
			//catch (Exception e)
			//{
			//	EventLog?.Record(e.ToString());
			//}
		}

		public void UILoaded()
		{
			Hacs.Initialize();
		}

		public void UIShown()
		{
			Hacs.Start();
		}

		public void UIClosing()
		{
			SaveDefaults();
			Hacs.Stop();
		}
	}
}
