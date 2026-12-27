// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using CloudSix.Patches;
using CloudSix.Source;

namespace CloudSix
{
    [BepInPlugin("com.matsix.cloudsix", "CloudSix", ModVersion.Text)]
    public class Plugin : BasePlugin
    {
        public static ManualLogSource MyLog;

        // Load confirmations and one-time diagnostics (a tool can switch it on live); errors and what the player asks for go out always.
        public static bool debugLog = false;
        internal static void LogDetail(string message)
        {
            if (debugLog) MyLog.LogInfo(message);
        }

        public override void Load()
        {
            MyLog = Log;
            CloudConfig.Bind(Config);

            new CameraRenderPatch().Enable();
            new CameraDisposePatch().Enable();
            new SkyLightPatch().Enable();
            new WeatherColorPatch().Enable();
            new SkyUpdatePatch().Enable();
            new SkyDisposePatch().Enable();
            new GameSkyPatch().Enable();
            new DisableClouds().Enable();
            new CloudShadows().Enable();
            new ExposureEnabledPatch().Enable();
            new ExposurePatch().Enable();
            new DisableUltimateBloom().Enable();
            new NightLightAmbient().Enable();
            new NightLightFogDither().Enable();

            MyLog.LogInfo("CloudSix loaded!");
        }
    }
}
