namespace ALKAROS.Kitchen.PrintQueue.Tests;

using System.Text;
using ALKAROS.Kitchen.TicketLifecycle;
using FluentAssertions;
using Xunit;

public sealed class EscPosTableLineTests
{
    private const int LineWidth = 42;
    private static readonly DateTimeOffset Timestamp = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(PrinterProfile.Epson)]
    [InlineData(PrinterProfile.Ascii)]
    public void TheTableLineWithALiraSignFitsTheLineWidthAfterEncoding(PrinterProfile profile)
    {
        var bytes = EscPosTicketFormatter.FormatToEscPosBytes(Ticket(), tableNumber: "1₺", printTimestamp: Timestamp, profile: profile);

        // Latin1 maps each byte to one char, so the char count is the printed byte count.
        var masaLine = Encoding.Latin1.GetString(bytes).Split('\n').Single(line => line.StartsWith("MASA:", StringComparison.Ordinal));
        masaLine.TrimEnd('\r').Length.Should().Be(LineWidth, "the table and ticket columns fill the line exactly, so an overflow or a short pad both show");
    }

    [Fact]
    public void TheLiraSignIsPrintedAsTLInTheTableColumn()
    {
        EscPosTicketFormatter.FormatToPrintableText(Ticket(), tableNumber: "1₺", printTimestamp: Timestamp)
            .Should().Contain("MASA: 1TL");
    }

    private static KitchenTicket Ticket()
    {
        var item = new KitchenTicketItem(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Ayran", 1);
        return new KitchenTicket(Guid.NewGuid(), Guid.NewGuid(), "KT-7", "Station1", [item]);
    }
}
