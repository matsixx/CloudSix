// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using BepInEx;
using BepInEx.Logging;
using CloudSix.Source;

namespace CloudSixFikaSync
{
    [BepInPlugin("com.matsix.cloudsix.fikasync", "CloudSix FIKA Sync", ModVersion.Text)]
    [BepInDependency("com.fika.core", BepInDependency.DependencyFlags.HardDependency)]
    [BepInDependency("com.matsix.cloudsix", BepInDependency.DependencyFlags.HardDependency)]
    public class CloudFikaSyncPlugin : BaseUnityPlugin
    {
        public static ManualLogSource Log;

        private void Awake()
        {
            Log = Logger;
            CustomCloudController.heightsFollowStartWeather = false;
            CloudFikaSync.Init();
            Log.LogInfo("CloudSix FIKA Sync loaded.");
        }

        private bool _tickErr;
        private void Update()
        {
            try { CloudFikaSync.Tick(); }
            catch (System.Exception e)
            {
                if (!_tickErr) { _tickErr = true; Log.LogError($"[CloudSix-FikaSync] tick error: {e}"); }
            }
        }
    }
}
