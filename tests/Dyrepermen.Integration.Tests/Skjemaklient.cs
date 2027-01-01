using System.Net;
using System.Text.RegularExpressions;

namespace Dyrepermen.Integration.Tests;

/// <summary>
/// Sender skjemaer slik en nettleser gjor det: henter siden, plukker
/// antiforgery-tokenet, og poster feltene med informasjonskapslene i behold.
///
/// Uten tokenet svarer serveren 400, og en test som bare sjekker "ikke 200"
/// ville da bestatt av feil grunn.
/// </summary>
public sealed partial class Skjemaklient
{
    private readonly HttpClient _klient;

    public Skjemaklient(HttpClient klient) => _klient = klient;

    [GeneratedRegex(
        """name="__RequestVerificationToken"[^>]*value="([^"]+)""" + "\"")]
    private static partial Regex Tokenmonster();

    /// <summary>
    /// Vanlig GET med informasjonskapslene i behold. Klienten folger ikke
    /// omdirigeringer, sa en side som krever innlogging svarer 302 - og en
    /// test som venter 200, sier fra i stedet for a lese innloggingssiden
    /// som om det var innholdet den ba om.
    /// </summary>
    public Task<HttpResponseMessage> Hent(string sti) => _klient.GetAsync(sti);

    public async Task<string> HentToken(string sti)
    {
        var html = await _klient.GetStringAsync(sti);
        var treff = Tokenmonster().Match(html);

        Assert.True(treff.Success, $"Fant ikke antiforgery-token pa {sti}");
        return treff.Groups[1].Value;
    }

    /// <summary>Henter siden, legger ved tokenet, og poster.</summary>
    public Task<HttpResponseMessage> Post(
        string sti, Dictionary<string, string> felter)
        => Post(sti, felter, tokenFra: sti);

    /// <summary>
    /// Samme, men der tokenet hentes fra en ANNEN side enn den det postes
    /// til. Trengs nar handlingen har sin egen rute: skjemaet star pa
    /// /husstand/oppsett og postes til /husstand/opprett, og en GET mot
    /// sistnevnte finnes ikke.
    /// </summary>
    public async Task<HttpResponseMessage> Post(
        string sti, Dictionary<string, string> felter, string tokenFra)
        => await PostMedToken(sti, felter, await HentToken(tokenFra));

    /// <summary>
    /// Poster med et token som allerede er hentet.
    ///
    /// Trengs nar siden med skjemaet ikke lenger finnes pa posttidspunktet -
    /// for eksempel nar en funksjonsbryter slas av mellom hentingen og
    /// postingen, som er nettopp det en gammel faneside gjor.
    /// </summary>
    public Task<HttpResponseMessage> PostMedToken(
        string sti, Dictionary<string, string> felter, string token)
    {
        var felterMedToken = new Dictionary<string, string>(felter)
        {
            ["__RequestVerificationToken"] = token
        };

        return _klient.PostAsync(sti, new FormUrlEncodedContent(felterMedToken));
    }

    /// <summary>
    /// Poster feltene i den rekkefolgen de star, med like navn i behold.
    ///
    /// Et skjema med to felter av samme navn sender begge, og modellbinderen
    /// leser det forste. En Dictionary kan ikke uttrykke det, og en test som
    /// bruker den ser derfor aldri feilen.
    /// </summary>
    public Task<HttpResponseMessage> PostFelter(
        string sti, IEnumerable<KeyValuePair<string, string>> felter)
        => _klient.PostAsync(sti, new FormUrlEncodedContent(felter));

    /// <summary>
    /// Poster slik htmx gjor det: med HX-Request, som far handlingen til a
    /// svare med en delvisning i stedet for en omdirigering. Tokenet hentes
    /// fra <paramref name="tokenFra"/>.
    /// </summary>
    public async Task<HttpResponseMessage> PostHtmx(string sti, string tokenFra)
    {
        var token = await HentToken(tokenFra);

        using var foresporsel = new HttpRequestMessage(HttpMethod.Post, sti)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token
            })
        };
        foresporsel.Headers.Add("HX-Request", "true");

        return await _klient.SendAsync(foresporsel);
    }

    /// <summary>
    /// Poster felter og filer som multipart, slik et skjema med
    /// enctype="multipart/form-data" gjor. Tokenet hentes fra
    /// <paramref name="tokenFra"/>, som i <see cref="Post(string, Dictionary{string, string}, string)"/>.
    /// </summary>
    public async Task<HttpResponseMessage> PostMedFiler(
        string sti,
        Dictionary<string, string> felter,
        IEnumerable<(string Felt, string Filnavn, byte[] Data)> filer,
        string tokenFra)
    {
        using var innhold = new MultipartFormDataContent
        {
            { new StringContent(await HentToken(tokenFra)), "__RequestVerificationToken" }
        };

        foreach (var (navn, verdi) in felter)
        {
            innhold.Add(new StringContent(verdi), navn);
        }

        foreach (var (felt, filnavn, data) in filer)
        {
            innhold.Add(new ByteArrayContent(data), felt, filnavn);
        }

        return await _klient.PostAsync(sti, innhold);
    }

    /// <summary>
    /// True nar svaret er en omdirigering, altsa at handlingen gikk gjennom.
    /// Et skjema som avvises svarer 200 med seg selv og feilmeldingene.
    /// </summary>
    public static bool GikkGjennom(HttpResponseMessage svar)
        => svar.StatusCode is HttpStatusCode.Found or HttpStatusCode.Redirect;

    /// <summary>Feilmeldingene i valideringsoppsummeringen, som ren tekst.</summary>
    public static async Task<string> Feilmeldinger(HttpResponseMessage svar)
    {
        var html = await svar.Content.ReadAsStringAsync();
        var boks = Regex.Match(
            html, """<div[^>]*validation-summary[^>]*>(.*?)</div>""",
            RegexOptions.Singleline);

        var raa = boks.Success
            ? boks.Groups[1].Value
            : Regex.Match(html, """<div class="alert alert-danger[^"]*"[^>]*>(.*?)</div>""",
                RegexOptions.Singleline).Groups[1].Value;

        return WebUtility.HtmlDecode(
            Regex.Replace(Regex.Replace(raa, "<[^>]+>", " "), @"\s+", " ")).Trim();
    }
}
