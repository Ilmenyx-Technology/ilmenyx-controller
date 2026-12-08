// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Ilmenyx.Core;
using Ilmenyx.Platform.Linux;
using Xunit;

namespace Ilmenyx.Tests;

public class ControllerNamesTests
{
    private static GamepadInfo Pad(string id, GamepadBus bus) => new(id, "Wireless Controller", 0x054c, 0x09cc, bus, GamepadFamily.PlayStation, "/dev/input/event25");

    [Theory]
    [InlineData("  Controle da sala  ", "Controle da sala")]
    [InlineData("a\tb\nc", "abc")]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public void Clean_trims_and_drops_control_characters(string? input, string? expected) => Assert.Equal(expected, ControllerNames.Clean(input));

    [Fact]
    public void Clean_limits_the_length() => Assert.Equal(ControllerNames.MaxLength, ControllerNames.Clean(new string('x', 200))!.Length);

    [Fact]
    public void Apply_renames_by_the_stable_id_only()
    {
        var names = new Dictionary<string, string> { ["054c:09cc:e8:47:3a:11:22:33"] = "Do sofá", ["x"] = "y" };
        Assert.Equal("Do sofá", ControllerNames.Apply(Pad("054c:09cc:e8:47:3a:11:22:33", GamepadBus.Bluetooth), names).Name);
        Assert.Equal("Wireless Controller", ControllerNames.Apply(Pad("054c:09cc:usb-1/input0", GamepadBus.Usb), names).Name);
        Assert.Equal("Wireless Controller", ControllerNames.Apply(Pad("054c:09cc:e8:47:3a:11:22:33", GamepadBus.Bluetooth), null).Name);
    }

    [Theory]
    [InlineData("E8:47:3A:11:22:33", true)]
    [InlineData("e8:47:3a:11:22:33", true)]
    [InlineData("e8:47:3a:11:22", false)]
    [InlineData("e8:47:3a:11:22:3g", false)]
    [InlineData("e8:47:3a:11:22:33; rm -rf /", false)]
    [InlineData("-e8:47:3a:11:22:3", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Mac_validation_is_strict(string? mac, bool ok) => Assert.Equal(ok, BluetoothPads.IsMac(mac));

    [Fact]
    public void Only_a_bluetooth_pad_with_a_valid_mac_can_be_turned_off()
    {
        Assert.Equal("E8:47:3A:11:22:33", BluetoothPads.MacOf(Pad("054c:09cc:e8:47:3a:11:22:33", GamepadBus.Bluetooth)));
        Assert.Null(BluetoothPads.MacOf(Pad("054c:09cc:e8:47:3a:11:22:33", GamepadBus.Usb)));
        Assert.Null(BluetoothPads.MacOf(Pad("054c:09cc:usb-0000:00:14.0-2/input3", GamepadBus.Bluetooth)));
    }

    [Fact]
    public void The_command_is_bluetoothctl_disconnect_with_the_mac_alone()
    {
        Assert.Equal(["disconnect", "E8:47:3A:11:22:33"], BluetoothPads.DisconnectArguments("e8:47:3a:11:22:33"));
        Assert.Throws<ArgumentException>(() => BluetoothPads.DisconnectArguments("e8:47:3a:11:22:33 --help"));
    }

    [Theory]
    [InlineData(0, "Attempting to disconnect from E8:47:3A:11:22:33\nSuccessful disconnected", true)]
    [InlineData(0, "Attempting to disconnect from E8:47:3A:11:22:33\nFailed to disconnect: org.bluez.Error.NotConnected", false)]
    [InlineData(1, "Successful disconnected", false)]
    public void The_text_decides_because_bluetoothctl_exits_zero_on_failure(int code, string output, bool ok) => Assert.Equal(ok, BluetoothPads.Succeeded(code, output));
}
