using System.ComponentModel.DataAnnotations;

namespace UAI.ZeroVP.DTO;

/// <summary>
/// Vstup pro úplnou aktualizaci úkolu (HTTP PUT /api/todos/{id}).
/// Jde o "full update" – neposlané hodnoty se přepíší výchozími.
/// </summary>
public sealed record UpdateTodoItemRequest
{
    /// <summary>
    /// Krátký název úkolu. Povinný, 1–200 znaků.
    /// <para>
    /// Bez klíčového slova <c>required</c> ze stejného důvodu jako
    /// u <see cref="CreateTodoItemRequest.Title"/>.
    /// </para>
    /// </summary>
    [Required(AllowEmptyStrings = false, ErrorMessage = "Název úkolu je povinný.")]
    [StringLength(200, MinimumLength = 1, ErrorMessage = "Název musí mít 1 až 200 znaků.")]
    public string Title { get; init; } = string.Empty;

    /// <summary>Volitelný popis, maximálně 1000 znaků.</summary>
    [StringLength(1000, ErrorMessage = "Popis smí mít nejvýše 1000 znaků.")]
    public string? Description { get; init; }

    /// <summary>Priorita úkolu.</summary>
    [EnumDataType(typeof(TodoPriority), ErrorMessage = "Neplatná hodnota priority.")]
    public TodoPriority Priority { get; init; } = TodoPriority.Normal;

    /// <summary>Příznak dokončení úkolu.</summary>
    public bool IsCompleted { get; init; }

    /// <summary>
    /// Volitelný identifikátor uživatele (jméno, ID nebo e-mail), maximálně 200 znaků.
    /// <para>
    /// Jde o úplnou aktualizaci (viz souhrn typu výše): vynechání tohoto pole, nebo poslání
    /// prázdné/jen mezerové hodnoty, úkol od uživatele odhlásí (<c>UserId</c> se nastaví na
    /// <c>null</c>). Pro zachování stávajícího přiřazení je potřeba poslat jeho aktuální hodnotu
    /// znovu.
    /// </para>
    /// </summary>
    [StringLength(200, ErrorMessage = "Identifikátor uživatele smí mít nejvýše 200 znaků.")]
    public string? UserId { get; init; }

    /// <summary>
    /// Verze úkolu, kterou klient naposledy přečetl (<see cref="TodoItemDto.Version"/>) a od té
    /// doby neměnil. Slouží k optimistické souběžnosti: pokud se liší od verze aktuálně uložené,
    /// API vrátí <c>409 Conflict</c> a nic se nezmění, místo aby tiše přepsalo změnu, kterou mezitím
    /// udělal někdo jiný (0VP-T4-F13).
    /// <para>
    /// Jako <c>int?</c>, aby šlo rozlišit úplně vynechané pole (chyba <c>400</c> z
    /// <see cref="RequiredAttribute"/>) od neplatné hodnoty 0 nebo méně.
    /// </para>
    /// </summary>
    [Required(ErrorMessage = "Verze úkolu (version) je povinná.")]
    [Range(1, int.MaxValue, ErrorMessage = "Verze úkolu (version) musí být kladné číslo.")]
    public int? Version { get; init; }
}
