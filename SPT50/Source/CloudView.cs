// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using EFT.CameraControl;
using RenderStackStructure.AmbientLightStructure;
using RenderStackStructure.Core;
using RenderStackStructure.ImageEffects.AutoexposureStructure;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using GameBloom = RenderStackStructure.ImageEffects.UltimateBloomStructure.UltimateBloom;

namespace CloudSix.Source
{
    // One camera of the game that shows the clouds (the main one and the scope's), with its command buffer.
    internal sealed class CloudView
    {
        private const string MainCameraType = "MainCamera", ScopeCameraType = "OpticCamera";
        // The game's slot (RenderStack injection point) its own sky and clouds use too
        private const string PointClouds = "BeforeImageEffectsOpaque";
        private const int MostErrors = 20;

        private static readonly Dictionary<IntPtr, CloudView> Views = new Dictionary<IntPtr, CloudView>();

        // The raid's main camera, from its first picture on
        public static CloudView Main { get; private set; }

        public Camera Camera { get; private set; }
        public bool IsScope { get; private set; }
        public bool HasExposure => _exposure != IntPtr.Zero;

        private readonly CameraRenderer _cameraRenderer;
        private readonly CommandBuffer _buffer = new CommandBuffer();
        private FeatureContext _context;
        private InjectionPoint _pointClouds;
        private OpticCameraUpdaterRs _scopeUpdater;
        private AmbientLightRenderer _ambient;
        private IntPtr _exposure, _bloom;
        private bool _idle, _isMenu, _attached;
        private int _errors;

        private CloudView(CameraRenderer cameraRenderer)
        {
            _cameraRenderer = cameraRenderer;
        }

        // Every frame, right before the camera of this renderer draws
        public static void PreRender(CameraRenderer cameraRenderer)
        {
            if (!Views.TryGetValue(cameraRenderer.Pointer, out CloudView view))
                Views[cameraRenderer.Pointer] = view = new CloudView(cameraRenderer);
            if (view._idle) return;
            try
            {
                if (view._context == null) view.Setup();
                if (!view._idle) view.Update();
            }
            catch (Exception exception)
            {
                view.Fail(exception);
            }
        }

        public static void Release(CameraRenderer cameraRenderer)
        {
            if (!Views.Remove(cameraRenderer.Pointer, out CloudView view)) return;
            if (Main == view) Main = null;
            try
            {
                view.Detach();
                view._buffer.Release();
            }
            catch (Exception exception)
            {
                // Never keep the game from cleaning up its own renderer
                Plugin.MyLog.LogWarning("[CloudSix] Clean-up: " + exception.Message);
            }
        }

        // The exposure step whose limits CloudSix sets
        public static bool ControlsExposure(Autoexposure exposure) =>
            CloudFrame.Drawing && Main != null && Main._exposure == exposure.Pointer;

        public static bool HidesBloom(GameBloom bloom) =>
            CloudFrame.Drawing && CloudConfig.DisableUltimateBloom.Value && Main != null && Main._bloom == bloom.Pointer;

        // The ambient passes of the pictures with clouds
        public static IEnumerable<Material> AmbientMaterials()
        {
            foreach (CloudView view in Views.Values)
            {
                Material material = view._idle || view._ambient == null ? null : view._ambient._screenAmbientMaterial;
                if (material != null) yield return material;
            }
        }

        private void Setup()
        {
            _context = _cameraRenderer._context;
            Camera = _context.Camera;
            string cameraType = _context.CameraType.name;
            IsScope = cameraType == ScopeCameraType;
            if (!IsScope && cameraType != MainCameraType)
            {
                _idle = true;
                return;
            }
            // The menu's camera has the same type and still draws while a raid loads, but has a render stack of its own.
            _isMenu = Camera.GetComponent<RenderStackBehavior>() != null;
            if (_isMenu) return;
            foreach (var entry in _context._renderOrderManager._map)
                if (entry.Key.name == PointClouds) _pointClouds = entry.Key;
            if (_pointClouds == null) throw new InvalidOperationException("the game's render slot was not found");

            var renderers = _cameraRenderer._renderers;
            for (int index = 0; index < renderers.Count && _ambient == null; index++)
                _ambient = renderers[index].TryCast<AmbientLightRenderer>();
            if (IsScope)
            {
                _scopeUpdater = Camera.GetComponent<OpticCameraUpdaterRs>();
                return;
            }
            var effects = _cameraRenderer._imageEffects?._imageEffects;
            for (int index = 0; effects != null && index < effects.Count; index++)
            {
                if (effects[index].TryCast<Autoexposure>() is Autoexposure exposure) _exposure = exposure.Pointer;
                else if (effects[index].TryCast<GameBloom>() is GameBloom bloom) _bloom = bloom.Pointer;
            }
        }

        private void Update()
        {
            if (!IsScope) CloudFrame.TrackRaid();   // the menu's too: it notices that a raid is over
            if (_isMenu) return;
            if (!IsScope) Main = this;
            if (!CloudFrame.Drawing || (IsScope && IsThermal()))
            {
                Detach();
                return;
            }
            // Temporal only on the main camera — the optic's frustum is wildly different and would trash
            // the shared history; its clouds stay raw (small picture, brief looks — fine).
            VolCloudRenderer.PopulateCommandBuffer(_buffer, Camera, !IsScope);
            if (_attached) return;
            _buffer.name = "CloudSix";   // the game puts "[rs] " before it each time a buffer is added
            _context.AddCommandBuffer(_pointClouds, _buffer);
            _attached = true;
        }

        // A thermal sight's picture is heat, drawn over whatever is under it.
        private bool IsThermal()
        {
            OpticCameraManagerRs manager = _scopeUpdater == null ? null : _scopeUpdater._opticCameraManagerRs;
            return manager != null && manager._visionMode == OpticCameraManagerRs.EOpticVisionMode.ThermalVision;
        }

        private void Detach()
        {
            if (_attached) _context.RemoveCommandBuffer(_pointClouds, _buffer);
            _attached = false;
        }

        private void Fail(Exception exception)
        {
            _errors++;
            Plugin.MyLog.LogError("[CloudSix] No clouds in this picture: " + exception);
            if (_errors >= MostErrors)
            {
                _idle = true;
                if (Main == this) Main = null;
                Plugin.MyLog.LogError("[CloudSix] Too many errors: off until the next map.");
            }
            try
            {
                _buffer.Clear();   // nothing half recorded
                Detach();
            }
            catch (Exception detachException)
            {
                Plugin.MyLog.LogWarning("[CloudSix] Clean-up: " + detachException.Message);
            }
        }
    }
}
