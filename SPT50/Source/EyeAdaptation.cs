// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using RenderStackStructure.Core;
using RenderStackStructure.ImageEffects.AutoexposureStructure;
using System;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace CloudSix.Source
{
    // Metering before the game's exposure step, and steering that step
    internal static partial class EyeAdaptation
    {
        private const float DirectInterval = 0.3f;                 // s between readings that make the CPU wait

        // (BuiltinRenderTextureType.Depth, copied from, gives no depth on this deferred camera)
        private static readonly RenderTargetIdentifier DepthTexture = new RenderTargetIdentifier(BuiltinRenderTextureType.ResolvedDepth);
        private static RenderTexture cellRT;
        private static float exposure;

        // Once a frame, before the cameras draw. steersGame: the picture has the exposure step CloudSix steers.
        public static void UpdateExposure(bool steersGame)
        {
            if (steersGame && Active)
            {
                exposure = Update();   // updates NightLight too
                return;
            }
            exposure = CloudConfig.WorldExposure.Value;
            NightLight.Update(EngineCalls.Sky(), false);
        }

        // The game applies clamp(its own exposure, lower, upper), so lower = upper pins it to ours.
        public static void SetLimits(Autoexposure game)
        {
            Material compose = game._composeMaterial;
            compose.SetFloat(Autoexposure.ExposureLowerLimitId, exposure);
            compose.SetFloat(Autoexposure.ExposureUpperLimitId, exposure);
        }

        // Called before the game's exposure step with the HDR frame it is about to expose. Once per frame, and only while
        // no readback is outstanding.
        public static void Meter(ImageEffectContext context)
        {
            RenderTexture source = context.Source;
            if (!Active || source == null)
                return;
            if (pending)
            {
                if (Time.unscaledTime - pendingSince < LostAfter)
                    return;
                pending = false;          // never answered: give it up (a late answer has an old generation)
            }
            if (Time.frameCount == lastMeterFrame || (GpuReadback.Direct && Time.unscaledTime - pendingSince < DirectInterval))
                return;
            lastMeterFrame = Time.frameCount;

            if (meterRT == null)
            {
                meterRT = new RenderTexture(MeterW, MeterH, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
                {
                    name = "CloudSix Exposure Meter",
                    useMipMap = true,
                    autoGenerateMips = false,
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                    hideFlags = HideFlags.HideAndDontSave
                };
                cellRT = new RenderTexture(CellW, CellH, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
                {
                    name = "CloudSix Exposure Meter Cells",
                    hideFlags = HideFlags.HideAndDontSave
                };
                depthRT = new RenderTexture(CellW, CellH, 0, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear)
                {
                    name = "CloudSix Exposure Meter Depth",
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    hideFlags = HideFlags.HideAndDontSave
                };
            }
            if (!cellRT.IsCreated()) cellRT.Create();   // a copy's target is not made on its own

            CommandBuffer buffer = context.CommandBuffer;
            var meterTarget = new RenderTargetIdentifier(meterRT);
            buffer.Blit(source, meterTarget);
            buffer.GenerateMips(meterTarget);
            buffer.CopyTexture(meterTarget, 0, MeterMip, new RenderTargetIdentifier(cellRT), 0, 0);
            buffer.Blit(DepthTexture, new RenderTargetIdentifier(depthRT));

            Camera cam = context.Camera;
            float near = cam.nearClipPlane, far = Mathf.Max(cam.farClipPlane, 1f);
            skyRaw = 0.02f * near / far;   // beyond 98 % of the far plane
            gunRaw = RawDepth(GunReach, near, far);
            maskRaw = RawDepth(MaskNearPlanes * near, near, far);
            LogMeterSetupOnChange(source, cam);

            pending = true;
            pendingSince = Time.unscaledTime;
            requestFailed = false;
            pendingParts = 2;
            int g = ++generation;
            ReadbackAnswers answer = readbackAnswers[g & (ReadbackAnswerSlots - 1)];
            answer.Generation = g;
            GpuReadback.Request(buffer, cellRT, answer.Color);
            GpuReadback.Request(buffer, depthRT, answer.Depth);
        }

        // One reading's two answers, bound once (a lambda per request was a closure each, every reading). A ring of
        // them, so an answer that comes after its reading was given up still carries its own, old generation.
        private const int ReadbackAnswerSlots = 4;   // a power of two
        private sealed class ReadbackAnswers
        {
            public int Generation;
            public readonly GpuReadback.PixelsReady Color, Depth;

            public ReadbackAnswers()
            {
                Color = pixels => OnColor(pixels, Generation);
                Depth = pixels => OnDepth(pixels, Generation);
            }
        }
        private static readonly ReadbackAnswers[] readbackAnswers =
            { new ReadbackAnswers(), new ReadbackAnswers(), new ReadbackAnswers(), new ReadbackAnswers() };

        // The meter's input sizes, logged (EyeLog) when they change; compared as numbers, no string a reading.
        private static int meterSourceWidth = -1, meterSourceHeight, meterCameraWidth, meterCameraHeight;

        private static void LogMeterSetupOnChange(RenderTexture source, Camera cam)
        {
            int cameraWidth = cam.pixelWidth, cameraHeight = cam.pixelHeight;
            if (source.width == meterSourceWidth && source.height == meterSourceHeight && cameraWidth == meterCameraWidth && cameraHeight == meterCameraHeight)
                return;
            meterSourceWidth = source.width;
            meterSourceHeight = source.height;
            meterCameraWidth = cameraWidth;
            meterCameraHeight = cameraHeight;
            if (CloudConfig.EyeLog.Value)
                Plugin.MyLog.LogInfo($"[CloudSix] Eye adaptation meter: source {source.width}x{source.height}, camera {cameraWidth}x{cameraHeight}");
        }

        private static void OnColor(ReadOnlySpan<byte> pixels, int g)
        {
            if (!pending || g != generation)
                return;
            ReadOnlySpan<Half> values = MemoryMarshal.Cast<byte, Half>(pixels);
            if (values.Length != cellColor.Length)
                requestFailed = true;
            else
                for (int i = 0; i < cellColor.Length; i++) cellColor[i] = (float)values[i];
            PartDone();
        }

        private static void OnDepth(ReadOnlySpan<byte> pixels, int g)
        {
            if (!pending || g != generation)
                return;
            ReadOnlySpan<float> values = MemoryMarshal.Cast<byte, float>(pixels);
            if (values.Length != cellDepth.Length)
                requestFailed = true;
            else
                values.CopyTo(cellDepth);
            PartDone();
        }

        // It is asked for every time. The gun is always in view: the same value everywhere is no depth.
        private static bool depthRequested
        {
            get
            {
                for (int i = 1; i < CellN; i++)
                    if (cellDepth[i] != cellDepth[0]) return true;
                return false;
            }
        }
    }
}
