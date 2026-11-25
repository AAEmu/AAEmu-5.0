using AAEmu.Commons.Utils.AAPak;
using AAEmu.Game.IO;
using Xunit;

namespace AAEmu.UnitTests.Geometry;

public class ClientPakStreamTests
{
    [Fact]
    public void DisposingClonesReleasesTheirHandlesAndLeavesSharedArchiveReadable()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.pak");
        var source = new ClientSource { SourceType = ClientSourceType.GamePak, PathName = path };
        try
        {
            var write = new AAPak(path, createAsNewPak: true);
            try
            {
                using var payload = new MemoryStream([9, 8, 7]);
                Assert.True(write.AddFileFromStream("game/test.bin", payload, DateTime.UtcNow, DateTime.UtcNow, false, out _));
                write.SaveHeader();
            }
            finally { write.ClosePak(); }

            Assert.True(source.Open());
            Assert.True(source.FileExists(Path.Combine("game", "test.bin")));
            Assert.False(source.FileExists("game/TEST.bin"));
            using (var first = source.GetFileStream("game/test.bin"))
            using (var second = source.GetFileStream("game/test.bin"))
            {
                Assert.Equal(9, first.ReadByte());
                Assert.Equal(8, first.ReadByte());
                Assert.Equal(9, second.ReadByte());
            }
            using (var borrowed = source.GamePak.ExportFileAsStream("game/test.bin"))
                Assert.Equal(9, borrowed.ReadByte());
            using (var nextBorrowed = source.GamePak.ExportFileAsStream("game/test.bin"))
                Assert.Equal(9, nextBorrowed.ReadByte());
            source.Close();
            using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.True(exclusive.Length > 0);
        }
        finally
        {
            source.Close();
            File.Delete(path);
        }
    }
}
