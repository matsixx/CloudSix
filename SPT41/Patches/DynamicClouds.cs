// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using CloudSix.Source;
using Comfort.Common;
using EFT;
using EFT.Rendering.Clouds;
using EFT.Weather;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using SPT.Reflection.Patching;
using System;
using System.Reflection;
using UnityEngine;

namespace CloudSix.Patches
{
    internal class DynamicClouds : ModulePatch
    {
        public static Camera fpsCam;
        public static Camera opticCam;
        private static bool frontInitialized = false;
        private static float frontDirection = 0f;
        private static float frontTargetDistance = 0f;
        private static float frontCurrentDistance = 0f;
        public static bool EyeAdaptationIsEnabled = true;
        private static Behaviour _ultimateBloom;

        private static IWeatherCurve _startWeather;   // what the clouds of the raid's start were made for
        private static bool _started, _drawing;

        // Our clouds and sky are there
        public static bool Drawing => _drawing && VolCloudRenderer.lowRenderer != null;

        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(WeatherController), nameof(WeatherController.LateUpdate));
        } 

        [PatchPostfix]
        static void Postfix(WeatherController __instance)
        {
            if (VolCloudRenderer.cloudPrefab == null)
                return;

            if (VolCloudRenderer.lowRenderer == null)
            {
                VolCloudRenderer.InitializeCloudRenderers();
                if (VolCloudRenderer.lowRenderer == null)
                    return;
                _startWeather = __instance.WeatherCurve;
                _started = false;
                _gameMoonPosition = null;
            }
            if (fpsCam == null || opticCam == null)
            {
                InitializeCameras();
            }
            if (fpsCam == null)
                return;

            if (!CloudConfig.Enabled.Value)
            {
                Pause(__instance);
                return;
            }
            _drawing = true;

            HandleUltimateBloom(fpsCam);

            // The fixed World Exposure, or CloudSix's own eye adaptation around it
            var prism = EyeAdaptation.PrismFor(fpsCam);
            var todSky = MonoBehaviourSingleton<TOD_Sky>.Instance;
            float exposure = CloudConfig.WorldExposure.Value;
            if (prism != null && EyeAdaptation.Active)
                exposure = EyeAdaptation.Update();   // updates NightLight too
            else
                NightLight.Update(todSky, false);
            if (prism != null)
                EyeAdaptation.PinExposure(prism, exposure);

            // When the cloud shader draws its own sun/moon disc, hide the game's built-in billboards so the
            // two don't double up and the game's HDR sun can't leak through dark cloud. They're child
            // GameObjects of the TOD_Sky dome; TOD only toggles their Renderer.enabled per frame, so
            // deactivating the GameObject sticks. The directional light is a separate object, untouched.
            SetCelestialBillboards(todSky, !CloudConfig.OwnSunMoonDisc.Value);
            ApplyMoonOrbitMode(todSky);

            VolCloudRenderer.SetupCloudCommandBuffer(fpsCam, opticCam);
            VolCloudRenderer.cloudInstance.transform.position = fpsCam.transform.position;

            float cloudiness = __instance.WeatherCurve.Cloudiness;
            float timeOfDay = TODSkyProvider.Instance.Cycle.Hour;
            Vector2 windVector = __instance.WeatherCurve.Wind;

            if (!_started) TakeStartWeather(__instance.WeatherCurve);

            // Wind
            CustomCloudController.UpdateWind(windVector);

            // Cloud low and high coverage. UpdateCoverage slew-rate-limits the weather's coverage so the
            // occasional too-fast clear->overcast snap is capped, while normal gradual changes pass through.
            float normalizedCloudiness = CustomCloudController.UpdateCoverage(cloudiness);
            float density = CustomCloudController.CoverageToDensity(normalizedCloudiness);
            VolCloudRenderer.lowMaterial.SetFloat("_CloudDensity", density);
            WeatherLight.FollowClouds(__instance);

            CustomCloudController.UpdateHighClouds(VolCloudRenderer.lowMaterial);

            // Cloud type based on coverage
            float cloudType = normalizedCloudiness;
            VolCloudRenderer.lowMaterial.SetFloat("_CloudType", cloudType);
            VolCloudRenderer.lowMaterial.SetFloat("_CloudBottomHeight", CustomCloudController.cloudBottomHeight);
            VolCloudRenderer.lowMaterial.SetFloat("_CloudTopHeight", CustomCloudController.cloudTopHeight);

            // Dither policy per temporal mode. Nubis and SkyDome: step the phase once per 16-frame
            // refresh cycle — NOT static (a frozen dither pins every pixel/texel to a different band
            // phase = permanent grain; in SkyDome it bakes into the map and magnifies on screen) and NOT
            // per-frame (all 16 phases of a cycle would decorrelate at full amplitude). The per-refresh
            // own-history blend (recon's phase-pixel lerp / the bake's _CloudMapBlend EMA) then averages
            // the banding across refreshes. Blend/Off keep the per-frame animated dither.
            var tMode = CloudConfig.TemporalMode.Value;
            CustomCloudController.ditherPhaseStride =
                (tMode == VolCloudRenderer.CloudTemporalMode.Nubis ||
                 tMode == VolCloudRenderer.CloudTemporalMode.SkyDome) ? 16 : 1;

            GroundAlbedo.Update();
            CustomCloudController.UpdateMaterial(VolCloudRenderer.lowMaterial, timeOfDay);
            CloudConfig.ApplyToMaterial(VolCloudRenderer.lowMaterial);
            // Drive Tarkov's scene light + ambient hue from our atmosphere so the ground matches the sky (toggle).
            CustomCloudController.UpdateGroundLighting(todSky);

            // Update the cloud shadow cookie. The shadow pipeline is created HERE, eagerly — not from the
            // game's Class1819.Allocate postfix. Allocate only fires once EFT's CloudController wins its
            // startup race (init + settings + a MainCamera-tagged camera pre-rendering), which can lag raid
            // start by seconds — clouds drew with no ground shadows until then. We also assign the sun
            // cookie ourselves to cover that gap; once the game path wakes it assigns the SAME RT (the
            // Allocate postfix hands it ours), so the two writers agree.
            var mainLight = todSky.Components.LightSource;
            if (mainLight != null)
            {
                VolCloudRenderer.LoadShadowMaterial();
                if (VolCloudRenderer.ShadowPipelineReady)
                {
                    Vector3 camPos = fpsCam.transform.position;
                    VolCloudRenderer.UpdateCloudShadowMap(VolCloudRenderer.lowMaterial, mainLight, camPos);
                    CloudShadowsAllocate.SyncShadowRT();
                    EnsureSunCookie(__instance, mainLight);
                }
            }
            /*
            // After UpdateCloudShadowMap has been called
            if (Time.frameCount % 300 == 0 && CloudRenderer.cloudShadowMap != null)
            {
                var prev = RenderTexture.active;
                RenderTexture.active = CloudRenderer.cloudShadowMap;
                var debug = new Texture2D(CloudRenderer.cloudShadowMap.width,
                                          CloudRenderer.cloudShadowMap.height,
                                          TextureFormat.RGBA32, false);
                debug.ReadPixels(new Rect(0, 0, debug.width, debug.height), 0, 0);
                debug.Apply();
                RenderTexture.active = prev;

                var path = System.IO.Path.Combine(BepInEx.Paths.PluginPath, "CloudSix", "shadow_debug.tga");
                System.IO.File.WriteAllBytes(path, debug.EncodeToTGA());
                UnityEngine.Object.Destroy(debug);
                Plugin.MyLog.LogInfo($"Shadow dumped to {path}");
            }
            */
            VolCloudRenderer.UpdateSunMap(VolCloudRenderer.lowMaterial, fpsCam.transform.position);

            // SkyDome: bake this frame's map slice HERE (once per frame, no camera/CB involved) so the
            // per-eye display draws below only sample the finished map. Runs after UpdateMaterial and
            // the sun map so the baked texels carry this frame's wind/sun/weather state.
            if (tMode == VolCloudRenderer.CloudTemporalMode.SkyDome)
                VolCloudRenderer.UpdateSkyMap(fpsCam);

            // Bake the physically-based sky LUTs (once per frame, view-independent). The command buffers
            // below draw the sky dome, which samples the freshly-baked sky-view LUT.
            SkyAtmosphere.Bake(fpsCam, todSky);

            // Publish the complete displayed sky (atmosphere + clouds + discs) as a small equirect global
            // for other mods — ReflectSix samples it on reflection-ray misses so water mirrors the LIVE sky.
            // Needs SkyDome mode (the cloud latlong map) AND the custom sky (the sky-view LUT it
            // composites); placed after Bake so the LUT is this frame's.
            if (tMode == VolCloudRenderer.CloudTemporalMode.SkyDome && SkyAtmosphere.Enabled &&
                CloudConfig.PublishSkyReflections.Value)
                VolCloudRenderer.PublishSkyReflMap();

            // Temporal only on the main camera — the optic's frustum is wildly different and would trash
            // the shared history; its clouds stay raw (small picture, brief looks — fine).
            VolCloudRenderer.PopulateCommandBuffer(VolCloudRenderer.mainCloudCommandBuffer, fpsCam, true);
            VolCloudRenderer.PopulateOpticCommandBuffer(opticCam);
        }

        // While a raid loads, the game first holds other weather and gets the raid's own shortly before the start. Until
        // then the clouds follow it at once: from the wrong weather they would take minutes to get there.
        private static void TakeStartWeather(IWeatherCurve weather)
        {
            AbstractGame game = Singleton<AbstractGame>.Instance;
            _started = game == null || game.Status >= GameStatus.Started;
            CustomCloudController.ResetCoverage();
            if (weather == _startWeather) return;
            _startWeather = weather;
            if (CustomCloudController.heightsFollowStartWeather)
                CustomCloudController.RandomizeHeights(UnityEngine.Random.Range);
        }

        // Switched off: the game's own sky, clouds, light and exposure come back at once. The maps are kept.
        private static void Pause(WeatherController weather)
        {
            if (!_drawing) return;
            _drawing = false;
            var todSky = MonoBehaviourSingleton<TOD_Sky>.Instance;
            if (_ultimateBloom != null) _ultimateBloom.enabled = true;
            SetCelestialBillboards(todSky, true);
            if (_gameMoonPosition.HasValue && todSky != null)
                todSky.Moon.Position = _gameMoonPosition.Value;
            _gameMoonPosition = null;
            Light sun = CloudSun(weather, todSky?.Components?.LightSource);
            if (sun != null && sun.cookie == VolCloudRenderer.cloudShadowMap)
                sun.cookie = null;   // the game puts its own there
            CloudShadowsAllocate.ReturnShadowRT();
            CustomCloudController.RestoreGroundLighting();
            CustomCloudController.ResetCoverage();   // on again: at once the weather of that moment
            VolCloudRenderer.StopDrawing();
            EyeAdaptation.ReturnExposure();
            EyeAdaptation.Reset();
            NightLight.Reset();
        }

        // The game projects the shadow map onto terrain as the sun light's cookie (CloudController.method_0),
        // but only once its cloud path is awake. Assign the same cookie directly so ground shadows start with
        // the clouds. _sun is the serialized Light the game's own assignment targets — write that same one
        // (TOD's light as fallback) so both writers touch the same Light with the same values.
        private static readonly FieldInfo _cloudSunField = AccessTools.Field(typeof(CloudController), "_sun");
        private static Light CloudSun(WeatherController weather, Light fallback)
        {
            Light sun = null;
            if (weather.CloudController != null && _cloudSunField != null)
                sun = _cloudSunField.GetValue(weather.CloudController) as Light;
            return sun != null ? sun : fallback;
        }

        private static void EnsureSunCookie(WeatherController weather, Light fallback)
        {
            Light sun = CloudSun(weather, fallback);
            if (sun.cookie != VolCloudRenderer.cloudShadowMap)
                sun.cookie = VolCloudRenderer.cloudShadowMap;
            if (!Mathf.Approximately(sun.cookieSize, VolCloudRenderer.SunCookieWorldSize))
                sun.cookieSize = VolCloudRenderer.SunCookieWorldSize;
        }

        private static void HandleUltimateBloom(Camera cam)
        {
            if (!CloudConfig.DisableUltimateBloom.Value)
            {
                if (_ultimateBloom != null) _ultimateBloom.enabled = true;
                return;
            }
            if (_ultimateBloom == null)
                _ultimateBloom = cam.GetComponent("UltimateBloom") as Behaviour;
            if (_ultimateBloom != null)
                _ultimateBloom.enabled = false;
        }

        // Show/hide TOD's own sun & moon disc GameObjects (children of the sky dome). No-ops when already
        // in the requested state so we don't thrash SetActive every frame.
        private static void SetCelestialBillboards(TOD_Sky todSky, bool visible)
        {
            var comp = todSky?.Components;
            if (comp == null)
                return;

            if (comp.SunTransform != null && comp.SunTransform.gameObject.activeSelf != visible)
                comp.SunTransform.gameObject.SetActive(visible);
            if (comp.MoonTransform != null && comp.MoonTransform.gameObject.activeSelf != visible)
                comp.MoonTransform.gameObject.SetActive(visible);
        }

        // Optionally force TOD's moon-position mode. GameDefault leaves it alone. The current mode is logged
        // once so we can see what Tarkov actually uses (OppositeToSun => always-full moon; Realistic => real
        // date-driven phases). The moon's PHASE only varies in Realistic mode.
        private static bool _moonModeLogged;
        private static TOD_MoonPositionType? _gameMoonPosition;   // this raid's, once we have changed it
        private static void ApplyMoonOrbitMode(TOD_Sky todSky)
        {
            if (todSky == null)
                return;

            if (!_moonModeLogged)
            {
                Plugin.LogDetail($"[CloudSix] TOD moon position mode = {todSky.Moon.Position}. " +
                    "OppositeToSun = moon pinned 180 deg from the sun (rises where the sun sets, always FULL " +
                    "phase). Realistic = date-driven orbit with real phases. Set 'Moon Orbit Mode' in config " +
                    "to Realistic for changing phases.");
                // The cloud shadow cookie is built in the true-sun frame. The GAME still projects it onto terrain
                // along the directional light, which TOD clamps to Light.MinimumHeight. If this is > 0, terrain cloud shadows can drift slightly from
                // the clouds only within a thin near-horizon (golden-hour) band; 0 = no divergence ever.
                Plugin.LogDetail($"[CloudSix] TOD Light.MinimumHeight = {todSky.Light.MinimumHeight:0.###} " +
                    "(0 = terrain cloud shadows never diverge from clouds; >0 = a faint dawn/dusk band only).");
                _moonModeLogged = true;
            }

            switch (CloudConfig.MoonOrbit.Value)
            {
                case EMoonOrbit.OppositeToSun:
                    SetMoonPosition(todSky, TOD_MoonPositionType.OppositeToSun);
                    break;
                case EMoonOrbit.Realistic:
                    SetMoonPosition(todSky, TOD_MoonPositionType.Realistic);
                    break;
                // GameDefault: leave whatever the game set.
            }
        }

        private static void SetMoonPosition(TOD_Sky todSky, TOD_MoonPositionType position)
        {
            if (todSky.Moon.Position == position) return;
            _gameMoonPosition ??= todSky.Moon.Position;
            todSky.Moon.Position = position;
        }

        private static void InitializeCameras()
        {
            foreach (var cam in Camera.allCameras)
            {
                if (cam.name == "FPS Camera")
                    fpsCam = cam;
                else if (cam.name == "BaseOpticCamera(Clone)")
                    opticCam = cam;
            }
        }
    }
}
