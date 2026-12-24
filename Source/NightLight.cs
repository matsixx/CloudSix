// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using EFT.Weather;
using UnityEngine;
using UnityEngine.Rendering;

namespace CloudSix.Source
{
    // One dimmer for everything that lights the night: the moon, the sky's light, the sky itself, clouds and stars.
    //
    // The eye (EyeAdaptation) follows the same rule at every hour, so a lamp-lit room looks the same at midnight and
    // at noon. Tarkov's night is lit for an eye that does not adapt: that rule alone would lift it to a grey day. So
    // the night is dimmed by the stops the eye gives back: outdoors comes out as the game lights it, lamps do not lose
    // anything. The Night Light setting comes on top of that.
    //
    // The picture is gamma space (no conversion on output), so "dimmed" is always the DISPLAYED value x Factor.
    internal static class NightLight
    {
        private const float MoonlitNight = -5.2f;     // what the meter reads on a clear moonlit night (log2 luminance)
        private const int ForgetAfterFrames = 5;      // not updated for this long = no raid with clouds: no dimming

        private static readonly int FactorId = Shader.PropertyToID("_CloudSixNightLight");
        private static readonly int SmokeAmbientId = Shader.PropertyToID("_TopHorizontSkyColor");

        private static float stops, factor = 1f;
        private static float inLight = 1f;            // the factor the sun / moon light's intensity carries now
        private static int updatedFrame = -1000;

        public static float Sunlight { get; private set; } = 1f;      // the sun's light now, share of full day
        public static float EyeStops { get; private set; }            // what the eye has to give back at this hour

        // The factor in TOD_Sky's colours: it refreshes them only every Light.UpdateInterval (up to 1 s).
        public static float InSkyColors { get; private set; } = 1f;

        public static float Factor => Time.frameCount - updatedFrame > ForgetAfterFrames ? 1f : factor;

        public static void Reset()
        {
            stops = 0f;
            factor = inLight = InSkyColors = Sunlight = 1f;
            EyeStops = 0f;
            updatedFrame = -1000;
            Shader.SetGlobalFloat(FactorId, 1f);   // globals keep their last value, and FogSix reads this one
        }

        // Once a frame, before the exposure is set. eyeAdapts: the eye is running, so it gives the dimming back.
        public static void Update(TOD_Sky tod, bool eyeAdapts)
        {
            Sunlight = SunlightShare(tod);
            float night = 1f - Sunlight;
            EyeStops = eyeAdapts ? FullNightStops() * night : 0f;
            stops = EyeAdaptation.Ease(stops, EyeStops);
            factor = Mathf.Pow(2f, -stops) * Mathf.Pow(Mathf.Max(CloudConfig.NightLightLevel.Value, 0.01f), night);
            updatedFrame = Time.frameCount;

            Shader.SetGlobalFloat(FactorId, factor);
            ToDController timeOfDay = WeatherController.Instance != null ? WeatherController.Instance.TimeOfDayController : null;
            if (timeOfDay != null)
                Shader.SetGlobalColor(SmokeAmbientId, timeOfDay.TopHorizontSkyColor * factor);

            Light light = tod != null && tod.Components != null ? tod.Components.LightSource : null;
            if (light != null && inLight != factor)
            {
                light.intensity *= factor / inLight;
                inLight = factor;
            }
        }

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

        // How far the eye lifts a full night: the brighten limit, unless the eye is set so weak that it would not
        // reach the limit on the dimmed night (target = (daylight - reading) x strength).
        private static float FullNightStops()
        {
            float limit = Mathf.Max(CloudConfig.EyeMaxBrighten.Value, 0f);
            float strength = Mathf.Clamp01(CloudConfig.EyeStrength.Value);
            if (strength >= 0.999f) return limit;
            float belowDaylight = Mathf.Max(CloudConfig.EyeDaylight.Value - MoonlitNight, 0f);
            return Mathf.Min(limit, belowDaylight * strength / (1f - strength));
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

        // ===== The sky's ambient light (spherical harmonics) =====
        // The game's ambient passes show ShownAmbient(SH in the surface's direction) x surface colour. That curve bends,
        // so scaling the SH would dim dark directions too much. Per colour channel, scale + offset put the darkest and
        // the brightest direction exactly at shown x factor.
        private const float BlackAmbient = 0.000836f; // the curve shows nothing up to here
        private static readonly Vector3[] Directions = MakeDirections();
        private static readonly float[] channel = new float[9];

        private static Vector3[] MakeDirections()
        {
            var directions = new Vector3[26];
            int count = 0;
            for (int x = -1; x <= 1; x++)
                for (int y = -1; y <= 1; y++)
                    for (int z = -1; z <= 1; z++)
                        if (x != 0 || y != 0 || z != 0)
                            directions[count++] = new Vector3(x, y, z).normalized;
            return directions;
        }

        public static void DimAmbient(ref SphericalHarmonicsL2 sh)
        {
            float dimmer = Factor;
            if (dimmer == 1f) return;
            for (int color = 0; color < 3; color++)
            {
                for (int term = 0; term < 9; term++)
                    channel[term] = sh[color, term];
                float darkest = float.MaxValue, brightest = BlackAmbient;
                foreach (Vector3 direction in Directions)
                {
                    float value = AmbientToward(direction);
                    darkest = Mathf.Min(darkest, value);
                    brightest = Mathf.Max(brightest, value);
                }
                darkest = Mathf.Clamp(darkest, BlackAmbient, brightest);
                float dimmedDarkest = DimmedAmbient(darkest, dimmer);
                float spread = brightest - darkest;
                float scale = spread > 1e-6f ? (DimmedAmbient(brightest, dimmer) - dimmedDarkest) / spread
                                             : Mathf.Pow(dimmer, 2.4f);
                for (int term = 0; term < 9; term++)
                    sh[color, term] = channel[term] * scale;
                sh[color, 0] += dimmedDarkest - darkest * scale;
            }
        }

        // One channel of the SH toward a direction, as the game's shaders evaluate it (AmbientLight.SetSH packs it).
        private static float AmbientToward(Vector3 direction)
        {
            float x = direction.x, y = direction.y, z = direction.z;
            return channel[0] - channel[6] + channel[1] * y + channel[2] * z + channel[3] * x
                 + channel[4] * x * y + channel[5] * y * z + channel[6] * 3f * z * z + channel[7] * z * x
                 + channel[8] * (x * x - y * y);
        }

        // The SH value that shows dimmer x what this one shows (shown = 1.055 v^(1/2.4) - 0.055).
        private static float DimmedAmbient(float value, float dimmer)
        {
            float shown = Mathf.Max(1.055f * Mathf.Pow(value, 1f / 2.4f) - 0.055f, 0f);
            return Mathf.Pow((shown * dimmer + 0.055f) / 1.055f, 2.4f);
        }

        // ===== The game's own fog =====
        // Its colour is the root of (sky colour + a fixed ordered noise), so the noise is dimmed by the factor squared.
        // The game's 8x8 pattern is not readable: read back once, then rewritten when the factor has moved.
        private static Texture2D ditherSource, ditherDimmed;
        private static Color[] ditherPattern, ditherPixels;
        private static float ditherDimmedBy;

        public static Texture2D DimFogDither(Texture2D pattern)
        {
            float dimmer = InSkyColors;
            if (pattern == null || dimmer == 1f) return pattern;
            if (pattern != ditherSource || ditherDimmed == null)
            {
                RenderTexture active = RenderTexture.active;
                RenderTexture copy = RenderTexture.GetTemporary(pattern.width, pattern.height, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
                Graphics.Blit(pattern, copy);
                RenderTexture.active = copy;
                if (ditherDimmed != null) Object.Destroy(ditherDimmed);
                ditherDimmed = new Texture2D(pattern.width, pattern.height, TextureFormat.RGBAHalf, false, true)
                {
                    name = "CloudSix Fog Dither",
                    filterMode = pattern.filterMode,
                    wrapMode = pattern.wrapMode,
                    hideFlags = HideFlags.HideAndDontSave
                };
                ditherDimmed.ReadPixels(new Rect(0, 0, pattern.width, pattern.height), 0, 0, false);
                RenderTexture.active = active;
                RenderTexture.ReleaseTemporary(copy);
                ditherPattern = ditherDimmed.GetPixels();
                ditherPixels = new Color[ditherPattern.Length];
                ditherSource = pattern;
                ditherDimmedBy = 0f;
            }
            if (Mathf.Abs(dimmer - ditherDimmedBy) > 0.01f * dimmer)
            {
                for (int i = 0; i < ditherPixels.Length; i++)
                    ditherPixels[i] = ditherPattern[i] * (dimmer * dimmer);
                ditherDimmed.SetPixels(ditherPixels);
                ditherDimmed.Apply(false);
                ditherDimmedBy = dimmer;
            }
            return ditherDimmed;
        }
    }
}
