// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using UnityEngine;
using UnityEngine.Rendering;

namespace CloudSix.Source
{
    // The clouds' dome from the bundle: drawn as a mesh, there is no object of it in the scene.
    internal sealed class Dome
    {
        public readonly Mesh Shape;
        public readonly Material Look;
        public Matrix4x4 Place { get; private set; }
        private readonly Matrix4x4 _aroundOrigin;

        public Dome(Mesh shape, Material look, Matrix4x4 aroundOrigin)
        {
            Shape = shape;
            Look = look;
            _aroundOrigin = aroundOrigin;
        }

        // It sits around the camera that draws it.
        public void PutAround(Vector3 eye)
        {
            Matrix4x4 place = _aroundOrigin;
            place.m03 += eye.x;
            place.m13 += eye.y;
            place.m23 += eye.z;
            Place = place;
        }
    }

    internal static class DomeDrawing
    {
        public static void DrawRenderer(this CommandBuffer buffer, Dome dome, Material material, int part, int pass) =>
            buffer.DrawMesh(dome.Shape, dome.Place, material, part, pass);
    }
}
