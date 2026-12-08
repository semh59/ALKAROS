using System.Collections.Concurrent;

namespace ALKAROS.Measurements;

/// <summary>
/// Dimension-safe, deterministic unit converter.
/// Implements 1e-9 tolerance invertibility checks and rejects contradictory cycles or invalid dimensions.
/// </summary>
public sealed class UnitConverter : IUnitConverter
{
    public const decimal InvertibilityTolerance = 1e-9m;

    private readonly ConcurrentDictionary<string, UnitDefinition> _units =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<(string From, string To), decimal> _customConversions =
        new();

    // V1-RMD-319 (independent 2026-09-26 audit, finding K7): tracks which (From, To) pairs were
    // registered DIRECTLY (a real caller registered exactly this direction), as opposed to only ever
    // appearing as the auto-computed reverse of some other direct registration. Needed so that
    // RE-registering the SAME direction with a genuinely NEW factor (a legitimate update - e.g. an admin
    // correcting "1 kasa = 12 adet" to "1 kasa = 24 adet") is allowed, while a truly contradictory
    // registration of the OPPOSITE direction (RegisterConversionContradictoryFactorThrowsContradictoryConversionException's
    // own scenario) still throws exactly as before - this call was added because the live "apply on
    // write" fix for K7 (RecipeManagementEndpoints' POST /unit-conversions) needed to call
    // RegisterConversion for a pair that may already be registered (a factor correction), and the
    // contradiction check below used to fire on ANY re-registration of an existing pair, direct or not.
    private readonly ConcurrentDictionary<(string From, string To), bool> _directlyRegisteredPairs =
        new();

    // Stored rows the loader refused, keyed by the spelling as written and by the canonical pair. A canonical pair
    // refused under one spelling is refused under every spelling of it.
    private readonly ConcurrentDictionary<(string From, string To), bool> _refusedSpellings = new();
    private readonly ConcurrentDictionary<(string From, string To), bool> _refusedPairs = new();

    // The spelling (as the caller wrote it) that first registered each canonical direct pair.
    private readonly ConcurrentDictionary<(string From, string To), (string From, string To)> _registeredSpellings =
        new();

    public UnitConverter()
    {
        foreach (var (code, def) in StandardUnits.All)
        {
            _units[code] = def;
        }
    }

    public void RegisterUnit(UnitDefinition unit)
    {
        ArgumentNullException.ThrowIfNull(unit);
        _units[unit.Code] = unit;
    }

    public void RegisterConversion(string fromUnitCode, string toUnitCode, decimal factor)
    {
        Register(fromUnitCode, toUnitCode, factor);
        ClearRefusal(fromUnitCode, toUnitCode);
    }

    private void Register(string fromUnitCode, string toUnitCode, decimal factor)
    {
        if (string.IsNullOrWhiteSpace(fromUnitCode))
            throw new ArgumentException("From unit code cannot be empty.", nameof(fromUnitCode));
        if (string.IsNullOrWhiteSpace(toUnitCode))
            throw new ArgumentException("To unit code cannot be empty.", nameof(toUnitCode));
        if (factor <= 0m)
            throw new InvalidUnitConversionFactorException($"Conversion factor must be strictly positive, got {factor}.");

        var from = Normalize(fromUnitCode);
        var to = Normalize(toUnitCode);

        if (from == to)
        {
            if (Math.Abs(factor - 1.0m) > InvertibilityTolerance)
                throw new ContradictoryUnitConversionException($"Cannot register conversion from '{from}' to '{to}' with factor {factor} != 1.");
            return;
        }

        // A physical dimension (mass, volume) has one true factor; only Count units (case, pack, ...) have
        // no fixed ratio and take an operator-defined one.
        if (_units.TryGetValue(from, out var knownFrom) && _units.TryGetValue(to, out var knownTo)
            && knownFrom.Dimension == knownTo.Dimension && knownFrom.Dimension != UnitDimension.Count)
        {
            var physicalFactor = knownFrom.FactorToBase / knownTo.FactorToBase;
            if (Math.Abs(factor - physicalFactor) > InvertibilityTolerance)
                throw new ContradictoryUnitConversionException(
                    $"Cannot register conversion from '{from}' to '{to}' with factor {factor}: both are {knownFrom.Dimension} units and the standard factor is {physicalFactor}.");
            return;
        }

        // Aliases share one canonical key, so a rule spelled with another alias ("piece" for "adet") and a different
        // factor is a contradiction, not a correction: it is refused rather than silently replacing the first rule.
        var spelling = (From: fromUnitCode.Trim().ToLowerInvariant(), To: toUnitCode.Trim().ToLowerInvariant());
        if (_registeredSpellings.TryGetValue((from, to), out var registered)
            && registered != spelling
            && Math.Abs(_customConversions[(from, to)] - factor) > InvertibilityTolerance)
        {
            throw new ContradictoryUnitConversionException(
                $"Conversion '{registered.From}' -> '{registered.To}' is already registered with factor {_customConversions[(from, to)]}; '{spelling.From}' -> '{spelling.To}' with factor {factor} names the same units.");
        }

        // Validate contradictory conversion with inverse if already exists - UNLESS this exact (from, to)
        // direction was already directly registered before (a legitimate factor update/correction for the
        // same pair, not a contradiction with some other pair's own reverse).
        if (!_directlyRegisteredPairs.ContainsKey((from, to))
            && _customConversions.TryGetValue((to, from), out var existingInverse))
        {
            var expectedInverse = 1.0m / factor;
            if (Math.Abs(existingInverse - expectedInverse) > InvertibilityTolerance)
            {
                throw new ContradictoryUnitConversionException(
                    $"Contradictory conversion detected: reverse conversion '{to}' -> '{from}' is {existingInverse}, but new factor '{from}' -> '{to}' is {factor} (expected reverse {expectedInverse}).");
            }
        }

        _customConversions[(from, to)] = factor;
        _customConversions[(to, from)] = 1.0m / factor;
        _directlyRegisteredPairs[(from, to)] = true;
        _registeredSpellings.TryAdd((from, to), spelling);
    }

    // The reverse of a registered rule divides by the registered factor instead of multiplying by its stored
    // 1/factor: 24 / 12 is exactly 2, 24 * 0.08333... is not.
    private bool TryApplyCustom(string from, string to, decimal quantity, out decimal result)
    {
        if (_directlyRegisteredPairs.ContainsKey((from, to)) && _customConversions.TryGetValue((from, to), out var factor))
        {
            result = quantity * factor;
            return true;
        }

        if (_directlyRegisteredPairs.ContainsKey((to, from)) && _customConversions.TryGetValue((to, from), out var reverseFactor))
        {
            result = quantity / reverseFactor;
            return true;
        }

        result = 0m;
        return false;
    }

    public bool IsKnownUnit(string unitCode)
    {
        if (string.IsNullOrWhiteSpace(unitCode))
            return false;
        return _units.ContainsKey(unitCode.Trim());
    }

    public bool HasStandardConversion(string fromUnitCode, string toUnitCode)
    {
        if (string.IsNullOrWhiteSpace(fromUnitCode) || string.IsNullOrWhiteSpace(toUnitCode))
            return false;

        var from = Normalize(fromUnitCode);
        var to = Normalize(toUnitCode);
        if (from == to)
            return true;
        if (!_units.TryGetValue(from, out var fromDef) || !_units.TryGetValue(to, out var toDef))
            return false;

        return fromDef.Dimension == toDef.Dimension && fromDef.Dimension != UnitDimension.Count;
    }

    public bool HasDefinedConversion(string fromUnitCode, string toUnitCode)
    {
        if (string.IsNullOrWhiteSpace(fromUnitCode) || string.IsNullOrWhiteSpace(toUnitCode))
            return false;

        var from = Normalize(fromUnitCode);
        var to = Normalize(toUnitCode);
        if (IsRefused(fromUnitCode, toUnitCode))
            return false;
        // The same unit on both sides needs no rule, known or not: a batch measured in its own yield unit is never converted.
        if (from == to)
            return true;
        if (_directlyRegisteredPairs.ContainsKey((from, to)) || _directlyRegisteredPairs.ContainsKey((to, from)))
            return true;
        return IsKnownUnit(from) && IsKnownUnit(to) && HasStandardConversion(from, to);
    }

    public void RefuseStoredConversion(string fromUnitCode, string toUnitCode)
    {
        var spelled = Spelled(fromUnitCode, toUnitCode);
        var from = Normalize(fromUnitCode);
        var to = Normalize(toUnitCode);

        // The identity of a unit and a physical pair (kg to g) keep their defined factor: a stored row that contradicts
        // them is logged by the loader and ignored, so refusing it would only stop every stock movement of that unit.
        if (spelled.From == spelled.To || IsPhysicalPair(from, to))
            return;

        _refusedSpellings[spelled] = true;
        _refusedSpellings[(spelled.To, spelled.From)] = true;
        if (from == to)
            return;
        _refusedPairs[(from, to)] = true;
        _refusedPairs[(to, from)] = true;
    }

    private bool IsPhysicalPair(string from, string to) =>
        _units.TryGetValue(from, out var fromDef) && _units.TryGetValue(to, out var toDef)
        && fromDef.Dimension == toDef.Dimension && fromDef.Dimension != UnitDimension.Count;

    // Every operation keys on the canonical code, so an operator rule for one alias applies to its synonym too.
    private static string Normalize(string code) => StandardUnits.Canonical(code);

    public bool IsRefusedConversion(string fromUnitCode, string toUnitCode) => IsRefused(fromUnitCode, toUnitCode);

    private static (string From, string To) Spelled(string fromUnitCode, string toUnitCode) =>
        (fromUnitCode.Trim().ToLowerInvariant(), toUnitCode.Trim().ToLowerInvariant());

    private bool IsRefused(string fromUnitCode, string toUnitCode) =>
        _refusedSpellings.ContainsKey(Spelled(fromUnitCode, toUnitCode))
        || _refusedPairs.ContainsKey((Normalize(fromUnitCode), Normalize(toUnitCode)));

    // A rule registered after a refusal (a manager's correction) is the new truth for both spellings and the canonical pair.
    private void ClearRefusal(string fromUnitCode, string toUnitCode)
    {
        var spelled = Spelled(fromUnitCode, toUnitCode);
        _refusedSpellings.TryRemove(spelled, out _);
        _refusedSpellings.TryRemove((spelled.To, spelled.From), out _);

        var from = Normalize(fromUnitCode);
        var to = Normalize(toUnitCode);
        if (from == to)
            return;

        _refusedPairs.TryRemove((from, to), out _);
        _refusedPairs.TryRemove((to, from), out _);
        // A correction under one spelling also frees the refused spellings of the same canonical pair.
        foreach (var key in _refusedSpellings.Keys)
        {
            var canonical = (Normalize(key.From), Normalize(key.To));
            if (canonical == (from, to) || canonical == (to, from))
                _refusedSpellings.TryRemove(key, out _);
        }
    }

    public UnitDimension GetDimension(string unitCode)
    {
        if (string.IsNullOrWhiteSpace(unitCode))
            throw new ArgumentException("Unit code cannot be empty.", nameof(unitCode));

        var key = unitCode.Trim().ToLowerInvariant();
        if (_units.TryGetValue(key, out var def))
            return def.Dimension;

        throw new UnknownUnitException(unitCode);
    }

    public bool CanConvert(string fromUnitCode, string toUnitCode)
    {
        return TryConvert(1.0m, fromUnitCode, toUnitCode, out _);
    }

    public bool TryConvert(decimal quantity, string fromUnitCode, string toUnitCode, out decimal result)
    {
        result = 0m;
        if (quantity < 0m)
            return false;

        if (string.IsNullOrWhiteSpace(fromUnitCode) || string.IsNullOrWhiteSpace(toUnitCode))
            return false;
        if (IsRefused(fromUnitCode, toUnitCode))
            return false;

        var from = Normalize(fromUnitCode);
        var to = Normalize(toUnitCode);

        // An operator-registered rule wins over the standard table: koli -> adet is 12, not the 1:1 of two Count units.
        if (TryApplyCustom(from, to, quantity, out result))
            return true;

        if (!_units.TryGetValue(from, out var fromDef) || !_units.TryGetValue(to, out var toDef))
            return false;

        if (from == to)
        {
            result = quantity;
            return true;
        }

        if (fromDef.Dimension == toDef.Dimension)
        {
            // Invertible conversion via dimension base unit
            var baseQty = quantity * fromDef.FactorToBase;
            result = baseQty / toDef.FactorToBase;
            return true;
        }

        // Cross-dimension without a custom bridge rule cannot be converted.

        return false;
    }

    public decimal Convert(decimal quantity, string fromUnitCode, string toUnitCode)
    {
        if (quantity < 0m)
            throw new InvalidUnitQuantityException($"Quantity cannot be negative, got {quantity}.");

        if (string.IsNullOrWhiteSpace(fromUnitCode))
            throw new ArgumentException("From unit code cannot be empty.", nameof(fromUnitCode));
        if (string.IsNullOrWhiteSpace(toUnitCode))
            throw new ArgumentException("To unit code cannot be empty.", nameof(toUnitCode));

        var from = Normalize(fromUnitCode);
        var to = Normalize(toUnitCode);

        if (IsRefused(fromUnitCode, toUnitCode))
            throw new ContradictoryUnitConversionException(
                $"Conversion '{fromUnitCode}' -> '{toUnitCode}' is refused: its stored rule contradicts another rule.");

        if (from == to)
            return quantity;

        if (TryApplyCustom(from, to, quantity, out var registered))
            return registered;

        if (!_units.TryGetValue(from, out var fromDef))
            throw new UnknownUnitException(fromUnitCode);
        if (!_units.TryGetValue(to, out var toDef))
            throw new UnknownUnitException(toUnitCode);

        if (fromDef.Dimension == toDef.Dimension)
        {
            var baseQty = quantity * fromDef.FactorToBase;
            var targetQty = baseQty / toDef.FactorToBase;

            // Invertibility check
            var invertedBase = targetQty * toDef.FactorToBase;
            var invertedOriginal = invertedBase / fromDef.FactorToBase;
            if (Math.Abs(invertedOriginal - quantity) > InvertibilityTolerance)
            {
                throw new ContradictoryUnitConversionException(
                    $"Invertibility failure: converting {quantity} {from} to {to} yields {targetQty}, but inverted yields {invertedOriginal}, difference exceeds tolerance {InvertibilityTolerance}.");
            }

            return targetQty;
        }

        throw new IncompatibleUnitDimensionException(from, fromDef.Dimension, to, toDef.Dimension);
    }
}
