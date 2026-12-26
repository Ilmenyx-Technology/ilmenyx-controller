// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Ilmenyx.Core;
using Ilmenyx.Platform.Windows;
using Xunit;

namespace Ilmenyx.Tests;

public sealed class WindowsHardwareTests
{
    private static readonly WinGpu Iris = new("Intel(R) Iris(R) Xe Graphics", 0x8086, 0x9A49, 128UL << 20, false);
    private static readonly WinGpu Rtx = new("NVIDIA GeForce RTX 3060 Laptop GPU", 0x10DE, 0x2520, 6UL << 30, false);
    private static readonly WinGpu Basic = new("Microsoft Basic Render Driver", 0x1414, 0x8C, 0, true);

    private static LocalPc Pc(params WinGpu[] gpus) => WindowsHardware.Compose(" 11th Gen Intel(R) Core(TM) i5-1135G7 @ 2.40GHz ", gpus, 16L << 30, 100L << 30, "home", true, "Windows 10 (22H2)");

    [Fact]
    public void DedicatedAdapterWinsAndSoftwareOnesAreIgnored()
    {
        var pc = Pc(Basic, Iris, Rtx);
        Assert.Equal((Rtx.Name, 6UL << 30, false, "10de:2520"), (pc.GpuName, pc.GpuVramBytes, pc.GpuIntegrated, pc.GpuPciId));
        Assert.Equal("", Pc(Basic).GpuName);
        Assert.Null(Pc().GpuPciId);
    }

    [Fact]
    public void IntegratedAdapterReportsNoVramAndIsRated()
    {
        var pc = Pc(Iris);
        Assert.True(pc.GpuIntegrated); Assert.Equal(0UL, pc.GpuVramBytes);
        Assert.Equal("11th Gen Intel(R) Core(TM) i5-1135G7 @ 2.40GHz", pc.CpuName);
        Assert.NotNull(GpuIndexer.Rate(pc.GpuName, pc.GpuPciId));
    }

    [Theory]
    [InlineData(0x8086, "Intel(R) UHD Graphics 630", true)] [InlineData(0x8086, "Intel(R) Arc(TM) Graphics", true)] [InlineData(0x8086, "Intel(R) Arc(TM) A770 Graphics", false)]
    [InlineData(0x1002, "AMD Radeon(TM) Graphics", true)] [InlineData(0x1002, "AMD Radeon 780M Graphics", true)] [InlineData(0x1002, "AMD Radeon(TM) Vega 8 Graphics", true)]
    [InlineData(0x1002, "AMD Radeon RX 6600M", false)] [InlineData(0x1002, "AMD Radeon RX 7800 XT", false)] [InlineData(0x10DE, "NVIDIA GeForce MX450", false)]
    public void IntegratedByName(int vendor, string name, bool integrated) => Assert.Equal(integrated, WindowsHardware.IsIntegrated((uint)vendor, name));

    [Fact]
    public void WindowsElevenByBuildAndComparisonShowsWindows()
    {
        Assert.Equal("Windows 10 (22H2)", WindowsHardware.SystemName(19045, "22H2"));
        Assert.Equal("Windows 11", WindowsHardware.SystemName(22631, null));
        var min = GameRequirementsParser.Parse("<ul><li><strong>OS:</strong> Windows 10 64-bit</li><li><strong>DirectX:</strong> Version 12</li></ul>");
        var items = CanRunCompare.Compare(min, GameRequirementsParser.Parse(""), Pc(Iris)).Items;
        Assert.Equal("Windows 10 (22H2)", items.Single(i => i.Key == "os").Local);
        foreach (var i in items.Where(i => i.Key is "os" or "api")) Assert.DoesNotContain("Linux", i.Note + i.Local, StringComparison.Ordinal);
    }
}
