// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using CloudSix.Source;
using Comfort.Common;
using EFT;
using EFT.Rendering.Clouds;
using HarmonyLib;
using SPT.Reflection.Patching;
using System;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace CloudSix.Patches
{
    internal class SpawnClouds : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(BloodOnScreen), nameof(BloodOnScreen.Start));
        }

        static readonly string[] _indoorScenes = { "factory", "laboratory", "labyrinth" };

        [PatchPrefix]
        static void Prefix(BloodOnScreen __instance)
        {
            var gameWorld = Singleton<GameWorld>.Instance;
            Player player = gameWorld?.MainPlayer;

            if (player == null || player is HideoutPlayer)
                return;

            NightLight.Reset();   // indoor maps too: nothing updates it there

            string currentMap = player.Location;
            if (_indoorScenes.Any(s => currentMap.Contains(s, StringComparison.OrdinalIgnoreCase)))
                return;

            VolCloudRenderer.CleanupClouds();
            VolCloudRenderer.LoadCloudPrefab();
            VolCloudRenderer.InstantiateCloudPrefab();
        }
    }
}
