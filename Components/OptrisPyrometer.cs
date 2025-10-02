using HACS.Core;
using Newtonsoft.Json;
using System;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Text;
using System.Threading;
using Utilities;


namespace HACS.Components
{
    /// <summary>
    /// Optris CTLaser 
    /// Model: 3MH2-CF4-CB3
    /// Head-Code: FPBF 0200 0000 007D G2CS
    /// Range: 200-1500
    /// Optics: CF4 (1.5 mm spot @ 450 mm, 300:1)
    /// laser aiming light
    /// Interface: RS-232 @ 115.2 kBd
    ///     Data bits = 8, Parity = None, Stop bits = 1, Flow Control = Off
    /// </summary>
    public class OptrisPyrometer : Pyrometer
    {
        #region HacsComponent Implementation

        [HacsInitialize]
        protected virtual void Initialize()
        {
            Controller.ResponseProcessor = GetResponse;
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

        [HacsStop]
        protected virtual void Stop()
        {
            Stopping = true;
            responseSignal.Set();
            stateSignal.Set();
            stoppedSignal.WaitOne();
        }

        ManualResetEvent stoppedSignal = new ManualResetEvent(true);
        public bool Stopped => stoppedSignal.WaitOne(0);
        protected bool Stopping { get; set; }

        #endregion HacsComponent Implementation


        #region Configuration properties

        [JsonProperty]
        public Controller Controller { get; set; }

        [JsonProperty("State")]
        public TargetState Target { get; set; }

        [JsonProperty("Configuration")]
        public DeviceState Device { get; set; }

        #endregion Configuration properties


        #region Physical device constants

        static string OffValue = "\x00";
        static string OnValue = "\x01";

        // constant commands
        static string getTemperatureCommand = "\x01";
        static string getHeadTemperatureCommand = "\x02";
        static string getBoxTemperatureCommand = "\x03";
        static string getEmissivityCommand = "\x04";
        static string getTransmissionCommand = "\x05";
        //static string getLaserStateCommand = "\x25";

        static string setEmissivityCommand = "\x84";
        static string setTransmissionCommand = "\x85";

        static string setLaserOnCommand = AppendChecksum("\xA5" + OnValue);
        static string setLaserOffCommand = AppendChecksum("\xA5" + OffValue);

        #endregion Physical device constants


        #region Class interface properties - Check the device state using these properties and methods
        //
        // These properties expose the state of the physical
        // device to the class user.
        //
        public override bool Ready => !Controller.Disconnected;
        public override double TemperatureRangeMinimum => Device.TemperatureRangeMinimum;
        public override double TemperatureRangeMaximum => Device.TemperatureRangeMaximum;
        public override bool OverRange => Temperature >= TemperatureRangeMaximum;
        public override bool UnderRange => Temperature <= TemperatureRangeMinimum;
        public override bool IsOn => Device.LaserOn;
        public double Emissivity => Device.Emissivity;
        public double Transmission => Device.Transmission;
        public double HeadTemperature => Device.HeadTemperature;
        public double BoxTemperature => Device.BoxTemperature;


        #endregion Class interface properties - Check the device state using these properties and methods


        #region Class interface methods -- Control the device using these functions
        //
        // These methods expose the functionality of the physical
        // device to the class user.
        //

        /// <summary>
        /// Turns the aiming laser on.
        /// </summary>
        /// <returns>True if it wasn't already on.</returns>
        public override bool TurnOn()
        {
            if (IsOn) return false;
            Target.LaserOn = true;
            hurry = true;
            return true;
        }

        /// <summary>
        /// Turns the aiming laser off.
        /// </summary>
        /// <returns>True if it wasn't already off.</returns>
        public override bool TurnOff()
        {
            if (!IsOn) return false;
            Target.LaserOn = false;
            hurry = true;
            return true;
        }

        /// <summary>
        /// Turns the aiming laser on or off according to the parameter.
        /// </summary>
        /// <param name="on">true => on, false => off</param>
        public override bool TurnOnOff(bool on)
        {
            if (on) return TurnOn();
            return TurnOff();
        }

        /// <summary>
        /// What to do with the aiming laser when this instance is Stopped.
        /// </summary>
        [JsonProperty]
        public override StopActions StopAction { get; set; } = StopActions.TurnOff;


        public override string ToString()
        {
            var sb = new StringBuilder($"{Name}:");
            sb.Append($" {(UnderRange ? "<" : OverRange ? ">" : "")}{Temperature:0.0} {UnitSymbol}");
            sb.Append($", {(IsOn ? "Laser On" : "Laser Off")}");

            var sb2 = new StringBuilder();
            sb2.Append($"\r\nHead temperature: {HeadTemperature:0} °C");
            sb2.Append($"\r\nBox temperature: {BoxTemperature:0} °C");
            sb2.Append($"\r\nTemperature range: {TemperatureRangeMinimum:0}..{TemperatureRangeMaximum:0} °C");
            sb2.Append($"\r\nEmissivity: {Emissivity:0.000}");
            sb2.Append($"\r\nTransmission: {Transmission:0.000}");
//            sb2.Append($"\r\nAperture: {MillimetersAperture:0} mm");
//            sb2.Append($"\r\nFocal length: {MillimetersFocalLength:0} mm");
//            sb2.Append($"\r\nMinimum field diameter: {MillimetersFieldDiameterMinimum:0.00} mm");
//            sb2.Append($"\r\nMeasuring distance: {MillimetersMeasuringDistance:0} mm");
//            sb2.Append($"\r\nMeasuring field diameter: {MeasuringFieldDiameter:0.00} mm");

            return sb.Append(Utility.IndentLines(sb2.ToString())).ToString();
        }

        #endregion Class interface methods


        #region State Manager

        Thread stateThread;
        AutoResetEvent stateSignal = new AutoResetEvent(false);

        string command = "";
        /// <summary>
        /// No valid response has been received for the last issued command
        /// </summary>
        bool awaitingResponse = false;
        bool hurry
        {
            get { return _hurry; }
            set 
            {
                if (_hurry == value) return;
                _hurry = value;
                if (value && !awaitingResponse)
                    stateSignal.Set();      // release the stateLoop Wait() if a response has already been received
            }

        }
        bool _hurry = false;

        // state manager loop
        protected virtual void StateLoop()
        {
            stoppedSignal.Reset();
            try
            {
                while (!Stopping)
                {
                    if (!Controller.SerialDevice.Disconnected && Controller.SerialDevice.Idle)
                    {
                        #region determine what to do

                        string command = this.command;
                        bool somethingToDo = true;      // assume there is

                        // A response should never arrive between this temporary
                        // hurry = false assignment and the "official" one below.
                        _hurry = false;

                        if (Emissivity != Target.Emissivity)
                            command = SetKValueCommand(setEmissivityCommand, Target.Emissivity);
                        else if (Transmission != Target.Transmission)
                            command = SetKValueCommand(setTransmissionCommand, Target.Transmission);
                        else if (IsOn && !Target.LaserOn)
                            command = setLaserOffCommand;
                        else if (!IsOn && Target.LaserOn)
                            command = setLaserOnCommand;
                        else                // idling commands
                        {
                            somethingToDo = false;
                            if (this.command == getTemperatureCommand)
                                command = getHeadTemperatureCommand;
                            else if (this.command == getHeadTemperatureCommand)
                                command = getBoxTemperatureCommand;
                            else
                                command = getTemperatureCommand;
                        }

                        // This assignment is "|=" instead of simply "=" in case 
                        // hurry was set by a state-change request after that condition 
                        // was checked above.
                        _hurry |= somethingToDo;

                        // command never changes until a valid response to 
                        // the prior one is received.
                        if (!awaitingResponse)
                            this.command = command;

                        #endregion determine what to do

                        Controller.Command(this.command);
                        awaitingResponse = true;
                    }

                    // WaitOne() terminates iff
                    // 1. a Stop() occurs (HACS shutting down)
                    // 2. a response was received and analyzed, and 
                    //      2a. hurry is true, or
                    //      2b. the response was invalid (awaitingResponse is still true)
                    // 3. hurry was changed to true after a response has already been decoded
                    // 4. the timeout occurs
                    stateSignal.WaitOne(Controller.IdleTimeout);
                }
            }
            catch (Exception e)
            {
                if (Controller.LogEverything)
                    Controller.Log.Record($"{Name}: Exception in Pyrometer.StateLoop(): " + e.ToString());
                else
                    Notice.Send(e.ToString());
            }
            stoppedSignal.Set();
        }


        [JsonObject(MemberSerialization.OptIn)]
        public class TargetState
        {

            [JsonProperty]
            public bool LaserOn
            {
                get 
                {
                    if (_LaserOn && laserTimer.ElapsedMilliseconds > 115000) // nearly 2 minutes
                        _LaserOn = false;
                    return _LaserOn; 
                }
                set 
                {
                    if (_LaserOn = value)   // NOTE: assignment, not comparison.
                        laserTimer.Restart();
                }
            }
            bool _LaserOn;
            Stopwatch laserTimer = new Stopwatch();

            [JsonProperty]
            public double Emissivity { get; set; }
            [JsonProperty]
            public double Transmission { get; set; }
        }


        [JsonObject(MemberSerialization.OptIn)]
        public class DeviceState
        {
            // Configuration inputs -- must be provided by class user
            [JsonProperty]
            public double TemperatureRangeMinimum { get; set; } = 200;
            [JsonProperty]
            public double TemperatureRangeMaximum { get; set; } = 1500;

            // variables
            public double HeadTemperature { get; set; } = -1;
            public double BoxTemperature { get; set; } = -1;

            // settable parameters
            public double Emissivity { get; set; } = -1;
            public double Transmission { get; set; } = -1;
            public bool LaserOn { get; set; } = false;
        }

        #endregion State manager


        #region Controller commands

        // variable commands
        static string SetKValueCommand(string commandCode, double value)
        {
            var v = (int)(value * 1000);
            return AppendChecksum($"{commandCode}{Utility.MSB(v)}{Utility.LSB(v)}");
        }
        static string AppendChecksum(string setCommand)
        {
            int checksum = 0;
            for (int i = 0; i < setCommand.Length; i++)
                checksum ^= setCommand[i];
            return setCommand + (char)checksum;
        }

        #endregion


        #region Controller responses

        double DecodeTemperature(int encodedValue) => (encodedValue - 1000) / 10.0;
        double DecodeKValue(int encodedValue) => encodedValue / 1000.0;


        public string Response
        {
            get { return _Response; }
            set
            {
                bool invalidResponse;
                lock (Response)
                {
                    _Response = value;
                    awaitingResponse = invalidResponse = !DecodeResponse();
                    if (invalidResponse || hurry) 
                        stateSignal.Set();
                }

                if (invalidResponse && Controller.LogEverything)
                    Controller.Log.Record("Couldn't interpret Report");
                StateChanged?.Invoke();         // if nothing else, _Response changed
            }
        }
        string _Response = "";

        public bool DecodeResponse()
        {
            try
            {
                string response = Response;

                int n = response[0];
                if (response.Length > 1)
                    n = n * 256 + response[1];

                char c = command[0];
                if (c == getTemperatureCommand[0])
                {
                    var t = DecodeTemperature(n);
                    if (Controller.LogEverything)
                        Controller.Log.Record($"{Name} Temperature received: {t:0}");
                    Update(t);
                }
                else if (c == getHeadTemperatureCommand[0])
                {
                    var t = DecodeTemperature(n);
                    if (Controller.LogEverything)
                        Controller.Log.Record($"{Name} Head temperature received: {t:0}");
                    Device.HeadTemperature = t;
                }
                else if (c == getBoxTemperatureCommand[0])
                {
                    var t = DecodeTemperature(n);
                    if (Controller.LogEverything)
                        Controller.Log.Record($"{Name} Box temperature received: {t:0}");
                    Device.BoxTemperature = t;
                }
                else if (c == getEmissivityCommand[0])
                {
                    var t = DecodeKValue(n);
                    if (Controller.LogEverything)
                        Controller.Log.Record($"{Name} Emissivity setting received: {t:0.000}");
                    Device.Emissivity = t;
                }
                else if (c == getTransmissionCommand[0])
                {
                    var t = DecodeKValue(n);
                    if (Controller.LogEverything)
                        Controller.Log.Record($"{Name} Transmission setting received: {t:0.000}");
                    Device.Transmission = t;
                }
                else if (c == setEmissivityCommand[0])
                {
                    var t = DecodeKValue(n);
                    var t2 = DecodeKValue(256 * command[1] + command[2]);
                    if (t != t2)
                        Controller.Log.Record($"{Name} Emissivity setting failed! is: {t:0.000}, should be: {t2:0.000}");
                    else if (Controller.LogEverything)
                        Controller.Log.Record($"{Name} Emissivity setting succeeded: {t:0.000}");
                    Device.Emissivity = t;
                }
                else if (c == setTransmissionCommand[0])
                {
                    var t = DecodeKValue(n);
                    var t2 = DecodeKValue(256 * command[1] + command[2]);
                    if (t != t2)
                        Controller.Log.Record($"{Name} Transmission setting failed! is: {t:0.000}, should be: {t2:0.000}");
                    else if (Controller.LogEverything)
                        Controller.Log.Record($"{Name} Transmission setting succeeded: {t:0.000}");
                    Device.Transmission = t;
                }
                else if (c == setLaserOnCommand[0]) // also true for setLaserOff
                {
                    if (n != command[1])
                        Controller.Log.Record($"{Name} Laser {(command[1] == 1 ? "On" : "Off")} command failed!");
                    else if (Controller.LogEverything)
                        Controller.Log.Record($"{Name} Laser {(command[1] == 1 ? "On" : "Off")} command succeeded.");
                    Device.LaserOn = n == 1;
                }
                else if (Controller.LogEverything)
                    Controller.Log.Record($"{Name} Unrecognized Response");

                //if (Controller.LogEverything)
                //  Controller.Log.Record($"{Name} Response successfully decoded");
                return true;
            }
            catch (Exception e)
            {
                if (Controller.LogEverything)
                    Controller.Log.Record(e.ToString());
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
                        lock (responseQ) responseQ.TryDequeue(out response);
                        Response = response;        // this assignment does stuff
                    }
                    responseReceived = responseSignal.WaitOne(Controller.ResponseTimeout);
                }
            }
            catch { }
        }

        // this runs in a SerialDevice thread
        void GetResponse(string s)
        {
            lock (responseQ) responseQ.Enqueue(s);
            responseSignal.Set();
        }

        #endregion

    }
}
