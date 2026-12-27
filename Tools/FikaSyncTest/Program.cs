using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;

// FikaSyncTest                       plays raids with the sync's own source code: every player in a load context of its own, the
//                                    game, FIKA and CloudSix around it from StandIns.cs. Does everyone end with the host's clouds?
// FikaSyncTest <sync dll> <game>     the built DLL's packets, written and read with the installed FIKA (Packets.cs)
internal static class Program
{
    private const float FrameTime = 1f / 30f;
    private static int _bad;

    private static int Main(string[] arguments)
    {
        if (arguments.Length == 2) return Packets.Check(arguments[0], arguments[1]);
        NormalRaid(0f);
        NormalRaid(0.6f);
        Transfer();
        LateJoiner();
        Reconnect();
        Headless(false);
        Headless(true);
        Console.WriteLine(_bad == 0 ? "all good" : _bad + " bad");
        return _bad;
    }

    // Host and two clients load at their own speed; the raid's weather arrives at different times for each
    private static void NormalRaid(float lost)
    {
        var raid = new Raid($"normal raid, {lost:P0} of the unreliable packets lost", lost);
        Player host = raid.Add("host"), first = raid.Add("client"), second = raid.Add("client");
        foreach (Player player in raid.Players) player.Connect();
        Load(raid, host, first, second);
        raid.Run(60f);
        raid.Check(host, first, second);
    }

    private static void Load(Raid raid, Player host, Player first, Player second)
    {
        foreach (Player player in raid.Players) player.LeaveRaid();
        first.LoadClouds(0.2f);
        raid.Run(1f);
        host.LoadClouds(0.2f);
        raid.Run(2f);
        second.LoadClouds(0.2f);
        raid.Run(7f);
        host.Weather(-0.8f);
        raid.Run(3f);
        first.Weather(-0.8f);
        raid.Run(6f);
        second.Weather(-0.8f);
        raid.Run(0.5f);
        host.StartGame();
        raid.Run(0.2f);
        first.StartGame();
        second.StartGame();
    }

    // Two maps with the same network manager
    private static void Transfer()
    {
        var raid = new Raid("transfer to another map", 0f);
        Player host = raid.Add("host"), first = raid.Add("client"), second = raid.Add("client");
        foreach (Player player in raid.Players) player.Connect();
        Load(raid, host, first, second);
        raid.Run(100f);
        Load(raid, host, first, second);
        raid.Run(60f);
        raid.Check(host, first, second);
    }

    private static void LateJoiner()
    {
        var raid = new Raid("late joiner", 0f);
        Player host = raid.Add("host");
        host.Connect();
        host.LoadClouds(0.2f);
        host.Weather(0.9f);
        host.StartGame();
        raid.Run(600f);
        Player late = raid.Add("client");
        late.Connect();
        raid.Run(8f);
        late.LoadClouds(0.2f);
        raid.Run(1f);
        late.Weather(0.9f);
        raid.Run(1f);
        late.StartGame();
        raid.Run(60f);
        raid.Check(host, late);
    }

    // FIKA's reconnect inside a raid: a new network manager, the clouds stay
    private static void Reconnect()
    {
        var raid = new Raid("reconnect inside the raid", 0f);
        Player host = raid.Add("host"), client = raid.Add("client");
        host.Connect();
        client.Connect();
        foreach (Player player in raid.Players) { player.LoadClouds(0f); player.Weather(0.5f); }
        raid.Run(10f);
        foreach (Player player in raid.Players) player.StartGame();
        raid.Run(60f);
        client.Connect();
        raid.Run(60f);
        raid.Check(host, client);
    }

    // rolls: CloudSix also rolls clouds on the headless, after the first players have the headless's own
    private static void Headless(bool rolls)
    {
        var raid = new Raid(rolls ? "headless host, CloudSix rolls clouds there too" : "headless host", 0f);
        Player host = raid.Add("headless"), first = raid.Add("client"), second = raid.Add("client");
        foreach (Player player in raid.Players) player.Connect();
        host.Weather(0.2f);
        raid.Run(1f);
        first.LoadClouds(0.2f);
        raid.Run(2f);
        if (rolls) host.LoadClouds(0.2f);
        raid.Run(2f);
        host.Weather(0.9f);
        second.LoadClouds(0.9f);
        raid.Run(1f);
        first.Weather(0.9f);
        raid.Run(8f);
        foreach (Player player in raid.Players) player.StartGame();
        raid.Run(60f);
        raid.Check(host, first, second);
        if (!host.HeightsFit(0.9f)) Report(false, "the headless's cloud heights were rolled for the loading weather");
    }

    private static void Report(bool good, string text)
    {
        if (!good) _bad++;
        Console.WriteLine($"{(good ? "ok " : "BAD")} {text}");
    }

    private sealed class Raid
    {
        public readonly List<Player> Players = new List<Player>();
        private readonly string _name;
        private readonly float _lost;
        private readonly Random _random = new Random(3);
        private readonly List<(float at, Player to, Player from, byte[] data)> _onTheWay = new List<(float, Player, Player, byte[])>();
        private float _time = 100f;

        public Raid(string name, float lost)
        {
            _name = name;
            _lost = lost;
        }

        public Player Add(string role)
        {
            var player = new Player(role, Players.Count + 1, (from, data, reliable, to) =>
            {
                if (!reliable && _random.NextSingle() < _lost) return;
                foreach (Player target in Players.Where(one => from.IsHost ? !one.IsHost && (to == 0 || one.Number == to) : one.IsHost))
                    _onTheWay.Add((_time + 0.06f, target, from, data));
            });
            Players.Add(player);
            return player;
        }

        public void Run(float seconds)
        {
            for (float end = _time + seconds; _time < end; _time += FrameTime)
            {
                foreach (var one in _onTheWay.Where(one => one.at <= _time).ToList())
                {
                    _onTheWay.Remove(one);
                    one.to.Receive(one.data, one.from.Number);
                }
                foreach (Player player in Players) player.Frame(_time, FrameTime);
            }
        }

        public void Check(Player host, params Player[] clients)
        {
            float[] right = host.Clouds();
            for (int number = 0; number < clients.Length; number++)
            {
                float[] seen = clients[number].Clouds();
                bool sameSky = seen[0] == right[0] && seen[1] == right[1], sameHeights = seen[2] == right[2] && seen[3] == right[3];
                // wind and shape run on by themselves: a state is 0.06 s old when it arrives
                float away = Enumerable.Range(4, 7).Max(value => Math.Abs(seen[value] - right[value]));
                float jump = clients[number].JumpAfterStart();
                Report(sameSky && sameHeights && away < 1.5f && jump < 1.5f, $"{_name}, client {number + 1}: same roll {sameSky}, same heights {sameHeights}, "
                    + $"{away:0.00} away, biggest jump more than 1 s after the start {jump:0.00}, asked the host {clients[number].Asked()} x, {string.Join(" / ", clients[number].Errors().Concat(host.Errors()).DefaultIfEmpty("no errors"))}");
                if (clients[number].Errors().Concat(host.Errors()).Any()) _bad++;
            }
        }
    }

    // One player: this same program once more, with static fields of its own
    private sealed class Player
    {
        public readonly int Number;
        public readonly bool IsHost;
        private readonly Type _stage;

        public Player(string role, int number, Action<Player, byte[], bool, int> send)
        {
            Number = number;
            IsHost = role != "client";
            Assembly own = new AssemblyLoadContext("player " + number).LoadFromAssemblyPath(typeof(Program).Assembly.Location);
            _stage = own.GetType("StandIns.Stage");
            Call("SetUp", role, number, (Action<byte[], bool, int>)((data, reliable, to) => send(this, data, reliable, to)));
        }

        private object Call(string name, params object[] values) => _stage.GetMethod(name).Invoke(null, values);
        public void Connect() => Call("Connect");
        public void LoadClouds(float cloudiness) => Call("LoadClouds", cloudiness);
        public void Weather(float cloudiness) => Call("SetWeather", cloudiness);
        public void StartGame() => Call("StartGame");
        public void LeaveRaid() => Call("LeaveRaid");
        public void Frame(float time, float step) => Call("Frame", time, step);
        public void Receive(byte[] data, int from) => Call("Receive", data, from);
        public float[] Clouds() => (float[])Call("Clouds");
        public float JumpAfterStart() => (float)Call("JumpAfterStart");
        public int Asked() => (int)Call("Asked");
        public string[] Errors() => (string[])Call("Errors");
        public bool HeightsFit(float cloudiness) => (bool)Call("HeightsFit", cloudiness);
    }
}
