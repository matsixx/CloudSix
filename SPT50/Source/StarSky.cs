// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace CloudSix.Source
{
    internal static partial class StarSky
    {
        // (the game was built without SetPixelData)
        private static Texture2D MakeTable(int width, int height, TextureFormat format, Vector4[] pixels) =>
            MakeTable(width, height, format, MemoryMarshal.Cast<Vector4, Color>(pixels).ToArray());

        private static Texture2D MakeTable(int width, int height, TextureFormat format, Vector2[] pixels) =>
            MakeTable(width, height, format, Array.ConvertAll(pixels, pixel => new Color { r = pixel.x, g = pixel.y }));

        private static Texture2D MakeTable(int width, int height, TextureFormat format, Color[] pixels)
        {
            Texture2D table = NewTable(width, height, format);
            table.SetPixels(pixels);
            table.Apply(false, true);
            return table;
        }

        private static Texture2D MakeTable(int width, int height, TextureFormat format, Color32[] pixels)
        {
            Texture2D table = NewTable(width, height, format);
            table.SetPixels32(pixels);
            table.Apply(false, true);
            return table;
        }

        private static Texture2D NewTable(int width, int height, TextureFormat format)
        {
            return new Texture2D(width, height, format, false, true)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
        }
    }
}
