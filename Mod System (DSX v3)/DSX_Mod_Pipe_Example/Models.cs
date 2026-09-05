using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace DSX.ModSdk
{
    public sealed class Packet
    {
        [JsonProperty("Instructions")]
        public Instruction[] Instructions { get; set; } = Array.Empty<Instruction>();
    }

    public sealed class Instruction
    {
        [JsonProperty("Type")]
        public InstructionType Type { get; set; }

        [JsonProperty("Parameters")]
        public object[] Parameters { get; set; } = Array.Empty<object>();
    }

    public sealed class ServerResponse
    {
        public string Status { get; set; }
        public string TimeReceived { get; set; }

        [JsonProperty("isControllerConnected")]
        public bool IsControllerConnected { get; set; }

        public int BatteryLevel { get; set; }
        public List<Device> Devices { get; set; } = new List<Device>();
    }

    public sealed class Device
    {
        public int Index { get; set; }
        public string MacAddress { get; set; }
        public string DeviceType { get; set; }
        public string ConnectionType { get; set; }
        public int BatteryLevel { get; set; }

        [JsonProperty("IsSupportAT")]
        public bool IsSupportAdaptiveTriggers { get; set; }

        public bool IsSupportLightBar { get; set; }
        public bool IsSupportPlayerLED { get; set; }
        public bool IsSupportLegacyPlayerLED { get; set; }
        public bool IsSupportMicLED { get; set; }
    }

    public enum InstructionType
    {
        GetDSXStatus = 0,
        TriggerUpdate = 1,
        RGBUpdate = 2,
        PlayerLED = 3,
        TriggerThreshold = 4,
        MicLED = 5,
        PlayerLEDNewRevision = 6,
        ResetToUserSettings = 7
    }

    public enum Trigger
    {
        Invalid = 0,
        Left = 1,
        Right = 2
    }

    public enum TriggerMode
    {
        Normal = 0,
        GameCube = 1,
        VerySoft = 2,
        Soft = 3,
        Hard = 4,
        VeryHard = 5,
        Hardest = 6,
        Rigid = 7,
        VibrateTrigger = 8,
        Choppy = 9,
        Medium = 10,
        VibrateTriggerPulse = 11,
        CustomTriggerValue = 12,
        Resistance = 13,
        Bow = 14,
        Galloping = 15,
        SemiAutomaticGun = 16,
        AutomaticGun = 17,
        Machine = 18,
        VIBRATE_TRIGGER_10Hz = 19,
        OFF = 20,
        FEEDBACK = 21,
        WEAPON = 22,
        VIBRATION = 23,
        SLOPE_FEEDBACK = 24,
        MULTIPLE_POSITION_FEEDBACK = 25,
        MULTIPLE_POSITION_VIBRATION = 26
    }

    public enum CustomTriggerValueMode
    {
        OFF = 0,
        Rigid = 1,
        RigidA = 2,
        RigidB = 3,
        RigidAB = 4,
        Pulse = 5,
        PulseA = 6,
        PulseB = 7,
        PulseAB = 8,
        VibrateResistance = 9,
        VibrateResistanceA = 10,
        VibrateResistanceB = 11,
        VibrateResistanceAB = 12,
        VibratePulse = 13,
        VibratePulseA = 14,
        VibratePulseB = 15,
        VibratePulseAB = 16
    }

    public enum PlayerLEDMode
    {
        One = 0,
        Two = 1,
        Three = 2,
        Four = 3,
        Five = 4,
        AllOff = 5
    }

    public enum MicLEDMode
    {
        On = 0,
        Pulse = 1,
        Off = 2
    }
}
