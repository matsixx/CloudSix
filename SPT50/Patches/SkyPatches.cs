// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using CloudSix.Source;
using EFT.Weather;
using HarmonyLib;
using RenderStackStructure.PbrSkyStructure;
using SPTushonka.Reflection.Patching;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

namespace CloudSix.Patches
{
    // The game works out where the sun and the moon are and how much light they give.
    internal class SkyLightPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(PbrSky), nameof(PbrSky.EarlyUpdate));
        }

        [PatchPrefix]
        private static void Prefix(PbrSky __instance, out float? __state) => __state = CloudFrame.BeforeGameLight(__instance);

        [PatchPostfix]
        private static void Postfix(PbrSky __instance, float? __state)
        {
            if (__state.HasValue) GameSky.SetCoverage(__instance, __state.Value);
            if (CloudFrame.Drawing && CloudConfig.MoonOrbit.Value == EMoonOrbit.OppositeToSun)
                GameSky.PinMoon(__instance);
        }
    }

    // Overcast weather takes colour out of the picture: by the clouds in the sky as well.
    internal class WeatherColorPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(WeatherControllerRs), nameof(WeatherControllerRs.ControlDesaturateEffect));
        }

        [PatchPrefix]
        private static void Prefix(ref float fogginess)
        {
            if (CloudFrame.Drawing) fogginess = CustomCloudController.Fogginess(CustomCloudController.ShownCoverage);
        }
    }

    // The game hands its sky and its light to the shaders. The whole frame of clouds is made right before.
    internal class SkyUpdatePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(PbrSky), nameof(PbrSky.LateUpdate));
        }

        [PatchPrefix]
        private static void Prefix(PbrSky __instance) => CloudFrame.BeforeGameSky(__instance);

        [PatchPostfix]
        private static void Postfix(PbrSky __instance) => CloudFrame.AfterGameSky(__instance);
    }

    internal class SkyDisposePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(PbrSky), nameof(PbrSky.Dispose));
        }

        [PatchPrefix]
        private static void Prefix(PbrSky __instance) => CloudFrame.Forget(__instance);
    }

    // The game's sky without the parts CloudSix draws itself: the atmosphere (Custom Sky), the sun and the moon (Own
    // Sun/Moon Disc). The star dome stays: it writes the sky's far depth.
    internal class GameSkyPatch : ModulePatch
    {
        private const int AllPasses = -1;

        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(PbrSkyRenderer), nameof(PbrSkyRenderer.Render));
        }

        [PatchPrefix]
        private static bool Prefix(PbrSkyRenderer __instance)
        {
            bool ownDiscs = CloudFrame.Drawing && CloudConfig.OwnSunMoonDisc.Value;
            if (!ownDiscs && !CloudFrame.OwnSky) return true;

            PbrSky sky = __instance._pbrSky;
            PbrSkyProfile profile = sky.Profile;
            CommandBuffer buffer = __instance._commandBuffer;
            buffer.Clear();
            buffer.DrawMesh(profile._icosphereHigh, Matrix4x4.identity, profile._spaceMaterial, 0, AllPasses);
            if (!ownDiscs)
            {
                buffer.DrawMesh(profile._quad, sky.SunValues._SunMatrix_k__BackingField, profile._sunMaterial, 0, AllPasses);
                buffer.DrawMesh(profile._sphereHigh, sky.MoonValues._MoonMatrix_k__BackingField, profile._moonMaterial, 0, AllPasses);
            }
            if (!CloudFrame.OwnSky)
                buffer.DrawMesh(profile._icosphereHigh, Matrix4x4.identity, profile._atmosphereMaterial, 0, AllPasses);
            return false;
        }
    }
}
