using System.Net;
using Dyrepermen.Domain.Entities;
using Dyrepermen.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Dyrepermen.Integration.Tests;

/// <summary>
/// Kontosletting over HTTP, gjennom den felles slettemetoden som ogsa
/// rydder demoer. Se ADR 0015 avsnitt 6.
/// </summary>
[Collection(Databasesamling.Navn)]
public sealed class KontoslettingTester : IAsyncLifetime
{
    private readonly DatabaseFixture _fixture;
    private Appfabrikk _app = null!;

    public KontoslettingTester(DatabaseFixture fixture) => _fixture = fixture;

    public Task InitializeAsync()
    {
        _app = new Appfabrikk(_fixture.Tilkobling);
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        _app.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Konto_med_handlelistevare_pa_et_dyr_kan_slettes()
    {
        // Handlelisten peker pa dyret med RESTRICT. Ble dyrene slettet for
        // handlelisten, stoppet fremmednokkelen hele slettingen.
        var epost = $"slett-{Guid.NewGuid():N}@example.test";
        var klient = await Testoppsett.InnloggetKlient(_app, epost);
        var dyrId = await Testoppsett.NyttDyr(klient);

        int husstandId;
        await using (var db = _fixture.LagContext(husstandId: 0))
        {
            husstandId = await db.Dyr.IgnoreQueryFilters()
                .Where(d => d.Id == dyrId)
                .Select(d => d.HusstandId)
                .SingleAsync();

            db.Handleliste.Add(new Handleliste
            {
                HusstandId = husstandId,
                DyrId = dyrId,
                Tekst = "Tørrfôr",
                OpprettetDato = DateOnly.FromDateTime(DateTime.Today)
            });
            await db.SaveChangesAsync();
        }

        var svar = await klient.Post("/konto/slett", new Dictionary<string, string>
        {
            ["Slett.Passord"] = "Passord123",
            ["Slett.Bekreftelse"] = "SLETT",
            ["Slett.BekrefterHusstandsletting"] = "true"
        }, tokenFra: "/konto");

        Assert.True(
            Skjemaklient.GikkGjennom(svar),
            $"Kontoen ble ikke slettet: {await Skjemaklient.Feilmeldinger(svar)}");

        await using var etter = _fixture.LagContext(husstandId: 0);

        Assert.False(await etter.Users.AnyAsync(
            u => u.NormalizedEmail == epost.ToUpperInvariant()));
        Assert.False(await etter.Husstand.AnyAsync(h => h.Id == husstandId));
    }

    private async Task<int> HusstandTil(string epost)
    {
        await using var db = _fixture.LagContext(husstandId: 0);
        return await db.Husstandsmedlemskap
            .Where(m => m.Bruker.Email == epost)
            .Select(m => m.HusstandId)
            .SingleAsync();
    }

    private async Task<int> LeggTil(int husstandId, Husstandsrolle rolle)
    {
        await using var db = _fixture.LagContext(husstandId: 0);
        var medlemskap = new Husstandsmedlemskap
        {
            HusstandId = husstandId,
            Rolle = rolle,
            Bruker = new Bruker
            {
                Visningsnavn = "Medlem",
                UserName = $"medlem-{Guid.NewGuid():N}",
                SecurityStamp = Guid.NewGuid().ToString()
            }
        };
        db.Husstandsmedlemskap.Add(medlemskap);
        await db.SaveChangesAsync();
        return medlemskap.BrukerId;
    }

    /// <summary>
    /// Tokenet hentes fra innstillingene: er slettingen sperret, viser
    /// kontosiden ikke skjemaet, og serveren skal si nei likevel.
    /// </summary>
    private static Task<HttpResponseMessage> Slett(
        Skjemaklient klient, bool bekreftHusstand = false)
        => klient.Post("/konto/slett", new Dictionary<string, string>
        {
            ["Slett.Passord"] = "Passord123",
            ["Slett.Bekreftelse"] = "SLETT",
            ["Slett.BekrefterHusstandsletting"] = bekreftHusstand ? "true" : "false"
        }, tokenFra: "/innstillinger");

    private async Task<bool> Finnes(string epost)
    {
        await using var db = _fixture.LagContext(husstandId: 0);
        return await db.Users.AnyAsync(u => u.Email == epost);
    }

    /// <summary>
    /// Gjester kan verken endre innstillinger eller legge til medlemmer. Star
    /// de igjen alene, er husstanden last for alltid. Se ADR 0021.
    /// </summary>
    [Fact]
    public async Task Siste_beboer_kan_ikke_slette_kontoen_mens_gjestene_er_igjen()
    {
        var epost = $"siste-{Guid.NewGuid():N}@example.test";
        var klient = await Testoppsett.InnloggetKlient(_app, epost);
        var husstandId = await HusstandTil(epost);
        var gjestId = await LeggTil(husstandId, Husstandsrolle.Gjest);

        // Siden sier fra for noen skriver passordet sitt.
        var side = WebUtility.HtmlDecode(
            await (await klient.Hent("/konto")).Content.ReadAsStringAsync());
        Assert.Contains("Du er eneste beboer i Testhusstanden.", side);
        Assert.DoesNotContain("Slett.Passord", side);

        // Avkrysningen for a slette husstanden hjelper ikke. Den gjelder nar
        // man er alene, og gjestene har ikke samtykket til noe.
        var svar = await Slett(klient, bekreftHusstand: true);

        Assert.Equal(HttpStatusCode.OK, svar.StatusCode);
        Assert.Contains("eneste beboer", await Skjemaklient.Feilmeldinger(svar));
        Assert.True(await Finnes(epost));

        // Utveien meldingen peker pa: uten gjester er hun eneste medlem, og
        // den vanlige slettingen gjelder.
        var fjernet = await klient.Post(
            $"/innstillinger/medlem/{gjestId}/fjern", [], tokenFra: "/innstillinger");
        Assert.True(Skjemaklient.GikkGjennom(fjernet));

        Assert.True(Skjemaklient.GikkGjennom(await Slett(klient, bekreftHusstand: true)));
        Assert.False(await Finnes(epost));
    }

    [Fact]
    public async Task Beboer_kan_slette_kontoen_nar_en_annen_beboer_blir_igjen()
    {
        var epost = $"en-av-to-{Guid.NewGuid():N}@example.test";
        var klient = await Testoppsett.InnloggetKlient(_app, epost);
        var husstandId = await HusstandTil(epost);
        await LeggTil(husstandId, Husstandsrolle.Gjest);
        await LeggTil(husstandId, Husstandsrolle.Beboer);

        Assert.True(Skjemaklient.GikkGjennom(await Slett(klient)));

        Assert.False(await Finnes(epost));
        await using var db = _fixture.LagContext(husstandId: 0);
        Assert.Equal(2, await db.Husstandsmedlemskap.CountAsync(m => m.HusstandId == husstandId));
    }

    /// <summary>
    /// A vaere gjest et annet sted stopper ingenting: den husstanden har sin
    /// egen beboer.
    /// </summary>
    [Fact]
    public async Task Gjest_i_en_annen_husstand_kan_slette_kontoen()
    {
        var epost = $"gjest-{Guid.NewGuid():N}@example.test";
        var klient = await Testoppsett.InnloggetKlient(_app, epost);

        var annen = await _fixture.OpprettHusstand("Naboen");
        await LeggTil(annen, Husstandsrolle.Beboer);

        await using (var db = _fixture.LagContext(husstandId: 0))
        {
            db.Husstandsmedlemskap.Add(new Husstandsmedlemskap
            {
                HusstandId = annen,
                BrukerId = await db.Users.Where(u => u.Email == epost)
                    .Select(u => u.Id).SingleAsync(),
                Rolle = Husstandsrolle.Gjest
            });
            await db.SaveChangesAsync();
        }

        Assert.True(Skjemaklient.GikkGjennom(await Slett(klient, bekreftHusstand: true)));
        Assert.False(await Finnes(epost));
    }
}
