// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using RenderStackStructure.PbrSkyStructure;
using UnityEngine;

namespace CloudSix.Source
{
    // GameSky by the names SPT 4.1's sky has, for the shared code
    internal sealed class TOD_Sky
    {
        public static readonly TOD_Sky Instance = new TOD_Sky();

        public Vector3 SunDirection => GameSky.SunDirection;
        public Vector3 MoonDirection => GameSky.MoonDirection;
        public Vector3 LocalSunDirection => GameSky.SunDirection;     // the sky is not turned
        public Vector3 LocalMoonDirection => GameSky.MoonDirection;
        public Color SunLightColor => GameSky.SunLightColor;
        public Color MoonLightColor => GameSky.MoonLightColor;
        public Color SunSkyColor => GameSky.SunSkyColor;
        public Color MoonSkyColor => GameSky.MoonSkyColor;
        public Color SunMeshColor => GameSky.SunMeshColor;
        public Color MoonMeshColor => GameSky.MoonMeshColor;
        public TOD_CycleParameters Cycle => TODSkyProvider.Instance.Cycle;
        public Place World => new Place(GameSky.Sky.Profile._planet);

        public readonly struct Place
        {
            private readonly Planet _planet;
            public Place(Planet planet) => _planet = planet;
            public float UTC => _planet._utc;
            public float Latitude => _planet._latitude;
            public float Longitude => _planet._longitude;
        }
    }
}
