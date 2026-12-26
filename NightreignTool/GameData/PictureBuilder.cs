using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BCnEncoder.Decoder;
using BCnEncoder.Shared;

namespace NightreignTool.GameData;

/// <summary>Cuts the pack's pictures out of the menu's sprite sheets: the mod's sheets first, the game's for the rest.</summary>
internal sealed partial class PictureBuilder(GameFiles files, ZipArchive zip, Action<double, string> progress, CancellationToken cancel)
{
    private const int IconSize = 96; // the sheets hold 160; 96 is what the lists and the preview card show at most

    /// <param name="Source">Whose sheet it is on (<see cref="GameFiles.From"/>).</param>
    private sealed record Sprite(int Source, string File, string Sheet, int X, int Y, int Width, int Height);

    /// <summary>Marks on the map that are always needed, whatever the tables say.</summary>
    private static readonly string[] Always = ["MENU_MAP_Player_01", "MENU_MAP_NetPlayer_01", "MENU_MAP_NetPlayer_02", "MENU_MAP_NetPlayer_03", "MENU_MAP_Marker_01", "MENU_MAP_Marker_02"];

    public void Write(IReadOnlyCollection<string> wanted)
    {
        var sprites = Sprites();
        var found = wanted.Concat(Always).Distinct().Where(sprites.ContainsKey).GroupBy(n => (sprites[n].Source, sprites[n].File)).ToList();
        var total = Math.Max(1, found.Sum(g => g.Count()));
        var done = 0;
        foreach (var file in found)
        {
            progress(0.9 * done / total, "Unpacking icon sheets");
            var textureFile = $"menu/{file.Key.File}.tpf.dcx";
            if ((files.From(file.Key.Source, textureFile) ?? files.Read(textureFile)) is not { } textures) continue; // a mod may bring the list of a sheet without the sheet
            var sheets = Tpf.Read(textures);
            var pictures = new ConcurrentBag<(string Name, byte[] Png)>();
            Parallel.ForEach(file, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2), CancellationToken = cancel }, name =>
            {
                var s = sprites[name];
                if (!sheets.TryGetValue(s.Sheet, out var dds)) return;
                var pixels = Dds.Crop(dds, s.X, s.Y, s.Width, s.Height);
                var scale = Math.Min(1.0, (double)IconSize / Math.Max(s.Width, s.Height));
                int w = Math.Max(1, (int)Math.Round(s.Width * scale)), h = Math.Max(1, (int)Math.Round(s.Height * scale));
                pictures.Add((name, Png(Shrink(pixels, s.Width, s.Height, w, h), w, h)));
                if (Interlocked.Increment(ref done) % 100 == 0) progress(0.9 * done / total, $"Cutting icons ({done} of {total})");
            });
            foreach (var (name, png) in pictures.OrderBy(p => p.Name)) Store($"icons/{name}.png", png);
        }

        progress(0.9, "Assembling the maps");
        foreach (var map in Enumerable.Range(0, 100).Where(m => m is not (10 or 11))) Map($"m{map:D2}"); // those two are the Roundtable
        progress(1, "Pictures ready");
    }

    private void Store(string name, byte[] data)
    {
        using var entry = zip.CreateEntry(name, CompressionLevel.NoCompression).Open();
        entry.Write(data);
    }

    #region Sheets

    private Dictionary<string, Sprite> Sprites()
    {
        var all = new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);
        for (var source = 0; source < files.Sources; source++)
            foreach (var file in new[] { "01_common_h", "21_common_dlc01_h" })
            {
                if (files.From(source, $"menu/{file}.sblytbnd.dcx") is not { } layouts) continue;
                foreach (var layout in Bnd4.Read(layouts).Values)
                {
                    var text = Encoding.UTF8.GetString(layout);
                    var image = Image().Match(text).Groups[1].Value;
                    var sheet = Path.GetFileNameWithoutExtension(image[(image.LastIndexOfAny(['\\', '/']) + 1)..]);
                    foreach (Match m in SubTexture().Matches(text))
                    {
                        var a = Attribute().Matches(m.Value).ToDictionary(x => x.Groups[1].Value, x => x.Groups[2].Value);
                        all.TryAdd(Path.GetFileNameWithoutExtension(a["name"]),
                            new Sprite(source, file, sheet, int.Parse(a["x"]), int.Parse(a["y"]), int.Parse(a["width"]), int.Parse(a["height"])));
                    }
                }
            }

        return all;
    }

    [GeneratedRegex("imagePath=\"([^\"]+)\"")] private static partial Regex Image();
    [GeneratedRegex("<SubTexture[^>]*>")] private static partial Regex SubTexture();
    [GeneratedRegex("(\\w+)\\s*=\\s*\"([^\"]*)\"")] private static partial Regex Attribute();

    /// <summary>The expedition map of one shifting earth: 6 x 6 tiles, one pixel a metre, the first tile bottom left.</summary>
    private void Map(string name)
    {
        if (files.Read($"menu/71_maptile_{name}.tpf.dcx") is not { } tiles) return;
        const int tile = 256, side = 6 * tile;
        var map = new byte[side * side * 4];
        foreach (var (key, dds) in Tpf.Read(tiles))
        {
            var m = Tile().Match(key);
            if (!m.Success) continue;
            int column = int.Parse(m.Groups[1].Value), row = 5 - int.Parse(m.Groups[2].Value);
            if (column > 5 || row < 0) continue;
            var pixels = Dds.Crop(dds, 0, 0, tile, tile);
            for (var y = 0; y < tile; y++) Buffer.BlockCopy(pixels, y * tile * 4, map, ((row * tile + y) * side + column * tile) * 4, tile * 4);
        }

        for (var i = 3; i < map.Length; i += 4) map[i] = 255;
        var jpeg = new JpegBitmapEncoder { QualityLevel = 84 };
        jpeg.Frames.Add(BitmapFrame.Create(BitmapSource.Create(side, side, 96, 96, PixelFormats.Bgra32, null, map, side * 4)));
        using var stream = new MemoryStream();
        jpeg.Save(stream);
        Store($"maps/{name}.jpg", stream.ToArray());
    }

    [GeneratedRegex(@"^MENU_MapTile_L0_(\d\d)_(\d\d)$")] private static partial Regex Tile();

    #endregion

    #region Pixels

    /// <summary>Area average with alpha taken into account, so no dark rims appear.</summary>
    private static byte[] Shrink(byte[] from, int width, int height, int w, int h)
    {
        if (w == width && h == height) return from;
        var to = new byte[w * h * 4];
        double sx = (double)width / w, sy = (double)height / h;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                double b = 0, g = 0, r = 0, a = 0, area = 0;
                double y0 = y * sy, y1 = y0 + sy, x0 = x * sx, x1 = x0 + sx;
                for (var v = (int)y0; v < Math.Min(height, Math.Ceiling(y1 - 1e-9)); v++)
                {
                    var wy = Math.Min(y1, v + 1) - Math.Max(y0, v);
                    for (var u = (int)x0; u < Math.Min(width, Math.Ceiling(x1 - 1e-9)); u++)
                    {
                        var weight = wy * (Math.Min(x1, u + 1) - Math.Max(x0, u));
                        var i = (v * width + u) * 4;
                        var alpha = from[i + 3] * weight;
                        b += from[i] * alpha;
                        g += from[i + 1] * alpha;
                        r += from[i + 2] * alpha;
                        a += alpha;
                        area += weight;
                    }
                }

                var o = (y * w + x) * 4;
                if (a <= 0) continue;
                to[o] = (byte)Math.Round(b / a);
                to[o + 1] = (byte)Math.Round(g / a);
                to[o + 2] = (byte)Math.Round(r / a);
                to[o + 3] = (byte)Math.Round(a / area);
            }

        return to;
    }

    private static byte[] Png(byte[] bgra, int width, int height)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, bgra, width * 4)));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    #endregion
}

/// <summary>The parts of DDS textures that the menu uses: BC7, BC3, BC1 and plain 32-bit pixels.</summary>
internal static class Dds
{
    /// <summary>A rectangle of the first mipmap as BGRA.</summary>
    public static byte[] Crop(byte[] dds, int x, int y, int width, int height)
    {
        int sheetHeight = BitConverter.ToInt32(dds, 12), sheetWidth = BitConverter.ToInt32(dds, 16);
        var code = Encoding.ASCII.GetString(dds, 84, 4);
        var at = code == "DX10" ? 148 : 128;
        CompressionFormat? format = code switch
        {
            "DX10" => BitConverter.ToInt32(dds, 128) switch { 98 or 99 => CompressionFormat.Bc7, 77 or 78 => CompressionFormat.Bc3, 71 or 72 => CompressionFormat.Bc1, _ => null },
            "DXT5" => CompressionFormat.Bc3,
            "DXT1" => CompressionFormat.Bc1,
            _ => null
        };
        width = Math.Min(width, sheetWidth - x);
        height = Math.Min(height, sheetHeight - y);
        var result = new byte[width * height * 4];
        if (format is { } f)
        {
            // only the 4 x 4 blocks under the rectangle are unpacked
            int block = f == CompressionFormat.Bc1 ? 8 : 16, x0 = x / 4, y0 = y / 4, columns = (x + width + 3) / 4 - x0, rows = (y + height + 3) / 4 - y0;
            var pitch = (sheetWidth + 3) / 4 * block;
            var blocks = new byte[columns * rows * block];
            for (var r = 0; r < rows; r++) Buffer.BlockCopy(dds, at + (y0 + r) * pitch + x0 * block, blocks, r * columns * block, columns * block);
            var pixels = new BcDecoder { Options = { IsParallel = false } }.DecodeRaw(blocks, columns * 4, rows * 4, f);
            for (var v = 0; v < height; v++)
                for (var u = 0; u < width; u++)
                {
                    var p = pixels[(v + y % 4) * columns * 4 + u + x % 4];
                    var o = (v * width + u) * 4;
                    (result[o], result[o + 1], result[o + 2], result[o + 3]) = (p.b, p.g, p.r, p.a);
                }

            return result;
        }

        if (BitConverter.ToInt32(dds, 88) != 32) throw new FormatException($"unknown texture format {code}");
        var red = BitConverter.ToUInt32(dds, 92) == 0xFF; // red first in memory
        for (var v = 0; v < height; v++)
            for (var u = 0; u < width; u++)
            {
                int i = at + ((y + v) * sheetWidth + x + u) * 4, o = (v * width + u) * 4;
                (result[o], result[o + 1], result[o + 2], result[o + 3]) = red ? (dds[i + 2], dds[i + 1], dds[i], dds[i + 3]) : (dds[i], dds[i + 1], dds[i + 2], dds[i + 3]);
            }

        return result;
    }
}
