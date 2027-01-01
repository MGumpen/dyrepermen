using System.Net;
using Dyrepermen.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Dyrepermen.Integration.Tests;

/// <summary>
/// Sender skjemaene slik nettleseren gjor, med alle feltene som star i
/// HTML-en. Se <see cref="Skjemaleser"/>.
/// </summary>
[Collection(Databasesamling.Navn)]
public sealed class SkjemafeltTester : IAsyncLifetime
{
    private readonly DatabaseFixture _fixture;
    private Appfabrikk _app = null!;

    public SkjemafeltTester(DatabaseFixture fixture) => _fixture = fixture;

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

    private static async Task<string> Html(Skjemaklient klient, string sti)
    {
        var svar = await klient.Hent(sti);
        Assert.True(svar.StatusCode == HttpStatusCode.OK, $"{sti} ga {svar.StatusCode}");
        return await svar.Content.ReadAsStringAsync();
    }

    private static async Task LagreForplan(
        Skjemaklient klient, int dyrId, string handling,
        params (string Navn, string Verdi)[] utfylt)
    {
        var felter = Skjemaleser.FelterISkjemaMed(
            await Html(klient, $"/dyr/{dyrId}/forplan"), "Ny.Metode");

        foreach (var (navn, verdi) in utfylt)
        {
            felter.FyllUt(navn, verdi);
        }

        var svar = await klient.PostFelter(handling, felter.SomPost());

        Assert.True(
            Skjemaklient.GikkGjennom(svar),
            $"Forplanen ble ikke lagret: {await Skjemaklient.Feilmeldinger(svar)}");
    }

    private async Task<(Formetode Metode, int? Prosent, int? Gram, string? Fornavn)> AktivPlan(
        int dyrId)
    {
        await using var db = _fixture.LagContext(husstandId: 0);
        var plan = await db.Forplan.IgnoreQueryFilters()
            .SingleAsync(f => f.DyrId == dyrId && f.Aktiv);

        return (plan.Metode, plan.ProsentTidels, plan.GramPerDag, plan.Fornavn);
    }

    /// <summary>
    /// Skjemaet hadde ett prosentfelt for innblanding og ett for
    /// prosentmetoden. Begge ble sendt, det tomme forst, og planen ble avvist
    /// med "Skriv inn en prosentsats." uansett hva brukeren skrev.
    /// </summary>
    [Fact]
    public async Task Ny_prosentplan_kan_lagres_fra_skjemaet()
    {
        var klient = await Testoppsett.InnloggetKlient(_app);
        var dyrId = await Testoppsett.NyttDyr(klient);

        await LagreForplan(klient, dyrId, $"/dyr/{dyrId}/forplan",
            ("Ny.Metode", nameof(Formetode.Prosent)),
            ("Ny.Prosent", "2,5"),
            ("Ny.Fornavn", "Tørrfôr voksen"));

        Assert.Equal((Formetode.Prosent, 25, null, "Tørrfôr voksen"), await AktivPlan(dyrId));
    }

    /// <summary>
    /// Den stille varianten: et skjema fylt ut fra en eksisterende plan
    /// sendte den GAMLE satsen forst. Siden svarte "Fôrplanen er oppdatert."
    /// og dyret fikk samme mengde som for.
    /// </summary>
    [Fact]
    public async Task Endret_prosent_og_fornavn_blir_lagret()
    {
        var klient = await Testoppsett.InnloggetKlient(_app);
        var dyrId = await Testoppsett.NyttDyr(klient);
        await OpprettPlan(klient, dyrId, Formetode.Prosent, ("Prosent", "2,0"), ("Fornavn", "Gammelt"));

        await LagreForplan(klient, dyrId, $"/dyr/{dyrId}/forplan/rediger",
            ("Ny.Prosent", "3,5"),
            ("Ny.Fornavn", "Nytt"));

        Assert.Equal((Formetode.Prosent, 35, null, "Nytt"), await AktivPlan(dyrId));
    }

    [Fact]
    public async Task Endret_fornavn_pa_en_gramplan_blir_lagret()
    {
        var klient = await Testoppsett.InnloggetKlient(_app);
        var dyrId = await Testoppsett.NyttDyr(klient);
        await OpprettPlan(klient, dyrId, Formetode.Gram, ("GramPerDag", "320"), ("Fornavn", "Gammelt"));

        await LagreForplan(klient, dyrId, $"/dyr/{dyrId}/forplan/rediger",
            ("Ny.Fornavn", "Nytt"));

        Assert.Equal((Formetode.Gram, null, 320, "Nytt"), await AktivPlan(dyrId));
    }

    private static async Task OpprettPlan(
        Skjemaklient klient, int dyrId, Formetode metode,
        params (string Navn, string Verdi)[] felter)
    {
        var post = felter.ToDictionary(f => f.Navn, f => f.Verdi);
        post["Metode"] = metode.ToString();

        var svar = await klient.Post($"/dyr/{dyrId}/forplan", post);
        Assert.True(Skjemaklient.GikkGjennom(svar), await Skjemaklient.Feilmeldinger(svar));
    }

    /// <summary>
    /// Holder seg selv i orden: et nytt skjema med samme feil stoppes her.
    /// Skjulte felter er unntatt. Tag-hjelperen legger selv et skjult felt
    /// med samme navn bak hver avkrysning.
    /// </summary>
    [Fact]
    public async Task Ingen_skjema_har_to_felter_med_samme_navn()
    {
        var klient = await Testoppsett.InnloggetKlient(_app);
        var dyrId = await Testoppsett.NyttDyr(klient);
        await Testoppsett.SlaPaForingslogg(klient, dyrId);

        string[] sider =
        [
            "/", "/dyr/ny", $"/dyr/{dyrId}", $"/dyr/{dyrId}/rediger",
            $"/dyr/{dyrId}/vekt", $"/dyr/{dyrId}/forplan", $"/dyr/{dyrId}/foring",
            $"/dyr/{dyrId}/medisin", $"/dyr/{dyrId}/behandling", "/handleliste",
            "/veterinar/ny", "/veterinar/time/ny", "/forsikring", "/informasjon",
            "/innstillinger", "/konto", "/kontakt"
        ];

        var dobbelt = new List<string>();

        foreach (var side in sider)
        {
            foreach (var skjema in Skjemaleser.Skjemaer(await Html(klient, side)))
            {
                dobbelt.AddRange(Skjemaleser.Felter(skjema)
                    .Where(f => f.Type is not ("hidden" or "checkbox" or "radio"))
                    .GroupBy(f => f.Navn)
                    .Where(g => g.Count() > 1)
                    .Select(g => $"{side}: {g.Key}"));
            }
        }

        Assert.True(
            dobbelt.Count == 0,
            "Serveren leser bare det forste av to felter med samme navn:\n  "
            + string.Join("\n  ", dobbelt));
    }
}
