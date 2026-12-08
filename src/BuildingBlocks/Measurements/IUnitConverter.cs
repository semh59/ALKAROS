namespace ALKAROS.Measurements;

/// <summary>
/// Dimension-safe unit conversion service interface.
/// </summary>
public interface IUnitConverter
{
    decimal Convert(decimal quantity, string fromUnitCode, string toUnitCode);
    bool TryConvert(decimal quantity, string fromUnitCode, string toUnitCode, out decimal result);
    bool CanConvert(string fromUnitCode, string toUnitCode);
    UnitDimension GetDimension(string unitCode);
    bool IsKnownUnit(string unitCode);

    /// <summary>
    /// True when converting needs no operator rule: the same unit, two aliases of one unit (adet and piece,
    /// porsiyon and portion, paket and pack, koli and box), or two known units of one physical dimension (mass,
    /// volume). Other Count units have no physical ratio, so two different ones need a rule.
    /// </summary>
    bool HasStandardConversion(string fromUnitCode, string toUnitCode);

    /// <summary>
    /// True when the same unit is on both sides (known or not), or when a conversion between two KNOWN units exists:
    /// <see cref="HasStandardConversion"/>, or an operator rule registered with <see cref="RegisterConversion"/> in
    /// either direction. The single check that
    /// production, orders and cost snapshots use before converting a recipe or stock quantity.
    /// </summary>
    bool HasDefinedConversion(string fromUnitCode, string toUnitCode);

    /// <summary>
    /// V1-RMD-319 (independent 2026-09-26 audit, finding K7): was concrete-<see cref="UnitConverter"/>-only
    /// before this fix, so every caller holding the interface (every DI consumer in this codebase - the
    /// established convention is to inject <see cref="IUnitConverter"/>, never the concrete type) had no
    /// way to register a custom conversion at all, even once the DI lifetime became Singleton. Registers a
    /// bidirectional custom conversion rule (a bridge between two units the built-in dimension table does
    /// not otherwise relate) that <see cref="Convert"/>/<see cref="TryConvert"/> then honour.
    /// </summary>
    void RegisterConversion(string fromUnitCode, string toUnitCode, decimal factor);

    /// <summary>
    /// Marks a stored conversion row that the runtime refused to load (it contradicts another row, or the aliases
    /// made it contradict itself). Its spelled pair and its canonical pair are then undefined for
    /// <see cref="HasDefinedConversion"/>, so no quantity is converted through them.
    /// </summary>
    void RefuseStoredConversion(string fromUnitCode, string toUnitCode);

    /// <summary>True when the spelled pair or its canonical pair was refused by <see cref="RefuseStoredConversion"/> and not corrected since.</summary>
    bool IsRefusedConversion(string fromUnitCode, string toUnitCode);
}
