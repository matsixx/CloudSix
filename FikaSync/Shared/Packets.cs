// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using Fika.Core.Networking.LiteNetLib.Utils;
using UnityEngine;

namespace CloudSixFikaSync
{

    internal struct CloudStatePacket : INetSerializable
    {
        public Vector3 WindOffset;
        public Vector3 MacroOffset;
        public Vector2 WindDir;
        public float MacroEvolution;
        public float BottomHeight;
        public float TopHeight;

        public void Serialize(NetDataWriter writer)
        {
            writer.PutUnmanaged(WindOffset);
            writer.PutUnmanaged(MacroOffset);
            writer.PutUnmanaged(WindDir);
            writer.PutUnmanaged(MacroEvolution);
            writer.PutUnmanaged(BottomHeight);
            writer.PutUnmanaged(TopHeight);
        }

        public void Deserialize(NetDataReader reader)
        {
            WindOffset = reader.GetUnmanaged<Vector3>();
            MacroOffset = reader.GetUnmanaged<Vector3>();
            WindDir = reader.GetUnmanaged<Vector2>();
            MacroEvolution = reader.GetUnmanaged<float>();
            BottomHeight = reader.GetUnmanaged<float>();
            TopHeight = reader.GetUnmanaged<float>();
        }
    }

    // Client -> host: "my clouds just spawned, send me the current authoritative state" so a joiner
    // locks immediately instead of waiting up to one heartbeat for the periodic broadcast. No payload —
    // the sender is identified by the NetPeer FIKA hands the server-side handler.
    internal struct CloudStateRequestPacket : INetSerializable
    {
        public void Serialize(NetDataWriter writer) { }
        public void Deserialize(NetDataReader reader) { }
    }
}
