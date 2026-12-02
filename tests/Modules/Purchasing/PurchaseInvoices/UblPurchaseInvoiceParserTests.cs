using FluentAssertions;
using Xunit;
using static ALKAROS.Purchasing.PurchaseInvoices.Tests.InvoiceXml;

namespace ALKAROS.Purchasing.PurchaseInvoices.Tests;

public sealed class UblPurchaseInvoiceParserTests
{
    [Fact]
    public void ReadsHeaderSupplierAndLines()
    {
        var ettn = Guid.NewGuid();
        var parsed = UblPurchaseInvoiceParser.Parse(Build(ettn, lines:
        [
            new Line("1", "KIYMA-01", "Dana Kıyma", "10", "kgm", "1500.00"),
            new Line("2", null, "Süt  1 lt", "24", "C62", "360.00"),
        ]));

        parsed.Ettn.Should().Be(ettn);
        parsed.InvoiceNumber.Should().Be("ABC2026000000001");
        parsed.IssueDate.Should().Be(new DateOnly(2026, 9, 20));
        parsed.SupplierTaxNumber.Should().Be("1234567890");
        parsed.SupplierName.Should().Be("Anadolu Gıda A.Ş.");
        parsed.Currency.Should().Be("TRY");
        parsed.Lines.Should().HaveCount(2);
        parsed.Lines[0].Should().Match<ParsedInvoiceLine>(l =>
            l.Quantity == 10m && l.UnitCode == "KGM" && l.UnitPrice == 150m && l.LineNet == 1500m && l.ItemKey == "CODE:KIYMA-01");
        parsed.Lines[1].ItemKey.Should().Be("NAME:SÜT 1 LT");
        parsed.Lines[1].UnitPrice.Should().Be(15m);
    }

    [Fact]
    public void UnitPriceIsTheNetLineAmountPerUnitSoALineDiscountLowersTheCost()
    {
        var parsed = UblPurchaseInvoiceParser.Parse(Build(Guid.NewGuid(), lines: [new Line("1", "X", "Un", "3", "KGM", "10.00")]));

        parsed.Lines[0].UnitPrice.Should().Be(3.333333m);
    }

    [Fact]
    public void ADocumentDiscountIsSpreadOverTheLinesInProportionToTheirNetAmounts()
    {
        var parsed = UblPurchaseInvoiceParser.Parse(WithDocumentAllowance(Build(Guid.NewGuid(), lines:
        [
            new Line("1", "A", "Birinci", "1", "C62", "100.00"),
            new Line("2", "B", "İkinci", "1", "C62", "300.00"),
        ]), "40.00"));

        parsed.Lines[0].LineNet.Should().Be(90m);
        parsed.Lines[1].LineNet.Should().Be(270m);
        parsed.Lines[0].UnitPrice.Should().Be(90m);
    }

    [Fact]
    public void ShareRoundingLeavesTheLinesAddingUpToTheDiscountExactly()
    {
        var parsed = UblPurchaseInvoiceParser.Parse(WithDocumentAllowance(Build(Guid.NewGuid(), lines:
        [
            new Line("1", "A", "Bir", "1", "C62", "10.00"),
            new Line("2", "B", "İki", "1", "C62", "10.00"),
            new Line("3", "C", "Üç", "1", "C62", "10.00"),
        ]), "1.00"));

        parsed.Lines.Sum(l => l.LineNet).Should().Be(29m);
    }

    [Fact]
    public void ADocumentDiscountLargerThanTheLinesIsRefused()
    {
        var act = () => UblPurchaseInvoiceParser.Parse(WithDocumentAllowance(Build(Guid.NewGuid(), lines:
        [
            new Line("1", "A", "Bir", "1", "C62", "100.00"),
        ]), "150.00"));

        act.Should().Throw<InvalidPurchaseInvoiceException>();
    }

    [Fact]
    public void ADocumentChargeDoesNotChangeTheLineCosts()
    {
        var parsed = UblPurchaseInvoiceParser.Parse(WithDocumentAllowance(Build(Guid.NewGuid(), lines:
        [
            new Line("1", "A", "Bir", "1", "C62", "100.00"),
        ]), "25.00", indicator: "true"));

        parsed.Lines[0].LineNet.Should().Be(100m);
    }

    [Fact]
    public void ADocumentDiscountEqualToTheLinesTotalZeroesTheLines()
    {
        var parsed = UblPurchaseInvoiceParser.Parse(WithDocumentAllowance(Build(Guid.NewGuid(), lines:
        [
            new Line("1", "A", "Bir", "1", "C62", "100.00"),
            new Line("2", "B", "İki", "1", "C62", "300.00"),
        ]), "400.00"));

        parsed.Lines.Select(l => l.LineNet).Should().AllBeEquivalentTo(0m);
    }

    [Fact]
    public void AZeroAmountLineAtTheEndDoesNotBreakTheAllocation()
    {
        var parsed = UblPurchaseInvoiceParser.Parse(WithDocumentAllowance(Build(Guid.NewGuid(), lines:
        [
            new Line("1", "A", "Bir", "1", "C62", "10.00"),
            new Line("2", "B", "İki", "1", "C62", "10.00"),
            new Line("3", "C", "Üç", "1", "C62", "10.00"),
            new Line("4", "D", "Bedelsiz", "1", "C62", "0.00"),
        ]), "1.00"));

        parsed.Lines.Sum(l => l.LineNet).Should().Be(29m);
        parsed.Lines[3].LineNet.Should().Be(0m);
    }

    [Fact]
    public void ADiscountSplitIntoCentsNeverRaisesALine()
    {
        var parsed = UblPurchaseInvoiceParser.Parse(WithDocumentAllowance(Build(Guid.NewGuid(), lines:
        [
            new Line("1", "A", "Bir", "1", "C62", "10.00"),
            new Line("2", "B", "İki", "1", "C62", "10.00"),
            new Line("3", "C", "Üç", "1", "C62", "10.00"),
            new Line("4", "D", "Dört", "1", "C62", "10.00"),
        ]), "0.02"));

        parsed.Lines.Sum(l => l.LineNet).Should().Be(39.98m);
        parsed.Lines.Should().OnlyContain(l => l.LineNet <= 10m);
    }

    [Fact]
    public void UnitPriceFollowsTheAllocatedNetAndTheQuantity()
    {
        var parsed = UblPurchaseInvoiceParser.Parse(WithDocumentAllowance(Build(Guid.NewGuid(), lines:
        [
            new Line("1", "A", "Bir", "4", "C62", "100.00"),
            new Line("2", "B", "İki", "2", "C62", "300.00"),
        ]), "40.00"));

        parsed.Lines[0].UnitPrice.Should().Be(22.5m);
        parsed.Lines[1].UnitPrice.Should().Be(135m);
    }

    [Fact]
    public void ADocumentDiscountAlsoAppliesToACreditNote()
    {
        var parsed = UblPurchaseInvoiceParser.Parse(WithDocumentAllowance(Build(Guid.NewGuid(), root: "CreditNote", lines:
        [
            new Line("1", "A", "Birinci", "1", "C62", "100.00"),
            new Line("2", "B", "İkinci", "1", "C62", "300.00"),
        ]), "40.00", root: "CreditNote"));

        parsed.Lines[0].LineNet.Should().Be(90m);
        parsed.Lines[1].LineNet.Should().Be(270m);
    }

    [Fact]
    public void ALineLevelAllowanceIsNotCountedAsADocumentDiscount()
    {
        var xml = Build(Guid.NewGuid(), lines: [new Line("1", "A", "Bir", "1", "C62", "100.00")])
            .Replace("<cac:Item>", "<cac:AllowanceCharge><cbc:ChargeIndicator>false</cbc:ChargeIndicator><cbc:Amount currencyID=\"TRY\">5.00</cbc:Amount></cac:AllowanceCharge><cac:Item>", StringComparison.Ordinal);

        var parsed = UblPurchaseInvoiceParser.Parse(xml);

        parsed.Lines[0].LineNet.Should().Be(100m);
    }

    [Fact]
    public void ADocumentDiscountWithTheNumericIndicatorZeroIsApplied()
    {
        var parsed = UblPurchaseInvoiceParser.Parse(WithDocumentAllowance(Build(Guid.NewGuid(), lines:
        [
            new Line("1", "A", "Birinci", "1", "C62", "100.00"),
            new Line("2", "B", "İkinci", "1", "C62", "300.00"),
        ]), "40.00", indicator: "0"));

        parsed.Lines.Sum(l => l.LineNet).Should().Be(360m);
    }

    [Fact]
    public void SeveralDocumentDiscountsAreAddedUp()
    {
        var xml = WithDocumentAllowance(WithDocumentAllowance(Build(Guid.NewGuid(), lines:
        [
            new Line("1", "A", "Birinci", "1", "C62", "100.00"),
            new Line("2", "B", "İkinci", "1", "C62", "300.00"),
        ]), "10.00"), "30.00");

        var parsed = UblPurchaseInvoiceParser.Parse(xml);

        parsed.Lines[0].LineNet.Should().Be(90m);
        parsed.Lines[1].LineNet.Should().Be(270m);
    }

    [Theory]
    [InlineData("-5.00")]
    [InlineData("0.005")]
    public void ANegativeOrSubCentDocumentDiscountIsRefused(string amount)
    {
        var act = () => UblPurchaseInvoiceParser.Parse(WithDocumentAllowance(Build(Guid.NewGuid()), amount));

        act.Should().Throw<InvalidPurchaseInvoiceException>();
    }

    private static string WithDocumentAllowance(string xml, string amount, string indicator = "false", string root = "Invoice") =>
        xml.Replace(
            $"</{root}>",
            $"""<cac:AllowanceCharge><cbc:ChargeIndicator>{indicator}</cbc:ChargeIndicator><cbc:Amount currencyID="TRY">{amount}</cbc:Amount></cac:AllowanceCharge></{root}>""",
            StringComparison.Ordinal);

    [Fact]
    public void ADocumentThatIsNotAnInvoiceOrReturnIsRefused()
    {
        var order = () => UblPurchaseInvoiceParser.Parse(Build(Guid.NewGuid(), root: "Order"));

        order.Should().Throw<UnsupportedPurchaseDocumentException>();
    }

    [Theory]
    [InlineData("Invoice", "IADE")]
    [InlineData("CreditNote", "SATIS")]
    public void AReturnInvoiceOrCreditNoteIsReadAsAReturnWithItsReferencedInvoice(string root, string typeCode)
    {
        var parsed = UblPurchaseInvoiceParser.Parse(Build(Guid.NewGuid(), root: root, typeCode: typeCode, referenced: "ABC2026000000099"));

        parsed.Kind.Should().Be(PurchaseInvoiceKinds.Return);
        parsed.ReferencedInvoiceNumber.Should().Be("ABC2026000000099");
        parsed.Lines.Should().ContainSingle().Which.Quantity.Should().Be(10m);
    }

    [Fact]
    public void AnInvoiceInAForeignCurrencyIsRefused()
    {
        var xml = Build(Guid.NewGuid()).Replace("<cbc:DocumentCurrencyCode>TRY<", "<cbc:DocumentCurrencyCode>USD<", StringComparison.Ordinal);

        var act = () => UblPurchaseInvoiceParser.Parse(xml);

        act.Should().Throw<InvalidPurchaseInvoiceException>();
    }

    [Theory]
    [InlineData("number")]
    [InlineData("tax")]
    [InlineData("unit")]
    [InlineData("quantity")]
    [InlineData("amount")]
    [InlineData("price")]
    public void AValueThatCannotBeStoredIsRefusedBeforeItReachesTheDatabase(string field)
    {
        var line = field switch
        {
            "unit" => new Line("1", "A", "Ürün", "1", new string('X', 17), "10.00"),
            "quantity" => new Line("1", "A", "Ürün", "100000000000000", "KGM", "10.00"),
            "amount" => new Line("1", "A", "Ürün", "10000000000000", "KGM", "100000000000000"),
            "price" => new Line("1", "A", "Ürün", "0.0001", "KGM", "99999999999"),
            _ => new Line("1", "A", "Ürün", "1", "KGM", "10.00"),
        };
        var xml = Build(
            Guid.NewGuid(), supplierTax: field == "tax" ? new string('1', 33) : "1234567890", number: field == "number" ? new string('N', 65) : "ABC1",
            lines: [line]);

        var act = () => UblPurchaseInvoiceParser.Parse(xml);

        act.Should().Throw<InvalidPurchaseInvoiceException>();
    }

    [Fact]
    public void APlainInvoiceIsNotAReturn()
    {
        var parsed = UblPurchaseInvoiceParser.Parse(Build(Guid.NewGuid()));

        parsed.Kind.Should().Be(PurchaseInvoiceKinds.Invoice);
        parsed.ReferencedInvoiceNumber.Should().BeNull();
    }

    [Theory]
    [InlineData("not xml at all")]
    [InlineData("<Invoice><broken></Invoice>")]
    public void MalformedXmlIsRefused(string xml)
    {
        var act = () => UblPurchaseInvoiceParser.Parse(xml);

        act.Should().Throw<InvalidPurchaseInvoiceException>();
    }

    [Fact]
    public void AnExternalEntityIsNeverResolved()
    {
        var xml = Build(Guid.NewGuid(), doctype: "<!DOCTYPE Invoice [<!ENTITY x SYSTEM \"file:///C:/Windows/win.ini\">]>");

        var act = () => UblPurchaseInvoiceParser.Parse(xml);

        act.Should().Throw<InvalidPurchaseInvoiceException>();
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-2")]
    [InlineData("abc")]
    public void ALineWithoutAPositiveQuantityIsRefused(string quantity)
    {
        var act = () => UblPurchaseInvoiceParser.Parse(Build(Guid.NewGuid(), lines: [new Line("1", "A", "Ürün", quantity, "KGM", "10")]));

        act.Should().Throw<InvalidPurchaseInvoiceException>();
    }

    [Fact]
    public void AnInvoiceWithoutLinesOrASupplierTaxNumberIsRefused()
    {
        var noLines = () => UblPurchaseInvoiceParser.Parse(Build(Guid.NewGuid(), lines: []));
        var noTax = () => UblPurchaseInvoiceParser.Parse(Build(Guid.NewGuid(), schemeId: "OTHER"));

        noLines.Should().Throw<InvalidPurchaseInvoiceException>();
        noTax.Should().Throw<InvalidPurchaseInvoiceException>();
    }

    [Fact]
    public void ADuplicateLineNumberIsRefused()
    {
        var act = () => UblPurchaseInvoiceParser.Parse(Build(Guid.NewGuid(), lines:
        [
            new Line("1", "A", "Bir", "1", "C62", "1"),
            new Line("1", "B", "İki", "1", "C62", "1"),
        ]));

        act.Should().Throw<InvalidPurchaseInvoiceException>();
    }
}
