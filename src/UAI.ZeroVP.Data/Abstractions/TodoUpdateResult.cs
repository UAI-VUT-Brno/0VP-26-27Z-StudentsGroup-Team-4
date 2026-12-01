namespace UAI.ZeroVP.Data.Abstractions;

/// <summary>
/// Výsledek aktualizace s optimistickou souběžností (<see cref="ITodoRepository.UpdateAsync(UAI.ZeroVP.Data.Entities.TodoItem, int, System.Threading.CancellationToken)"/>).
/// Oproti prostému <c>bool</c> rozlišuje, proč se zápis neprovedl - chybějící záznam od
/// konfliktu verzí, aby je volající (API vrstva) mohl promítnout do různých stavových kódů
/// (404 vs. 409).
/// </summary>
public enum TodoUpdateResult
{
    /// <summary>Úkol byl aktualizován a jeho verze zvýšena o jedna.</summary>
    Updated,

    /// <summary>Úkol se zadaným identifikátorem neexistuje.</summary>
    NotFound,

    /// <summary>Uložená verze se liší od očekávané; nic se nezměnilo.</summary>
    VersionConflict,
}
