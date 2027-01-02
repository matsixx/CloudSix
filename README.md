**CloudSix**

This is a total replacement of Tarkov's built in clouds.

Support my work on Ko-fi: https://ko-fi.com/matsix

After over analyzing my clouds in VR, I wrote a custom over engineered volumetric cloud shader that works in VR and flatscreen. ~~I went to test something on flatscreen and it kinda hit me how low res the clouds looked. So, I just added the clouds on flatscreen and it looks pretty good on there also. This is still a work in progress, no configuration for now because of the sky changing frame by frame. Shouldn't be hard to add at some point though.~~

These clouds wouldn't have been possible without the paper from Guerrilla Games on how they did the clouds in Horizon Zero Dawn - https://www.guerrilla-games.com/read/the-real-time-volumetric-cloudscapes-of-horizon-zero-dawn

My main focus with these clouds was keeping them visually stable and very optimized because I wanted them to work well in VR too. They could still use some improving, a lot of improving can be done just with the values I locked behind in advanced settings. You can also increase the primary steps/light steps higher by going into advanced. By default, this runs at half res, 35 primary steps on clouds and 6 light steps. I don't believe there's a big performance impact here unless you're on older hardware.

**Features:**
- Weather affects density
- Wind affects cloud speed
- Physically based volumetrics aware of sun/moon position
- Procedural coloring based on Tarkov's atmospherics
- Well optimized - it performs well in VR also
- Terrain shadows based on cloud position
- Eye adaptation that treats every hour the same: a lamp-lit room looks alike at midnight and at noon, while the night outside stays dark (Night Light sets how dark)
- The real night sky: 9,096 catalogued stars, the Milky Way and the naked-eye planets, placed for the raid's date and time
- High clouds shaped from real ones: hooked streaks, long bands, ripples and a thin veil with halos
- Altocumulus: fields of small 3D puffs between the main and the high clouds
- Every raid rolls its own high clouds and altocumulus - the high clouds about as often as weather stations report them, altocumulus half as often - and they slowly come and go while you play
- The light on the ground follows the clouds you see: with lower densities an overcast day gets brighter too
- An on/off switch in the settings that also works in the middle of a raid

**Night sky sources:**
- Stars: Yale Bright Star Catalogue, 5th revised edition (Hoffleit & Warren, 1991)
- Milky Way: Deep Star Maps 2020, NASA/Goddard Space Flight Center Scientific Visualization Studio (Gaia DR2: ESA/Gaia/DPAC)
- Planets: orbits from Paul Schlyter's "How to compute planetary positions"

**High cloud and altocumulus shapes:** taken from photographs by John Robert McPherson (CC0, Wikimedia Commons). Thank you!

## Requirements

- SPT 4.1 or SPT 5.0. Each has its own download.

## Install

1. Extract the release for your SPT version into your SPT folder. You should end up with:
   ```
   BepInEx/plugins/CloudSix/CloudSix.dll
   BepInEx/plugins/CloudSix/CloudSix-FikaSync.dll
   BepInEx/plugins/CloudSix/CloudSix-FikaSync.Core.dll
   BepInEx/plugins/CloudSix/Assets/volumetricclouds
   ```
2. Launch the game.

**Co-op with FIKA:** everyone who has CloudSix sees the host's clouds, as long as the host (or the headless) has CloudSix too. Everyone
who has it needs the same version. Friends without CloudSix can play along. Without FIKA, the two `CloudSix-FikaSync` files do nothing.

## Building from source

```sh
dotnet build CloudSix.sln -c Release
```

This builds both versions: `bin/Release/SPT41/CloudSix.dll` and `bin/Release/SPT50/CloudSix.dll`. `Shared` holds the code
both use, `SPT41` and `SPT50` what differs. Nothing is copied into a game unless you add `-p:DeployMod=true`.

`FikaSync` is the add-on for FIKA co-op, split the same way, in `bin/Release/SPT41-FikaSync` and `bin/Release/SPT50-FikaSync`:
`CloudSix-FikaSync.Core.dll` does the work, and `CloudSix-FikaSync.dll` (`FikaSync/Plugin`) is the small plugin that starts it when
FIKA is installed. `Tools/FikaSyncTest` tests it without the game.

The SPT 5.0 project reads its references from the SPT 5.0 folder set as `GameFolder` in `SPT50/CloudSix.SPT50.csproj`. Start
that game once first. `FikaSync` also needs FIKA installed there.

The SPT 4.1 project references the game's DLLs from a local `libs/` folder that isn't in the repository. Copy these
into it from your SPT install:

- From `EscapeFromTarkov_Data/Managed`: `Assembly-CSharp.dll`, `Comfort.dll`, `Comfort.Unity.dll`, `Newtonsoft.Json.dll`, `Sirenix.Serialization.dll`, `UnityEngine.dll` and the `UnityEngine.*.dll` files named in `SPT41/CloudSix.SPT41.csproj`
- From `BepInEx/core`: `0Harmony.dll`, `BepInEx.dll`
- From `BepInEx/plugins/spt`: `spt-common.dll`, `spt-reflection.dll`
- For `FikaSync` also `Assembly-CSharp-firstpass.dll` (`EscapeFromTarkov_Data/Managed`) and FIKA's `Fika.Core.dll`

The cloud shaders ship compiled in the `volumetricclouds` bundle in each release. Their source isn't part of this repository.

## License

Copyright (C) 2026 matsix

The code in this repository is free software: you can redistribute it and/or modify it under the terms of the GNU
General Public License version 3 as published by the Free Software Foundation.

It is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the GNU General Public License for more details.

You should have received a copy of the GNU General Public License along with it in `LICENSE.txt`. If not, see
<https://www.gnu.org/licenses/>.
