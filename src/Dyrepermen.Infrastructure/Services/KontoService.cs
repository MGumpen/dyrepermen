using System.Text.Json;
using Dyrepermen.Application.Dtos;
using Dyrepermen.Application.Extensions;
using Dyrepermen.Application.Interfaces;
using Dyrepermen.Domain.Entities;
using Dyrepermen.Domain.Enums;
using Dyrepermen.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dyrepermen.Infrastructure.Services;

public sealed class KontoService : IKontoService
{
    private static readonly JsonSerializerOptions Format = new()
    {
        WriteIndented = true,
        // Uten denne blir casingen blandet: nokler jeg navngir selv blir sma,
        // mens egenskaper fra entitetene beholder PascalCase. Et eksportformat
        // skal vaere konsistent - noen skal kunne lese det om fem ar.
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        // Norske tegn skal staa som seg selv, ikke som å.
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder
            .UnsafeRelaxedJsonEscaping
    };

    private readonly DyrepermenDbContext _db;
    private readonly IHusstandContext _husstand;
    private readonly UserManager<Bruker> _brukere;
    private readonly ILogger<KontoService> _log;

    public KontoService(
        DyrepermenDbContext db,
        IHusstandContext husstand,
        UserManager<Bruker> brukere,
        ILogger<KontoService> log)
    {
        _db = db;
        _husstand = husstand;
        _brukere = brukere;
        _log = log;
    }

    public async Task<string> EksporterJson(int brukerId, CancellationToken ct)
    {
        var husstandId = _husstand.HusstandId;

        var data = new
        {
            eksportert = DateTimeOffset.UtcNow,

            // Brukerens egne opplysninger. Telefonnummeret star bare her, ikke
            // under medlemmer - andre medlemmers nummer er ikke denne brukerens
            // data a eksportere.
            meg = await _db.Users
                .Where(u => u.Id == brukerId)
                .Select(u => new { u.Visningsnavn, u.Email, Telefon = u.PhoneNumber })
                .SingleOrDefaultAsync(ct),
            husstand = await _db.Husstand
                .Where(h => h.Id == husstandId)
                .Select(h => new { h.Navn, h.OpprettetDato })
                .SingleOrDefaultAsync(ct),

            medlemmer = await _db.Husstandsmedlemskap
                .Where(m => m.HusstandId == husstandId)
                .Select(m => new
                {
                    m.Bruker.Visningsnavn,
                    m.Bruker.Email,
                    Rolle = m.Rolle.ToString()
                })
                .ToListAsync(ct),

            // Notatene er ogsa husstandens data, og skal med i eksporten.
            notater = await _db.Informasjon
                .OrderBy(i => i.Tittel)
                .Select(i => new
                {
                    i.Tittel,
                    i.Tekst,
                    Dyr = i.Dyr == null ? null : i.Dyr.Navn,
                    i.OpprettetDato
                })
                .ToListAsync(ct),

            // IgnoreQueryFilters pa Dyr: eksporten skal ogsa inneholde
            // deaktiverte dyr. Historikken om et dyr som er gatt bort er
            // nettopp det brukeren vil ha med seg.
            dyr = await _db.Dyr
                .IgnoreQueryFilters()
                .Where(d => d.HusstandId == husstandId)
                .Select(d => new
                {
                    d.Navn,
                    Art = d.Art.ToString(),
                    Kjonn = d.Kjonn.ToString(),
                    d.Rase,
                    d.Fodselsdato,
                    d.ChipNr,
                    d.RegNrNkk,
                    d.Kastrert,
                    d.Farge,
                    d.Kjennetegn,
                    d.Aktiv,
                    vekter = d.Vekter
                        .OrderBy(v => v.Dato)
                        .Select(v => new { v.Dato, v.VektGram }),
                    behandlinger = d.Behandlinger
                        .OrderBy(b => b.Dato)
                        .Select(b => new
                        {
                            Type = b.Type.ToString(),
                            b.Preparat,
                            b.Styrke,
                            b.Dato,
                            b.NesteDato,
                            b.Notat,
                            b.AntallDager,
                            b.GangerPerDag,
                            doser = b.Doser.OrderBy(x => x.GittTid).Select(x => x.GittTid)
                        }),
                    medisiner = d.Medisiner
                        .OrderBy(m => m.StartDato)
                        .Select(m => new
                        {
                            m.Navn,
                            m.Dose,
                            m.IntervallTimer,
                            m.StartDato,
                            m.SluttDato,
                            m.AvsluttetTid,
                            doser = m.Doser.OrderBy(x => x.GittTid).Select(x => x.GittTid)
                        }),
                    forplaner = d.Forplaner
                        .OrderBy(f => f.OpprettetDato)
                        .Select(f => new
                        {
                            Metode = f.Metode.ToString(),
                            f.ProsentTidels,
                            f.GramPerDag,
                            f.VektdelAndelProsent,
                            f.AntallMaltider,
                            f.Fornavn,
                            f.FornavnAlder,
                            f.Notat,
                            f.Aktiv,
                            f.OpprettetDato,
                            f.EndretDato,
                            torrtrinn = f.Tabelltrinn
                                .OrderBy(t => t.AlderMnd)
                                .Select(t => new { t.AlderMnd, t.GramPerDag })
                        })
                })
                .ToListAsync(ct)
        };

        _log.LogInformation("Dataeksport kjort av {BrukerId}", brukerId);

        return JsonSerializer.Serialize(data, Format);
    }

    /// <summary>
    /// Husstander der brukeren er eneste beboer, men ikke eneste medlem. Etter
    /// slettingen ville bare gjestene statt igjen, og de kan verken endre
    /// innstillinger, legge til medlemmer eller slette husstanden. Samme regel
    /// som i HusstandService.FjernMedlem.
    /// </summary>
    private IQueryable<Husstandsmedlemskap> SisteBeboerMedGjester(int brukerId)
        => _db.Husstandsmedlemskap
            .Where(m => m.BrukerId == brukerId && m.Rolle == Husstandsrolle.Beboer)
            .Where(m => m.Husstand.Medlemskap.Count > 1)
            .Where(m => !m.Husstand.Medlemskap.Any(
                a => a.BrukerId != brukerId && a.Rolle == Husstandsrolle.Beboer));

    public async Task<(bool ErSisteMedlem, int AntallDyr, IReadOnlyList<string> SisteBeboerI)>
        Slettekonsekvens(int brukerId, CancellationToken ct)
    {
        var sisteBeboerI = await SisteBeboerMedGjester(brukerId)
            .Select(m => m.Husstand.Navn)
            .OrderBy(navn => navn)
            .ToListAsync(ct);

        // Husstander der denne brukeren er ENESTE medlem forsvinner ved
        // sletting. Er hun bare gjest hos noen andre, rores ikke den.
        var alene = await _db.Husstandsmedlemskap
            .Where(m => m.BrukerId == brukerId)
            .Where(m => m.Husstand.Medlemskap.Count == 1)
            .Select(m => m.HusstandId)
            .ToListAsync(ct);

        if (alene.Count == 0)
        {
            return (false, 0, sisteBeboerI);
        }

        var dyr = await _db.Dyr
            .IgnoreQueryFilters()
            .CountAsync(d => alene.Contains(d.HusstandId), ct);

        return (true, dyr, sisteBeboerI);
    }

    public async Task<string?> HentTelefon(int brukerId, CancellationToken ct)
        => await _db.Users
            .Where(u => u.Id == brukerId)
            .Select(u => u.PhoneNumber)
            .SingleOrDefaultAsync(ct);

    public async Task<bool> LagreTelefon(
        int brukerId, string? telefon, CancellationToken ct)
    {
        var bruker = await _brukere.FindByIdAsync(brukerId.ToString());
        if (bruker is null)
        {
            return false;
        }

        // Gjennom UserManager, ikke rett i tabellen: den nullstiller ogsa
        // "bekreftet"-flagget og sikkerhetsstempelet, slik Identity forventer
        // nar nummeret endres.
        var resultat = await _brukere.SetPhoneNumberAsync(bruker, telefon.TomTilNull());

        // Bruker-ID, aldri nummeret. Se CLAUDE.md om hva som ikke logges.
        _log.LogInformation("Telefonnummer endret for bruker {BrukerId}", brukerId);

        return resultat.Succeeded;
    }

    public async Task<SlettResultat> SlettBruker(
        int brukerId,
        string passord,
        bool bekreftetSletteHusstand,
        CancellationToken ct)
    {
        var bruker = await _db.Users.SingleAsync(u => u.Id == brukerId, ct);

        // Enheten kan sta ulast. Vedvarende innlogging i 30 dager gjor dette
        // viktigere, ikke mindre viktig. Se plan kapittel 12.5.
        if (!await _brukere.CheckPasswordAsync(bruker, passord))
        {
            return SlettResultat.FeilPassord;
        }

        // For bekreftelsen av husstandsletting: avkrysningen gjelder nar man
        // er alene. Her er det andre som mister noe, og da ma beboeren selv
        // rydde opp forst - gi husstanden videre eller fjerne gjestene.
        if (await SisteBeboerMedGjester(brukerId).AnyAsync(ct))
        {
            return SlettResultat.SisteBeboerMedGjester;
        }

        // Husstander der hun er eneste medlem. De blir utilgjengelige for
        // alltid hvis de blir staende uten medlemmer, sa de slettes med.
        var alene = await _db.Husstandsmedlemskap
            .Where(m => m.BrukerId == brukerId)
            .Where(m => m.Husstand.Medlemskap.Count == 1)
            .Select(m => m.HusstandId)
            .ToListAsync(ct);

        if (alene.Count > 0 && !bekreftetSletteHusstand)
        {
            return SlettResultat.MaBekrefteHusstandsletting;
        }

        // Samme sletting som demooppryddingen bruker. Se Brukersletting.
        var husstander = await _db.SlettBrukere([brukerId], ct);

        // Logg bruker-ID, aldri e-postadressen.
        _log.LogInformation(
            "Bruker {BrukerId} slettet permanent. Husstander slettet: {Antall}",
            brukerId, husstander);

        return SlettResultat.Ok;
    }
}
