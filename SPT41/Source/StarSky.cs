// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using UnityEngine;

namespace CloudSix.Source
{
    internal static partial class StarSky
    {
        private static Texture2D MakeTable<T>(int width, int height, TextureFormat format, T[] pixels) where T : struct
        {
            var table = new Texture2D(width, height, format, false, true)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            table.SetPixelData(pixels, 0);
            table.Apply(false, true);
            return table;
        }
    }
}
