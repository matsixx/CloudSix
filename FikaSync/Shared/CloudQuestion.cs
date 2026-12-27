// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using Comfort.Common;
using Fika.Core.Networking;
using Fika.Core.Networking.LiteNetLib;
using Fika.Core.Networking.LiteNetLib.Utils;

namespace CloudSixFikaSync
{
    // Client -> host: "my clouds just spawned, send me yours", as a kind of message FIKA doesn't have. A host without CloudSix
    // passes over it. A packet it doesn't know would be an error there, and FIKA drops all that arrived with it.
    internal static class CloudQuestion
    {
        // For the host alone, the kind (FIKA counts its own up from 0), our mark
        private static readonly byte[] Text = { 0, 206, (byte)'C', (byte)'6' };

        public static void Ask() =>
            Singleton<FikaClient>.Instance?.NetClient?.FirstPeer?.Send(Text, DeliveryMethod.ReliableOrdered);

        public static bool IsNext(NetDataReader message)
        {
            if (message.AvailableBytes != Text.Length)
                return false;
            for (int place = 0; place < Text.Length; place++)
            {
                if (message.RawData[message.Position + place] != Text[place])
                    return false;
            }
            return true;
        }
    }
}
