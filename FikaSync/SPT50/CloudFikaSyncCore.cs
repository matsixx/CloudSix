// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using System;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using UnityEngine;

namespace CloudSixFikaSync
{
    // Started by the plugin in CloudSix-FikaSync.dll, only with FIKA installed
    public static class CloudFikaSyncCore
    {
        public static ManualLogSource Log;

        public static void Start(BasePlugin plugin, ManualLogSource log)
        {
            Log = log;
            new Harmony("com.matsix.cloudsix.fikasync").CreateClassProcessor(typeof(HostHearsQuestion)).Patch();
            CloudFikaSync.Init();
            plugin.AddComponent<CloudFikaSyncLoop>();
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
                if (!_tickErr) { _tickErr = true; CloudFikaSyncCore.Log.LogError($"[CloudSix-FikaSync] tick error: {e}"); }
            }
        }
    }
}
