<h1 align="center">DSX</h1>

<p align="center">
  <a href="https://store.steampowered.com/app/1812620/DSX/"><img src="https://github.com/Paliverse/DualSenseX/raw/main/imgs/AvailableOnSteam.png" width="300" alt="Available on Steam"></a>
</p>
<p align="center">
  <a href="https://discord.gg/PUThpCFByn"><img src="https://img.shields.io/discord/836790685784211486?logo=discord&label=Discord&style=for-the-badge&color=228B22" alt="Chat on Discord"></a>
</p>

DSX brings out the full potential of PlayStation controllers on Windows. It tunes adaptive triggers, remaps buttons, turns game sound, rumble or button presses into haptic feedback, and personalizes the controller's lights, all saved in profiles that match how you play. It supports the DualSense, DualSense Edge and DualShock 4 (USB, Bluetooth and adapter), the PS VR2 Sense and Access controllers (partial support), and the Razer Wolverine V2 Pro and Raiju V3 Pro in PS5 mode. The DSX+ DLC adds a virtual DualSense and audio and haptic feedback over Bluetooth. DSX has been on [Steam](https://store.steampowered.com/app/1812620/DSX/) since June 2022.

This repository is DSX's public home: the Mod System for developers, DSX's translations, and bug reports.

## Get DSX

- [DSX on Steam](https://store.steampowered.com/app/1812620/DSX/), for Windows 10 and 11
- [DSX+ DLC](https://store.steampowered.com/app/2345650/DSX_Virtual_DualSense_BT_AudioHaptics_DLC/): virtual DualSense, and audio and haptic feedback over Bluetooth

## Help and bug reports

- Questions and help: [Discord](https://discord.gg/PUThpCFByn)
- Found a bug? [Report it here](https://github.com/Paliverse/DSX/issues/new?template=bug_report.md) with the steps that cause it.
- Have an idea? [Suggest a feature](https://github.com/Paliverse/DSX/issues/new?template=feature_request.md).

## Mod System

The public Mod System documentation covers both the transitional Legacy v2 UDP protocol and the authenticated `DSX.Mod.v1` named-pipe protocol for supporting DSX builds.

- [Protocol guide and migration](https://github.com/Paliverse/DSX/tree/main/Mod%20System%20(DSX%20v3)#dsx-mod-system)
- [Authenticated .NET Framework 4.8 SDK/example](https://github.com/Paliverse/DSX/tree/main/Mod%20System%20(DSX%20v3)/DSX_Mod_Pipe_Example)

The authenticated example performs a status query only by default; it does not automatically change controller output. With `--haptics-audio-demo <Steam app id>` it plays a haptic preset, routes the game's audio to the haptics, and plays a short sound on the controller speaker. Mod haptics and audio (DSX 3 Beta 3 and later) follow the user's switches in DSX under Settings > Networking > Mod system, which are on by default.

Mods that work with DSX are listed in [DSX-Mods](https://github.com/Paliverse/DSX-Mods), which DSX shows under **Installed games > Mods**.

## Translations

DSX's English text and its 18 translations are in [Translations](Translations/). If you speak one of these languages, I'd welcome your fixes: [how translations work](Translations/README.md).

## License

The Mod System folder ([`Mod System (DSX v3)`](https://github.com/Paliverse/DSX/tree/main/Mod%20System%20(DSX%20v3))) is under Apache-2.0: the SDK, the examples and the protocol docs. Credit "DSX by Paliverse" (details in that folder's README, NOTICE and TRADEMARKS.md). The rest of this repository is not licensed. The DSX name and logo are not licensed.
