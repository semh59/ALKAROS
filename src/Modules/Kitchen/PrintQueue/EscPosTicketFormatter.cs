namespace ALKAROS.Kitchen.PrintQueue;

using System.Globalization;
using System.Linq;
using System.Text;
using ALKAROS.Kitchen.TicketLifecycle;

/// <summary>
/// Formats a KitchenTicket into standard 80mm (42/48-column) ESC/POS thermal printer commands and printable layout.
/// </summary>
public static class EscPosTicketFormatter
{
    // ESC/POS Command Constants
    public static readonly byte[] InitializePrinter = [0x1B, 0x40];           // ESC @
    public static readonly byte[] AlignCenter = [0x1B, 0x61, 0x01];             // ESC a 1
    public static readonly byte[] AlignLeft = [0x1B, 0x61, 0x00];               // ESC a 0
    public static readonly byte[] AlignRight = [0x1B, 0x61, 0x02];              // ESC a 2
    public static readonly byte[] DoubleHeightWidth = [0x1D, 0x21, 0x11];       // GS ! 0x11 (2x H, 2x W)
    public static readonly byte[] NormalText = [0x1D, 0x21, 0x00];              // GS ! 0x00
    public static readonly byte[] BoldOn = [0x1B, 0x45, 0x01];                  // ESC E 1
    public static readonly byte[] BoldOff = [0x1B, 0x45, 0x00];                 // ESC E 0
    public static readonly byte[] CutPaperWithFeed = [0x1D, 0x56, 0x42, 0x03];   // GS V 'B' 3

    /// <summary>The notice the fiscal rules require on a kitchen printout that has no fiscal value.</summary>
    public const string NotFiscalNotice = "MALİ DEĞERİ YOKTUR- FİŞ YERİNE GEÇMEZ";

    private const int LineWidth = 42;

    public static string FormatToPrintableText(
        KitchenTicket ticket,
        string? tableNumber = null,
        string? orderNumber = null,
        DateTimeOffset? printTimestamp = null)
    {
        ArgumentNullException.ThrowIfNull(ticket);

        var ts = printTimestamp ?? DateTimeOffset.UtcNow;
        var sb = new StringBuilder();

        sb.AppendLine(new string('=', LineWidth));
        sb.AppendLine(CenterText($"MUTFAK SIPARIS FISI - {SingleLineText(ticket.StationId).ToUpperInvariant()}", LineWidth));
        sb.AppendLine(new string('=', LineWidth));

        if (!string.IsNullOrWhiteSpace(tableNumber))
        {
            var tablePart = EscPosEncoding.ToPrintable(string.Create(CultureInfo.InvariantCulture, $"MASA: {SingleLineText(tableNumber)}")).PadRight(LineWidth / 2);
            var ticketPart = string.Create(CultureInfo.InvariantCulture, $"FIS NO: {SingleLineText(ticket.TicketNumber)}").PadLeft(LineWidth / 2);
            sb.AppendLine(tablePart + ticketPart);
        }
        else
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"FIS NO: {SingleLineText(ticket.TicketNumber)}");
        }

        if (!string.IsNullOrWhiteSpace(orderNumber))
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"SIPARIS: {SingleLineText(orderNumber)}");
        }

        sb.AppendLine(CultureInfo.InvariantCulture, $"TARIH: {ts:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine(new string('-', LineWidth));

        sb.AppendLine("ADET  URUN / ACIKLAMA");
        sb.AppendLine(new string('-', LineWidth));

        foreach (var item in ticket.Items)
        {
            // V1-WTR-025: a course-bearing item prints its course number so
            // a multi-course order's whole plan reads as one plan, not a
            // flat list — and a Held one is marked not to start, since it
            // is on this ticket for prep visibility only until it is fired.
            if (item.CourseNumber is { } course)
            {
                var courseLine = item.IsHeld
                    ? string.Create(CultureInfo.InvariantCulture, $"-- KURS {course} (BEKLETILIYOR) --")
                    : string.Create(CultureInfo.InvariantCulture, $"-- KURS {course} --");
                sb.AppendLine(courseLine);
            }

            var quantityStr = item.Quantity.ToString("0.##", CultureInfo.InvariantCulture).PadRight(5);
            sb.AppendLine(CultureInfo.InvariantCulture, $"{quantityStr} {SingleLineText(item.ProductNameSnapshot)}");

            if (!string.IsNullOrWhiteSpace(item.ModifiersSummary))
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"      + {SingleLineText(item.ModifiersSummary)}");
            }

            if (!string.IsNullOrWhiteSpace(item.Notes))
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"      NOT: {SingleLineText(item.Notes)}");
            }

            // V1-RMD-137: found by an independent audit (2026-09-09) — an
            // age-restricted item's printed ticket looked identical to any
            // other, giving whoever hands it to the customer no prompt to
            // check ID. This marker is the only enforcement point: the
            // kitchen still dispatches/prepares the item immediately (see
            // NfcOrderingStore's own documentation for why), so the actual
            // ID check happens here, at service, not before preparation.
            if (item.IsAgeRestricted)
            {
                sb.AppendLine("      *** YAS KONTROLU GEREKLI ***");
            }

            if (item.IsHeld)
            {
                sb.AppendLine("      *** HAZIRLAMAYIN - ATES BEKLENIYOR ***");
            }
        }

        sb.AppendLine(new string('-', LineWidth));
        sb.AppendLine(CenterText($"*** {ticket.Status.ToString().ToUpperInvariant()} ***", LineWidth));
        sb.AppendLine(CenterText(NotFiscalNotice, LineWidth));
        sb.AppendLine(new string('=', LineWidth));
        sb.AppendLine();

        return sb.ToString();
    }

    public static byte[] FormatToEscPosBytes(
        KitchenTicket ticket,
        string? tableNumber = null,
        string? orderNumber = null,
        DateTimeOffset? printTimestamp = null,
        PrinterProfile profile = PrinterProfile.Epson)
    {
        var text = FormatToPrintableText(ticket, tableNumber, orderNumber, printTimestamp);

        using var ms = new MemoryStream();
        ms.Write(InitializePrinter);
        ms.Write(EscPosEncoding.SelectTable(profile));
        ms.Write(EscPosEncoding.Encode(text, profile));
        ms.Write(CutPaperWithFeed);

        return ms.ToArray();
    }

    /// <summary>Removes control characters; CR, LF and tab survive. Every byte path to a printer runs through this.</summary>
    public static string StripControlCharacters(string text) =>
        string.Concat(text.Where(c => !char.IsControl(c) || c is '\t' or '\r' or '\n'));

    /// <summary>User text for one printed line: line ends become spaces so a note cannot start a new line.</summary>
    public static string SingleLineText(string? text) =>
        StripControlCharacters((text ?? string.Empty).ReplaceLineEndings(" "));

    private static string CenterText(string text, int width)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        if (text.Length >= width)
            return text;

        var totalPadding = width - text.Length;
        var padLeft = totalPadding / 2;
        return text.PadLeft(text.Length + padLeft).PadRight(width);
    }
}
