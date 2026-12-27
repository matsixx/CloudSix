// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using CloudSix.Source;
using HarmonyLib;
using RenderStackStructure.Core;
using RenderStackStructure.ImageEffects.AutoexposureStructure;
using SPTushonka.Reflection.Patching;
using System.Reflection;
using GameBloom = RenderStackStructure.ImageEffects.UltimateBloomStructure.UltimateBloom;

namespace CloudSix.Patches
{
    // World Exposure and the eye adaptation go through the game's exposure step, so it has to run.
    internal class ExposureEnabledPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.PropertyGetter(typeof(Autoexposure), nameof(Autoexposure.IsEnabled));
        }

        [PatchPostfix]
        private static void Postfix(Autoexposure __instance, ref bool __result)
        {
            if (CloudView.ControlsExposure(__instance)) __result = true;
        }
    }

    internal class ExposurePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(Autoexposure), nameof(Autoexposure.Render));
        }

        [PatchPrefix]
        private static void Prefix(Autoexposure __instance, ImageEffectContext context)
        {
            if (CloudView.ControlsExposure(__instance)) EyeAdaptation.Meter(context);
        }

        // The game sets its own limits on the way.
        [PatchPostfix]
        private static void Postfix(Autoexposure __instance)
        {
            if (CloudView.ControlsExposure(__instance)) EyeAdaptation.SetLimits(__instance);
        }
    }

    internal class DisableUltimateBloom : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.PropertyGetter(typeof(GameBloom), nameof(GameBloom.IsEnabled));
        }

        [PatchPostfix]
        private static void Postfix(GameBloom __instance, ref bool __result)
        {
            if (CloudView.HidesBloom(__instance)) __result = false;
        }
    }
}
