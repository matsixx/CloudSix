// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using EFT.Weather;
using System;
using UnityEngine;

namespace CloudSix.Source
{
    internal partial class CustomCloudController
    {
        public static Vector3 windOffset = Vector3.zero;
        public static Vector3 macroOffset = Vector3.zero;

        // Per-raid randomized slab height (synced over FIKA). Rolled from a sky archetype at raid start.
        public static float cloudBottomHeight = 1000f;
        public static float cloudTopHeight = 3000f;
        // { bottomMin, bottomMax, thicknessMin, thicknessMax }: low overcast / fair cumulus / built-up cumulus
        public static float[][] heightArchetypes =
        {
            new[] { 500f, 800f, 600f, 1200f },
            new[] { 900f, 1300f, 1200f, 2000f },
            new[] { 800f, 1100f, 2200f, 3200f },
        };

        // rng(min,max) so the headless can pass its own System.Random and stay deterministic-per-instance.
        // The archetype is WEIGHTED by the current cloudiness so the vertical scale matches the weather:
        // clear/partly -> fair cumulus, cloudy -> built-up cumulus, heavy/overcast -> low flat overcast deck.
        // (Was a uniform random pick, which sometimes rolled the tall built-up slab under heavy coverage —
        // towering clouds on an overcast sky looks wrong.) Cloudiness comes from the server-synced
        // WeatherCurve and the rng draw count is unchanged, so FIKA peers still roll consistently.
        public static void RandomizeHeights(System.Func<float, float, float> rng)
        {
            float n = 0.5f;   // fallback = mid ("cloudy") if the weather isn't available yet
            var wc = EngineCalls.Weather();
            if (wc != null)
                n = Mathf.Clamp01((wc.WeatherCurve.Cloudiness + 1f) * 0.5f);

            // Per-archetype weight vs normalized cloudiness (bands overlap so there's still variety):
            //   [0] low overcast    -> heavy / overcast
            //   [1] fair cumulus     -> clear / partly
            //   [2] built-up cumulus -> the mid "cloudy" band only; drops to zero by heavy coverage
            float w0 = SmoothStep01(0.50f, 0.85f, n);
            float w1 = SmoothStep01(0.40f, 0.10f, n);
            float w2 = SmoothStep01(0.20f, 0.45f, n) * SmoothStep01(0.75f, 0.50f, n);
            float sum = w0 + w1 + w2;

            int i;
            if (sum < 1e-4f)
            {
                i = 1;   // never happens across 0..1, but keep a safe default (fair cumulus)
            }
            else
            {
                float r = rng(0f, sum);
                i = (r < w0) ? 0 : (r < w0 + w1) ? 1 : 2;
            }

            float[] a = heightArchetypes[i];
            cloudBottomHeight = rng(a[0], a[1]);
            cloudTopHeight = cloudBottomHeight + rng(a[2], a[3]);
        }

        // smoothstep(edge0, edge1, x) with HLSL semantics — supports descending edges (edge0 > edge1).
        private static float SmoothStep01(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        // Physical sun COLOUR reaching the cloud layer: white sunlight attenuated by the atmosphere along the
        // sun ray (Rayleigh + Mie + ozone, the SAME coefficients as the Hillaire sky), normalized to a pure
        // HUE so only the colour shifts (brightness stays on _SunIntensity). Neutral-warm at noon, deep
        // orange/red at sunset — and consistent with the sky because it shares the atmosphere + Rayleigh/Mie/
        // Ozone config. sunElevSin = sin(sun elevation) = the sun dir's world-up component. Analytic (no LUT
        // readback): remaining Rayleigh/Mie column above the cloud x a slant airmass, + the ozone slab.
        private static readonly Vector3 SunBetaR = new Vector3(5.802e-3f, 13.558e-3f, 33.1e-3f);
        private const float SunBetaMExt = 4.44e-3f;   // Mie scattering 3.996e-3 + absorption 0.444e-3
        private static readonly Vector3 SunBetaO = new Vector3(0.650e-3f, 1.881e-3f, 0.085e-3f);
        private static Color SunTransmittanceColor(float sunElevSin, float cloudAltM)
        {
            float ray = CloudConfig.AtmRayleigh != null ? CloudConfig.AtmRayleigh.Value : 1f;
            float mie = CloudConfig.AtmMie != null ? CloudConfig.AtmMie.Value : 1f;
            float ozo = CloudConfig.AtmOzone != null ? CloudConfig.AtmOzone.Value : 1f;
            float warmth = CloudConfig.SunColorWarmth != null ? CloudConfig.SunColorWarmth.Value : 1f;
            float hKm = Mathf.Clamp(cloudAltM * 0.001f, 0f, 20f);
            float mu = Mathf.Max(sunElevSin, 0.001f);
            // Slant airmass. The floor caps how extreme the horizon path gets (higher floor = less deep-red at
            // sunrise/sunset, more ORANGE); warmth scales the whole path (higher = redder sunsets). Tuned so
            // low sun lands on orange, not pure red.
            float airmass = warmth / (mu + 0.05f);
            float colR = 8.0f * Mathf.Exp(-hKm / 8.0f) * airmass;     // Rayleigh column above the cloud (H_R=8km)
            float colM = 1.2f * Mathf.Exp(-hKm / 1.2f) * airmass;     // Mie column (H_M=1.2km)
            float colO = 8.0f * airmass;                              // ozone slab — absorbs GREEN, so keep it
                                                                      // modest or the sun goes red/magenta not orange
            Vector3 od = SunBetaR * (ray * colR)
                       + new Vector3(SunBetaMExt, SunBetaMExt, SunBetaMExt) * (mie * colM)
                       + SunBetaO * (ozo * colO);
            Color t = new Color(Mathf.Exp(-od.x), Mathf.Exp(-od.y), Mathf.Exp(-od.z), 1f);
            float m = Mathf.Max(t.r, Mathf.Max(t.g, t.b));
            return m > 1e-4f ? new Color(t.r / m, t.g / m, t.b / m, 1f) : Color.white;
        }

        // Analytic sky-ambient HUE: lightened Rayleigh blue by day, warming toward the sun colour near the
        // horizon. Normalized to a pure hue (brightness comes from the game's default ambient gradient).
        private static Color SkyAmbientHue(float sunElevSin)
        {
            Color skyBlue = Color.Lerp(Color.white, new Color(SunBetaR.x / SunBetaR.z, SunBetaR.y / SunBetaR.z, 1f), 0.6f);
            Color sun = SunTransmittanceColor(sunElevSin, 0f);
            float lowSun = 1f - Mathf.Clamp01(sunElevSin / 0.2f);
            Color hue = Color.Lerp(skyBlue, sun, lowSun * 0.6f);
            float mm = Mathf.Max(hue.r, Mathf.Max(hue.g, hue.b));
            return mm > 1e-4f ? new Color(hue.r / mm, hue.g / mm, hue.b / mm) : Color.white;
        }

        public static float macroEvolution = 0.0f;       // accumulated morph offset through the macro noise volume
        public static float macroEvolveRate = 0.0003f;    // morph speed: how fast cloud shapes form/dissipate (decoupled from wind)
        private static float smoothedWindSpeed = 0.0f;

        // Slew-rate-limited cloud coverage (see UpdateCoverage). Persists across frames; reset per raid via
        // ResetCoverage() so a new raid snaps to its own weather instead of slewing in from the last one.
        public static float smoothedNormalizedCloudiness = 0f;
        private static bool coverageInitialized = false;

        public static Vector2 lastWindDirection = Vector2.zero;
        private static float macroWindFactor = 0.2f;
        public static float AmbientDaytimeDesat = 0.2f;   // baseline daytime desat — takes the edge off clear-sky blue
        public static float AmbientCloudDesat = 0.6f;     // extra desat that ramps with cloud coverage (overcast -> grey)

        public static float lowSunWarmHeight = -0.3f;  // sun height where warming starts ramping in (0 = horizon)
        public static float lowSunWarmAmount = 0.9f;   // how far to blend _SunColor toward the sky color at the horizon
        public static float lowSunIntensity = 1f;    // sun-intensity floor at the horizon (vs 1.5 high) so the warmth isn't clipped to white

        public static float moonIntensityScale = 1f;

        // Frames per dither-phase step. 1 = advance every frame (Blend averages it; Off = old behaviour).
        // Nubis uses 16 (one step per full refresh cycle): each pixel's successive retraces then sample
        // DIFFERENT band phases and the recon's own-history blend averages them out. A STATIC dither
        // instead pins every pixel to a different band phase forever = permanent stipple across the
        // clouds, worst at night where banding contrast peaks. 0 = frozen dither.
        public static int ditherPhaseStride = 1;

        public static void UpdateWind(Vector2 windVector)
        {
            const float WIND_DAMPENING = 2.0f;
            float minSpeed = CloudConfig.WindSpeedMin.Value;
            float maxSpeed = CloudConfig.WindSpeedMax.Value;
            float magnitude = windVector.magnitude;
            float targetSpeed = Mathf.Lerp(minSpeed, maxSpeed, Mathf.InverseLerp(0f, 0.5f, magnitude));
            smoothedWindSpeed = Mathf.Lerp(smoothedWindSpeed, targetSpeed, WIND_DAMPENING * Time.deltaTime);
        }

        // Slew-rate limit on cloud coverage. Returns the (0..1) coverage to render this frame. The weather
        // target moves at a wildly variable rate — the SPT forecast can jump between weather presets between
        // adjacent nodes and the ~7x raid clock sweeps that fast, so coverage sometimes snaps clear->overcast
        // in seconds. We cap the change to one FULL swing per CoverageMinTransitionTime real seconds: any
        // transition already slower than that reaches the target exactly (MoveTowards leaves it untouched);
        // only the too-fast ones get clamped. NOT a low-pass — gradual build-ups are unaffected.
        public static float UpdateCoverage(float rawCloudiness)
        {
            float target = (rawCloudiness + 1f) * 0.5f;   // -1..1 -> 0..1, matches vanilla normalization
            float minTime = CloudConfig.CoverageMinTransitionTime != null ? CloudConfig.CoverageMinTransitionTime.Value : 0f;

            if (!coverageInitialized || minTime <= 0f)
            {
                // Raid start, or limiter disabled: snap to current weather (no slew-in from clear / last raid).
                smoothedNormalizedCloudiness = target;
                coverageInitialized = true;
            }
            else
            {
                float maxDelta = (1f / minTime) * Time.deltaTime;   // max coverage change allowed this frame
                smoothedNormalizedCloudiness = Mathf.MoveTowards(smoothedNormalizedCloudiness, target, maxDelta);
            }
            ShownCoverage = CoverageOfClouds(CoverageToDensity(smoothedNormalizedCloudiness));
            return smoothedNormalizedCloudiness;
        }

        // The weather (0..1) that goes with the clouds in the sky now: the smoothed weather itself with the default
        // densities, clearer with lower ones. The game's light on the ground and our sky's haze follow it.
        public static float ShownCoverage { get; private set; }

        // The shadow map lets 15 % of the sunlight through the default overcast, 36 % at half the Density Multiplier.
        private const float OvercastDepth = 1.9f;

        private static float CoverageOfClouds(float density)
        {
            float coverage = Remap(density, CloudConfig.DefaultDensities, CoverageBreakpoints);
            float thickness = CloudConfig.DensityMultiplier.Value;
            float fogginess = Fogginess(coverage);
            if (thickness >= 1f || fogginess <= 0f) return coverage;
            float opacity = (1f - Mathf.Exp(-OvercastDepth * thickness)) / (1f - Mathf.Exp(-OvercastDepth));
            return CoverageOf(fogginess * opacity);
        }

        // Piecewise-linear through the anchors; "from" ascends.
        private static float Remap(float value, float[] from, float[] to)
        {
            for (int i = 1; i < from.Length; i++)
            {
                if (value <= from[i])
                    return Mathf.Lerp(to[i - 1], to[i], Mathf.InverseLerp(from[i - 1], from[i], value));
            }
            return to[to.Length - 1];
        }

        // How much of the sun and the moon the game takes away at that weather: from half covered on, all of it at 0.7
        public static float Fogginess(float coverage)
        {
            float cloudiness = coverage * 2f - 1f;
            return 0.5f * Mathf.InverseLerp(0f, 0.4f, cloudiness) + 0.5f * Mathf.InverseLerp(0.1f, 0.4f, cloudiness);
        }

        // The other way round. Its two slopes meet at cloudiness 0.1.
        private static float CoverageOf(float fogginess)
        {
            float cloudiness = fogginess < 0.125f ? fogginess * 0.8f : (fogginess + 1f / 6f) / (35f / 12f);
            return 0.5f + 0.5f * cloudiness;
        }

        // Snap the coverage limiter to the next frame's weather. Called at raid start (RandomizeHeights site)
        // so a new raid doesn't slew in from the previous raid's final sky.
        public static void ResetCoverage()
        {
            coverageInitialized = false;
        }

        // Remap normalized coverage (0..1) to the shader's _CloudDensity through the calibrated cloud-state
        // anchors, so the game's weather presets render as intended: SUNNY (n~0-0.1) -> clear,
        // CLOUDY (n~0.5-0.7) -> cloudy/heavy, RAINY (n~0.85+) -> overcast. Piecewise-linear between anchors;
        // the input breakpoints are placed to match the server's per-preset cloudiness distribution.
        // Replaces the old flat Lerp(0.6,3.3) that mapped the whole CLOUDY band into overcast.
        private static readonly float[] CoverageBreakpoints = { 0.00f, 0.22f, 0.45f, 0.72f, 1.00f };
        private static readonly float[] CoverageDensities = new float[5];

        public static float CoverageToDensity(float n)
        {
            n = Mathf.Clamp01(n);
            if (CloudConfig.ClearDensity == null)
                return Mathf.Lerp(0.85f, 2.1f, n);   // config not bound yet: sane linear fallback

            // Input position of each state, and the density it maps to (same length, ascending inputs).
            float[] bp = CoverageBreakpoints;
            float[] d = CoverageDensities;   // main thread only: filled anew each call
            d[0] = CloudConfig.ClearDensity.Value;
            d[1] = CloudConfig.PartlyDensity.Value;
            d[2] = CloudConfig.CloudyDensity.Value;
            d[3] = CloudConfig.HeavyDensity.Value;
            d[4] = CloudConfig.OvercastDensity.Value;
            for (int i = 1; i < bp.Length; i++)
            {
                if (n <= bp[i])
                    return Mathf.Lerp(d[i - 1], d[i], Mathf.InverseLerp(bp[i - 1], bp[i], n));
            }
            return d[d.Length - 1];
        }

        // The high clouds and the altocumulus have weather of their own, not the low clouds' - following their density put
        // full cirrus on every cloudy raid. Every raid rolls its own: none, or thin to thick, and which kinds. From there
        // they slowly come and go in stretches of real time, eased from one to the next, whatever the hour of the raid.
        // The chances leave the high clouds in the sky as often as weather stations on land report them, 45 % of the time
        // (Hahn & Warren 2007, NDP-026E, table 10), and altocumulus half as often (there 32 %): a raid runs through two or
        // three stretches, so with the real number most raids had some.
        private struct CloudStretches
        {
            public long Trait;         // which random numbers: 2 used
            public double Minutes;     // length of a stretch (real time)
            public float Chance;       // share of the stretches that have any
            public float Least, Most;  // the amount in those
            public float Skew;         // > 1 = thin more often than thick
        }

        private const double HighCloudStretchMinutes = 35.0;
        private static readonly CloudStretches HighCloudStretches = new CloudStretches
            { Trait = 0, Minutes = HighCloudStretchMinutes, Chance = 0.35f, Least = 0.3f, Most = 2.2f, Skew = 1.3f };
        // No count of its own (stations group all high clouds): weather services just call cirrocumulus rare.
        private static readonly CloudStretches RippleStretches = new CloudStretches
            { Trait = 2, Minutes = HighCloudStretchMinutes, Chance = 0.25f, Least = 0.5f, Most = 1f, Skew = 1f };
        private static readonly CloudStretches VeilStretches = new CloudStretches
            { Trait = 4, Minutes = HighCloudStretchMinutes, Chance = 0.45f, Least = 0.15f, Most = 0.8f, Skew = 1.3f };
        private static readonly CloudStretches AltocumulusStretches = new CloudStretches
            { Trait = 6, Minutes = 25.0, Chance = 0.16f, Least = 0.25f, Most = 0.9f, Skew = 1f };
        private const long BandsTrait = 8;
        private const long StreakTurnTrait = 9;
        private const long StartTrait = 10;
        private const float StretchHold = 0.4f;   // share of a stretch that stays put before it eases to the next

        private static int loggedCloudMinute = -1;

        public static void UpdateHighClouds(Material cloudMaterial)
        {
            double minutes = CloudMinutes();
            float highClouds = AmountAt(minutes, HighCloudStretches);
            float ripples = AmountAt(minutes, RippleStretches);
            float veil = AmountAt(minutes, VeilStretches);
            float altocumulus = AmountAt(minutes, AltocumulusStretches);
            StretchAt(minutes, HighCloudStretchMinutes, out long stretch, out float toNext);
            float bands = Mathf.Lerp(RandomUnit(BandsTrait, stretch), RandomUnit(BandsTrait, stretch + 1), toNext);
            float streakAngle = 2f * Mathf.PI * RandomUnit(StreakTurnTrait, 0);
            float highCloudSetting = CloudConfig.HighCloudAmount != null ? CloudConfig.HighCloudAmount.Value : 1f;
            float altocumulusSetting = CloudConfig.AltocumulusAmount != null ? CloudConfig.AltocumulusAmount.Value : 1f;
            veil *= Mathf.Clamp01(highClouds / HighCloudStretches.Least) * Mathf.Clamp01(highCloudSetting);   // goes with the rest
            highClouds = Mathf.Clamp01(highClouds * highCloudSetting);
            altocumulus = Mathf.Clamp01(altocumulus * altocumulusSetting);

            cloudMaterial.SetFloat(Id("_HighCloudCoverage"), highClouds);
            cloudMaterial.SetFloat(Id("_HighCloudBands"), bands);
            cloudMaterial.SetFloat(Id("_HighCloudRipples"), ripples);
            cloudMaterial.SetFloat(Id("_HighCloudVeil"), veil);
            cloudMaterial.SetVector(Id("_HighCloudTurn"), new Vector4(Mathf.Cos(streakAngle), Mathf.Sin(streakAngle)));
            cloudMaterial.SetFloat(Id("_MidCloudCoverage"), altocumulus);

            int minute = (int)(Time.time / 60f);
            if (minute != loggedCloudMinute)
            {
                loggedCloudMinute = minute;
                Plugin.LogDetail($"[CloudSix] high clouds {highClouds:0.00} (bands {bands:0.00}, ripples {ripples:0.00}, veil {veil:0.00}), altocumulus {altocumulus:0.00}");
            }
        }

        // Where this raid is in its high clouds' comings and goings: a random start, then real time. Counted by the shape
        // clock of the low clouds, because CloudSix-FikaSync sends that to the co-op players.
        private static double CloudMinutes()
        {
            return RandomUnit(StartTrait, 0) * 1000.0 + macroEvolution / macroEvolveRate / 60.0;
        }

        private static float AmountAt(double minutes, CloudStretches kind)
        {
            StretchAt(minutes, kind.Minutes, out long stretch, out float toNext);
            return Mathf.Lerp(StretchAmount(kind, stretch), StretchAmount(kind, stretch + 1), toNext);
        }

        private static float StretchAmount(CloudStretches kind, long stretch)
        {
            if (RandomUnit(kind.Trait, stretch) >= kind.Chance)
                return 0f;
            return Mathf.Lerp(kind.Least, kind.Most, Mathf.Pow(RandomUnit(kind.Trait + 1, stretch), kind.Skew));
        }

        // Which stretch this is, and how far (0-1, eased) it has turned into the next one.
        private static void StretchAt(double minutes, double length, out long stretch, out float toNext)
        {
            double at = minutes / length;
            stretch = (long)Math.Floor(at);
            toNext = Mathf.SmoothStep(0f, 1f, ((float)(at - stretch) - 0.5f * StretchHold) / (1f - StretchHold));
        }

        // 0..1, this raid's own; each trait has its own numbers. Seeded by the wind direction: rolled once per raid, and
        // CloudSix-FikaSync gives the co-op players the host's.
        private static float RandomUnit(long trait, long index)
        {
            long raid = ((long)BitConverter.SingleToInt32Bits(lastWindDirection.x) << 32) | (uint)BitConverter.SingleToInt32Bits(lastWindDirection.y);
            return (Scramble(unchecked(Scramble((ulong)raid) + (ulong)((trait << 32) + index))) >> 40) / (float)(1UL << 24);
        }

        private static ulong Scramble(ulong z)   // splitmix64
        {
            unchecked
            {
                z += 0x9E3779B97F4A7C15UL;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }
        }

        public static void UpdateMaterial(Material cloudMaterial, float timeOfDay)
        {
            if (cloudMaterial == null)
                return;
            var todSky = EngineCalls.Sky();

            // === WIND ===
            float windSpeedMult = 1.2f;
            windOffset.x += lastWindDirection.x * smoothedWindSpeed * windSpeedMult * Time.deltaTime;
            windOffset.z += lastWindDirection.y * smoothedWindSpeed * windSpeedMult * Time.deltaTime;
            windOffset.y += smoothedWindSpeed * Time.deltaTime * 0.00005f;
            cloudMaterial.SetVector(Id("_WindOffset"), windOffset);

            macroOffset += new Vector3(
                lastWindDirection.x * smoothedWindSpeed,
                0,
                lastWindDirection.y * smoothedWindSpeed
            ) * macroWindFactor * Time.deltaTime;
            cloudMaterial.SetVector(Id("_MacroOffset"), macroOffset);

            // Evolve the field's SHAPE over time (not just translate it): the shader slides the macro
            // sample along the noise volume's vertical axis, so coverage changes read as clouds forming
            // and dissipating in place instead of a uniform in-place grow/shrink. Decoupled from wind.
            macroEvolution += macroEvolveRate * Time.deltaTime;
            cloudMaterial.SetFloat(Id("_MacroEvolution"), macroEvolution);

            // === SUN / MOON DIRECTIONS ===
            cloudMaterial.SetVector(Id("_SunDirection"), todSky.LocalSunDirection);
            cloudMaterial.SetVector(Id("_MoonDirection"), todSky.LocalMoonDirection);

            // === INTENSITIES ===
            float sunHeight = todSky.LocalSunDirection.y;
            CalculateIntensities(todSky, out float sunIntensity, out float moonIntensity);
            cloudMaterial.SetFloat(Id("_SunIntensity"), sunIntensity);
            cloudMaterial.SetFloat(Id("_MoonIntensity"), moonIntensity);

            // Golden-ratio dither phase from a real frame counter (mod keeps the float precise) — TAA-friendly,
            // and frame-indexed so it can't beat into a pulse the way _Time-based did. Stepped once per
            // ditherPhaseStride frames (see the field comment for the Nubis reasoning).
            float ditherPhase = ditherPhaseStride > 0
                ? (((Time.frameCount / ditherPhaseStride) % 8192) * 0.61803398875f) % 1f
                : 0f;
            cloudMaterial.SetFloat(Id("_DitherPhase"), ditherPhase);
            // === SUN / MOON COLOR ===
            // Physical sun colour from OUR atmosphere (see SunTransmittanceColor): neutral-warm at noon,
            // orange/red at sunset, and it MATCHES the sky. Falls back to the TOD colours when the toggle's off.
            Color sunColor;
            if (CloudConfig.SunColorFromSky == null || CloudConfig.SunColorFromSky.Value)
            {
                float strength = CloudConfig.SunColorStrength != null ? CloudConfig.SunColorStrength.Value : 1f;
                Color physical = SunTransmittanceColor(todSky.SunDirection.y, cloudTopHeight);
                sunColor = Color.Lerp(Color.white, physical, Mathf.Clamp01(strength));
            }
            else
            {
                float lowSun = 1f - Mathf.Clamp01(sunHeight / lowSunWarmHeight);  // 0 sun-up, 1 at horizon
                sunColor = NightLight.Undimmed(Color.Lerp(todSky.SunLightColor, todSky.SunSkyColor, lowSun * lowSunWarmAmount));
            }
            cloudMaterial.SetColor(Id("_SunColor"), sunColor);
            // With our sky on, the shader takes the sunlight at each cloud's own height from the transmittance LUT;
            // these carry the Sun Color settings over to it.
            cloudMaterial.SetVector(Id("_SunHue"), new Vector4(
                CloudConfig.SunColorFromSky == null || CloudConfig.SunColorFromSky.Value ? 1f : 0f,
                CloudConfig.SunColorStrength != null ? CloudConfig.SunColorStrength.Value : 1f,
                CloudConfig.SunColorWarmth != null ? CloudConfig.SunColorWarmth.Value : 1f, 0f));
            cloudMaterial.SetVector(Id("_MoonColor"), MoonLight(todSky));

            // Sun/moon DISC colors = TOD's own mesh colors (what it would have tinted its sun/moon billboards,
            // which we hide), so the disc tracks the vanilla sun/moon look across the day/night cycle.
            // Undimmed: the shader dims its finished picture (_CloudSixNightLight).
            cloudMaterial.SetColor(Id("_SunDiscColor"), NightLight.Undimmed(todSky.SunMeshColor));
            cloudMaterial.SetColor(Id("_MoonDiscColor"), NightLight.Undimmed(todSky.MoonMeshColor));

            // Realistic moon: hand the shader the game's actual lunar surface texture so our sphere-shaded disc
            // shows the real moon face. Reading the material is fine even though we hide the game's moon.
#if SPT50
            Material moonMat = GameSky.Sky.Profile._moonMaterial;
            Texture moonTex = moonMat != null && moonMat.HasProperty(Id("_MainTex")) ? moonMat.GetTexture(Id("_MainTex")) : null;
            if (moonTex != null)
                cloudMaterial.SetTexture(Id("_MoonTex"), moonTex);
#else
            var moonMat = todSky.Components != null ? todSky.Components.MoonMaterial : null;
            if (moonMat != null)
            {
                var moonTex = moonMat.mainTexture != null ? moonMat.mainTexture : moonMat.GetTexture(Id("_MainTex"));
                if (moonTex != null)
                    cloudMaterial.SetTexture(Id("_MoonTex"), moonTex);
            }
#endif

            // === AMBIENT (base Tarkov gradient + daytime/coverage desaturation) ===
#if SPT41
            if (cachedTopAmbient == null && WeatherController.Instance?.TimeOfDayController != null)
                cachedTopAmbient = WeatherController.Instance.TimeOfDayController.AddTopAmbient;
#endif

            if (cachedTopAmbient != null)
            {
                float time = Mathf.Clamp01(todSky.SunDirection.y * 0.5f + 0.5f);  // full gradient, world sun height
                Color ambient = cachedTopAmbient.Evaluate(time);

                // The gradient's daytime end is sky-blue. Pull it toward neutral so it doesn't read
                // as a cold cast — only during the day (dawn/dusk/night colors stay untouched), and
                // harder as cloud cover rises, since that's when ambient dominates the look.
                float dayAmount = Mathf.Clamp01(todSky.SunDirection.y / 0.2f);  // 0 at horizon, 1 once sun is up
                float cloudCover = 0f;
                if (EngineCalls.HasWeather)
                    cloudCover = ShownCoverage;  // match the slewed cloud coverage

                float desat = Mathf.Clamp01(dayAmount * (AmbientDaytimeDesat + cloudCover * AmbientCloudDesat));
                float lum = ambient.r * 0.2126f + ambient.g * 0.7152f + ambient.b * 0.0722f;
                ambient.r = Mathf.Lerp(ambient.r, lum, desat);
                ambient.g = Mathf.Lerp(ambient.g, lum, desat);
                ambient.b = Mathf.Lerp(ambient.b, lum, desat);

                ambient.a = 1f;
                cloudMaterial.SetColor(Id("_AmbientColor"), ambient);
            }

            // === ATMOSPHERE-DRIVEN AMBIENT ===
            // Feed the cloud shader our own sky-view LUT so the ambient/skylight on the clouds comes from the
            // custom Hillaire atmosphere (colour + sunset warmth), directionally split top/bottom in-shader,
            // instead of the flat TOD tint set just above. Gated on the sky actually being baked; when it
            // isn't ready we leave the toggle off so the clouds fall back to _AmbientColor above.
            bool atmAmbient = CloudConfig.AtmosphereAmbient != null && CloudConfig.AtmosphereAmbient.Value
                              && SkyAtmosphere.Ready && SkyAtmosphere.SkyViewLut != null;
            cloudMaterial.SetFloat(Id("_UseAtmosphereAmbient"), atmAmbient ? 1f : 0f);
            if (atmAmbient)
                cloudMaterial.SetTexture(Id("_SkyViewLut"), SkyAtmosphere.SkyViewLut);
            cloudMaterial.SetFloat(Id("_AtmScreenGamma"), SkyAtmosphere.ScreenGamma(todSky.SunDirection.y));

            // Transmittance LUT: the clouds are lit by the sun as seen at THEIR altitude (still lit after the
            // ground's sunset). Independent of the ambient toggle; falls back to the ground sun when off.
            bool atmSun = SkyAtmosphere.Ready && SkyAtmosphere.TransLut != null;
            cloudMaterial.SetFloat(Id("_UseAtmosphereSun"), atmSun ? 1f : 0f);
            if (atmSun)
                cloudMaterial.SetTexture(Id("_SkyTransLut"), SkyAtmosphere.TransLut);

            // === HAZE ===
            float dayTransition = Mathf.InverseLerp(-0.1f, 0.1f, sunHeight);
            Color dayHaze = todSky.SunSkyColor;
            Color nightHaze = todSky.MoonSkyColor;
            Color finalHaze = NightLight.Undimmed(Color.Lerp(nightHaze, dayHaze, dayTransition));
            cloudMaterial.SetColor(Id("_HazeColor"), finalHaze);
        }

        // The moon's light on the clouds. The game's own moon light only gives how much of it there is (its height, the
        // fog); its strength and colour are set so that clouds facing the moon come out as bright and as neutral as the
        // moonlit snow on the ground, and it follows the phase.
        private const float MoonLightGain = 14f;
        private static readonly Vector3 MoonLightTint = new Vector3(0.94f, 1f, 1.1f);

        private static Vector4 MoonLight(TOD_Sky todSky)
        {
            Color game = NightLight.Undimmed(todSky.MoonLightColor);
            float brightness = 0.2126f * game.r + 0.7152f * game.g + 0.0722f * game.b;
            float litShare = 0.5f - 0.5f * Vector3.Dot(todSky.LocalSunDirection.normalized, todSky.LocalMoonDirection.normalized);
            return MoonLightTint * (brightness * litShare * MoonLightGain);
        }

        private static void CalculateIntensities(TOD_Sky todSky, out float sunIntensity, out float moonIntensity)
        {
            float sunHeight = todSky.LocalSunDirection.y;

            // Sun: starts lighting clouds earlier in sunrise/later in sunset
            float sunT = Mathf.Clamp01(Mathf.InverseLerp(-0.3f, 0.0f, sunHeight));
            // Drop intensity toward the horizon (instead of pinning 1.5 for any sun above 0) so the warm
            // low-sun color reads instead of clipping to white: lowSunIntensity at the horizon -> 1.5 high.
            float highSun = Mathf.Clamp01(sunHeight / 0.3f);
            float peak = CloudConfig.SunIntensity != null ? CloudConfig.SunIntensity.Value : 1.5f;   // high-sun sun brightness (config)
            sunIntensity = sunT * Mathf.Lerp(lowSunIntensity, peak, highSun);

            // Moon: fades in as sun drops
            float moonT = Mathf.Clamp01(Mathf.InverseLerp(0.0f, -0.15f, sunHeight));
            moonT = moonT * moonT;
            moonIntensity = moonT * (CloudConfig.MoonIntensity != null ? CloudConfig.MoonIntensity.Value : moonIntensityScale);
        }
    }
}