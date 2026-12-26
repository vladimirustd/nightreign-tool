using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using static System.Buffers.Binary.BinaryPrimitives;

namespace NightreignTool.GameData;

/// <summary>
/// The files a data pack is made from, as the running game sees them. The mod's packages come first, the last one before the others, as in me3; then the game's own. Those may lie there unpacked (UXM knows
/// most of the names, but not those of files that came with later patches and with the DLC: it puts them into _unknown under the number of their path), and the last place to look is the game's
/// archives, where nearly everybody has all of them.
/// </summary>
public sealed class GameFiles(IReadOnlyList<string> packages, string gameFolder, CancellationToken cancel = default)
{
    /// <summary>In the order in which they are asked; data1 only holds pieces of the world.</summary>
    private static readonly string[] Archives = ["data3", "data2", "data0", "dlc01"];

    private readonly Lazy<Dictionary<ulong, string>> _unnamed = new(() => Unnamed(Path.Combine(gameFolder, "_unknown")));
    private readonly Dictionary<string, GameArchive?> _archives = [];

    /// <summary>The mod's packages, the one that wins first.</summary>
    public IReadOnlyList<string> Packages { get; } = [.. packages.Reverse()];

    /// <param name="path">As the game writes it, without the first stroke: chr/c7720.chrbnd.dcx.</param>
    public bool Has(string path) => IsMod(path) || InGame(path) != null || Archive(path) != null;

    /// <summary>The game's own tables, whatever the mod has.</summary>
    public string GameFolder => gameFolder;

    /// <summary>The mod brings this file itself.</summary>
    public bool IsMod(string path) => Packages.Any(p => File.Exists(In(p, path)));

    /// <summary>What is in the file, unpacked; null: neither the mod nor the game has it.</summary>
    public byte[]? Read(string path) => Enumerable.Range(0, Sources).Select(s => From(s, path)).FirstOrDefault(f => f != null);

    /// <summary>Who can bring a file: the packages, the one that wins first, and last the game.</summary>
    public int Sources => Packages.Count + 1;

    /// <summary>The file of just this one; null: he has none. For what is made of several, as the icons: a mod's new sheet need not hold the old pictures.</summary>
    public byte[]? From(int source, string path)
    {
        cancel.ThrowIfCancellationRequested();
        if (source < Packages.Count) return In(Packages[source], path) is var own && File.Exists(own) ? Dcx.Unpack(File.ReadAllBytes(own)) : null;
        return InGame(path) is { } file ? Dcx.Unpack(File.ReadAllBytes(file)) : Archive(path)?.Read(PackBuilder.PathHash("/" + path)) is { } data ? Dcx.Unpack(data) : null;
    }

    private string? InGame(string path) => In(gameFolder, path) is var file && File.Exists(file) ? file : _unnamed.Value.GetValueOrDefault(PackBuilder.PathHash("/" + path));

    /// <summary>The names of all layout files. Those that no list names are found by asking for every number a map can have.</summary>
    public IReadOnlyList<string> Layouts()
    {
        const string end = ".msb.dcx";
        var all = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in Packages.Append(gameFolder).Select(f => In(f, "map/mapstudio")).Where(Directory.Exists))
            foreach (var f in Directory.EnumerateFiles(folder, "*" + end)) all.Add(Path.GetFileName(f)[..^end.Length].ToLowerInvariant());
        foreach (var name in Numbers().Where(n => !all.Contains(n) && Has($"map/mapstudio/{n}{end}")).ToList()) all.Add(name);
        return [.. all];

        static IEnumerable<string> Numbers()
        {
            foreach (var area in Enumerable.Range(0, 100).Where(a => a is not (60 or 61)))
                for (var block = 0; block < 100; block++)
                    foreach (var part in new[] { "00", "99" }) yield return $"m{area:D2}_{block:D2}_00_{part}";
            for (var x = 32; x < 56; x++) // the open map and its shifting earths
                for (var z = 28; z < 52; z++)
                    for (var kind = 0; kind < 100; kind += 10) yield return $"m60_{x:D2}_{z:D2}_{kind:D2}";
        }
    }

    private static string In(string folder, string path) => Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>What lies there is called Data3_(number of the path), then whatever the file seemed to hold.</summary>
    private static Dictionary<ulong, string> Unnamed(string folder)
    {
        var all = new Dictionary<ulong, string>();
        if (!Directory.Exists(folder)) return all;
        foreach (var file in Directory.EnumerateFiles(folder))
        {
            var name = Path.GetFileName(file).AsSpan();
            var from = name.IndexOf('_') + 1;
            var length = name[from..].IndexOfAnyExceptInRange('0', '9');
            if (from > 0 && length > 0 && ulong.TryParse(name.Slice(from, length), out var number)) all.TryAdd(number, file);
        }

        return all;
    }

    private GameArchive? Archive(string path)
    {
        var number = PackBuilder.PathHash("/" + path);
        lock (_archives)
            return Archives.Select(Opened).FirstOrDefault(a => a?.Has(number) == true);

        GameArchive? Opened(string name) => _archives.TryGetValue(name, out var archive) ? archive : _archives[name] = GameArchive.Open(In(gameFolder, name), name, cancel);
    }
}

/// <summary>One of the game's archives: a header (.bhd) that knows its files by number and is locked with the publisher's key, and the files themselves (.bdt).</summary>
public sealed class GameArchive
{
    private const int LockedBlock = 256, OpenBlock = 255, EntrySize = 40;

    private readonly string _data;
    private readonly byte[] _header;
    private readonly Dictionary<ulong, int> _files = []; // where the header tells of each

    private GameArchive(string data, byte[] header)
    {
        if (!header.AsSpan().StartsWith("BHD5"u8)) throw new FormatException("an archive's header does not open");
        (_data, _header) = (data, header);
        int groups = I32(0x10), first = I32(0x14);
        for (var g = 0; g < groups; g++)
            for (int i = 0, count = I32(first + 8 * g), at = I32(first + 8 * g + 4); i < count; i++, at += EntrySize) _files.TryAdd(ReadUInt64LittleEndian(_header.AsSpan(at)), at);
    }

    /// <param name="file">Without its ending.</param>
    /// <returns>null: there is no such archive here (the DLC's comes only with the DLC), or its key is not known.</returns>
    public static GameArchive? Open(string file, string name, CancellationToken cancel = default) =>
        File.Exists(file + ".bhd") && File.Exists(file + ".bdt") && Keys.Value.TryGetValue(name, out var key) ? new GameArchive(file + ".bdt", Unlock(File.ReadAllBytes(file + ".bhd"), key, cancel)) : null;

    public int Count => _files.Count;
    public bool Has(ulong number) => _files.ContainsKey(number);

    /// <summary>As it lies there, with what fills up its last block.</summary>
    public byte[]? Read(ulong number)
    {
        if (!_files.TryGetValue(number, out var at)) return null;
        var file = new byte[I32(at + 8)];
        using (var from = File.OpenRead(_data))
        {
            from.Position = I64(at + 16);
            from.ReadExactly(file);
        }

        // some stretches of it are locked with a key of its own
        if (I64(at + 32) is not (var secret and > 0)) return file;
        using var aes = Aes.Create();
        aes.Key = _header.AsSpan((int)secret, 16).ToArray();
        for (int i = 0, count = I32(secret + 16); i < count; i++)
        {
            long start = I64(secret + 20 + 16 * i), end = I64(secret + 28 + 16 * i);
            if (start >= 0 && end > start) aes.DecryptEcb(file.AsSpan((int)start, (int)(end - start)), file.AsSpan((int)start, (int)(end - start)), PaddingMode.None);
        }

        return file;
    }

    private int I32(long at) => ReadInt32LittleEndian(_header.AsSpan((int)at));
    private long I64(long at) => ReadInt64LittleEndian(_header.AsSpan((int)at));

    #region The lock

    private static readonly Lazy<Dictionary<string, RSAParameters>> Keys = new(() =>
        Encoding.ASCII.GetString(PackBuilder.Asset("archivekeys.txt")).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(l => l[0] != '#').Select(l => l.Split(' ')).ToDictionary(l => l[0], l =>
        {
            using var rsa = RSA.Create();
            rsa.ImportRSAPublicKey(Convert.FromBase64String(l[1]), out _);
            return rsa.ExportParameters(false);
        }));

    /// <summary>The header was signed block by block; whoever has the public half of the key reads it.</summary>
    private static byte[] Unlock(byte[] locked, RSAParameters key, CancellationToken cancel)
    {
        BigInteger modulus = new(key.Modulus, true, true), exponent = new(key.Exponent, true, true);
        var open = new byte[locked.Length / LockedBlock * OpenBlock];
        Parallel.For(0, locked.Length / LockedBlock, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2), CancellationToken = cancel }, i =>
        {
            var block = BigInteger.ModPow(new BigInteger(locked.AsSpan(i * LockedBlock, LockedBlock), true, true), exponent, modulus);
            var length = block.GetByteCount(true);
            block.TryWriteBytes(open.AsSpan(i * OpenBlock + OpenBlock - length, length), out _, true, true);
        });
        return open;
    }

    #endregion
}
