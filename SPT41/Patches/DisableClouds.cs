// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using CloudSix.Source;
using EFT.EnvironmentEffect;
using EFT.Rendering.Clouds;
using HarmonyLib;
using SPT.Reflection.Patching;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace CloudSix.Patches
{
    internal class DisableClouds : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(CloudLayerRenderer), nameof(CloudLayerRenderer.RenderClouds));
        }

        [PatchPrefix]
        static bool Prefix(CloudLayerRenderer __instance)
        {
            return !CloudConfig.Enabled.Value;
        }
    }
    
    // Hide Tarkov's TOD atmosphere gradient dome so our own sky renders in its place (the star dome,
    // SpaceRenderer, stays: it writes the sky's far depth). By forceRenderingOff, not enabled: TOD sets
    // enabled = true every TOD_Sky.LateUpdate, and setting it back each frame re-registers the renderer with
    // Unity twice a frame (with Mip Streaming on, a copy of the texture streamer's whole renderer list).
    // Shown again when Custom Sky is off or our sky isn't drawing -> vanilla sky returns.
    internal class DisableTodSky : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(TOD_Sky), nameof(TOD_Sky.LateUpdate));
        }

        [PatchPostfix]
        static void Postfix(TOD_Sky __instance)
        {
            var comp = __instance.Components;
            Renderer atmosphere = comp != null ? comp.AtmosphereRenderer : null;
            if (atmosphere == null)
                return;
            // Only while OUR sky is actually rendering (clouds up in a raid + LUTs baked). TOD_Sky also runs
            // in the menu; hiding it there would blank the menu backdrop's sky with nothing behind it.
            bool hide = CloudConfig.Enabled.Value && CloudConfig.CustomSky != null && CloudConfig.CustomSky.Value &&
                        SkyAtmosphere.Ready && VolCloudRenderer.lowRenderer != null;
            if (atmosphere.forceRenderingOff != hide)
                atmosphere.forceRenderingOff = hide;
        }
    }

    internal class DisableEyeAdaptation : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(EnvironmentManager), nameof(EnvironmentManager.Update));
        }

        public static bool IsEnabled = true;

        [PatchPrefix]
        static bool Prefix(EnvironmentManager __instance)
        {
            DisableEyeAdaptation.IsEnabled = CloudConfig.Enabled.Value && CloudConfig.EyeAdaptation.Value;

            if (!IsEnabled)
                return true;
            
            if (__instance.EnableLongShadowsCorrection)
            {
                QualitySettings.shadowDistance = __instance.GetLongShadowCorrectionFactor() * __instance.OutdoorShadowDistance;
            }

            __instance.PrismExposureOffset = 0.23f;
            __instance.PrismExposureSpeed = 0f;

            return false;
        }
    }

    // Prism's metering step: borrow the HDR frame it is about to measure for CloudSix's own eye adaptation.
    // Prism still runs its own (its result is overridden through the exposure limits).
    internal class EyeAdaptationMeter : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(PrismEffects), nameof(PrismEffects.HandleExposure));
        }

        [PatchPrefix]
        static void Prefix(PrismEffects __instance, RenderTexture source)
        {
            EyeAdaptation.Meter(__instance, source);
        }
    }
}
