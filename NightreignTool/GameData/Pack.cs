using System;
using System.Collections.Concurrent;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NightreignTool.GameData;

/// <summary>The opened data pack: a mod's tables as objects, and its pictures.</summary>
public sealed class Pack : IDisposable
{
    private readonly ZipArchive? _zip;
    private readonly ConcurrentDictionary<string, ImageSource?> _pictures = new();

    public ModData Data { get; }

    /// <summary>Nothing is known of any mod yet: every list is empty.</summary>
    private Pack() => Data = new ModData();

    private Pack(Stream stream)
    {
        _zip = new ZipArchive(stream, ZipArchiveMode.Read);
        if (ReadMark(_zip) is not { } mark) throw new InvalidDataException("not a data pack");
        if (mark.Split(' ')[0] != PackBuilder.Version.ToString()) throw new InvalidDataException("the pack is from another version of the tool");
        using var json = (_zip.GetEntry("data.json") ?? throw new InvalidDataException("the pack has no data")).Open();
        Data = JsonSerializer.Deserialize<ModData>(json) ?? throw new InvalidDataException("the pack's data is empty");
    }

    /// <summary>The pack in use: that of the mod which runs, or ran last.</summary>
    public static Pack Current { get; private set; } = new();

    public bool IsEmpty => _zip == null;

    /// <exception cref="InvalidDataException">It is damaged, or of another version of the tool.</exception>
    public static Pack Open(string file)
    {
        var stream = File.OpenRead(file);
        try
        {
            return Use(new Pack(stream));
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    public static Pack OpenNone() => Use(new Pack());

    private static Pack Use(Pack pack)
    {
        var before = Current;
        Current = pack;
        before.Dispose();
        return pack;
    }

    /// <summary>What a pack is marked with (<see cref="PackBuilder.Mark"/>), without opening all of it; null: it is none.</summary>
    public static string? MarkOf(string file)
    {
        try
        {
            using var zip = ZipFile.OpenRead(file);
            return ReadMark(zip);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? ReadMark(ZipArchive zip)
    {
        if (zip.GetEntry(PackBuilder.MarkEntry) is not { } entry) return null;
        using var reader = new StreamReader(entry.Open());
        return reader.ReadToEnd().Trim();
    }

    #region Pictures

    /// <summary>An item, weapon, talisman, spell, ash of war, relic or garb.</summary>
    public ImageSource? Item(int icon) => icon <= 0 ? null : Picture($"MENU_ItemIcon_{icon:D5}");

    /// <summary>An effect or a power.</summary>
    public ImageSource? Status(int icon) => icon <= 0 ? null : Picture($"MENU_StatusIcon_{icon:D5}") ?? Item(icon);

    /// <summary>Nightlords, skills, places.</summary>
    public ImageSource? Menu(int icon) => icon <= 0 ? null : Picture($"MENU_MenuIcon_{icon:D5}");

    public ImageSource? Picture(string name) => _pictures.GetOrAdd(name, n => Read($"icons/{n}.png"));

    /// <summary>The expedition's map with this shifting earth; null when the pack has none (never another earth's in its place).</summary>
    public ImageSource? Map(int earth) => _pictures.GetOrAdd($"map{earth}", _ => Read($"maps/m{earth:D2}.jpg"));

    private ImageSource? Read(string entry)
    {
        var bytes = Bytes(entry);
        if (bytes == null) return null;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = new MemoryStream(bytes);
        image.EndInit();
        image.Freeze();
        return image;
    }

    /// <summary>What lies under this name in the pack; null: nothing.</summary>
    internal byte[]? Bytes(string name)
    {
        if (_zip == null) return null;
        lock (_zip) // one stream behind all entries
            try
            {
                var entry = _zip.GetEntry(name);
                if (entry == null) return null;
                using var from = entry.Open();
                var bytes = new byte[entry.Length];
                from.ReadExactly(bytes);
                return bytes;
            }
            catch (ObjectDisposedException)
            {
                return null; // another mod's pack has just taken its place
            }
    }

    #endregion

    /// <summary>The name of a table row, as the mod's authors or the community wrote it ("" when they did not).</summary>
    public string Row(string table, int id) => Data.Rows.TryGetValue(table, out var rows) && rows.TryGetValue(id, out var name) ? name : "";

    public void Dispose()
    {
        if (_zip == null) return;
        lock (_zip) _zip.Dispose();
    }
}

/// <summary>Something worked out of the pack once, and again when another mod's pack is opened.</summary>
public sealed class OfPack<T>(Func<ModData, T> make) where T : class
{
    private Pack? _of;
    private T? _made;

    public T Value
    {
        get
        {
            lock (this)
            {
                var pack = Pack.Current;
                if (_made != null && _of == pack) return _made;
                (_made, _of) = (make(pack.Data), pack);
                return _made;
            }
        }
    }
}
