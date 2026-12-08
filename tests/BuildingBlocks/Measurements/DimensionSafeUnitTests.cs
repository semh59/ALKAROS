using FluentAssertions;
using Xunit;

namespace ALKAROS.Measurements.Tests;

public sealed class DimensionSafeUnitTests
{
    private readonly UnitConverter _converter = new();

    [Fact]
    public void ConvertKgToGAndGToKgIsReversibleWithinTolerance()
    {
        const decimal originalKg = 2.75m;
        var grams = _converter.Convert(originalKg, "kg", "g");
        grams.Should().Be(2750.0m);

        var roundtripKg = _converter.Convert(grams, "g", "kg");
        Math.Abs(roundtripKg - originalKg).Should().BeLessThanOrEqualTo(UnitConverter.InvertibilityTolerance);
        roundtripKg.Should().Be(originalKg);
    }

    [Fact]
    public void ConvertLitreToMlAndMlToLitreIsReversibleWithinTolerance()
    {
        const decimal originalLitre = 1.450m;
        var ml = _converter.Convert(originalLitre, "l", "ml");
        ml.Should().Be(1450.0m);

        var roundtripLitre = _converter.Convert(ml, "ml", "l");
        Math.Abs(roundtripLitre - originalLitre).Should().BeLessThanOrEqualTo(UnitConverter.InvertibilityTolerance);
        roundtripLitre.Should().Be(originalLitre);
    }

    [Fact]
    public void ConvertCentiliterToMilliliterAndLitreIsAccurate()
    {
        const decimal cl = 25m;
        var ml = _converter.Convert(cl, "cl", "ml");
        ml.Should().Be(250.0m);

        var l = _converter.Convert(cl, "cl", "l");
        l.Should().Be(0.25m);

        var roundtripCl = _converter.Convert(l, "l", "cl");
        roundtripCl.Should().Be(cl);
    }

    [Fact]
    public void ConvertMilligramToGramToKilogramIsAccurate()
    {
        const decimal mg = 500_000m;
        var g = _converter.Convert(mg, "mg", "g");
        g.Should().Be(500.0m);

        var kg = _converter.Convert(mg, "mg", "kg");
        kg.Should().Be(0.5m);

        var roundtripMg = _converter.Convert(kg, "kg", "mg");
        roundtripMg.Should().Be(mg);
    }

    [Fact]
    public void ConvertCrossDimensionKgToLitreWithoutBridgeThrowsIncompatibleDimensionException()
    {
        var act = () => _converter.Convert(1.5m, "kg", "l");

        act.Should().Throw<IncompatibleUnitDimensionException>()
            .WithMessage("*cross-dimension conversion without bridge conversion rule is prohibited*");
    }

    [Fact]
    public void ConvertCrossDimensionWithRegisteredBridgeSucceeds()
    {
        // 1 liter of olive oil = 0.92 kg (density 0.92)
        _converter.RegisterConversion("l", "kg", 0.92m);

        var kg = _converter.Convert(2.0m, "l", "kg");
        kg.Should().Be(1.84m);

        var l = _converter.Convert(1.84m, "kg", "l");
        Math.Abs(l - 2.0m).Should().BeLessThanOrEqualTo(UnitConverter.InvertibilityTolerance);
    }

    [Fact]
    public void RegisterConversionContradictoryFactorThrowsContradictoryConversionException()
    {
        _converter.RegisterConversion("piece", "pack", 0.1m);

        // Contradictory reverse: says 1 pack = 5 pieces instead of 10
        var act = () => _converter.RegisterConversion("pack", "piece", 5.0m);

        act.Should().Throw<ContradictoryUnitConversionException>()
            .WithMessage("*Contradictory conversion detected*");
    }

    /// <summary>
    /// V1-RMD-319 (independent 2026-09-26 audit, finding K7): re-registering the SAME direction with a
    /// corrected factor (e.g. an admin fixing "1 kasa = 12 adet" to "1 kasa = 24 adet") must replace it,
    /// not be treated as contradictory - the check that protects against a genuinely contradictory
    /// registration of the OPPOSITE direction (see the test right above this one) must not also block an
    /// intentional update of the SAME pair.
    /// </summary>
    [Fact]
    public void RegisterConversionOfTheSamePairAgainWithACorrectedFactorReplacesItInsteadOfThrowing()
    {
        _converter.RegisterConversion("kasa", "adet", 12m);
        _converter.TryConvert(1m, "kasa", "adet", out var before).Should().BeTrue();
        before.Should().Be(12m);

        var act = () => _converter.RegisterConversion("kasa", "adet", 24m);
        act.Should().NotThrow();

        _converter.TryConvert(1m, "kasa", "adet", out var after).Should().BeTrue();
        after.Should().Be(24m);
        _converter.TryConvert(24m, "adet", "kasa", out var back).Should().BeTrue();
        Math.Abs(back - 1.0m).Should().BeLessThanOrEqualTo(UnitConverter.InvertibilityTolerance);
    }

    [Fact]
    public void RegisterConversionZeroOrNegativeFactorThrowsInvalidFactorException()
    {
        var actZero = () => _converter.RegisterConversion("kg", "g", 0m);
        actZero.Should().Throw<InvalidUnitConversionFactorException>();

        var actNegative = () => _converter.RegisterConversion("kg", "g", -1.5m);
        actNegative.Should().Throw<InvalidUnitConversionFactorException>();
    }

    [Fact]
    public void ConvertNegativeQuantityThrowsInvalidQuantityException()
    {
        var act = () => _converter.Convert(-10m, "kg", "g");
        act.Should().Throw<InvalidUnitQuantityException>();
    }

    [Fact]
    public void ConvertSameUnitReturnsExactQuantity()
    {
        const decimal qty = 42.1234m;
        _converter.Convert(qty, "kg", "kg").Should().Be(qty);
        _converter.Convert(qty, "ml", "ml").Should().Be(qty);
        _converter.Convert(qty, "piece", "piece").Should().Be(qty);
    }

    [Fact]
    public void ConvertUnknownUnitThrowsUnknownUnitException()
    {
        var act = () => _converter.Convert(10m, "unknown_xyz", "kg");
        act.Should().Throw<UnknownUnitException>();
    }

    [Fact]
    public void ConcurrentConversionsUnderParallelThreadsAreThreadSafeAndDeterministic()
    {
        Parallel.For(0, 1000, i =>
        {
            var val = (decimal)i + 0.5m;
            var g = _converter.Convert(val, "kg", "g");
            g.Should().Be(val * 1000m);

            var roundtrip = _converter.Convert(g, "g", "kg");
            roundtrip.Should().Be(val);
        });
    }

    [Fact]
    public void ACustomFactorBetweenTwoCountUnitsOverridesTheStandardTable()
    {
        _converter.RegisterConversion("koli", "adet", 12m);

        _converter.Convert(2m, "koli", "adet").Should().Be(24m);
        _converter.Convert(24m, "adet", "koli").Should().Be(2m);
        _converter.TryConvert(2m, "koli", "adet", out var forward).Should().BeTrue();
        forward.Should().Be(24m);
        _converter.TryConvert(24m, "adet", "koli", out var backward).Should().BeTrue();
        backward.Should().Be(2m);
    }

    [Fact]
    public void ACorrectedCountFactorReplacesTheEarlierOneInBothDirections()
    {
        _converter.RegisterConversion("koli", "adet", 12m);
        _converter.RegisterConversion("koli", "adet", 24m);

        _converter.Convert(1m, "koli", "adet").Should().Be(24m);
        _converter.TryConvert(24m, "adet", "koli", out var koli).Should().BeTrue();
        koli.Should().Be(1m);
    }

    [Fact]
    public void CanConvertAndConvertAgreeForACustomRuleOnAnUnregisteredUnit()
    {
        _converter.RegisterConversion("kasa", "adet", 12m);

        _converter.CanConvert("kasa", "adet").Should().BeTrue();
        _converter.Convert(2m, "kasa", "adet").Should().Be(24m);
        _converter.Convert(24m, "adet", "kasa").Should().Be(2m);
    }

    [Fact]
    public void ACustomFactorThatContradictsAPhysicalUnitTableIsRejected()
    {
        var act = () => _converter.RegisterConversion("kg", "g", 5m);

        act.Should().Throw<ContradictoryUnitConversionException>();
        _converter.Convert(1m, "kg", "g").Should().Be(1000m);
    }

    [Fact]
    public void RegisteringThePhysicalFactorItselfIsAccepted()
    {
        _converter.RegisterConversion("kg", "g", 1000m);

        _converter.Convert(2m, "kg", "g").Should().Be(2000m);
    }

    [Theory]
    [InlineData("kg", "g", true)]
    [InlineData("g", "kg", true)]
    [InlineData("adet", "adet", true)]
    [InlineData("tepsi", "tepsi", true)]
    [InlineData("adet", "koli", false)]
    [InlineData("kg", "adet", false)]
    [InlineData("kg", "unknown-unit", false)]
    [InlineData("adet", "piece", true)]
    [InlineData("paket", "pack", true)]
    [InlineData("koli", "adet", false)]
    [InlineData("porsiyon", "adet", false)]
    [InlineData("porsiyon", "portion", true)]
    [InlineData("koli", "box", true)]
    [InlineData("paket", "adet", false)]
    public void HasStandardConversionAcceptsOnlyIdenticalOrPhysicallyCompatibleUnits(string from, string to, bool expected)
    {
        _converter.HasStandardConversion(from, to).Should().Be(expected);
    }

    [Fact]
    public void ARuleForOneAliasAppliesToItsSynonym()
    {
        _converter.RegisterConversion("koli", "adet", 12m);

        _converter.Convert(1m, "koli", "piece").Should().Be(12m);
        _converter.HasDefinedConversion("koli", "piece").Should().BeTrue();
    }

    [Fact]
    public void AnAliasSpellingWithADifferentFactorIsRefusedInsteadOfReplacingTheRule()
    {
        _converter.RegisterConversion("koli", "adet", 12m);

        var act = () => _converter.RegisterConversion("koli", "piece", 24m);

        act.Should().Throw<ContradictoryUnitConversionException>();
        _converter.Convert(1m, "koli", "adet").Should().Be(12m);
    }

    [Fact]
    public void ASecondSameFactorAliasDoesNotReplaceTheFirstSpellingSoADifferentFactorIsStillRefused()
    {
        _converter.RegisterConversion("koli", "adet", 12m);
        _converter.RegisterConversion("koli", "piece", 12m);

        var act = () => _converter.RegisterConversion("koli", "piece", 24m);

        act.Should().Throw<ContradictoryUnitConversionException>();
        _converter.Convert(1m, "koli", "piece").Should().Be(12m);
    }

    [Fact]
    public void AnAliasSpellingWithTheSameFactorIsAccepted()
    {
        _converter.RegisterConversion("koli", "adet", 12m);

        var act = () => _converter.RegisterConversion("koli", "piece", 12m);

        act.Should().NotThrow();
        _converter.Convert(1m, "koli", "piece").Should().Be(12m);
    }

    [Fact]
    public void ASynonymPairAcceptsTheFactorOne()
    {
        var act = () => _converter.RegisterConversion("adet", "piece", 1m);

        act.Should().NotThrow();
    }

    [Fact]
    public void ASynonymPairRejectsAFactorOtherThanOne()
    {
        var act = () => _converter.RegisterConversion("piece", "adet", 2m);

        act.Should().Throw<ContradictoryUnitConversionException>();
        _converter.Convert(1m, "adet", "piece").Should().Be(1m);
    }

    [Theory]
    [InlineData("kg", "g", true)]
    [InlineData(" ADET ", "adet", true)]
    [InlineData("adet", "koli", false)]
    [InlineData("koli", "adet", false)]
    [InlineData("koli", "piece", false)]
    [InlineData("paket", "piece", false)]
    [InlineData("kg", "adet", false)]
    [InlineData("kg", "unknown-unit", false)]
    [InlineData("adet", "piece", true)]
    [InlineData("piece", "ADET", true)]
    [InlineData("paket", "pack", true)]
    [InlineData("koli", "box", true)]
    [InlineData("porsiyon", "portion", true)]
    [InlineData(" PORSIYON ", "Portion", true)]
    [InlineData("xyz", "xyz", true)]
    [InlineData("xyz", "tepsi", false)]
    public void HasDefinedConversionWithoutARegisteredRuleAcceptsOnlyTheStandardPairs(string from, string to, bool expected)
    {
        _converter.HasDefinedConversion(from, to).Should().Be(expected);
    }

    [Fact]
    public void ConvertReturnsTheQuantityUnchangedForTheSameUnknownUnitOnBothSides()
    {
        _converter.Convert(4m, "tepsi", "tepsi").Should().Be(4m);
        _converter.Convert(4m, " TEPSI ", "tepsi").Should().Be(4m);
    }

    [Fact]
    public void TheTurkishAliasesOfCountUnitsConvertOneToOneWithoutARule()
    {
        _converter.Convert(3m, "porsiyon", "portion").Should().Be(3m);
        _converter.Convert(2m, "koli", "box").Should().Be(2m);
        _converter.Convert(2m, "paket", "pack").Should().Be(2m);
    }

    [Fact]
    public void ARefusedStoredSpellingIsUndefinedEvenWhenItsCanonicalPairIsTheSameUnit()
    {
        _converter.RefuseStoredConversion("koli", "box");

        _converter.HasDefinedConversion("koli", "box").Should().BeFalse();
        _converter.HasDefinedConversion("box", "koli").Should().BeFalse();
        _converter.HasDefinedConversion("box", "box").Should().BeTrue();
        _converter.HasDefinedConversion("koli", "koli").Should().BeTrue();
        _converter.CanConvert("koli", "box").Should().BeFalse("a refused pair must not be converted 1:1 by stock movements");
        var act = () => _converter.Convert(1m, "koli", "box");
        act.Should().Throw<ContradictoryUnitConversionException>();
    }

    [Fact]
    public void ACorrectionAfterACanonicalCollisionRefusalDefinesEverySpellingOfThatPair()
    {
        _converter.RefuseStoredConversion("box", "piece");

        _converter.RegisterConversion("box", "piece", 24m);

        _converter.HasDefinedConversion("koli", "adet").Should().BeTrue();
        _converter.HasDefinedConversion("piece", "box").Should().BeTrue();
        _converter.Convert(1m, "koli", "adet").Should().Be(24m);
    }

    [Fact]
    public void ACorrectionUnderAnotherSpellingFreesTheRefusedSpellingsOfThatPair()
    {
        _converter.RefuseStoredConversion("koli", "piece");
        _converter.RefuseStoredConversion("box", "piece");

        _converter.RegisterConversion("box", "piece", 12m);

        _converter.HasDefinedConversion("koli", "piece").Should().BeTrue();
        _converter.Convert(1m, "koli", "piece").Should().Be(12m);
    }

    [Fact]
    public void ACorrectionInTheReverseSpellingFreesTheRefusedSpelling()
    {
        _converter.RefuseStoredConversion("koli", "piece");

        _converter.RegisterConversion("piece", "koli", 0.5m);

        _converter.HasDefinedConversion("koli", "piece").Should().BeTrue();
    }

    [Fact]
    public void ACorrectionInTheReverseCanonicalDirectionFreesTheRefusedPair()
    {
        _converter.RefuseStoredConversion("koli", "piece");

        _converter.RegisterConversion("piece", "box", 0.5m);

        _converter.HasDefinedConversion("koli", "piece").Should().BeTrue();
    }

    [Fact]
    public void AnUnrelatedRefusalSurvivesACorrection()
    {
        _converter.RefuseStoredConversion("koli", "piece");
        _converter.RefuseStoredConversion("paket", "adet");

        _converter.RegisterConversion("box", "piece", 24m);

        _converter.IsRefusedConversion("paket", "adet").Should().BeTrue();
        _converter.HasDefinedConversion("paket", "adet").Should().BeFalse();
    }

    [Fact]
    public void AnUnrelatedCorrectionKeepsARefusedSameUnitSpelling()
    {
        _converter.RefuseStoredConversion("koli", "box");

        _converter.RegisterConversion("box", "piece", 24m);

        _converter.IsRefusedConversion("koli", "box").Should().BeTrue();
    }

    [Fact]
    public void ARefusedCanonicalPairIsRefusedInBothDirections()
    {
        _converter.RefuseStoredConversion("koli", "piece");

        _converter.IsRefusedConversion("piece", "box").Should().BeTrue();
        _converter.IsRefusedConversion("piece", "koli").Should().BeTrue();
    }

    [Fact]
    public void ARefusedSpellingIsDefinedAgainOnceTheManagerRegistersACorrection()
    {
        _converter.RefuseStoredConversion("koli", "box");

        _converter.RegisterConversion("koli", "box", 1m);

        _converter.HasDefinedConversion("koli", "box").Should().BeTrue();
        _converter.Convert(2m, "koli", "box").Should().Be(2m);
    }

    [Fact]
    public void ARefusedCanonicalCollisionIsUndefinedForEverySpelling()
    {
        _converter.RefuseStoredConversion("box", "piece");

        _converter.HasDefinedConversion("koli", "piece").Should().BeFalse();
        _converter.HasDefinedConversion("box", "adet").Should().BeFalse();
        _converter.HasDefinedConversion("piece", "box").Should().BeFalse();
        _converter.CanConvert("koli", "piece").Should().BeFalse("the first row's factor must not be applied either");
        _converter.TryConvert(1m, "box", "piece", out _).Should().BeFalse();
        var act = () => _converter.Convert(1m, "koli", "piece");
        act.Should().Throw<ContradictoryUnitConversionException>();
    }

    [Fact]
    public void AnOperatorRuleBetweenAnUnknownUnitAndAStandardUnitIsDefinedAndConverts()
    {
        _converter.RegisterConversion("tepsi", "adet", 12m);

        _converter.HasDefinedConversion("tepsi", "adet").Should().BeTrue();
        _converter.Convert(1m, "tepsi", "adet").Should().Be(12m);
    }

    [Fact]
    public void HasDefinedConversionAcceptsARegisteredRuleInBothDirections()
    {
        _converter.RegisterConversion("koli", "adet", 12m);

        _converter.HasDefinedConversion("koli", "adet").Should().BeTrue();
        _converter.HasDefinedConversion(" ADET", "KOLI ").Should().BeTrue();
    }
}
