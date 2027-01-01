using System.Net;
using System.Text.RegularExpressions;
using Dyrepermen.Domain.Entities;
using Dyrepermen.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Dyrepermen.Integration.Tests;

/// <summary>
/// Et navn skal aldri sta inne i javascript.
///
/// Razor HTML-koder apostrofen, men nettleseren dekoder attributtet for den
/// kjorer det. "D'Artagnan" ga derfor en skriptfeil, og da ble skjemaet sendt
/// uten sporsmal. Et navn skrevet for formalet kjorte som kode hos den som
/// trykket pa knappen. Teksten ligger i data-sporsmal, og handleren leser den.
/// </summary>
[Collection(Databasesamling.Navn)]
public sealed partial class BekreftelsesdialogTester : IAsyncLifetime
{
    private const string Navn = "D'Artagnan";

    private readonly DatabaseFixture _fixture;
    private Appfabrikk _app = null!;

    public BekreftelsesdialogTester(DatabaseFixture fixture) => _fixture = fixture;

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

    /// <summary>onclick="...", onsubmit="..." og htmx sin hx-on::hendelse="...".</summary>
    [GeneratedRegex("""\s(?:hx-)?on[a-z:-]+\s*=\s*"([^"]*)""" + "\"?", RegexOptions.IgnoreCase)]
    private static partial Regex Handlermonster();

    private static IEnumerable<string> Handlere(string html)
        => Handlermonster().Matches(html)
            .Select(m => WebUtility.HtmlDecode(m.Groups[1].Value));

    /// <summary>
    /// Holder seg selv i orden: gar gjennom alle visningene, sa en ny
    /// slettedialog ikke kan gjore samme feil.
    /// </summary>
    [Fact]
    public void Ingen_visning_setter_verdier_inn_i_en_handler()
    {
        var visninger = Path.Combine(Rot(), "src", "Dyrepermen.Web", "Views");

        var feil = Directory
            .EnumerateFiles(visninger, "*.cshtml", SearchOption.AllDirectories)
            .SelectMany(fil => Handlere(File.ReadAllText(fil))
                .Where(h => h.Contains('@'))
                .Select(h => $"{Path.GetRelativePath(visninger, fil)}: {h}"))
            .ToList();

        Assert.True(
            feil.Count == 0,
            "Legg teksten i data-sporsmal og les den med this.dataset.sporsmal:\n  "
            + string.Join("\n  ", feil));
    }

    [Fact]
    public async Task Dyrenavn_med_apostrof_star_i_sporsmalet_og_ikke_i_koden()
    {
        var klient = await Testoppsett.InnloggetKlient(_app);
        var dyrId = await Testoppsett.NyttDyr(klient, Navn);

        await SkalSporreTrygt(klient, $"/dyr/{dyrId}/rediger", $"Deaktivere {Navn}?");
    }

    /// <summary>
    /// Den alvorligste av dem: visningsnavnet velger medlemmet selv, og det
    /// er beboeren som trykker "Fjern".
    /// </summary>
    [Fact]
    public async Task Medlemsnavn_med_apostrof_star_i_sporsmalet_og_ikke_i_koden()
    {
        var epost = $"dialog-{Guid.NewGuid():N}@example.test";
        var klient = await Testoppsett.InnloggetKlient(_app, epost);

        await using (var db = _fixture.LagContext(husstandId: 0))
        {
            var husstandId = await db.Husstandsmedlemskap
                .Where(m => m.Bruker.Email == epost)
                .Select(m => m.HusstandId)
                .SingleAsync();

            db.Husstandsmedlemskap.Add(new Husstandsmedlemskap
            {
                HusstandId = husstandId,
                Rolle = Husstandsrolle.Gjest,
                Bruker = new Bruker
                {
                    Visningsnavn = Navn,
                    UserName = $"gjest-{Guid.NewGuid():N}",
                    SecurityStamp = Guid.NewGuid().ToString()
                }
            });
            await db.SaveChangesAsync();
        }

        await SkalSporreTrygt(klient, "/innstillinger", $"Fjerne {Navn}?");
    }

    private static async Task SkalSporreTrygt(
        Skjemaklient klient, string sti, string sporsmal)
    {
        var html = await (await klient.Hent(sti)).Content.ReadAsStringAsync();

        Assert.Contains(
            $"data-sporsmal=\"{sporsmal}\"", WebUtility.HtmlDecode(html));
        Assert.DoesNotContain(Handlere(html), h => h.Contains(Navn));
    }

    /// <summary>Repo-roten, funnet fra mappen testen kjorer i.</summary>
    private static string Rot()
    {
        var mappe = new DirectoryInfo(AppContext.BaseDirectory);

        while (mappe is not null
            && !File.Exists(Path.Combine(mappe.FullName, "Dyrepermen.sln")))
        {
            mappe = mappe.Parent;
        }

        Assert.NotNull(mappe);
        return mappe.FullName;
    }
}
