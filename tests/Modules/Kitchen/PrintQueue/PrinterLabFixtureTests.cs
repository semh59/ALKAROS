namespace ALKAROS.Kitchen.PrintQueue.Tests;

using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using ALKAROS.Kitchen.TicketLifecycle;
using FluentAssertions;
using Xunit;

/// <summary>
/// V1-RMD-1212: pins the product's raw ESC/POS bytes to tools/printer-lab/escpos-fixtures.json, the reference that the
/// printer simulator and printer-check decode and send. The fixture is hex text, so line-ending conversion cannot change it.
/// </summary>
public sealed class PrinterLabFixtureTests
{
    private static readonly JsonElement Fixtures = LoadFixtures();
    private static readonly DateTimeOffset PrintTimestamp = new(2026, 12, 2, 10, 30, 0, TimeSpan.FromHours(3));

    [Fact]
    public void ProductControlBytesEqualTheFixture()
    {
        Hex(EscPosTicketFormatter.InitializePrinter).Should().Be(FixtureHex("init"));
        Hex(EscPosEncoding.SelectTable(PrinterProfile.Epson)).Should().Be(FixtureHex("tableEpson857"));
        Hex(EscPosTicketFormatter.CutPaperWithFeed).Should().Be(FixtureHex("cut"));
        Hex(EscPosCashDrawer.PulseBytes.ToArray()).Should().Be(FixtureHex("drawerPulse"));
    }

    [Fact]
    public void TurkishLettersEncodeToTheCodePage857BytesOfTheFixture()
    {
        var text = Fixtures.GetProperty("turkishText").GetString()!;

        Hex(EscPosEncoding.Encode(text, PrinterProfile.Epson)).Should().Be(FixtureHex("turkishTextCp857Hex"));
    }

    [Fact]
    public void TheLiraSignIsWrittenAsTLOnTheCodePageAndOnTheAsciiProfile()
    {
        var lira = Fixtures.GetProperty("lira").GetProperty("text").GetString()!;

        Hex(EscPosEncoding.Encode(lira, PrinterProfile.Epson)).Should().Be(Fixtures.GetProperty("lira").GetProperty("cp857Hex").GetString());
        Hex(EscPosEncoding.Encode(lira, PrinterProfile.Ascii)).Should().Be("544c");
        Hex(EscPosEncoding.Encode("€", PrinterProfile.Epson)).Should().Be("3f");
    }

    [Fact]
    public void TheAsciiProfileFoldsTheTwelveTurkishLetters()
        => Encoding.ASCII.GetString(EscPosEncoding.Encode("ÇĞİÖŞÜ çğıöşü", PrinterProfile.Ascii)).Should().Be("CGIOSU cgiosu");

    [Fact]
    public void TheTicketBytesEqualTheFixture()
    {
        var bytes = EscPosTicketFormatter.FormatToEscPosBytes(SampleTicket(), "T-05", "ORD-9", PrintTimestamp, PrinterProfile.Epson);

        WithoutCarriageReturns(bytes).Should().Equal(WithoutCarriageReturns(Convert.FromHexString(TicketFixtureHex())));
    }

    [Fact]
    public async Task TheTransportSendsTheTicketFixtureFollowedByThePrinterStatusQuery()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var received = AcceptAndReadAllAsync(listener);

        var text = EscPosTicketFormatter.FormatToPrintableText(SampleTicket(), "T-05", "ORD-9", PrintTimestamp);
        await new TcpEscPosPrinterTransport().SendAsync(IPAddress.Loopback.ToString(), port, text, PrinterProfile.Epson);

        var expected = Convert.FromHexString(TicketFixtureHex()).Concat(new byte[] { 0x10, 0x04, 0x01 });
        WithoutCarriageReturns(await received).Should().Equal(WithoutCarriageReturns(expected.ToArray()));
    }

    private static KitchenTicket SampleTicket()
    {
        var kebab = new KitchenTicketItem(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Çiğ köfte", 2, notes: "Az acılı");
        var ayran = new KitchenTicketItem(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Ayran", 2);
        return new KitchenTicket(Guid.NewGuid(), Guid.NewGuid(), "KT-42", "Station-Ocakbasi", [kebab, ayran], status: KitchenTicketState.Accepted);
    }

    // Windows writes CRLF line ends (AppendLine), Linux LF. The printer and the simulator both ignore CR, so it is left out.
    private static byte[] WithoutCarriageReturns(byte[] bytes) => bytes.Where(b => b != 0x0D).ToArray();

    private static string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();

    private static string FixtureHex(string name) => Fixtures.GetProperty(name).GetString()!;

    private static string TicketFixtureHex() => Fixtures.GetProperty("ticket").GetProperty("escPosHex").GetString()!;

    private static JsonElement LoadFixtures()
    {
        var directory = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(directory, "tools", "printer-lab", "escpos-fixtures.json")))
        {
            directory = Path.GetDirectoryName(directory) ?? throw new InvalidOperationException("escpos-fixtures.json not found above the test output.");
        }

        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "tools", "printer-lab", "escpos-fixtures.json")));
        return document.RootElement.Clone();
    }

    private static async Task<byte[]> AcceptAndReadAllAsync(TcpListener listener)
    {
        using var client = await listener.AcceptTcpClientAsync();
        using var buffer = new MemoryStream();
        await client.GetStream().CopyToAsync(buffer);
        return buffer.ToArray();
    }
}
