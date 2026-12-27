// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using Fika.Core.Networking;
using Fika.Core.Networking.LiteNetLib;
using HarmonyLib;

namespace CloudSixFikaSync
{
    // FIKA has no event for a kind of message it doesn't know
    [HarmonyPatch(typeof(FikaServer), nameof(FikaServer.OnNetworkReceive))]
    internal static class HostHearsQuestion
    {
        [HarmonyPrefix]
        private static bool Prefix(NetPeer peer, NetPacketReader reader)
        {
            if (!CloudQuestion.IsNext(reader))
                return true;
            CloudFikaSync.Answer(peer);
            return false;
        }
    }
}
