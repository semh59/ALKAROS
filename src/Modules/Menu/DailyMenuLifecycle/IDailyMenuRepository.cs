namespace ALKAROS.Menu.DailyMenuLifecycle;

public interface IDailyMenuRepository
{
    Task InsertAsync(DailyMenu menu, CancellationToken ct = default);
    Task<DailyMenu?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<DailyMenu?> GetByBusinessDateAsync(DateOnly businessDate, CancellationToken ct = default);
    /// <summary>Writes the menu only while the stored row version still equals <paramref name="expectedRowVersion"/>; otherwise throws <see cref="DailyMenuConcurrencyException"/>.</summary>
    Task UpdateAsync(DailyMenu menu, int expectedRowVersion, CancellationToken ct = default);
    Task<IReadOnlyList<DailyMenu>> GetAllAsync(CancellationToken ct = default);
}
