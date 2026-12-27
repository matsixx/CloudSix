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
using SPT.Reflection.Patching;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using UnityEngine;

namespace CloudSix.Patches
{
    // The game fades the sun by the weather alone. Its light is made from the weather of our clouds instead, so without
    // clouds the sun shines, also on an overcast day. Rain and wet ground stay with the game's weather.
    internal class WeatherLight : ModulePatch
    {
        private static float ShownCloudiness => CustomCloudController.ShownCoverage * 2f - 1f;   // the game's -1..1

        // Right after the game has set these from its own weather: the sun, the sky and the colour of the picture
        public static void FollowClouds(WeatherController weather)
        {
            float fogginess = CustomCloudController.Fogginess(CustomCloudController.ShownCoverage);
            weather.ControlFogginess(fogginess);
            weather.ControlDesaturateEffect(fogginess);
            weather.TimeOfDayController.ContrastMinMax.y = 1.5f - Mathf.Clamp(ShownCloudiness, -1f, 0.4f) * 0.5f;
        }

        // The ambient light: the one thing this method asks the weather for
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(ToDController), nameof(ToDController.Update));
        }

        [PatchTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo cloudiness = AccessTools.PropertyGetter(typeof(IWeatherCurve), nameof(IWeatherCurve.Cloudiness));
            int replaced = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(cloudiness))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = AccessTools.Method(typeof(WeatherLight), nameof(CloudinessForAmbient));
                    replaced++;
                }
                yield return instruction;
            }
            if (replaced != 1)
                Plugin.MyLog.LogError($"[CloudSix] Ambient light: expected 1 weather reading, found {replaced}. It may not follow the clouds.");
        }

        private static float CloudinessForAmbient(IWeatherCurve weather)
        {
            return DynamicClouds.Drawing ? ShownCloudiness : weather.Cloudiness;
        }
    }
}
