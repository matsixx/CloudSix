// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using CloudSix.Source;
using Comfort.Common;
using EFT;
using EFT.Weather;
using Fika.Core.Main.Utils;
using System;
using UnityEngine;

namespace CloudSixFikaSync
{
    // SPT 5.0's CloudSix rolls the cloud heights again while a raid loads, on the host and on the clients, whenever the game
    // changes its weather (CloudFrame.TakeStartWeather). And a transfer to another map keeps FIKA's network manager, so
    // nothing says that new clouds were rolled. The wind direction is rolled once with them: it tells whose clouds they are.
    public static partial class CloudFikaSync
    {
        private static CloudStatePacket _sent;       // host: the clouds the clients were told about
        private static CloudStatePacket _fromHost;   // client: the host's latest
        private static IntPtr _headlessWeather;      // headless: the weather its cloud heights were rolled for

        // A headless host draws nothing: its clouds are moved here, by the weather. Should it draw, CloudSix moves them.
        private static bool HostWithoutPicture => FikaBackendUtils.IsHeadless && !CloudFrame.Drawing;

        private static IWeatherController Weather() => EngineCalls.Weather();

        private static bool SameClouds(Vector2 windDirection, Vector2 other) =>
            windDirection.x == other.x && windDirection.y == other.y;

        static partial void SendChangesAtOnce()
        {
            CloudStatePacket now = CurrentState();
            if (SameClouds(now.WindDir, _sent.WindDir) && now.BottomHeight == _sent.BottomHeight && now.TopHeight == _sent.TopHeight)
                return;
            _sent = now;
            _lastBroadcast = float.NegativeInfinity;
        }

        static partial void FollowStartWeather()
        {
            AbstractGame game = Singleton<AbstractGame>.Instance;
            if (game != null && game.Status >= GameStatus.Started)
                return;
            if (GameSky.Weather == _headlessWeather)   // read by Weather()
                return;
            _headlessWeather = GameSky.Weather;
            CustomCloudController.RandomizeHeights((least, most) => (float)(_rng.NextDouble() * (most - least) + least));
        }

        static partial void KeepHostClouds()
        {
            if (!_hasTarget)
                return;
            if (!SameClouds(CustomCloudController.lastWindDirection, _fromHost.WindDir))
            {
                _requested = false;   // new clouds of our own, for the next map: ask for the host's
                return;
            }
            CustomCloudController.cloudBottomHeight = _fromHost.BottomHeight;
            CustomCloudController.cloudTopHeight = _fromHost.TopHeight;
        }

        static partial void TakeNewerHostClouds(CloudStatePacket p)
        {
            if (!SameClouds(p.WindDir, _fromHost.WindDir))
                _hasTarget = false;
            _fromHost = p;
        }
    }
}
