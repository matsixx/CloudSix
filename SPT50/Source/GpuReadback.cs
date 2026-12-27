// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using Il2CppInterop.Runtime;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace CloudSix.Source
{
    // Small textures from the GPU to the CPU without waiting for it. The game was built without Unity's own functions for
    // this (AsyncGPUReadback.Request, CommandBuffer.RequestAsyncReadback), only the engine call under them is left: it is
    // called directly. Should it not answer, the texture is read the slow way, a frame later (Direct).
    internal static unsafe class GpuReadback
    {
        // The texture's own bytes (ARGBHalf = 4 halves a pixel, RFloat = 1 float, ARGB32 = r, g, b, a). Empty = it failed.
        public delegate void PixelsReady(ReadOnlySpan<byte> pixels);

        private delegate void EngineRequest(IntPtr buffer, IntPtr source, int mip, int x, int width, int y, int height, int z, int depth,
            IntPtr answer, void* nativeArray);
        private delegate byte EngineHasError(IntPtr request);

        private const float LostAfter = 5f;          // s without an answer
        private const int DirectReadsAFrame = 4;

        private sealed class Slot
        {
            public readonly Il2CppSystem.Action<AsyncGPUReadbackRequest> Answer;
            public RenderTexture Source;
            public PixelsReady Done;
            public float AskedAt;

            public Slot()
            {
                Answer = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<AsyncGPUReadbackRequest>>(
                    new Action<AsyncGPUReadbackRequest>(request => Answered(this, request)));
            }
        }

        private struct DirectRead
        {
            public RenderTexture Source;
            public PixelsReady Done;
            public int AskedInFrame;
        }

        private static readonly Stack<Slot> Free = new Stack<Slot>();
        private static readonly List<Slot> Waiting = new List<Slot>();
        // Given up. An answer may still come, so their delegates must stay alive.
        private static readonly List<Slot> Lost = new List<Slot>();
        private static readonly Queue<DirectRead> DirectReads = new Queue<DirectRead>();
        private static readonly Dictionary<TextureFormat, Texture2D> Copies = new Dictionary<TextureFormat, Texture2D>();
        private static EngineRequest _request;
        private static EngineHasError _hasError;
        private static bool _everAnswered;

        // Every read makes the CPU wait for the GPU: callers should ask less often.
        public static bool Direct { get; private set; }

        // Read once the buffer has run up to here. source keeps its content until done is called.
        public static void Request(CommandBuffer buffer, RenderTexture source, PixelsReady done)
        {
            if (!Direct)
            {
                try
                {
                    Ask(buffer, source, done);
                    return;
                }
                catch (Exception exception)
                {
                    GoDirect(exception.Message);
                }
            }
            DirectReads.Enqueue(new DirectRead { Source = source, Done = done, AskedInFrame = Time.frameCount });
        }

        private static void Ask(CommandBuffer buffer, RenderTexture source, PixelsReady done)
        {
            _request ??= IL2CPP.ResolveICall<EngineRequest>("UnityEngine.Rendering.CommandBuffer::Internal_RequestAsyncReadback_6_Injected");
            _hasError ??= IL2CPP.ResolveICall<EngineHasError>("UnityEngine.Rendering.AsyncGPUReadbackRequest::HasError");
            IntPtr nativeBuffer = buffer.m_Ptr, nativeSource = source.m_CachedPtr;
            if (nativeBuffer == IntPtr.Zero || nativeSource == IntPtr.Zero) throw new InvalidOperationException("nothing to read from");
            Slot slot = Free.Count > 0 ? Free.Pop() : new Slot();
            _request(nativeBuffer, nativeSource, 0, 0, source.width, 0, source.height, 0, 1, slot.Answer.Pointer, null);
            slot.Source = source;
            slot.Done = done;
            slot.AskedAt = Time.unscaledTime;
            Waiting.Add(slot);
        }

        private static void Answered(Slot slot, AsyncGPUReadbackRequest request)
        {
            if (!Waiting.Remove(slot)) return;   // given up before, or its buffer ran twice
            _everAnswered = true;
            PixelsReady done = slot.Done;
            slot.Done = null;
            slot.Source = null;
            Free.Push(slot);
            try
            {
                byte* pixels = _hasError((IntPtr)(&request)) != 0 ? null : (byte*)request.GetDataRaw(0);
                done(pixels == null ? default : new ReadOnlySpan<byte>(pixels, request.layerDataSize));
            }
            catch (Exception exception)
            {
                Plugin.MyLog.LogWarning("[CloudSix] A GPU answer could not be used: " + exception.Message);
            }
        }

        // Once a frame
        public static void Tick()
        {
            float now = Time.unscaledTime;
            for (int index = Waiting.Count - 1; index >= 0; index--)
            {
                Slot slot = Waiting[index];
                if (now - slot.AskedAt < LostAfter) continue;
                Waiting.RemoveAt(index);
                Lost.Add(slot);
                PixelsReady done = slot.Done;
                RenderTexture source = slot.Source;
                slot.Done = null;
                slot.Source = null;
                if (!_everAnswered) GoDirect("no answer in " + LostAfter + " s");
                if (Direct) DirectReads.Enqueue(new DirectRead { Source = source, Done = done, AskedInFrame = Time.frameCount - 1 });
                else done(default);
            }
            for (int count = 0; count < DirectReadsAFrame && DirectReads.Count > 0 && DirectReads.Peek().AskedInFrame < Time.frameCount; count++)
            {
                DirectRead read = DirectReads.Dequeue();
                read.Done(read.Source == null ? default : ReadNow(read.Source));
            }
        }

        private static void GoDirect(string why)
        {
            if (Direct) return;
            Direct = true;
            Plugin.MyLog.LogWarning($"[CloudSix] The GPU cannot be read in the background ({why}): the eye adaptation measures less often.");
        }

        private static ReadOnlySpan<byte> ReadNow(RenderTexture source)
        {
            TextureFormat format = source.format == RenderTextureFormat.ARGBHalf ? TextureFormat.RGBAHalf
                                 : source.format == RenderTextureFormat.RFloat ? TextureFormat.RFloat : TextureFormat.RGBA32;
            if (!Copies.TryGetValue(format, out Texture2D copy) || copy.width != source.width || copy.height != source.height)
            {
                if (copy != null) UnityEngine.Object.Destroy(copy);
                copy = Copies[format] = new Texture2D(source.width, source.height, format, false, true) { hideFlags = HideFlags.HideAndDontSave };
            }
            RenderTexture active = RenderTexture.active;
            RenderTexture.active = source;
            copy.ReadPixels(new Rect(0f, 0f, source.width, source.height), 0, 0, false);
            RenderTexture.active = active;
            return copy.GetRawTextureData().AsSpan();
        }
    }
}
