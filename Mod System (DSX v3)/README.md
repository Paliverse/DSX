# DSX Mod System
Mods allow you to send data to DSX via UDP communications to control things like Adaptive Triggers and LEDs connected to DSX.

DSX has two separate public mod transports. They share the same narrow Engine command processor, but they have different framing and security properties.

| Transport | Endpoint | Enable setting | Status |
| --- | --- | --- | --- |
| Authenticated named pipe v1 | `\\.\pipe\DSX.Mod.v1` | `use_mod_pipe` | Use with a DSX build that implements this endpoint |
| Legacy protocol 2 UDP | Configured loopback/address and port | `use_incoming_udp` | Transitional compatibility |

The settings are independent and default to disabled. A user may enable only `use_mod_pipe`; Legacy UDP does not need to be enabled for the named pipe to work. Enabling both keeps older mods working during migration. The UDP address, UDP port, and `DSX_UDP_PortNumber.txt` belong only to the Legacy transport.

> [!IMPORTANT]
> This repository documents and implements the client contract. It does not claim that every currently released DSX build contains `DSX.Mod.v1`. Use a supporting, signed DSX build.

## Authenticated named pipe v1

The [.NET Framework 4.8 SDK/example](./DSX_Mod_Pipe_Example) uses `NamedPipeClientStream` and Newtonsoft.Json 13.0.1. It keeps one authenticated connection open for repeated request/response exchanges and serializes concurrent sends so that only one request is in flight on that connection.

### Enable and run

1. Install the .NET Framework 4.8 Developer Pack and a current .NET SDK or Visual Studio Build Tools.
2. In a supporting DSX build, enable the Mod System named-pipe setting (`use_mod_pipe`). Legacy Incoming UDP may remain off.
3. From the repository root, restore and build:

```powershell
dotnet restore ".\Mod System (DSX v3)\DSX_Mod_Pipe_Example\DSX_Mod_Pipe_Example.csproj"
dotnet build ".\Mod System (DSX v3)\DSX_Mod_Pipe_Example\DSX_Mod_Pipe_Example.csproj" -c Release --no-restore
```

4. With signed DSX running, execute the example:

```powershell
dotnet run --project ".\Mod System (DSX v3)\DSX_Mod_Pipe_Example\DSX_Mod_Pipe_Example.csproj" -c Release --no-build
```

The example connects, authenticates the Engine, requests status, prints the response, and exits. It sends no trigger, lightbar, player-LED, microphone-LED, or reset command by default.

The small runnable protocol check covers fragmented reads, invalid frame lengths, the custom-trigger vector, and the rule that a spoof server receives zero frame bytes:

```powershell
dotnet run --project ".\Mod System (DSX v3)\DSX_Mod_Pipe_Example\DSX_Mod_Pipe_Example.csproj" -c Release --no-build -- --self-check
```

### Client use

Copy the deliberately public SDK sources from `DSX_Mod_Pipe_Example` into a net48 project, or reference that project while developing. Do not reference the Legacy example project or its `Program.cs`.

```cs
using (var client = new DsxModClient())
{
    await client.ConnectAsync();
    ServerResponse status = await client.GetDsxStatusAsync();
    Console.WriteLine(status.Status);
}
```

`Connect` and `ConnectAsync` authenticate the pipe server before any length or JSON byte is written. `Dispose` cancels pending I/O and releases the pipe, retained Engine process handle, and retained file handles. `SendInstructionsAsync` accepts a batch of public `Instruction` objects. Convenience helpers cover:

- `GetDsxStatusAsync`
- `SetAdaptiveTriggerAsync`
- `SetCustomAdaptiveTriggerAsync`
- `SetRgbAsync`
- `SetPlayerLedAsync`
- `SetMicLedAsync`
- `ResetToUserSettingsAsync`
- `SetTriggerThresholdAsync`
- `SetInputModeAsync` (`ToMode`)
- `RumbleAsync`
- `PlayHapticPresetAsync`, `RouteGameAudioToHapticsAsync` (needs `AppId`), `StopHapticsAsync`
- `PlaySoundAsync`, `StopSoundAsync`, `SetSoundVolumeAsync`

`ModInstructions` exposes the same command builders for a multi-instruction batch. The v1 custom-trigger builder deliberately reserves `Parameters[3]` for `CustomTriggerValueMode`; custom values begin at `Parameters[4]`. The Legacy helper below is preserved unchanged.

### Server authentication and scope

The official SDK verifies the actual pipe server process, not a pathname or a server-supplied claim. It connects with `TokenImpersonationLevel.Identification`, so an unverified server does not receive client impersonation privileges. Before sending a frame the SDK:

- obtains the server PID from the connected pipe and retains a query/synchronize process handle and creation time;
- opens the reported image using read/execute access with read-only sharing;
- asks the kernel to prove that the same retained file handle is the process's mapped image;
- passes that retained handle to offline `WinVerifyTrust` validation;
- requires the DSX publisher certificate thumbprint `0691743431BBA4BA653CFC51DB5AD257134B7FE3`;
- requires product name `DSX`, the Engine Host or Engine Tray original filename and primary managed assembly identity, and the signed Host/Tray critical-module layout; and
- rechecks the pipe PID, process creation time, and live process before each request, and cancels an in-flight exchange if that retained process exits.

There is no Debug, environment-variable, configuration, or unsigned-release bypass. A fake pipe server can deny service by occupying the name, but the official SDK gives it zero protocol bytes. The SDK fails closed if any process, mapped-image, signature, product, assembly, layout, or retained-file check fails.

This is one-way server authentication: an original, unmodified mod can determine that it connected to genuine DSX. It does not prove the identity of a mod author and cannot protect a mod whose process or SDK has been patched or injected.

When `use_mod_pipe` is enabled, any process running as the same Windows user at the same elevation can intentionally invoke only the public mod commands below. The pipe does not grant private HTTP, App, Console, desktop-owner, profile, filesystem, or Engine lifecycle authority.

### v1 framing and limits

Every request and response is:

1. a four-byte unsigned little-endian payload length;
2. exactly that many UTF-8 JSON bytes.

Payload length must be 1 through 65,507 bytes. Reads are exact and may span any number of pipe reads. A zero-length, oversized, or truncated frame closes the connection. A complete frame whose JSON is invalid, too deep, or over a limit gets a normal reply with an `InvalidPacket` diagnostic, and the connection stays open. The Engine applies no part of a malformed packet.

Request JSON keeps the public shape:

```json
{
  "Instructions": [
    {
      "Type": 0,
      "Parameters": []
    }
  ]
}
```

Property names and string instruction names are case-insensitive. `Type` may be its numeric enum value or name. A request is limited to 128 instructions, each instruction to 64 parameters, and JSON depth to 16. Malformed instruction elements are skipped without rejecting otherwise valid elements. `Parameters[0]` is the controller index for controller commands: an index into the reply's `Devices`, or `-1` for the controller selected in DSX. An index with no connected controller is not applied (`NoController`).

The response contains `Status`, `TimeReceived`, `isControllerConnected`, `BatteryLevel`, `Devices`, and `Diagnostics`. Each device contains its index, MAC address, device and connection type (names over the pipe), battery level, and the `IsSupportAT`, `IsSupportLightBar`, `IsSupportPlayerLED`, `IsSupportLegacyPlayerLED`, `IsSupportMicLED`, `IsSupportRumble`, `IsSupportHaptics`, and `IsSupportSpeaker` capability flags. Ignore fields you do not know; newer DSX builds add fields.

`Diagnostics` explains anything DSX did not apply as written. It is empty when the whole packet was accepted. `Instruction` is the index in your `Instructions` array (absent for whole-packet problems). Read `Code` in code and show `Message` to developers:

| Code | Meaning | Effect |
| --- | --- | --- |
| `InvalidPacket` | Not JSON, no `Instructions` array, or a limit exceeded | Nothing applied |
| `InvalidInstruction` | Not an object, or missing/unknown `Type` | Instruction skipped |
| `InvalidParameter` | Missing, non-integer, or out-of-range value | Types 1-8: applied the legacy way; `Rumble`: not applied |
| `NoController` | Index not connected, or `-1` with nothing selected in DSX | Not applied |
| `NotActivated` | DSX is not licensed for controller output right now, or `Audio` over Bluetooth without DSX+ | Not applied |
| `Unsupported` | The controller has no such output (for example adaptive triggers on a DualShock 4); for `Haptics` also no haptics stream, or audio routing without an `AppId` or with an `AppId` that is not in the user's DSX game library; for `Audio` no speaker, or the controller's audio output is off | No visible effect; `Rumble`, `Haptics`, `Audio`: not applied |
| `RateLimited` | A change arrived faster than the instruction's rate limit (`Rumble`: 20 ms per controller; Haptics and Audio: see below) | Not applied; the current effect continues |
| `DisabledByUser` | The user turned off what this instruction drives (adaptive triggers, lights, haptics or audio) in DSX under **Settings > Networking > Mod system** | Not applied |
| `InvalidIdentity` | `ModId` or `AppId` present but invalid | Identity ignored; the rest of the packet is applied |

DSX checks values before it looks for a controller, so you can validate packets with no controller connected.

### Current command behavior

| Value | Type | Parameters after the controller index |
| ---: | --- | --- |
| 0 | `GetDSXStatus` | None; changes nothing and returns the reply |
| 1 | `TriggerUpdate` | Trigger (1 left, 2 right), mode, up to 11 mode values 0-255 |
| 2 | `RGBUpdate` | Red, green, blue 0-255; brightness 0-255 (optional, default 255) |
| 3 | `PlayerLED` | Five on/off LEDs. Deprecated: use 6 |
| 4 | `TriggerThreshold` | Trigger (0 resets both, 1 left, 2 right), threshold 0-255 (when the emulated trigger reports pressed) |
| 5 | `MicLED` | `On` (0), `Pulse` (1), or `Off` (2) |
| 6 | `PlayerLEDNewRevision` | `One` through `Five` (0-4), or `AllOff` (5) |
| 7 | `ResetToUserSettings` | None; drops this controller's output and threshold overrides now |
| 8 | `ToMode` | Input (`ModInput`), mode: sticks 0 passthrough, 1 mouse, 2 scroll, 3 keyboard, 4 flick stick, 5 controller buttons, 6 disabled; motion 0 passthrough, 1 mouse, 2 left stick, 3 right stick, 4 both sticks, 5 keyboard, 6 controller buttons, 7 disabled; touchpad 0 passthrough, 1 mouse, 2 touchpad plus, 3 disabled |
| 9 | `Rumble` | Large motor 0-255, small motor 0-255, duration 1-5000 ms (optional, default 1000); `[i, 0, 0]` stops. Not applied if any value is invalid |
| 10 | `Haptics` | Form 0 stop, 1 preset, 2 game audio routing (section below) |
| 11 | `Audio` | Action 0 play PCM, 1 stop, 2 volume on the controller speaker (section below) |

Every trigger mode in `TriggerMode` is applied, including `CustomTriggerValue` (12): `Parameters[3]` is the `CustomTriggerValueMode` and the 7 raw bytes follow. Values outside a mode's range turn that trigger off and are reported in `Diagnostics`.

Mod changes sit on top of the user's profile and are never saved. Every valid packet, including `GetDSXStatus`, keeps them alive; DSX drops them about 60 seconds after the last valid packet, when the transport is turned off, or on `ResetToUserSettings`. A `ToMode` remap survives `ResetToUserSettings` and ends with that 60-second lease. Send a packet at least every few seconds while your changes should last.

Controller capability filtering, entitlement checks, override expiry, revocation, and reset behavior are shared with Legacy UDP in the Engine; the pipe is not a second controller backend.

### Haptics and controller speaker (types 10 and 11)

Requires DSX 3 Beta 3 or later. Older builds answer `InvalidInstruction` (unknown `Type`).

**Identity.** Two optional root keys sit next to `Instructions`:

```json
{"ModId": "my-mod.cp2077", "AppId": 1091500,
 "Instructions": [{"Type": 10, "Parameters": [-1, 1, 0, 160, 64, 300]}]}
```

| Key | Rule |
| --- | --- |
| `ModId` | 1-64 characters from `A-Z a-z 0-9 . _ -`. Names your mod in DSX (live feed, "talking to DSX" on the game). |
| `AppId` | The game's Steam app id, 1-4294967295. A numeric string is accepted. |

Both are optional; packets without them keep working for every type with unchanged replies. An invalid value is ignored and reported as `InvalidIdentity`; the rest of the packet is applied. Haptics audio routing (form 2) needs `AppId`; everything else works without it. In the SDK set `client.ModId` and `client.AppId` once and every packet carries them.

**What the user allows.** In DSX, **Settings > Networking > Mod system** has one switch for each group of outputs: **Let mods control adaptive triggers** (types 1 and 4), **Let mods control lights** (2, 3, 5 and 6), **Let mods play haptics and rumble** (9 and 10) and **Let mods play sound on the controller** (11). All four are on by default and apply to every mod and both transports. An instruction whose switch is off is not applied and the reply lists `DisabledByUser`; tell the user which switch to turn on. Stopping (`Haptics` form 0, `Audio` action 1) is always allowed. Turning a switch off ends what mods were playing in that group at once and gives the user's own profile back.

**Supported controllers.** Haptics: DualSense, DualSense Edge and PS VR2 Sense. Speaker: DualSense and DualSense Edge, and a USB DualShock 4 V2. Over USB; over Bluetooth only with DSX+, under the same rules as DSX's own Bluetooth haptics and speaker audio (`NotActivated` or `Unsupported` otherwise). Every other controller answers `Unsupported`. Check the device flags `IsSupportHaptics` and `IsSupportSpeaker` first.

`Haptics` (10), `Parameters[1]` is the form:

| Form | Parameters | Effect |
| --- | --- | --- |
| 0 Stop | `[c, 0]` | Ends this controller's mod haptics now (preset and audio routing) |
| 1 Preset | `[c, 1, waveform, frequency, intensity, duration]` | Waveform 0 sine, 1 square, 2 triangle, 3 sawtooth, 4 white noise, 5 pink noise; frequency 20-500 Hz (noise ignores it but it must be valid); intensity 0-255, where 255 is the user's own haptics strength and never more, 0 stops; duration 1-5000 ms (optional, default 200) |
| 2 Audio routing | `[c, 2, gain, band]` | Drives the haptics from the game's own audio (the game DSX knows for `AppId` in its game library; `Unsupported` if it is not there). Gain 1-100 % of the user's haptics strength; band 0 full range (the user's equalizer), 1 low, 2 high |

While a preset or routing runs, the controller's other rumble also plays through the mod's waveform; `Stop`, `ResetToUserSettings` or the 60-second lease restores the user's profile. A resend of the same values only renews the effect. Mod `Rumble` and a preset share one contribution: the latest wins.

`Audio` (11), `Parameters[1]` is the action:

| Action | Parameters | Effect |
| --- | --- | --- |
| 0 Play | `[c, 0, sampleRate, volume, pcm]` | Sample rate 8000-48000 Hz; volume 0-100; `pcm` is base64 of signed 16-bit little-endian mono samples, 2-32,768 bytes (about 1 s at 16 kHz). Replaces the sound that is playing; sounds do not loop |
| 1 Stop | `[c, 1]` | Stops this controller's mod sound |
| 2 Volume | `[c, 2, volume]` | Volume 0-100 of the sound that is playing now |

The sound goes to the speaker only, never to the haptics, and is mixed into the audio DSX streams to that controller (`Unsupported` when that controller's audio output is off in its profile). One sound per controller: a Play replaces any mod sound there, and Stop and Volume act on it whichever mod started it. If DSX is not already streaming audio to the controller, the first Play starts the stream and the sound begins about a second later; DSX stops that stream 5 seconds after the last sound ends. Longer sounds are sent as several Plays.

**Limits.** DSX clamps everything a mod sends:

- haptic intensity and routing gain never exceed the user's own haptics strength; the user's channel intensities and "Haptics channels off" still apply;
- sound peak is at most `volume / 100 x 0.5` of full scale, and the controller then applies the user's speaker volume, so a mod is never louder than the user's setting;
- durations up to 5000 ms; one sound of at most 32,768 bytes; the 65,507-byte packet limit is unchanged;
- rate: one Haptics instruction per 20 ms per mod, one preset or `Rumble` change per 20 ms per controller, one routing change per second per controller, one Play per 50 ms per mod per controller. Faster: `RateLimited`, the current effect continues;
- any missing, non-integer or out-of-range value: `InvalidParameter`, not applied.

SDK helpers: `PlayHapticPresetAsync`, `RouteGameAudioToHapticsAsync`, `StopHapticsAsync`, `PlaySoundAsync` (takes `short[]` samples and does the base64), `StopSoundAsync`, `SetSoundVolumeAsync`; the same builders are on `ModInstructions`. The example runs all three with `--haptics-audio-demo <Steam app id>`.

### Migrating from Legacy UDP

1. Preserve the `Packet` / `Instruction` / `ServerResponse` / `Device` JSON meaning.
2. Replace `UdpClient`, port-file discovery, ASCII encoding, and datagrams with `DsxModClient`.
3. Call `Connect` or `ConnectAsync` once and reuse the connection.
4. Await one response for each `SendInstructionsAsync` request.
5. Ask users to enable `use_mod_pipe`. They may disable `use_incoming_udp` after all their mods migrate.
6. Set `ModId` (and `AppId` for the game your mod belongs to) on the client once. Packets without them keep working, and DSX shows them in the Mod System live feed. Haptics audio routing needs `AppId`.

Do not send HTTP, private Engine handshakes, roles, or lifecycle paths to `DSX.Mod.v1`; they are not part of this protocol.

## Legacy protocol 2 UDP

The remainder of this page describes the preserved Legacy v2 UDP packet helpers and examples. Legacy UDP is unauthenticated. It works only when `use_incoming_udp` is explicitly enabled and retains its configured address/port and compatibility port file.

### Quick Access

- [Reset To User Settings](#reset-to-user-settings)
- [Lightbar LED](#lightbar-led)
- [Player LED](#player-led)
- [Mic LED](#mic-led)
- [Trigger Threshold](#trigger-threshold)
- [Haptics and controller speaker](#haptics-and-controller-speaker-dsx-3-beta-3-and-later)
- [Adaptive Triggers](#adaptive-triggers)
 - DSX v3.1+ Adaptive Trigger Modes
     - [OFF](#off)
     - [FEEDBACK](#feedback)
     - [WEAPON](#weapon)
     - [VIBRATION](#vibration)
     - [SLOPE_FEEDBACK](#slope_feedback)
     - [MULTIPLE_POSITION_FEEDBACK](#multiple_position_feedback)
     - [MULTIPLE_POSITION_VIBRATION](#multiple_position_vibration)
 - DSX v2 Adaptive Trigger Modes (LEGACY // Avoid Using)
     - [Normal](#normal)
     - [GameCube](#gamecube)
     - [VerySoft](#verysoft)
     - [Soft](#soft)
     - [Hard](#hard)
     - [VeryHard](#veryhard)
     - [Hardest](#hardest)
     - [Rigid](#rigid)
     - [VibrateTrigger](#vibratetrigger)
     - [Choppy](#choppy)
     - [Medium](#medium)
     - [VibrateTriggerPulse](#vibratetriggerpulse)
     - [CustomTriggerValue](#customtriggervalue)
     - [Resistance](#resistance)
     - [Bow](#bow)
     - [Galloping](#galloping)
     - [SemiAutomaticGun](#semiautomaticgun)
     - [AutomaticGun](#automaticgun)
     - [Machine](#machine)
     - [VIBRATE_TRIGGER_10Hz](#vibrate_trigger_10hz)

### Usage:
___________________
#### Multiple Instructions Sent Together
```cs
// Usage ==============

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddRGBToPacket(packet, controllerIndex, 255, 255, 255, 255);
packet = AddPlayerLEDToPacket(packet, controllerIndex, PlayerLEDNewRevision.One);
packet = AddMicLEDToPacket(packet, controllerIndex, MicLEDMode.Pulse);
packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Left, TriggerMode.GameCube, new List<int>());
packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Right, TriggerMode.Resistance, new List<int> { 0, 8 });

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________
#### Reset To User Settings
```cs
// When sent to DSX, it will discard any modifications
// sent to the controller and apply the settings from the profile it's attached to in DSX
// Usage ==============

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddResetToPacket(packet, controllerIndex);

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________
#### Lightbar LED
```cs
// Needs 4 Params in List<int> (Red: 0-255) (Green: 0-255) (Blue: 0-255) (Brightness: 0-255)
// Usage ==============

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddRGBToPacket(packet, controllerIndex, 255, 255, 255, 255);

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________
#### Player LED
```cs
// Layout for Player LEDs
// Needs 1 Param (PlayerLEDNewRevision: Enum)
//  - -x- -  Player 1
//  - x-x -  Player 2
//  x -x- x  Player 3
//  x x-x x  Player 4
//  x xxx x  Player 5
// Usage ==============

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddPlayerLEDToPacket(packet, controllerIndex, PlayerLEDNewRevision.One);

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________
#### Mic LED
```cs
// Three modes: ON, PULSE, or OFF
// Needs 1 Param (MicLEDMode: Enum)
// Usage ==============

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddMicLEDToPacket(packet, controllerIndex, MicLEDMode.Pulse);

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________
#### Trigger Threshold
```cs
// This is used for telling the emulation when to send the "pressed state"
// Needs 1 Param in List<int> (Threshold: 0-255)
// Usage ==============

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddTriggerThresholdToPacket(packet, controllerIndex, Trigger.Left, 0);
packet = AddTriggerThresholdToPacket(packet, controllerIndex, Trigger.Right, 0);

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________

#### Haptics and controller speaker (DSX 3 Beta 3 and later)
```cs
// Haptics (10) and Audio (11) run while the user leaves "Let mods play haptics and rumble" and "Let mods play sound
// on the controller" on in DSX (Settings > Networking > Mod system); otherwise the reply lists DisabledByUser.
// Audio routing also needs the game's Steam app id on the packet.
// Usage ==============

Packet packet = new Packet { ModId = "my-mod.cp2077", AppId = 1091500 };
int controllerIndex = -1; // the controller selected in DSX

packet = AddHapticPresetToPacket(packet, controllerIndex, HapticsWaveform.Sine, 160, 64, 300); // 160 Hz, 25 % of the user's strength, 300 ms
// or: AddHapticAudioRoutingToPacket(packet, controllerIndex, 50, HapticsBand.Low);           // game audio -> haptics, 50 %
// stop: AddStopHapticsToPacket(packet, controllerIndex);

packet = AddPlaySoundToPacket(packet, controllerIndex, 16000, 60, samples);                    // short[] mono PCM, at most 16,384 samples
// stop: AddStopSoundToPacket(packet, controllerIndex); volume: AddSoundVolumeToPacket(packet, controllerIndex, 30);

SendDataToDSX(packet);
GetDataFromDSX();
```
The example program runs both with `DSX_ModSystem_Example.exe --haptics-audio-demo <Steam app id>`. Legacy UDP cannot prove who sent a packet, so the user's switches in DSX are the only gate; DSX clamps every value either way.
___________________

### Adaptive Triggers

___________________

### DSX v3.0+ Adaptive Trigger Modes
#### OFF
```cs
// Usage ==============

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Left, TriggerMode.OFF, new List<int>());
packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Right, TriggerMode.OFF, new List<int>());

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________

#### FEEDBACK
```cs
// Needs 2 Params in List<int> (Start Position: 1-9) -> (Resistance Strength: 1-8)
// Usage ==============

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Left, TriggerMode.FEEDBACK, new List<int> { 1, 8 });
packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Right, TriggerMode.FEEDBACK, new List<int> { 1, 8 });

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________

#### WEAPON
```cs
// Needs 3 Params in List<int> (Start Position: 2-7) -> (End Position: 3-8) -> (Resistance Strength: 1-8)
// Usage ==============

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Left, TriggerMode.WEAPON, new List<int> { 2, 6, 8 });
packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Right, TriggerMode.WEAPON, new List<int> { 2, 6, 8 });

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________

#### VIBRATION
```cs
// Needs 3 Params in List<int> (Start Position: 1-9) -> (Amplitude: 1-8) -> (Frequency: 1-40)
// Usage ==============

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Left, TriggerMode.VIBRATION, new List<int> { 1, 8, 10 });
packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Right, TriggerMode.VIBRATION, new List<int> { 1, 8, 10 });

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________

#### SLOPE_FEEDBACK
```cs
// Needs 4 Params in List<int> (Start Position: 1-8) -> (End Position: 2-9) -> (Start Resistance Strength: 1-8) -> (End Resistance Strength: 1-8)
// Usage ==============

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Left, TriggerMode.SLOPE_FEEDBACK, new List<int> { 1, 9, 8, 1 });
packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Right, TriggerMode.SLOPE_FEEDBACK, new List<int> { 1, 9, 8, 1 });

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________

#### MULTIPLE_POSITION_FEEDBACK
```cs
// Needs 10 Params in List<int> 10 Region Resistance Strength: (Region 1: 0-8) -> (Region 2: 0-8) -> (Region 3: 0-8) -> (Region 4: 0-8) -> (Region 5: 0-8) -> (Region 6: 0-8) -> (Region 7: 0-8) -> (Region 8: 0-8) -> (Region 9: 0-8) -> (Region 10: 0-8)
// Usage ==============

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Left, TriggerMode.MULTIPLE_POSITION_FEEDBACK, new List<int> { 8, 8, 8, 0, 0, 0, 8, 8, 0, 0 });
packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Right, TriggerMode.MULTIPLE_POSITION_FEEDBACK, new List<int> { 8, 8, 8, 0, 0, 0, 8, 8, 0, 0 });

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________

#### MULTIPLE_POSITION_VIBRATION
```cs
// Needs 11 Params in List<int> (Frequency: 1-40) -> 10 Region Amplitude: (Region 1: 0-8) -> (Region 2: 0-8) -> (Region 3: 0-8) -> (Region 4: 0-8) -> (Region 5: 0-8) -> (Region 6: 0-8) -> (Region 7: 0-8) -> (Region 8: 0-8) -> (Region 9: 0-8) -> (Region 10: 0-8)
// Usage ==============

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Left, TriggerMode.MULTIPLE_POSITION_VIBRATION, new List<int> { 10, 8, 8, 8, 8, 8, 0, 0, 0, 8, 8 });
packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Right, TriggerMode.MULTIPLE_POSITION_VIBRATION, new List<int> { 10, 8, 8, 8, 8, 8, 0, 0, 0, 8, 8 });

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________
### DSX v2 Adaptive Trigger Modes (Legacy)
#### Normal
 ```cs
// Usage ==============
// (LEGACY // Avoid Using)

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Left, TriggerMode.Normal, new List<int>());
packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Right, TriggerMode.Normal, new List<int>());

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________

#### GameCube
```cs
// Usage ==============
// (LEGACY // Avoid Using)

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Left, TriggerMode.GameCube, new List<int>());
packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Right, TriggerMode.GameCube, new List<int>());

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________

#### VerySoft
```cs
// Usage ==============
// (LEGACY // Avoid Using)

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Left, TriggerMode.VerySoft, new List<int>());
packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Right, TriggerMode.VerySoft, new List<int>());

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________

#### Soft
```cs
// Usage ==============
// (LEGACY // Avoid Using)

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Left, TriggerMode.Soft, new List<int>());
packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Right, TriggerMode.Soft, new List<int>());

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________

#### Hard
```cs
// Usage ==============
// (LEGACY // Avoid Using)

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Left, TriggerMode.Hard, new List<int>());
packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Right, TriggerMode.Hard, new List<int>());

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________

#### VeryHard
```cs
// Usage ==============
// (LEGACY // Avoid Using)

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Left, TriggerMode.VeryHard, new List<int>());
packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Right, TriggerMode.VeryHard, new List<int>());

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________

#### Hardest
```cs
// Usage ==============
// (LEGACY // Avoid Using)

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Left, TriggerMode.Hardest, new List<int>());
packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Right, TriggerMode.Hardest, new List<int>());

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________

#### Rigid
```cs
// Usage ==============
// (LEGACY // Avoid Using)

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Left, TriggerMode.Rigid, new List<int>());
packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Right, TriggerMode.Rigid, new List<int>());

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________

#### VibrateTrigger
```cs
// Needs 1 Param in List<int> (Frequency: 0-255)
// Usage ==============
// (LEGACY // Avoid Using)

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Left, TriggerMode.VibrateTrigger, new List<int> { 10 });
packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Right, TriggerMode.VibrateTrigger, new List<int> { 10 });

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________

#### Choppy
```cs
// Usage ==============
// (LEGACY // Avoid Using)

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Left, TriggerMode.Choppy, new List<int>());
packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Right, TriggerMode.Choppy, new List<int>());

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________

#### Medium
```cs
// Usage ==============
// (LEGACY // Avoid Using)

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Left, TriggerMode.Medium, new List<int>());
packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Right, TriggerMode.Medium, new List<int>());

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________

#### VibrateTriggerPulse
```cs
// Usage ==============
// (LEGACY // Avoid Using)

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Left, TriggerMode.VibrateTriggerPulse, new List<int>());
packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Right, TriggerMode.VibrateTriggerPulse, new List<int>());

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________

#### CustomTriggerValue
```cs
// With CustomTriggerValueMode
// Usage ==============
// (LEGACY // Avoid Using)

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddCustomAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Left, TriggerMode.CustomTriggerValue, CustomTriggerValueMode.PulseAB, new List<int> { 0, 101, 255, 255, 0, 0, 0 });
packet = AddCustomAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Right, TriggerMode.CustomTriggerValue, CustomTriggerValueMode.PulseAB, new List<int> { 0, 101, 255, 255, 0, 0, 0 });

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________

#### Resistance
```cs
// Needs 2 Params in List<int> (Start: 0-9) -> (Force: 0-8)
// Usage ==============
// (LEGACY // Avoid Using)

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Left, TriggerMode.Resistance, new List<int> { 0, 8 });
packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Right, TriggerMode.Resistance, new List<int> { 0, 8 });

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________

#### Bow
```cs
// Needs 4 Params in List<int> (Start: 0-8) -> (End: 0-8) -> (Force: 0-8) -> (SnapForce: 0-8)
// Usage ==============
// (LEGACY // Avoid Using)

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Left, TriggerMode.Resistance, new List<int> { 0, 8, 2, 5 });
packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Right, TriggerMode.Resistance, new List<int> { 0, 8, 2, 5 });

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________

#### Galloping
```cs
// Needs 5 Params in List<int> (Start: 0-8) -> (End: 0-9) -> (FirstFoot: 0-6) -> (SecondFoot: 0-7) -> (Frequency: 0-255)
// Usage ==============
// (LEGACY // Avoid Using)

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Left, TriggerMode.Galloping, new List<int> { 0, 9, 2, 4, 10 });
packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Right, TriggerMode.Galloping, new List<int> { 0, 9, 2, 4, 10 });

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________

#### SemiAutomaticGun
```cs
// Needs 3 Params in List<int> (Start: 2-7) -> (End: 0-8) -> (Force: 0-8)
// Usage ==============
// (LEGACY // Avoid Using)

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Left, TriggerMode.SemiAutomaticGun, new List<int> { 2, 7, 8 });
packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Right, TriggerMode.SemiAutomaticGun, new List<int> { 2, 7, 8 });

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________

#### AutomaticGun
```cs
// Needs 3 Params in List<int> (Start: 2-7) -> (End: 0-8) -> (Force: 0-8)
// Usage ==============
// (LEGACY // Avoid Using)

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Left, TriggerMode.AutomaticGun, new List<int> { 0, 8, 10 });
packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Right, TriggerMode.AutomaticGun, new List<int> { 0, 8, 10 });

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________

#### Machine
```cs
// Needs 6 Params in List<int> (Start: 0-8) -> (End: 0-9) -> (StrengthA: 0-7) -> (StrengthB: 0-7) -> (Frequency: 0-255) -> (Period: 0-2)
// Usage ==============
// (LEGACY // Avoid Using)

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Left, TriggerMode.Machine, new List<int> { 0, 9, 7, 7, 10, 0 });
packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Right, TriggerMode.Machine, new List<int> { 0, 9, 7, 7, 10, 0 });

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________

#### VIBRATE_TRIGGER_10Hz
```cs
// Applies Vibration Effect with 10 Hz (Frequency)
// Usage ==============
// (LEGACY // Avoid Using)

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Left, TriggerMode.VIBRATE_TRIGGER_10Hz, new List<int>());
packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Right, TriggerMode.VIBRATE_TRIGGER_10Hz, new List<int>());

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________

## License

Everything in this folder (the mod system: the pipe SDK in `DSX_Mod_Pipe_Example/`, the UDP example in `Mod System (DSX v3.1+)/`, this protocol guide and its code samples) is under [Apache-2.0](./LICENSE). Anyone may use, change and ship it, commercial apps included. Keep the [NOTICE](./NOTICE) file, which credits "DSX by Paliverse".

The DSX name and logo are not licensed; how to say "Works with DSX": [TRADEMARKS.md](./TRADEMARKS.md).

Mods built with the SDK belong to their authors and keep their own licenses. This license covers only this folder; the rest of the repository (for example `Translations/`) is not covered.
