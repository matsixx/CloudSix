// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using CloudSix.Source;
using HarmonyLib;
using RenderStackStructure.ScatteringStructure;
using SPTushonka.Reflection.Patching;
using System.Reflection;
using UnityEngine;
using GameAmbient = RenderStackStructure.AmbientLightStructure.AmbientLight;

namespace CloudSix.Patches
{
    // The rest of the game's light NightLight's factor goes into (its sky: SkyUpdatePatch). CloudSix's sky and clouds take
    // it in their shaders.

    internal class NightLightAmbient : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(GameAmbient), nameof(GameAmbient.UpdateSh));
        }

        [PatchPostfix]
        private static void Postfix()
        {
            NightLight.AmbientUpdated(CloudFrame.Drawing);
        }
    }

    // Only without FogSix (it replaces this fog).
    internal class NightLightFogDither : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(ScatteringRenderer), nameof(ScatteringRenderer.Render));
        }

        [PatchPrefix]
        private static void Prefix(ScatteringRenderer __instance, out Texture2D __state)
        {
            __state = null;
            if (!CloudFrame.Drawing) return;
            Texture2D pattern = __instance._profile._ditheringTexture, dimmed = NightLight.DimFogDither(pattern);
            if (dimmed == pattern) return;
            __state = pattern;
            __instance._profile._ditheringTexture = dimmed;
        }

        [PatchPostfix]
        private static void Postfix(ScatteringRenderer __instance, Texture2D __state)
        {
            if (__state != null) __instance._profile._ditheringTexture = __state;
        }
    }
}
