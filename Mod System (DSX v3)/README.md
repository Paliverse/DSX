# DSX Mod System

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

Payload length must be 1 through 65,507 bytes. Reads are exact and may span any number of pipe reads. Zero-length, oversized, truncated, invalid UTF-8/JSON, excess-depth, excess-count, or cancelled frames invalidate that connection. The Engine applies no part of a malformed or truncated whole frame.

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

Property names and string instruction names are case-insensitive. `Type` may be its numeric enum value or name. A request is limited to 128 instructions, each instruction to 64 parameters, and JSON depth to 16. Malformed instruction elements are skipped without rejecting otherwise valid elements. `Parameters[0]` is the controller index for controller commands; a negative index selects controller 0. Numeric values retain the Engine's current integer-to-byte conversion behavior.

The response contains `Status`, `TimeReceived`, `isControllerConnected`, `BatteryLevel`, and `Devices`. Each device contains its index, stable device identity, device and connection type, battery level, and adaptive-trigger, lightbar, player-LED, Legacy player-LED, and microphone-LED capability flags.

### Current command behavior

`DSX.Mod.v1` is intentionally limited to the existing mod instruction enum:

| Value | Type | Current behavior |
| ---: | --- | --- |
| 0 | `GetDSXStatus` | Returns status/device information; no output effect |
| 1 | `TriggerUpdate` | Updates the selected left/right adaptive trigger |
| 2 | `RGBUpdate` | Sets lightbar red, green, blue, and brightness |
| 3 | `PlayerLED` | Sets the five Legacy player-LED Boolean slots |
| 4 | `TriggerThreshold` | Parsed compatibility no-op in the current Engine |
| 5 | `MicLED` | `On` (0), `Pulse` (1), or `Off` (2) |
| 6 | `PlayerLEDNewRevision` | `One` through `Five`, or `AllOff` |
| 7 | `ResetToUserSettings` | Releases the mod override and reapplies user settings |

The current Engine maps trigger modes `Resistance` (13) and `FEEDBACK` (21) to feedback, `SemiAutomaticGun` (16) and `WEAPON` (22) to weapon, `VibrateTrigger` (8), `AutomaticGun` (17), `VIBRATE_TRIGGER_10Hz` (19), and `VIBRATION` (23) to vibration, and `SLOPE_FEEDBACK` (24) to slope. Other trigger mode values currently produce the off effect. The custom-trigger helper emits the correct versioned vector, but `CustomTriggerValue` (12) is currently in that off-effect group. This guide does not redefine the existing Bow or AutomaticGun examples.

Controller capability filtering, entitlement checks, override expiry, revocation, and reset behavior are shared with Legacy UDP in the Engine; the pipe is not a second controller backend.

### Migrating from Legacy UDP

1. Preserve the `Packet` / `Instruction` / `ServerResponse` / `Device` JSON meaning.
2. Replace `UdpClient`, port-file discovery, ASCII encoding, and datagrams with `DsxModClient`.
3. Call `Connect` or `ConnectAsync` once and reuse the connection.
4. Await one response for each `SendInstructionsAsync` request.
5. Ask users to enable `use_mod_pipe`. They may disable `use_incoming_udp` after all their mods migrate.

Do not send HTTP, private Engine handshakes, roles, or lifecycle paths to `DSX.Mod.v1`; they are not part of this protocol.

## Legacy protocol 2 UDP

The remainder of this page describes the preserved Legacy v2 UDP packet helpers and examples. Legacy UDP is unauthenticated. It works only when `use_incoming_udp` is explicitly enabled and retains its configured address/port and compatibility port file.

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

### Adaptive Triggers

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

Packet packet = new Packet();
int controllerIndex = 0;

packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Left, TriggerMode.VIBRATE_TRIGGER_10Hz, new List<int>());
packet = AddAdaptiveTriggerToPacket(packet, controllerIndex, Trigger.Right, TriggerMode.VIBRATE_TRIGGER_10Hz, new List<int>());

SendDataToDSX(packet);
GetDataFromDSX();
```
___________________
