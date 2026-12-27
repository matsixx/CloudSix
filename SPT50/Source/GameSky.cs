// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using EFT.Weather;
using RenderStackStructure.Core;
using RenderStackStructure.PbrSkyStructure;
using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace CloudSix.Source
{
    // The game's sky and weather, read once a frame before Night Light dims the sky's colours.
    internal static class GameSky
    {
        private const float SunGone = 0.1f;   // the sun's share below which the game lights the map with the moon

        public static PbrSky Sky { get; private set; }
        public static Light Sun { get; private set; }               // also the moon's light at night
        public static Vector3 SunDirection { get; private set; }    // world space, toward it
        public static Vector3 MoonDirection { get; private set; }
        public static Color SunSkyColor { get; private set; }
        public static Color MoonSkyColor { get; private set; }
        public static Color SunLightColor { get; private set; }
        public static Color MoonLightColor { get; private set; }
        public static Color SunMeshColor { get; private set; }
        public static Color MoonMeshColor { get; private set; }
        public static float ClearSky { get; private set; }          // 1 = no fog, 0 = closed sky
        public static float SunVisibility { get; private set; }     // by the sun's height only, not the weather
        public static bool IsNight { get; private set; }
        public static bool HasSky => Sky != null;

        public static IntPtr Weather { get; private set; }          // the game's object it comes from
        public static float Cloudiness { get; private set; } = -1f; // -1..1
        public static Vector2 Wind { get; private set; }

        public static void Read(PbrSky sky)
        {
            Sky = sky;
            Sun = sky.Sun;
            SunDirection = sky.SunDirection;
            MoonDirection = sky.MoonDirection;
            ClearSky = sky.ClearSky;
            ColorValues colors = sky._colorValues;
            SunSkyColor = colors._SunSkyColor_k__BackingField;
            MoonSkyColor = colors._MoonSkyColor_k__BackingField;
            SunLightColor = colors._SunLightColor_k__BackingField;
            MoonLightColor = colors._MoonLightColor_k__BackingField;
            SunMeshColor = colors._SunMeshColor_k__BackingField;
            MoonMeshColor = colors._MoonMeshColor_k__BackingField;
            float sunShare = colors._LerpValue_k__BackingField;
            SunVisibility = Mathf.Clamp01((sunShare - SunGone) / (1f - SunGone));
            IsNight = sunShare <= SunGone;
            ReadWeather();
        }

        // Moon Orbit Mode "OppositeToSun": SPT 5.0's sky only knows the moon's real orbit, so its moon is moved over, and
        // what the game made from its height (light, halo) is made again.
        public static void PinMoon(PbrSky sky)
        {
            SunValues sun = sky.SunValues;
            MoonValues moon = sky.MoonValues;
            Vector3 from = sky.MoonDirection, sunDirection = sky.SunDirection;
            var to = new Vector3 { x = -sunDirection.x, y = -sunDirection.y, z = -sunDirection.z };
            Writable(moon._Moon_theta_k__BackingField) = sun._Sun_theta_k__BackingField - Mathf.PI;
            Writable(moon._Moon_phi_k__BackingField) = sun._Sun_phi_k__BackingField;
            Writable(moon._MoonMatrix_k__BackingField) = Matrix4x4.Rotate(Quaternion.FromToRotation(from, to)) * moon._MoonMatrix_k__BackingField;
            sky.MoonValues = moon;
            sky.MoonDirection = to;

            ColorValues colors = sky._colorValues;
            float time = 1f - colors._LerpValue_k__BackingField;
            float up = Mathf.Clamp01((90f + moon._Moon_theta_k__BackingField * Mathf.Rad2Deg) / 5f);
            float shines = Mathf.Clamp01(sky.ClearSky * up);
            NightParameters night = sky.Profile._nightParameters;
            Writable(colors._MoonLightColor_k__BackingField) = Scaled(night._lightColor.Evaluate(time), shines);
            Writable(colors._MoonHaloColor_k__BackingField) = Scaled(sky.Profile._moon._haloColor.Evaluate(time), 0.25f * up);
            Writable(colors._MoonVisibility_k__BackingField) = shines;
            sky._colorValues = colors;

            LightSourcesValues light = sky._lightSourcesValues;
            Writable(light._MoonDirection_k__BackingField) = new Vector4 { x = to.x, y = to.y, z = to.z, w = light._MoonDirection_k__BackingField.w };
            if (light._IsNight_k__BackingField)
            {
                Writable(light._LightDirection_k__BackingField) = light._MoonDirection_k__BackingField;
                Writable(light._LightIntensity_k__BackingField) = night._lightIntensity * shines;
            }
            sky._lightSourcesValues = light;
        }

        // The weather the game makes its light from (sun, moon, sky colours, ambient light): 0 clear .. 1 overcast, whatever
        // clouds are drawn. Returns the one it had.
        public static float SetCoverage(PbrSky sky, float coverage)
        {
            VolumeValue<SkySettings> weather = sky._sky.Value;
            SkySettings settings = weather._current;
            float before = settings.Coverage;
            settings.Coverage = coverage;
            weather._current = settings;
            return before;
        }

        // The game's value structs come over with read-only fields. For a copy of one, before it is given back.
        public static ref T Writable<T>(in T field) => ref Unsafe.AsRef(in field);

        private static Color Scaled(Color color, float factor) =>
            new Color { r = color.r * factor, g = color.g * factor, b = color.b * factor, a = color.a };

        // Also before the first sky update: the raid's cloud heights follow the weather it starts with.
        public static bool ReadWeather()
        {
            IWeatherCurve curve = WeatherController.Instance?.WeatherCurve;
            if (curve == null) return false;
            Weather = curve.Pointer;
            Cloudiness = curve.Cloudiness;
            Wind = curve.Wind;
            return true;
        }

        public static void Forget()
        {
            Sky = null;
            Sun = null;
        }

        public static bool Is(PbrSky sky) => Sky != null && Sky.Pointer == sky.Pointer;
    }
}
