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
using UnityEngine;

namespace CloudSix.Source
{
    // How much light the ground sends back up, read off the raid's own ground: the brightness of every ground texture the
    // season loaded (the terrain material's _Diffuse array), by how much of the terrains each covers, with the game's snow
    // on top (SPT 4.1). "Ground Albedo" is the most it can be.
    internal static partial class GroundAlbedo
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

        static partial void ForgetSnow();

        private static void Forget(int raid)
        {
            _raid = raid;
            _nextCheck = 0f;
            _shown = _ground = _target = -1f;
            _failed = false;
            _logged = null;
            ForgetSnow();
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
                var maps = data.alphamapTextures;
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
