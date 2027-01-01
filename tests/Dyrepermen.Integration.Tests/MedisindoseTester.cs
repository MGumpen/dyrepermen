using Dyrepermen.Application.Dtos;
using Dyrepermen.Application.Extensions;
using Dyrepermen.Domain.Entities;
using Dyrepermen.Domain.Enums;
using Dyrepermen.Infrastructure.Persistence;
using Dyrepermen.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dyrepermen.Integration.Tests;

/// <summary>
/// Dobbeltdoseringssjekken pa medisiner nar flere trykker samtidig. Samme
/// las som pa kurene, se <see cref="KurdoseTester"/>.
/// </summary>
[Collection(Databasesamling.Navn)]
public sealed class MedisindoseTester
{
    private const int Samtidige = 8;

    private readonly DatabaseFixture _fixture;

    public MedisindoseTester(DatabaseFixture fixture) => _fixture = fixture;

    private async Task<(int Dyr, int Medisin)> NyMedisin(int husstand, int intervall)
    {
        await using var db = _fixture.LagContext(husstand);

        var dyr = new Dyr
        {
            HusstandId = husstand,
            Navn = "Luna",
            Art = Art.Hund,
            Kjonn = Kjonn.Tispe
        };
        db.Dyr.Add(dyr);
        await db.SaveChangesAsync();

        var medisin = new Medisin
        {
            DyrId = dyr.Id,
            Navn = "Metacam",
            Dose = "1 ml",
            IntervallTimer = intervall,
            StartDato = Tidssone.Idag(DateTimeOffset.UtcNow)
        };
        db.Medisin.Add(medisin);
        await db.SaveChangesAsync();

        return (dyr.Id, medisin.Id);
    }

    /// <summary>
    /// Hver tjeneste har sin egen tilkobling, apnet for startskuddet, slik to
    /// telefoner i samme husstand ville hatt.
    /// </summary>
    private async Task<DoseResultat[]> TrykkSamtidig(int husstand, int dyrId, int medisinId)
    {
        var kontekster = Enumerable.Range(0, Samtidige)
            .Select(_ => _fixture.LagContext(husstand))
            .ToList();

        try
        {
            foreach (var db in kontekster)
            {
                await db.Database.OpenConnectionAsync();
            }

            var start = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously);

            async Task<DoseResultat> Trykk(DyrepermenDbContext db)
            {
                await start.Task;
                return await new MedisinService(db, NullLogger<MedisinService>.Instance)
                    .LoggDose(dyrId, medisinId, null, bekreftet: false, default);
            }

            var trykk = kontekster.Select(Trykk).ToList();
            start.SetResult();
            return await Task.WhenAll(trykk);
        }
        finally
        {
            foreach (var db in kontekster)
            {
                await db.DisposeAsync();
            }
        }
    }

    [Fact]
    public async Task Samtidige_trykk_gir_bare_en_dose_nar_medisinen_har_intervall()
    {
        var h = await _fixture.OpprettHusstand("Samtidig medisin");
        var (dyrId, medisinId) = await NyMedisin(h, intervall: 24);

        var svar = await TrykkSamtidig(h, dyrId, medisinId);

        // De andre skal fa varselet, ikke en feil: dosen kan vaere riktig a
        // gi, men det skal vaere et valg.
        Assert.Equal(1, svar.Count(s => s.Ok));
        Assert.Equal(Samtidige - 1, svar.Count(s => s.KreverBekreftelse));

        await using var etter = _fixture.LagContext(h);
        Assert.Equal(1, await etter.Dose.CountAsync(d => d.MedisinId == medisinId));
    }

    /// <summary>Intervall 0 er "ved behov". Der finnes ingen for tidlig.</summary>
    [Fact]
    public async Task Medisin_ved_behov_tar_imot_alle_dosene()
    {
        var h = await _fixture.OpprettHusstand("Ved behov");
        var (dyrId, medisinId) = await NyMedisin(h, intervall: 0);

        var svar = await TrykkSamtidig(h, dyrId, medisinId);

        Assert.All(svar, s => Assert.True(s.Ok));
    }
}
