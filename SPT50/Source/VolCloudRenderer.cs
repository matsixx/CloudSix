// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using Il2CppInterop.Runtime;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace CloudSix.Source
{
    // The bundle, the raid's clouds, and what the drawing needs besides in SPT 5.0. The command buffers are CloudView's.
    internal partial class VolCloudRenderer
    {
        // A shader's own temporary texture: its number, and as a target
        private readonly struct NamedTexture
        {
            private readonly int _number;
            private readonly RenderTargetIdentifier _target;

            public NamedTexture(string name)
            {
                _number = Shader.PropertyToID(name);
                _target = new RenderTargetIdentifier(_number);
            }

            public static implicit operator int(NamedTexture texture) => texture._number;
            public static implicit operator RenderTargetIdentifier(NamedTexture texture) => texture._target;
        }

        private static readonly RenderTargetIdentifier Picture = new RenderTargetIdentifier(BuiltinRenderTextureType.CameraTarget);
        private static readonly NamedTexture cloudRT = new NamedTexture("_CloudRT"), traceRT = new NamedTexture("_CloudTraceRT");

        private static Dome bundleDome;
        private static bool bundleFailed;

        private static bool LoadBundle()
        {
            if (bundleDome != null) return true;
            if (bundleFailed) return false;
            bundleFailed = true;   // until everything needed is there
            string bundlePath = Path.Combine(Path.GetDirectoryName(typeof(VolCloudRenderer).Assembly.Location), "Assets", "volumetricclouds");
            AssetBundle cloudBundle = File.Exists(bundlePath) ? AssetBundle.LoadFromFile(bundlePath) : null;
            if (cloudBundle == null)
            {
                Plugin.MyLog.LogError($"[CloudSix] The cloud bundle could not be loaded: {bundlePath}");
                return false;
            }
            try
            {
                Transform dome = Load<GameObject>(cloudBundle, "Cloudsix")?.transform;
                Transform lowCloud = dome != null ? dome.Find("Low") : null;
                MeshFilter shape = lowCloud != null ? lowCloud.GetComponent(Il2CppType.Of<MeshFilter>())?.TryCast<MeshFilter>() : null;
                Renderer look = lowCloud != null ? lowCloud.GetComponent(Il2CppType.Of<Renderer>())?.TryCast<Renderer>() : null;
                Material material = look != null ? Keep(look.sharedMaterial) : null;
                compositeShader = Load<Shader>(cloudBundle, "CloudComposite");
                shadowShader = Load<Shader>(cloudBundle, "CloudShadowMap");
                SkyAtmosphere.SetShader(Load<Shader>(cloudBundle, "CloudSixAtmosphere"));
                StarSky.SetMilkyWay(Load<Texture2D>(cloudBundle, "MilkyWay"));
                highCloudStreaks = Load<Texture2D>(cloudBundle, "HighCloudStreaks");
                highCloudRipples = Load<Texture2D>(cloudBundle, "HighCloudRipples");
                midCloudMap = Load<Texture2D>(cloudBundle, "MidCloudMap");
                if (highCloudStreaks == null || highCloudRipples == null || midCloudMap == null)
                    Plugin.MyLog.LogError("Cloud maps are missing from the CloudSix bundle - no high clouds or altocumulus.");
                if (material == null || shape == null || shape.sharedMesh == null)
                {
                    Plugin.MyLog.LogError("[CloudSix] The cloud dome is missing from the bundle: no clouds.");
                    return false;
                }
                Matrix4x4 aroundOrigin = lowCloud.localToWorldMatrix;
                Vector3 center = dome.position;
                aroundOrigin.m03 -= center.x;
                aroundOrigin.m13 -= center.y;
                aroundOrigin.m23 -= center.z;
                bundleDome = new Dome(Keep(shape.sharedMesh), material, aroundOrigin);
                bundleFailed = false;
                Plugin.LogDetail("Cloud bundle loaded successfully.");
                return true;
            }
            finally
            {
                cloudBundle.Unload(false);
            }
        }

        private static T Load<T>(AssetBundle bundle, string assetName) where T : UnityEngine.Object
        {
            return Keep(bundle.LoadAsset(assetName, Il2CppType.Of<T>())?.TryCast<T>());
        }

        private static T Keep<T>(T asset) where T : UnityEngine.Object
        {
            if (asset != null) asset.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            return asset;
        }

        // Raid start: the cloud material, and this raid's own clouds.
        public static bool StartRaid()
        {
            if (!LoadBundle()) return false;
            LoadCompositeMaterial();
            lowRenderer = bundleDome;
            lowMaterial = new Material(bundleDome.Look);
            EngineCalls.Hold(lowMaterial);
            lowMaterial.SetTexture(Id("_HighCloudStreaksMap"), highCloudStreaks != null ? highCloudStreaks : Texture2D.blackTexture);
            lowMaterial.SetTexture(Id("_HighCloudRipplesMap"), highCloudRipples != null ? highCloudRipples : Texture2D.blackTexture);
            lowMaterial.SetTexture(Id("_MidCloudMap"), midCloudMap != null ? midCloudMap : Texture2D.blackTexture);

            CustomCloudController.windOffset = RandomOffset();
            CustomCloudController.macroOffset = RandomOffset();
            CustomCloudController.lastWindDirection = RandomDirection();
            GameSky.ReadWeather();
            CustomCloudController.RandomizeHeights(UnityEngine.Random.Range);
            CustomCloudController.ResetCoverage();   // snap coverage limiter to this raid's weather
            return true;
        }

        private static Vector3 RandomOffset()
        {
            return new Vector3(UnityEngine.Random.Range(0f, 100f), UnityEngine.Random.Range(0f, 100f), UnityEngine.Random.Range(0f, 100f));
        }

        static partial void BeginPicture(CommandBuffer cmd, Camera cam)
        {
            lowRenderer.PutAround(cam.transform.position);
            cmd.SetRenderTarget(Picture);   // the buffers before this one may leave another target set
        }

        // CloudView fills the buffer right before its camera draws: the camera is where it renders from already.
        private static void ArmPreRenderCapture(Camera cam)
        {
            temporalCam = cam;
            OnCamPreRender(cam);
        }

        // The sun lays its cookie around its own place, and SPT 5.0's stands still: it goes where the map was drawn around.
        private static Light centeredSun;
        private static Vector3 sunPlace;

        static partial void CenterSun(Light sun, Vector3 center)
        {
            if (centeredSun != sun)
            {
                ReturnSun();
                centeredSun = sun;
                sunPlace = sun.transform.position;
            }
            sun.transform.position = center;
        }

        public static void ReturnSun()
        {
            if (centeredSun != null) centeredSun.transform.position = sunPlace;
            centeredSun = null;
        }
    }
}
