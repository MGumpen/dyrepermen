using System.Net;
using Dyrepermen.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Dyrepermen.Integration.Tests;

/// <summary>
/// "Gi mat" nar planen ikke kan regne ut en porsjon. Maltidet er gitt uansett,
/// og skal i loggen - uten mengde.
/// </summary>
[Collection(Databasesamling.Navn)]
public sealed class GiMatTester : IAsyncLifetime
{
    private readonly DatabaseFixture _fixture;
    private Appfabrikk _app = null!;

    public GiMatTester(DatabaseFixture fixture) => _fixture = fixture;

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

    [Theory]
    [InlineData(Formetode.Tabell)]
    [InlineData(Formetode.Prosent)]
    public async Task Maltid_uten_utregnet_porsjon_logges_uten_mengde(Formetode metode)
    {
        // Testdyret har verken fodselsdato eller vekt, sa ingen av metodene
        // har noe a regne av.
        var klient = await Testoppsett.InnloggetKlient(_app);
        var dyrId = await Testoppsett.NyttDyr(klient);
        await Testoppsett.SlaPaForingslogg(klient, dyrId);

        var plan = await klient.Post($"/dyr/{dyrId}/forplan", new Dictionary<string, string>
        {
            ["Metode"] = metode.ToString(),
            ["Prosent"] = metode == Formetode.Prosent ? "2,5" : "",
            ["Trinn[0].AlderMnd"] = metode == Formetode.Tabell ? "2" : "",
            ["Trinn[0].GramPerDag"] = metode == Formetode.Tabell ? "200" : ""
        });
        Assert.True(Skjemaklient.GikkGjennom(plan), await Skjemaklient.Feilmeldinger(plan));

        var svar = await klient.PostHtmx($"/dashbord/mat/{dyrId}", tokenFra: "/");

        Assert.Equal(HttpStatusCode.OK, svar.StatusCode);

        await using (var db = _fixture.LagContext(husstandId: 0))
        {
            var foring = await db.Foring.IgnoreQueryFilters()
                .SingleAsync(f => f.DyrId == dyrId);
            Assert.Null(foring.MengdeGram);
        }

        // Foringssiden foreslar heller ikke en mengde den ikke kan regne ut.
        var felter = Skjemaleser.FelterISkjemaMed(
            await (await klient.Hent($"/dyr/{dyrId}/foring")).Content.ReadAsStringAsync(),
            "mengdeGram");
        Assert.Equal("", felter.Single(f => f.Navn == "mengdeGram").Verdi);
    }
}
