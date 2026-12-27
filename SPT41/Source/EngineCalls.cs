// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using EFT.Weather;
using System.Diagnostics;
using UnityEngine;

namespace CloudSix.Source
{
    // What the shared code asks the engine or the game that is found another way in each SPT version. SPT50 has the same ones.
    internal static class EngineCalls
    {
        public const string ExposureStep = "Prism's exposure step";

        public static TOD_Sky Sky() => MonoBehaviourSingleton<TOD_Sky>.Instance;
        public static WeatherController Weather() => WeatherController.Instance;
        public static bool HasWeather => WeatherController.Instance != null;
        public static bool ReversedZ => SystemInfo.usesReversedZBuffer;

        // SPT 5.0 frees what only a plugin holds.
        [Conditional("SPT50")]
        public static void Hold(Object made) { }
    }
}
