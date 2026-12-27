using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CloudSix.Source;
using Comfort.Common;
using EFT;
using EFT.Weather;
using Fika.Core.Main.Utils;
using Fika.Core.Modding;
using Fika.Core.Modding.Events;
using Fika.Core.Networking;
using Fika.Core.Networking.LiteNetLib;
using Fika.Core.Networking.LiteNetLib.Utils;
using UnityEngine;

// Only as much of the game, FIKA 3.0 and CloudSix 5.0 as the sync sees, behaving as their source does.
namespace StandIns
{
    // One player's game, called from Program
    public static class Stage
    {
        public static System.Random Dice;
        public static Action<byte[], bool, int> Send;
        private static readonly List<string> Problems = new List<string>();
        private static float _startedAt = float.PositiveInfinity, _jump;
        private static float[] _before;
        private static int _asked;

        public static void SetUp(string role, int number, Action<byte[], bool, int> send)
        {
            Dice = new System.Random(number * 77);
            Send = (data, reliable, to) =>
            {
                if (role == "client") _asked++;
                send(data, reliable, to);
            };
            FikaBackendUtils.IsServer = role != "client";
            FikaBackendUtils.IsHeadless = role == "headless";
            CloudSixFikaSync.CloudFikaSyncPlugin.Log = new Log(Problems);
            CloudSixFikaSync.CloudFikaSync.Init();
        }

        public static void Connect()
        {
            FikaNetworkManager manager = FikaBackendUtils.IsServer ? Singleton<FikaServer>.Instance = new FikaServer() : Singleton<FikaClient>.Instance = new FikaClient();
            FikaEventDispatcher.Dispatch(new FikaNetworkManagerCreatedEvent(manager));
        }

        // CloudFrame.TrackRaid, and VolCloudRenderer.StartRaid
        public static void LoadClouds(float cloudiness)
        {
            Singleton<AbstractGame>.Instance = new AbstractGame { Status = GameStatus.Running };
            SetWeather(cloudiness);
            VolCloudRenderer.lowRenderer = new object();
            CustomCloudController.windOffset = new Vector3(Roll(), Roll(), Roll());
            CustomCloudController.macroOffset = new Vector3(Roll(), Roll(), Roll());
            double turn = Dice.NextDouble() * Math.PI * 2.0;
            CustomCloudController.lastWindDirection = new Vector2((float)Math.Cos(turn), (float)Math.Sin(turn));
            CustomCloudController.RandomizeHeights(Between);
            CloudFrame.WeatherOfHeights = GameSky.Weather;
            CloudFrame.Started = false;
        }

        // TrackRaid only ends the old raid when the next one begins: the old clouds stay until then
        public static void LeaveRaid()
        {
            Singleton<AbstractGame>.Instance = new AbstractGame { Status = GameStatus.Running };
            _startedAt = float.PositiveInfinity;
            _jump = 0f;
        }

        public static void SetWeather(float cloudiness)
        {
            WeatherController.Instance = new WeatherController(cloudiness);
            GameSky.ReadWeather();
        }

        public static void StartGame()
        {
            if (Singleton<AbstractGame>.Instance == null) Singleton<AbstractGame>.Instance = new AbstractGame();
            Singleton<AbstractGame>.Instance.Status = GameStatus.Started;
            _startedAt = Time.time;
        }

        public static void Frame(float time, float step)
        {
            Time.time = time;
            Time.deltaTime = step;
            CloudSixFikaSync.CloudFikaSync.Tick();
            if (VolCloudRenderer.lowRenderer != null && !FikaBackendUtils.IsHeadless) MoveClouds(step);
            float[] now = Clouds();
            if (time > _startedAt + 1f && _before != null) _jump = Math.Max(_jump, now.Zip(_before, (one, other) => Math.Abs(one - other)).Max());
            _before = now;
        }

        // CloudFrame.Update: TakeStartWeather, UpdateWind, UpdateMaterial
        private static void MoveClouds(float step)
        {
            if (!CloudFrame.Started)
            {
                AbstractGame game = Singleton<AbstractGame>.Instance;
                CloudFrame.Started = game == null || game.Status >= GameStatus.Started;
                GameSky.ReadWeather();
#if !HEIGHTS_STAY
                if (CloudFrame.WeatherOfHeights != GameSky.Weather)
                {
                    CloudFrame.WeatherOfHeights = GameSky.Weather;
                    CustomCloudController.RandomizeHeights(Between);
                }
#endif
            }
            const float speed = 6f;
            Vector2 direction = CustomCloudController.lastWindDirection;
            CustomCloudController.windOffset += new Vector3(direction.x * speed * 1.2f, speed * 0.00005f, direction.y * speed * 1.2f) * step;
            CustomCloudController.macroOffset += new Vector3(direction.x * speed, 0f, direction.y * speed) * 0.2f * step;
            CustomCloudController.macroEvolution += CustomCloudController.macroEvolveRate * step;
        }

        public static void Receive(byte[] data, int from) =>
            (FikaBackendUtils.IsServer ? (FikaNetworkManager)Singleton<FikaServer>.Instance : Singleton<FikaClient>.Instance)?.Read(data, new NetPeer { Id = from });

        public static float[] Clouds()
        {
            Vector3 wind = CustomCloudController.windOffset, shapes = CustomCloudController.macroOffset;
            Vector2 direction = CustomCloudController.lastWindDirection;
            return new[] { direction.x, direction.y, CustomCloudController.cloudBottomHeight, CustomCloudController.cloudTopHeight, wind.x, wind.y, wind.z,
                shapes.x, shapes.y, shapes.z, CustomCloudController.macroEvolution };
        }

        public static float JumpAfterStart() => _jump;
        public static int Asked() => _asked;
        public static string[] Errors() => Problems.ToArray();
        public static bool HeightsFit(float cloudiness) => CustomCloudController.Fits(cloudiness);

        private static float Roll() => (float)(Dice.NextDouble() * 100.0);
        private static float Between(float least, float most) => (float)(Dice.NextDouble() * (most - least) + least);
    }

    public sealed class Log
    {
        private readonly List<string> _problems;
        public Log(List<string> problems) => _problems = problems;
        public void LogInfo(string text) { }
        public void LogError(string text) => _problems.Add(text);
    }
}

namespace CloudSixFikaSync
{
    internal static class CloudFikaSyncPlugin
    {
        public static StandIns.Log Log;
    }
}

namespace CloudSix.Source
{
    internal static class CustomCloudController
    {
        public static Vector3 windOffset, macroOffset;
        public static Vector2 lastWindDirection;
        public static float cloudBottomHeight = 1000f, cloudTopHeight = 3000f, macroEvolution, macroEvolveRate = 0.0003f;

        // Low and thin under a closed sky, high in fair weather (the real one weighs three kinds)
        public static void RandomizeHeights(Func<float, float, float> dice)
        {
            bool closed = GameSky.Cloudiness > 0.5f;
            cloudBottomHeight = closed ? dice(500f, 800f) : dice(900f, 1300f);
            cloudTopHeight = cloudBottomHeight + (closed ? dice(600f, 1200f) : dice(1300f, 2000f));
        }

        public static bool Fits(float cloudiness) => cloudBottomHeight < 850f == cloudiness > 0.5f;
    }

    internal static class CloudFrame
    {
        public static bool Drawing => VolCloudRenderer.lowRenderer != null && !FikaBackendUtils.IsHeadless;
        public static bool Started;
        public static IntPtr WeatherOfHeights;
    }

    internal static class VolCloudRenderer
    {
        public static object lowRenderer;
    }

    internal static class CloudConfig
    {
        public sealed class Setting { public float Value; }
        public static readonly Setting WindSpeedMin = new Setting { Value = 6f }, WindSpeedMax = new Setting { Value = 6f };
    }

    internal static class GameSky
    {
        public static IntPtr Weather;
        public static float Cloudiness;

        public static bool ReadWeather()
        {
            if (WeatherController.Instance == null) return false;
            Weather = WeatherController.Instance.Number;
            Cloudiness = WeatherController.Instance.WeatherCurve.Cloudiness;
            return true;
        }
    }

    internal static class EngineCalls
    {
        public static IWeatherController Weather() => GameSky.ReadWeather() ? WeatherController.Instance : null;
    }
}

namespace EFT
{
    public enum GameStatus { Stopped, Running, Runned, Starting, Started, Stopping, SoftStopping }
    public sealed class AbstractGame { public GameStatus Status; }
}

namespace EFT.Weather
{
    public sealed class Curve { public Vector2 Wind = new Vector2(0.2f, 0f); public float Cloudiness; }
    public interface IWeatherController { Curve WeatherCurve { get; } }
    public sealed class WeatherController : IWeatherController
    {
        public static WeatherController Instance;
        private static int _count;
        public readonly IntPtr Number = new IntPtr(++_count);
        public WeatherController(float cloudiness) => WeatherCurve = new Curve { Cloudiness = cloudiness };
        public Curve WeatherCurve { get; }
    }
}

namespace Comfort.Common
{
    public static class Singleton<T> where T : class { public static T Instance; }
}

namespace UnityEngine
{
    public static class Time { public static float time, deltaTime; }

    public struct Vector2
    {
        public float x, y;
        public Vector2(float x, float y) { this.x = x; this.y = y; }
        public float magnitude => MathF.Sqrt(x * x + y * y);
    }

    public struct Vector3
    {
        public float x, y, z;
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public static Vector3 operator +(Vector3 a, Vector3 b) => new Vector3(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new Vector3(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vector3 operator *(Vector3 a, float by) => new Vector3(a.x * by, a.y * by, a.z * by);
    }
}

namespace Fika.Core.Main.Utils
{
    public static class FikaBackendUtils { public static bool IsServer, IsHeadless; }
}

namespace Fika.Core.Modding
{
    public static class FikaEventDispatcher
    {
        private static Action<FikaNetworkManagerCreatedEvent> _created;
        public static void SubscribeEvent<T>(Action<T> callback) => _created += created => callback((T)(object)created);
        public static void Dispatch(FikaNetworkManagerCreatedEvent created) => _created(created);
    }
}

namespace Fika.Core.Modding.Events
{
    public sealed class FikaNetworkManagerCreatedEvent
    {
        public IFikaNetworkManager Manager { get; }
        public FikaNetworkManagerCreatedEvent(IFikaNetworkManager manager) => Manager = manager;
    }
}

namespace Fika.Core.Networking.LiteNetLib
{
    public enum DeliveryMethod { Unreliable, ReliableOrdered }
    public sealed class NetPeer { public int Id; }
}

namespace Fika.Core.Networking.LiteNetLib.Utils
{
    public interface INetSerializable { void Serialize(NetDataWriter writer); void Deserialize(NetDataReader reader); }

    public sealed class NetDataWriter
    {
        public readonly List<byte> Bytes = new List<byte>();
        public void PutUnmanaged<T>(T value) where T : unmanaged =>
            Bytes.AddRange(System.Runtime.InteropServices.MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in value)).ToArray());
    }

    public sealed class NetDataReader
    {
        public byte[] Bytes;
        public int At;
        public T GetUnmanaged<T>() where T : unmanaged
        {
            T value = System.Runtime.InteropServices.MemoryMarshal.Read<T>(Bytes.AsSpan(At));
            At += System.Runtime.CompilerServices.Unsafe.SizeOf<T>();
            return value;
        }
    }
}

namespace Fika.Core.Networking
{
    public interface IFikaNetworkManager { }

    public abstract class FikaNetworkManager : IFikaNetworkManager
    {
        private readonly Dictionary<string, Action<NetDataReader, NetPeer>> _known = new Dictionary<string, Action<NetDataReader, NetPeer>>();
        protected void Register<T>(Action<T, NetPeer> handle) where T : INetSerializable, new() => _known[typeof(T).Name] = (reader, peer) =>
        {
            var packet = new T();
            packet.Deserialize(reader);
            handle(packet, peer);
        };

        protected static void Send<T>(ref T packet, DeliveryMethod method, int to) where T : INetSerializable
        {
            var writer = new NetDataWriter();
            packet.Serialize(writer);
            byte[] name = System.Text.Encoding.ASCII.GetBytes(typeof(T).Name);
            StandIns.Stage.Send(new[] { (byte)name.Length }.Concat(name).Concat(writer.Bytes).ToArray(), method == DeliveryMethod.ReliableOrdered, to);
        }

        public void Read(byte[] data, NetPeer from)
        {
            var reader = new NetDataReader { Bytes = data, At = 1 + data[0] };
            _known[System.Text.Encoding.ASCII.GetString(data, 1, data[0])](reader, from);   // unknown: an exception, as in FIKA
        }
    }

    public sealed class FikaServer : FikaNetworkManager
    {
        public void RegisterPacket<T, TPeer>(Action<T, NetPeer> handle) where T : INetSerializable, new() => Register(handle);
        public void SendData<T>(ref T packet, DeliveryMethod method, bool broadcast) where T : INetSerializable => Send(ref packet, method, 0);
        public void SendDataToPeer<T>(ref T packet, DeliveryMethod method, NetPeer peer) where T : INetSerializable => Send(ref packet, method, peer.Id);
    }

    public sealed class FikaClient : FikaNetworkManager
    {
        public void RegisterPacket<T>(Action<T> handle) where T : INetSerializable, new() => Register<T>((packet, _) => handle(packet));
        public void SendData<T>(ref T packet, DeliveryMethod method, bool broadcast) where T : INetSerializable => Send(ref packet, method, 0);
    }
}
