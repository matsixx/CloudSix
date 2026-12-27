// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using System;
using EFT.Weather;
using UnityEngine;
using UnityEngine.Rendering;

namespace CloudSix.Source
{
    // The game's snow on the ground, and reading textures
    internal static partial class GroundAlbedo
    {
        private static int _snowTexture, _noiseTexture;
        private static float _snowAlbedo;
        private static Color32[] _noise;

        static partial void ForgetSnow()
        {
            _snowTexture = _noiseTexture = 0;
            _noise = null;
        }

        private static float WithSnow(float ground, out float cover)
        {
            cover = 0f;
            ISeasonsController season = Seasons.Controller;
            RainController rain = WeatherController.Instance != null ? WeatherController.Instance.RainController : null;
            SnowWetRenderer snow = rain != null ? rain._snowWetRenderer : null;
            if (_failed || season == null || season.Status == ESeasonStatus.Summer || snow == null || !snow.isActiveAndEnabled
                || snow.Wetting <= 0f || snow.Opaqueness <= 0f || snow.AlbedoTex == null) return ground;

            if (snow.AlbedoTex.GetInstanceID() != _snowTexture)
            {
                _snowTexture = snow.AlbedoTex.GetInstanceID();
                Read(snow.AlbedoTex, -1, pixels => _snowAlbedo = Albedo(pixels));
            }
            if (!snow.WinterShow && snow.NoiseMap != null && snow.NoiseMap.GetInstanceID() != _noiseTexture)
            {
                _noiseTexture = snow.NoiseMap.GetInstanceID();
                Read(snow.NoiseMap, -1, pixels => _noise = pixels);
            }
            if (_reading > 0) return ground;

            cover = snow.WinterShow ? CoverAt(snow, snow.Wetting * snow.Wetting) : SpringCover(snow);
            return Mathf.Lerp(ground, _snowAlbedo, cover);
        }

        // Early spring's patches: the game multiplies the snow by three noises of different sizes. Averaged over places.
        private static float SpringCover(SnowWetRenderer snow)
        {
            if (_noise == null) return 0f;
            float sum = 0f;
            int count = _noise.Length;
            for (int i = 0; i < count; i++)
            {
                Vector3 noise = new Vector3(_noise[i].r, _noise[(i * 7 + 1031) % count].g, _noise[(i * 13 + 2503) % count].b) / 255f;
                sum += CoverAt(snow, snow.Wetting * Vector3.Dot(snow.SpringSnowFactor, noise));
            }
            return sum / count;
        }

        // The game's own rule (shader Hidden/Snowy) for level ground under open sky. 0.32 / 0.26 = its fine noise at its average.
        private static float CoverAt(SnowWetRenderer snow, float fallen)
        {
            fallen = Mathf.Clamp01(fallen);
            fallen *= fallen;
            float lies = Mathf.Clamp01(fallen * (1f - snow.WetAngleMin) / Mathf.Max(snow.WetAngleMax - snow.WetAngleMin, 0.001f));
            float edge = (1f - snow.WetAngleMin) / Mathf.Max(snow.SnowTransition, 0.001f);
            if (snow.WinterShow) edge = Mathf.Clamp01(edge);
            return Mathf.Clamp01(lies * Mathf.Clamp01(Mathf.Lerp(0.32f, 0.26f, fallen) + 2f * lies - 1f) * edge * snow.Opaqueness);
        }

        // The textures hold display values (the game works in gamma space): made linear first.
        private static float Albedo(Color32[] pixels)
        {
            float sum = 0f;
            foreach (Color32 pixel in pixels)
            {
                Color linear = ((Color)pixel).linear;
                sum += 0.2126f * linear.r + 0.7152f * linear.g + 0.0722f * linear.b;
            }
            return sum / pixels.Length;
        }

        // Shrinks a texture (one slice of an array, -1 = a plain texture) on the GPU and hands over its pixels a few frames later.
        private static void Read(Texture source, int slice, Action<Color32[]> done)
        {
            RenderTexture small = RenderTexture.GetTemporary(ReadSize, ReadSize, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            if (slice >= 0) Graphics.Blit(source, small, slice, 0);
            else Graphics.Blit(source, small);
            int raid = _raid;
            _reading++;
            AsyncGPUReadback.Request(small, 0, TextureFormat.RGBA32, answer =>
            {
                RenderTexture.ReleaseTemporary(small);
                if (raid != _raid) return;
                _reading--;
                if (answer.hasError) Fail("the GPU did not answer");
                else done(answer.GetData<Color32>().ToArray());
            });
        }
    }
}
