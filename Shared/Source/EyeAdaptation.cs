// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using EFT.EnvironmentEffect;
using System;
using UnityEngine;

namespace CloudSix.Source
{
    // CloudSix's own eye adaptation, replacing the game's (SPT 4.1: Prism, SPT 5.0: Autoexposure). The game meters a
    // plain average of the whole frame, sky included, and applies exposure = clamp(middleGrey / average, lower, upper)
    // (read from the compiled shaders; Prism's average also clamps at 1.0). Our HDR sky pegs that average, so the
    // exposure collapsed whenever sky was in view. Here we meter the same frame ourselves and hand the game the result
    // through its limits (lower = upper = our exposure), the mechanism World Exposure already uses.
    //
    // Meter: Unreal's histogram mode - drop the darkest/brightest 10%, average the LOG luminance of the rest -
    // with sky pixels (far depth) weighted down (HDRP/Unreal metering-mask idea) and the player's own gun and arms
    // (near depth) left out: a dark gun going out of view must not dim the world.
    // Response: stops against a FIXED daylight reference (Daylight Brightness: an ordinary daytime outdoor view,
    // a setting - measured on demand, never by itself), so the same view always gets the same exposure: interiors, dawn and dusk brighten, bright views
    // dim, by Adaptation Strength within the Max limits. (Until 2026-10-14 the reference was learned - a 90 s
    // average of what was seen while the game flagged "outdoor" - and that made it depend on what you had just
    // looked at, on interiors the game does not flag, and kept dawn at World Exposure.)
    internal static partial class EyeAdaptation
    {
        private const int MeterW = 512, MeterH = 256, MeterMip = 3;      // read back as 64x32 cells
        private const int CellW = 64, CellH = 32, CellN = CellW * CellH;
        private const int GridW = 32, GridH = 16, GridN = GridW * GridH; // the histogram's blocks, 2x2 cells each
        private const int CellsPerBlock = CellW / GridW;
        private const float DarkenRate = 3f, BrightenRate = 1f;   // 1/s (Unreal: 3 toward bright, 1 toward dark)
        private const float MeasureSeconds = 10f;                  // readings averaged into the daylight reference
        private const float StaleAfter = 0.5f;                     // s without a new reading: back to World Exposure
        private const float LostAfter = 1f;                        // s a readback may take before it is given up

        // Closer than this = the player's own gun and arms (m): not metered. When that leaves too little of the view
        // (up against a wall) it counts again: fully at NearCountsAt of the view left, not at all from NearIgnoredAt.
        private const float GunReach = 1f;
        private const float NearCountsAt = 0.1f, NearIgnoredAt = 0.4f;
        // What the gun covers counts as the rest of its row (it mostly hides ground: left out, the sky would weigh
        // more). A row with less than this showing is only made up to 1 / this.
        private const float LeastRowShown = 0.25f;

        // VR hidden-area mask: SteamVR blacks out the corners the lenses never show (~25 % of each eye on an Index),
        // drawn ~1.01x the near plane out. Closer than 2x the near plane is the mask, never metered.
        private const float MaskNearPlanes = 2f;

        private static RenderTexture meterRT, depthRT;
        private static bool pending, requestFailed;
        private static int pendingParts, generation;
        private static float pendingSince;
        private static int lastMeterFrame = -1;
        private static float skyRaw, gunRaw, maskRaw;   // raw depth of the limits, as reversed Z (1 = the near plane)

        private static readonly float[] cellColor = new float[CellN * 4];
        private static readonly float[] cellDepth = new float[CellN];
        private const byte Sky = 1, Gun = 2, Masked = 4;
        private static readonly byte[] cellKind = new byte[CellN];
        private static readonly byte[] rowKind = new byte[CellN];
        private static readonly float[] worldLum = new float[GridN], worldWeight = new float[GridN];
        private static readonly float[] nearLum = new float[GridN];
        private static readonly int[] nearCells = new int[GridN], rowShown = new int[GridH];
        private static readonly float[] sortLum = new float[GridN];
        private static readonly float[] sortW = new float[GridN];

        private static bool hasReading;
        private static int readings, readingsUsed;
        private static float lastReadingTime = -1f;
        private static float meteredLog2, currentStops, lastTarget;
        private static float skyFrac, skyRowsLow, skyRowsHigh, gunFrac, maskedFrac, nearCounts;
        private static bool lastHadDepth;
        private static float lastLogTime, firstUpdateTime = -1f;
        private static bool warnedNoMeter, warnedStale;

        // the daylight measurement in progress
        private static float measureSum, measureTime, measureLastAt;
        private static bool measuringManual;

        public static bool Active => CloudConfig.EyeAdaptation != null && !CloudConfig.EyeAdaptation.Value;

        // Raid end: drop the scene reference and forget this raid's adaptation state.
        public static void Reset()
        {
#if SPT41
            prism = null;
#endif
            pending = false;
            pendingParts = 0;
            generation++;                 // answers to requests made before this are ignored
            hasReading = false;
            lastReadingTime = -1f;
            currentStops = 0f;
            lastMeterFrame = -1;
            firstUpdateTime = -1f;
            warnedNoMeter = false;
            warnedStale = false;
            measureSum = measureTime = 0f;
            measuringManual = false;
        }

        private static float RawDepth(float distance, float near, float far) => near * (far - distance) / (distance * (far - near));

        private static void PartDone()
        {
            if (--pendingParts > 0)
                return;
            pending = false;
            if (requestFailed)
                return;
            lastHadDepth = depthRequested;
            if (!LogAverage(depthRequested, EngineCalls.ReversedZ, Mathf.Clamp01(CloudConfig.EyeSkyInfluence.Value), out float? log2))
                return;
            lastReadingTime = Time.unscaledTime;
            if (log2 == null)
                return;   // nothing but sky and the sky doesn't count: the last reading still stands
            meteredLog2 = log2.Value;
            hasReading = true;
            readings++;
        }

        // What each cell shows; a cell beside the gun or the mask counts as it too (their edges cross cells).
        private static void SortCells(bool haveDepth, bool reversedZ)
        {
            if (!haveDepth)
            {
                Array.Clear(cellKind, 0, CellN);
                return;
            }
            for (int i = 0; i < CellN; i++)
            {
                float raw = reversedZ ? cellDepth[i] : 1f - cellDepth[i];
                rowKind[i] = raw >= maskRaw ? Masked : raw >= gunRaw ? Gun : raw < skyRaw ? Sky : (byte)0;
            }
            for (int y = 0; y < CellH; y++)
                for (int x = 0; x < CellW; x++)
                {
                    int i = y * CellW + x, near = rowKind[i];
                    if (x > 0) near |= rowKind[i - 1];
                    if (x < CellW - 1) near |= rowKind[i + 1];
                    cellKind[i] = (byte)(rowKind[i] & Sky | near & (Gun | Masked));
                }
            // then up and down, each cell from its neighbours before they were spread
            for (int x = 0; x < CellW; x++)
            {
                int above = 0;
                for (int i = x; i < CellN; i += CellW)
                {
                    int own = cellKind[i] & (Gun | Masked), below = i + CellW < CellN ? cellKind[i + CellW] & (Gun | Masked) : 0;
                    cellKind[i] = (byte)(cellKind[i] | above | below);
                    above = own;
                }
            }
        }

        // The view's log average luminance (log2). False = nothing readable; null = only sky, and that doesn't count.
        private static bool LogAverage(bool haveDepth, bool reversedZ, float skyInfluence, out float? log2)
        {
            log2 = null;
            SortCells(haveDepth, reversedZ);
            int valid = 0, gun = 0, masked = 0, skyLow = 0, skyHigh = 0;
            Array.Clear(worldLum, 0, GridN);
            Array.Clear(worldWeight, 0, GridN);
            Array.Clear(nearLum, 0, GridN);
            Array.Clear(nearCells, 0, GridN);
            Array.Clear(rowShown, 0, GridH);
            for (int i = 0; i < CellN; i++)
            {
                int kind = cellKind[i];
                if ((kind & Masked) != 0)
                {
                    masked++;
                    continue;
                }
                // the game's own luminance weights
                float l = 0.22f * cellColor[i * 4] + 0.707f * cellColor[i * 4 + 1] + 0.071f * cellColor[i * 4 + 2];
                if (!(l >= 0f) || float.IsInfinity(l))   // NaN fails the comparison
                    continue;
                valid++;
                int block = i / CellW / CellsPerBlock * GridW + i % CellW / CellsPerBlock;
                if ((kind & Gun) != 0)
                {
                    gun++;
                    nearLum[block] += l;
                    nearCells[block]++;
                    continue;
                }
                float w = 1f;
                if ((kind & Sky) != 0)
                {
                    w = skyInfluence;
                    if (i < CellN / 2) skyLow++; else skyHigh++;
                }
                rowShown[block / GridW]++;
                worldLum[block] += w * l;
                worldWeight[block] += w;
            }
            maskedFrac = masked / (float)CellN;
            if (valid == 0)
                return false;
            gunFrac = (float)gun / valid;
            skyFrac = (float)(skyLow + skyHigh) / valid;
            skyRowsLow = skyLow / (CellN * 0.5f);
            skyRowsHigh = skyHigh / (CellN * 0.5f);
            nearCounts = Mathf.InverseLerp(NearIgnoredAt, NearCountsAt, 1f - gunFrac);

            int n = 0;
            float wTotal = 0f;
            for (int row = 0; row < GridH; row++)
            {
                float covered = 0f, shown = rowShown[row];
                for (int block = row * GridW; block < (row + 1) * GridW; block++)
                    covered += nearCells[block];
                float fill = covered > 0f ? 1f + (1f - nearCounts) * covered / Mathf.Max(shown, LeastRowShown * (shown + covered)) : 1f;
                for (int block = row * GridW; block < (row + 1) * GridW; block++)
                {
                    float w = fill * worldWeight[block] + nearCounts * nearCells[block];
                    if (w <= 0f)
                        continue;
                    sortLum[n] = Mathf.Max((fill * worldLum[block] + nearCounts * nearLum[block]) / w, 1e-5f);
                    sortW[n] = w;
                    wTotal += w;
                    n++;
                }
            }
            if (n < 8)
                return true;

            // Histogram window: discard the darkest and brightest 10% (by weight), log-average what is left.
            Array.Sort(sortLum, sortW, 0, n);
            float lo = wTotal * 0.10f, hi = wTotal * 0.90f, acc = 0f, sum = 0f, wsum = 0f;
            for (int k = 0; k < n; k++)
            {
                float w0 = acc;
                acc += sortW[k];
                float wIn = Mathf.Min(acc, hi) - Mathf.Max(w0, lo);
                if (wIn <= 0f)
                    continue;
                sum += wIn * Mathf.Log(sortLum[k]);
                wsum += wIn;
            }
            if (wsum > 0f)
                log2 = sum / wsum * 1.442695f;   // ln -> log2
            return true;
        }

        // Measure Daylight Brightness Now: the log average of MeasureSeconds of readings becomes the reference.
        // Only on demand - an automatic measurement (sun up + some sky in view) also fired in a dark building
        // looking out of a door, and set -5.16 (his log 2026-10-14: every outdoor view at half brightness).
        private static void MeasureDaylight(float now)
        {
            if (readings == readingsUsed)
                return;                   // no new reading since the last frame
            readingsUsed = readings;

            if (!CloudConfig.EyeMeasureNow.Value)
            {
                measuringManual = false;
                measureSum = measureTime = 0f;
                return;
            }
            if (!measuringManual)
            {
                measuringManual = true;
                measureSum = measureTime = 0f;
                measureLastAt = now;
                Plugin.MyLog.LogInfo($"[CloudSix] Eye adaptation: measuring Daylight Brightness for {MeasureSeconds:0} s - keep looking around outdoors.");
            }

            float dt = Mathf.Min(now - measureLastAt, 0.1f);
            measureLastAt = now;
            measureSum += meteredLog2 * dt;
            measureTime += dt;
            if (measureTime < MeasureSeconds)
                return;

            float reference = measureSum / measureTime;
            CloudConfig.EyeDaylight.Value = reference;
            var tod = EngineCalls.Sky();
            Plugin.MyLog.LogInfo($"[CloudSix] Eye adaptation: Daylight Brightness measured = {reference:0.00} (log2 luminance), " +
                                 $"sun {SunDegrees(tod):0} deg up. Views this bright get exactly World Exposure.");
            CloudConfig.EyeMeasureNow.Value = false;
            measuringManual = false;
            measureSum = measureTime = 0f;
        }

        internal static float SunDegrees(TOD_Sky tod) =>
            tod != null ? Mathf.Asin(Mathf.Clamp(tod.SunDirection.y, -1f, 1f)) * Mathf.Rad2Deg : 90f;

        // One frame of the eye's own easing. NightLight eases with it too, so the dimming and the eye cancel out.
        internal static float Ease(float current, float target)
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.25f);
            float rate = (target < current ? DarkenRate : BrightenRate) * Mathf.Max(CloudConfig.EyeSpeed.Value, 0.01f);
            return current + (target - current) * (1f - Mathf.Exp(-dt * rate));
        }

        // Once per frame, before rendering: the exposure multiplier to hand the game (both eyes get the same one).
        public static float Update()
        {
            float worldExposure = CloudConfig.WorldExposure.Value;
            float now = Time.unscaledTime;
            if (firstUpdateTime < 0f)
                firstUpdateTime = now;
            var env = EnvironmentManager.Instance;
            bool thermal = env != null && env.IsMainThermalVisionOn;

            if (!hasReading && !warnedNoMeter && now - firstUpdateTime > 10f)
            {
                Plugin.MyLog.LogWarning("[CloudSix] Eye adaptation has no meter reading after 10 s (" + EngineCalls.ExposureStep + " is not running on this camera) - staying at World Exposure.");
                warnedNoMeter = true;
            }
            // A meter that stops answering must not hold its last verdict (a dark room's brightening, kept outdoors).
            bool fresh = hasReading && now - lastReadingTime <= StaleAfter;
            if (hasReading && !fresh && !warnedStale)
            {
                // a long frame (raid loading) does it too: only with Log Eye Adaptation
                if (CloudConfig.EyeLog.Value)
                    Plugin.MyLog.LogInfo($"[CloudSix] Eye adaptation: no new meter reading for {StaleAfter} s - easing back to World Exposure until they resume.");
                warnedStale = true;
            }
            else if (fresh)
                warnedStale = false;

            if (fresh)
                MeasureDaylight(now);

            float reference = CloudConfig.EyeDaylight.Value;
            // The same rule at every hour. It would lift a night to a grey day, so NightLight dims the night by what the
            // eye gives back - only while it does (the thermal image is not the scene we metered).
            var tod = EngineCalls.Sky();
            bool adapts = fresh && !thermal;
            NightLight.Update(tod, adapts);
            float target = 0f;
            if (adapts)
            {
                float strength = Mathf.Clamp01(CloudConfig.EyeStrength.Value);
                target = Mathf.Clamp((reference - meteredLog2) * strength,
                                     -Mathf.Max(CloudConfig.EyeMaxDarken.Value, 0f), Mathf.Max(CloudConfig.EyeMaxBrighten.Value, 0f));
            }
            lastTarget = target;

            currentStops = Ease(currentStops, target);
            float exposure = worldExposure * Mathf.Pow(2f, currentStops);

            if (CloudConfig.EyeLog.Value && now - lastLogTime >= 1f)
            {
                lastLogTime = now;
                bool outdoor = env == null || env.Environment == EnvironmentType.Outdoor;
                string refText = $"daylight {reference:0.00}";
                string measuring = measureTime > 0f ? $" | measuring daylight {measureTime:0.0}/{MeasureSeconds:0} s" : "";
                Plugin.MyLog.LogInfo($"[CloudSix] EyeAdapt: scene {meteredLog2:0.00} {refText} (log2 luminance) | target {target:+0.00;-0.00} now {currentStops:+0.00;-0.00} stops -> exposure {exposure:0.00} | " +
                                     $"sun {SunDegrees(tod):0} deg, sunlight {NightLight.Sunlight:P0} of full day, night light x{NightLight.Factor:0.00} | " +
                                     $"reading {(hasReading ? (now - lastReadingTime).ToString("0.00") + " s old" : "none")} | sky {skyFrac:P0} (rows 0-7 {skyRowsLow:P0}, rows 8-15 {skyRowsHigh:P0}) depth={(lastHadDepth ? "yes" : "NO")} | gun and arms {gunFrac:P0} (counted {nearCounts:P0}) | VR mask {maskedFrac:P0} | game says {(outdoor ? "outdoor" : "indoor")}{measuring}");
            }
            return exposure;
        }
    }
}
