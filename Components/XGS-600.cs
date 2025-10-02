using HACS.Core;
using Newtonsoft.Json;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using Utilities;

namespace HACS.Components
{
    public class XGS_600 : Controller
    {
        #region HacsComponent Implementation

        [HacsConnect]
        protected virtual void Connect()
        {
            Gauges = FindAll<DynamicQuantity>(_gaugeNames);
        }

        protected override void Initialize()
        {
            if (LogEverything) Log.Record("Initializing...");
            ResponseProcessor = GetResponse;
            base.Initialize();
            if (LogEverything) Log.Record("Initialization complete");
        }

        [HacsStart]
        protected virtual void Start()
        {
            Stopping = false;

            responseThread = new Thread(ProcessResponses) { Name = $"{Name} ProcessResponses", IsBackground = true };
            responseThread.Start();

            stateThread = new Thread(StateLoop) { Name = $"{Name} StateLoop", IsBackground = true };
            stateThread.Start();
        }

        protected override void Stop()
        {
            Stopping = true;
            responseSignal.Set();
            stateSignal.Set();
            stoppedSignal.WaitOne();
            base.Stop();
        }

        ManualResetEvent stoppedSignal = new ManualResetEvent(true);
        public bool Stopped => stoppedSignal.WaitOne(0);
        protected bool Stopping { get; set; }


        #endregion HacsComponent Implementation

        #region Physical device constants
        public enum PressureUnits { Torr = 0x00, mBar = 0x01, Pascal = 0x02, Unknown = 0xFF }

        public enum Commands
        {
            ReadContents = 0x01,
            ReadPressure = 0x02,            // followed by gauge id (e.g., 'U' + UserLabel)
            CheckSoftwareRev = 0x05,
            SystemReset = 0x06,
            ReadPressureDump = 0x0F,
            SetPressureUnitsTorr = 0x10,
            SetPressureUnitsmBar = 0x11,
            SetPressureUnitsPascal = 0x12,
            ReadPressureUnits = 0x13,
            // sensor code = I for HFIG and IMG ion gauges, T for CNV and AUX gauges
            // sensor position (or count) is 0 for the leftmost position from front panel view,
            //   and counting up to the right from there
            // the UserLabel can be 5 or fewer characters in {A-Z, 0-9, and space}
            //  but may not begin with IMG, HFIG, CNV, or AUX, as those are reserved for default IDs.
            AssignUserLabel = 0x14,        // followed by sensor code, sensor position, and the UserLabel
            ReadUserLabel = 0x15,          // followed by sensor code, position
            SetupLockoutOff = 0x20,
            SetupLockoutOn = 0x21,
            ReadSetupLockoutStatus = 0x023,
            // Command the XGS to manage the ion gauge power based on a pressure given by a thermocouple gauge
            // Format the pressure like this: x.xE-xx
            SetAutoOn = 0xB0,               // followed by the Ion Gauge id, Thermocouple Gauge id, and the switchpoint pressure
            ReadAutoOn = 0xB1,              // followed by the Ion Gauge id
            // tube type codes:
            //  11 = IMG100 (default)
            //  13 = IMG300
            //  51 = MBA100
            //  52 = MBA200
            //  63 = 563
            //  64 = 564
            //  71 = 571
            //  72 = 572
            //  80 = UHV24 (default)
            //  81 = UHV24p
            AssignTubeType = 0x16,          // followed by the gauge id and the tube type code
            ReadTubeType = 0x17,            // followed by the gauge id
            SetEmissionOff = 0x30,          // followed by the gauge id
            SetEmissionOn = 0x31,           // followed by the gauge id: (filament 1) also used for single-filament gauges
            ReadEmission = 0x32,            // followed by the gauge id
            SetEmissionOn2 = 0x33,          // followed by the gauge id: (filament 2)
            ReadFilamentLit = 0x34,         // followed by the gauge id
            SetAutoFilAdvanceOff = 0x35,
            SetAutoFilAdvanceOn = 0x36,
            ReadAutoFilAdvanceState = 0x37,
            SetDegasOff = 0x40,             // followed by the gauge id
            SetDegasOn = 0x41,              // followed by the gauge id
            ReadDegasStatus = 0x42,         // followed by the gauge id
            ReadGasCorrection = 0x50,       // followed by the gauge id
            SetGasCorrection = 0x51,        // followed by the gauge id and the correction (x.xxx)
            ReadEmissionCurrent = 0x52,     // followed by the gauge id
            SetEmissionCurrent = 0x53,      // followed by the gauge id and the current (x.xxx, least significant 2 digits ignored)
            ReadSensitivity = 0x54,         // followed by the gauge id
            SetSensitivity = 0x55,          // followed by the gauge id and the sensitivity in Torr (xx.xx, least significant digit ignored)
            // there are more; see manual for additional codes
            Unknown = 0xFF      // not a real command; used for convenience in this code
        }

        public Commands PressureUnitsCommand(PressureUnits units) =>
            (Commands)((int)Commands.SetPressureUnitsTorr + (int)units);

        const string InvalidCommand = "?FF";
        const string Address = "00"; // RS232 Communication
        const char ResponseStartChar = '>';
        const char TerminationChar = '\r';

        #endregion Physical device constants

        #region Class Interface Values - Check the device state using these properties and methods
        //
        // These properties expose the state of the physical
        // device to the class user.
        //

        [JsonProperty("Gauges")]
        List<string> gaugeNames { get => Gauges?.Names(); set => _gaugeNames = value; }
        List<string> _gaugeNames;
        public List<DynamicQuantity> Gauges { get; set; }
        
        public PressureUnits Units { get; protected set; } = PressureUnits.Torr;

        [JsonProperty]
        PressureUnits TargetUnits { get; set; }

        #endregion Class Interface Values

        #region Class Interface Methods -- Control the device using these functions
        //
        // These methods expose the functionality of the physical
        // device to the class user.
        //

        public void SetPressureUnits(PressureUnits pressureUnits) => TargetUnits = pressureUnits;

        public void CheckState(string userLabel, Action<string> returnResponse = default)
        {
            if (LogEverything) 
                Log.Record($"{userLabel}: {Commands.ReadEmission}; Queue: {commandQ.Count}");
            commandQ.Enqueue((userLabel, Commands.ReadEmission, returnResponse));
        }

        public void TurnOn(string userLabel, Action<string> returnResponse = default)
        {
            if (LogEverything) 
                Log.Record($"{userLabel}: {Commands.SetEmissionOn}; Queue: {commandQ.Count}");
            commandQ.Enqueue((userLabel, Commands.SetEmissionOn, returnResponse));
        }

        public void TurnOff(string userLabel, Action<string> returnResponse = default)
        {
            if (LogEverything) 
                Log.Record($"{userLabel}: {Commands.SetEmissionOff}; Queue: {commandQ.Count}");
            commandQ.Enqueue((userLabel, Commands.SetEmissionOff, returnResponse));
        }
        #endregion Class Interface Methods

        #region main class

        string userLabel = default;
        Action<string> returnResponse;
        Commands commandCode = Commands.Unknown;
        string commandString = "";
        Commands priorCommand = Commands.Unknown;
        bool awaitingResponse = false;
        ConcurrentQueue<(string, Commands, Action<string>)> commandQ = new ConcurrentQueue<(string, Commands, Action<string>)>();

        #endregion


        #region State Manager

        Thread stateThread;
        AutoResetEvent stateSignal = new AutoResetEvent(false);

        Stopwatch resetStopwatch = new Stopwatch();
        long MillisecondsSinceLastReset => resetStopwatch.ElapsedMilliseconds;

        // state manager
        protected virtual void StateLoop()
        {
            stoppedSignal.Reset();
            int timeout = Math.Max(ResponseTimeout, SerialDevice.MillisecondsBetweenMessages);  // minimum time between commands
            int idleSnooze = Math.Max(0, IdleTimeout - timeout);    // extra time to wait when nothing pressing to do
            bool signalReceived = false;
            try
            {
                while (!Stopping)
                {
                    if (!SerialDevice.Disconnected && SerialDevice.Idle)
                    {
                        if (!awaitingResponse)
                        {
                            // a response was received
                            priorCommand = commandCode;

                            if (Units == PressureUnits.Unknown ||
                                    priorCommand == Commands.SetPressureUnitsTorr ||
                                    priorCommand == Commands.SetPressureUnitsmBar ||
                                    priorCommand == Commands.SetPressureUnitsPascal)
                                setCommand(Commands.ReadPressureUnits);
                            else if (Units != TargetUnits)
                                setCommand(PressureUnitsCommand(TargetUnits));
                            //
                            // Because it takes longer than one commmand cycle for the state change to take effect,
                            // there's no point in checking the state immediately. If it *does* need to be checked,
                            // (it shouldn't), the device can request it later.
                            //
                            //else if (priorCommand == Commands.SetEmissionOn || priorCommand == Commands.SetEmissionOff)
                            //    setCommand(Commands.ReadEmission, userLabel);
                            else if (commandQ.TryDequeue(out (string label, Commands cmd, Action<string> response) t))
                            {
                                userLabel = t.label;
                                returnResponse = t.response;
                                setCommand(t.cmd, userLabel);
                            }
                            else // idling
                            {
                                if (LogEverything)
                                {
                                    Log.Record($"Idling; snooze {idleSnooze} ms");
                                }
                                Thread.Sleep(idleSnooze);   // a more stately command pace
                                setCommand(Commands.ReadPressureDump);
                            }
                        }

                        if (LogEverything || LogCommands)
                        {
                            Log.Record($"Sending Command: {commandString.TrimEnd()}");
                        }
                        Command(commandString);
                        awaitingResponse = true;
                    }

                    if (LogEverything)
                    {
                        Log.Record($"Waiting {timeout} ms before selecting the next command.");
                    }
                    signalReceived = stateSignal.WaitOne(timeout);

                    if (MillisecondsSinceLastReasonableResponse > 15000)
                    {
                        Notice.Send($"{Name} is unresponsive.", Notice.Type.Tell);
                        signalReceived = stateSignal.WaitOne(5000);     // wait an arbitrary 5 seconds before retrying
                    }
                }
            }
            catch (Exception e)
            {
                if (LogEverything)
                    Log.Record("Exception in ManageState(): " + e.ToString());
                else
                    Notice.Send(e.ToString());
            }
            stoppedSignal.Set();
        }

        #endregion

        #region Controller commands

        void setCommand(Commands code)
        {
            commandCode = code;
            commandString = formatCommand("");
        }

        void setCommand(Commands code, string userLabel = null)
        {
            commandCode = code;
            commandString = formatCommand(userLabel == null ? "" : $"U{userLabel}");
        }

        /// <summary>
        /// userLabelField must be empty or be a valid user label prepended with "U"
        /// </summary>
        /// <returns></returns>
        string formatCommand(string userLabelField) => 
            $"#{Address}{(int)commandCode:X2}{userLabelField}{TerminationChar}";

        #endregion

        #region Controller responses

        Stopwatch responseStopwatch = new Stopwatch();
        long MillisecondsSinceLastReasonableResponse => responseStopwatch.ElapsedMilliseconds;

        public object ResponseQLocker = new object();
        public object ReportLocker = new object();

        public string Report
        {
            get { return report; }
            set
            {                
                report = string.IsNullOrEmpty(value) ? "" : value.TrimEnd();
                lock (ReportLocker)
                    awaitingResponse = !InterpretReport();
                StateChanged?.Invoke();         // if nothing else, the Report is changed
            }
        }
        string report = "";

        /// <summary>
        /// A communications patch for an apparently defective XGS-600, 
        /// which seems to hold a buffer of responses, so they
        /// become de-synchronized with the commands that produced them.
        /// E.g., The response to Command x-3 may be received only after 
        /// Command x is sent to the gauge.
        /// </summary>
        int tries = 0;
        public bool InterpretReport()
        {
            try
            {
                tries++;

                string response = Report;

                // A communications patch for an apparently defective XGS-600... 
                if (commandCode != Commands.ReadPressureDump && tries <= 0 /* patch disabled */)
                {
                    // assume this try is invalid
                    if (LogEverything || LogResponses)
                    {
                        Log.Record($"Ignored Response (try {tries}): {response}");
                        Log.WriteLine();
                    }
                    return false;
                }

                if (LogEverything || LogResponses)
                    Log.Record($"Received Response: {response}");

                if (response == InvalidCommand)
                {
                    Log.Record($"Invalid Command: {commandCode} {commandString.TrimEnd()}");
                    Log.WriteLine();
                    return false;
                }

                response = response.TrimStart(ResponseStartChar);

                bool responseIsReasonable = false;
                switch (commandCode)
                {
                    case Commands.ReadEmission:
                        // valid responses are 00 or 01
                        responseIsReasonable = response == "00" || response == "01";
                        if (responseIsReasonable)
                        {
                            returnResponse?.Invoke(response);
                            userLabel = default;
                            returnResponse = default;
                        }
                        break;
                    case Commands.ReadPressureDump:
                        string[] pressures = response.Split(',');
                        if (pressures.Length != Gauges.Count)
                        {
                            if (LogEverything)
                                Log.Record($"Gauges:Pressures mismatch in XGS-600.cs ({Gauges.Count}:{pressures.Length})");
                        }
                        else
                        {
                            int i = 0;
                            double[] data = new double[pressures.Length];
                            try
                            {
                                bool invalidData = false;
                                Gauges?.ForEach(gauge =>
                                {
                                    if (gauge != null)
                                    {
                                        // a rudimentary range sanity check for system pressures (Torr)
                                        double d;
                                        if (pressures[i] == "---------")
                                            d = 0;      // gauge is on but not ready
                                        else
                                            d = double.Parse(pressures[i]);
                                        if (d >= 0 && d <= 3000)     // a value of 0 is meaningful
                                            data[i] = d;
                                        else
                                            invalidData = true;
                                    }
                                    i++;
                                });

                                responseIsReasonable = !invalidData;
                                if (responseIsReasonable)
                                {
                                    i = 0;
                                    Gauges?.ForEach(gauge =>
                                    {
                                        gauge?.Update(data[i]);
                                        i++;
                                    });
                                   }
                            }
                            catch { }
                        }
                        break;
                    case Commands.ReadPressureUnits:
                        // valid responses are PressureUnits.Torr, .mBar, and .Pascal.
                        responseIsReasonable = response == "00" || response == "01" || response == "02";
                        if (responseIsReasonable)
                            Units = (PressureUnits)int.Parse(response);
                        break;
                    default:
                        responseIsReasonable = (response == "");
                        // Empty response is often valid for commands where no data is requested
                        break;
                }

                if (responseIsReasonable)
                {
                    if (LogEverything || LogResponses)
                    {
                        Log.Record($"Accepted response (try {tries}): {response}");
                        Log.WriteLine();
                    }
                    tries = 0;              // reset the counter
                    responseStopwatch.Restart();
                }
                else
                {
                    if (LogEverything || LogResponses)
                    {
                        Log.Record($"(Unreasonable response)");
                        Log.WriteLine();
                    }
                }
                return responseIsReasonable;
            }
            catch (Exception e)
            {
                if (LogEverything || LogResponses)
                {
                    Log.Record(e.ToString());
                    Log.WriteLine();
                }
                return false;
            }
        }

        #endregion

        #region Communications management

        Thread responseThread;
        AutoResetEvent responseSignal = new AutoResetEvent(false);
        ConcurrentQueue<string> responseQ = new ConcurrentQueue<string>();
        protected virtual void ProcessResponses()
        {
            string response;
            try
            {
                bool responseReceived = false;
                while (!Stopping)
                {
                    if (responseReceived)
                    {
                        lock (ResponseQLocker) responseQ.TryDequeue(out response);
                        Report = response;        // this assignment does stuff
                    }
                    responseReceived = responseSignal.WaitOne(ResponseTimeout);
                }
            }
            catch { }
        }

        // this runs in a SerialDevice thread
        void GetResponse(string s)
        {
            lock (ResponseQLocker) responseQ.Enqueue(s);
            responseSignal.Set();
        }

        #endregion

		protected void Wait() => Thread.Sleep(35);


    }
}
