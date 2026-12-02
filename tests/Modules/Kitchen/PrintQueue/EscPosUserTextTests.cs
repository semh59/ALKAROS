namespace ALKAROS.Kitchen.PrintQueue.Tests;

using ALKAROS.Kitchen.TicketLifecycle;
using FluentAssertions;
using Xunit;

public sealed class EscPosUserTextTests
{
    // ESC (0x1B) opens the drawer as "ESC p"; NUL and 0x19 are control bytes; the rest is printable.
    private const string Injected = "x\u001bp\u0000\u0019\u007F\u0086ú y";
    private const int HeaderLength = 5; // ESC @ (2 bytes) + ESC t 13 (3 bytes), profile Epson
    private const int CutLength = 4;    // GS V 'B' 3
    private static readonly DateTimeOffset Timestamp = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    public enum UserField
    {
        Product,
        Modifiers,
        Notes,
        Table,
        Station,
        OrderNumber,
    }

    [Theory]
    [InlineData(UserField.Product)]
    [InlineData(UserField.Modifiers)]
    [InlineData(UserField.Notes)]
    [InlineData(UserField.Table)]
    [InlineData(UserField.Station)]
    [InlineData(UserField.OrderNumber)]
    public void ControlBytesFromAUserFieldNeverReachTheTicketBody(UserField field)
    {
        var (ticket, table, order) = Build(field, Injected);

        var bytes = EscPosTicketFormatter.FormatToEscPosBytes(ticket, table, order, Timestamp);

        var body = bytes[HeaderLength..^CutLength];
        body.Should().NotContain((byte)0x1B, "ESC would start a printer command such as the drawer pulse");
        body.Should().NotContain(b => b < 0x20 && b != 0x0A && b != 0x0D, "only the formatter's own line ends may be control bytes");
        body.Should().NotContain((byte)0x7F);
    }

    [Fact]
    public void ControlBytesAreRemovedAndThePrintableRestOfTheNoteIsKept()
    {
        var (ticket, _, _) = Build(UserField.Notes, Injected);

        EscPosTicketFormatter.FormatToPrintableText(ticket).Should().Contain("      NOT: xpú y");
    }

    [Fact]
    public void UserLineBreaksBecomeSpacesSoTheNoteStaysOnItsLine()
    {
        var (ticket, _, _) = Build(UserField.Notes, "ilk\r\nikinci\nüç\u2028son");

        EscPosTicketFormatter.FormatToPrintableText(ticket).Should().Contain("      NOT: ilk ikinci üç son");
    }

    [Fact]
    public void TabsInUserTextAreKept()
    {
        var (ticket, _, _) = Build(UserField.Notes, "a\tb");

        EscPosTicketFormatter.FormatToPrintableText(ticket).Should().Contain("      NOT: a\tb");
    }

    [Fact]
    public void TurkishLettersAndTheLiraSignSurviveSanitizing()
    {
        var (ticket, _, _) = Build(UserField.Notes, "Çok acılı ₺");

        EscPosTicketFormatter.FormatToPrintableText(ticket).Should().Contain("      NOT: Çok acılı ₺");
    }

    private static (KitchenTicket Ticket, string? Table, string? Order) Build(UserField field, string value)
    {
        var item = new KitchenTicketItem(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            field == UserField.Product ? value : "Ayran",
            1,
            modifiersSummary: field == UserField.Modifiers ? value : null,
            notes: field == UserField.Notes ? value : null);
        var station = field == UserField.Station ? value : "Station1";
        var ticketNumber = field is UserField.Station or UserField.Table ? $"KT-{value}" : "KT-7";
        var ticket = new KitchenTicket(Guid.NewGuid(), Guid.NewGuid(), ticketNumber, station, [item]);
        return (ticket, field == UserField.Table ? value : null, field == UserField.OrderNumber ? value : null);
    }
}
