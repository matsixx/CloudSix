// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using CloudSix.Source;
using EFT.Rendering.Clouds;
using HarmonyLib;
using SPT.Reflection.Patching;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using static EFT.Rendering.Clouds.CloudLayerRenderer;

namespace CloudSix.Patches
{
    internal class CloudShadowsDisable : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(PrecomputationData), nameof(PrecomputationData.BakeCloudShadows));
        }

        [PatchPrefix]
        static bool Prefix(PrecomputationData __instance)
        {
            if (CloudConfig.Enabled.Value) return false;
            CloudShadowsAllocate.ReturnShadowRT();
            return __instance.cloudShadowsRT != null;
        }
    }

    internal class CloudShadowsAllocate : ModulePatch
    {
        // The game-side holder we last wired our RT into. The game re-assigns the sun cookie from it
        // every pre-render, so when OUR map reallocates (Shadow Resolution change destroys + recreates
        // the RT) it must be re-pointed or the game keeps projecting a destroyed texture.
        public static PrecomputationData lastHolder;
        private static RenderTexture gameShadowsRT;   // the game's own map, for when CloudSix is switched off

        public static void SyncShadowRT()
        {
            if (lastHolder != null && VolCloudRenderer.cloudShadowMap != null
                && lastHolder.cloudShadowsRT != VolCloudRenderer.cloudShadowMap)
            {
                lastHolder.cloudShadowsRT = VolCloudRenderer.cloudShadowMap;
            }
        }

        public static void ReturnShadowRT()
        {
            if (lastHolder != null)
                lastHolder.cloudShadowsRT = gameShadowsRT;
        }

        // The game is done with this holder: it takes its own map back, for the next one.
        public static void Release(PrecomputationData holder)
        {
            if (holder != lastHolder) return;
            holder.cloudShadowsRT = gameShadowsRT;
            lastHolder = null;
            gameShadowsRT = null;
        }

        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(PrecomputationData), nameof(PrecomputationData.Allocate));
        }

        [PatchPostfix]
        static void Postfix(PrecomputationData __instance, CloudLayer cloudLayer)
        {
            if (gameShadowsRT != null && lastHolder.cloudShadowsRT != gameShadowsRT)   // kept for a holder that still has ours
                RenderTexture.ReleaseTemporary(gameShadowsRT);
            gameShadowsRT = __instance.cloudShadowsRT;
            lastHolder = __instance;
            if (!CloudConfig.Enabled.Value) return;

            VolCloudRenderer.LoadCloudPrefab();
            VolCloudRenderer.LoadShadowMaterial();
            SyncShadowRT();
        }
    }

    internal class CloudShadowsRelease : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(PrecomputationData), nameof(PrecomputationData.Release));
        }

        [PatchPrefix]
        static bool Prefix(PrecomputationData __instance)
        {
            CloudShadowsAllocate.Release(__instance);
            if (__instance.cloudShadowsRT == VolCloudRenderer.cloudShadowMap)
            {
                __instance.cloudShadowsRT = null;
            }
            return true;
        }
    }

    internal class CloudShadowsCookieSize : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(CloudLayerRenderer), "GetSunLightCookieParameters");
        }

        [PatchPostfix]
        static void Postfix(ref CookieParameters cookieParams, ref bool __result)
        {
            if (!CloudConfig.Enabled.Value || VolCloudRenderer.cloudShadowMap == null) return;
            if (!__result) return;

            cookieParams.Size = new Vector2(VolCloudRenderer.SunCookieWorldSize, VolCloudRenderer.SunCookieWorldSize);
        }
    }
}
