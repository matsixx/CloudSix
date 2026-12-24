// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.Weather;
using UnityEngine;
using UnityEngine.Rendering;

namespace CloudSix.Source
{
    // How much light the ground sends back up, read off the raid's own ground: the brightness of every ground texture the
    // season loaded (the terrain material's _Diffuse array), by how much of the terrains each covers, with the game's snow
    // on top. "Ground Albedo" is the most it can be.
    internal static class GroundAlbedo
    {
        private const float TownGround = 0.15f;      // asphalt and concrete, for the maps without a terrain
        private const float CheckSeconds = 2f;
        private const float SnowReadSeconds = 0.25f;
        private const float EasePerSecond = 0.05f;
        private const int ReadSize = 64;

        private static readonly int DiffuseId = Shader.PropertyToID("_Diffuse");

        // Ids only: a kept reference would hold the map's textures in memory after the raid.
        private static int _raid;
        private static float _nextCheck, _ground = -1f, _target = -1f, _shown = -1f;
        private static bool _failed;
        private static string _logged;

        private sealed class Ground
        {
            internal int Layers;          // the texture array it is drawn with
            internal float Area;
            internal float[] Cover;       // how much of it each layer covers
        }

        private static readonly Dictionary<int, Ground> _terrains = new Dictionary<int, Ground>();
        private static readonly Dictionary<int, float[]> _layerAlbedo = new Dictionary<int, float[]>();    // by texture array: one array a season
        private static int _reading;

        private static int _snowTexture, _noiseTexture;
        private static float _snowAlbedo;
        private static Color32[] _noise;

        internal static float Value
        {
            get
            {
                float most = CloudConfig.AtmGroundAlbedo.Value;
                return CloudConfig.GroundFromSeason.Value && _shown >= 0f ? Mathf.Min(_shown * CloudConfig.GroundBrightness.Value, most) : most;
            }
        }

        // Once a frame, before the clouds and the sky take the value.
        internal static void Update()
        {
            GameWorld world = Singleton<GameWorld>.Instance;
            int raid = world != null ? world.GetInstanceID() : 0;
            if (raid != _raid) Forget(raid);
            // (before the season is set the terrains still wear the summer material)
            if (raid == 0 || Seasons.Controller == null || !CloudConfig.GroundFromSeason.Value) return;

            if (Time.unscaledTime >= _nextCheck)
            {
                _nextCheck = Time.unscaledTime + CheckSeconds;
                if (!_failed)
                {
                    try { ReadTerrains(); }
                    catch (Exception e) { Fail(e.Message); }
                }
                if (_reading == 0) _ground = Average();
                if (_reading == 0 && _ground >= 0f)
                {
                    float withSnow = WithSnow(_ground, out float snowCover);
                    if (_reading > 0) _nextCheck = Time.unscaledTime + SnowReadSeconds;   // it has just started reading the snow
                    else
                    {
                        _target = withSnow;
                        Log(snowCover);
                    }
                }
            }
            if (_target < 0f) return;   // nothing shown until everything is read
            _shown = _shown < 0f ? _target : Mathf.MoveTowards(_shown, _target, EasePerSecond * Time.unscaledDeltaTime);
        }

        private static void Forget(int raid)
        {
            _raid = raid;
            _nextCheck = 0f;
            _shown = _ground = _target = -1f;
            _failed = false;
            _logged = null;
            _snowTexture = _noiseTexture = 0;
            _noise = null;
            _reading = 0;
            _terrains.Clear();
            _layerAlbedo.Clear();
        }

        private static void ReadTerrains()
        {
            foreach (Terrain terrain in Terrain.activeTerrains)
            {
                TerrainData data = terrain.terrainData;
                Material material = terrain.materialTemplate;
                if (data == null || data.alphamapLayers == 0 || material == null || !material.HasProperty(DiffuseId)) continue;   // (the grass-only terrains have no layers)
                if (!(material.GetTexture(DiffuseId) is Texture2DArray layers)) continue;

                int layersId = layers.GetInstanceID();
                if (!_layerAlbedo.TryGetValue(layersId, out float[] albedo) || (_reading == 0 && NotLoaded(albedo)))
                {
                    albedo = _layerAlbedo[layersId] = new float[layers.depth];
                    for (int slice = 0; slice < layers.depth; slice++)
                    {
                        int layer = slice;
                        Read(layers, slice, pixels => albedo[layer] = Albedo(pixels));
                    }
                }
                if (_terrains.TryGetValue(terrain.GetInstanceID(), out Ground known))
                {
                    known.Layers = layersId;
                    continue;
                }
                Texture2D[] maps = data.alphamapTextures;
                float[] cover = new float[maps.Length * 4];
                _terrains[terrain.GetInstanceID()] = new Ground { Layers = layersId, Area = data.size.x * data.size.z, Cover = cover };
                for (int i = 0; i < maps.Length; i++)
                {
                    int first = i * 4;
                    Read(maps[i], -1, pixels =>
                    {
                        long r = 0, g = 0, b = 0, a = 0;
                        foreach (Color32 pixel in pixels) { r += pixel.r; g += pixel.g; b += pixel.b; a += pixel.a; }
                        float share = 1f / (255f * pixels.Length);
                        cover[first] = r * share; cover[first + 1] = g * share; cover[first + 2] = b * share; cover[first + 3] = a * share;
                    });
                }
            }
        }

        // Early in the raid's loading a texture array reads all black: read again at the next check.
        private static bool NotLoaded(float[] albedo) => Array.TrueForAll(albedo, value => value < 0.001f);

        // -1 = not known yet
        private static float Average()
        {
            float sum = 0f, area = 0f;
            if (!_failed)
                foreach (Ground ground in _terrains.Values)
                {
                    float[] albedo = _layerAlbedo[ground.Layers];
                    if (NotLoaded(albedo)) return -1f;
                    for (int i = 0; i < ground.Cover.Length && i < albedo.Length; i++)
                    {
                        float covered = ground.Cover[i] * ground.Area;
                        sum += covered * albedo[i];
                        area += covered;
                    }
                }
            return area > 0f ? sum / area : TownGround;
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

        private static void Fail(string why)
        {
            if (!_failed) Plugin.MyLog.LogWarning($"[CloudSix] The ground's colours could not be read ({why}): Ground Albedo uses {TownGround:0.00} this raid.");
            _failed = true;
            _ground = TownGround;
        }

        private static void Log(float snowCover)
        {
            if (_shown != _target) return;   // still easing
            string line = $"[CloudSix] Ground Albedo {Value:0.00} at most {CloudConfig.AtmGroundAlbedo.Value:0.00}: {(Seasons.Controller != null ? Seasons.Controller.Status.ToString() : "no season")}, "
                + (_terrains.Count > 0 ? $"{_terrains.Count} terrains" : "no terrain") + $" {_ground:0.000}, snow on {snowCover:P0} -> {_target:0.000}";
            if (line == _logged) return;
            _logged = line;
            Plugin.LogDetail(line);
        }
    }
}
