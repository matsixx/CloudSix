// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace CloudSix.Source
{
    // The bundle, the raid's clouds, and their command buffers on the main camera and the scope's
    internal partial class VolCloudRenderer
    {
        private static Camera lastMainCamera;
        private static Camera lastOpticCamera;

        public static CommandBuffer mainCloudCommandBuffer;
        public static CommandBuffer opticCloudCommandBuffer;
        public static GameObject cloudInstance;
        public static GameObject cloudPrefab;

        private static int cloudRT = Shader.PropertyToID("_CloudRT");
        private static int traceRT = Shader.PropertyToID("_CloudTraceRT");
        private static RenderTargetIdentifier Picture => BuiltinRenderTextureType.CameraTarget;

        public static void LoadCloudPrefab()
        {
            if (cloudPrefab != null)
                return;

            try
            {
                string bundlePath = Path.Combine(BepInEx.Paths.PluginPath, "CloudSix", "Assets", "volumetricclouds");
                AssetBundle cloudBundle = AssetBundle.LoadFromFile(bundlePath);
                if (cloudBundle == null)
                {
                    Plugin.MyLog.LogError("Failed to load cloud AssetBundle.");
                    return;
                }

                cloudPrefab = cloudBundle.LoadAsset<GameObject>("Cloudsix");
                compositeShader = cloudBundle.LoadAsset<Shader>("CloudComposite");
                shadowShader = cloudBundle.LoadAsset<Shader>("CloudShadowMap");
                SkyAtmosphere.SetShader(cloudBundle.LoadAsset<Shader>("CloudSixAtmosphere"));
                StarSky.SetMilkyWay(cloudBundle.LoadAsset<Texture2D>("MilkyWay"));
                highCloudStreaks = cloudBundle.LoadAsset<Texture2D>("HighCloudStreaks");
                highCloudRipples = cloudBundle.LoadAsset<Texture2D>("HighCloudRipples");
                midCloudMap = cloudBundle.LoadAsset<Texture2D>("MidCloudMap");
                if (highCloudStreaks == null || highCloudRipples == null || midCloudMap == null)
                    Plugin.MyLog.LogError("Cloud maps are missing from the CloudSix bundle - no high clouds or altocumulus.");
                cloudBundle.Unload(false);
                GameObject.DontDestroyOnLoad(cloudPrefab);
                Plugin.LogDetail("Cloud prefab loaded successfully.");
            }
            catch (Exception ex)
            {
                Plugin.MyLog.LogError($"Error loading cloud prefab: {ex.Message}");
            }
        }

        public static void InstantiateCloudPrefab()
        {
            // Clean up main camera buffer
            if (mainCloudCommandBuffer != null)
            {
                if (lastMainCamera != null)
                    lastMainCamera.RemoveCommandBuffer(CameraEvent.AfterForwardOpaque, mainCloudCommandBuffer);
                mainCloudCommandBuffer.Dispose();
                mainCloudCommandBuffer = null;
            }
            lastMainCamera = null;

            // Clean up optic camera buffer
            if (opticCloudCommandBuffer != null)
            {
                if (lastOpticCamera != null)
                    lastOpticCamera.RemoveCommandBuffer(CameraEvent.AfterForwardOpaque, opticCloudCommandBuffer);
                opticCloudCommandBuffer.Dispose();
                opticCloudCommandBuffer = null;
            }
            lastOpticCamera = null;

            if (cloudInstance != null)
            {
                GameObject.Destroy(cloudInstance);
                cloudInstance = null;
            }

            lowRenderer = null;
            lowMaterial = null;

            if (cloudPrefab != null && cloudInstance == null)
            {
                cloudInstance = GameObject.Instantiate(cloudPrefab);
                //cloudInstance.transform.position = new Vector3(0, -70, 0);
                //cloudInstance.transform.localScale = new Vector3(10f, 10f, 10f);
                Plugin.LogDetail("Cloud prefab instantiated.");
            }
            
            LoadCompositeMaterial();
        }

        public static void InitializeCloudRenderers()
        {
            if (cloudInstance == null)
                return;

            Transform lowCloud = cloudInstance.transform.Find("Low");

            if (lowCloud != null)
            {
                lowCloud.gameObject.layer = 28;

                lowRenderer = lowCloud.GetComponent<Renderer>();
                if (lowRenderer != null)
                {
                    lowRenderer.enabled = false;   // drawn by the command buffers only
                    lowRenderer.allowOcclusionWhenDynamic = false;
                    lowRenderer.motionVectorGenerationMode = MotionVectorGenerationMode.Camera;
                    lowMaterial = lowRenderer.material;
                    lowMaterial.SetTexture(Id("_HighCloudStreaksMap"), highCloudStreaks != null ? highCloudStreaks : Texture2D.blackTexture);
                    lowMaterial.SetTexture(Id("_HighCloudRipplesMap"), highCloudRipples != null ? highCloudRipples : Texture2D.blackTexture);
                    lowMaterial.SetTexture(Id("_MidCloudMap"), midCloudMap != null ? midCloudMap : Texture2D.blackTexture);
                }
            }

            if (lowMaterial != null)
            {
                
                CustomCloudController.windOffset = new Vector4(
                    UnityEngine.Random.Range(0f, 100f),
                    UnityEngine.Random.Range(0f, 100f),
                    UnityEngine.Random.Range(0f, 100f),
                    0f
                );
                
                CustomCloudController.macroOffset = new Vector3(
                    UnityEngine.Random.Range(0f, 100f),
                    UnityEngine.Random.Range(0f, 100f),
                    UnityEngine.Random.Range(0f, 100f)
                );

                CustomCloudController.lastWindDirection = RandomDirection();
                CustomCloudController.RandomizeHeights(UnityEngine.Random.Range);
                CustomCloudController.ResetCoverage();   // snap coverage limiter to this raid's weather
            }
        }

        public static void SetupCloudCommandBuffer(Camera mainCamera, Camera opticCamera)
        {
            if (mainCamera == null || lowRenderer == null)
                return;

            if (lastMainCamera != null && lastMainCamera != mainCamera && mainCloudCommandBuffer != null)
            {
                lastMainCamera.RemoveCommandBuffer(CameraEvent.AfterForwardOpaque, mainCloudCommandBuffer);
                mainCloudCommandBuffer.Dispose();
                mainCloudCommandBuffer = null;
            }

            if (mainCloudCommandBuffer == null)
            {
                mainCloudCommandBuffer = new CommandBuffer();
                mainCloudCommandBuffer.name = "Custom Clouds Main";
                mainCamera.AddCommandBuffer(CameraEvent.AfterForwardOpaque, mainCloudCommandBuffer);
                lastMainCamera = mainCamera;
            }

            if (opticCamera != null)
            {
                if (lastOpticCamera != null && lastOpticCamera != opticCamera && opticCloudCommandBuffer != null)
                {
                    lastOpticCamera.RemoveCommandBuffer(CameraEvent.AfterForwardOpaque, opticCloudCommandBuffer);
                    opticCloudCommandBuffer.Dispose();
                    opticCloudCommandBuffer = null;
                }

                if (opticCloudCommandBuffer == null)
                {
                    opticCloudCommandBuffer = new CommandBuffer();
                    opticCloudCommandBuffer.name = "Custom Clouds Optic";
                    opticCamera.AddCommandBuffer(CameraEvent.AfterForwardOpaque, opticCloudCommandBuffer);
                    lastOpticCamera = opticCamera;
                }
            }
            else if (opticCloudCommandBuffer != null)
            {
                if (lastOpticCamera != null)
                    lastOpticCamera.RemoveCommandBuffer(CameraEvent.AfterForwardOpaque, opticCloudCommandBuffer);
                opticCloudCommandBuffer.Dispose();
                opticCloudCommandBuffer = null;
                lastOpticCamera = null;
            }
        }

        // Switched off: nothing drawn, nothing published, until the buffers are filled again.
        public static void StopDrawing()
        {
            mainCloudCommandBuffer?.Clear();
            opticCloudCommandBuffer?.Clear();
            temporalCam = null;
            histValid = false;
            Unpublish();
        }

        // ---- the scope's buffer: filled only while the scope camera renders ----
        // Filling it every frame with the scope off copied the whole cloud material for nothing. The game switches
        // the scope camera on with each aim, possibly after this frame's WeatherController.LateUpdate, so a frame's
        // request it missed is filled in at the scope camera's own pre-cull.
        private static Camera opticRequestCamera;
        private static int opticRequestFrame = -1, opticPopulatedFrame = -1;
        private static bool opticPreCullHooked;

        public static void PopulateOpticCommandBuffer(Camera opticCamera)
        {
            opticRequestCamera = opticCamera;
            opticRequestFrame = Time.frameCount;
            if (!opticPreCullHooked)
            {
                Camera.onPreCull += OnOpticPreCull;
                opticPreCullHooked = true;
            }
            if (opticCamera != null && opticCamera.isActiveAndEnabled)
            {
                opticPopulatedFrame = Time.frameCount;
                PopulateCommandBuffer(opticCloudCommandBuffer, opticCamera, false);
            }
        }

        private static void OnOpticPreCull(Camera cam)
        {
            if (cam == null || cam != opticRequestCamera || opticRequestFrame != Time.frameCount ||
                opticPopulatedFrame == Time.frameCount)
                return;
            opticPopulatedFrame = Time.frameCount;
            PopulateCommandBuffer(opticCloudCommandBuffer, cam, false);
        }

        private static bool preRenderHooked;

        private static void ArmPreRenderCapture(Camera cam)
        {
            temporalCam = cam;
            if (!preRenderHooked)
            {
                Camera.onPreRender += OnCamPreRender;
                preRenderHooked = true;
            }
        }
    }
}
