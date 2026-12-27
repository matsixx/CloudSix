// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using EFT.Weather;
using Il2CppInterop.Runtime.InteropTypes;
using System.Diagnostics;
using UnityEngine;

namespace CloudSix.Source
{
    // What the shared code asks the engine or the game that is found another way in each SPT version. SPT41 has the same ones.
    internal static class EngineCalls
    {
        public const string ExposureStep = "the game's exposure step";

        public static TOD_Sky Sky() => GameSky.HasSky ? TOD_Sky.Instance : null;
        public static IWeatherController Weather() => GameSky.ReadWeather() ? WeatherController.Instance : null;
        public static bool HasWeather => true;                // the clouds only run with it
        public static bool ReversedZ => true;                 // D3D11

        // Unity does not see references held by a plugin.
        [Conditional("SPT50")]
        public static void Hold(Object made) => made.hideFlags = HideFlags.HideAndDontSave;

        // FitToGame.targets puts it in place of "is" and "as" with a type of the game's: a wrapper is one of the DECLARED
        // type, so C#'s own never find a derived one. This asks the game's object itself.
        public static T AsGame<T>(object thing) where T : Il2CppObjectBase => thing is Il2CppObjectBase known ? known.TryCast<T>() : null;
    }
}
