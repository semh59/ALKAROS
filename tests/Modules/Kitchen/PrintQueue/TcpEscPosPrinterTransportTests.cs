namespace ALKAROS.Kitchen.PrintQueue.Tests;

using System.Net;
using System.Net.Sockets;
using System.Text;
using FluentAssertions;
using Xunit;

/// <summary>
/// V1-RMD-130: exercises the real network transport against a local TCP
/// listener standing in for a physical printer — no hardware needed, but
/// the socket-level behavior (connect, write, timeout, reset) is real.
/// </summary>
public sealed class TcpEscPosPrinterTransportTests
{
    [Fact]
    public async Task SendAsyncDeliversTheEscPosWrappedPayloadToTheListener()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var acceptTask = AcceptAndReadAllAsync(listener);

        var transport = new TcpEscPosPrinterTransport(EscPosEncoding.FromEnvironment(), LoopbackTarget);
        await transport.SendAsync("printer.test", port, "MUTFAK SIPARIS FISI\r\n");

        var received = await acceptTask;
        var expected = new List<byte>();
        expected.AddRange(EscPosTicketFormatter.InitializePrinter);
        expected.AddRange(new byte[] { 0x1B, 0x74, 13 });
        expected.AddRange(Encoding.ASCII.GetBytes("MUTFAK SIPARIS FISI\r\n"));
        expected.AddRange(EscPosTicketFormatter.CutPaperWithFeed);
        expected.AddRange(new byte[] { 0x10, 0x04, 0x01 }); // the status question; a silent printer is not an error

        received.Should().Equal(expected);
    }

    [Fact]
    public async Task SendAsyncThrowsPrinterUnreachableWhenNothingIsListening()
    {
        // A loopback port nothing is listening on refuses the connection
        // immediately — no bytes were ever sent, so this must be classified
        // as safe to retry.
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var unusedPort = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        var transport = new TcpEscPosPrinterTransport(EscPosEncoding.FromEnvironment(), LoopbackTarget);
        var act = () => transport.SendAsync("printer.test", unusedPort, "payload");

        await act.Should().ThrowAsync<PrinterUnreachableException>();
    }

    [Fact]
    public async Task TheDefaultTransportDeliversToALoopbackLiteralTheAdministratorTyped()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var acceptTask = AcceptAndReadAllAsync(listener);

        await new TcpEscPosPrinterTransport().SendAsync(IPAddress.Loopback.ToString(), port, "payload");

        (await acceptTask).Should().NotBeEmpty();
    }

    [Theory]
    [InlineData("printer.localtest.me", "127.0.0.1")]
    [InlineData("printer.example.com", "8.8.8.8")]
    [InlineData("printer.example.com", "169.254.10.1")]
    [InlineData("printer.example.com", "fd00::1")]
    public async Task AHostResolvingOutsideThePrivateIPv4RangesIsRefused(string host, string address)
    {
        var act = () => PrinterEndpointGuard.ResolvePrivateAsync(host, CancellationToken.None, Resolving(address));

        await act.Should().ThrowAsync<PrinterUnreachableException>();
    }

    [Fact]
    public async Task AMixedAnswerIsRefusedWhenAnyAddressIsPublic()
    {
        var act = () => PrinterEndpointGuard.ResolvePrivateAsync("printer.example.com", CancellationToken.None, Resolving("192.168.1.5", "8.8.8.8"));

        await act.Should().ThrowAsync<PrinterUnreachableException>();
    }

    [Fact]
    public async Task AnEmptyAnswerIsRefused()
    {
        var act = () => PrinterEndpointGuard.ResolvePrivateAsync("printer.example.com", CancellationToken.None, Resolving());

        await act.Should().ThrowAsync<PrinterUnreachableException>();
    }

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("169.254.10.1")]
    public async Task APublicOrLinkLocalIpLiteralIsRefusedWithoutAnyResolution(string address)
    {
        var resolutions = 0;
        Func<string, CancellationToken, Task<IPAddress[]>> resolve = (_, _) =>
        {
            resolutions++;
            return Task.FromResult(Array.Empty<IPAddress>());
        };

        var act = () => PrinterEndpointGuard.ResolvePrivateAsync(address, CancellationToken.None, resolve);

        await act.Should().ThrowAsync<PrinterUnreachableException>();
        resolutions.Should().Be(0);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("127.8.9.10")]
    [InlineData("::1")]
    [InlineData("localhost")]
    public async Task ALoopbackLiteralOrLocalhostIsAcceptedWithoutResolution(string host)
    {
        var resolutions = 0;
        Func<string, CancellationToken, Task<IPAddress[]>> resolve = (_, _) =>
        {
            resolutions++;
            return Task.FromResult(Array.Empty<IPAddress>());
        };

        var target = await PrinterEndpointGuard.ResolvePrivateAsync(host, CancellationToken.None, resolve);

        IPAddress.IsLoopback(target).Should().BeTrue();
        resolutions.Should().Be(0);
    }

    [Theory]
    [InlineData("192.168.1.50")]
    [InlineData("10.0.0.7")]
    [InlineData("172.20.1.9")]
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.254")]
    [InlineData("192.168.0.0")]
    [InlineData("192.168.255.255")]
    public async Task APrivateIpLiteralIsAccepted(string address)
        => (await PrinterEndpointGuard.ResolvePrivateAsync(address, CancellationToken.None)).ToString().Should().Be(address);

    [Theory]
    [InlineData("172.15.255.255")]
    [InlineData("172.32.0.1")]
    [InlineData("192.169.1.1")]
    [InlineData("11.0.0.1")]
    public async Task AnIpLiteralJustOutsideAPrivateRangeIsRefused(string address)
    {
        var act = () => PrinterEndpointGuard.ResolvePrivateAsync(address, CancellationToken.None);

        await act.Should().ThrowAsync<PrinterUnreachableException>();
    }

    [Fact]
    public async Task AResolverArgumentErrorBecomesPrinterUnreachable()
    {
        Func<string, CancellationToken, Task<IPAddress>> invalid = (_, _) => throw new ArgumentException("name too long");

        var act = () => new TcpEscPosPrinterTransport(EscPosEncoding.FromEnvironment(), invalid).SendAsync("printer.test", 9100, "payload");

        await act.Should().ThrowAsync<PrinterUnreachableException>();
    }

    [Fact]
    public async Task TheDefaultTransportRefusesAPublicAddressWithoutConnecting()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var act = () => new TcpEscPosPrinterTransport().SendAsync("8.8.8.8", port, "payload");

        await act.Should().ThrowAsync<PrinterUnreachableException>();
        listener.Pending().Should().BeFalse("a refused address must never be connected");
    }

    [Fact]
    public async Task AHostNameResolvingToThePrivateDockerHostIsAccepted()
        => (await PrinterEndpointGuard.ResolvePrivateAsync("host.docker.internal", CancellationToken.None, Resolving("192.168.65.254")))
            .ToString().Should().Be("192.168.65.254");

    [Fact]
    public async Task TheHostIsResolvedOnceAndTheCheckedAddressIsTheOneReturned()
    {
        var resolutions = 0;
        Func<string, CancellationToken, Task<IPAddress[]>> resolve = (_, _) =>
        {
            resolutions++;
            return Task.FromResult(new[] { IPAddress.Parse("192.168.1.5") });
        };

        var target = await PrinterEndpointGuard.ResolvePrivateAsync("printer.example.com", CancellationToken.None, resolve);

        resolutions.Should().Be(1);
        target.ToString().Should().Be("192.168.1.5");
    }

    private static Func<string, CancellationToken, Task<IPAddress[]>> Resolving(params string[] addresses)
        => (_, _) => Task.FromResult(addresses.Select(IPAddress.Parse).ToArray());

    /// <summary>Test seam: the guard refuses loopback by design, so socket tests bypass it here; the guard has its own tests.</summary>
    private static readonly Func<string, CancellationToken, Task<IPAddress>> LoopbackTarget = (_, _) => Task.FromResult(IPAddress.Loopback);

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task SendAsyncThrowsPrinterUnreachableForAMissingIpAddress(string ipAddress)
    {
        var transport = new TcpEscPosPrinterTransport();
        var act = () => transport.SendAsync(ipAddress, 9100, "payload");

        await act.Should().ThrowAsync<PrinterUnreachableException>();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(70000)]
    public async Task SendAsyncThrowsPrinterUnreachableForAnInvalidPort(int port)
    {
        var transport = new TcpEscPosPrinterTransport();
        var act = () => transport.SendAsync("127.0.0.1", port, "payload");

        await act.Should().ThrowAsync<PrinterUnreachableException>();
    }

    private const string Turkish = "ÇçĞğİıÖöŞşÜü";
    private static readonly byte[] TurkishInCodePage857 = [0x80, 0x87, 0xA6, 0xA7, 0x98, 0x8D, 0x99, 0x94, 0x9E, 0x9F, 0x9A, 0x81];

    [Theory]
    [InlineData(PrinterProfile.Epson, new byte[] { 0x1B, 0x74, 13 })]
    [InlineData(PrinterProfile.Bixolon, new byte[] { 0x1B, 0x74, 37 })]
    [InlineData(PrinterProfile.Star, new byte[] { 0x1B, 0x1D, 0x74, 12 })]
    public async Task EachProfileSelectsItsOwnTurkishTableAndSendsCodePage857(PrinterProfile profile, byte[] selectTable)
    {
        var received = await SendToFakePrinterAsync(profile, Turkish, new Dictionary<byte, byte>());

        received.Take(2 + selectTable.Length).Should().Equal([0x1B, 0x40, .. selectTable]);
        received.Skip(2 + selectTable.Length).Take(TurkishInCodePage857.Length).Should().Equal(TurkishInCodePage857);
    }

    [Fact]
    public async Task AProfileGivenWithTheCallWinsOverTheTransportDefault()
    {
        var received = await SendToFakePrinterAsync(PrinterProfile.Epson, Turkish, new Dictionary<byte, byte>(), PrinterProfile.Star);

        received.Take(6).Should().Equal([0x1B, 0x40, 0x1B, 0x1D, 0x74, 12]);
    }

    [Fact]
    public async Task TheAsciiProfileSelectsNoTableAndFoldsTurkishLetters()
    {
        var received = await SendToFakePrinterAsync(PrinterProfile.Ascii, Turkish, new Dictionary<byte, byte>());

        received.Skip(2).Take(Turkish.Length).Should().Equal(Encoding.ASCII.GetBytes("CcGgIiOoSsUu"));
    }

    [Fact]
    public async Task AnOnlinePrinterIsNotAnError()
    {
        var act = () => SendToFakePrinterAsync(PrinterProfile.Epson, "x", new Dictionary<byte, byte> { [1] = 0x16 });

        await act.Should().NotThrowAsync();
    }

    [Theory]
    [InlineData(0x32, "out of paper")]
    [InlineData(0x16, "cover open")]
    [InlineData(0x52, "in an error state")]
    [InlineData(0x12, "offline")]
    public async Task AnOfflinePrinterIsReportedWithItsCauseAsAnUnconfirmedDelivery(int cause, string reason)
    {
        var act = () => SendToFakePrinterAsync(PrinterProfile.Epson, "x", new Dictionary<byte, byte> { [1] = 0x1E, [2] = (byte)cause });

        await act.Should().ThrowAsync<PrinterTransmissionUncertainException>().WithMessage($"*reports it is {reason}*");
    }

    /// <summary>A printer stand-in: collects what it receives and answers each <c>DLE EOT n</c> with the scripted status byte.</summary>
    private static async Task<byte[]> SendToFakePrinterAsync(
        PrinterProfile profile, string payload, Dictionary<byte, byte> statusAnswers, PrinterProfile? callProfile = null)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var printer = Task.Run(async () =>
        {
            using var accepted = await listener.AcceptTcpClientAsync();
            await using var stream = accepted.GetStream();
            var received = new List<byte>();
            var chunk = new byte[256];
            int read;
            while ((read = await stream.ReadAsync(chunk)) > 0)
            {
                for (var i = 0; i < read; i++)
                {
                    received.Add(chunk[i]);
                    var count = received.Count;
                    if (count >= 3 && received[count - 3] == 0x10 && received[count - 2] == 0x04 && statusAnswers.TryGetValue(received[count - 1], out var answer))
                        await stream.WriteAsync(new[] { answer });
                }
            }

            return received.ToArray();
        });

        try
        {
            await new TcpEscPosPrinterTransport(profile, LoopbackTarget).SendAsync("printer.test", port, payload, callProfile);
        }
        finally
        {
            listener.Stop();
        }

        return await printer;
    }

    // A genuine mid-write connection reset is not reliably reproducible in a
    // fast, deterministic unit test: on loopback the OS routinely accepts an
    // entire multi-megabyte write into its kernel send buffer before a reset
    // from the peer is ever observed, so WriteAsync/FlushAsync return
    // successfully regardless (verified empirically while writing this test
    // — attempts with a forced-RST close and payloads up to several MB never
    // reliably reproduced the failure). SendAsyncThrowsPrinterTransmissionUncertain
    // is therefore verified by code review of the catch mapping (a
    // NetworkStream's own IOException/SocketException during
    // WriteAsync/FlushAsync — standard, documented framework behavior) plus
    // ProcessEligibleJobsRoutesAnUncertainTransmissionToOperatorReviewInsteadOfRetrying
    // in PostgresPrintQueueIntegrationTests.cs, which proves the rest of the
    // pipeline (PrintQueueService's branching, PrintJob's state transition)
    // correctly handles that exception type once thrown.

    private static async Task<byte[]> AcceptAndReadAllAsync(TcpListener listener)
    {
        using var accepted = await listener.AcceptTcpClientAsync();
        await using var stream = accepted.GetStream();
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        return buffer.ToArray();
    }
}
