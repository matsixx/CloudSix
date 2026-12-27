// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using Il2CppInterop.Runtime.InteropTypes.Arrays;
using RenderStackStructure.PbrSkyStructure;
using System;
using UnityEngine;

namespace CloudSix.Source
{
    // The light on the ground
    internal partial class CustomCloudController
    {
        // ===== Ground lighting override (scene light + ambient from OUR atmosphere) =====
        // Tarkov's scene lighting comes from two gradients of its sky profile: LightColor (the sun/directional colour
        // on EVERYTHING) and AddTopAmbient (the ambient fill). We swap the HUE of those to our atmosphere's sun/sky
        // colour while KEEPING the game's tuned brightness (so exposure stays right), so the ground finally matches
        // the custom sky + clouds. Gated to daytime (night keeps the vanilla moon look) and behind a toggle. The keys
        // are written into the game's own gradients and put back on toggle-off / raid end.
        private sealed class GameGradient
        {
            private readonly Gradient _game, _vanilla;
            private readonly Il2CppStructArray<GradientColorKey> _vanillaColors;
            private readonly Il2CppStructArray<GradientAlphaKey> _vanillaAlphas;
            private readonly GradientMode _vanillaMode;
            private bool _overridden;

            public GameGradient(Gradient game)
            {
                _game = game;
                _vanillaColors = game.colorKeys;
                _vanillaAlphas = game.alphaKeys;
                _vanillaMode = game.mode;
                _vanilla = new Gradient { colorKeys = _vanillaColors, alphaKeys = _vanillaAlphas, mode = _vanillaMode };
            }

            public Gradient Original => _vanilla;
            public Color Vanilla(float time) => _vanilla.Evaluate(time);
            public Color Now(float time) => _overridden ? _game.Evaluate(time) : _vanilla.Evaluate(time);

            public void Set(Color color)
            {
                _game.colorKeys = new[] { new GradientColorKey(color, 0f), new GradientColorKey(color, 1f) };
                _game.alphaKeys = new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) };
                _overridden = true;
            }

            public void Restore()
            {
                if (!_overridden) return;
                _game.colorKeys = _vanillaColors;
                _game.alphaKeys = _vanillaAlphas;
                _game.mode = _vanillaMode;
                _overridden = false;
            }
        }

        private static GameGradient _lightColor, _topAmbient;
        private static Gradient cachedTopAmbient => _topAmbient?.Original;
        private static IntPtr _gradientsOf;   // the sky profile they were taken from

        // Before anything of the frame reads them. A map's own sky profile brings its own gradients.
        public static void TakeGradients(PbrSkyProfile profile)
        {
            if (profile.Pointer == _gradientsOf) return;
            RestoreGroundLighting();
            _gradientsOf = profile.Pointer;
            HarmonicsParameters light = profile._harmonicsParameters;
            _lightColor = light.LightColor != null ? new GameGradient(light.LightColor) : null;
            _topAmbient = light.AddTopAmbient != null ? new GameGradient(light.AddTopAmbient) : null;
        }

        // Where the sun's height is on the gradients
        private static float GradientTime(float sunElevSin) => Mathf.Clamp01(sunElevSin * 0.5f + 0.5f);

        public static void UpdateGroundLighting()
        {
            bool on = CloudConfig.GroundLightingFromSky != null && CloudConfig.GroundLightingFromSky.Value;
            if (!on) { RestoreGroundLighting(); return; }

            float sunElev = GameSky.SunDirection.y;
            float param = GradientTime(sunElev);
            float dayBlend = Mathf.Clamp01(sunElev / 0.1f);       // 0 at/below horizon, 1 once the sun is up (night = vanilla)
            float strength = CloudConfig.GroundLightingStrength != null ? CloudConfig.GroundLightingStrength.Value : 1f;
            float t = dayBlend * Mathf.Clamp01(strength);

            // LightColor: keep the default's brightness, swap the hue to our physical sun colour.
            if (_lightColor != null)
            {
                Color def = _lightColor.Vanilla(param);
                Color hue = SunTransmittanceColor(sunElev, 0f);            // ground-level sun (full atmospheric path)
                _lightColor.Set(Color.Lerp(def, hue * def.maxColorComponent, t));
            }

            // AddTopAmbient: same, with our sky-ambient hue (Rayleigh blue by day, warming toward the sun low).
            if (_topAmbient != null)
            {
                Color def = _topAmbient.Vanilla(param);
                Color hue = SkyAmbientHue(sunElev);
                _topAmbient.Set(Color.Lerp(def, hue * def.maxColorComponent, t));
            }
        }

        // Put the vanilla gradients back (toggle-off / raid end). Safe to call when inactive.
        public static void RestoreGroundLighting()
        {
            _lightColor?.Restore();
            _topAmbient?.Restore();
        }

        // Raid end: the next map may bring other gradients.
        public static void ForgetGradients()
        {
            RestoreGroundLighting();
            _lightColor = _topAmbient = null;
            _gradientsOf = IntPtr.Zero;
        }

        // The colour the game gives its light now, and the one at full day.
        internal static bool LightColors(out Color now, out Color fullDay)
        {
            now = fullDay = default;
            if (_lightColor == null) return false;
            now = _lightColor.Now(GradientTime(GameSky.SunDirection.y));
            fullDay = _lightColor.Vanilla(1f);
            return true;
        }
    }
}
