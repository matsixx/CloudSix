// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using Comfort.Common;
using UnityEngine;
using UnityEngine.Rendering;

namespace CloudSix.Source
{
    // Physically-based sky (Hillaire 2020) that replaces Tarkov's banded TOD atmosphere dome. Bakes three
    // float LUTs each frame via Graphics.Blit (no camera/CB) and draws the sky on the cloud dome, BEHIND the
    // clouds, per-eye correct
    internal static class SkyAtmosphere
    {
        public static Shader shader;
        public static Material material;

        private static RenderTexture transLut;   // 256x64  transmittance (rebaked only on composition change)
        private static RenderTexture msLut;       // 32x32   multiple scattering (composition change)
        private static RenderTexture skyViewLut;  // 200x100 latlong sky (every frame)

        private const int PassTransmittance = 0;
        private const int PassMultiScatter = 1;
        private const int PassSkyView = 2;
        public const int PassDisplay = 3;

        private static float _lutSig = float.NaN;   // composition signature; rebake T+MS when it changes

        public static bool Enabled => CloudConfig.CustomSky != null && CloudConfig.CustomSky.Value;
        public static bool Ready => material != null && skyViewLut != null;

        // The per-frame sky-view LUT (raw linear in-scatter radiance, world-azimuth latlong). Exposed so the
        // cloud shader can sample it directly for atmosphere-driven cloud ambient (see CustomCloudController).
        public static Texture SkyViewLut => skyViewLut;
        public static Texture TransLut => transLut;

        public static void SetShader(Shader s)
        {
            if (s == null) return;
            shader = s;
        }

        private static bool EnsureMaterial()
        {
            if (material != null) return true;
            if (shader == null) return false;
            material = new Material(shader);
            return true;
        }

        private static void EnsureLuts()
        {
            if (transLut == null)
            {
                transLut = MakeLut(256, 64, TextureWrapMode.Clamp);
                _lutSig = float.NaN;   // force a rebake against the fresh (undefined) RT
            }
            if (msLut == null)
            {
                msLut = MakeLut(32, 32, TextureWrapMode.Clamp);
                _lutSig = float.NaN;
            }
            if (skyViewLut == null)
            {
                skyViewLut = new RenderTexture(200, 100, 0, RenderTextureFormat.ARGBHalf)
                { filterMode = FilterMode.Bilinear, wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp };
                skyViewLut.Create();
            }
        }

        private static RenderTexture MakeLut(int w, int h, TextureWrapMode wrap)
        {
            var rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGBHalf)
            { filterMode = FilterMode.Bilinear, wrapMode = wrap };
            rt.Create();
            return rt;
        }

        // Runs once per frame from DynamicClouds.Postfix (LateUpdate), before the command buffers are
        // populated. cam is the FPS camera; the LUTs are view-direction independent so one bake serves both
        // eyes and the optic scope.
        public static void Bake(Camera cam, TOD_Sky todSky)
        {
            if (!Enabled || cam == null || todSky == null) return;
            if (!EnsureMaterial()) return;
            EnsureLuts();

            ApplyConfig();

            // Sun/moon in WORLD space (the sky is world-oriented, up = +Y). Moon fades in as the sun sets.
            Vector3 sunDir = todSky.SunDirection;
            Vector3 moonDir = todSky.MoonDirection;
            material.SetVector("_AtmSunDir", sunDir);
            material.SetVector("_AtmMoonDir", moonDir);

            float night = Mathf.Clamp01((-sunDir.y + 0.02f) / 0.14f);
            float moonIll = (CloudConfig.AtmMoonBrightness != null ? CloudConfig.AtmMoonBrightness.Value : 0.3f) * night;
            material.SetFloat("_AtmMoonIll", moonIll);

            // 1 m floor: at exactly 0 the bake's ground test misses and downward rays integrate through the
            // planet (NaN rows in the LUT's lower half).
            material.SetFloat("_AtmCamAltKm", Mathf.Clamp(cam.transform.position.y * 0.001f, 0.001f, 60f));

            // Dome vert needs to match the cloud dome exactly so directions line up (both centered on the cam).
            if (VolCloudRenderer.lowMaterial != null)
            {
                material.SetFloat("_DomeScale", VolCloudRenderer.lowMaterial.GetFloat("_DomeScale"));
                material.SetVector("_DomePosition", VolCloudRenderer.lowMaterial.GetVector("_DomePosition"));
            }

            ApplyStars(todSky, sunDir.y);

            material.SetFloat("_AtmOn", 1f);

            // Transmittance + multiple-scattering depend only on atmosphere COMPOSITION (not the sun angle —
            // the MS LUT covers all sun angles), so rebake them only when a composition knob / weather haze
            // actually moves. Sky-view depends on the sun/moon direction and is rebaked every frame.
            float sig = CompositionSignature();
            if (sig != _lutSig)
            {
                _lutSig = sig;
                material.SetTexture("_AtmTransLut", null);
                Graphics.Blit(null, transLut, material, PassTransmittance);
                material.SetTexture("_AtmTransLut", transLut);
                Graphics.Blit(null, msLut, material, PassMultiScatter);
                material.SetTexture("_AtmMsLut", msLut);
            }
            else
            {
                material.SetTexture("_AtmTransLut", transLut);
                material.SetTexture("_AtmMsLut", msLut);
            }

            // The sky-view bake reads only the sun/moon directions, moon light, camera altitude and composition
            // (no time-animated input - the dither and twinkle are in the per-eye display pass). Tarkov's sun moves
            // ~0.03 deg/s, so rebaking every frame redid the same sky; now only when an input has moved enough to
            // matter (0.02 deg of sun = far below one 8-bit step of sky colour), plus a safety rebake every second.
            float camAltKm = Mathf.Clamp(cam.transform.position.y * 0.001f, 0.001f, 60f);
            float mieG = Cfg(CloudConfig.AtmMieG, 0.8f);
            float step = skyViewSunStepDeg * Mathf.Deg2Rad;
            bool due = skyViewSunStepDeg <= 0f || skyViewLut != _bakedLut || sig != _bakedSig || mieG != _bakedMieG
                       || (sunDir - _bakedSun).sqrMagnitude > step * step || (moonDir - _bakedMoon).sqrMagnitude > step * step
                       || Mathf.Abs(moonIll - _bakedMoonIll) > 0.0005f || Mathf.Abs(camAltKm - _bakedAltKm) > 0.002f
                       || Time.frameCount - _bakedFrame >= skyViewMaxFrames || Time.frameCount < _bakedFrame;
            if (due)
            {
                Graphics.Blit(null, skyViewLut, material, PassSkyView);
                _bakedLut = skyViewLut; _bakedSig = sig; _bakedMieG = mieG; _bakedSun = sunDir; _bakedMoon = moonDir;
                _bakedMoonIll = moonIll; _bakedAltKm = camAltKm; _bakedFrame = Time.frameCount;
            }
            float screenGamma = ScreenGamma(sunDir.y);
            material.SetFloat("_AtmScreenGamma", screenGamma);
            material.SetTexture("_AtmSkyView", skyViewLut);
            Publish(screenGamma);
        }

        // Exponent the shaders raise the exposed sky to: 1 = raw radiance, 1/2.2 = fully converted for a gamma
        // screen. Fades back to 1 between 6 and 12 degrees below the horizon, so moonlit nights keep their level.
        public static float ScreenGamma(float sunElevSin)
        {
            float twilight = Mathf.InverseLerp(-0.208f, -0.105f, sunElevSin);
            return Mathf.Lerp(1f, 1f / 2.2f, Cfg(CloudConfig.AtmScreenConversion, 0.5f) * twilight);
        }

        // The sky for other mods (FogSix). Params: x = Sky Brightness (with NightLight's dimming), y = screen exponent, z = frame number (a
        // reader treats an old one as "no sky"). Air: x = Rayleigh, y = Mie incl. weather, z = ozone, w = Mie g.
        // FogSix (FogRenderer.BakeSkyDisc + its SKY_DISC pass) relies on these names, their meaning and the sky
        // map's skyUvFromDir mapping: change them only together with it.
        private static void Publish(float screenGamma)
        {
            Shader.SetGlobalTexture("_CloudSixSkyView", skyViewLut);
            Shader.SetGlobalTexture("_CloudSixTransLut", transLut);
            // They show pow(sky x X, y), so the dimming goes into x as pow(factor, 1/y).
            float skyBrightness = material.GetFloat("_AtmExposure") * Mathf.Pow(NightLight.Factor, 1f / screenGamma);
            Shader.SetGlobalVector("_CloudSixSkyParams", new Vector4(skyBrightness, screenGamma, Time.frameCount, 0f));
            Shader.SetGlobalVector("_CloudSixSkyAir", new Vector4(material.GetFloat("_AtmRayleigh"), material.GetFloat("_AtmMie"),
                material.GetFloat("_AtmOzone"), material.GetFloat("_AtmMieG")));
        }

        // Sky-view rebake gate (0 deg = rebake every frame, the old way).
        public static float skyViewSunStepDeg = 0.02f;
        public static int skyViewMaxFrames = 90;
        private static RenderTexture _bakedLut;
        private static float _bakedSig = float.NaN, _bakedMieG, _bakedMoonIll, _bakedAltKm;
        private static Vector3 _bakedSun, _bakedMoon;
        private static int _bakedFrame = -100000;

        // Draw the sky on the cloud dome renderer (per-eye correct via the eye's matrices). Recorded FIRST in
        // the command buffer so the clouds composite on top of it.
        public static void DrawSky(CommandBuffer cmd, Renderer domeRenderer)
        {
            if (!Enabled || cmd == null || domeRenderer == null || material == null) return;
            cmd.DrawRenderer(domeRenderer, material, 0, PassDisplay);
        }

        private static void ApplyConfig()
        {
            // Weather couples into Mie (haze): overcast skies read hazier/greyer, clear reads deep blue.
            float haze = 1f;
            if (CloudConfig.AtmWeatherHaze != null)
                haze = 1f + CloudConfig.AtmWeatherHaze.Value * Mathf.Clamp01(CustomCloudController.smoothedNormalizedCloudiness);

            material.SetFloat("_AtmRayleigh", Cfg(CloudConfig.AtmRayleigh, 1f));
            material.SetFloat("_AtmMie", Cfg(CloudConfig.AtmMie, 1f) * haze);
            material.SetFloat("_AtmOzone", Cfg(CloudConfig.AtmOzone, 1f));
            material.SetFloat("_AtmMieG", Cfg(CloudConfig.AtmMieG, 0.8f));
            material.SetFloat("_GroundAlbedo", GroundAlbedo.Value);
            material.SetFloat("_AtmExposure", Cfg(CloudConfig.AtmExposure, 40f));
            material.SetFloat("_AtmDither", (CloudConfig.AtmDither == null || CloudConfig.AtmDither.Value) ? 1f : 0f);

            material.SetFloat("_StarBrightness", Cfg(CloudConfig.StarBrightness, 1f));
            material.SetFloat("_StarTwinkle", Cfg(CloudConfig.StarTwinkle, 0.5f));
            material.SetFloat("_MilkyWay", Cfg(CloudConfig.MilkyWay, 0.15f));
            material.SetFloat("_AtmDebug", CloudConfig.AtmDebug != null ? (float)(int)CloudConfig.AtmDebug.Value : 0f);
        }

        // The real sky for the raid's date, time and place. Placed again once the sky has turned about a tenth of a pixel.
        private static void ApplyStars(TOD_Sky todSky, float sunHeight)
        {
            bool shown = (CloudConfig.Stars == null || CloudConfig.Stars.Value) && sunHeight < 0.02f && LoadStars();
            material.SetFloat("_StarsOn", shown ? 1f : 0f);
            if (!shown) return;

            TOD_CycleParameters cycle = todSky.Cycle;
            double hourUt = cycle.Hour - todSky.World.UTC;
            double day = StarSky.DayNumber(cycle.Year, cycle.Month, cycle.Day) + hourUt / 24.0;
            float north = Singleton<LevelSettings>.Instantiated ? Singleton<LevelSettings>.Instance.NorthDirection : 180f;
            if (material == _starsPlacedOn && north == _starsNorth && System.Math.Abs(day - _starsDay) < StarStepDays) return;
            _starsPlacedOn = material;
            _starsNorth = north;
            _starsDay = day;
            StarSky.Apply(material, day, hourUt, todSky.World.Latitude, todSky.World.Longitude, north);
        }

        private const double StarStepDays = 0.005 / 360.0;
        private static Material _starsPlacedOn;
        private static float _starsNorth;
        private static double _starsDay;
        private static bool _starsFailed;

        private static bool LoadStars()
        {
            if (StarSky.Ready) return true;
            if (_starsFailed) return false;
            try
            {
                using System.IO.Stream stars = typeof(SkyAtmosphere).Assembly.GetManifestResourceStream("CloudSix.Data.stars.bin");
                if (stars == null) throw new System.IO.FileNotFoundException("the star table is missing from the DLL");
                StarSky.Load(stars);
                return true;
            }
            catch (System.Exception e)
            {
                _starsFailed = true;
                Plugin.MyLog.LogError($"The stars could not be loaded, the night sky stays without them: {e.Message}");
                return false;
            }
        }

        private static float Cfg(BepInEx.Configuration.ConfigEntry<float> e, float fallback)
        {
            return e != null ? e.Value : fallback;
        }

        // Only the composition knobs (not the sun) feed this; rounded so tiny weather drift doesn't rebake.
        private static float CompositionSignature()
        {
            float haze = 1f;
            if (CloudConfig.AtmWeatherHaze != null)
                haze = 1f + CloudConfig.AtmWeatherHaze.Value * Mathf.Clamp01(CustomCloudController.smoothedNormalizedCloudiness);
            float s = 0f;
            s += Mathf.Round(Cfg(CloudConfig.AtmRayleigh, 1f) * 100f);
            s += Mathf.Round(Cfg(CloudConfig.AtmMie, 1f) * haze * 100f) * 7f;
            s += Mathf.Round(Cfg(CloudConfig.AtmOzone, 1f) * 100f) * 31f;
            s += Mathf.Round(GroundAlbedo.Value * 100f) * 131f;
            return s;
        }

        public static void Cleanup()
        {
            Release(ref transLut);
            Release(ref msLut);
            Release(ref skyViewLut);
            if (material != null) { Object.Destroy(material); material = null; }
            _lutSig = float.NaN;
        }

        private static void Release(ref RenderTexture rt)
        {
            if (rt != null) { rt.Release(); Object.Destroy(rt); rt = null; }
        }
    }
}
