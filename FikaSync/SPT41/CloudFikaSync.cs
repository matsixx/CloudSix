// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using CloudSix.Source;
using EFT.Weather;
using Fika.Core.Main.Utils;

namespace CloudSixFikaSync
{
    public static partial class CloudFikaSync
    {
        // A headless host draws nothing: its clouds are moved here, by the weather.
        private static bool HostWithoutPicture => FikaBackendUtils.IsHeadless;

        private static WeatherController Weather() => WeatherController.Instance;

        // The clients get the cloud heights once: from then on they stay, also when the raid's real weather comes later
        static partial void CloudsAreShared(bool shared) => CustomCloudController.heightsFollowStartWeather = !shared;
    }
}
