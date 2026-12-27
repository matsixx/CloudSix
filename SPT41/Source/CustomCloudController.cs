// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using EFT.Weather;
using UnityEngine;

namespace CloudSix.Source
{
    internal partial class CustomCloudController
    {
        private const float MAX_MOON_INTENSITY = 0.05f;
        public static Gradient cachedTopAmbient;
        public static float DesaturationStrength = 1.3f;
        public static float NightAmbientMultiplier = 0.2f;
        public Gradient ambientGradient;

        // CloudSix-FikaSync sends the clients the host's cloud heights once: with it they stay as first rolled.
        public static bool heightsFollowStartWeather = true;

        // ===== Ground lighting override (scene light + ambient from OUR atmosphere) =====
        // Tarkov's scene lighting comes from WeatherController.TimeOfDayController's gradients: LightColor (the
        // sun/directional colour on EVERYTHING) and AddTopAmbient (the ambient fill). We swap the HUE of those
        // to our atmosphere's sun/sky colour while KEEPING the game's tuned brightness (so exposure stays
        // right), so the ground finally matches the custom sky + clouds. Gated to daytime (night keeps the
        // vanilla moon look) and behind a toggle; defaults are cached and restored on toggle-off / raid end.
        // Mechanism confirmed from the HollywoodGraphics mod, which overrides LightColor the same way.
        private static bool _groundLightActive = false;
        private static Gradient _defaultLightColor;
        private static Gradient _defaultTopAmbient;
        private static Gradient _overrideLightColor;
        private static Gradient _overrideTopAmbient;
        private static readonly GradientAlphaKey[] _flatAlpha = { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) };
        private static readonly GradientColorKey[] _lightKeys = new GradientColorKey[2];
        private static readonly GradientColorKey[] _ambKeys = new GradientColorKey[2];

        public static void UpdateGroundLighting(TOD_Sky todSky)
        {
            var todc = WeatherController.Instance != null ? WeatherController.Instance.TimeOfDayController : null;
            if (todc == null || todSky == null) return;

            bool on = CloudConfig.GroundLightingFromSky != null && CloudConfig.GroundLightingFromSky.Value;
            if (!on) { RestoreGroundLighting(); return; }

            if (!_groundLightActive)
            {
                _defaultLightColor = todc.LightColor;     // cache the vanilla gradients (static presets)
                _defaultTopAmbient = todc.AddTopAmbient;
                _overrideLightColor = new Gradient();      // reused flat gradients (mutated per frame, no GC)
                _overrideTopAmbient = new Gradient();
                _groundLightActive = true;
            }

            float sunElev = todSky.SunDirection.y;
            float param = Mathf.Clamp01(sunElev * 0.5f + 0.5f);   // sun elevation -> 0..1 (how the ambient gradient is keyed)
            float dayBlend = Mathf.Clamp01(sunElev / 0.1f);       // 0 at/below horizon, 1 once the sun is up (night = vanilla)
            float strength = CloudConfig.GroundLightingStrength != null ? CloudConfig.GroundLightingStrength.Value : 1f;
            float t = dayBlend * Mathf.Clamp01(strength);

            // LightColor: keep the default's brightness, swap the hue to our physical sun colour.
            if (_defaultLightColor != null)
            {
                Color def = _defaultLightColor.Evaluate(param);
                Color hue = SunTransmittanceColor(sunElev, 0f);            // ground-level sun (full atmospheric path)
                Color outc = Color.Lerp(def, hue * def.maxColorComponent, t);
                _lightKeys[0] = new GradientColorKey(outc, 0f);
                _lightKeys[1] = new GradientColorKey(outc, 1f);
                _overrideLightColor.SetKeys(_lightKeys, _flatAlpha);
                todc.LightColor = _overrideLightColor;
            }

            // AddTopAmbient: same, with our sky-ambient hue (Rayleigh blue by day, warming toward the sun low).
            if (_defaultTopAmbient != null)
            {
                Color def = _defaultTopAmbient.Evaluate(param);
                Color hue = SkyAmbientHue(sunElev);
                Color outc = Color.Lerp(def, hue * def.maxColorComponent, t);
                _ambKeys[0] = new GradientColorKey(outc, 0f);
                _ambKeys[1] = new GradientColorKey(outc, 1f);
                _overrideTopAmbient.SetKeys(_ambKeys, _flatAlpha);
                todc.AddTopAmbient = _overrideTopAmbient;
            }
        }

        // Put the vanilla gradients back (toggle-off / raid end). Safe to call when inactive.
        public static void RestoreGroundLighting()
        {
            if (!_groundLightActive) return;
            var todc = WeatherController.Instance != null ? WeatherController.Instance.TimeOfDayController : null;
            if (todc != null)
            {
                if (_defaultLightColor != null) todc.LightColor = _defaultLightColor;
                if (_defaultTopAmbient != null) todc.AddTopAmbient = _defaultTopAmbient;
            }
            _groundLightActive = false;
        }

        // The game's own sun colour gradient (while the ground lighting runs, todc.LightColor is our flat one).
        internal static Gradient VanillaLightColor(ToDController todc) =>
            _groundLightActive && _defaultLightColor != null ? _defaultLightColor : todc.LightColor;
    }
}
