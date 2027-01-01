namespace Dyrepermen.Application.Dtos;

public enum SlettResultat
{
    Ok,
    FeilPassord,
    MaBekrefteHusstandsletting,

    /// <summary>
    /// Brukeren er eneste beboer i en husstand som fortsatt har gjester.
    /// Ingen av dem kan styre den, sa slettingen stoppes. Se ADR 0021.
    /// </summary>
    SisteBeboerMedGjester
}
