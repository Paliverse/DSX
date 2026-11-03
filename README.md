<h1 align="center">DSX (Steam)</h1>
<h3 align="center"></h3>

<p align="center">
  <a href="https://localazy.com/p/dsxsteam" alt="langs">
        <img src="https://connect.localazy.com/status/dsxsteam?&style=for-the-badge&content=langs" /></a>⠀
  <a href="https://discord.gg/PUThpCFByn">
        <img src="https://img.shields.io/discord/836790685784211486?logo=discord&label=Discord&style=for-the-badge&color=228B22"
         alt="chat on Discord"></a>
</p>
<p align="center">
  <a href="https://store.steampowered.com/app/1812620/DSX/"><img src="https://github.com/Paliverse/DualSenseX/raw/main/imgs/AvailableOnSteam.png" width="300" height="auto" align="center"/></a>
</p>

> [!IMPORTANT]
>## Translate DSX
>DSX Translations is now ready on localazy which you can access here: <https://localazy.com/p/dsxsteam>

## Mod System
The public Mod System documentation now covers both the transitional Legacy v2 UDP protocol and the authenticated `DSX.Mod.v1` named-pipe protocol for supporting DSX builds.

- [Protocol guide and migration](https://github.com/Paliverse/DSX/tree/main/Mod%20System%20(DSX%20v3)#dsx-mod-system)
- [Authenticated .NET Framework 4.8 SDK/example](https://github.com/Paliverse/DSX/tree/main/Mod%20System%20(DSX%20v3)/DSX_Mod_Pipe_Example)

The authenticated example performs a status query only by default; it does not automatically change controller output. With `--haptics-audio-demo <Steam app id>` it plays a haptic preset, routes the game's audio to the haptics, and plays a short sound on the controller speaker. Mod haptics and audio (DSX 3 Beta 3 and later) follow the user's switches in DSX under Settings > Networking > Mod system, which are on by default.

## License
The Mod System folder ([`Mod System (DSX v3)`](https://github.com/Paliverse/DSX/tree/main/Mod%20System%20(DSX%20v3))) is under Apache-2.0: the SDK, the examples and the protocol docs. Credit "DSX by Paliverse" (details in that folder's README, NOTICE and TRADEMARKS.md). The rest of this repository is not licensed. The DSX name and logo are not licensed.

