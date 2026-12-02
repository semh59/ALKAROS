using ALKAROS.Settings.CashDrawer;
using ALKAROS.Settings.TypedSettings;
using FluentAssertions;
using Xunit;

namespace ALKAROS.Settings.TypedSettings.Tests;

public sealed class CashDrawerSettingsTests
{
    [Theory]
    [InlineData("192.168.1.50:9100", "192.168.1.50", 9100)]
    [InlineData("kasa-yazici.lan:9100", "kasa-yazici.lan", 9100)]
    [InlineData("printer:65535", "printer", 65535)]
    [InlineData("host.docker.internal:9100", "host.docker.internal", 9100)]
    [InlineData("10.255.255.1:9100", "10.255.255.1", 9100)]
    [InlineData("172.16.0.1:9100", "172.16.0.1", 9100)]
    [InlineData("172.31.255.254:9100", "172.31.255.254", 9100)]
    [InlineData("127.0.0.1:9100", "127.0.0.1", 9100)]
    [InlineData("localhost:9100", "localhost", 9100)]
    [InlineData("LOCALHOST:9100", "LOCALHOST", 9100)]
    public void AHostAndPortAreParsed(string address, string host, int port)
    {
        CashDrawerSettings.TryParseAddress(address, out var parsedHost, out var parsedPort).Should().BeTrue();
        (parsedHost, parsedPort).Should().Be((host, port));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("192.168.1.50")]
    [InlineData("192.168.1.50:0")]
    [InlineData("192.168.1.50:65536")]
    [InlineData("192.168.1.50:abc")]
    [InlineData(":9100")]
    [InlineData("kasa yazici:9100")]
    [InlineData("http://192.168.1.50:9100")]
    [InlineData("a:1:2")]
    [InlineData(" 192.168.1.50:9100")]
    [InlineData("192.168.1.50:9100 ")]
    [InlineData("..:9100")]
    [InlineData("-a-:9100")]
    [InlineData("host.:9100")]
    [InlineData("8.8.8.8:9100")]
    [InlineData("193.168.1.1:9100")]
    [InlineData("169.254.169.254:9100")]
    [InlineData("1.2.3.4.5:9100")]
    [InlineData("10.1:9100")]
    [InlineData("010.0.0.1:9100")]
    [InlineData("192.168.010.5:9100")]
    [InlineData("172.15.0.1:9100")]
    [InlineData("172.32.0.1:9100")]
    [InlineData("192.167.0.1:9100")]
    [InlineData("192.169.0.1:9100")]
    [InlineData("9.0.0.1:9100")]
    [InlineData("11.0.0.1:9100")]
    [InlineData("192.168.a.1:9100")]
    [InlineData("0x7f.0.0.1:9100")]
    [InlineData("0x7f000001:9100")]
    [InlineData("a.-b:9100")]
    [InlineData("a-.b:9100")]
    public void ABadAddressIsRefused(string address)
        => CashDrawerSettings.TryParseAddress(address, out _, out _).Should().BeFalse();

    [Fact]
    public void AHostLongerThanTheNameLimitIsRefused()
        => CashDrawerSettings.TryParseAddress(new string('a', 254) + ":9100", out _, out _).Should().BeFalse();

    [Fact]
    public void AHostOfTheNameLimitIsAccepted()
        => CashDrawerSettings.TryParseAddress(new string('a', 253) + ":9100", out _, out _).Should().BeTrue();

    [Theory]
    [InlineData(false, "192.168.1.50:9100")]
    [InlineData(true, "")]
    [InlineData(true, "not-an-address")]
    public void TheDrawerIsInactiveWhenOffOrWhenThereIsNoValidAddress(bool enabled, string address)
        => CashDrawerSettings.ResolveTarget(enabled, address).Should().BeNull();

    [Fact]
    public void TheDrawerIsActiveOnlyWhenOnAndTheAddressIsValid()
        => CashDrawerSettings.ResolveTarget(true, "192.168.1.50:9100").Should().Be(new CashDrawerTarget("192.168.1.50", 9100));

    [Theory]
    [InlineData("")]
    [InlineData("192.168.1.50:9100")]
    public void TheValidatorAcceptsAnEmptyOrWellFormedPrinterAddress(string value)
        => new SettingValidator().Invoking(v => v.ValidateValue(CashDrawerSettings.PrinterAddressKey, value, SettingDataType.Text))
            .Should().NotThrow();

    [Theory]
    [InlineData("192.168.1.50")]
    [InlineData("192.168.1.50:70000")]
    [InlineData("bir iki:9100")]
    public void TheValidatorRefusesAMalformedPrinterAddressInTurkish(string value)
        => new SettingValidator().Invoking(v => v.ValidateValue(CashDrawerSettings.PrinterAddressKey, value, SettingDataType.Text))
            .Should().Throw<SettingValueRangeException>().Which.UserMessage.Should().Contain("adres:port");

    [Fact]
    public void NeitherKeyTripsTheSecretStorageBan()
    {
        var validator = new SettingValidator();
        validator.Invoking(v => v.ValidateKey(CashDrawerSettings.EnabledKey)).Should().NotThrow();
        validator.Invoking(v => v.ValidateKey(CashDrawerSettings.PrinterAddressKey)).Should().NotThrow();
    }
}
