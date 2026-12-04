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
    [InlineData(GamepadFamily.Nintendo, 0x057e, 0x2009, ArtModel.ProController)]
    [InlineData(GamepadFamily.Nintendo, 0x057e, 0x2069, ArtModel.ProController2)]
    [InlineData(GamepadFamily.Nintendo, 0x057e, 0x2007, ArtModel.Generic)]
    [InlineData(GamepadFamily.Nintendo, 0x1234, 0x2009, ArtModel.Generic)]
    [InlineData(GamepadFamily.Generic, 0x0000, 0x0000, ArtModel.Generic)]
    public void ArtFor_picks_the_silhouette_by_family_and_ids(GamepadFamily f, int vid, int pid, ArtModel expected) => Assert.Equal(expected, GamepadView.ArtFor(Pad(f, vid, pid)));

    [Theory]
    [InlineData(ArtModel.Xbox360)]
    [InlineData(ArtModel.DualShock4)]
    [InlineData(ArtModel.DualSense)]
    [InlineData(ArtModel.ProController)]
    [InlineData(ArtModel.ProController2)]
    public void Every_silhouette_exposes_all_required_parts_and_valid_geometry(ArtModel m)
    {
        var art = ControllerArt.For(m)!;
        Assert.Empty(GamepadView.RequiredParts.Except(art.Parts));
        Assert.All(art.Shapes.Where(s => s.Kind is ArtKind.Part or ArtKind.Well or ArtKind.Trigger or ArtKind.Cap or ArtKind.Glyphline or ArtKind.Glyphfill), s => Assert.NotEmpty(s.Part));
        Assert.All(art.Shapes, s => Assert.True(s.Matrix is null || s.Matrix.Length == 6, art.Name));
        Assert.True(art.Width > 0 && art.Height > 0 && art.Travel > 0);
        // Path data: only SVG path commands and numbers (Geometry.Parse itself needs a render platform, which unit tests do not start; the smoke test parses every shape).
        Assert.All(art.Shapes, s => Assert.Matches(@"^[FMmLlHhVvCcSsQqTtAaZz0-9eE+\-., ]+$", s.Data));
    }

    [Fact]
    public void Pro_controller_paddles_exist_in_the_art_but_show_only_for_the_Switch_2_pad()
    {
        var art = ControllerArt.For(ArtModel.ProController)!;
        Assert.Same(art, ControllerArt.For(ArtModel.ProController2));
        Assert.Equal(2, art.Shapes.Count(s => s.Group == "paddles" && s.Style is not null && s.Style.Lit is null) / 2); // GL and GR, two shapes each, never lit
        Assert.False(ControllerArt.ShowsPaddles(ArtModel.ProController));
        Assert.True(ControllerArt.ShowsPaddles(ArtModel.ProController2));
        Assert.All(art.Shapes, s => Assert.True(s.Style is not null && s.Kind is ArtKind.Colored or ArtKind.Cap, "Pro art keeps its own palette"));
        // Digital ZL/ZR light as L2/R2; face buttons are all lit; the separator outline of the triggers has no fill and is never lit.
        Assert.Equal(["L2", "R2"], art.Shapes.Where(s => s.Part is "L2" or "R2").Select(s => s.Part).Distinct().Order());
        Assert.Contains(art.Shapes, s => s.Style is { Fill: null, Stroke: not null, Lit: null } && s.Group is null);
    }

    [Fact]
    public void Xbox_art_has_the_four_letters_by_position()
    {
        var l = ControllerArt.For(ArtModel.Xbox360)!.Labels!;
        Assert.Equal([("South", "A"), ("East", "B"), ("West", "X"), ("North", "Y")], l.Select(x => (x.Part, x.Text)).ToArray());
        Assert.True(l.First(x => x.Part == "South").Y > l.First(x => x.Part == "North").Y && l.First(x => x.Part == "East").X > l.First(x => x.Part == "West").X);
    }

    [Fact]
    public void Generic_has_no_silhouette() => Assert.Null(ControllerArt.For(ArtModel.Generic));
}
