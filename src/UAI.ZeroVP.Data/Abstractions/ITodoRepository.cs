using UAI.ZeroVP.Data.Entities;

namespace UAI.ZeroVP.Data.Abstractions;

/// <summary>
/// Kontrakt úložiště úkolů.
/// </summary>
public interface ITodoRepository
{
    /// <summary>Vrátí všechny úkoly, volitelně filtrované podle stavu dokončení a uživatele.</summary>
    Task<IReadOnlyList<TodoItem>> GetAllAsync(bool? isCompleted = null, string? userId = null, CancellationToken cancellationToken = default);

    /// <summary>Vrátí nedokončené úkoly s termínem před zadaným časem, volitelně filtrované podle uživatele.</summary>
    Task<IReadOnlyList<TodoItem>> GetOverdueAsync(DateTimeOffset asOfUtc, string? userId = null, CancellationToken cancellationToken = default);

    /// <summary>Vrátí úkol podle identifikátoru, nebo <c>null</c> pokud neexistuje.</summary>
    Task<TodoItem?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Uloží nový úkol a vrátí jeho výslednou podobu včetně přiděleného <c>Id</c>.</summary>
    Task<TodoItem> AddAsync(TodoItem item, CancellationToken cancellationToken = default);

    /// <summary>Uloží dávku úkolů jako atomickou operaci.</summary>
    Task<IReadOnlyList<TodoItem>> AddRangeAsync(IEnumerable<TodoItem> items, CancellationToken cancellationToken = default);

    /// <summary>
    /// Přepíše existující úkol, ale jen pokud se <paramref name="expectedVersion"/> shoduje
    /// s verzí aktuálně uloženou v úložišti (optimistická souběžnost, <c>architecture.md</c> §4.1).
    /// Volající posílá verzi, kterou naposledy přečetl - novou verzi si nevybírá, tu po úspěšné
    /// změně přidělí repozitář (<c>expectedVersion + 1</c>). Kontrola verze a zápis proběhnou
    /// jako jeden atomický krok, takže souběžná změna stejného úkolu mezi přečtením a zápisem
    /// skončí jako <see cref="TodoUpdateResult.VersionConflict"/>, a ne jako tiché "last write
    /// wins" přepsání (viz issue 0VP-T4-F13).
    /// </summary>
    /// <param name="item">
    /// Úkol v požadované výsledné podobě. Jeho <see cref="TodoItem.Version"/> se ignoruje -
    /// mapovací vrstva ho sem nekopíruje, novou verzi přiděluje výhradně repozitář.
    /// </param>
    /// <param name="expectedVersion">Verze, kterou volající naposledy přečetl a od té doby neměnil.</param>
    /// <param name="cancellationToken">Token pro zrušení operace.</param>
    /// <returns>
    /// <see cref="TodoUpdateResult.Updated"/> po úspěšném zápisu (verze uloženého záznamu je pak
    /// <c>expectedVersion + 1</c>), <see cref="TodoUpdateResult.NotFound"/> pokud úkol s daným
    /// <see cref="TodoItem.Id"/> neexistuje, nebo <see cref="TodoUpdateResult.VersionConflict"/>,
    /// pokud se uložená verze liší od <paramref name="expectedVersion"/> (nic se nezměnilo).
    /// </returns>
    Task<TodoUpdateResult> UpdateAsync(TodoItem item, int expectedVersion, CancellationToken cancellationToken = default);

    /// <summary>Smaže úkol. Vrací <c>false</c>, pokud záznam neexistuje.</summary>
    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Počet úkolů v úložišti.</summary>
    Task<int> CountAsync(CancellationToken cancellationToken = default);

    /// <summary>Načte úkoly z persistentního JSON souboru.</summary>
    Task LoadAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    /// <summary>Uloží úkoly do persistentního JSON souboru.</summary>
    Task SaveAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
