// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using RenderStackStructure.AmbientLightStructure;
using RenderStackStructure.PbrSkyStructure;
using System;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace CloudSix.Source
{
    // What the game's sky says, and dimming the light it has made (CloudFrame, NightLightPatches)
    internal static partial class NightLight
    {
        // GameSky's colours are read before the dimming, the game's own carry this frame's.
        public static Color Undimmed(Color skyColor) => skyColor;
        private static float InSkyColors => Factor;

        // The sun's light now against the same light at full day, 0..1. The game has one directional light: the sun's
        // until it is ~17 deg below the horizon (faded to 0 by then), the moon's after that (GameSky.IsNight), which
        // does not count. The sky fades the intensity (SunVisibility), its gradient the colour (it holds the sun at a
        // few percent up to ~1.5 deg above the horizon). Fog is on both sides, so overcast is not night.
        private static float SunlightShare(TOD_Sky tod)
        {
            if (tod == null) return 1f;
            if (GameSky.IsNight) return 0f;
            bool known = CustomCloudController.LightColors(out Color now, out Color fullDay);
            float most = known ? Strongest(fullDay, GameSky.ClearSky) : 0f;
            if (most < 1e-4f)     // nothing to compare to: by the sun's height, +6 deg -> -6 deg
                return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-6f, 6f, EyeAdaptation.SunDegrees(tod)));
            return Mathf.Clamp01(GameSky.SunVisibility * Strongest(now, GameSky.ClearSky) / most);
        }

        // The strongest channel of a light colour, faded toward grey by the fog as the game does it
        private static float Strongest(Color color, float saturation)
        {
            float grey = (color.r + color.g + color.b) / 3f;
            return Mathf.LerpUnclamped(grey, Mathf.Max(color.r, Mathf.Max(color.g, color.b)), saturation);
        }

        // ===== The game's sky values =====
        // They are dimmed after the game has made them and before it hands them on: to the sun / moon light and to every
        // shader that shows the sky's colours (fog, reflections, other mods read them). The ambient light is made from the
        // full ones and dimmed at the end (DimAmbient).
        private static ColorValues fullColors;
        private static LightSourcesValues fullLight;
        private static float dimmedRed, dimmedLight;
        private static bool skyDimmed;

        // The game has not made new values since: the full ones are put back, so nothing is dimmed twice.
        public static void RestoreSky(PbrSky sky)
        {
            if (!skyDimmed || !GameSky.Is(sky)) return;
            skyDimmed = false;
            if (sky._colorValues._SunSkyColor_k__BackingField.r != dimmedRed || sky._lightSourcesValues._LightIntensity_k__BackingField != dimmedLight) return;
            sky._colorValues = fullColors;
            sky._lightSourcesValues = fullLight;
        }

        public static void DimSky(PbrSky sky)
        {
            float dimmer = Factor;
            if (dimmer == 1f) return;
            ColorValues colors = fullColors = sky._colorValues;
            Dim(colors._SunSkyColor_k__BackingField, dimmer);
            Dim(colors._MoonSkyColor_k__BackingField, dimmer);
            Dim(colors._SunLightColor_k__BackingField, dimmer);
            Dim(colors._MoonLightColor_k__BackingField, dimmer);
            Dim(colors._SunMeshColor_k__BackingField, dimmer);
            Dim(colors._MoonMeshColor_k__BackingField, dimmer);
            Dim(colors._GroundColor_k__BackingField, dimmer);
            Dim(colors._AmbientColor_k__BackingField, dimmer);
            Dim(colors._MoonHaloColor_k__BackingField, dimmer);
            LightSourcesValues light = fullLight = sky._lightSourcesValues;
            GameSky.Writable(light._LightIntensity_k__BackingField) *= dimmer;
            sky._colorValues = colors;
            sky._lightSourcesValues = light;
            dimmedRed = colors._SunSkyColor_k__BackingField.r;
            dimmedLight = light._LightIntensity_k__BackingField;
            skyDimmed = true;
        }

        private static void Dim(in Color gameColor, float dimmer)
        {
            ref Color color = ref GameSky.Writable(gameColor);
            color.r *= dimmer;
            color.g *= dimmer;
            color.b *= dimmer;
        }

        // ===== The game's ambient light =====
        private static readonly int TransparentAmbient = Shader.PropertyToID("_EFT_Ambient");
        private static readonly int SunDirectionId = Shader.PropertyToID("_SunDirection");
        private static readonly int ScatteringBrightness = Shader.PropertyToID("TOD_ScatteringBrightness");
        private static readonly int SpaceBrightness = Shader.PropertyToID("TOD_SpaceBrightness");
        private static Color ambientFromAbove;        // undimmed
        private static float dimmedAmbient;
        private static bool ambientDimmed, sunWritten;

        // After the game's own update: the ambient light it has made and the sky brightness it has set for the shaders
        public static void DimAmbient(PbrSky sky)
        {
            SphericalHarmonicsContainer ambient = sky.HarmonicsContainer;
            Span<float> full = Terms(ref ambient.FullSH);
            if (ambientDimmed && full[0] == dimmedAmbient) return;   // not made anew
            ambientDimmed = false;
            ambientFromAbove = new Color { r = FromAbove(full, 0), g = FromAbove(full, 1), b = FromAbove(full, 2), a = 1f };
            float dimmer = Factor;
            if (dimmer == 1f) return;
            DimAmbient(ref ambient.FullSH);
            DimAmbient(ref ambient.SHWithoutTop);
            sky.HarmonicsContainer = ambient;
            dimmedAmbient = full[0];
            ambientDimmed = true;

            // The game's sky and fog shaders show sqrt(pow(sky colour x scattering brightness, contrast)).
            AtmosphereValues atmosphere = sky._atmosphereValues;
            float contrast = Mathf.Max(atmosphere._Contrast_k__BackingField, 0.1f);
            Shader.SetGlobalFloat(ScatteringBrightness, atmosphere._ScatteringBrightness_k__BackingField * Mathf.Pow(dimmer, 2f / contrast - 1f));
            Shader.SetGlobalFloat(SpaceBrightness, Shader.GetGlobalFloat(SpaceBrightness) * dimmer);
        }

        // The game has just handed its ambient light to the shaders. drawing: the clouds run, so Night Light does too.
        public static void AmbientUpdated(bool drawing)
        {
            float dimmer = drawing ? Factor : 1f;
            if (!drawing && (!sunWritten || !GameSky.HasSky)) return;
            // Glass, particles: the ambient from above, used as it is (no curve).
            if (drawing) Shader.SetGlobalVector(TransparentAmbient, new Vector4 { x = ambientFromAbove.r * dimmer, y = ambientFromAbove.g * dimmer, z = ambientFromAbove.b * dimmer });

            // The ambient pass adds a small fixed light, x (1 - |sun direction y|): the only handle on it. A value set
            // on the material stays there, so it is written at every hour, also while CloudSix is switched off.
            Vector3 sun = GameSky.Sky.SunDirection;
            sunWritten = true;
            var shown = new Vector4 { x = sun.x, y = 1f - (1f - Mathf.Min(Mathf.Abs(sun.y), 1f)) * dimmer, z = sun.z };
            foreach (Material material in CloudView.AmbientMaterials())
                material.SetVector(SunDirectionId, shown);
        }

        // 9 numbers a colour channel: red, green, blue
        private static Span<float> Terms(ref SphericalHarmonicsL2 sh) =>
            MemoryMarshal.Cast<SphericalHarmonicsL2, float>(MemoryMarshal.CreateSpan(ref sh, 1));

        private static float FromAbove(Span<float> terms, int color) =>
            terms[color * 9] + terms[color * 9 + 1] - terms[color * 9 + 6] - terms[color * 9 + 8];
    }
}
