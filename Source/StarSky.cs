// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace CloudSix.Source
{
    // The real night sky for CloudSixAtmosphere's display pass: the stars of the Yale Bright Star Catalogue
    // (Data/stars.bin, written by Tools/gen_stars.py), NASA's Milky Way map and the five naked-eye planets, placed
    // for a date, time and place. Orbits and sidereal time: Paul Schlyter, "How to compute planetary positions",
    // the formulas the game uses for its own sun and moon.
    internal static class StarSky
    {
        // Must match CloudSixAtmosphere.shader.
        private const int CellsPerFace = 64;
        private const float StarReach = 0.0105f;   // rad: the furthest from its centre a star is drawn
        private const int ListWidth = 256;

        private static Texture2D _cells;     // per cube-face cell: first star, star count
        private static Texture2D _list;      // J2000 direction, V magnitude
        private static Texture2D _colours;
        private static Texture _milkyWay;

        private static readonly Vector4[] PlanetPlaces = new Vector4[5];
        private static readonly Vector4[] PlanetColours =
        {
            new Vector4(0.95f, 0.90f, 0.85f, 1f),   // Mercury
            new Vector4(1.00f, 0.97f, 0.90f, 1f),   // Venus
            new Vector4(1.00f, 0.66f, 0.42f, 1f),   // Mars
            new Vector4(1.00f, 0.93f, 0.82f, 1f),   // Jupiter
            new Vector4(1.00f, 0.88f, 0.66f, 1f),   // Saturn
        };

        public static bool Ready => _cells != null;

        public static void SetMilkyWay(Texture map) => _milkyWay = map;

        // Reads the star table and bins it into the grid the shader looks stars up in. A star is listed in every
        // cell it can reach, so a pixel only reads its own cell.
        public static void Load(Stream data)
        {
            using var reader = new BinaryReader(data);
            int starCount = reader.ReadInt32();
            byte[] palette = reader.ReadBytes(reader.ReadInt32() * 3);
            var directions = new Vector4[starCount];
            var colours = new Color32[starCount];
            for (int star = 0; star < starCount; star++)
            {
                double rightAscension = reader.ReadSingle(), declination = reader.ReadSingle();
                float magnitude = reader.ReadInt16() / 100f;
                int colour = reader.ReadInt16() * 3;
                directions[star] = new Vector4((float)(Math.Cos(declination) * Math.Cos(rightAscension)),
                    (float)(Math.Cos(declination) * Math.Sin(rightAscension)), (float)Math.Sin(declination), magnitude);
                colours[star] = new Color32(palette[colour], palette[colour + 1], palette[colour + 2], 255);
            }

            var starsInCell = new List<int>[CellsPerFace * CellsPerFace * 6];
            int listed = 0;
            for (int star = 0; star < starCount; star++)
                for (int face = 0; face < 6; face++)
                    listed += AddToFace(starsInCell, star, directions[star], face);

            int listHeight = Mathf.CeilToInt(listed / (float)ListWidth);
            var listPixels = new Vector4[ListWidth * listHeight];
            var colourPixels = new Color32[ListWidth * listHeight];
            var cellPixels = new Vector2[starsInCell.Length];
            int next = 0;
            for (int cell = 0; cell < starsInCell.Length; cell++)
            {
                cellPixels[cell] = new Vector2(next, starsInCell[cell]?.Count ?? 0);
                if (starsInCell[cell] == null) continue;
                foreach (int star in starsInCell[cell])
                {
                    listPixels[next] = directions[star];
                    colourPixels[next++] = colours[star];
                }
            }

            _list = MakeTable(ListWidth, listHeight, TextureFormat.RGBAFloat, listPixels);
            _colours = MakeTable(ListWidth, listHeight, TextureFormat.RGBA32, colourPixels);
            _cells = MakeTable(CellsPerFace, CellsPerFace * 6, TextureFormat.RGFloat, cellPixels);
        }

        private static Texture2D MakeTable<T>(int width, int height, TextureFormat format, T[] pixels) where T : struct
        {
            var table = new Texture2D(width, height, format, false, true)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            table.SetPixelData(pixels, 0);
            table.Apply(false, true);
            return table;
        }

        // Face order and axes as the shader's starCell: +x -x +y -y +z -z.
        private static int AddToFace(List<int>[] starsInCell, int star, Vector3 direction, int face)
        {
            int axis = face / 2;
            float along = direction[axis] * (face % 2 == 0 ? 1f : -1f);
            if (along < 0.4f) return 0;
            float u = direction[axis == 0 ? 1 : 0] / along, v = direction[axis == 2 ? 1 : 2] / along;
            float gridX = (u * 0.5f + 0.5f) * CellsPerFace, gridY = (v * 0.5f + 0.5f) * CellsPerFace;
            float reach = StarReach * 1.1f * (1f + u * u + v * v) * 0.5f * CellsPerFace;
            int added = 0;
            for (int y = Mathf.Max(Mathf.FloorToInt(gridY - reach), 0); y <= Mathf.Min(Mathf.FloorToInt(gridY + reach), CellsPerFace - 1); y++)
                for (int x = Mathf.Max(Mathf.FloorToInt(gridX - reach), 0); x <= Mathf.Min(Mathf.FloorToInt(gridX + reach), CellsPerFace - 1); x++)
                {
                    int cell = (face * CellsPerFace + y) * CellsPerFace + x;
                    (starsInCell[cell] ??= new List<int>()).Add(star);
                    added++;
                }
            return added;
        }

        // day = days since 2000 Jan 0.0 UT with the time of day in it, hourUt = that time of day. Angles in degrees;
        // north = the map's compass north about +Y, from +Z.
        public static void Apply(Material material, double day, double hourUt, double latitude, double longitude, double north)
        {
            material.SetTexture("_StarCells", _cells);
            material.SetTexture("_StarList", _list);
            material.SetTexture("_StarColours", _colours);
            material.SetTexture("_MilkyWayMap", _milkyWay != null ? _milkyWay : Texture2D.blackTexture);

            material.SetMatrix("_StarRotation", WorldToStars(day, hourUt, latitude, longitude, north));
            PlacePlanets(day);
            material.SetVectorArray("_Planets", PlanetPlaces);
            material.SetVectorArray("_PlanetColours", PlanetColours);
        }

        private const double Degrees = Math.PI / 180.0;
        private static double Sin(double degrees) => Math.Sin(degrees * Degrees);
        private static double Cos(double degrees) => Math.Cos(degrees * Degrees);

        // The game's own day number (TOD_Sky.UpdateCelestials), without the hours.
        public static double DayNumber(int year, int month, int day) =>
            367 * year - 7 * (year + (month + 9) / 12) / 4 + 275 * month / 9 + day - 730530;

        public static double SiderealTime(double day, double hourUt, double longitude) =>
            282.9404 + 4.70935E-5 * day + 356.0470 + 0.9856002585 * day + 180.0 + 15.0 * hourUt + longitude;

        private static double Obliquity(double day) => 23.4393 - 3.563E-7 * day;
        private static double Precession(double day) => 3.82394E-5 * day;   // ecliptic longitude gained since J2000

        // World direction -> J2000 equatorial (x to 0h, y to 6h, z to the north pole). The matrix is a rotation (and a
        // mirror: Unity's axes are left-handed), so its rows are the world directions of the equatorial axes.
        // On the outdoor maps the game's sun and moon rise in the compass's east but cross the NORTH (their azimuth is
        // negated), so no placement fits both: these stars match the compass and the real sky, not the moon's path.
        public static Matrix4x4 WorldToStars(double day, double hourUt, double latitude, double longitude, double north)
        {
            double sidereal = SiderealTime(day, hourUt, longitude);
            double obliquity = Obliquity(day), precession = Precession(day);
            Matrix4x4 rotation = Matrix4x4.identity;
            for (int axis = 0; axis < 3; axis++)
            {
                double x = axis == 0 ? 1 : 0, y = axis == 1 ? 1 : 0, z = axis == 2 ? 1 : 0;
                double eclipticY = y * Cos(obliquity) + z * Sin(obliquity), eclipticZ = -y * Sin(obliquity) + z * Cos(obliquity);
                double turnedX = x * Cos(precession) - eclipticY * Sin(precession), turnedY = x * Sin(precession) + eclipticY * Cos(precession);
                x = turnedX;
                y = turnedY * Cos(obliquity) - eclipticZ * Sin(obliquity);
                z = turnedY * Sin(obliquity) + eclipticZ * Cos(obliquity);

                double towardMeridian = x * Cos(sidereal) + y * Sin(sidereal);
                double southward = towardMeridian * Sin(latitude) - z * Cos(latitude);
                double westward = x * Sin(sidereal) - y * Cos(sidereal);
                double upward = towardMeridian * Cos(latitude) + z * Sin(latitude);
                rotation.SetRow(axis, new Vector4((float)(-westward * Cos(north) - southward * Sin(north)), (float)upward,
                    (float)(-southward * Cos(north) + westward * Sin(north)), 0f));
            }
            return rotation;
        }

        private struct Orbit
        {
            public double Node, Inclination, Perihelion, Axis, Eccentricity, Anomaly;
            public double NodeRate, InclinationRate, PerihelionRate, EccentricityRate, AnomalyRate;

            // Heliocentric ecliptic position, AU.
            public void Position(double day, out double x, out double y, out double z)
            {
                double node = Node + NodeRate * day, inclination = Inclination + InclinationRate * day;
                double eccentricity = Eccentricity + EccentricityRate * day, anomaly = Anomaly + AnomalyRate * day;
                double eccentric = anomaly + eccentricity / Degrees * Sin(anomaly) * (1 + eccentricity * Cos(anomaly));
                for (int i = 0; i < 4; i++)
                    eccentric -= (eccentric - eccentricity / Degrees * Sin(eccentric) - anomaly) / (1 - eccentricity * Cos(eccentric));
                double alongAxis = Axis * (Cos(eccentric) - eccentricity);
                double acrossAxis = Axis * Math.Sqrt(1 - eccentricity * eccentricity) * Sin(eccentric);
                double distance = Math.Sqrt(alongAxis * alongAxis + acrossAxis * acrossAxis);
                double angle = Math.Atan2(acrossAxis, alongAxis) / Degrees + Perihelion + PerihelionRate * day;
                x = distance * (Cos(node) * Cos(angle) - Sin(node) * Sin(angle) * Cos(inclination));
                y = distance * (Sin(node) * Cos(angle) + Cos(node) * Sin(angle) * Cos(inclination));
                z = distance * Sin(angle) * Sin(inclination);
            }
        }

        // The sun as seen from the earth.
        private static readonly Orbit Sun = new Orbit
        { Perihelion = 282.9404, PerihelionRate = 4.70935E-5, Axis = 1, Eccentricity = 0.016709, EccentricityRate = -1.151E-9, Anomaly = 356.0470, AnomalyRate = 0.9856002585 };

        private static readonly Orbit[] Planets =
        {
            new Orbit { Node = 48.3313, NodeRate = 3.24587E-5, Inclination = 7.0047, InclinationRate = 5.00E-8, Perihelion = 29.1241, PerihelionRate = 1.01444E-5,
                Axis = 0.387098, Eccentricity = 0.205635, EccentricityRate = 5.59E-10, Anomaly = 168.6562, AnomalyRate = 4.0923344368 },
            new Orbit { Node = 76.6799, NodeRate = 2.46590E-5, Inclination = 3.3946, InclinationRate = 2.75E-8, Perihelion = 54.8910, PerihelionRate = 1.38374E-5,
                Axis = 0.723330, Eccentricity = 0.006773, EccentricityRate = -1.302E-9, Anomaly = 48.0052, AnomalyRate = 1.6021302244 },
            new Orbit { Node = 49.5574, NodeRate = 2.11081E-5, Inclination = 1.8497, InclinationRate = -1.78E-8, Perihelion = 286.5016, PerihelionRate = 2.92961E-5,
                Axis = 1.523688, Eccentricity = 0.093405, EccentricityRate = 2.516E-9, Anomaly = 18.6021, AnomalyRate = 0.5240207766 },
            new Orbit { Node = 100.4542, NodeRate = 2.76854E-5, Inclination = 1.3030, InclinationRate = -1.557E-7, Perihelion = 273.8777, PerihelionRate = 1.64505E-5,
                Axis = 5.20256, Eccentricity = 0.048498, EccentricityRate = 4.469E-9, Anomaly = 19.8950, AnomalyRate = 0.0830853001 },
            new Orbit { Node = 113.6634, NodeRate = 2.38980E-5, Inclination = 2.4886, InclinationRate = -1.081E-7, Perihelion = 339.3939, PerihelionRate = 2.97661E-5,
                Axis = 9.55475, Eccentricity = 0.055546, EccentricityRate = -9.499E-9, Anomaly = 316.9670, AnomalyRate = 0.0334442282 },
        };

        // xyz = J2000 direction, w = magnitude.
        public static Vector4[] PlacePlanets(double day)
        {
            Sun.Position(day, out double sunX, out double sunY, out _);
            double sunDistance = Math.Sqrt(sunX * sunX + sunY * sunY);
            for (int planet = 0; planet < Planets.Length; planet++)
            {
                Planets[planet].Position(day, out double x, out double y, out double z);
                double fromSun = Math.Sqrt(x * x + y * y + z * z);
                x += sunX;
                y += sunY;
                double fromEarth = Math.Sqrt(x * x + y * y + z * z);
                double cosPhase = (fromSun * fromSun + fromEarth * fromEarth - sunDistance * sunDistance) / (2 * fromSun * fromEarth);
                double phase = Math.Acos(Math.Max(-1, Math.Min(1, cosPhase))) / Degrees;
                double magnitude = 5 * Math.Log10(fromSun * fromEarth) + planet switch
                {
                    0 => -0.36 + 0.027 * phase + 2.2E-13 * Math.Pow(phase, 6),
                    1 => -4.34 + 0.013 * phase + 4.2E-7 * Math.Pow(phase, 3),
                    2 => -1.51 + 0.016 * phase,
                    3 => -9.25 + 0.014 * phase,
                    _ => -9.0 + 0.044 * phase + SaturnRings(x / fromEarth, y / fromEarth, z / fromEarth, day),
                };

                double precession = Precession(day), obliquity = Obliquity(day);
                double oldX = x * Cos(precession) + y * Sin(precession), oldY = -x * Sin(precession) + y * Cos(precession);
                PlanetPlaces[planet] = new Vector4((float)(oldX / fromEarth),
                    (float)((oldY * Cos(obliquity) - z * Sin(obliquity)) / fromEarth),
                    (float)((oldY * Sin(obliquity) + z * Cos(obliquity)) / fromEarth), (float)magnitude);
            }
            return PlanetPlaces;
        }

        // The rings' share of Saturn's magnitude, from how open they are toward the earth.
        private static double SaturnRings(double x, double y, double z, double day)
        {
            double longitude = Math.Atan2(y, x) / Degrees, latitude = Math.Asin(z) / Degrees;
            double node = 169.51 + 3.82E-5 * day;
            double sinOpening = Sin(latitude) * Cos(28.06) - Cos(latitude) * Sin(28.06) * Sin(longitude - node);
            return -2.6 * Math.Abs(sinOpening) + 1.2 * sinOpening * sinOpening;
        }
    }
}
