using Dyrepermen.Application.Dtos;

namespace Dyrepermen.Application.Interfaces;

public interface IKontoService
{
    /// <summary>
    /// Alle data husstanden eier, som JSON. Tilbys for sletting - kostnaden
    /// er lav, angrefristen er null.
    /// </summary>
    Task<string> EksporterJson(int brukerId, CancellationToken ct);

    /// <summary>
    /// Sletter brukerraden og avidentifiserer alt vedkommende har
    /// registrert. Personopplysninger slettes; husstandens data bestar.
    ///
    /// En kaskadesletting fra brukeren ville tatt med seg hele
    /// vekthistorikken til hunden fordi det tilfeldigvis var denne personen
    /// som registrerte malingene. Se plan kapittel 12.5.
    /// </summary>
    Task<SlettResultat> SlettBruker(
        int brukerId,
        string passord,
        bool bekreftetSletteHusstand,
        CancellationToken ct);

    /// <summary>
    /// Brukerens eget telefonnummer, eller null. Fylles inn pa
    /// savnet-plakaten, der noen skal kunne ringe.
    /// </summary>
    Task<string?> HentTelefon(int brukerId, CancellationToken ct);

    /// <summary>
    /// Lagrer telefonnummeret. Tomt fjerner det. False betyr at brukeren ikke
    /// finnes.
    /// </summary>
    Task<bool> LagreTelefon(int brukerId, string? telefon, CancellationToken ct);

    /// <summary>
    /// Hva slettingen forer til: om husstanden forsvinner, og med hvor mange
    /// dyr. SisteBeboerI er navnene pa husstander som ville statt igjen med
    /// bare gjester - er den ikke tom, kan kontoen ikke slettes enna.
    /// </summary>
    Task<(bool ErSisteMedlem, int AntallDyr, IReadOnlyList<string> SisteBeboerI)>
        Slettekonsekvens(int brukerId, CancellationToken ct);
}
