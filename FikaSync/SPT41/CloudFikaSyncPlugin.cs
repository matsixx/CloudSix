// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Logging;
using HarmonyLib;

namespace CloudSixFikaSync
{
    [BepInPlugin("com.matsix.cloudsix.fikasync", "CloudSix FIKA Sync", ModVersion.Text)]
    [BepInDependency("com.fika.core", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("com.matsix.cloudsix", BepInDependency.DependencyFlags.HardDependency)]
    public class CloudFikaSyncPlugin : BaseUnityPlugin
    {
        public static ManualLogSource Log;

        private void Awake()
        {
            Log = Logger;
            if (!Chainloader.PluginInfos.ContainsKey("com.fika.core"))
            {
                enabled = false;   // no Update
                Log.LogInfo("No FIKA here, nothing to sync.");
                return;
            }
            StartSync();
        }

        // A method of its own: without FIKA nothing that names its types may run
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void StartSync()
        {
            new Harmony("com.matsix.cloudsix.fikasync").CreateClassProcessor(typeof(HostHearsQuestion)).Patch();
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
