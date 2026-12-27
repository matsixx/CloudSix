// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace CloudSix.Source
{
    // Metering in Prism's exposure step
    internal static partial class EyeAdaptation
    {
        private static PrismEffects prism;
        private static bool depthRequested;

        // The camera's Prism, cached (was two GetComponent calls a frame). Logs its shipped exposure values once.
        public static PrismEffects PrismFor(Camera cam)
        {
            if (prism == null && cam != null)
            {
                prism = cam.GetComponent<PrismEffects>();
                if (prism != null)
                    Plugin.LogDetail($"[CloudSix] Prism exposure as found: useExposure={prism.useExposure} middleGrey={prism.exposureMiddleGrey:0.###} " +
                                         $"limits=[{prism.exposureLowerLimit:0.###}, {prism.exposureUpperLimit:0.###}] speed={prism.exposureSpeed:0.###}");
            }
            return prism;
        }

        // Prism applies exposure = clamp(middleGrey / average, lower, upper), so lower = upper pins it to our value. The
        // game's limits are kept for when CloudSix is switched off.
        private static PrismEffects pinned;
        private static float pinnedTo, gameLowerLimit, gameUpperLimit;

        public static void PinExposure(PrismEffects target, float exposure)
        {
            if (target != pinned || target.exposureLowerLimit != pinnedTo || target.exposureUpperLimit != pinnedTo)
            {
                pinned = target;
                gameLowerLimit = target.exposureLowerLimit;
                gameUpperLimit = target.exposureUpperLimit;
            }
            pinnedTo = exposure;
            target.exposureLowerLimit = exposure;
            target.exposureUpperLimit = exposure;
        }

        public static void ReturnExposure()
        {
            if (pinned != null)
            {
                pinned.exposureLowerLimit = gameLowerLimit;
                pinned.exposureUpperLimit = gameUpperLimit;
            }
            pinned = null;
        }

        // Called from Prism's own metering step with the HDR frame it is about to measure. Once per frame (the
        // first eye in VR), and only while no readback is outstanding.
        public static void Meter(PrismEffects instance, RenderTexture source)
        {
            if (!Active || instance == null || instance != prism || source == null)
                return;
            if (pending)
            {
                if (Time.unscaledTime - pendingSince < LostAfter)
                    return;
                pending = false;          // never answered: give it up (a late answer has an old generation)
            }
            if (Time.frameCount == lastMeterFrame)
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
                    wrapMode = TextureWrapMode.Clamp
                };
                depthRT = new RenderTexture(CellW, CellH, 0, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear)
                {
                    name = "CloudSix Exposure Meter Depth",
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp
                };
            }

            var prevActive = RenderTexture.active;
            Graphics.Blit(source, meterRT);
            meterRT.GenerateMips();

            Texture depthTex = Shader.GetGlobalTexture(Id("_CameraDepthTexture"));
            depthRequested = depthTex != null;
            if (depthRequested)
            {
                Graphics.Blit(depthTex, depthRT);
                Camera cam = instance.GetComponent<Camera>();
                float near = cam != null ? cam.nearClipPlane : 0.01f, far = Mathf.Max(cam != null ? cam.farClipPlane : 1000f, 1f);
                skyRaw = 0.02f * near / far;   // beyond 98 % of the far plane
                gunRaw = RawDepth(GunReach, near, far);
                maskRaw = RawDepth(MaskNearPlanes * near, near, far);
                LogMeterSetupOnChange(source, depthTex, cam);
            }
            RenderTexture.active = prevActive;

            pending = true;
            pendingSince = Time.unscaledTime;
            requestFailed = false;
            pendingParts = depthRequested ? 2 : 1;
            int g = ++generation;
            ReadbackAnswers answer = readbackAnswers[g & (ReadbackAnswerSlots - 1)];
            answer.Generation = g;
            AsyncGPUReadback.Request(meterRT, MeterMip, TextureFormat.RGBAFloat, answer.Color);
            if (depthRequested)
                AsyncGPUReadback.Request(depthRT, 0, TextureFormat.RFloat, answer.Depth);
        }

        // One reading's two answers, bound once (a lambda per request was a closure each, every reading). A ring of
        // them, so an answer that comes after its reading was given up still carries its own, old generation.
        private const int ReadbackAnswerSlots = 4;   // a power of two
        private sealed class ReadbackAnswers
        {
            public int Generation;
            public readonly Action<AsyncGPUReadbackRequest> Color, Depth;

            public ReadbackAnswers()
            {
                Color = request => OnColor(request, Generation);
                Depth = request => OnDepth(request, Generation);
            }
        }
        private static readonly ReadbackAnswers[] readbackAnswers =
            { new ReadbackAnswers(), new ReadbackAnswers(), new ReadbackAnswers(), new ReadbackAnswers() };

        // The meter's input sizes, logged (EyeLog) when they change; compared as numbers, no string a reading.
        private static int meterSourceWidth = -1, meterSourceHeight, meterDepthWidth, meterDepthHeight, meterCameraWidth, meterCameraHeight;
        private static Rect meterCameraRect;
        private static bool meterHasCamera, meterStereo;

        private static void LogMeterSetupOnChange(RenderTexture source, Texture depthTex, Camera cam)
        {
            bool hasCamera = cam != null;
            int cameraWidth = hasCamera ? cam.pixelWidth : 0, cameraHeight = hasCamera ? cam.pixelHeight : 0;
            Rect cameraRect = hasCamera ? cam.rect : default;
            bool stereo = hasCamera && cam.stereoEnabled;
            if (source.width == meterSourceWidth && source.height == meterSourceHeight && depthTex.width == meterDepthWidth &&
                depthTex.height == meterDepthHeight && hasCamera == meterHasCamera && cameraWidth == meterCameraWidth &&
                cameraHeight == meterCameraHeight && cameraRect == meterCameraRect && stereo == meterStereo)
                return;
            meterSourceWidth = source.width;
            meterSourceHeight = source.height;
            meterDepthWidth = depthTex.width;
            meterDepthHeight = depthTex.height;
            meterHasCamera = hasCamera;
            meterCameraWidth = cameraWidth;
            meterCameraHeight = cameraHeight;
            meterCameraRect = cameraRect;
            meterStereo = stereo;
            if (CloudConfig.EyeLog.Value)
                Plugin.MyLog.LogInfo($"[CloudSix] Eye adaptation meter: source {source.width}x{source.height}, depth {depthTex.width}x{depthTex.height}, " +
                                     $"camera {(hasCamera ? cameraWidth + "x" + cameraHeight + " rect " + cameraRect : "none")}, stereo {stereo}");
        }

        private static void OnColor(AsyncGPUReadbackRequest r, int g) => Received(r, g, cellColor);
        private static void OnDepth(AsyncGPUReadbackRequest r, int g) => Received(r, g, cellDepth);

        private static void Received(AsyncGPUReadbackRequest r, int g, float[] into)
        {
            if (!pending || g != generation)
                return;
            if (r.hasError)
                requestFailed = true;
            else
            {
                var d = r.GetData<float>();
                if (d.Length == into.Length)
                    d.CopyTo(into);
                else
                    requestFailed = true;
            }
            PartDone();
        }
    }
}
