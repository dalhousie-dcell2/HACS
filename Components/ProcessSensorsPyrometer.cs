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
    /// Process Sensors Corporation
    /// Model: PSC-SR54N
    /// Range: 800-2500 C => 4-20 mA (Quotient)
    /// Optics: 0.9 diameter spot size @ 250 mm focal length
    /// laser aiming light
    /// Interface: RS-485 @ 19.2 kBd @ Adr: 1
    /// </summary>
    public class ProcessSensorsPyrometer : Pyrometer
    {
        #region HacsComponent Implementation

        [HacsInitialize]
        protected virtual void Initialize()
        {
            Controller.ResponseProcessor = GetResponse;
            initializeCommands();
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

        [JsonProperty, DefaultValue(0x01)]
        public byte Address { get; set; } = 0x01;

        [JsonProperty("State")]
        public TargetState Target { get; set; }

        [JsonProperty("Configuration")]
        public DeviceState Device { get; set; }

        #endregion Configuration properties


        #region Physical device constants
        public enum MessageTypes
        {
            ReadBit = 0x01,
            ReadRegister = 0x03,
            WriteBit = 0x05,
            WriteRegister = 0x06,
            WriteRegisters = 0x10,          // 16 decimal
            ReadParameterLimits = 0x68      // 104 decimal
        }

        ////////////////////////////////////////////////////////////////////
        // [R] = read only
        // [R/W] = read/write
        // [R/S] = read/store (write takes effect after Reset)
        // [min/max] = supports ReadParameterLimits command
        public enum Registers
        {
            HardwareStatus = 0x0000,                // [R]
            ItemNumber = 0x0002,                    // [R] stored as value - 3000000000
            SerialNumber = 0x0004,                  // [R]
            Name = 0x0006,                          // [R] 8 bytes = "DSR 54N "
            InternalTemperature = 0x0016,           // [R] stored as (degC + 273.15)*16
            BaudRateAndAddress = 0x0018,            // [R/S][min/max]
            FocalLength = 0x0019,                   // [R] stored as millimeters
            MinimumSpotSize = 0x001a,               // [R] stored as millimeters * 100
            Status = 0x0100,                        // [R]
            StatusAndTemperature = 0x0100,          // [R]
            Temperature = 0x0101,                   // [R] stored as (degC + 273.15)*16
            Emissivity = 0x0102,                    // [R/W][min/max] stored as (emissivity * 1000)
            ResponseTime = 0x0103,                  // [R/W][min/max] stored as a TimeCodes code
            DeletionMode = 0x0104,                  // [R/W][min/max] stored as a DeletionModes code

            PossiblyTransmission = 0x0105,          // [R/W] value 0x03E8 == 1000 = 100% * 10?   // TODO is this right?

            OneColorTemperature = 0x0108,           // [R][min/max] stored as (degC + 273.15)*16
            TwoColorTemperature = 0x0109,           // [R][min/max] stored as (degC + 273.15)*16
            FlameTemperature = 0x010a,              // [R][min/max] stored as (degC + 273.15)*16
            EmissivityRatio = 0x010b,               // [R/W][min/max] stored as (value * 1000)
            Attenuation = 0x010c,                   // [R][min/max] tau-factor, 
            MinimumIntensity = 0x010d,              // [R/W] min permitted tau
            OpticsDeterminationWarning = 0x010e,    // [R/W][min/max] min tau
            OpticalThickness = 0x0110,              // [R][min/max]      // TODO what is this? Is it aperture, stored as mm * 10?

            PossiblyAperture = 0x0113,              // [R] value 0x03E8 == 1000 (10 mm * 100_?

            TemperatureRangeMinimum = 0x0115,       // [R]
            TemperatureRangeMaximum = 0x0116,       // [R]
            TemperatureSubRangeMinimum = 0x0117,    // [R/W]
            TemperatureSubRangeMaximum = 0x0118,    // [R/W]
            ModeAnalaogOutput = 0x0119,             // [R/W][min/max]
            Reset = 0x0B00,                         // [W]
            Laser = 0x0b01,                         // [R/W]
            Delete = 0x0b02                         // [R/W]
        }

        public enum ErrorCodes
        {
            IllegalFunction = 0x01,
            InvalidRegister = 0x02,
            WrongDataLength = 0x03,
            DeviceBusy = 0x05,
            DataOutOfRange = 0x13
        }

        UInt16 OnValue = 0xFF00;
        UInt16 OffValue = 0x0000;

        ////////////////////////////////////////////////////////////////////
        // Baud rate / address decoding
        //
        //    Byte1 bits: M000 0BBB
        //      M: 0 = RTU, 1 = ASCII comms     RTU comms
        //      BBB: 0 = 9600, 1 = 19200, 2 = 38400, 3 = 57600, 4 = 115200
        //    Byte0 = Device RS-485 Address
        //
        ////////////////////////////////////////////////////////////////////

        public enum TimeCodes
        {
            Unknown = -1,
            Minimum = 0,
            _1μs = 1,
            _2μs = 2,
            _5μs = 3,
            _10μs = 4,
            _20μs = 5,
            _50μs = 6,
            _100μs = 7,
            _200μs = 8,
            _500μs = 9,
            _1ms = 10,
            _2ms = 11,
            _5ms = 12,
            _10ms = 13,
            _20ms = 14,
            _50ms = 15,
            _100ms = 16,
            _200ms = 17,
            _500ms = 18,
            _1s = 19,
            _2s = 20,
            _5s = 21,
            _10s = 22,
            _20s = 23,
            _50s = 24,
            _100s = 25
        }

        public enum AnalogOutputModes
        {
            Off = 0,
            ZeroTo_20Milliamps = 1,
            FourTo_20Milliamps = 2
        }


        ////////////////////////////////////////////////////////////////////
        // Hardware status byte decoding:
        //     hardware features    0x0101 0xa003
        // =====================    ====== ======
        // (MSB) Byte3 AB00 0000	  0000   0001
        //       Byte2 00RC VDPL	  0000   0001
        //       Byte1 0000 0000	  1010   0000
        // (LSB) Byte0 0000 0000	  0000   0011
        //
        // device feature if bit = 1:                       indication
        // ===============================================  ===========================
        //  A: fiber optic                                  no fiber optic
        //  B: adjustable focus optics                      fixed optics
        //  R: controller module                            no controller module
        //  C: GoldCap / battery driven real time clock     no real time clock
        //  V: video module                                 no video module
        //  D: view finder                                  no view finder
        //  P: switchable LED targeting light               no LED light
        //  L: switchable laser targeting light             switchable laser targeting light is present
        //
        //  NOTE: there is unexpected data in bytes 1 and 0
        ////////////////////////////////////////////////////////////////////


        #endregion Physical device constants


        #region Class interface properties - Check the device state using these properties and methods
        //
        // These properties expose the state of the physical
        // device to the class user.
        //
        public override bool Ready => !Controller.Disconnected;

        // The Device.StatusByte is interpreted as follows:
        //   msb to lsb:  GOUL XTTT
        //   status condition if the corresponding bit is 1:	
        //     G: ready
        //     O: temperature is overrange
        //     U: temperature is underrange
        //     L: laser is on
        //     X: external deletion input is active
        //     TTT: The temperature stored in register 0101	ratio
        //          and provided as the analog output.
        //          0 = 1-channel, 1 = ratio, 2 = flame, 	
        //          ...?..., 7 = 10/12 mA test current
        // For now, only the O, U, and L bits are interpreted here.
        public override bool OverRange => (Device.StatusByte & 0x40) != 0;
        public override bool UnderRange => (Device.StatusByte & 0x20) != 0;
        public override bool IsOn => (Device.StatusByte & 0x10) != 0;
        public override double TemperatureRangeMinimum => Device.TemperatureRangeMinimum;
        public override double TemperatureRangeMaximum => Device.TemperatureRangeMaximum;
        public double Emissivity => Device.Emissivity;
        public double RatioCorrection => Device.RatioCorrection;
        public double Transmission => Device.Transmission;
        public TimeCodes ResponseTime => Device.ResponseTime;
        public double MillimetersFocalLength => Device.MillimetersFocalLength;
        public double MillimetersFieldDiameterMinimum => Device.MillimetersFieldDiameterMinimum;
        public double MillimetersAperture => Device.MillimetersAperture;
        public double MillimetersMeasuringDistance => Device.MillimetersMeasuringDistance;
        public double MeasuringFieldDiameter => Device.MeasuringFieldDiameter;
        public double InternalTemperature => Device.InternalTemperature;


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
            sb2.Append($"\r\n{Utility.byte_string(Response)}");
            sb2.Append($"\r\nInternal temperature: {InternalTemperature:0}");
            sb2.Append($"\r\nTemperature range: {TemperatureRangeMinimum:0}..{TemperatureRangeMaximum:0} °C");
            sb2.Append($"\r\nEmissivity: {Emissivity:0.000}");
            sb2.Append($"\r\nEmissivity ratio correction: {RatioCorrection:0.000}");
            sb2.Append($"\r\nTransmission: {Transmission:0.000}");
            sb2.Append($"\r\nResponse time: {ResponseTime}");
            sb2.Append($"\r\nAperture: {MillimetersAperture:0} mm");
            sb2.Append($"\r\nFocal length: {MillimetersFocalLength:0} mm");
            sb2.Append($"\r\nMinimum field diameter: {MillimetersFieldDiameterMinimum:0.00} mm");
            sb2.Append($"\r\nMeasuring distance: {MillimetersMeasuringDistance:0} mm");
            sb2.Append($"\r\nMeasuring field diameter: {MeasuringFieldDiameter:0.00} mm");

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
                bool deviceStateValid = false;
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
                        if (!deviceStateValid)
                        {
                            // value < 0 => invalid
                            if (TemperatureRangeMinimum < 0 || TemperatureRangeMaximum < 0)
                                command = getTemperatureRangesCommand;
                            else if (MillimetersFocalLength < 0)
                                command = getFocalLengthCommand;
                            else if (MillimetersFieldDiameterMinimum < 0)
                                command = getFieldDiameterMinimumCommand;
                            else if (MillimetersAperture < 0)
                                command = getApertureCommand;
                            else if (Emissivity < 0)
                                command = getEmissivityCommand;
                            else if (RatioCorrection < 0)
                                command = getRatioCorrectionCommand;
                            else if (Transmission < 0)
                                command = getTransmissionCommand;
                            else if (ResponseTime < 0)
                                command = getResponseTimeCommand;
                            else
                                deviceStateValid = true;
                        }
                        if (deviceStateValid)        // it may have just changed
                        {
                            if (Emissivity != Target.Emissivity)
                                command = emissivityCommand;
                            else if (RatioCorrection != Target.RatioCorrection)
                                command = ratioCorrectionCommand;
                            else if (Transmission != Target.Transmission)
                                command = transmissionCommand;
                            else if (ResponseTime != Target.ResponseTime)
                                command = responseTimeCommand;
                            else if (IsOn != Target.LaserOn)
                                command = laserCommand;
                            else                // idling commands
                            {
                                somethingToDo = false;
                                if (this.command == checkStatusCommand)
                                    command = getInternalTemperatureCommand;
                                else
                                    command = checkStatusCommand;
                            }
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
            public double RatioCorrection { get; set; }
            [JsonProperty]
            public double Transmission { get; set; }
            [JsonProperty]
            public TimeCodes ResponseTime { get; set; }
        }


        [JsonObject(MemberSerialization.OptIn)]
        public class DeviceState
        {
            // Configuration input -- must be provided by class user
            [JsonProperty]
            public double MillimetersMeasuringDistance { get; set; } = -1;

            //read-only parameters
            // constants
            public double TemperatureRangeMinimum { get; set; } = -1;
            public double TemperatureRangeMaximum { get; set; } = -1;
            public double MillimetersFocalLength { get; set; } = -1;
            public double MillimetersFieldDiameterMinimum { get; set; } = -1;
            public double MillimetersAperture { get; set; } = -1;
            public double MeasuringFieldDiameter
            {
                get
                {
                    var a = MillimetersFocalLength;
                    var M = MillimetersFieldDiameterMinimum;
                    if (a == 0) return M;
                    var aX = MillimetersMeasuringDistance;
                    var D = MillimetersAperture;
                    if (aX < a) D = -D;
                    return aX / a * (M + D) - D;
                }
            }

            // variable
            public int StatusByte { get; set; } // Temperature status byte (includes laser status)
            public double InternalTemperature { get; set; } = -1;

            // settable parameters
            public double Emissivity { get; set; } = -1;
            public double RatioCorrection { get; set; } = -1;
            public double Transmission { get; set; } = -1;
            public TimeCodes ResponseTime { get; set; } = TimeCodes.Unknown;
        }

        #endregion State manager


        #region Controller commands

        /// <summary>
        /// Construct a message for the Pyrometer.
        /// </summary>
        /// <param name="messageType">Read or Write</param>
        /// <param name="register">First register to read, or register to write</param>
        /// <param name="dataValue">Number of registers to read, or value to write</param>
        /// <returns></returns>
        string encodeCommand(MessageTypes messageType, Registers register, UInt16 dataValue)
        {
            var sb = new StringBuilder();
            sb.Append((char)Address);
            sb.Append((char)messageType);
            sb.Append(Utility.MSBLSB((int)register));    // starting register for Reads
            sb.Append(Utility.MSBLSB((int)dataValue));   // value to write or number of registers to read
            return sb.ToString();
        }

        // Use pre-constructed commands when they are constant
        string checkStatusCommand;
        string laserOnCommand;
        string laserOffCommand;
        string getTemperatureRangesCommand;
        string getFocalLengthCommand;
        string getFieldDiameterMinimumCommand;
        string getApertureCommand;
        string getInternalTemperatureCommand;
        string getEmissivityCommand;
        string getRatioCorrectionCommand;
        string getTransmissionCommand;
        string getResponseTimeCommand;

        /// <summary>
        /// pre-construct constant commands
        /// </summary>
        void initializeCommands()
        {
            checkStatusCommand = encodeCommand(MessageTypes.ReadRegister, Registers.StatusAndTemperature, 2);
            laserOnCommand = encodeCommand(MessageTypes.WriteBit, Registers.Laser, OnValue);
            laserOffCommand = encodeCommand(MessageTypes.WriteBit, Registers.Laser, OffValue);

            getTemperatureRangesCommand = encodeCommand(MessageTypes.ReadRegister, Registers.TemperatureRangeMinimum, 2);
            getFocalLengthCommand = encodeCommand(MessageTypes.ReadRegister, Registers.FocalLength, 1);
            getFieldDiameterMinimumCommand = encodeCommand(MessageTypes.ReadRegister, Registers.MinimumSpotSize, 1);
            getApertureCommand = encodeCommand(MessageTypes.ReadRegister, Registers.OpticalThickness, 1);       // TODO is this correct?
            getInternalTemperatureCommand = encodeCommand(MessageTypes.ReadRegister, Registers.InternalTemperature, 1);

            getEmissivityCommand = encodeCommand(MessageTypes.ReadRegister, Registers.Emissivity, 1);
            getRatioCorrectionCommand = encodeCommand(MessageTypes.ReadRegister, Registers.EmissivityRatio, 1);
            getTransmissionCommand = encodeCommand(MessageTypes.ReadRegister, Registers.PossiblyTransmission, 1);
            getResponseTimeCommand = encodeCommand(MessageTypes.ReadRegister, Registers.ResponseTime, 1);
        }

        /// <summary>
        /// The parameter's read command if the current command is its write command;
        /// otherwise, the parameter's write command.
        /// </summary>
        /// <param name="set">The parameter's write command</param>
        /// <param name="get">The parameter's read command</param>
        /// <returns></returns>
        string setThenGet(string set, string get) => command == set ? get : set;
        string emissivityCommand => setThenGet(
            encodeCommand(MessageTypes.WriteRegister, Registers.Emissivity, (UInt16)(Target.Emissivity * 1000)),
            getEmissivityCommand);
        string ratioCorrectionCommand => setThenGet(
            encodeCommand(MessageTypes.WriteRegister, Registers.EmissivityRatio, (UInt16)Target.RatioCorrection),
            getRatioCorrectionCommand);
        string transmissionCommand => setThenGet(
            encodeCommand(MessageTypes.WriteRegister, Registers.PossiblyTransmission, (UInt16)(Target.Transmission * 1000)),
            getTransmissionCommand);
        string responseTimeCommand => setThenGet(
            encodeCommand(MessageTypes.WriteRegister, Registers.ResponseTime, (UInt16)Target.ResponseTime), 
            getResponseTimeCommand);
        string laserCommand => setThenGet(
            Target.LaserOn ? laserOnCommand : laserOffCommand,
            checkStatusCommand);

        #endregion


        #region Controller responses
        int addressByte => command[0];
        int functionByte => command[1];
        int registerWord => Utility.toInt(command, 2);
        int dataWord => Utility.toInt(command, 4);

        // Pyrometer temperatures are transmitted as sixteenths of kelvins; i.e., 
        // 1 K is sent as 16.
        // This method converts a transmitted value into degrees Celsius.
        double k16ToDegC(int K16) => K16 / 16.0 - 273.15;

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
                // minimum valid response length is 3 (for an error)
                //  [addrByte] [functionByte | 0x80] [byte]
                if (response.Length < 3)
                {
                    if (Controller.LogEverything)
                        Controller.Log.Record($"{Name} Response too short");
                    return false;
                }

                // if command is rejected by pyrometer, the command functionByte is returned with its msb set
                if ((response[1] & 0x80) != 0)
                {
                    if (Controller.LogEverything)
                        Controller.Log.Record($"{Name} Device rejected command: {(ErrorCodes)response[2]}");
                    return false;
                }

                // Minimum valid response length for accepted command is 5
                //   [addrByte] [functionByte] [byteCountByte] [dataWord]
                if (response.Length < 5)
                {
                    if (Controller.LogEverything)
                        Controller.Log.Record($"{Name} Response too short to decode");
                    return false;
                }

                if (response[0] != Address)
                {
                    if (Controller.LogEverything)
                        Controller.Log.Record($"{Name} Response from wrong device (???)");
                    return false;       // response is not from this device (should be impossible)
                }

                // Response to a WriteBit or WriteRegister command should simply echo the command.
                if (response[1] == (byte)MessageTypes.WriteBit || response[1] == (byte)MessageTypes.WriteRegister)
                {
                    var confirmed = response == command;
                    if (Controller.LogEverything)
                        Controller.Log.Record($"{Name} Write command {(confirmed ? "" : "un")}confirmed");
                    return confirmed;
                }

                // Response to Multiple-register write echoes only up to the registerCount (dataWord)
                if (response[1] == (byte)MessageTypes.WriteRegisters)
                {
                    var confirmed = (Utility.toInt(response, 2) == registerWord) && (Utility.toInt(response, 4) == dataWord);
                    if (Controller.LogEverything)
                        Controller.Log.Record($"{Name} Write command {(confirmed ? "" : "un")}confirmed");
                    return confirmed;
                }

                // ReadParameterLimits is not implemented; would need to add min and max values 
                // for each parameter to DeviceState.
                // Command structure is like ReadRegister:
                //    [addressByte] [0x68] [registerWord = start register] [dataWord = nRegisters]
                // Response structure is similar to ReadRegister, but returns four bytes per register
                // instead of two.
                //    [addressByte] [0x68] [byteCountByte] {[minWord_0][maxWord_0]...[minWord_n][maxWord_n]}
                // ReadParameterLimits is only valid for Registers
                if (response[1] == (byte)MessageTypes.ReadParameterLimits)
                {
                    if (Controller.LogEverything)
                        Controller.Log.Record($"{Name} ReadParameterLimits response not implemented");
                    return false;
                }

                // The only remaining supported message type is ReadRegister
                if (response[1] != (byte)MessageTypes.ReadRegister)
                {
                    if (Controller.LogEverything)
                        Controller.Log.Record($"{Name} Message type not supported: {(byte)response[1]:X2}");
                    return false;
                }

                // Read command response should contain 2 data bytes for each register read.
                if (response.Length != 3 + response[2])
                {
                    if (Controller.LogEverything)
                        Controller.Log.Record($"{Name} Incorrect response length: {response.Length} (expected {3 + response[2]})");
                    return false;       // incorrect response length for number of data bytes
                }

                if (response[2] != 2 * dataWord)
                {
                    if (Controller.LogEverything)
                        Controller.Log.Record($"{Name} Unexpected response length: {response[2]} (expected {2 * dataWord})");
                    return false;       // response length doesn't match requested amount of data
                }

                var register = (Registers)registerWord;
                var n = Utility.toInt(response, 3);

                if (register == Registers.Status)
                {
                    // The status is in the first of the two bytes in the register word; the 2nd byte is a counter (ignored)
                    Device.StatusByte = response[3];
                    if (Controller.LogEverything)
                        Controller.Log.Record($"{Name} StatusByte received: {Device.StatusByte:X2}");
                    if (dataWord == 2)      // update the temperature, too
                    {
                        var t = k16ToDegC(Utility.toInt(response, 5));
                        if (Controller.LogEverything)
                            Controller.Log.Record($"{Name} Temperature received: {t:0}");
                        Update(t);
                    }
                }
                else if (register == Registers.Temperature)
                {
                    var t = k16ToDegC(n);
                    if (Controller.LogEverything)
                        Controller.Log.Record($"{Name} Temperature received: {t:0}");
                    Update(t);
                }
                else if (register == Registers.InternalTemperature)
                {
                    var t = k16ToDegC(n);
                    if (Controller.LogEverything)
                        Controller.Log.Record($"{Name} Internal Temperature received: {t:0}");
                    Device.InternalTemperature = t;
                }
                else if (register == Registers.TemperatureRangeMinimum)
                {
                    var t = k16ToDegC(n);
                    if (Controller.LogEverything)
                        Controller.Log.Record($"{Name} Temperature Range Minimum received: {t:0}");
                    Device.TemperatureRangeMinimum = t;
                    if (dataWord == 2)      // update the max, too
                    {
                        t = k16ToDegC(Utility.toInt(response, 5));
                        if (Controller.LogEverything)
                            Controller.Log.Record($"{Name} Temperature Range Maximum received: {t:0}");
                        Device.TemperatureRangeMaximum = t;
                    }
                }
                else if (register == Registers.Emissivity)
                {
                    var d = n / 1000.0;
                    if (Controller.LogEverything)
                        Controller.Log.Record($"{Name} Emissivity received: {d:0.000}");
                    Device.Emissivity = d;
                }
                else if (register == Registers.EmissivityRatio)
                {
                    var d = n / 1000.0;
                    if (Controller.LogEverything)
                        Controller.Log.Record($"{Name} Emissivity ratio received: {d:0.000}");
                    Device.RatioCorrection = d;
                }
                else if (register == Registers.PossiblyTransmission)
                {
                    var d = n / 1000.0;            // TODO confirm this is correct
                    if (Controller.LogEverything)
                        Controller.Log.Record($"{Name} Transmission received: {d:0.000}");
                    Device.Transmission = d;
                }
                else if (register == Registers.ResponseTime)
                {
                    var value = (TimeCodes) n;
                    if (Controller.LogEverything)
                        Controller.Log.Record($"{Name} Response time received: {value}");
                    Device.ResponseTime = value;
                }
                else if (register == Registers.FocalLength)
                {
                    if (Controller.LogEverything)
                        Controller.Log.Record($"{Name} Focal length received: {n:0}");
                    Device.MillimetersFocalLength = n;
                }
                else if (register == Registers.MinimumSpotSize)
                {
                    var d = n / 100.0;
                    if (Controller.LogEverything)
                        Controller.Log.Record($"{Name} Minimum Field Diameter (spot size) received: {d:0.00}");
                    Device.MillimetersFieldDiameterMinimum = d;
                }
                else if (register == Registers.OpticalThickness) // TODO is this right?
                {
                    var d = n / 10.0;
                    if (Controller.LogEverything)
                        Controller.Log.Record($"{Name} Optical Thickness (Aperture?) received: {d:0.0}");
                    Device.MillimetersAperture = d;
                }
                else
                {
                    if (Controller.LogEverything)
                        Controller.Log.Record($"{Name} Unrecognized register");
                    return false;       // unrecognized register
                }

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
