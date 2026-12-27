// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using CloudSix.Source;
using HarmonyLib;
using RenderStackStructure.CloudsStructure;
using RenderStackStructure.CloudsStructure.Rendering;
using SPTushonka.Reflection.Patching;
using System.Reflection;

namespace CloudSix.Patches
{
    // The game's clouds, in every camera's picture
    internal class DisableClouds : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(CloudFeatureRenderer), nameof(CloudFeatureRenderer.Render));
        }

        [PatchPrefix]
        private static bool Prefix(CloudFeatureRenderer __instance)
        {
            if (!CloudFrame.Drawing) return true;
            __instance._cloudBuffer?.Clear();
            __instance._shadowBuffer?.Clear();
            __instance._recorded = false;   // recorded anew when they come back
            return false;
        }
    }

    // The clouds' shadows on the ground are the sun light's cookie: ours goes in the way the game puts in its own, so the
    // game takes it out again as well.
    internal class CloudShadows : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(Clouds), nameof(Clouds.LateUpdate));
        }

        [PatchPrefix]
        private static bool Prefix(Clouds __instance)
        {
            if (!CloudFrame.Drawing) return true;
            if (GameSky.Sun != null && VolCloudRenderer.cloudShadowMap != null)
                __instance._sunCookie?.ApplyCookie(GameSky.Sun, VolCloudRenderer.cloudShadowMap, VolCloudRenderer.SunCookieWorldSize);
            return false;
        }
    }
}
