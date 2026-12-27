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
using System;
using UnityEngine;

namespace CloudSixFikaSync
{
    [BepInPlugin("com.matsix.cloudsix.fikasync", "CloudSix FIKA Sync", ModVersion.Text)]
    [BepInDependency("com.fika.core", BepInDependency.DependencyFlags.HardDependency)]
    [BepInDependency("com.matsix.cloudsix", BepInDependency.DependencyFlags.HardDependency)]
    public class CloudFikaSyncPlugin : BasePlugin
    {
        public static new ManualLogSource Log;

        public override void Load()
        {
            Log = base.Log;
            CloudFikaSync.Init();
            AddComponent<CloudFikaSyncLoop>();
            Log.LogInfo("CloudSix FIKA Sync loaded.");
        }
    }

    public class CloudFikaSyncLoop : MonoBehaviour
    {
        private bool _tickErr;

        public CloudFikaSyncLoop(IntPtr pointer) : base(pointer) { }

        private void Update()
        {
            try { CloudFikaSync.Tick(); }
            catch (Exception e)
            {
                if (!_tickErr) { _tickErr = true; CloudFikaSyncPlugin.Log.LogError($"[CloudSix-FikaSync] tick error: {e}"); }
            }
        }
    }
}
