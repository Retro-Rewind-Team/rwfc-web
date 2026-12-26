namespace TrackSync;

using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

public record PackTrack(string Name, string Category, string FileName, long ReportId, int SortOrder);

/// <summary>
/// Reads the track list from a Retro Rewind pack. The file format follows export_track_slots.py and
/// export_course_szs.py in rr-pulsar, and <see cref="PackTrack.ReportId"/> has to match what
/// CupsConfig::GetTrackReportId sends from the game.
/// </summary>
public static partial class PackReader
{
    private const int TrackNameId = 0x20000;
    private const int VariantNameId = 0x420000;

    public static List<PackTrack> Read(string folder)
    {
        var binaries = Path.Combine(folder, "Binaries");
        if (Directory.Exists(binaries)) folder = binaries;

        // ConfigBT.pul is left out on purpose: it holds battle arenas, whose names clash with race tracks.
        var tracks = new List<PackTrack>();
        AddConfig(tracks, folder, "RT", "retro");
        AddConfig(tracks, folder, "CT", "custom");
        return tracks;
    }

    private static void AddConfig(List<PackTrack> tracks, string folder, string prefix, string category)
    {
        var path = Path.Combine(folder, $"Config{prefix}.pul");
        var data = File.ReadAllBytes(path);
        var sortOrder = tracks.Count == 0 ? 0 : tracks[^1].SortOrder;
        try
        {
            RequireMagic(data, 0, "PULS");
            int cups = Int32(data, 0x0C), bmg = Int32(data, 0x10);
            RequireMagic(data, cups, "CUPS");
            var messages  = ReadMessages(data, bmg);
            var fileNames = ReadFileNames(data, bmg);

            var trackCount = UInt16(data, cups + 0x0C) * 4;
            for (var i = 0; i < trackCount; i++)
            {
                sortOrder++; // variants share their track's position
                var variantCount = UInt16(data, cups + 0x1C + i * 8 + 2);
                for (var v = 0; v <= variantCount; v++)
                {
                    var name = messages.GetValueOrDefault(v == 0 ? TrackNameId + i : VariantNameId + (i << 4) + v, "").TrimEnd();
                    if (name.EndsWith('*')) name = name[..^1]; // marks a new track in game
                    name = name.Trim();

                    var file = fileNames.GetValueOrDefault((v << 12) | i, "");
                    if (name == "" || file is "" or "File")
                        throw new InvalidDataException($"track {i}, variant {v} has no name or no filename");

                    file = $"{prefix}/{file[..Math.Min(file.Length, 48)]}.szs"; // the game keeps 48 bytes
                    tracks.Add(new PackTrack(name, category, file, Crc32(Encoding.Latin1.GetBytes(file)), sortOrder));
                }
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or InvalidDataException)
        {
            throw new InvalidDataException($"Can't read {path}: {ex.Message}", ex);
        }
    }

    private static Dictionary<int, string> ReadMessages(byte[] data, int bmg)
    {
        RequireMagic(data, bmg, "MESGbmg1");
        var blocks = new Dictionary<string, int>();
        var block  = bmg + 0x20;
        for (var remaining = Int32(data, bmg + 0x0C); remaining > 0; remaining--)
        {
            blocks[Encoding.ASCII.GetString(data, block, 4)] = block;
            block += Int32(data, block + 4);
        }

        if (!blocks.TryGetValue("INF1", out var inf) || !blocks.TryGetValue("DAT1", out var dat) || !blocks.TryGetValue("MID1", out var mid))
            throw new InvalidDataException("the track names are missing");

        var messages  = new Dictionary<int, string>();
        var entrySize = UInt16(data, inf + 0x0A);
        for (var i = 0; i < UInt16(data, mid + 0x08); i++)
            messages[Int32(data, mid + 0x10 + i * 4)] = ReadText(data, dat + 8 + Int32(data, inf + 0x10 + i * entrySize));
        return messages;
    }

    private static string ReadText(byte[] data, int position)
    {
        var text = new StringBuilder();
        while (UInt16(data, position) is var c and not 0)
        {
            if (c == 0x1A)
            {
                position += Math.Max((byte)2, data[position + 2]); // a color or icon code, its third byte is its length
                continue;
            }

            text.Append((char)c);
            position += 2;
        }
        return text.ToString();
    }

    private static Dictionary<int, string> ReadFileNames(byte[] data, int bmg)
    {
        var start = bmg + Int32(data, bmg + 0x08);
        // Latin1 keeps every byte as is, so the id is computed over the same bytes as in the game.
        var text  = Encoding.Latin1.GetString(data, start, data.Length - start);
        var names = new Dictionary<int, string>();
        foreach (Match line in FileNameLine().Matches(text))
            names[int.Parse(line.Groups[1].ValueSpan, NumberStyles.HexNumber)] = line.Groups[2].Value.Trim();
        return names;
    }

    [GeneratedRegex(@"^[ \t]*([0-9a-fA-F]{1,7})[ \t]*=([^|\r\n]*)\|", RegexOptions.Multiline)]
    private static partial Regex FileNameLine();

    private static uint Crc32(byte[] bytes)
    {
        var crc = uint.MaxValue;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var bit = 0; bit < 8; bit++)
                crc = (crc & 1) == 0 ? crc >> 1 : (crc >> 1) ^ 0xEDB88320;
        }
        return ~crc;
    }

    private static void RequireMagic(byte[] data, int offset, string magic)
    {
        if (Encoding.ASCII.GetString(data, offset, magic.Length) != magic)
            throw new InvalidDataException($"the {magic} section is missing");
    }

    private static ushort UInt16(byte[] data, int offset) => BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset));
    private static int Int32(byte[] data, int offset) => BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(offset));
}
