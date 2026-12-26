using System.Buffers.Binary;
using ClipManager.Core.Feedback;

namespace ClipManager.Core.Tests;

public class PcHardwareTests
{
    [Theory]
    [InlineData("AMD Ryzen 7 7800X3D 8-Core Processor           ", "AMD Ryzen 7 7800X3D")]
    [InlineData("Intel(R) Core(TM) i7-9700K CPU @ 3.60GHz", "Intel Core i7-9700K")]
    [InlineData("13th Gen Intel(R) Core(TM) i5-13600K", "13th Gen Intel Core i5-13600K")]
    [InlineData("AMD Ryzen 7 5700G with Radeon Graphics", "AMD Ryzen 7 5700G")]
    [InlineData("AMD Ryzen Threadripper 1950X 16-Core Processor", "AMD Ryzen Threadripper 1950X")]
    [InlineData("  ", null)]
    [InlineData(null, null)]
    public void CpuName_IsShort(string? name, string? expected) => Assert.Equal(expected, PcHardware.CpuName(name));

    [Fact]
    public void ReadModules_AddsSizesAndTakesConfiguredSpeed()
    {
        var modules = PcHardware.ReadModules(Table(Other(), Module(16384, 0x22, 4800, 6000), Module(0, 2, 0, 0), Module(16384, 0x22, 4800, 6000)));
        Assert.Equal(new MemoryModules(32768, "DDR5", 6000), modules);
        Assert.Equal("32 GB RAM (DDR5, 6000 MHz)", PcHardware.MemoryText(modules, 0));
    }

    [Fact]
    public void ReadModules_SlowestCounts_AndMaximumWhenNothingConfigured() =>
        Assert.Equal(new MemoryModules(24576, "DDR4", 2666), PcHardware.ReadModules(Table(Module(16384, 0x1A, 3200, 0), Module(8192, 0x1A, 2666, 0))));

    [Fact]
    public void ReadModules_BigModuleUsesExtendedSize()
    {
        var module = Module(0x7FFF, 0x22, 5600, 5600);
        BinaryPrimitives.WriteUInt32LittleEndian(module.AsSpan(0x1C), 65536);
        Assert.Equal(65536, PcHardware.ReadModules(Table(module))!.Megabytes);
    }

    [Fact]
    public void ReadModules_BrokenOrEmptyTable_IsNull()
    {
        Assert.Null(PcHardware.ReadModules([]));
        Assert.Null(PcHardware.ReadModules(new byte[50]));
        Assert.Null(PcHardware.ReadModules(Table(Other())));
        var whole = Table(Module(16384, 0x22, 6000, 6000));
        for (var length = 0; length < whole.Length; length++)
        {
            _ = PcHardware.ReadModules(whole.AsSpan(0, length));
        }
    }

    [Theory]
    [InlineData(32768, "32 GB RAM")]
    [InlineData(32700, "32 GB RAM")]
    [InlineData(0, null)]
    public void MemoryText_WithoutBiosData_ShowsSizeOnly(long megabytes, string? expected) =>
        Assert.Equal(expected, PcHardware.MemoryText(null, megabytes));

    private static byte[] Table(params byte[][] entries) =>
        [.. new byte[8], .. entries.SelectMany(e => e.Concat("Text\0\0"u8.ToArray())), 127, 4, 0, 0, 0, 0];

    private static byte[] Other() => [1, 6, 0, 0, 9, 9];

    private static byte[] Module(ushort size, byte type, ushort speed, ushort configured)
    {
        var entry = new byte[0x28];
        (entry[0], entry[1], entry[0x12]) = (17, 0x28, type);
        BinaryPrimitives.WriteUInt16LittleEndian(entry.AsSpan(0x0C), size);
        BinaryPrimitives.WriteUInt16LittleEndian(entry.AsSpan(0x15), speed);
        BinaryPrimitives.WriteUInt16LittleEndian(entry.AsSpan(0x20), configured);
        return entry;
    }
}
