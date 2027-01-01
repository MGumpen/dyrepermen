using System.Net;
using System.Text.RegularExpressions;

namespace Dyrepermen.Integration.Tests;

/// <summary>
/// Leser feltene ut av et skjema slik nettleseren gjor nar den sender det:
/// alle felter med navn, i den rekkefolgen de star, ogsa de skjulte.
///
/// En test som skriver ned feltene selv, tester serveren men ikke skjemaet.
/// Forplanskjemaet hadde to felter for prosent, og hver eneste test som
/// postet ett av dem var gronn mens skjemaet ikke virket for noen.
/// </summary>
internal static partial class Skjemaleser
{
    /// <summary>Ett felt slik det ble sendt, og hva slags element det er.</summary>
    public sealed record Felt(string Navn, string Verdi, string Type);

    [GeneratedRegex("""<form\b[^>]*>.*?</form>""", RegexOptions.Singleline)]
    private static partial Regex Skjemamonster();

    [GeneratedRegex(
        """<input\b[^>]*>|<select\b[^>]*>.*?</select>|<textarea\b[^>]*>.*?</textarea>""",
        RegexOptions.Singleline)]
    private static partial Regex Feltmonster();

    [GeneratedRegex("""<option\b[^>]*>""")]
    private static partial Regex Valgmonster();

    public static IReadOnlyList<string> Skjemaer(string html)
        => [.. Skjemamonster().Matches(html).Select(m => m.Value)];

    /// <summary>Feltene i det ene skjemaet som inneholder feltet.</summary>
    public static List<Felt> FelterISkjemaMed(string html, string feltnavn)
        => Felter(Assert.Single(
            Skjemaer(html), s => s.Contains($"name=\"{feltnavn}\"")));

    public static List<Felt> Felter(string skjema)
    {
        var felter = new List<Felt>();

        foreach (Match treff in Feltmonster().Matches(skjema))
        {
            var merke = treff.Value[..(treff.Value.IndexOf('>') + 1)];
            var navn = Attributt(merke, "name");

            if (navn is null)
            {
                continue;
            }

            if (merke.StartsWith("<select", StringComparison.Ordinal))
            {
                var valg = Valgmonster().Matches(treff.Value)
                    .Select(m => m.Value).ToList();
                var valgt = valg.FirstOrDefault(v => v.Contains("selected"))
                    ?? valg.FirstOrDefault();

                felter.Add(new Felt(
                    navn, valgt is null ? "" : Attributt(valgt, "value") ?? "", "select"));
            }
            else if (merke.StartsWith("<textarea", StringComparison.Ordinal))
            {
                var innhold = treff.Value[merke.Length..^"</textarea>".Length];
                felter.Add(new Felt(
                    navn, WebUtility.HtmlDecode(innhold).Trim(), "textarea"));
            }
            else
            {
                var type = Attributt(merke, "type") ?? "text";

                // En avkrysning som ikke er krysset av, sendes ikke.
                if (type is "checkbox" or "radio" && !merke.Contains(" checked"))
                {
                    continue;
                }

                felter.Add(new Felt(navn, Attributt(merke, "value") ?? "", type));
            }
        }

        return felter;
    }

    /// <summary>
    /// Fyller ut feltet brukeren ser, og lar resten sta. Finnes navnet flere
    /// ganger, er det det siste som fylles ut - de andre er skjult.
    /// </summary>
    public static void FyllUt(this List<Felt> felter, string navn, string verdi)
    {
        var plass = felter.FindLastIndex(f => f.Navn == navn);
        Assert.True(plass >= 0, $"Skjemaet har ikke feltet {navn}.");
        felter[plass] = felter[plass] with { Verdi = verdi };
    }

    public static IEnumerable<KeyValuePair<string, string>> SomPost(
        this IEnumerable<Felt> felter)
        => felter.Select(f => KeyValuePair.Create(f.Navn, f.Verdi));

    private static string? Attributt(string merke, string navn)
    {
        var treff = Regex.Match(merke, $"""\s{navn}="([^"]*)""" + "\"");
        return treff.Success ? WebUtility.HtmlDecode(treff.Groups[1].Value) : null;
    }
}
