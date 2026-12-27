// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using CloudSix.Source;
using HarmonyLib;
using RenderStackStructure.Core;
using SPTushonka.Reflection.Patching;
using System.Reflection;

namespace CloudSix.Patches
{
    // Runs for every camera of the game's renderer, in every scene. Afterwards the size and projection of this frame are
    // set and the camera is about to draw.
    internal class CameraRenderPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(CameraRenderer), nameof(CameraRenderer.Render));
        }

        [PatchPostfix]
        private static void Postfix(CameraRenderer __instance)
        {
            CloudView.PreRender(__instance);
        }
    }

    internal class CameraDisposePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(CameraRenderer), nameof(CameraRenderer.Dispose));
        }

        [PatchPrefix]
        private static void Prefix(CameraRenderer __instance)
        {
            CloudView.Release(__instance);
        }
    }
}
