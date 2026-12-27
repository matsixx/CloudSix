// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using EFT.Weather;
using UnityEngine;

namespace CloudSix.Source
{
    // What the game's sky (TOD_Sky) says, and what it already carries of the dimming (NightLightPatches)
    internal static partial class NightLight
    {
        private static readonly int SmokeAmbientId = Shader.PropertyToID("_TopHorizontSkyColor");
        private static float inLight = 1f;            // the factor the sun / moon light's intensity carries now

        // The factor in TOD_Sky's colours: it refreshes them only every Light.UpdateInterval (up to 1 s).
        public static float InSkyColors { get; private set; } = 1f;

        // TOD_Sky has just set its light and colours, dimmed by this.
        public static void SkyUpdated(float dimmedBy)
        {
            inLight = InSkyColors = dimmedBy;
        }

        // A TOD_Sky colour as the game means it, without the dimming.
        public static Color Undimmed(Color skyColor)
        {
            float undim = 1f / InSkyColors;
            return new Color(skyColor.r * undim, skyColor.g * undim, skyColor.b * undim, skyColor.a);
        }

        // The sun's light now against the same light at full day, 0..1. The game has one directional light: the sun's
        // until it is ~17 deg below the horizon (faded to 0 by then), the moon's after that (TOD_Sky.IsNight), which
        // does not count. TOD_Sky fades the intensity (SunVisibility), ToDController's gradient the colour (it holds
        // the sun at a few percent up to ~1.5 deg above the horizon). Fog is on both sides, so overcast is not night.
        private static float SunlightShare(TOD_Sky tod)
        {
            if (tod == null) return 1f;
            if (tod.IsNight) return 0f;
            ToDController timeOfDay = WeatherController.Instance != null ? WeatherController.Instance.TimeOfDayController : null;
            Light light = tod.Components != null ? tod.Components.LightSource : null;
            Gradient lightColor = timeOfDay != null ? CustomCloudController.VanillaLightColor(timeOfDay) : null;
            float fullDay = lightColor != null
                ? ToDController.SaturateColor(lightColor.Evaluate(1f), tod.ClearSky).maxColorComponent : 0f;
            if (light == null || fullDay < 1e-4f)     // nothing to compare to: by the sun's height, +6 deg -> -6 deg
                return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-6f, 6f, EyeAdaptation.SunDegrees(tod)));
            return Mathf.Clamp01(tod.SunVisibility * light.color.maxColorComponent / fullDay);
        }
    }
}
