// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using RenderStackStructure.Core;
using RenderStackStructure.SnowStructure;
using System;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace CloudSix.Source
{
    // The game's snow on the ground, and reading textures
    internal static partial class GroundAlbedo
    {
        private static readonly CommandBuffer _buffer = new CommandBuffer { name = "CloudSix Ground" };

        // SPT 5.0's own files have no snow layer. A map that brings one is brighter than its textures say.
        private static bool _saidSnow;

        private static float WithSnow(float ground, out float cover)
        {
            cover = 0f;
            ReportSnow();
            return ground;
        }

        private static void ReportSnow()
        {
            if (_saidSnow || RenderStackInstance.Instance == null) return;
            var features = RenderStackInstance.Instance._features?._features;
            for (int i = 0; features != null && i < features.Count; i++)
            {
                Snow snow = features[i].TryCast<Snow>();
                if (snow == null || snow.Amount <= 0f) continue;
                _saidSnow = true;
                Plugin.MyLog.LogInfo($"[CloudSix] This map has a snow layer (amount {snow.Amount:0.00}): Ground Albedo does not count it.");
            }
        }

        // The textures hold display values (the game works in gamma space): made linear first.
        private static float Albedo(Color32[] pixels)
        {
            float sum = 0f;
            foreach (Color32 pixel in pixels)
            {
                sum += 0.2126f * ToLinear[pixel.r] + 0.7152f * ToLinear[pixel.g] + 0.0722f * ToLinear[pixel.b];
            }
            return sum / pixels.Length;
        }

        private static readonly float[] ToLinear = MakeToLinear();

        private static float[] MakeToLinear()
        {
            float[] linear = new float[256];
            for (int i = 0; i < linear.Length; i++)
            {
                float shown = i / 255f;
                linear[i] = shown <= 0.04045f ? shown / 12.92f : Mathf.Pow((shown + 0.055f) / 1.055f, 2.4f);
            }
            return linear;
        }

        // Shrinks a texture (one slice of an array, -1 = a plain texture) on the GPU and hands over its pixels a few frames later.
        private static void Read(Texture source, int slice, Action<Color32[]> done)
        {
            RenderTexture small = RenderTexture.GetTemporary(ReadSize, ReadSize, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var from = new RenderTargetIdentifier(source);
            var to = new RenderTargetIdentifier(small);
            int raid = _raid;
            _reading++;
            _buffer.Clear();
            if (slice >= 0) _buffer.Blit(from, to, slice, 0);
            else _buffer.Blit(from, to);
            GpuReadback.Request(_buffer, small, bytes =>
            {
                RenderTexture.ReleaseTemporary(small);
                if (raid != _raid) return;
                _reading--;
                if (bytes.Length != ReadSize * ReadSize * 4) Fail("the GPU did not answer");
                else done(MemoryMarshal.Cast<byte, Color32>(bytes).ToArray());
            });
            Graphics.ExecuteCommandBuffer(_buffer);
        }
    }
}
