// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Avalonia.Media;
using Ilmenyx.Core;
using Ilmenyx.Desktop;
using Xunit;

namespace Ilmenyx.Tests;

public class ControllerArtTests
{
    private static GamepadInfo Pad(GamepadFamily f, int vid, int pid) => new("id", "n", vid, pid, GamepadBus.Usb, f, "/dev/input/event0");

    [Theory]
    [InlineData(GamepadFamily.PlayStation, 0x054c, 0x0ce6, ArtModel.DualSense)]
    [InlineData(GamepadFamily.PlayStation, 0x054c, 0x0df2, ArtModel.DualSense)]
    [InlineData(GamepadFamily.PlayStation, 0x054c, 0x05c4, ArtModel.DualShock4)]
    [InlineData(GamepadFamily.PlayStation, 0x054c, 0x09cc, ArtModel.DualShock4)]
    [InlineData(GamepadFamily.PlayStation, 0x054c, 0x0ba0, ArtModel.DualShock4)]
    [InlineData(GamepadFamily.PlayStation, 0x1234, 0x0ce6, ArtModel.DualShock4)]
    [InlineData(GamepadFamily.Xbox, 0x045e, 0x028e, ArtModel.Xbox360)]
    [InlineData(GamepadFamily.Nintendo, 0x057e, 0x2009, ArtModel.Generic)]
    [InlineData(GamepadFamily.Generic, 0x0000, 0x0000, ArtModel.Generic)]
    public void ArtFor_picks_the_silhouette_by_family_and_ids(GamepadFamily f, int vid, int pid, ArtModel expected) => Assert.Equal(expected, GamepadView.ArtFor(Pad(f, vid, pid)));

    [Theory]
    [InlineData(ArtModel.Xbox360)]
    [InlineData(ArtModel.DualShock4)]
    [InlineData(ArtModel.DualSense)]
    public void Every_silhouette_exposes_all_required_parts_and_valid_geometry(ArtModel m)
    {
        var art = ControllerArt.For(m)!;
        Assert.Empty(GamepadView.RequiredParts.Except(art.Parts));
        Assert.All(art.Shapes.Where(s => s.Kind is ArtKind.Part or ArtKind.Well or ArtKind.Trigger or ArtKind.Cap or ArtKind.Glyphline or ArtKind.Glyphfill), s => Assert.NotEmpty(s.Part));
        Assert.All(art.Shapes, s => Assert.True(s.Matrix is null || s.Matrix.Length == 6, art.Name));
        Assert.True(art.Width > 0 && art.Height > 0 && art.Travel > 0);
        // Path data: only SVG path commands and numbers (Geometry.Parse itself needs a render platform, which unit tests do not start; the smoke test parses every shape).
        Assert.All(art.Shapes, s => Assert.Matches(@"^[MmLlHhVvCcSsQqTtAaZz0-9eE+\-., ]+$", s.Data));
    }

    [Fact]
    public void Generic_has_no_silhouette() => Assert.Null(ControllerArt.For(ArtModel.Generic));
}
