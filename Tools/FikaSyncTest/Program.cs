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
        for (int luck = 1; luck <= 20; luck++) NormalRaid(0.6f, luck);
        Transfer();
        LateJoiner();
        Reconnect();
        Headless(false);
        Headless(true);
        FriendWithout();
        HostWithout();
        OlderFriend();
        Console.WriteLine(_bad == 0 ? "all good" : _bad + " bad");
        return _bad;
    }

    // Host and two clients load at their own speed; the raid's weather arrives at different times for each
    private static void NormalRaid(float lost, int luck = 1)
    {
        var raid = new Raid($"normal raid, {lost:P0} of the unreliable packets lost, try {luck}", lost, luck);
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

    // Not everyone has CloudSix: those who do share the host's clouds, the others must not get a packet they don't know
    private static void FriendWithout()
    {
        var raid = new Raid("a friend without CloudSix", 0f);
        Player host = raid.Add("host"), with = raid.Add("client"), without = raid.Add("client without CloudSix");
        foreach (Player player in raid.Players) player.Connect();
        Load(raid, host, with, without);
        raid.Run(60f);
        raid.Check(host, with);
        raid.CheckUnknown(0);
    }

    private static void HostWithout()
    {
        var raid = new Raid("a host without CloudSix", 0f);
        Player host = raid.Add("host without CloudSix"), first = raid.Add("client"), second = raid.Add("client");
        foreach (Player player in raid.Players) player.Connect();
        Load(raid, host, first, second);
        raid.Run(60f);
        raid.CheckUnknown(0);
        Report(first.HeightsFit(-0.8f) && second.HeightsFit(-0.8f), "a host without CloudSix: the clients' clouds are their own, for the raid's weather");
    }

    // The older version's question is a packet that FIKA passes on: it gets its answer, but the friend without CloudSix gets the packet
    private static void OlderFriend()
    {
        var raid = new Raid("a friend with CloudSix 4.0.6", 0f);
        Player host = raid.Add("host"), older = raid.Add("client"), without = raid.Add("client without CloudSix");
        foreach (Player player in raid.Players) player.Connect();
        raid.Drop = (from, data) => from == older && data[1] != 0;   // it doesn't ask the new way
        Load(raid, host, older, without);
        older.AskLikeBefore();
        raid.Run(60f);
        raid.Check(host, older);
        raid.CheckUnknown(1);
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
        private readonly Random _random;
        private readonly List<(float at, Player to, Player from, byte[] data)> _onTheWay = new List<(float, Player, Player, byte[])>();
        private float _time = 100f;
        public Func<Player, byte[], bool> Drop = (from, data) => false;

        public Raid(string name, float lost, int luck = 3)
        {
            _random = new Random(luck);
            _name = name;
            _lost = lost;
        }

        public Player Add(string role)
        {
            var player = new Player(role, Players.Count + 1, (from, data, reliable, to) =>
            {
                if (!reliable && _random.NextSingle() < _lost || Drop(from, data)) return;
                // to: 0 everyone, a number one player, a negative one everyone but that player
                foreach (Player target in Players.Where(one => from.IsHost ? !one.IsHost && (to <= 0 ? one.Number != -to : one.Number == to) : one.IsHost))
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

        public void CheckUnknown(int expected)
        {
            int[] unknown = Players.Select(player => player.Unknown()).ToArray();
            Report(unknown.Sum() == expected, $"{_name}: {string.Join(" / ", unknown)} packets that a PC didn't know ({expected} expected)");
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
            IsHost = !role.StartsWith("client");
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
        public int Unknown() => (int)Call("Unknown");
        public void AskLikeBefore() => Call("AskLikeBefore");
        public string[] Errors() => (string[])Call("Errors");
        public bool HeightsFit(float cloudiness) => (bool)Call("HeightsFit", cloudiness);
    }
}
