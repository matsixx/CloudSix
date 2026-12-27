using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

// The packets of the built DLL, written and read back with the installed FIKA's own code. FIKA tells packets apart by a 16 bit
// number made from their name: ours must not be one that FIKA or another mod's packet has.
internal static class Packets
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    public static int Check(string syncFile, string game)
    {
        string[] folders = { "BepInEx/interop", "BepInEx/core", "BepInEx/plugins/sptushonka", "BepInEx/plugins/Fika", "BepInEx/plugins/CloudSix", "BepInEx/plugins/SPT-VR" };
        AssemblyLoadContext.Default.Resolving += (context, name) =>
            folders.Select(folder => Path.Combine(game, folder, name.Name + ".dll")).Where(File.Exists).Select(context.LoadFromAssemblyPath).FirstOrDefault();
        Assembly Load(string file) => AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(file));
        Assembly sync = Load(syncFile), fika = Load(Path.Combine(game, "BepInEx/plugins/Fika/Fika.Core.dll"));
        Type writerType = fika.GetType("Fika.Core.Networking.LiteNetLib.Utils.NetDataWriter", true), readerType = fika.GetType("Fika.Core.Networking.LiteNetLib.Utils.NetDataReader", true);
        Type hash = fika.GetType("Fika.Core.Networking.LiteNetLib.Utils.NetPacketProcessor", true).GetNestedType("ShortHashCache`1", Any);
        var random = new Random(5);
        int bad = 0;

        byte[] Written(object packet)
        {
            object writer = Activator.CreateInstance(writerType);
            packet.GetType().GetMethod("Serialize").Invoke(packet, new[] { writer });
            return ((byte[])writerType.GetProperty("Data").GetValue(writer)).Take((int)writerType.GetProperty("Length").GetValue(writer)).ToArray();
        }

        List<Type> ours = PacketTypes(sync);
        foreach (Type packet in ours)
        {
            object sent = Activator.CreateInstance(packet);
            FieldInfo[] fields = packet.GetFields(BindingFlags.Instance | BindingFlags.Public);
            foreach (FieldInfo field in fields) field.SetValue(sent, typeof(Packets).GetMethod(nameof(Filled), Any).MakeGenericMethod(field.FieldType).Invoke(null, new object[] { random }));
            byte[] bytes = Written(sent);
            object reader = Activator.CreateInstance(readerType, new object[] { bytes }), got = Activator.CreateInstance(packet);
            packet.GetMethod("Deserialize").Invoke(got, new[] { reader });
            int left = (int)readerType.GetProperty("AvailableBytes").GetValue(reader);
            bool good = left == 0 && fields.All(field => (bool)typeof(Packets).GetMethod(nameof(Same), Any).MakeGenericMethod(field.FieldType).Invoke(null, new[] { field.GetValue(sent), field.GetValue(got) }));
            if (!good) bad++;
            Console.WriteLine($"{(good ? "ok " : "BAD")} {packet.Name}: {fields.Length} values, {bytes.Length} bytes, {left} left");
        }

        ushort Number(Type packet) => (ushort)hash.MakeGenericType(packet).GetField("Id", Any).GetValue(null);
        List<Type> others = PacketTypes(fika);
        string[] mods = Directory.GetFiles(Path.Combine(game, "BepInEx/plugins"), "*FikaSync.dll", SearchOption.AllDirectories)
            .Where(file => Path.GetFileName(file) != Path.GetFileName(syncFile)).ToArray();
        foreach (string mod in mods) others.AddRange(PacketTypes(Load(mod)));
        foreach (Type packet in ours)
        {
            Type[] taken = others.Concat(ours).Where(other => other != packet && Number(other) == Number(packet)).ToArray();
            if (taken.Length > 0) bad++;
            Console.WriteLine($"{(taken.Length > 0 ? "BAD" : "ok ")} {packet.Name} is number {Number(packet)}, {(taken.Length > 0 ? "taken by " + string.Join(", ", taken.Select(type => type.FullName)) : $"free among {others.Count} others (FIKA{string.Concat(mods.Select(mod => ", " + Path.GetFileNameWithoutExtension(mod)))})")}");
        }
        Console.WriteLine(ours.Count == 2 && bad == 0 ? "all good" : bad + " bad");
        return bad;
    }

    private static List<Type> PacketTypes(Assembly assembly)
    {
        Type[] types;
        try { types = assembly.GetTypes(); }
        catch (ReflectionTypeLoadException exception) { types = exception.Types.Where(type => type != null).ToArray(); }
        return types.Where(type => !type.IsInterface && !type.IsAbstract && !type.ContainsGenericParameters
            && type.GetInterfaces().Any(one => one.Name is "INetSerializable" or "INetReusable" or "IReusable")).ToList();
    }

    // The game's vectors can't run their own set-up outside the game: filled and compared as plain bytes
    private static object Filled<T>(Random random) where T : unmanaged
    {
        var value = new T[1];
        random.NextBytes(MemoryMarshal.AsBytes(value.AsSpan()));
        return value[0];
    }

    private static bool Same<T>(object one, object other) where T : unmanaged =>
        MemoryMarshal.AsBytes(new[] { (T)one }.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(new[] { (T)other }.AsSpan()));
}
