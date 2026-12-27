// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using System.Collections.Generic;
using UnityEngine;

namespace CloudSix.Source
{
    // Shader property numbers by name: setting a property by its name would copy the name into the game's memory every time.
    internal static class ShaderIds
    {
        private static readonly Dictionary<string, int> Known = new Dictionary<string, int>();

        public static int Id(string propertyName)
        {
            if (!Known.TryGetValue(propertyName, out int id)) Known[propertyName] = id = Shader.PropertyToID(propertyName);
            return id;
        }
    }
}
