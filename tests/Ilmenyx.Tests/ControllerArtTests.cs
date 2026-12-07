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
    [InlineData(GamepadFamily.Xbox, 0x045e, 0x0719, ArtModel.Xbox360)]
    [InlineData(GamepadFamily.Xbox, 0x045e, 0x02a1, ArtModel.Xbox360)]
    [InlineData(GamepadFamily.Xbox, 0x045e, 0x02d1, ArtModel.XboxSeries)]
    [InlineData(GamepadFamily.Xbox, 0x045e, 0x02dd, ArtModel.XboxSeries)]
    [InlineData(GamepadFamily.Xbox, 0x045e, 0x02e3, ArtModel.XboxSeries)]
    [InlineData(GamepadFamily.Xbox, 0x045e, 0x02ea, ArtModel.XboxSeries)]
    [InlineData(GamepadFamily.Xbox, 0x045e, 0x0b00, ArtModel.XboxSeries)]
    [InlineData(GamepadFamily.Xbox, 0x045e, 0x0b12, ArtModel.XboxSeries)]
    [InlineData(GamepadFamily.Xbox, 0x045e, 0x0b13, ArtModel.XboxSeries)]
    [InlineData(GamepadFamily.Xbox, 0x045e, 0x0b20, ArtModel.XboxSeries)]
    [InlineData(GamepadFamily.Xbox, 0x045e, 0x0b22, ArtModel.XboxSeries)]
    [InlineData(GamepadFamily.Xbox, 0x045e, 0x0b0a, ArtModel.Xbox360)]
    [InlineData(GamepadFamily.Xbox, 0x20d6, 0x0b12, ArtModel.Xbox360)]
    [InlineData(GamepadFamily.Nintendo, 0x057e, 0x2009, ArtModel.ProController)]
    [InlineData(GamepadFamily.Nintendo, 0x057e, 0x2069, ArtModel.ProController2)]
    [InlineData(GamepadFamily.Nintendo, 0x057e, 0x2007, ArtModel.Generic)]
    [InlineData(GamepadFamily.Nintendo, 0x1234, 0x2009, ArtModel.Generic)]
    [InlineData(GamepadFamily.Generic, 0x0000, 0x0000, ArtModel.Generic)]
    public void ArtFor_picks_the_silhouette_by_family_and_ids(GamepadFamily f, int vid, int pid, ArtModel expected) => Assert.Equal(expected, GamepadView.ArtFor(Pad(f, vid, pid)));

    [Theory]
    [InlineData(ArtModel.Xbox360)]
    [InlineData(ArtModel.XboxSeries)]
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
    public void Xbox_Series_art_keeps_its_own_palette_fills_triggers_from_the_bottom_and_leaves_Share_unmapped()
    {
        var art = ControllerArt.For(ArtModel.XboxSeries)!;
        Assert.All(art.Shapes, s => Assert.True(s.Style is not null, "Series art keeps its own palette"));
        Assert.Equal(["L2", "R2"], art.Shapes.Where(s => s.Kind == ArtKind.Trigger).Select(s => s.Part).Order());
        Assert.All(art.Shapes.Where(s => s.Kind == ArtKind.Trigger), s => Assert.NotNull(s.Style!.Lit));
        Assert.Equal(4, art.Shapes.Count(s => s.Style!.LitStroke is not null && s.Part is "South" or "East" or "West" or "North")); // the letters light by stroke
        Assert.Equal(2, art.Shapes.Count(s => s.Clip is not null)); // bumper separators, clipped to the bumpers
        Assert.Equal(["DPadDown", "DPadLeft", "DPadRight", "DPadUp"], art.Shapes.Where(s => s.Part.StartsWith("DPad")).Select(s => s.Part).Order()); // each direction by itself, the centre never lights
        Assert.DoesNotContain(art.Shapes, s => s.Part is "Share" or "Capture"); // KEY_RECORD is not read yet
        Assert.Null(art.Labels);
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

    /// <summary>The real DS4 path (hid-playstation/hid-sony): the d-pad is ABS_HAT0X/Y, not keys. Events -> accumulator -> lit parts -> parts the art exposes.</summary>
    [Theory]
    [InlineData(ArtModel.DualShock4)]
    [InlineData(ArtModel.DualSense)]
    public void Hat_events_light_the_matching_dpad_part_of_the_art(ArtModel m)
    {
        var hat = new Dictionary<int, Ilmenyx.Platform.Linux.AbsRange> { [0] = new(128, 0, 255, 0), [1] = new(128, 0, 255, 0), [0x10] = new(0, -1, 1, 0), [0x11] = new(0, -1, 1, 0) };
        var art = ControllerArt.For(m)!;
        foreach (var (code, value, part) in new[] { (0x10, -1, "DPadLeft"), (0x10, 1, "DPadRight"), (0x11, -1, "DPadUp"), (0x11, 1, "DPadDown") })
        {
            var acc = new Ilmenyx.Platform.Linux.GamepadAccumulator(hat);
            acc.Apply(new(3, (ushort)code, value)); acc.Apply(new(0, 0, 0));
            var lit = GamepadView.Lit(acc.Snapshot());
            Assert.Contains(part, lit);
            Assert.Single(lit.Intersect(new[] { "DPadUp", "DPadDown", "DPadLeft", "DPadRight" }));
            Assert.Contains(art.Shapes, s => s.Kind == ArtKind.Part && s.Part == part); // the shape that fills when lit
            acc.Apply(new(3, (ushort)code, 0)); Assert.DoesNotContain(part, GamepadView.Lit(acc.Snapshot()));
        }
        // Diagonal and a hat that was already held when the reader started (EVIOCGABS value).
        var d = new Ilmenyx.Platform.Linux.GamepadAccumulator(hat); d.Apply(new(3, 0x10, 1)); d.Apply(new(3, 0x11, -1));
        Assert.True(GamepadView.Lit(d.Snapshot()).IsSupersetOf(["DPadRight", "DPadUp"]));
        var held = new Ilmenyx.Platform.Linux.GamepadAccumulator(new Dictionary<int, Ilmenyx.Platform.Linux.AbsRange>(hat) { [0x11] = new(1, -1, 1, 0) });
        Assert.Contains("DPadDown", GamepadView.Lit(held.Snapshot()));
    }

    [Theory]
    [InlineData(ArtModel.DualShock4, 0.56)]
    [InlineData(ArtModel.DualSense, 0.85)]
    [InlineData(ArtModel.Xbox360, 1)]
    public void Stick_caps_have_room_to_travel(ArtModel m, double scale)
    {
        Assert.Equal(scale, ControllerArt.CapScale(m));
        if (m == ArtModel.DualShock4) Assert.True(ControllerArt.For(m)!.Travel >= 12);
    }
}
