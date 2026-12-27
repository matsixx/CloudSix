// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using BepInEx;
using BepInEx.Logging;
using CloudSix.Patches;
using CloudSix.Source;

namespace CloudSix
{
    [BepInPlugin("com.matsix.cloudsix", "CloudSix", ModVersion.Text)]
    public class Plugin : BaseUnityPlugin
    {
        public static ManualLogSource MyLog;

        // Load confirmations and one-time diagnostics (UnityExplorer, live); errors and what the player asks for go out always.
        public static bool debugLog = false;
        internal static void LogDetail(string message)
        {
            if (debugLog) MyLog.LogInfo(message);
        }

        private void Awake()
        {
            MyLog = Logger;
            MyLog.LogInfo("CloudSix loaded!");

            CloudConfig.Bind(Config);
            new DisableClouds().Enable();
            new DisableTodSky().Enable();
            new DynamicClouds().Enable();
            new WeatherLight().Enable();
            new SpawnClouds().Enable();
            new DisableEyeAdaptation().Enable();
            new EyeAdaptationMeter().Enable();
            new NightLightSky().Enable();
            new NightLightAmbientSource().Enable();
            new NightLightSkyShaders().Enable();
            new NightLightAmbient().Enable();
            new NightLightAmbientHighlight().Enable();
            new NightLightFogDither().Enable();
            new CloudShadowsDisable().Enable();
            new CloudShadowsAllocate().Enable();
            new CloudShadowsCookieSize().Enable();
            new CloudShadowsRelease().Enable();
        }
    }
}
