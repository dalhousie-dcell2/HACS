using HACS.Core;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Threading;
using Utilities;

namespace HACS.Components
{	public class CEGS : ProcessManager, ISampleOwner
    {
		/// <summary>
		/// Next available Sample Number. Provides a unique Sample.Name for each sample processed.
		/// </summary>
		[JsonProperty]
		static int SampleCounter { get; set; }
		/// <summary>
		/// Generates a new unique Sample Name.
		/// </summary>
		public static string AssignSampleName => $"{SampleCounter++}";

		#region Component Implementation

		[HacsPreConnect]
		protected virtual void PreConnect()
		{
			SolenoidValve.SolenoidValveDelay = SolenoidValveDelay;

			// HacsLog needs these early
			HacsLog.LogFolder = LogFolder;
			HacsLog.ArchiveFolder = ArchiveFolder;

			#region Data Logs
			VMPLog = Find<HacsLog>("VMPLog");
			GRPLog = Find<HacsLog>("GRPLog");
			FTCLog = Find<HacsLog>("FTCLog");
			VLog = Find<HacsLog>("VLog");
			TLog = Find<HacsLog>("TLog");
			PLog = Find<HacsLog>("PLog");
			AmbientLog = Find<HacsLog>("AmbientLog");
			MCLog = Find<HacsLog>("MCLog");
			VTTLog = Find<HacsLog>("VTTLog");
			SampleLog = Find<HacsLog>("SampleLog");
			EventLog = Find<HacsLog>("EventLog");

			VMPLog.Update = logP_VMStatus;
			GRPLog.Update = logGRStatus;
			FTCLog.Update = logFTCStatus;
			TLog.Update = logTemperatureStatus;
			PLog.Update = logPressureStatus;
			AmbientLog.Update = logAmbientStatus;
			MCLog.Update = logMCStatus;
			VTTLog.Update = logVTTStatus;
			#endregion Data Logs
		}

		[HacsConnect]
		protected virtual void Connect()
		{
			#region VacuumSystems
			VacuumSystem = Find<VacuumSystem>("VacuumSystem");
			#endregion VacuumSystems

			#region Chambers, Ports, Sections
			// VacuumManifold sections
			IM = Find<Section>("IM");
			VTT = Find<Section>("VTT");
			CuAg_d13C = Find<Section>("CuAg_d13C");  // includes CuAg, MC, MCU, MCL, Split, GM, d13C Chambers
			VttChamber = Find<FlowChamber>("VTT");

			CuAg = Find<Section>("CuAg");
			MC = Find<Section>("MC");
			Split = Find<Section>("Split");
			GM = Find<Section>("GM");
			d13C = Find<Section>("d13C");

			IM_VTT = Find<Section>("IM_VTT");
			VTT_CuAg = Find<Section>("VTT_CuAg");
			VTT_MC = Find<Section>("VTT_MC");
			CuAg_MC = Find<Section>("CuAg_MC");
			MC_Split = Find<Section>("MC_Split");
			MC_GM = Find<Section>("MC_GM");
			GM_d13C = Find<Section>("GM_d13C");

			VP = Find<LinePort>("VP");
			IP1 = Find<InletPort>("IP1");

			Ambient = Find<Chamber>("Ambient");

			InletPorts = new CachedList<InletPort>();
			#endregion Chambers, Ports, Sections

			#region GRs
			GR = new GraphiteReactor[6];
			GR[0] = Find<GraphiteReactor>("GR1");
			GR[1] = Find<GraphiteReactor>("GR2");
			GR[2] = Find<GraphiteReactor>("GR3");
			GR[3] = Find<GraphiteReactor>("GR4");
			GR[4] = Find<GraphiteReactor>("GR5");
			GR[5] = Find<GraphiteReactor>("GR6");
			#endregion GRs

			#region DynamicQuantities
			ugCinMC = Find<DynamicQuantity>("ugCinMC");
			#endregion DynamicQuantities

			// move these to (Destination)Section? e.g., IM.gs_O2, MC_GM.gs_He, etc
			#region GasSupplies
			gs_O2_IM = Find<GasSupply>("gs_O2_IM");
			gs_He_IM = Find<GasSupply>("gs_He_IM");
			gs_He_VTT = Find<GasSupply>("gs_He_VTT");
			gs_He_GM = Find<GasSupply>("gs_He_GM");
			gs_He_GM_d13C = Find<GasSupply>("gs_He_GM_d13C");
			gs_He_MC = Find<GasSupply>("gs_He_MC");
			gs_He_MC_GM = Find<GasSupply>("gs_He_MC_GM");
			gs_He_IM_GM = Find<GasSupply>("gs_He_IM_GM");
			gs_CO2_MC = Find<GasSupply>("gs_CO2_MC");
			gs_H2_GM = Find<GasSupply>("gs_H2_GM");
			gs_He_VTT_MC = Find<GasSupply>("gs_He_VTT_MC");
			#endregion GasSupplies

			Power = Find<Power>("Power");
			InletPort = Find<InletPort>(_inletPortName);
			Sample = Find<Sample>(_sampleName);
		}

		[HacsPostConnect]
		protected virtual void PostConnect()
		{
			//#region FTCs
			ftc_CuAg = Find<Chamber>("CuAg").Coldfinger;
			ftc_MC = Find<Chamber>("MC").Coldfinger;
			ftc_VP = Find<Chamber>("VP").Coldfinger;
			//#endregion FTCs

			//#region VTColdfingers
			VTC = VttChamber.VTColdfinger;
			//#endregion VTColdfingers

			Power.MainsDown += OnMainsDown;
			Power.MainsFailed += OnMainsFailed;
			Power.MainsRestored += OnMainsRestored;

			foreach (var x in LnManifolds.Values)
			{
				x.OverflowDetected += OnOverflowDetected;
				x.SlowToFill += OnSlowToFill;
			}

			AlertManager.EventLog = EventLog;

			MC.Pressure.StateChanged += updateSampleMeasurement;

			Find<Chamber>("VTT").Clean = clean_VTT;

			// TODO This needs to be moved to CEGS_Purdue PostConnect
			// Note: CEGS itself is not in ProcessManagers
			//foreach (var c in ProcessManagers.Values)
			//{
			//	c.ShowProcessSequenceEditor = ShowProcessSequenceEditor;
			//	c.EventLog = EventLog;
			//	c.ProcessSubStep = ProcessSubStep;
			//}

			VacuumSystem.ProcessStep = ProcessSubStep;

			foreach (var c in GasSupplies.Values)
			{
				c.Alert = Alert;
				if (c.Destination.VacuumSystem == VacuumSystem)
					c.ProcessStep = ProcessSubStep;
			}

			// This average is used instead of the individual values, because the
			// variation is mostly due to loading.
			mL_GR = 0;
			foreach (var gr in GraphiteReactors.Values)
				mL_GR += gr.MilliLiters;
			mL_GR /= GraphiteReactors.Count;

			foreach (var c in VolumeCalibrations.Values)
			{
				c.ProcessStep = ProcessStep;
				c.ProcessSubStep = ProcessSubStep;
				c.OpenLine = openLine;
				c.pressure_ok = pressure_ok;
				c.Measurement = ugCinMC;
				c.Log = SampleLog;
			}

			calculateDerivedConstants();
		}

		[HacsPostStart]
		protected virtual void PostStart()
		{
            Stopping = false;
            SystemRunTime.Start();
			startThreads();
			Started = true;
			SaveSettingsToFile("startup.json");
		}


        [HacsPreStop]
		protected virtual void PreStop()
		{
			try
			{
				EventLog.Record("System shutting down");
				Stopping = true;

                updateTimer.Dispose();
                systemLogSignal.Set();
                lowPrioritySignal.Set();
                stoppedSignal1.WaitOne();
                stoppedSignal2.WaitOne();

                // Note: controllers of multiple devices should shutdown in Stop()
                // The devices they control should have their shutdown states effected in PreStop()

            }
            catch (Exception e) { Notice.Send(e.ToString()); }
		}

        ManualResetEvent stoppedSignal1 = new ManualResetEvent(true);
        ManualResetEvent stoppedSignal2 = new ManualResetEvent(true);
        public bool Stopped => stoppedSignal1.WaitOne(0) && stoppedSignal2.WaitOne(0);
        protected bool Stopping { get; set; }



        [HacsPostStop]
		protected virtual void PostStop()
		{
			SerialPortMonitor.Stop();
		}

		#endregion Component Implementation

		#region System configuration

		#region Component lists
		[JsonProperty] public Dictionary<string, ActuatorController> ActuatorControllers { get; set; }
		[JsonProperty] public Dictionary<string, Chamber> Chambers { get; set; }
		[JsonProperty] public Dictionary<string, IDaq> Daqs { get; set; }
		[JsonProperty] public Dictionary<string, DigitalOutput> DigitalOutputs { get; set; }
		[JsonProperty] public Dictionary<string, DynamicQuantity> DynamicQuantities { get; set; }
		[JsonProperty] public Dictionary<string, FlowManager> FlowManagers { get; set; }
		[JsonProperty] public Dictionary<string, FTColdfinger> FTColdfingers { get; set; }
		[JsonProperty] public Dictionary<string, GasSupply> GasSupplies { get; set; }
		[JsonProperty] public Dictionary<string, GraphiteReactor> GraphiteReactors { get; set; }
		[JsonProperty] public Dictionary<string, HacsLog> HacsLogs { get; set; }
		[JsonProperty] public Dictionary<string, Heater> Heaters { get; set; }
		[JsonProperty] public Dictionary<string, LinePort> LinePorts { get; set; }
		[JsonProperty] public Dictionary<string, LnManifold> LnManifolds { get; set; }
		[JsonProperty] public Dictionary<string, Meter> Meters { get; set; }
		[JsonProperty] public Dictionary<string, OnOffDevice> OnOffDevices { get; set; }
		[JsonProperty] public Dictionary<string, Port> Ports { get; set; }
		[JsonProperty] public Dictionary<string, Sample> Samples { get; set; }
		[JsonProperty] public Dictionary<string, Section> Sections { get; set; }
		[JsonProperty] public Dictionary<string, SwitchBank> SwitchBanks { get; set; }
		[JsonProperty] public Dictionary<string, TempSensor> TempSensors { get; set; }
		[JsonProperty] public Dictionary<string, ThermalController> ThermalControllers { get; set; }
		[JsonProperty] public Dictionary<string, VacuumSystem> VacuumSystems { get; set; }

		// TODO: should we replace valve dictionaries with one Dictionary<string, IValve>
		[JsonProperty] public Dictionary<string, CpwValve> CpwValves { get; set; }
		[JsonProperty] public Dictionary<string, RS232Valve> RS232Valves { get; set; }
		[JsonProperty] public Dictionary<string, SolenoidValve> SolenoidValves { get; set; }
		[JsonProperty] public Dictionary<string, PneumaticValve> PneumaticValves { get; set; }
		[JsonProperty] public Dictionary<string, VolumeCalibration> VolumeCalibrations { get; set; }
		[JsonProperty] public Dictionary<string, VSPressure> VSPressures { get; set; }
		[JsonProperty] public Dictionary<string, VTColdfinger> VTColdfingers { get; set; }

		#endregion Component lists

		#region HacsComponents
		[JsonProperty] public Power Power { get; set; }

		#region Data Logs
		public HacsLog VMPLog;
		public HacsLog GRPLog;
		public HacsLog FTCLog;
		public HacsLog VLog;
		public HacsLog TLog;
		public HacsLog PLog;
		public HacsLog AmbientLog;
		public HacsLog MCLog;
		public HacsLog VTTLog;
		public HacsLog SampleLog;
		#endregion Data Logs

		#region VacuumSystems
		public VacuumSystem VacuumSystem;
		#endregion VacuumSystems

		#region Sections, Chambers, Ports
		public Section IM;
		public Section VTT;
		public Section CuAg_d13C;

		public Chamber VttChamber;

		public Section CuAg;
		public Section MC;
		public Section Split;
		public Section GM;
		public Section d13C;

		public Section IM_VTT;
		public Section VTT_CuAg;
		public Section VTT_MC;
		public Section CuAg_MC;
		public Section MC_Split;
		public Section MC_GM;
		public Section GM_d13C;

		public Chamber Ambient;
		#endregion Sections, Chambers, Ports

		#region Graphite Reactors
		public GraphiteReactor[] GR;
		#endregion Graphite Reactors

		#region Freeze-Thaw Coldfingers
		public FTColdfinger ftc_CuAg;
		public FTColdfinger ftc_MC;
		public FTColdfinger ftc_VP;
		#endregion Freeze-Thaw Coldfingers

		#region Variable Temperature Coldfingers
		public VTColdfinger VTC;
		#endregion Variable Temperature Coldfingers

		#region Line Ports
		public InletPort IP1;   // Inlet Port
		public LinePort VP;		// Vial Port
		#endregion Line Ports

		#region Dynamic Quantitites
		public DynamicQuantity ugCinMC;
		#endregion Dynamic Quantities

		#region Gas Supplies
		public GasSupply gs_O2_IM;
		//public GasSupply gs_O2_MC;    // to be used for volume calibrations in the future
		public GasSupply gs_He_IM;
		public GasSupply gs_He_VTT;
		public GasSupply gs_He_GM;
		public GasSupply gs_He_GM_d13C;
		public GasSupply gs_He_MC;
		public GasSupply gs_He_MC_GM;
		public GasSupply gs_He_IM_GM;
		public GasSupply gs_CO2_MC;
		public GasSupply gs_H2_GM;
		public GasSupply gs_He_VTT_MC;
		#endregion Gas Supplies

		#region Chamber Volumes
		double mL_GR;       // Their average
		#endregion Chamber Volumes

		#endregion HacsComponents

		#region Globals

		#region UI Communications
		public Func<bool> VerifySampleInfo;
		public Func<List<string>, List<string>, bool> VerifyRunSampleCheckList;

		public void PlaySound() => Notice.Send("PlaySound", Notice.Type.Tell);

        #endregion UI Communications

        #region Logging

        [JsonProperty, DefaultValue(@"log\")] public string LogFolder { get; set; } = @"log\";
        [JsonProperty, DefaultValue(@"log\archive\")] public string ArchiveFolder { get; set; } = @"log\archive\";

        #endregion Logging

        #region System state & operations
        [JsonProperty, DefaultValue(true)] public bool EnableWatchdogs { get; set; } = true;
        [JsonProperty, DefaultValue(true)] public bool EnableAutozero { get; set; } = true;
		[JsonProperty] public string Last_GR { get; set; }
		[JsonProperty] public int Next_GraphiteNumber { get; set; }

		public string LastAlertMessage => AlertManager.LastAlertMessage;

		#endregion System state & operations

		CachedList<InletPort> InletPorts;

		public InletPort SelectedInletPort { get; set; }

		[JsonProperty("InletPort")]
		string inletPortName { get => InletPort?.Name; set => _inletPortName = value; }
		string _inletPortName;
		protected InletPort InletPort
		{
			get => _InletPort ?? (_InletPort = SelectedInletPort);
			set => _InletPort = value;
		}
		InletPort _InletPort;

		[JsonProperty("Sample")]
		string sampleName { get => Sample?.Name; set => _sampleName = value; }
		string _sampleName;
		protected Sample Sample
		{
			get
			{
				if (_Sample is null)
				{
					if (InletPort?.SampleInfo is SampleInfo info)
					{
						if (info.Name is string name)
						{
							if (!Samples.ContainsKey(name))
								Samples[name] = new Sample(info);
							_Sample = Samples[name];
						}
					}
				}
				return _Sample;
			}
			set { _Sample = value; }
		}
		Sample _Sample;

		#endregion Globals

		#region Constants
		// The only way to alter constants is to edit settings file.

		#region System Preferences Constants
		[JsonProperty, DefaultValue(750)] public int SolenoidValveDelay { get; set; } = 750;

		#endregion System Preferences Constants

		#region Pressure Constants

		/// <summary>
		/// Usually about 10 Torr over standard; should be slightly greater 
		/// than the atmospheric pressure at any lab that will handle 
		/// gaseous samples in septum-sealed vials (including external labs).
		/// </summary>
		[JsonProperty, DefaultValue(770.0)] public double pressure_over_atm { get; set; } = 770.0;        
        /// <summary>
        /// clean enough to join sections for drying 
        /// </summary>
        [JsonProperty, DefaultValue(0.005)] public double pressure_ok { get; set; } = 0.005;
        /// <summary>
        /// clean enough to start a new sample
        /// </summary>
		[JsonProperty, DefaultValue(0.0002)] public double pressure_clean { get; set; } = 0.0002;
        /// <summary>
        /// An initial GM He pressure that will result in pressure_over_atm when expanded into an LN-frozen vial
        /// </summary>
        [JsonProperty, DefaultValue(555.0)] public double pressure_VP_He_Initial { get; set; } = 555.0;
        /// <summary>
        /// The maximum value for abs(pVP - pressure_over_atm) that is considered nominal.
        /// </summary>
		[JsonProperty, DefaultValue(18.0)] public double pressure_VP_Error { get; set; } = 18.0;
        /// <summary>
        /// An initial IM O2 pressure that will expand sufficient oxygen into the inlet port to fully combust
        /// any sample. Typically, this means enough to fully oxidize about three mg C to CO2.
        /// </summary>
		[JsonProperty, DefaultValue(1350.0)] public double pressure_IM_O2 { get; set; } = 1350.0;
        /// <summary>
        /// The VTT pressure to maintain when trapping a sample out of a carrier gas
        /// by "bleeding" the mixture through the VTT.
        /// </summary>
		[JsonProperty, DefaultValue(0.15)] public double pressure_VTT_bleed_sample { get; set; } = 0.15;
        /// <summary>
        /// The VTT pressure to maintain when bleeding a drying gas through a wet VTT.
        /// </summary>
		[JsonProperty, DefaultValue(0.2)] public double pressure_VTT_bleed_cleaning { get; set; } = 0.2;
        /// <summary>
        /// The VTT pressure at which the process should continue once the bypass valve has been opened;
        /// </summary>
		[JsonProperty, DefaultValue(0.15)] public double pressure_VTT_near_end_of_bleed { get; set; } = 0.15;
        /// <summary>
        /// The maximum upstream (IM) pressure at which the VTT flow bypass valve should be opened, after the VTT
        /// flow valve is already fully opened. Choose this pressure so that opening the bypass valve
        /// will not produce an excessive downstream pressure spike.
        /// </summary>
		[JsonProperty, DefaultValue(5.0)] public double pressure_VTT_flow_bypass { get; set; } = 5.0;
        /// <summary>
        /// The initial H2 pressure to be used when preparing Fe in the GRs for use as the graphitization catalyst.
        /// </summary>
        [JsonProperty, DefaultValue(700.0)] public double pressure_Fe_prep_H2 { get; set; } = 700.0;

        #endregion Pressure Constants

        #region Rate of Change Constants
        /// <summary>
        /// The maximum VTT flow rate (Torr/s) at which the VTT flow bypass valve should be opened, after the VTT
        /// flow valve is already fully opened. This should be a negative number. (Note that a *more* negative number
        /// represents a faster rate of flow, i.e., a faster drop in pressure.
        /// </summary>
        [JsonProperty, DefaultValue(-0.0005)] public double roc_pVTT_falling_very_slowly { get; set; } = -0.0005;
        /// <summary>
        /// The maximum falling VTT flow rate (Torr/s) that is considered to be essentially stable. 
        /// </summary>
		[JsonProperty, DefaultValue(-0.0003)] public double roc_pVTT_falling_barely { get; set; } = -0.0003;
        /// <summary>
        /// The IM pressure rate of change, following a stable flow, used to detect 
        /// that something has been put onto the IP needle (a vial or stopper).
        /// </summary>
        [JsonProperty, DefaultValue(5.0)] public double roc_pIM_plugged { get; set; } = 5.0;
        /// <summary>
        /// An IM pressure rate of change, following "plugged" detection, that indicates the 
        /// delayed slowing of the pressure increase characteristic of a vial being filled, 
        /// as distinct from the rapid drop to stability that occurs when the needle is 
        /// plugged by a stopper.
        /// </summary>
		[JsonProperty, DefaultValue(4.0)] public double roc_pIM_loaded { get; set; } = 4.0;

        #endregion Rate of Change Constants

        #region Temperature Constants
        /// <summary>
        /// Typical room temperature in the lab.
        /// </summary>
        [JsonProperty, DefaultValue(21)] public int temperature_room { get; set; } = 21;

        // TODO: MOVE THESE TO VTC class
        /// <summary>
        /// Maximum temperature at which to use the trap for collecting CO2.
        /// </summary>
        [JsonProperty, DefaultValue(-170)] public int temperature_VTT_cold { get; set; } = -170;
        /// <summary>
        /// Temperature to use for cleaning (drying) the VTT.
        /// </summary>
        [JsonProperty, DefaultValue(50)] public int temperature_VTT_cleanup { get; set; } = 50;

        // TODO: move these to the GR class
        /// <summary>
        /// Reaction temperature for trapping trace sulfur contamination in a CO2 sample onto iron powder.
        /// </summary>
		[JsonProperty, DefaultValue(400)] public int temperature_trap_sulfur { get; set; } = 400;
        /// <summary>
        /// Reaction temperature for preparing iron powder with H2 for use as a CO2 reduction catalyst.
        /// </summary>
        [JsonProperty, DefaultValue(400)] public int temperature_Fe_prep { get; set; } = 400;
        /// <summary>
        /// Less than this error is near enough to the Fe Prep reaction temperature to begin the process.
        /// </summary>
		[JsonProperty, DefaultValue(10)] public int temperature_Fe_prep_max_error { get; set; } = 10;

        #endregion

        #region Time Constants
        /// <summary>
        /// Duration of iron powder preparation process.
        /// </summary>
        [JsonProperty, DefaultValue(20)] public int minutes_Fe_prep { get; set; } = 20;
        /// <summary>
        /// How long after turn-on the quartz bed takes to reach its functional temperature range.
        /// </summary>
		[JsonProperty, DefaultValue(10)] public int minutes_CC_Q_Warmup { get; set; } = 10;
        /// <summary>
        /// Duration of the sulfur trapping process.
        /// </summary>
		[JsonProperty, DefaultValue(20)] public int minutes_trap_sulfur { get; set; } = 20;
        /// <summary>
        /// System "tick" time. Determines how often the system checks polled conditions and updates passive devices.
        /// </summary>
		[JsonProperty, DefaultValue(50)] public int milliseconds_UpdateLoop_interval { get; set; } = 50;
        #endregion

        #region Sample Measurement Constants
        //
        // fundamental constants
        //
        /// <summary>
        /// Avogadro's number (particles/mol)
        /// </summary>
        [JsonProperty, DefaultValue(6.022140857E+23)] public double L { get; set; } = 6.022140857E+23;
        /// <summary>
        /// Boltzmann constant (Pa * m^3 / K)
        /// </summary>
		[JsonProperty, DefaultValue(1.38064852E-23)] public double kB { get; set; } = 1.38064852E-23;
        /// <summary>
        /// Pascals per atm
        /// </summary>
        [JsonProperty, DefaultValue(101325.0)] public double Pa { get; set; } = 101325.0;
        /// <summary>
        /// Torr per atm
        /// </summary>
		[JsonProperty, DefaultValue(760.0)] public double Torr { get; set; } = 760.0;
        /// <summary>
        /// milliliters per liter
        /// </summary>
		[JsonProperty, DefaultValue(1000.0)] public double mL { get; set; } = 1000.0;
        /// <summary>
        /// cubic meters per liter
        /// </summary>
		[JsonProperty, DefaultValue(0.001)] public double m3 { get; set; } = 0.001;
        /// <summary>
        /// 0 °C in kelvins
        /// </summary>
		[JsonProperty, DefaultValue(273.15)] public double ZeroDegreesC { get; set; } = 273.15;
        /// <summary>
        /// mass of carbon per mole, in micrograms, assuming standard isotopic composition
        /// </summary>
		[JsonProperty, DefaultValue(12010600.0)] public double ugC_mol { get; set; } = 12010600.0;

        /// <summary>
        /// Stoichiometric ratio of hydrogen and carbon dioxide for CO2 reduction reactions.
        /// </summary>
        [JsonProperty, DefaultValue(2.0)] public double H2_CO2_stoich { get; set; } = 2.0;
        /// <summary>
        /// Target H2:CO2 ratio for graphitization, providing excess hydogen to speed reaction.
        /// </summary>
		[JsonProperty, DefaultValue(2.3)] public double H2_CO2 { get; set; }
        /// <summary>
        /// Estimated appropriate initial GM H2 pressure reduction to compensate for 
        /// higher density of H2 in frozen GR coldfinger.
        /// </summary>
		[JsonProperty, DefaultValue(0.68)] public double densityAdjustment { get; set; } = 0.68;
        /// <summary>
        /// Below this measured CO2 sample size, the system will add 14C-free dilution CO2
        /// to ensure there is enough mass for AMS measurement.
        /// </summary>
		[JsonProperty, DefaultValue(70)] public int mass_small_sample { get; set; } = 70;
        /// <summary>
        /// The minimum final mass for a diluted sample.
        /// </summary>
		[JsonProperty, DefaultValue(100)] public int mass_diluted_sample { get; set; } = 100;
        /// <summary>
        /// Above this measured CO2 sample size, a fraction will be discarded to
        /// bring the mass closer to the 1000 ug nominal for AMS measurement;
        /// </summary>
        [JsonProperty, DefaultValue(1100)] public int ugC_sample_max { get; set; } = 1100;

        /// <summary>
        ///  Boltzmann constant (Torr * mL / K)
        /// </summary>
        public double kB_Torr_mL;
        /// <summary>
        /// average number of carbon atoms per microgram
        /// </summary>
		public double nC_ug;

		// Useful volume ratios
        /// <summary>
        /// Fraction of sample remaining for AMS after d13C is taken.
        /// </summary>
		public double rAMS;
        /// <summary>
        /// Fraction of divided sample in MC port 0 (MCU aliquot size vs MC aliquot size)
        /// </summary>
		public double rMCPort0;
        /// <summary>
        /// Fraction of divided sample in MC port 1 (MCL aliquot size vs MC aliquot size)
        /// </summary>
		public double rMCPort1;
        /// <summary>
        /// Maximum mass of d13C aliquant.
        /// </summary>
		public int ugC_d13C_max;

		#endregion Sample Measurement Constants

        /// <summary>
        /// Reference data for CO2 phase equilibrium temperature as a function of pressure
        /// </summary>
		LookupTable CO2EqTable = new LookupTable(@"CO2 eq.dat");

		#endregion Constants

		#endregion System configuration

		#region System elements not saved/restored in Settings

		public virtual bool Started { get; set; }

		protected Action DuringBleed;

		#region Threading

		protected Timer updateTimer;

		// logging
		protected Thread systemLogThread;
		protected AutoResetEvent systemLogSignal = new AutoResetEvent(false);

		// low priority activity
		protected Thread lowPriorityThread;
		protected AutoResetEvent lowPrioritySignal = new AutoResetEvent(false);

		#endregion Threading

		// system conditions
		public Stopwatch SystemRunTime { get; set; } = new Stopwatch();

		// process management
		public bool SampleIsRunning => ProcessType == ProcessTypes.Sequence && !RunCompleted;

		#endregion System elements not saved in/restored from Settings

		#region Startup and ShutDown


		protected void calculateDerivedConstants()
		{
			#region Sample measurement constants
			kB_Torr_mL = kB * Torr / Pa * mL / m3;
			nC_ug = L / ugC_mol;        // number of atoms per microgram of carbon, assuming standard isotopic composition

			rAMS = 1 - d13C.MilliLiters / (MC.MilliLiters + Split.MilliLiters + GM.MilliLiters + d13C.MilliLiters);

			rMCPort0 = MC.Ports[0].MilliLiters / MC.MilliLiters;
			rMCPort1 = MC.Ports[1].MilliLiters / MC.MilliLiters;

			ugC_d13C_max = (int)((1 - rAMS) * (double)ugC_sample_max);
			#endregion Sample measurement constants
		}

		protected void startThreads()
		{
			//Alert("System Alert", "System Started");
			EventLog.Record("System Started");

			systemLogThread = new Thread(logSystemStatus)
			{
				Name = $"{Name} logSystemStatus",
				IsBackground = true
			};
			systemLogThread.Start();

			lowPriorityThread = new Thread(lowPriorityActivities)
			{
				Name = $"{Name} lowPriorityActivities",
				IsBackground = true
			};
			lowPriorityThread.Start();

			updateTimer = new Timer(UpdateTimerCallback, null, 0, milliseconds_UpdateLoop_interval);
		}

		#endregion Startup and ShutDown

		#region elementary utility functions

		/// <summary>
		/// From (pv = nkt): n = pv / kt
		/// </summary>
		/// <param name="pressure">Torr</param>
		/// <param name="volume">mL</param>
		/// <param name="temperature">°C</param>
		/// <returns></returns>
		double nParticles(double pressure, double volume, double temperature)
		{ return pressure * volume / kB_Torr_mL / (ZeroDegreesC + temperature); }

		/// <summary>
		/// From (pv = nkt): p = nkt / v.
		/// Units are Torr, K, milliliters
		/// </summary>
		/// <param name="pressure">Torr</param>
		/// <param name="volume">mL</param>
		/// <param name="temperature">°C</param>
		/// <returns></returns>
		double pressure(double nParticles, double volume, double temperature)
		{ return nParticles * kB_Torr_mL * (ZeroDegreesC + temperature) / volume; }

		/// <summary>
		/// Temperature-dependent pressure for number of particles in a fixed volume (in milliliters).
		/// </summary>
		/// <param name="nParticles"></param>
		/// <param name="volume">milliliters</param>
		/// <returns></returns>
		double TorrPerKelvin(double nParticles, double volume)
		{ return nParticles * kB_Torr_mL / volume; }

		/// <summary>
		/// The mass of carbon (in micrograms) in the chamber, assuming it contains only gaseous CO2.
		/// </summary>
		/// <param name="ch"></param>
		/// <returns></returns>
		double ugC(IChamber ch) => ugC(ch.Pressure, ch.MilliLiters, ch.Temperature);

        /// <summary>
        /// The mass of carbon, in micrograms, given a pressure of CO2, and its volume and temperature.
        /// </summary>
        /// <param name="pressure">Torr</param>
        /// <param name="volume">mL</param>
        /// <param name="temperature">°C</param>
        /// <returns></returns>
		double ugC(double pressure, double volume, double temperature)
		{ return nParticles(pressure, volume, temperature) / nC_ug; }

		#endregion elementary utility functions

		#region Periodic system activities & maintenance

		#region Logging
		// TODO Consider replacing with a database system someday; 
		// must remain compatible with DataVisualizer

		class logData
		{
			public double[] oldValues;
			public double[] values;
			public double[] limits;
			public string[] formats;

			int index = 0;
			public logData(int n)
			{
				values = new double[n];
				limits = new double[n];
				formats = new string[n];
				addMethod = addEverything;
				Start();
			}

			public void Start() => index = 0;

			Action<double, double, string> addMethod;

			void addEverything(double value, double limit, string format)
			{
				if (oldValues is null)
				{
					limits[index] = limit;
					formats[index] = format;
				}
				values[index++] = value;
			}
			void justAddValue(double value, double limit, string format) => values[index++] = value;

			public void Add(double value, double limit, string format) =>
				addMethod(value, limit, format);

			void save()
			{
				oldValues = values;
				values = new double[oldValues.Length];
				addMethod = justAddValue;
			}

			public bool Changed()
			{
				if (oldValues == null) return true;
				for (index = 0; index < values.Length; ++index)
					if (Math.Abs(oldValues[index] - values[index]) > limits[index])
						break;
				return index < values.Length;
			}

			public string Report()
			{
				var sb = new StringBuilder($"{values[0].ToString(formats[0])}");
				for (int i = 1; i < values.Length; ++i)
					sb.Append($"\t{values[i].ToString(formats[i])}");
				save();
				return sb.ToString();
			}
		}

		public double old_VSPressure;
		public string VMrpt = "";
		protected virtual void logP_VMStatus()
		{ logPvmStatus(VMPLog, VacuumSystem.Pressure, ref old_VSPressure, ref VMrpt); }

		protected virtual void logPvmStatus(HacsLog log, VSPressure p, ref double pPrior, ref string rptPrior)
		{
			string rpt = $"{log.TimeStamp()}{p.Pressure:0.00e0}\t{p.p_IG.Value:0.00e0}\t{p.p_HP.Value:0.00e0}";
			if (VSPressure.SignificantChange(pPrior, p) || log.ElapsedMilliseconds > 60000)
			{
				pPrior = p;
				if (rptPrior != "") log.WriteLine(rptPrior);
				log.WriteLine(rpt);
				rptPrior = "";
			}
			else
			{
				rptPrior = rpt;    // most recent value observed but not recorded
			}
		}

		logData GRLogData;
		protected virtual void logGRStatus()
		{
			if (GRLogData == null)
				GRLogData = new logData(GR.Length);

			GRLogData.Start();
			foreach (var x in GR)
				GRLogData.Add(x.Pressure, 0.5, "0.0");

			if (GRLogData.Changed())
				GRPLog.Record(GRLogData.Report());
		}

		logData VTTLogData;
		protected virtual void logVTTStatus()
		{
			if (VTTLogData == null)
				VTTLogData = new logData(5);

			VTTLogData.Start();
			VTTLogData.Add(VTT.Pressure, 0.003, "0.000");
			VTTLogData.Add(VTC.Temperature, 0.2, "0.0");
			VTTLogData.Add(VTC.Coldfinger.Temperature, double.MaxValue, "0.0");
			VTTLogData.Add(VTC.WireTempSensor.Temperature, double.MaxValue, "0.0");
			VTTLogData.Add(VTC.TopTempSensor.Temperature, double.MaxValue, "0.0");

			if (VTTLog.ElapsedMilliseconds > 60000 || VTTLogData.Changed())
				VTTLog.Record(VTTLogData.Report());
		}

		logData MCLogData;
		protected virtual void logMCStatus()
		{
			if (MCLogData == null)
				MCLogData = new logData(4);

			MCLogData.Start();
			MCLogData.Add(MC.Pressure, double.MaxValue, "0.000");
			MCLogData.Add(MC.Temperature, double.MaxValue, "0.00");
			MCLogData.Add(ugCinMC, 0.3, "0.0");
			MCLogData.Add(ftc_MC.Temperature, double.MaxValue, "0.0");

			if (MCLog.ElapsedMilliseconds > 30000 || MCLogData.Changed())
				MCLog.Record(MCLogData.Report());
		}

		logData PLogData;
		protected virtual void logPressureStatus()
		{
			if (PLogData == null)
				PLogData = new logData(6);

			PLogData.Start();
			PLogData.Add(Ambient.Pressure, double.MaxValue, "0.00");
			PLogData.Add(IM.Pressure, 0.9, "0");
			PLogData.Add(GM.Pressure, 0.9, "0");
			PLogData.Add(VTT.Pressure, double.MaxValue, "0.0000");
			PLogData.Add(VacuumSystem.pForeline, 0.1, "0.0000");
			PLogData.Add(VacuumSystem.Pressure, double.MaxValue, "0.0e0");

			if (PLog.ElapsedMilliseconds > 30000 || PLogData.Changed())
				PLog.Record(PLogData.Report());
		}

		logData TSLogData;
		protected virtual void logTemperatureStatus()
		{
			if (TSLogData == null)
			{
				int n = InletPorts.Count(x => x.SampleFurnace != null);
				n += GR.Length;
				TSLogData = new logData(n);
			}

			TSLogData.Start();
			foreach (var x in InletPorts)
			{
				if (x.SampleFurnace != null)
					TSLogData.Add(x.SampleFurnace.Temperature, 0.2, "0.0");
			}
			foreach (var x in GR)
				TSLogData.Add(x.FeTemperature, 1, "0.0");

			if (TLog.ElapsedMilliseconds > 300000 || TSLogData.Changed())
				TLog.Record(TSLogData.Report());
		}

		logData FTCLogData;
		protected virtual void logFTCStatus()
		{
			if (FTCLogData == null)
				FTCLogData = new logData(GR.Length + 4 + LnManifolds.Count);

			FTCLogData.Start();
			foreach (var x in GR)
				FTCLogData.Add(x.CFTemperature, 2, "0");

			FTCLogData.Add(VTC.CFTemperature, 2, "0");
			FTCLogData.Add(ftc_CuAg.Temperature, 2, "0");
			FTCLogData.Add(ftc_MC.Temperature, 2, "0");
			FTCLogData.Add(ftc_VP.Temperature, 2, "0");

			foreach (var x in LnManifolds.Values)
				FTCLogData.Add(x.LevelSensor, 2, "0");

			if (FTCLog.ElapsedMilliseconds > 30000 || FTCLogData.Changed())
				FTCLog.Record(FTCLogData.Report());
		}

		logData AmbientLogData;
		protected virtual void logAmbientStatus()
		{
			if (AmbientLogData == null)
				AmbientLogData = new logData(9 + 3 * LnManifolds.Count);

			AmbientLogData.Start();
			AmbientLogData.Add(Ambient.Temperature, 0.04, "0.00");
			AmbientLogData.Add(GM.Temperature, double.MaxValue, "0.0");

			foreach(var x in LnManifolds.Values)
				AmbientLogData.Add(x.OverflowSensor, double.MaxValue, "0.0");

			AmbientLogData.Add(MC.Temperature, double.MaxValue, "0.00");
			AmbientLogData.Add(ThermalController.List[0].CJ0Temperature, double.MaxValue, "0.0");
			AmbientLogData.Add(ThermalController.List[1].CJ0Temperature, double.MaxValue, "0.0");
			AmbientLogData.Add(ThermalController.List[2].CJ0Temperature, double.MaxValue, "0.0");
			AmbientLogData.Add(ThermalController.List[2].CJ1Temperature, double.MaxValue, "0.0");
			AmbientLogData.Add(Ambient.Pressure, double.MaxValue, "0.00");
			AmbientLogData.Add(Ambient.Temperature.RoC * 60, double.MaxValue, "0.00");  // degC per min

			foreach (var x in LnManifolds.Values)
				AmbientLogData.Add(x.LevelSensor, double.MaxValue, "0.0");

			foreach (var x in LnManifolds.Values)
				AmbientLogData.Add(x.Liters, double.MaxValue, "0.0");

			if (AmbientLog.ElapsedMilliseconds > 30000 || AmbientLogData.Changed())
				AmbientLog.Record(AmbientLogData.Report());
		}

		protected void logSystemStatus()
		{
            stoppedSignal1.Reset();
			try
			{
				while (!Stopping)
				{
                    if (!Started) continue;
                    try { HacsLog.UpdateAll(); }
                    catch (Exception e) { Notice.Send(e.ToString()); }
                    systemLogSignal.WaitOne(500);
				}
			}
			catch (Exception e) { Notice.Send(e.ToString()); }
            stoppedSignal1.Set();
        }

        #endregion Logging

        protected void UpdateTimerCallback(object state)
		{
			try
			{
				if (!Stopping)
					Update();
			}
			catch (Exception e) { Notice.Send(e.ToString()); }
		}

		public int msUpdateLoop = 0;
		public bool AllDaqsOk = false;
		protected void Update()
		{
			#region DAQs
			var daqsOk = true;
			foreach (IDaq daq in Daqs.Values)
			{
				if (!daq.IsUp)
				{
					daqsOk = false;
					if (!daq.IsStreaming)
						EventLog.LogParsimoniously(daq.Name + " is not streaming");
					else if (!daq.DataAcquired)
						EventLog.LogParsimoniously(daq.Name + ": waiting for stream to start");
					else
					{
						var error = daq.Error;
						if (error != default)
							EventLog.LogParsimoniously(error);
						daq.ClearError();
					}
				}
			}
			AllDaqsOk = daqsOk;
			#endregion DAQs

			#region Power failure watchdog
			if (Started && EnableWatchdogs)
				Power.Update();
			#endregion Power failure watchdog

			#region 100 ms
			//if (daqsOk && msUpdateLoop % 100 == 0)
			//{
			//}
			#endregion 100 ms

			#region 200 ms
			if (daqsOk && msUpdateLoop % 200 == 0)
			{
				systemLogSignal.Set();  // logSystemStatus();
			}
			#endregion 200 ms

			#region 500 ms
			if (msUpdateLoop % 500 == 0)
			{
				if (daqsOk && Started)
				{
					if (EnableAutozero) ZeroPressureGauges();

					#region manage graphite reactors
					// TODO: move as much of this as possible into the GraphiteReactor class
					foreach (var gr in GraphiteReactors.Values)
					{
						gr.Update();
						if (gr.Busy)
						{
							// graphitization is in progress
							if (gr.FurnaceUnresponsive)
								Alert("System Warning!",
									$"{gr.Name} furnace is unresponsive.");

							if (gr.ReactionNotStarting)
								Alert("System Warning!",
									$"{gr.Name} reaction hasn't started.\r\n" +
										"Are the furnaces up?");

							if (gr.ReactionNotFinishing)
							{
								Alert("System Warning!",
									$"{gr.Name} reaction hasn't finished.");
								gr.State = GraphiteReactor.States.WaitFalling;  // reset the timer
							}

							// GR.State is "Stop" for exactly one GR.Update() cycle.
							if (gr.State == GraphiteReactor.States.Stop)
							{
								SampleLog.Record(
									"Graphitization complete:\r\n" +
									$"\tGraphite {gr.Contents}");
								if (busyGRs() == 1 && !SampleIsRunning)  // the 1 is this GR; "Stop" is still 'Busy'
								{
									string msg = "Last graphite reactor finished.";
									if (readyGRs() < 1)
										msg += "\r\nGraphite reactors need service.";
									Alert("Operator Needed", msg);
								}
							}
						}
						else if (gr.State == GraphiteReactor.States.WaitService)
						{
							if (gr.Aliquot != null)
							{
								Aliquot a = gr.Aliquot;
								if (!a.ResidualMeasured)
								{
									double ambientTemperature = GM.Temperature;
									if (Math.Abs(ambientTemperature - gr.FeTemperature) < 3 &&
										Math.Abs(ambientTemperature - gr.CFTemperature) < 3)
									{
										// residual is P/T (Torr/kelvin)
										a.Residual = gr.Pressure / (273.15 + ambientTemperature);

										SampleLog.Record(
											"Residual measurement:\r\n" +
											$"\tGraphite {a.Name}\t{a.Residual:0.000}\tTorr/K"
											);
										a.ResidualMeasured = true;

										if (a.Residual > 2 * a.ResidualExpected)
										{
											if (a.Tries > 1)
											{
												SampleLog.Record(
													"Excessive residual pressure. Graphitization failed.\r\n" +
													$"\tGraphite {a.Name}"
													);
											}
											else
											{
												SampleLog.Record(
													"Excessive residual pressure. Trying again.\r\n" +
													$"\tGraphite {a.Name}"
													);
												gr.Start();  // try again
												a.ResidualMeasured = false;
											}
										}
									}
								}
							}
						}
					}

					#endregion manage graphite reactors

					#region manage InletPorts
					InletPorts?.ForEach(ip => ip.Update());
					#endregion manage InletPorts

					lowPrioritySignal.Set();
				}
			}
			#endregion 500 ms

			#region 1 minute
			if (daqsOk && msUpdateLoop % 60000 == 0)
			{
				VLog.LogParsimoniously($"{Power.DC5V:0.000}");
			}
			#endregion 1 minute

			if (msUpdateLoop % 3600000 == 0) msUpdateLoop = 0;
			msUpdateLoop += milliseconds_UpdateLoop_interval;
		}

        #region device event handlers

		void OnMainsDown() =>
			Alert("System Warning", "Mains Power is down");

		void OnMainsRestored() =>
			Alert("System Message", $"Mains Power restored (down {Power.MainsDownTimer.ElapsedMilliseconds} ms)");

		void OnMainsFailed()
		{
			Alert("System Failure", "Mains Power Failure");
			Notice.Send("System Failure", "Mains Power Failure", Notice.Type.Tell);
			AbortRunningProcess();
			VacuumSystem.Isolate();
			VacuumSystem.IsolateManifold();
		}

		void OnOverflowDetected() =>
			Alert("System Alert!", "LN Containment Failure");

		void OnSlowToFill() =>
			Alert("System Warning!", "LN Manifold is slow to fill!");

        #endregion device event handlers

		protected void lowPriorityActivities()
		{
            stoppedSignal2.Reset();
            try
            {
                while (!Stopping)
                {
                    SaveSettings();
                    lowPrioritySignal.WaitOne(500);
                }
            }
            catch (Exception e) { Notice.Send(e.ToString()); }
            stoppedSignal2.Set();
		}

        /// <summary>
        /// Event handler for KV temperature and pressure changes
        /// </summary>
		protected void updateSampleMeasurement()
		{
			ugCinMC.Update(ugC(MC));
		}

		// value > Km * sensitivity ==> meter needs zeroing
		protected void ZeroIfNeeded(DynamicQuantity q, double Kq)
		{
			if (Math.Abs(q) >= Kq * q.Sensitivity)
				q.ZeroNow();
		}

		protected virtual void ZeroPressureGauges()
		{
			// ensure baseline VM pressure & steady state
			if (VacuumSystem.BaselineTimer.Elapsed.TotalSeconds < 10)
				return;

			//ZeroIfNeeded(m_p_Foreline, 20);	// calibrate this zero manually with Turbo Pump evacuating foreline
			//write VacuumSystem code to do this

			if (VTT.PathToVacuum.IsOpened())
				ZeroIfNeeded(VTT.Pressure, 5);

			if (MC.PathToVacuum.IsOpened())
				ZeroIfNeeded(MC.Pressure, 5);

			if (IM.PathToVacuum.IsOpened())
				ZeroIfNeeded(IM.Pressure, 10);

			if (GM.PathToVacuum.IsOpened())
			{
				ZeroIfNeeded(GM.Pressure, 10);
				foreach (var gr in GraphiteReactors.Values)
					if (gr.IsOpened)
						ZeroIfNeeded(gr.Pressure, 5);
			}
		}

		#endregion Periodic system activities & maintenance

		#region Alerts

		public void Alert(string subject, string message) => AlertManager.Alert(subject, message);

        #endregion Alerts

        #region Process Management

        public override void AbortRunningProcess()
        {
            if (VTT.FlowManager != null && VTT.FlowManager.Busy)
                VTT.FlowManager.Stop();
            base.AbortRunningProcess();
        }

        #region parameterized processes
        protected override void Combust(int temperature, int minutes, bool admitO2, bool openLine, bool waitForSetpoint)
		{
			if (admitO2)
			{
				ProcessStep.Start($"Combust at {temperature} °C, {min_string(minutes)}");
				admitIPO2();
			}
			else
				ProcessStep.Start($"Heat IP: {temperature} °C, {min_string(minutes)}");

			if (InletPort.SampleFurnace.IsOn)
				InletPort.SampleFurnace.SetSetpoint(temperature);
			else
				InletPort.SampleFurnace.TurnOn(temperature);

			if (openLine)
			{
				IM.Evacuate(pressure_ok);
				this.openLine();
			}

			if (waitForSetpoint)
			{
				ProcessStep.End();

				int closeEnough = temperature - 20;
				ProcessStep.Start($"Wait for {InletPort.SampleFurnace.Name} to reach {closeEnough} °C");
				while (InletPort.SampleFurnace.Temperature < closeEnough) Wait();
				ProcessStep.End();

				ProcessStep.Start($"Combust at {temperature} °C for {min_string(minutes)}.");
			}

			WaitRemaining(minutes);

			ProcessStep.End();
		}
		#endregion parameterized processes

		protected void waitForOperator()
		{
			Alert("Operator Needed", "Operator needed");
			Notice.Send("Operator needed",
				"Waiting for Operator.\r\n" +
				"Press Ok to continue");
		}

        protected void editProcessSequences()
        {
            ShowProcessSequenceEditor(this);
        }

        #region Valve operation

        protected virtual void exerciseAllValves()
        {
            ProcessStep.Start("Exercise all opened valves");
			foreach (var v in CpwValves?.Values) if (v.IsOpened) v.Exercise();
            foreach (var v in PneumaticValves?.Values) if (v.IsOpened) v.Exercise();
            ProcessStep.End();
        }

		protected virtual void exerciseLNValves()
		{
			ProcessStep.Start("Exercise all LN Manifold valves");
			foreach (var ftc in FTColdfingers?.Values) ftc.LNValve.Exercise();
			ProcessStep.End();
		}

		protected virtual void closeLNValves()
		{
			foreach (var ftc in FTColdfingers?.Values) ftc.LNValve.Close();
		}

		protected virtual void calibrateFlowValves()
		{
			foreach (var v in RS232Valves.Values) v.Calibrate();
		}

		#endregion Valve operation

		#region Support and general purpose functions

		protected void waitForVSPressure(double pressure)
		{
            VacuumSystem.WaitForPressure(pressure);
		}

		protected void turnOffCCFurnaces()
		{
			InletPort.TurnOffFurnaces();
		}

		protected void heatQuartz(bool openLine)
		{
			ProcessStep.Start($"Heat CC Quartz ({minutes_CC_Q_Warmup} minutes)");
			InletPort.QuartzFurnace.TurnOn();
			if (InletPort.State == LinePort.States.Loaded)
				InletPort.State = LinePort.States.InProcess;
			if (openLine) this.openLine();
			WaitRemaining(minutes_CC_Q_Warmup);

			if (InletPort.NotifyCC_S)
			{
				Alert("Operator Needed", $"{Sample.ID} ready for furnace.");
				Notice.Send("Operator needed",
					$"Remove coolant from combustion tube and \r\n" +
					"raise the sample furnace at {InletPort.Name}.\r\n" +
					"Press Ok to continue");
			}
			ProcessStep.End();
		}

		protected void heatQuartzOpenLine()
		{
			heatQuartz(true);
		}

        protected void admit(GasSupply gasSupply, Port port, double pressure)
        {
            gasSupply.Destination.ClosePorts();
            gasSupply.Admit(pressure);

            if (gasSupply.Value < pressure)
            {
                var subject = "Process Alert!";
                var message = $"Couldn't admit {pressure} {gasSupply.Value.UnitSymbol} of {gasSupply.GasName} into {gasSupply.Destination.Name}";
                Alert(subject, message);    // notify remote operator
                Notice.Send(subject, message, Notice.Type.Warn);    // give local operator option to continue or abort process
            }

            if (port != null)
            {
                port.Open();
                Wait(2000);
                port.Close();
                Wait(5000);
            }
        }

		protected void admitIPO2() =>
			admit(gs_O2_IM, InletPort ?? SelectedInletPort, pressure_IM_O2);

		protected void admitIPHe(double IM_pressure) =>
			admit(gs_He_IM, InletPort ?? SelectedInletPort, IM_pressure);

		protected void He_flush_IP()
		{
			gs_He_IM.Destination.ClosePorts();
			gs_He_IM.Flush(pressure_over_atm, 0.1, 3, InletPort ?? SelectedInletPort);
		}

		protected void discardIPGases()
		{
			var ip = InletPort ?? SelectedInletPort;
			ProcessStep.Start($"Discard gases at ({ip?.Name})");
			IM.Isolate();
			ip.Open();
			Wait(10000);				// give some time to record a measurement
			IM.Evacuate(pressure_ok);	// allow for high pressure due to water
			ProcessStep.End();
		}

		protected void discard_MC_gases()
		{
			ProcessStep.Start("Discard sample from MC");
			MC.Evacuate();
			ProcessStep.End();
		}

		protected void clean_IM()
		{
			IM.Evacuate(pressure_clean);  // Ports are not altered
		}

		protected void purge_IP()
		{
			var ip = InletPort ?? SelectedInletPort;
			ip.State = LinePort.States.InProcess;
			evacuateIP();
			He_flush_IP();

			// Residual He is undesirable only to the extent that it
			// displaces O2. An O2 concentration of 99.99% -- more than
			// adequate for perfect combustion -- equates to 0.01% He.
			// The admitted O2 pressure always exceeds 1000 Torr; 
			// 0.01% of 1000 is 0.1 Torr.
			waitForVSPressure(0.1);
			ip.Close();
		}

		protected void freeze_VTT()
		{
			ProcessStep.Start("Freeze VTT");

			VTC.Freeze();

			if (!IM.IsOpened)
			{
				IM_VTT.Close();
				VTT.Open();			// but (re-)open any bypass valve
			}

			if (!CuAg_d13C.IsOpened)
				VTT_CuAg.Close();

			if (!VTT.IsOpened)
				VTT.Evacuate(pressure_clean);
			else
				VacuumSystem.WaitForPressure(pressure_clean);

			VTT.Isolate();

			ProcessStep.End();
		}

		protected void clean_VTT()
		{
			if (VTT.FlowValve is null)
				throw new NotImplementedException("Need a clean_VTT method for VTTs with no flow valve.");

            ProcessStep.Start("Pressurize VTT with He");
			VTT.Close();

			ProcessSubStep.Start("Calibrate VTT flow valve");
            VTT.FlowValve.CloseWait();
            VTT.FlowValve.Calibrate();
            ProcessSubStep.End();

            ProcessSubStep.Start("Admit He into the VTT");
			gs_He_VTT.Admit(pressure_over_atm);
			gs_He_VTT.EvacuatePath();
			ProcessSubStep.End();

            ProcessStep.End();

			ProcessStep.Start("Bleed He through warm VTT");
			VTC.Regulate(VTC.TemperatureCleanup);
			VTT.Close();
			VTT.Evacuate();
			while (VTC.Temperature < -5)		// start the flow before too much water starts coming off
				Wait();

			VttBleed(pressure_VTT_bleed_cleaning);

			while (VTC.Temperature < VTC.TemperatureCleanup)
				Wait();
			ProcessStep.End();

			VTC.Standby();
			waitForVSPressure(pressure_ok);
			VTT.Open();

			Find<Chamber>("VTT").Dirty = false;
		}

		bool VTT_MC_stable()
		{
			double delta = Math.Abs(VTT.Pressure - MC.Pressure);
			double div = Math.Max(Math.Min(VTT.Pressure, MC.Pressure), 0.060);
			double imbalance = delta / div;

			// TODO: Comment out this debugging message for release
			//ProcessSubStep.CurrentStep.Description = $"imb={imbalance:0.00} VTT={VTT.Pressure.RoC.Value:0.000} MC={ugCinMC.RoC.Value:0.00}";

			return imbalance < 0.35 && VTT.Pressure.IsStable && ugCinMC.IsStable;
		}

		protected void wait_VTT_MC_stable()
		{
			ProcessSubStep.Start("Wait for VTT..MC pressure to stabilize");
			Stopwatch sw = new Stopwatch();
			while (sw.Elapsed.TotalSeconds < 15)
			{
				if (VTT_MC_stable())
				{
					if (!sw.IsRunning) sw.Restart();
					Wait();
				}
				else
				{
					sw.Reset();
					while (!VTT_MC_stable()) Wait();
				}
			}
			ProcessSubStep.End();
		}

		protected void zero_VTT_MC()
		{
			ProcessSubStep.Start("Wait for foreline pressure stability");
			while (VacuumSystem.BaselineTimer.Elapsed.TotalSeconds < 10) Wait();
			ProcessSubStep.End();
			VTT.Pressure.ZeroNow();
			MC.Pressure.ZeroNow();
			while (VTT.Pressure.Zeroing || MC.Pressure.Zeroing) Wait();
		}

		protected void waitForMCStable() => waitForMCStable(5);

		protected void waitForMCStable(int seconds)
		{
			ProcessSubStep.Start($"Wait for μgC in MC to stabilize for {ToUnitsString(seconds, "second")}");
			ugCinMC.WaitForStable(seconds);
			ProcessSubStep.End();
		}

		protected void zero_MC()
		{
			waitForMCStable();
			ProcessSubStep.Start("Zero MC manometer");
			MC.Pressure.ZeroNow();
			while (MC.Pressure.Zeroing) Wait();
			ProcessSubStep.End();
		}


		#region GR operation

		protected void closeAllGRs()
		{
			closeAllGRs(null);
		}

		protected void closeAllGRs(GraphiteReactor exceptGR)
		{
			foreach (var gr in GraphiteReactors.Values)
				if (gr != exceptGR)
					gr.Close();
		}

		int busyGRs()
		{
			return GraphiteReactors.Values.Count(gr => gr.Busy);
		}

		protected void openReadyGRs()
		{
			foreach (var gr in GraphiteReactors.Values)
				if (gr.Ready)
					gr.Open();
		}

		protected void closeReadyGRs()
		{
			foreach (var gr in GraphiteReactors.Values)
				if (gr.Ready)
					gr.Close();
		}

		#endregion GR operation

		#endregion Support and general purpose functions

		#region GR service

		protected void pressurize_GRs_with_He(List<GraphiteReactor> grs)
		{
			GM.ClosePorts();
			GM.Isolate();

			gs_He_GM.Admit();
			while (GM.Pressure < Ambient.Pressure + 20)
				Wait();

			grs.ForEach(gr => gr.Open());

			Wait(3000);
			while (GM.Pressure < Ambient.Pressure + 20)
				Wait();

			gs_He_GM.ShutOff(true);

			closeAllGRs();
		}


		protected void prepare_GRs_for_service()
		{
			var grs = new List<GraphiteReactor>();
			foreach (var gr in GraphiteReactors.Values)
			{
				if (gr.State == GraphiteReactor.States.WaitService)
					grs.Add(gr);
				else if (gr.State == GraphiteReactor.States.Ready && gr.Contents == "sulfur")
					gr.ServiceComplete();
			}

			if (grs.Count < 1)
			{
                Notice.Send("Nothing to do", "No reactors are awaiting service.", Notice.Type.Tell);
				return;
			}

			Notice.Send("Operator needed",
				"Mark Fe/C tubes with graphite IDs.\r\n" +
				"Press Ok to continue");

			pressurize_GRs_with_He(grs);

			PlaySound();
			Notice.Send("Operator needed", "Ready to load new iron and desiccant.");

			List <Aliquot> toDelete = new List<Aliquot>();
			grs.ForEach(gr => 
			{
				toDelete.Add(gr.Aliquot);
				gr.ServiceComplete();
			} );

			toDelete.ForEach(a =>
			{
				var s = a.Sample;

				s?.Aliquots?.Remove(a);
				if (s.Aliquots.Count < 1)
				{
					Samples?.Remove(s.Name);
					s.Name = null;		// this removes the NamedObject Dictionary.
				}
			});
		}

		protected void He_flush_GM(int n) => gs_He_GM.Flush(pressure_over_atm, 0.1, n);

		bool anyUnderTemp(List<GraphiteReactor> grs, int targetTemp)
		{ 
			foreach (var gr in grs)
				if (gr.FeTemperature < targetTemp)
					return true;
			return false;
		}

		protected void precondition_GRs()
		{
			var grs = GraphiteReactors.Values.ToList().FindAll(gr => gr.State == GraphiteReactor.States.WaitPrep);
			if (grs.Count < 1)
			{
                Notice.Send("Nothing to do", "No reactors are awaiting preparation.", Notice.Type.Tell);
				return;
			}

			ProcessStep.Start("Evacuate GRs, start heating Fe");
			GM_d13C.Close();
			foreach (var gr in (GraphiteReactors.Values.Except(grs)))
				gr.Close();

			GM.Isolate();
			grs.ForEach(gr => { gr.Open(); gr.Heater.TurnOn(temperature_Fe_prep); });
			GM.Evacuate(pressure_ok);
			ProcessStep.End();

			int targetTemp = temperature_Fe_prep - temperature_Fe_prep_max_error;
			ProcessStep.Start("Wait for GRs to reach " + targetTemp.ToString() + " °C.");
			while (anyUnderTemp(grs, targetTemp)) Wait();
			ProcessStep.End();

			ProcessStep.Start("Flush GRs with He");
			He_flush_GM(3);
			waitForVSPressure(pressure_ok);
			ProcessStep.End();

			ProcessStep.Start("Admit H2 into GRs");
			GM.IsolateFromVacuum();
            gs_H2_GM.FlowPressurize(pressure_Fe_prep_H2);
			ProcessStep.End();

			ProcessStep.Start("Reduce iron for " + min_string(minutes_Fe_prep));
			grs.ForEach(gr => gr.Close());
			GM.Evacuate(pressure_ok);
			openLine();
			WaitRemaining(minutes_Fe_prep);
			ProcessStep.End();

			ProcessStep.Start("Evacuate GRs");
			GM_d13C.Close();
			closeAllGRs();
			VacuumSystem.IsolateSections();
			VacuumSystem.Isolate();
			grs.ForEach(gr => { gr.Heater.TurnOff(); gr.Open(); });
			GM.Evacuate(pressure_ok);
			ProcessStep.End();

			ProcessStep.Start("Flush GRs with He");
			He_flush_GM(3);
			ProcessStep.End();

			grs.ForEach(gr => gr.PreparationComplete());

			openLine();
			Alert("Operator Needed", "Graphite reactor preparation complete");
		}

		protected void change_sulfur_Fe()
		{
			var grs = GraphiteReactors.Values.ToList().FindAll(gr =>
				isSulfurTrap(gr) && gr.State == GraphiteReactor.States.WaitService);

			if (grs.Count < 1)
			{
                Notice.Send("Nothing to do", "No sulfur traps are awaiting service.", Notice.Type.Tell);
				return;
			}

			pressurize_GRs_with_He(grs);

			PlaySound();
			Notice.Send("Operator needed",
				"Replace iron in sulfur traps." + "\r\n" +
				"Press Ok to continue");

			// assume the Fe has been replaced

			ProcessStep.Start("Evacuate sulfur traps");
			GM_d13C.Close();
			VacuumSystem.IsolateSections();

			grs.ForEach(gr => gr.Open());

			GM.Evacuate(pressure_ok);
			ProcessStep.End();

			ProcessStep.Start("Flush GRs with He");
			He_flush_GM(3);
			ProcessStep.End();

			grs.ForEach(gr => gr.PreparationComplete());

			openLine();
		}

		#endregion GR service

		#region Vacuum System

		protected void evacuate() => VacuumSystem.Evacuate();
		protected void evacuate(double pressure) => VacuumSystem.Evacuate(pressure);
		protected void evacuateIM() => IM.Evacuate();
		protected void evacuateVTT() => VTT.Evacuate();
		protected void evacuateSplit() => Split.Evacuate();
		protected void evacuateGM() => GM.Evacuate();
		protected void evacuateVTT_MC() => VTT_MC.OpenAndEvacuate(pressure_clean);
		protected void evacuateVTT_CuAg() => VTT_CuAg.OpenAndEvacuate(pressure_clean);
		protected void evacuateMC_GM(double pressure) => MC_GM.OpenAndEvacuate(pressure);

		protected void evacuateIP()
		{
			var ip = InletPort ?? SelectedInletPort;
			IM.Isolate();
			IM.ClosePorts();
			ip?.Open();
			IM.OpenAndEvacuate(pressure_ok);
		}

		protected void evacuateIM_VTT()
		{
			IM_VTT.ClosePorts();
			IM_VTT.OpenAndEvacuate(pressure_ok);
		}

		#endregion Vacuum System

		#region Joining and isolating sections

		protected virtual void openLine()
		{
			ProcessStep.Start("Open line");

			foreach(var c in Chambers.Values)
				if (c.Dirty) c.Clean();

			ProcessSubStep.Start("Close gas supplies");
			foreach (GasSupply g in GasSupplies.Values)
			{
				if (g.Destination.VacuumSystem == VacuumSystem)
					g.ShutOff();
			}

			// close gas flow valves after all shutoff valves are closed
			foreach (GasSupply g in GasSupplies.Values)
			{
				if (g.Destination.VacuumSystem == VacuumSystem)
					g.v_flow?.CloseWait();
			}

			ProcessSubStep.End();

			bool vmOpened = VacuumSystem.State == VacuumSystem.States.HighVacuum;
			bool imOpened = IM.IsOpened;
			bool vttOpened = VTT.IsOpened;
			bool CuAg_d13COpened = CuAg_d13C.IsOpened &&
				readyGRsAreOpened() &&
				(VP.IsOpened || VPShouldBeClosed());

			if (vmOpened && imOpened && vttOpened && CuAg_d13COpened &&
				IM_VTT.IsOpened &&
				VTT_CuAg.IsOpened)
				return; // nothing to do; the line is already opened

			bool doD13C = GM_d13C.InternalValves.IsClosed();
			bool doVP = VP.IsClosed && !VPShouldBeClosed();
			bool doGRs = !readyGRsAreOpened();

			VacuumSystem.IsolateSections();

			// make sure the VM is empty
			if (!vmOpened) evacuate(pressure_ok);

			if (!CuAg_d13COpened)
			{
				ProcessSubStep.Start("Evacuate CuAg..Split");
				VacuumSystem.IsolateExcept(CuAg_d13C);
				GM.IsolateFromVacuum();
				CuAg_MC.Open();
				MC.OpenPorts();
				VacuumSystem.Isolate();
				CuAg_MC.JoinToVacuum();
				evacuate(pressure_ok);
				CuAg_MC.IsolateFromVacuum();
				ProcessSubStep.End();
			}

			if (!vttOpened)
			{
				ProcessSubStep.Start("Evacuate VTT");
				VacuumSystem.IsolateExcept(VTT);
				VTT.FlowValve.Open();
				VTT.JoinToVacuum();
				evacuate(pressure_ok);
				VTT.IsolateFromVacuum();
				ProcessSubStep.End();
			}

			if (!CuAg_d13COpened)
			{
				ProcessSubStep.Start("Evacuate GM");

				VacuumSystem.IsolateExcept(Split);
				MC.IsolateFromVacuum();
				GM.JoinToVacuum();
				evacuate(pressure_ok);

				if (doVP || doD13C)
				{
					VacuumSystem.Isolate();
					closeAllGRs();
					if (doVP) VP.Open();
					GM_d13C.Open();
					evacuate(pressure_ok);
					if (doVP && VP.State != LinePort.States.Prepared)
                        gs_He_GM_d13C.Flush(pressure_over_atm, 0.1, 3);
					if (VP.IsOpened) VP.State = LinePort.States.Prepared;
				}

				if (doGRs)
				{
					GM_d13C.Close();
					VacuumSystem.Isolate();
					openReadyGRs();
					evacuate(pressure_ok);
				}

				openReadyGRs();
				GM_d13C.Open();
				waitForVSPressure(pressure_ok);
				GM.IsolateFromVacuum();
				ProcessSubStep.End();
			}

			if (!imOpened)
			{
				ProcessSubStep.Start("Evacuate IM");
				VacuumSystem.IsolateExcept(IM);
				IM.JoinToVacuum();
				evacuate(pressure_ok);
				ProcessSubStep.End();
			}

			ProcessSubStep.Start("Join and evacuate all empty sections");
			//VacuumSystem.ManifoldSections.ForEach(s => s.JoinToVacuum());
			IM.JoinToVacuum();
			VTT.JoinToVacuum();
			MC.JoinToVacuum();
			GM.JoinToVacuum();

			IM_VTT.Open();
			VTT_CuAg.Open();
			ProcessSubStep.End();
			ProcessStep.End();
		}

		protected virtual void isolateSections() => VacuumSystem.IsolateSections();

		/// <summary>
		/// </summary>
		/// <returns>True if VP state is InProcess or Completed</returns>
		protected bool VPShouldBeClosed()
		{
			return !(
				VP.State == LinePort.States.Loaded ||
				VP.State == LinePort.States.Prepared);
		}

		protected bool readyGRsAreOpened()
		{
			return !GraphiteReactors.Values.Any(gr => gr.Ready && !gr.IsOpened);
		}

		#endregion Joining and isolating sections

		#region Running samples

		int readyGRs() =>
			GraphiteReactors.Values.Count(gr => gr.Ready);

		public bool enoughGRs()
		{
			int needed = Sample.nAliquots;
			if (Sample.SulfurSuspected && !isSulfurTrap(nextSulfurTrap(Last_GR)))
				needed++;
			return readyGRs() >= needed;
		}

        public override void RunProcess(string processToRun)
        {
			ensureProcessStartConditions();
			if (processToRun == "Run selected sample")
				runSelectedSample();
			else if (processToRun == "Run all samples")
				runAllSamples();
			else
				base.RunProcess(processToRun);
        }

		/// <summary>
		/// These conditions are assumed at the start of a process. 
		/// Sometimes they are changed during a process, which should always
		/// restore them to the "normal" state before or on completion. However,
		/// if the process is abnormally interrupted (e.g. aborted) they can 
		/// be left in the incorrect state.
		/// </summary>
		protected void ensureProcessStartConditions()
		{
			VacuumSystem.IonGaugeAuto = true;
			//GasSupplies.ForEach(gs => gs.ShutOff());
		}

		protected void runSample()
		{
			if (Sample == null)
			{
				if (InletPort != null)
					Notice.Send("Error!",
					   $"{InletPort.Name} does not contain a sample.",
					   Notice.Type.Tell);
				else
					Notice.Send("Error!",
					   $"No sample to run.",
					   Notice.Type.Tell);
				return;
			}

			if (InletPort != null && InletPort.State > LinePort.States.Prepared)
			{
				Notice.Send("Error!",
					$"{InletPort.Name} is not ready to run.",
					Notice.Type.Tell);
				return;
			}

			if (LnManifolds.Values.All(x => x.SupplyEmpty))
			{
				double liters = LnManifolds.Values.Sum(x => x.Liters);
				if (Notice.Send(
						"System Alert!",
						$"There might not be enough LN! ({liters:0.0} L)\r\n" +
							"Press OK to proceed anyway, or Cancel to abort.",
                        Notice.Type.Warn).Text != "Ok")
					return;
			}

			if (!enoughGRs())
			{
                Notice.Send("Error!",
					"Unable to start process.\r\n" +
					"Not enough GRs ready!",
                    Notice.Type.Tell);
				return;
			}

			if (!(ProcessSequences[Sample.Process] is ProcessSequence ps))
			{
				Notice.Send("Error!",
					$"No such Process Sequence: '{Sample.Process}'",
					Notice.Type.Tell);
				return;
			}

			SampleLog.WriteLine("");
			SampleLog.Record(
				$"Start Process:\t{Sample.Process}\r\n" +
				$"\t{Sample.ID}\t{Sample.milligrams:0.0000}\tmg\r\n" +
				$"\t{Sample.nAliquots}\taliquot{(Sample.nAliquots != 1 ? "s" : "")}");

            base.RunProcess(Sample.Process);
		}

		protected void runSelectedSample() =>
			runSamples(new List<InletPort>() { SelectedInletPort });

		protected void runAllSamples() =>
			runSamples(InletPorts.FindAll(ip => ip.State < LinePort.States.InProcess));

		protected void runSamples(List<InletPort> ips)
		{
			if (ips.Count < 1)
			{
				Notice.Send("Error!",
					"No InletPorts contain samples ready to run!",
					Notice.Type.Tell);
				return;
			}

			var sampleStrings = new List<string>();
			var processes = new List<ProcessSequence>();
			ips.ForEach(ip =>
			{
				var process = ip.SampleInfo.Process;
				sampleStrings.Add($"{ip.Name}: {ip.SampleInfo.ID} ({process})");
				processes.Add(ProcessSequences[process]);
			});

			var checklist = new List<string>();
			processes.ForEach(p => checklist = checklist.Union(p.CheckList).ToList());

			if (checklist.Count > 0 && !VerifyRunSampleCheckList(sampleStrings, checklist))
				return;

			ips.ForEach(ip =>
			{
				InletPort = ip;
				runSample();
			});
		}

		protected override void ProcessEnded()
		{
			string msg = (ProcessType == ProcessTypes.Sequence ? Sample.Process : ProcessToRun) + 
				$" process {(RunCompleted ? "complete" : "aborted")}";

			if (ProcessType == ProcessTypes.Sequence)
			SampleLog.Record(msg + "\r\n\t" + Sample.ID);

			Alert("System Status", msg);
			base.ProcessEnded();
		}

		#endregion Running samples

		#region Sample loading and preparation

		protected virtual void admitDeadCO2()
		{
			// admit enough to supply the requested MC sample size plus the d13C
			double divisor = Sample.Take_d13C ? rAMS : 1;
			// and also enough for any additional aliquots
			if (Sample.nAliquots > 1) divisor += rMCPort0;
			if (Sample.nAliquots > 2) divisor += rMCPort1;
			admitDeadCO2(Sample.micrograms / divisor);
		}

		protected virtual void admitDeadCO2(double ugc_targetSize)
		{
			ProcessStep.Start("Join && evacuate MC..VM");
			VacuumSystem.IsolateManifold();
			MC.Isolate();
			if (Sample.nAliquots > 1)
				MC.Ports[0].Open();
			if (Sample.nAliquots > 2)
				MC.Ports[1].Open();
			MC.JoinToVacuum();
			VacuumSystem.Evacuate(pressure_clean);

			if (Sample.nAliquots < 2)
				MC.Ports[0].Open();
			if (Sample.nAliquots < 3)
				MC.Ports[1].Open();

			waitForVSPressure(pressure_clean);
			zero_MC();
			ProcessStep.End();

            ProcessStep.Start("Admit CO2 into the MC");
            gs_CO2_MC.Pressurize(ugc_targetSize);
            ProcessStep.End();

			ProcessSubStep.Start("Take measurement");
			waitForMCStable();
			SampleLog.Record($"Admitted CO2:\t{ugCinMC:0.0}\tugC\t(target was {ugc_targetSize}\tugC)");
			ProcessSubStep.End();
		}

        protected virtual void admitSealedCO2() { admitSealedCO2IP(); }

		protected void admitSealedCO2IP()
		{
			ProcessStep.Start("Evacuate and flush breakseal at IP");
			IM.ClosePorts();
			IM.Isolate();
			InletPort.Open();
			IM.Evacuate();
			He_flush_IP();
			waitForVSPressure(pressure_clean);
			ProcessStep.End();

			admitIPHe(pressure_over_atm);

			ProcessStep.Start("Release the sample");
			Alert("Operator Needed", "Release sealed sample at IP.");
			Notice.Send("Operator needed",
				"Release the sample by breaking the sealed CO2 tube.\r\n" +
				"Press Ok to continue");
			ProcessStep.End();
		}

		// prepare a carbonate sample for acidification
		protected void prepareCarbonateSample()
		{
			loadCarbonateSample();
			InletPort.Open();
			evacuateIP();
			He_flush_IP();
			ProcessStep.Start($"Wait for p_VM < {pressure_clean:0.0e0} Torr");
			waitForVSPressure(pressure_clean);
			ProcessStep.End();
			Alert("Operator Needed", "Carbonate sample is evacuated");
		}

		protected void loadCarbonateSample()
		{
			ProcessStep.Start($"Provide positive He pressure at {InletPort.Name} needle");
			IM.ClosePorts();
			IM.Isolate();
			gs_He_IM.Admit();
			gs_He_IM.WaitForPressure(pressure_over_atm);
			InletPort.Open();
			Wait(5000);
			gs_He_IM.WaitForPressure(pressure_over_atm);
			ProcessStep.End();

			PlaySound();
			ProcessStep.Start("Remove previous sample or plug from IP needle");
			while (!IM.Pressure.IsFalling && ProcessStep.Elapsed.TotalSeconds < 10)
				Wait(); // wait up to 10 seconds for p_IM clearly falling
			ProcessStep.End();

			ProcessStep.Start("Wait for stable He flow at IP needle");
			while (!IM.Pressure.IsStable)
				Wait();
			ProcessStep.End();

			PlaySound();
			ProcessStep.Start("Load next sample vial or plug at IP needle");
			while (IM.Pressure.RoC < roc_pIM_plugged && ProcessStep.Elapsed.TotalSeconds < 20)
				Wait();
			if (IM.Pressure.RoC > roc_pIM_loaded)
				InletPort.State = LinePort.States.Loaded;
			else
				InletPort.State = LinePort.States.Complete;
			ProcessStep.End();

			InletPort.Close();
			gs_He_IM.ShutOff();
		}

		protected void prepareNewVial()
		{
			if (!Sample.Take_d13C || VP.State == LinePort.States.Prepared) return;
			ProcessStep.Start("Prepare new vial");
			if (VP.State != LinePort.States.Loaded)
			{
				Alert("Sample Alert!", "d13C vial not available");
                Notice.Send("Error!",
					"Unable to prepare new vial.\r\n" +
					"Vial contains prior d13C sample!",
                    Notice.Type.Tell);
				return;
			}
			GM_d13C.ClosePorts();
			GM_d13C.Isolate();
			VacuumSystem.IsolateSections();
			VacuumSystem.Isolate();

			VP.Aliquot = null;
			VP.Open();
			GM_d13C.OpenAndEvacuate(pressure_ok);
			gs_He_GM_d13C.Flush(pressure_over_atm, 0.1, 3);

			VP.State = LinePort.States.Prepared;
			ProcessStep.End();
		}

		#endregion Sample loading and preparation

		#region Sample extraction and measurement


		protected void VttBleed(double bleedPressure)
		{
			ProcessSubStep.Start($"Maintain VTT pressure near {bleedPressure:0.00} Torr");

			// disable ion gauge while low vacuum flow is expected
			var IGWasAuto = VacuumSystem.IonGaugeAuto;
			VacuumSystem.IonGaugeAuto = false;
			VacuumSystem.IGDisable();
			VacuumSystem.Evacuate();    // use low vacuum or high vacuum as needed

			VTT.FlowManager.Start(bleedPressure);

			// Does anything else need to be happening now?
			DuringBleed?.Invoke();

			while (VTT.FlowManager.Busy)
				Wait();

			VacuumSystem.IonGaugeAuto = IGWasAuto;

			ProcessSubStep.End();
		}

		protected virtual void bleed()
		{
			ProcessStep.Start("Bleed off incondensable gases and trap CO2");

			if (InletPort.PortType == InletPort.Types.Combustion)
			{
				// Do not bleed to low pressure (< ~mTorr) while temperature is high (> ~450 C)
				// to avoid decomposing carbonates in organic samples.
				turnOffCCFurnaces();
			}

            ProcessSubStep.Start($"Wait for VTT temperature < {temperature_VTT_cold} °C");
            VTC.Freeze();
            while (VTC.Temperature > temperature_VTT_cold) Wait();
            ProcessSubStep.End();

            ProcessSubStep.Start("Calibrate VTT flow valve");
			VTT.FlowValve.Close();
			VTT.FlowValve.Calibrate();
			ProcessSubStep.End();

			// Connect the gas from the sample source all the way up to, 
			// but not including, the VTT
			startBleed();

			ProcessSubStep.Start("Release incondensables");
			VTT.FlowValve.Open();
			evacuateVTT();
			while (VTT.Pressure.IsRising) Wait();
			ProcessSubStep.End();

			// Release the gas into the VTT
			VTT.FlowValve.Close();
			VTT.Close();
			InletPort.PathToVTT.Last().Open();
			Find<Chamber>("VTT").Dirty = true;

			// Control flow valve to maintain constant downstream pressure until flow valve is fully opened.
			VttBleed(pressure_VTT_bleed_sample);

			// Open flow bypass when conditions allow it without producing an excessive
			// downstream pressure spike. Then wait for the spike to be evacuated.
			ProcessSubStep.Start("Wait for remaining pressure to bleed down");
			while (IM.Pressure > pressure_VTT_flow_bypass || VTT.Pressure.RoC < roc_pVTT_falling_very_slowly)
				Wait();
			ProcessSubStep.End();
			VTT.Open();
			while (VTT.Pressure > pressure_VTT_near_end_of_bleed)
				Wait();

			// Process-specific override to ensure entire sample is trapped
			// (does nothing by default).
			finishBleed();

			// Close the Sample Source-to-VTT path
			InletPort.PathToVTT.ForEach(v =>
			{
				ProcessSubStep.Start($"Waiting to close {v.Name}");
				Wait(5000);
				while (VTT.Pressure.RoC < roc_pVTT_falling_very_slowly)		// Torr/sec
					Wait();
				v.CloseWait();
				ProcessSubStep.End();
			});

			// Isolate the trap once the pressure has stabilized
			ProcessSubStep.Start($"Waiting to isolate VTT from vacuum");
			while (VTT.Pressure.RoC < roc_pVTT_falling_barely)
				Wait();
			VTT.IsolateFromVacuum();
			ProcessSubStep.End();

			ProcessStep.End();

            InletPort.State = LinePort.States.Complete;


		}

		// release the sample up to, but not including the VTT
		protected virtual void startBleed()
		{
			IM.ClosePorts();
			IM.Isolate();

			InletPort.State = LinePort.States.InProcess;

			// open all but the last valve to the VTT
			var v_Last = InletPort.PathToVTT.Last();
			InletPort.PathToVTT.ForEach(v => 
			{
				if (v != v_Last)
					v.OpenWait();
			});
            Wait(1000);
            SampleLog.Record($"\tBleed initial IM pressure:\t{IM.Pressure:0}\tTorr");
		}

		protected virtual void finishBleed() { }

		#region Extract

		/// <summary>
		/// Pressurize VTT..MC with ~0.1 Torr He
		/// </summary>
		protected virtual void pressurizeVTT_MC()
		{
			ProcessStep.Start("Zero MC and VTT pressure gauges");
			VTT.FlowValve.Open();
			evacuateVTT_MC();
			zero_VTT_MC();
			ProcessStep.End();

			ProcessStep.Start("Pressurize VTT..MC with minimal He");
			gs_He_VTT_MC.NormalizeFlow();
			gs_He_VTT_MC.ShutOff();
			wait_VTT_MC_stable();
			ProcessStep.End();

			double tgt = 0.1;
			double ccVTT = VTT.MilliLiters;
			double ccVTT_CuAg = VTT_CuAg.MilliLiters;
			double ccVTT_MC = VTT_MC.MilliLiters;
			double ccMC = MC.MilliLiters;
			double ccVTT_Split = ccVTT_MC + Split.MilliLiters;

			ProcessStep.Start($"Reduce pVTT_MC to ~{tgt} Torr He by discarding fractions");

			while (VTT.Pressure * ccVTT / ccVTT_MC > tgt)
			{
				// discard CuAg_MC
				VTT.Isolate();
				CuAg_MC.OpenAndEvacuate(pressure_ok);
				VTT_MC.Isolate();
				VTT_MC.Open();
				wait_VTT_MC_stable();
			}

			while (VTT.Pressure * ccVTT_CuAg / ccVTT_MC > tgt)
			{
				// discard MC
				VTT_CuAg.Isolate();
				MC.Evacuate(pressure_ok);
				VTT_MC.Isolate();
				VTT_MC.Open();
				wait_VTT_MC_stable();
			}

			while (VTT.Pressure * ccVTT_MC / ccVTT_Split > tgt)
			{
				// discard Split
				Split.Isolate();
				MC_Split.Open();
				Wait(5000);
				MC_Split.Close();
				Split.Evacuate();
				wait_VTT_MC_stable();
			}
			ProcessStep.End();
		}

		protected void extractAt(int targetTemp)
		{
			ProcessStep.Start($"Extract at {targetTemp:0} °C");
			SampleLog.Record($"\tExtraction target temperature:\t{targetTemp:0}\t°C");

			VTC.Regulate(targetTemp);
			ftc_MC.FreezeWait();

			targetTemp -= 1;			// continue at 1 deg under
			ProcessSubStep.Start($"Wait for VTT to reach {targetTemp:0} °C");
			while (VTC.Temperature < targetTemp) Wait();
			ProcessSubStep.End();

			ProcessSubStep.Start("Wait 15 seconds to ensure transfer is well underway");
			Wait(15000);
			ProcessSubStep.End();

			ProcessSubStep.Start($"Wait for VTT_MC pressure <= {0.15:0} Torr");
			// TODO: remove this magic number; need to know actual blanket pressure
			while (VTT.Pressure > 0.230)		// more than He blanket pressure, due to temperature increase
				Wait();
			ProcessSubStep.End();

			ftc_MC.WaitForLNpeak(ProcessSubStep);

			wait_VTT_MC_stable();		// assumes transfer is nearly finished

			SampleLog.Record("\tCO2 equilibrium temperature:" +
				$"\t{CO2EqTable.Interpolate(MC.Pressure):0}\t°C");

			ftc_MC.WaitForLNpeak(ProcessSubStep);

			CuAg_MC.Close();
			ProcessStep.End();
		}

		double extractionPressure()
		{
			// Depends on which chambers are connected
			// During extraction, VTT..MC should be joined.
			var volVTT_MC = VTT.MilliLiters + CuAg.MilliLiters + MC.MilliLiters;
			double currentVolume = VTT.MilliLiters;
			if (VTT_CuAg.InternalValves.IsOpened())
			{
				currentVolume += CuAg.MilliLiters;
				if (CuAg_MC.InternalValves.IsOpened())
					currentVolume += MC.MilliLiters;
			}
			return VTT.Pressure * currentVolume / volVTT_MC;
		}

		// Extracts gases from the VTT to the MC at a base pressure
		// provided by a small charge of He. The gas evolution
		// temperature is determined by adding the given offset,
		// dTCO2eq, to the CO2 equilibrium temperature for the base 
		// pressure.
		protected void pressurizedExtract(int dTCO2eq)
		{
			double extractionPressure = this.extractionPressure();
			SampleLog.Record("\tExtraction base pressure:" +
				$"\t{extractionPressure:0.000}\tTorr");

			int tCO2eq = (int)CO2EqTable.Interpolate(extractionPressure);
			SampleLog.Record($"\tExpected CO2 equilibrium temperature:\t{tCO2eq:0}\t°C");

			extractAt(tCO2eq + dTCO2eq);
		}

		protected void extract()
		{
			pressurizeVTT_MC();
			pressurizedExtract(3);		// targets CO2
			VTT_CuAg.Close();
			VTC.Standby();
		}

		#endregion Extract

		// returns the next available graphite reactor
		GraphiteReactor nextGR(string this_one)
		{
			bool passed_this_one = false;
			GraphiteReactor found_one = null;
			foreach (var gr in GraphiteReactors.Values)
			{
				if (passed_this_one)
				{
					if (gr.Ready && gr.Aliquot == null) return gr;
				}
				else
				{
					if (found_one == null && gr.Ready && gr.Aliquot == null)
						found_one = gr;
					if (gr.Name == this_one)
						passed_this_one = true;
				}
			}
			return found_one;
		}

		bool isSulfurTrap(GraphiteReactor gr) => 
			gr?.Aliquot?.Name == "sulfur";

		GraphiteReactor nextSulfurTrap(string this_gr)
		{
			bool passed_this_one = false;
			GraphiteReactor found_one = null;
			foreach (var gr in GraphiteReactors.Values)
			{
				if (passed_this_one)
				{
					if (isSulfurTrap(gr) && gr.State != GraphiteReactor.States.WaitService) return gr;
				}
				else
				{
					if (found_one == null && isSulfurTrap(gr) && gr.State != GraphiteReactor.States.WaitService)
						found_one = gr;
					if (gr.Name == this_gr)
						passed_this_one = true;
				}
			}
			if (found_one != null) return found_one;
			return nextGR(this_gr);
		}

		protected void openNextGRs()
		{
			string grName = Last_GR;
			for (int i = 0; i < Sample.nAliquots; ++i)
			{
				if (nextGR(grName) is GraphiteReactor gr)
				{
					gr.Open();
					grName = gr.Name;
				}
			}
		}

		protected void openNextGRsAndd13C()
		{
			// Requires/assumes low pressures or VacuumSystem.Isolated
			openNextGRs();
			if (Sample.Take_d13C && VP.State == LinePort.States.Prepared)
			{
				VP.Open();
				GM_d13C.Open();
			}
			GM.JoinToVacuum();
		}

		protected void takeMeasurement(bool first)
		{
			ProcessStep.Start("Take measurement");
			waitForMCStable();

			// this is the measurement
			double ugC = ugCinMC;

			if (first)
			{
				Sample.Aliquots.Clear();	// this line really shouldn't be needed...
				for (int i = 0; i < Sample.nAliquots; i++)
				{
					Aliquot aliquot = new Aliquot
					{
						Sample = Sample
					};
					Sample.Aliquots.Add(aliquot);
				}
			}

			Sample.Aliquots[0].ugC = Sample.Take_d13C ? ugC * rAMS : ugC;
			Sample.d13C_ugC = ugC - Sample.Aliquots[0].ugC;

			if (Sample.nAliquots > 1)
			{
				Sample.Aliquots[1].ugC = ugC * rMCPort0; // all of this aliquot will be graphitized
				if (Sample.nAliquots > 2)
					Sample.Aliquots[2].ugC = ugC * rMCPort1;   // all of this aliquot will be graphitized
			}

			if (first)
			{
				Sample.ugC = ugC;  // include the d13C
				for (int i = 1; i < Sample.nAliquots; i++)
					Sample.ugC += Sample.Aliquots[i].ugC;

				string yield = (Sample.ugDC > 0) ? "" :
					$"\tYield:\t{100 * Sample.ugC / Sample.micrograms:0.00}%";

				SampleLog.Record(
					"Sample measurement:\r\n" +
					$"\t{Sample.ID}\t{Sample.milligrams:0.0000}\tmg\r\n" +
					$"\tCarbon:\t{Sample.ugC:0.0}\tugC{yield}"
				);
			}
			else
			{
				SampleLog.Record(
					"Sample measurement (split discarded):\r\n" +
					$"\t{Sample.ID}\t{Sample.milligrams:0.0000}\tmg\r\n" +
					$"\tRemaining Carbon:\t{ugC:0.0}\tugC"
				);
			}

			ProcessStep.End();
		}

		protected void measure()
		{
			ProcessStep.Start("Prepare to measure MC contents");
			MC.Isolate();
			GM.Evacuate(pressure_clean);

			if (ftc_MC.IsActivelyCooling)
			{
				ProcessStep.Start("Release incondensables");

				ftc_MC.RaiseLN(ProcessSubStep);

				GM.IsolateFromVacuum();
				if (Sample.nAliquots > 1)
				{
					MC.Ports[0].Open();
					if (Sample.nAliquots > 2) MC.Ports[1].Open();
				}
				ftc_MC.WaitForLNpeak(ProcessSubStep);
				MC.JoinToVacuum();
				evacuate(pressure_clean);

				zero_MC();

				if (Sample.nAliquots < 3)
				{
					MC.Ports[1].Close();
					if (Sample.nAliquots < 2) MC.Ports[0].Close();
					Wait(5000);
				}
				ProcessStep.End();

				MC.IsolateFromVacuum();
				GM.JoinToVacuum();
			}

			openNextGRsAndd13C();

			if (!ftc_MC.Thawed)
			{
				ProcessSubStep.Start("Bring MC to uniform temperature");
				ftc_MC.Thaw();
				while (!ftc_MC.Thawed)
					Wait();
				ProcessSubStep.End();
			}

			ProcessStep.End();

			ProcessStep.Start("Measure Sample");
			takeMeasurement(true);
			ProcessStep.End();

			// exits with Split..VP joined and evacuating
		}

		protected void split()
		{
			ProcessStep.Start("Discard Excess sample");
			while (Sample.Aliquots[0].ugC > ugC_sample_max)
			{
				ProcessSubStep.Start("Evacuate Split");
				Split.Evacuate(0);
				ProcessSubStep.End();

				ProcessSubStep.Start("Split sample");
				Split.IsolateFromVacuum();
				MC_Split.Open();
				Wait(5000);
				MC_Split.Close();
				ProcessSubStep.End();

				ProcessSubStep.Start("Discard split");
				Split.Evacuate(0);
				ProcessSubStep.End();

				takeMeasurement(false);
			}
			GM.JoinToVacuum();
			ProcessStep.End();
		}

		protected void dilute()
		{
			if (Sample.ugC > mass_small_sample) return;

			double ugCdg_needed = (double)mass_diluted_sample - Sample.ugC;

			ProcessStep.Start("Dilute sample");

			Alert("Sample Alert!", $"Small sample! ({Sample.ugC:0.0} ugC) Diluting...");

			// Should we pre-evacuate the CuAg via VTT? The release of incondensables 
			// later should remove any residuals now present in CuAg. And the only trash
			// in the CuAg would have come from the sample anyway, and should not contain 
			// condensables. It's probably better to avoid possible water from the VTT, 
			// although that could be prevented also by re-freezing it, or keeping it frozen
			// longer, at the expense of some time, in either case. 
			// We could clean the VTT as soon as the sample has been extracted into the MC;
			// then that PathToVacuum would be available, although the VTT might still have an 
			// elevated pressure at this point.
			// If the VTT were clean at this point, we could hold the sample there, and also
			// transfer the dilution gas there, and extract the mixture for a cleaner sample.

			VTT_CuAg.Close();
			ftc_CuAg.Freeze();

			ftc_MC.Thaw();
			CuAg_MC.Open();

			ProcessSubStep.Start("Wait for MC coldfinger to thaw.");
			while (ftc_MC.Temperature < MC.Temperature - 5) Wait();
			ProcessSubStep.End();

			ProcessSubStep.Start("Wait for sample to freeze in the CuAg coldfinger.");
			while (ProcessSubStep.Elapsed.TotalMinutes < 1 ||
					(ugCinMC > 0.5 || ugCinMC.RoC < 0) &&
					ProcessSubStep.Elapsed.TotalMinutes < 4)
				Wait();
			Wait(30000);
			ProcessSubStep.End();

			ftc_CuAg.Raise();

			ProcessSubStep.Start("Wait 15 seconds with LN raised.");
			Wait(15000);
			CuAg_MC.Close();
			ProcessSubStep.End();

			// get the dilution gas into the MC
			admitDeadCO2(ugCdg_needed);

			// At this point, it would be useful to pass the dilution gas
			// through the VTT. But how to make that possible?

			// discard unused dilution gas, if necessary
			gs_CO2_MC?.Path?.JoinToVacuum();
			evacuate();

			ProcessSubStep.Start("Take measurement");
			waitForMCStable();
			Sample.ugDC = ugCinMC;
			SampleLog.Record($"Dilution gas measurement:\t{Sample.ugDC:0.0}\tugC");
			ProcessSubStep.End();

			ProcessSubStep.Start("Freeze dilution gas");
			ftc_MC.FreezeWait(ProcessSubStep);

			while (ProcessSubStep.Elapsed.TotalSeconds < 5 ||
				(ugCinMC > 0.5 || ugCinMC.RoC < 0) &&
					ProcessSubStep.Elapsed.TotalMinutes < 1)
				Wait();
			ProcessSubStep.End();

			ProcessSubStep.Start("Combine sample and dilution gas");
			ftc_CuAg.Thaw();
			CuAg_MC.Open();

			while (ProcessSubStep.Elapsed.TotalSeconds < 30 ||
					(ftc_CuAg.Temperature < 0 || ugCinMC > 0.5 || ugCinMC.RoC < 0) &&
					ProcessSubStep.Elapsed.TotalMinutes < 2)
				Wait();

			ftc_MC.RaiseLN(ProcessSubStep);

			CuAg_MC.Close();
			ProcessSubStep.End();

			ftc_CuAg.Standby();
			ProcessSubStep.End();

			ProcessStep.End();

			// measure diluted sample
			measure();
		}

		protected void divideAliquots()
		{
			ProcessStep.Start("Divide aliquots");
			MC.ClosePorts();
			ProcessStep.End();
		}

        // TODO: move this routine to the graphite reactor class
		protected void trapSulfur(GraphiteReactor gr)
		{
			var ftc = gr.Coldfinger;
			var h = gr.Heater;

			ProcessStep.Start("Trap sulfur.");
			SampleLog.Record(
				$"Trap sulfur in {gr.Name} at {temperature_trap_sulfur} °C for {min_string(minutes_trap_sulfur)}");
			ftc.Thaw();
			h.TurnOn(temperature_trap_sulfur);
			ProcessSubStep.Start($"Wait for {gr.Name} to reach sulfur trapping temperature (~{temperature_trap_sulfur} °C).");
			while (ftc.Temperature < 0 || h.Temperature < temperature_trap_sulfur - 5)
				Wait();
			ProcessSubStep.End();

			ProcessSubStep.Start("Hold for " + min_string(minutes_trap_sulfur));
			Wait(minutes_trap_sulfur * 60000);
			ProcessSubStep.End();

			h.TurnOff();
			ProcessStep.End();
		}

		protected void removeSulfur()
		{
			if (!Sample.SulfurSuspected) return;

			ProcessStep.Start("Remove sulfur.");

			GraphiteReactor gr = nextSulfurTrap(Last_GR);
			Last_GR = gr.Name;
			gr.Reserve("sulfur");
			gr.State = GraphiteReactor.States.InProcess;

			transferCO2FromMCToGR(gr, false);
			trapSulfur(gr);
			transferCO2FromGRToMC(gr, false);

			gr.Aliquot.ResidualMeasured = true;	// prevent graphitization retry
			gr.State = GraphiteReactor.States.WaitService;

			ProcessStep.End();
			measure();
		}

		protected void freeze(Aliquot aliquot)
		{
			aliquot.Name = Next_GraphiteNumber.ToString(); Next_GraphiteNumber++;
			GraphiteReactor gr = nextGR(Last_GR);
			if (gr == null)
				throw new Exception("Can't find a GR to freeze the aliquot into.");
			Last_GR = aliquot.GR = gr.Name;
			gr.Reserve(aliquot);

			if (aliquot == aliquot.Sample.Aliquots[0])
				transferCO2FromMCToGR(gr, Sample.Take_d13C);
			else if (aliquot == aliquot.Sample.Aliquots[1])
				transferCO2FromMCToGR(gr, MC.Ports[0]);
			else if (aliquot == aliquot.Sample.Aliquots[2])
				transferCO2FromMCToGR(gr, MC.Ports[1]);
		}

		protected double[] admitGasFromGMToColdfinger(GasSupply gs, double initialTargetPressure, FTColdfinger ftc, IValve chamberValve)
		{
			gs.Pressurize(initialTargetPressure);
			gs.IsolateFromVacuum();

			ftc.WaitForLNpeak(ProcessSubStep);

			double pInitial = GM.Pressure;
			chamberValve.OpenWait();
			Wait(10000);
			chamberValve.CloseWait();
			Wait(15000);
			double pFinal = GM.Pressure;
			return new double[] { pInitial, pFinal };
		}

		protected void add_GR_H2(Aliquot aliquot)
		{
			var gr = Find<GraphiteReactor>(aliquot.GR);
			//double mL_GR = gr.MilliLitersVolume;	// use the average instead

			double nCO2 = aliquot.ugC * nC_ug;  // number of CO2 particles in the aliquot
			double nH2target = H2_CO2 * nCO2;   // ideal number of H2 particles for the reaction

			// The pressure of nH2target in the frozen GR, where it will be denser.
			aliquot.pH2Final = densityAdjustment * pressure(nH2target, mL_GR, GM.Temperature);

            double nH2 = 0;
            double pH2ratio = 0;
            for (int i = 0; i < 3; ++i)     // up to three tries
            {
				aliquot.pH2Initial = aliquot.pH2Final + pressure(nH2target, GM.MilliLiters, GM.Temperature);

				// The GM pressure drifts a bit after the H2 is introduced, generally downward.
				// This value compensates for the consequent average error, which was about -4,
				// averaged over 14 samples in Feb-Mar 2018.
				// The compensation is bumped by a few more Torr to shift the variance in
				// target error toward the high side, as a slight excess of H2 is not 
				// deleterious, whereas a deficiency could be.
				double driftAndVarianceCompensation = 9;

				GM_d13C.Close();
				var p = admitGasFromGMToColdfinger(
					gs_H2_GM, 
					aliquot.pH2Initial + driftAndVarianceCompensation, 
					gr.Coldfinger, 
					gr.Valve);
				var pH2initial = p[0];
				var pH2final = p[1];

				// this is what we actually got
                nH2 += nParticles(pH2initial - pH2final, GM.MilliLiters, GM.Temperature);
                pH2ratio = nH2 / nCO2;

				double nExpectedResidual;
				if (pH2ratio > H2_CO2_stoich)
					nExpectedResidual = nH2 - nCO2 * H2_CO2_stoich;
				else
					nExpectedResidual = nCO2 - nH2 / H2_CO2_stoich;
				aliquot.ResidualExpected = TorrPerKelvin(nExpectedResidual, mL_GR);

				SampleLog.Record(
					$"GR hydrogen measurement:\r\n\t{Sample.ID}\r\n\t" +
					$"Graphite {aliquot.Name}\t{aliquot.ugC:0.0}\tugC\t{aliquot.GR}\t" +
					$"pH2:CO2\t{pH2ratio:0.00}\t" +
					$"{pH2initial:0} => {pH2final:0} / {aliquot.pH2Initial:0} => {aliquot.pH2Final:0}\r\n\t" +
					$"expected residual:\t{aliquot.ResidualExpected:0.000}\tTorr/K"
					);

                if (pH2ratio >= H2_CO2_stoich * 1.05)
                    break;

                // try to add more H2
                aliquot.pH2Final *= nH2target / nH2;
			}

			if (pH2ratio < H2_CO2_stoich * 1.05)
			{
				Alert("Sample Alert!", "Not enough H2");
				Notice.Send("Error!",
					$"Not enough H2 in {aliquot.GR}\r\nProcess paused.");
			}
		}

		protected void graphitizeAliquots()
		{
			divideAliquots();
			foreach (Aliquot aliquot in Sample.Aliquots)
				freeze(aliquot);

			GM.IsolateFromVacuum();

			foreach (Aliquot aliquot in Sample.Aliquots)
			{
				ProcessStep.Start("Graphitize aliquot " + aliquot.Name);
				add_GR_H2(aliquot);
				Find<GraphiteReactor>(aliquot.GR).Start();
				ProcessStep.End();
			}
			// exits with GM isolated and filled with H2
		}

		/// <summary>
		///  exits with MC..GM joined and evacuating via Split-VM
		/// </summary>
		protected void cleanCuAg()
		{
			if (Find<Chamber>("CuAg") is Chamber c && (c.Heater?.IsOn ?? false))
			{
				ProcessStep.Start("Start cleaning CuAg");
				if (GM.Pressure > 50)					// if there is pressure, assume it is H2
					gs_H2_GM.IsolateDestination();
				else
					gs_H2_GM.Pressurize(100);		// just enough to clean the CuAg

				CuAg_MC.Isolate();
				CuAg_MC.Open();
				MC_GM.Open();
				Wait(1000);
				CuAg.Isolate();
				MC_GM.OpenAndEvacuate(pressure_ok);
				ProcessStep.End();
				c.Dirty = false;
			}
			else
			{
				MC_GM.OpenAndEvacuate(pressure_ok);
				CuAg_MC?.InternalValves?.Close();
				return;
			}
        }

		// normally enters with MC..GM joined and evacuating via Split-VM
		// (except when run as an independent process from the UI, perhaps)
		protected void add_d13C_He()
		{
			if (!Sample.Take_d13C) return;

			ProcessStep.Start("Add 1 atm He to vial");

			ftc_VP.WaitForLNpeak(ProcessSubStep);

			ProcessSubStep.Start("Release incondensables");
			GM_d13C.Isolate();
			VP.Open();
			GM_d13C.OpenAndEvacuate(pressure_clean);
			VP.Close();
			ProcessSubStep.End();

			// desired final vial pressure, at normal room temperature
			var pTarget = pressure_over_atm;
			var nTarget = nParticles(pTarget, VP.MilliLiters, temperature_room);
			var n_CO2 = Sample.d13C_ugC * nC_ug;

			// how much the GM pressure needs to fall to produce pVial == pTarget
			var dropTarget = pressure(nTarget - n_CO2, GM.MilliLiters + d13C.MilliLiters, GM.Temperature);

			// TODO: replace pressure_VP_He_Initial constant with a method that 
			// determines the initial GM gas pressure from dropTarget;

			var pa = admitGasFromGMToColdfinger(
				gs_He_GM_d13C,
				pressure_VP_He_Initial,
				ftc_VP,
				VP.Valve);
			var pHeInitial = pa[0];
			var pHeFinal = pa[1];

			var n_He = nParticles(pHeInitial - pHeFinal, GM.MilliLiters + d13C.MilliLiters, GM.Temperature);
			var n = n_He + n_CO2;
			Sample.d13C_ppm = 1e6 * n_CO2 / n;

			// approximate standard-room-temperature vial pressure (neglects needle port volume)
			double pVP = pressure(n, VP.MilliLiters, temperature_room);

			SampleLog.Record(
				$"d13C measurement:\r\n\t{Sample.ID}\r\n" +
				$"\tGraphite {Sample.Aliquots[0].Name}" +
				$"\td13C:\t{Sample.d13C_ugC:0.0}\tugC" +
				$"\t{Sample.d13C_ppm:0}\tppm" +
				$"\tvial pressure:\t{pVP:0} / {pTarget:0}\tTorr"
			);

			double pVP_Error = pVP - pTarget;
			if (Math.Abs(pVP_Error) > pressure_VP_Error)
			{
				SampleLog.Record("Sample Alert! Vial pressure out of range");
				SampleLog.Record(
					$"\tpHeGM: ({pHeInitial:0} => {pHeFinal:0}) / " +
					$"({pressure_VP_He_Initial:0} => {pressure_VP_He_Initial-dropTarget})");
				Alert("Sample Alert!", $"Vial He pressure error: {pVP_Error:0}");
				if (pVP_Error > 3 * pressure_VP_Error || pVP_Error < -2 * pressure_VP_Error)
				{
					Notice.Send("Error!",
						"Vial He pressure out of range." +
						"\r\nProcess paused.");
					// anything to do here, after presumed remedial action?
				}
			}

			ftc_VP.Thaw();
			VP.State = LinePort.States.Complete;

			ProcessStep.End();
			// exits with GM..d13C filled with He
		}

		public void bleed_etc()
		{
			bleed();
			extract_etc();
		}

		public void extract_etc()
		{
			extract();
			measure_etc();
		}

		protected void measure_etc()
		{
			measure();
			split();
			removeSulfur();
			graphitize_etc();
		}

		protected void graphitize_etc()
		{
			try
			{
				dilute();
				graphitizeAliquots();
				cleanCuAg();		// exits with MC..GM joined and evacuating via Split-VM
				add_d13C_He();		// exits with GM..d13C filled with He
				openLine();
			}
			catch (Exception e) { Notice.Send(e.ToString()); }
		}

		#endregion Sample extraction and measurement

		#region Transfer CO2 between chambers

		protected void transferCO2FromMCToGR(GraphiteReactor gr) =>
			transferCO2FromMCToGR(gr, null, false);

		protected void transferCO2FromMCToGR(GraphiteReactor gr, bool take_d13C) =>
			transferCO2FromMCToGR(gr, null, take_d13C);
		protected void transferCO2FromMCToGR(GraphiteReactor gr, Port p) =>
			transferCO2FromMCToGR(gr, p.Valve, false);

		protected void transferCO2FromMCToGR(GraphiteReactor gr, IValve v_MCx) =>
			transferCO2FromMCToGR(gr, v_MCx, false);

		protected void transferCO2FromMCToGR(GraphiteReactor gr, IValve v_MCx, bool take_d13C)
		{
			FTColdfinger ftc = gr.Coldfinger;

			ProcessStep.Start("Evacuate graphite reactor" + (take_d13C ? " and VP" : ""));

			VacuumSystem.IsolateManifold();
			MC_GM.ClosePorts();
			MC_GM.Isolate();

			if (gr.IsClosed || take_d13C)
			{
				gr.Open();

				if (take_d13C)
				{
					if (VPShouldBeClosed())
						throw new Exception("Need to take d13C, but VP is not available.");
					VP.Open();
					Find<IValve>("v_d13C_CF")?.Open();
					GM_d13C.Open();
				}
			}

			GM.PathToVacuum.Open();
			evacuate(pressure_clean);

			ProcessStep.End();

			ProcessStep.Start("Expand sample into GM");

			Find<IValve>("v_d13C_CF")?.Close();

			VP.Close();

			if (take_d13C)
				gr.Close();
			else
				GM_d13C.Close();

			MC_GM.IsolateFromVacuum();
			v_MCx?.Open();                  // take it from from an MC port
			MC_GM.Open();

			ProcessStep.End();

			if (take_d13C)
			{
				ProcessSubStep.Start("Take d13C");
				Wait(5000);
				d13C.Isolate();
				VP.Open();
				VP.State = LinePort.States.InProcess;
				VP.Aliquot = Sample.Aliquots[0];
				ftc_VP.Freeze();
				gr.Open();
				ProcessSubStep.End();
			}

			ProcessStep.Start("Freeze to graphite reactor");
			ftc.FreezeWait(ProcessSubStep);

			ProcessSubStep.Start("Wait for CO2 to freeze into " + gr.Name);
			while (ProcessSubStep.Elapsed.TotalMinutes < 1 ||
					(ugCinMC > 0.5 || ugCinMC.RoC < 0) &&
					ProcessSubStep.Elapsed.TotalMinutes < 3.5)
				Wait();
			Wait(30000);
			ftc.RaiseLN(ProcessSubStep);
			ProcessSubStep.End();


			ProcessSubStep.Start("Release incondensables");
			ftc.WaitForLNpeak(ProcessSubStep);
			MC_GM.PathToVacuum.Open();
			Wait(5000);
			waitForVSPressure(0);
			ProcessSubStep.End();

			gr.Valve.CloseWait();
			v_MCx?.CloseWait();

			ProcessStep.End();
		}

		protected void transferCO2FromGRToMC() =>
			transferCO2FromGRToMC(Find<GraphiteReactor>(Last_GR), true);

		protected void transferCO2FromGRToMC(GraphiteReactor gr, bool firstFreezeGR)
		{
			FTColdfinger grCF = gr.Coldfinger;

			ProcessStep.Start("Transfer CO2 from GR to MC.");

			if (firstFreezeGR)
			{
				gr.Close();		// it should be closed already
				grCF.Freeze();
			}

			evacuateMC_GM(pressure_clean);
			MC.ClosePorts();

			if (firstFreezeGR)
			{
				grCF.RaiseLN(ProcessSubStep);

				ProcessSubStep.Start("Wait one minute.");
				Wait(60000);
				ProcessSubStep.End();

				grCF.WaitForLNpeak(ProcessSubStep);

				ProcessSubStep.Start("Evacuate incondensables.");
				MC_GM.OpenAndEvacuate(pressure_clean);
				gr.Open();
				waitForVSPressure(pressure_clean);
				MC_GM.IsolateFromVacuum();
				ProcessSubStep.End();
			}
			else
			{
				MC_GM.IsolateFromVacuum();
				gr.Open();
				MC_GM.Open();
			}

			if (grCF.Temperature < GM.Temperature - 5) grCF.Thaw();
			ftc_MC.FreezeWait(ProcessSubStep);

			ProcessSubStep.Start("Wait for sample to freeze in the MC.");
			while (ProcessSubStep.Elapsed.TotalMinutes < 1 ||
					(ugCinMC > 1.5 || ugCinMC.RoC < 0) &&
					ProcessSubStep.Elapsed.TotalMinutes < 2)
				Wait();
			Wait(30000);

			ftc_MC.RaiseLN(ProcessSubStep);

			MC_GM.Close();
			gr.Close();
			ProcessSubStep.End();

			ProcessStep.End();
		}

		protected void transferCO2FromMCToVTT()
		{
			ProcessStep.Start("Transfer CO2 from MC to VTT");
			evacuateVTT_CuAg();
			VTT.FlowValve.Close();
			VTT_CuAg.IsolateFromVacuum();
			ftc_MC.Thaw();
			VTT_MC.Open();

			ProcessSubStep.Start($"Wait for VTC temperature <= {temperature_VTT_cold} °C");
			VTC.Freeze();
			while (VTC.Temperature > temperature_VTT_cold) Wait();
			ProcessSubStep.End();

			ProcessSubStep.Start("Make sure the CO2 has started evolving.");
			while (ftc_MC.Temperature < CO2EqTable.Interpolate(0.07)) Wait();
			ProcessSubStep.End();

			wait_VTT_MC_stable();
			// ? VTT.FlowValve.Open();
			ProcessStep.End();
		}

		protected void transferCO2FromMCToIP()
		{
			ProcessStep.Start("Evacuate and join IM..Split via VM");
			evacuateIP();
			IM.IsolateFromVacuum();
			evacuateSplit();
			IM.JoinToVacuum();
			waitForVSPressure(0);
			ProcessStep.End();

			ProcessStep.Start($"Transfer CO2 from MC to {InletPort.Name}");
			Alert("Operator Needed", "Put LN on inlet port.");
			Notice.Send("Operator needed", "Almost ready for LN on inlet port.\r\n" +
				"Press Ok to continue, then raise LN onto inlet port tube");

			VacuumSystem.Isolate();
			MC.JoinToVacuum();		// connects to VM; VacuumSystem state is not changed

			ProcessSubStep.Start($"Wait for CO2 to freeze into {InletPort.Name}");
			while (ProcessSubStep.Elapsed.TotalMinutes < 1 ||
					(ugCinMC > 0.5 || ugCinMC.RoC < 0) &&
					ProcessSubStep.Elapsed.TotalMinutes < 4)
				Wait();
			ProcessSubStep.End();

			Alert("Operator Needed", "Raise inlet port LN.");
			Notice.Send("Operator needed", $"Raise {InletPort.Name} LN one inch.\r\n" +
				"Press Ok to continue.");

			ProcessSubStep.Start("Wait 30 seconds");
			Wait(30000);
			ProcessSubStep.End();

			InletPort.Close();
			ProcessStep.End();
		}

		#endregion Transfer CO2 between chambers

		#endregion Process Management

		#region Chamber volume calibration routines

		/// <summary>
		/// Install the CalibratedKnownVolume chamber in place of the MCU.
		/// Sets the value of MC.MilliLiters.
		/// </summary>
		protected void calibrateVolumeMC()
		{ Find<VolumeCalibration>("MC")?.Calibrate(); }

		/// <summary>
		/// Make sure the MCU is installed (and not the CalibratedKnownVolume).
		/// TODO: make sure the settings calibration order is preserved 
		/// (add SequenceIndex property to VolumeCalibration?)
		/// </summary>
        protected void calibrateAllVolumesFromMC()
		{
			FindAll<VolumeCalibration>().ForEach(vol =>
			{ if (!vol.ExpansionVolumeIsKnown) vol.Calibrate(); });
		}

		#endregion Chamber volume calibration routines

		#region Other calibrations
		protected void calibrate_d13C_He()
		{
			if (VPShouldBeClosed())
			{
				Alert("Calibration error", "calibrate_d13C_He: the VP is not available");
				return;
			}

			SampleLog.WriteLine();
			SampleLog.Record("d13C He Calibration");
			SampleLog.Record($"pInitial\tpFinal\tpTarget\tpVP\terror");

			openLine();
			closeAllGRs();

			ftc_VP.RaiseLN(ProcessSubStep);

			bool adjusted = false;
			do
			{
				VacuumSystem.WaitForPressure(pressure_ok);
				VP.Close();
				var pa = admitGasFromGMToColdfinger(
					gs_He_GM_d13C,
					pressure_VP_He_Initial,
					ftc_VP,
					VP.Valve);
				VP.Open();
				GM.Evacuate();

				var pTarget = pressure_over_atm;
				var nTarget = nParticles(pTarget, VP.MilliLiters, temperature_room);
				var dropTarget = pressure(nTarget, GM.MilliLiters + d13C.MilliLiters, GM.Temperature);
				var n = nParticles(pa[0] - pa[1], GM.MilliLiters + d13C.MilliLiters, GM.Temperature);
				var p = pressure(n, VP.MilliLiters, temperature_room);

				var error = pTarget - p;
				if (Math.Abs(error) / pressure_VP_Error > 0.4)
				{
					var multiplier = pTarget / p;       // no divide-by-zero check
					pressure_VP_He_Initial *= multiplier;
					adjusted = true;
				}
				SampleLog.Record($"{pa[0]:0}\t{pa[1]:0}\t{pTarget:0}\t{p:0}\t{error:0.0}");

			} while (adjusted);

			ftc_VP.Thaw();
			openLine();
		}

		protected void calibrate_GR_H2()
		{
			if (readyGRs() != GraphiteReactors.Count)
			{
				Alert("Calibration error", "calibrate_GR_H2 requires all GRs to be Ready");
				return;
			}

			openLine();
			VP.Close();
			GM_d13C.Close();

			SampleLog.WriteLine();
			SampleLog.Record("densityRatio tests");
			SampleLog.Record("GR\tpInitial\tpFinal\tpNormalized\tpRatio");

			foreach (var gr in GraphiteReactors.Values)
			{
				gr.Coldfinger.RaiseLN(ProcessSubStep);

				for (int repeat = 0; repeat < 2; repeat++)
				{
					VacuumSystem.WaitForPressure(pressure_ok);
					closeAllGRs();

					var pa = admitGasFromGMToColdfinger(
						gs_H2_GM,
						850 - 250 * repeat,
						gr.Coldfinger,
						gr.Valve);

					gr.Open();
					GM.Evacuate();

					// p[1] is the pressure in the cold GR with n particles of H2,
					// whereas p would be the pressure if the GR were at the GM temperature.
					// densityAdjustment = p[1] / p
					var n = nParticles(pa[0] - pa[1], GM.MilliLiters, GM.Temperature);
					var p = pressure(n, gr.MilliLiters, GM.Temperature);
					// The above uses the measured, GR-specific volume. To avoid errors,
					// this procedure should only be performed if the Fe and perchlorate 
					// tubes have never been altered since the GR volumes were measured.

					SampleLog.Record($"{gr.Name}\t{pa[0]:0}\t{pa[1]:0}\t{p:0}\t{pa[1] / p:0.000}");
				}

				gr.Coldfinger.Thaw();
			}

			openLine();
		}
		#endregion Other calibrations

		#region Test functions

		/// <summary>
        /// Admit some O2 into the IM and join to the IP.
		/// </summary>
        protected void admitIPPuffs()
		{
			IM.Evacuate(pressure_ok);
			IM.ClosePorts();

            for (int i = 0; i < amountOfCarrier; ++i)
            {
                gs_O2_IM.Admit();       // dunno, 1000-1500 Torr?
                Wait(1000);
                gs_O2_IM.ShutOff();
            VacuumSystem.Isolate();
            IM.JoinToVacuum();		// one cycle might keep ~10% in the IM
                Wait(2000);
			IM.Isolate();
            }

            InletPort.Open();
		}


		/// <summary>
        /// Transfers CO2 from MC to IP, adds some carrier gas, then performs
        /// bleed(), extract() and measure()
		/// </summary>
		protected void CO2_MC_IP_MC_loop()
		{
			freeze_VTT();
			transferCO2FromMCToIP();
			admitCarrier();

			Alert("Operator Needed", "Thaw inlet port.");
			Notice.Send("Operator needed", 
				"Remove LN from inlet port and thaw the coldfinger.\r\n" +
				"Press Ok to continue");

            VacuumSystem.Evacuate();
            SampleLog.Record($"IM pressureBleed target: {pressure_VTT_bleed_sample} Torr");
            bleed();
			extract();
			measure();
			closeAllGRs();				// ? is this needed still ?
		}
		

        /// <summary>
        /// Transfers CO2 from MC to VTT, then performs extract() and measure()
        /// </summary>
		protected virtual void cleanupCO2inMC()
		{
			transferCO2FromMCToVTT();
			extract();
			measure();
		}

        protected virtual void admitIPO2EvacuateIM()
        {
            admitIPO2();
            evacuateIM();
        }

        protected virtual void measureExtractEfficiency()
        {
            SampleLog.WriteLine("\r\n");
            SampleLog.Record("Measure VTT extract efficiency");
            SampleLog.Record($"Bleed target: {pressure_VTT_bleed_sample} Torr");
            measureProcessEfficiency(cleanupCO2inMC);
        }

        protected Action admitCarrier;
        protected int amountOfCarrier;
		protected virtual void measureIPExtractEfficiency()
		{
            SampleLog.WriteLine("\r\n");
            SampleLog.Record("IP bleed yield test");
            SampleLog.Record($"Bleed target: {pressure_VTT_bleed_sample} Torr");
            admitCarrier = admitIPPuffs;
            amountOfCarrier = 3;    // puffs
			measureProcessEfficiency(CO2_MC_IP_MC_loop);
		}

        /// <summary>
        /// Simulates an organic extraction
        /// </summary>
        protected virtual void measureOrganicExtractEfficiency()
		{
            SampleLog.WriteLine("\r\n");
            SampleLog.Record("Organic bleed yield test");
            SampleLog.Record($"Bleed target: {pressure_VTT_bleed_sample} Torr");
            admitCarrier = admitIPO2EvacuateIM;
            measureProcessEfficiency(CO2_MC_IP_MC_loop);
		}




		/// <summary>
		/// Set the Sample ID to the desired number of loops
		/// Set the Sample mass to the desired starting quantity
		/// If there is at least 80% of the desired starting quantity
		/// already in the measurement chamber, that will be used
		/// instead of admitting fresh gas.
		/// </summary>
		/// <param name="transferLoop">method to move sample from MC to somewhere else and back</param>
		protected virtual void measureProcessEfficiency(Action transferLoop)
		{
			ProcessStep.Start("Measure transfer efficiency");
			if (ugCinMC < Sample.micrograms * 0.8)
			{
				Find<Chamber>("VTT").Dirty = false;  // keep cold
				openLine();
				waitForVSPressure(pressure_clean);
				admitDeadCO2(Sample.micrograms);
			}
			cleanupCO2inMC();

			int n; try { n = int.Parse(Sample.ID); } catch { n = 1; }
			for (int repeats = 0; repeats < n; repeats++)
			{
				Sample.micrograms = Sample.ugC;
				transferLoop();
			}
			ProcessStep.End();
		}


		// Discards the MC contents soon after they reach the 
		// temperature at which they were extracted.
		protected void discardExtractedGases()
		{
			ProcessStep.Start("Discard extracted gases");
			ftc_MC.Thaw();
			ProcessSubStep.Start("Wait for MC coldfinger to thaw enough.");
			while (ftc_MC.Temperature <= VTC.Setpoint + 10) Wait();
			ProcessSubStep.End();
			ftc_MC.Standby();	// stop thawing to save time

			// record pressure
			SampleLog.Record($"\tPressure of pre-CO2 discarded gases:\t{MC.Pressure:0.000}\tTorr");

			VTT_MC.OpenAndEvacuate(pressure_ok);
			VTT_MC.IsolateFromVacuum();
			ProcessStep.End();
		}

		protected void stepExtract()
		{
			pressurizeVTT_MC();
			// The equilibrium temperature of HCl at pressures from ~(1e-5..1e1)
			// is about 14 degC or more colder than CO2 at the same pressure.
			pressurizedExtract(-13);		// targets HCl
			discardExtractedGases();
			pressurizedExtract(1);		// targets CO2
		}

		protected void stepExtractionYieldTest()
		{
			Sample.ID = "Step Extraction Yield Test";
			//admitDeadCO2(1000);
			measure();

			transferCO2FromMCToVTT();
			extract();
			measure();

			//transfer_CO2_MC_VTT();
			//step_extract();
			//VTT.Stop();
			//measure();
		}

		protected virtual void test() { }

		#endregion Test functions
	}
}
