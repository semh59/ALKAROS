namespace ALKAROS.Kitchen.PrintQueue.Tests;

using System.Net;
using System.Net.Sockets;
using System.Text;
using ALKAROS.Kitchen.PhysicalPrintRecovery;
using FluentAssertions;
using Xunit;

/// <summary>
/// V1-RMD-1227: control bytes must not reach the printer through the stored payload or the reprint banner. The tests
/// send through the real transport to a local TCP listener standing in for the printer.
/// </summary>
public sealed class PrinterControlCharacterPathTests
{
    private static readonly Func<string, CancellationToken, Task<IPAddress>> LoopbackTarget = (_, _) => Task.FromResult(IPAddress.Loopback);
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AStoredPayloadWithEscapeAndCutBytesReachesThePrinterAsPlainText()
    {
        var stored = "MUTFAK\r\nNOT: \u001Bp\u001DV\r\n";

        var received = await SendThroughTransportAsync(stored);

        var expected = new List<byte>();
        expected.AddRange(EscPosTicketFormatter.InitializePrinter);
        expected.AddRange(new byte[] { 0x1B, 0x74, 13 });
        expected.AddRange(Encoding.ASCII.GetBytes("MUTFAK\r\nNOT: pV\r\n"));
        expected.AddRange(EscPosTicketFormatter.CutPaperWithFeed);
        expected.AddRange(new byte[] { 0x10, 0x04, 0x01 });
        received.Should().Equal(expected);
    }

    [Fact]
    public async Task AReprintReasonWithLineBreaksAndEscapeCannotForgeBannerLinesOrOpenTheDrawer()
    {
        var delivery = PhysicalPrintDelivery
            .CreateInFlight(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "MUTFAK\r\nSIPARIS\r\n")
            .MarkUnknown("crash", Now)
            .ApproveReprint("operator-1", "gerek\r\nONAYLAYAN: sahte\u001Bp", Now);

        var text = Encoding.ASCII.GetString(await SendThroughTransportAsync(delivery.ReprintPayload!));

        text.Count(c => c == '\u001B').Should().Be(2, "only the printer init and code page commands may carry ESC");
        text.Should().Contain("NEDEN: gerek ONAYLAYAN: sahtep\r\n");
        text.Split("\r\n").Count(line => line.StartsWith("ONAYLAYAN:", StringComparison.Ordinal)).Should().Be(1);
    }

    private static async Task<byte[]> SendThroughTransportAsync(string payload)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var printer = AcceptAndReadAllAsync(listener);

        await new TcpEscPosPrinterTransport(PrinterProfile.Epson, LoopbackTarget)
            .SendAsync("printer.test", port, payload);

        return await printer;
    }

    private static async Task<byte[]> AcceptAndReadAllAsync(TcpListener listener)
    {
        using var accepted = await listener.AcceptTcpClientAsync();
        await using var stream = accepted.GetStream();
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        return buffer.ToArray();
    }
}
