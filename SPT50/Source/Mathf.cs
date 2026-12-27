// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using System;

namespace CloudSix.Source
{
    // Unity's Mathf in plain C#: from a plugin, every UnityEngine.Mathf function is a call into the game.
    internal static class Mathf
    {
        public const float PI = MathF.PI, Deg2Rad = MathF.PI / 180f, Rad2Deg = 180f / MathF.PI;

        public static float Abs(float value) => MathF.Abs(value);
        public static float Min(float a, float b) => a < b ? a : b;
        public static float Max(float a, float b) => a > b ? a : b;
        public static int Min(int a, int b) => a < b ? a : b;
        public static int Max(int a, int b) => a > b ? a : b;
        public static float Pow(float value, float power) => MathF.Pow(value, power);
        public static float Exp(float power) => MathF.Exp(power);
        public static float Log(float value) => MathF.Log(value);
        public static float Sqrt(float value) => MathF.Sqrt(value);
        public static float Sin(float angle) => MathF.Sin(angle);
        public static float Cos(float angle) => MathF.Cos(angle);
        public static float Tan(float angle) => MathF.Tan(angle);
        public static float Asin(float value) => MathF.Asin(value);
        public static float Atan(float value) => MathF.Atan(value);
        public static float Round(float value) => MathF.Round(value);
        public static int FloorToInt(float value) => (int)MathF.Floor(value);
        public static int CeilToInt(float value) => (int)MathF.Ceiling(value);
        public static float Clamp01(float value) => value < 0f ? 0f : value > 1f ? 1f : value;
        public static float Clamp(float value, float least, float most) => value < least ? least : value > most ? most : value;
        public static int Clamp(int value, int least, int most) => value < least ? least : value > most ? most : value;
        public static float Lerp(float from, float to, float share) => from + (to - from) * Clamp01(share);
        public static float LerpUnclamped(float from, float to, float share) => from + (to - from) * share;
        public static float InverseLerp(float from, float to, float value) => from != to ? Clamp01((value - from) / (to - from)) : 0f;
        public static float MoveTowards(float current, float target, float step) =>
            Abs(target - current) <= step ? target : current + MathF.Sign(target - current) * step;

        public static float SmoothStep(float from, float to, float share)
        {
            share = Clamp01(share);
            share = share * share * (3f - 2f * share);
            return to * share + from * (1f - share);
        }
    }
}
