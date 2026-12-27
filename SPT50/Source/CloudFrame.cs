// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using Comfort.Common;
using EFT;
using RenderStackStructure.PbrSkyStructure;
using System;
using System.Linq;
using UnityEngine;
using static CloudSix.Source.ShaderIds;

namespace CloudSix.Source
{
    // One frame of clouds and sky, before the cameras draw (CloudView): the raid it belongs to, the weather, the maps.
    internal static class CloudFrame
    {
        private const int MostErrors = 20;
        private static readonly string[] IndoorMaps = { "factory", "laboratory", "labyrinth" };

        private static IntPtr _raid;       // its GameWorld
        private static IntPtr _weather;    // what the clouds of the raid's start were made for
        private static bool _outdoor, _started, _running, _saidRunning, _lightFails;
        private static int _errors, _lastFrame = -1;

        // This frame's clouds and sky are there: the game's own ones stay out of the picture.
        public static bool Drawing { get; private set; }

        // Our sky is drawn, so the game's atmosphere is not.
        public static bool OwnSky => Drawing && SkyAtmosphere.Enabled && SkyAtmosphere.Ready;

        // The game fades the sun by the weather alone. Its light is made from the weather of our clouds instead, so without
        // clouds the sun shines, also on an overcast day. Returns the weather to put back after it, or null.
        public static float? BeforeGameLight(PbrSky sky)
        {
            if (!Drawing || _lightFails || !GameSky.Is(sky)) return null;
            try
            {
                return GameSky.SetCoverage(sky, CustomCloudController.ShownCoverage);
            }
            catch (Exception exception)
            {
                _lightFails = true;
                Plugin.MyLog.LogError("[CloudSix] The light on the ground stays the game's own: " + exception);
                return null;
            }
        }

        // Before the game hands its sky and light of this frame to the shaders
        public static void BeforeGameSky(PbrSky sky)
        {
            if (_errors >= MostErrors) return;
            if (Time.frameCount == _lastFrame && !GameSky.Is(sky)) return;
            _lastFrame = Time.frameCount;
            try
            {
                TrackRaid();
                NightLight.RestoreSky(sky);
                if (!_outdoor) return;
                CloudView main = CloudView.Main;
                if (!CloudConfig.Enabled.Value || main == null)
                {
                    Pause();
                    return;
                }
                Update(sky, main);
                NightLight.DimSky(sky);
                Drawing = _running = true;
                if (!_saidRunning)
                {
                    _saidRunning = true;
                    Plugin.MyLog.LogInfo($"[CloudSix] Clouds run: {CloudConfig.TemporalMode.Value}, own sky {(OwnSky ? "on" : "off")}, "
                        + $"the game's exposure step {(main.HasExposure ? "found" : "NOT FOUND: no World Exposure, no eye adaptation")}.");
                }
            }
            catch (Exception exception)
            {
                Fail(exception);
            }
        }

        // The shaders have the game's values of this frame now
        public static void AfterGameSky(PbrSky sky)
        {
            if (!Drawing || !GameSky.Is(sky)) return;
            try
            {
                NightLight.DimAmbient(sky);
            }
            catch (Exception exception)
            {
                Fail(exception);
            }
        }

        // The map's sky goes away: so do its gradients and its light
        public static void Forget(PbrSky sky)
        {
            if (!GameSky.Is(sky)) return;
            try
            {
                Pause();
                CustomCloudController.ForgetGradients();
                GameSky.Forget();
            }
            catch (Exception exception)
            {
                Fail(exception);
            }
        }

        // Also from the main camera: the maps without a sky have nothing else that runs every frame.
        public static void TrackRaid()
        {
            GameWorld world = Singleton<GameWorld>.Instance;
            IntPtr now = world != null ? world.Pointer : IntPtr.Zero;
            if (now == _raid) return;
            if (_raid != IntPtr.Zero) EndRaid();
            if (now == IntPtr.Zero) return;

            Player player = world.MainPlayer;
            string map = player != null ? player.Location : null;
            if (string.IsNullOrEmpty(map)) return;   // still loading
            _raid = now;
            _errors = 0;
            _started = _saidRunning = false;
            NightLight.Reset();   // indoor maps too: nothing updates it there
            _outdoor = player.TryCast<HideoutPlayer>() == null
                && !IndoorMaps.Any(name => map.Contains(name, StringComparison.OrdinalIgnoreCase))
                && VolCloudRenderer.StartRaid();
            _weather = GameSky.Weather;
        }

        // While a raid loads, the game first holds other weather and gets the raid's own shortly before the start. Until
        // then the clouds follow it at once: from the wrong weather they would take minutes to get there.
        private static void TakeStartWeather()
        {
            AbstractGame game = Singleton<AbstractGame>.Instance;
            _started = game == null || game.Status >= GameStatus.Started;
            CustomCloudController.ResetCoverage();
            if (_weather == GameSky.Weather) return;
            _weather = GameSky.Weather;
            CustomCloudController.RandomizeHeights(UnityEngine.Random.Range);
        }

        private static void EndRaid()
        {
            _raid = IntPtr.Zero;
            _outdoor = _running = Drawing = false;
            VolCloudRenderer.CleanupClouds();
            CustomCloudController.ForgetGradients();
            NightLight.Reset();
            GameSky.Forget();
        }

        // Switched off: the game's own sky, clouds, light and exposure come back at once. The maps are kept.
        private static void Pause()
        {
            Drawing = false;
            if (!_running) return;
            _running = false;
            CustomCloudController.RestoreGroundLighting();
            CustomCloudController.ResetCoverage();   // on again: at once the weather of that moment
            VolCloudRenderer.ReturnSun();
            VolCloudRenderer.Unpublish();
            EyeAdaptation.Reset();
            NightLight.Reset();
        }

        private static void Fail(Exception exception)
        {
            _errors++;
            Plugin.MyLog.LogError("[CloudSix] No clouds this frame: " + exception);
            if (_errors >= MostErrors) Plugin.MyLog.LogError("[CloudSix] Too many errors: off until the next raid.");
            try
            {
                Pause();
            }
            catch (Exception pauseException)
            {
                Plugin.MyLog.LogWarning("[CloudSix] Clean-up: " + pauseException.Message);
            }
        }

        private static void Update(PbrSky sky, CloudView main)
        {
            GameSky.Read(sky);
            CustomCloudController.TakeGradients(sky.Profile);
            GpuReadback.Tick();
            EyeAdaptation.UpdateExposure(main.HasExposure);

            Material clouds = VolCloudRenderer.lowMaterial;
            Camera camera = main.Camera;
            Vector3 eye = camera.transform.position;

            if (!_started) TakeStartWeather();
            CustomCloudController.UpdateWind(GameSky.Wind);

            // Cloud low and high coverage. UpdateCoverage slew-rate-limits the weather's coverage so the
            // occasional too-fast clear->overcast snap is capped, while normal gradual changes pass through.
            float normalizedCloudiness = CustomCloudController.UpdateCoverage(GameSky.Cloudiness);
            clouds.SetFloat(Id("_CloudDensity"), CustomCloudController.CoverageToDensity(normalizedCloudiness));
            CustomCloudController.UpdateHighClouds(clouds);

            // Cloud type based on coverage
            clouds.SetFloat(Id("_CloudType"), normalizedCloudiness);
            clouds.SetFloat(Id("_CloudBottomHeight"), CustomCloudController.cloudBottomHeight);
            clouds.SetFloat(Id("_CloudTopHeight"), CustomCloudController.cloudTopHeight);

            // Dither policy per temporal mode. Nubis and SkyDome: step the phase once per 16-frame
            // refresh cycle — NOT static (a frozen dither pins every pixel/texel to a different band
            // phase = permanent grain; in SkyDome it bakes into the map and magnifies on screen) and NOT
            // per-frame (all 16 phases of a cycle would decorrelate at full amplitude). The per-refresh
            // own-history blend (recon's phase-pixel lerp / the bake's _CloudMapBlend EMA) then averages
            // the banding across refreshes. Blend/Off keep the per-frame animated dither.
            VolCloudRenderer.CloudTemporalMode mode = CloudConfig.TemporalMode.Value;
            bool skyDome = mode == VolCloudRenderer.CloudTemporalMode.SkyDome;
            CustomCloudController.ditherPhaseStride = skyDome || mode == VolCloudRenderer.CloudTemporalMode.Nubis ? 16 : 1;

            GroundAlbedo.Update();
            CustomCloudController.UpdateMaterial(clouds, 0f);
            CloudConfig.ApplyToMaterial(clouds);
            // Drive Tarkov's scene light + ambient hue from our atmosphere so the ground matches the sky (toggle).
            CustomCloudController.UpdateGroundLighting();

            if (GameSky.Sun != null)
            {
                VolCloudRenderer.LoadShadowMaterial();
                if (VolCloudRenderer.ShadowPipelineReady)
                    VolCloudRenderer.UpdateCloudShadowMap(clouds, GameSky.Sun, eye);
            }
            VolCloudRenderer.UpdateSunMap(clouds, eye);

            // SkyDome: bake this frame's map slice HERE (once per frame) so the cameras only sample the finished
            // map. Runs after UpdateMaterial and the sun map so the baked texels carry this frame's wind/sun/weather
            // state.
            if (skyDome)
                VolCloudRenderer.UpdateSkyMap(camera);

            SkyAtmosphere.Bake(camera, EngineCalls.Sky());

            // Publish the complete displayed sky (atmosphere + clouds + discs) as a small equirect global
            // for other mods — ReflectSix samples it on reflection-ray misses so water mirrors the LIVE sky.
            // Needs SkyDome mode (the cloud latlong map) AND the custom sky (the sky-view LUT it
            // composites); placed after Bake so the LUT is this frame's.
            if (skyDome && SkyAtmosphere.Enabled && CloudConfig.PublishSkyReflections.Value)
                VolCloudRenderer.PublishSkyReflMap();
        }
    }
}
