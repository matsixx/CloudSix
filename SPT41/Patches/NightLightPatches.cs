// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using CloudSix.Source;
using HarmonyLib;
using SPT.Reflection.Patching;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

namespace CloudSix.Patches
{
    // Where NightLight's factor goes into the game's own light. CloudSix's sky and clouds take it in their shaders.

    // The sun / moon light and every sky colour the game derives (fog, reflections, other mods read them).
    internal class NightLightSky : ModulePatch
    {
        internal struct GameValues
        {
            public float DayLight, NightLight, DayColors, NightColors, LerpValue, DimmedBy;
        }

        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(TOD_Sky), nameof(TOD_Sky.UpdateCelestials));

        [PatchPrefix]
        private static void Prefix(TOD_Sky __instance, out GameValues __state)
        {
            float dimmer = NightLight.Factor;
            __state = new GameValues
            {
                DayLight = __instance.Day.LightIntensity,
                NightLight = __instance.Night.LightIntensity,
                DayColors = __instance.Day.ColorMultiplier,
                NightColors = __instance.Night.ColorMultiplier,
                LerpValue = __instance.LerpValue,
                DimmedBy = dimmer
            };
            __instance.Day.LightIntensity *= dimmer;
            __instance.Night.LightIntensity *= dimmer;
            __instance.Day.ColorMultiplier *= dimmer;
            __instance.Night.ColorMultiplier *= dimmer;
            __instance.LerpValue = float.NaN;   // the method sets it, unless it returns early (Light.UpdateInterval)
        }

        [PatchFinalizer]
        private static void Finalizer(TOD_Sky __instance, GameValues __state)
        {
            __instance.Day.LightIntensity = __state.DayLight;
            __instance.Night.LightIntensity = __state.NightLight;
            __instance.Day.ColorMultiplier = __state.DayColors;
            __instance.Night.ColorMultiplier = __state.NightColors;
            if (float.IsNaN(__instance.LerpValue))
                __instance.LerpValue = __state.LerpValue;
            else
                NightLight.SkyUpdated(__state.DimmedBy);
        }
    }

    // The game builds its ambient light from the sky colours through contrast and saturation curves (ToDController's
    // job, on a worker thread). It gets the undimmed sky; the finished ambient is dimmed in NightLightAmbient.
    internal class NightLightAmbientSource : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(TOD_Sky), nameof(TOD_Sky.ShaderScatteringColor));

        [PatchPostfix]
        private static void Postfix(TOD_Sky __instance, ref Color __result)
        {
            float dimmer = NightLight.InSkyColors;
            if (dimmer == 1f) return;
            float undim = Mathf.Pow(dimmer, -__instance.Atmosphere.Contrast);   // = pow(sky colour x brightness, contrast)
            __result = new Color(__result.r * undim, __result.g * undim, __result.b * undim, __result.a);
        }
    }

    // The game's sky and fog shaders show sqrt(pow(sky colour x scattering brightness, contrast)).
    internal class NightLightSkyShaders : ModulePatch
    {
        private static readonly int ScatteringBrightness = Shader.PropertyToID("TOD_ScatteringBrightness");
        private static readonly int SpaceBrightness = Shader.PropertyToID("TOD_SpaceBrightness");

        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(TOD_Sky), nameof(TOD_Sky.UpdateShaderProperties));

        [PatchPostfix]
        private static void Postfix(TOD_Sky __instance)
        {
            float dimmer = NightLight.InSkyColors;
            if (dimmer == 1f) return;
            float contrast = Mathf.Max(__instance.Atmosphere.Contrast, 0.1f);
            Shader.SetGlobalFloat(ScatteringBrightness, __instance.Atmosphere.ScatteringBrightness * Mathf.Pow(dimmer, 2f / contrast - 1f));
            Shader.SetGlobalFloat(SpaceBrightness, Shader.GetGlobalFloat(SpaceBrightness) * dimmer);
        }
    }

    internal class NightLightAmbient : ModulePatch
    {
        private static readonly int TransparentAmbient = Shader.PropertyToID("_EFT_Ambient");
        private static readonly int SunDirection = Shader.PropertyToID("_SunDirection");
        private static readonly FieldInfo AmbientMaterial = AccessTools.Field(typeof(AmbientLight), "_screenAmbientMaterial");

        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(AmbientLight), nameof(AmbientLight.SetSH));

        [PatchPrefix]
        private static void Prefix(AmbientLight __instance, ref SphericalHarmonicsL2 sh, out Color __state)
        {
            __state = __instance.GetColorTop(sh);
            NightLight.DimAmbient(ref sh);
        }

        [PatchPostfix]
        private static void Postfix(AmbientLight __instance, Color __state)
        {
            // Glass, particles: the ambient from above, used as it is (no curve).
            float dimmer = NightLight.Factor;
            Shader.SetGlobalVector(TransparentAmbient, new Vector3(__state.r, __state.g, __state.b) * dimmer);

            // The ambient pass adds a small fixed light, x (1 - |sun direction y|): the only handle on it. A value set
            // on the material stays there, so it is written at every hour.
            if (AmbientMaterial?.GetValue(__instance) is Material material && material != null)
            {
                Vector4 sun = Shader.GetGlobalVector(SunDirection);
                sun.y = 1f - (1f - Mathf.Min(Mathf.Abs(sun.y), 1f)) * dimmer;
                material.SetVector(SunDirection, sun);
            }
        }
    }

    internal class NightLightAmbientHighlight : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(AmbientHighlight), nameof(AmbientHighlight.SetSH));

        [PatchPrefix]
        private static void Prefix(ref SphericalHarmonicsL2 sh) => NightLight.DimAmbient(ref sh);
    }

    // Only without FogSix (it replaces this method).
    internal class NightLightFogDither : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(TOD_Scattering), nameof(TOD_Scattering.OnRenderImageNormalMode));

        [PatchPrefix]
        private static void Prefix(TOD_Scattering __instance, out Texture2D __state)
        {
            __state = __instance.DitheringTexture;
            __instance.DitheringTexture = NightLight.DimFogDither(__state);
        }

        [PatchPostfix]
        private static void Postfix(TOD_Scattering __instance, Texture2D __state) => __instance.DitheringTexture = __state;
    }
}
