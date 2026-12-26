using System.Buffers.Binary;
using System.Text;
using Shouldly;
using TrackSync;
using Xunit;

namespace TrackSync.Tests;

public sealed class PackReaderTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("tracksync").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Read_ReturnsEveryTrackAndVariantInPackOrder()
    {
        WriteConfig("RT", [["SNES Mario Circuit 1", "SW2 Mario Circuit 1"], ["GBA Peach Circuit *"], ["C"], ["D"]],
            "0=0|", "1000=sw2MC1|", "1=1|", "2=2|", "3=3|");
        WriteConfig("CT", [["\u001A\u0800\u0001\u0002Moonlit Grounds"], ["F"], ["G"], ["H"]],
            " 0 = Z1 | author", "1=Z2|", "2=Z3|", "3=Z4|");

        var tracks = PackReader.Read(_folder);

        // Both ids were taken from the real pack.
        tracks[0].ShouldBe(new PackTrack("SNES Mario Circuit 1", "retro", "RT/0.szs", 4175845101, 1));
        tracks[1].ShouldBe(new PackTrack("SW2 Mario Circuit 1", "retro", "RT/sw2MC1.szs", 943216878, 1));
        tracks[2].Name.ShouldBe("GBA Peach Circuit");
        tracks[2].SortOrder.ShouldBe(2);
        (tracks[5].Name, tracks[5].Category, tracks[5].FileName, tracks[5].SortOrder)
            .ShouldBe(("Moonlit Grounds", "custom", "CT/Z1.szs", 5));
        tracks.Count.ShouldBe(9);
    }

    [Fact]
    public void Read_TrackWithoutFileName_ThrowsNamingTheFile()
    {
        WriteConfig("RT", [["A"], ["B"], ["C"], ["D"]], "0=0|", "1=1|", "2=2|");

        Should.Throw<InvalidDataException>(() => PackReader.Read(_folder)).Message.ShouldContain("ConfigRT.pul");
    }

    [Fact]
    public void Read_CutOffFile_ThrowsNamingTheFile()
    {
        WriteConfig("RT", [["A"], ["B"], ["C"], ["D"]], "0=0|", "1=1|", "2=2|", "3=3|");
        var path = Path.Combine(_folder, "ConfigRT.pul");
        File.WriteAllBytes(path, File.ReadAllBytes(path)[..80]);

        Should.Throw<InvalidDataException>(() => PackReader.Read(_folder)).Message.ShouldContain("ConfigRT.pul");
    }

    // The smallest config the reader accepts. Each track lists its own name first, then its variants' names.
    private void WriteConfig(string prefix, string[][] tracks, params string[] fileLines)
    {
        var cups = new List<byte>([.. "CUPS"u8, .. new byte[8], .. U16(tracks.Length / 4), .. new byte[14]]);
        List<byte> inf = [], dat = [], mid = [];
        var count = 0;
        for (var i = 0; i < tracks.Length; i++)
        {
            cups.AddRange([0, 0, .. U16(tracks[i].Length - 1), .. new byte[4]]);
            for (var v = 0; v < tracks[i].Length; v++, count++)
            {
                inf.AddRange(U32(dat.Count));
                dat.AddRange([.. Encoding.BigEndianUnicode.GetBytes(tracks[i][v]), 0, 0]);
                mid.AddRange(U32(v == 0 ? 0x20000 + i : 0x420000 + (i << 4) + v));
            }
        }

        byte[] blocks =
        [
            .. "INF1"u8, .. U32(16 + inf.Count), .. U16(count), .. U16(4), .. new byte[4], .. inf,
            .. "DAT1"u8, .. U32(8 + dat.Count), .. dat,
            .. "MID1"u8, .. U32(16 + mid.Count), .. U16(count), .. new byte[6], .. mid
        ];
        File.WriteAllBytes(Path.Combine(_folder, $"Config{prefix}.pul"),
        [
            .. "PULS"u8, .. new byte[8], .. U32(0x14), .. U32(0x14 + cups.Count), .. cups,
            .. "MESGbmg1"u8, .. U32(0x20 + blocks.Length), .. U32(3), .. new byte[16], .. blocks,
            .. Encoding.ASCII.GetBytes("FILE\r\n" + string.Join("\r\n", fileLines))
        ]);
    }

    private static byte[] U16(int value)
    {
        var bytes = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, (ushort)value);
        return bytes;
    }

    private static byte[] U32(int value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        return bytes;
    }
}
