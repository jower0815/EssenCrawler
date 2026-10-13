using System.Text.RegularExpressions;
using EssenCrawler.Core;
using HtmlAgilityPack;

namespace EssenCrawler.Providers;

public class ZapfmeistereiProvider : IMenuProvider
{
    public string Name => "Zapfmeisterei Bermuda Bräu";
    private readonly Fetcher _fetcher;
    private const string Url = "https://www.zapfmeisterei-bermudabraeu.at/lunch";
    private const string Address = "Zapfmeisterei im Bermuda Bräu, Rabensteig 6, 1010 Wien";

    public ZapfmeistereiProvider(Fetcher fetcher)
    {
        _fetcher = fetcher;
    }

    public async Task<MenuResult> GetMenuAsync(DateTime date)
    {
        var result = new MenuResult
        {
            Restaurant = Name,
            Date = date.Date,
            Source = Url,
            Address = Address
        };

        try
        {
            var html = await _fetcher.GetStringAsync(Url);

            var doc = new HtmlDocument();
            doc.LoadHtml(html);

            // Wochenbereich, z.B. ">> 12.–16.10.2026 <<"
            var range = FindWeekRange(doc);
            if (range != null && (date.Date < range.Value.from || date.Date > range.Value.to))
            {
                result.Status = "NO_DATA";
                result.Notes = $"Menü gilt für {range.Value.from:dd.MM.} – {range.Value.to:dd.MM.yyyy}.";
                return result;
            }

            // Textblock mit den Gerichten: erster Rich-Text-Block mit unterstrichenem Gerichtsnamen
            var block = doc.DocumentNode
                .SelectNodes("//div[@data-testid='richTextElement']")
                ?.FirstOrDefault(d => d.SelectSingleNode(".//p//span[contains(@style,'underline')]") != null);

            var paragraphs = block?.SelectNodes(".//p");
            if (paragraphs == null)
            {
                result.Status = "NO_DATA";
                result.Notes = "HTML geladen, aber keine Gerichte gefunden.";
                return result;
            }

            var section = result.GetOrAddSection("Menü des Tages");
            var fridayOnly = false;
            var vegetarian = false;
            var current = new List<string>();

            void Flush()
            {
                if (current.Count == 0) return;
                if (!fridayOnly || date.DayOfWeek == DayOfWeek.Friday)
                {
                    var dish = string.Join(" ", current);
                    section.Items.Add(vegetarian ? $"Vegetarisch: {dish}" : dish);
                }
                current.Clear();
            }

            foreach (var p in paragraphs)
            {
                var text = Clean(p.InnerText);
                if (text.Length == 0) continue;

                var isDishName = p.SelectSingleNode(".//span[contains(@style,'underline')]") != null;
                var isHeading = !isDishName && p.SelectSingleNode(".//span[contains(@class,'color_18')]") != null;

                if (isHeading)
                {
                    Flush();
                    fridayOnly = text.Contains("FREITAG", StringComparison.OrdinalIgnoreCase);
                    vegetarian = text.Contains("VEGETAR", StringComparison.OrdinalIgnoreCase);
                }
                else if (isDishName)
                {
                    Flush();
                    current.Add(text);
                }
                else
                {
                    current.Add(text);
                }
            }
            Flush();

            if (section.Items.Count > 0)
                result.GetOrAddSection("Dauerbrenner")
                    .Items.Add("Wiener Schnitzel (Hendl/Schwein) mit Erdäpfelsalat");
            else
                result.Sections.Clear();

            var meta = doc.DocumentNode
                .SelectSingleNode("//meta[@name='description']")
                ?.GetAttributeValue("content", "");
            var price = Regex.Match(HtmlEntity.DeEntitize(meta ?? ""), @"\d+,\d{2}\s*€");
            if (price.Success)
                result.PriceInfo = $"LUNCH 12:00 - 15:00 Uhr Montag bis Freitag (Außer an Feiertagen) - {price.Value}";

            if (result.Sections.Count == 0)
            {
                result.Status = "NO_DATA";
                result.Notes = "HTML geladen, aber keine Gerichte gefunden.";
            }
            else
            {
                result.Status = "OK";
            }

            return result;
        }
        catch (Exception ex)
        {
            result.Status = "ERROR";
            result.Error = ex.Message;
            return result;
        }
    }

    private static (DateTime from, DateTime to)? FindWeekRange(HtmlDocument doc)
    {
        var headings = doc.DocumentNode.SelectNodes("//h3");
        if (headings == null) return null;

        foreach (var h in headings)
        {
            var m = Regex.Match(Clean(h.InnerText),
                @"(\d{1,2})\.(?:(\d{1,2})\.)?\s*[–-]\s*(\d{1,2})\.(\d{1,2})\.(\d{4})");
            if (!m.Success) continue;

            var year = int.Parse(m.Groups[5].Value);
            var toMonth = int.Parse(m.Groups[4].Value);
            var fromMonth = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : toMonth;
            try
            {
                var from = new DateTime(year, fromMonth, int.Parse(m.Groups[1].Value));
                var to = new DateTime(year, toMonth, int.Parse(m.Groups[3].Value));
                return (from, to);
            }
            catch (ArgumentOutOfRangeException)
            {
                return null;
            }
        }
        return null;
    }

    private static string Clean(string s)
    {
        s = HtmlEntity.DeEntitize(s)
            .Replace("​", "")
            .Replace(" ", " ");
        return Regex.Replace(s, @"\s+", " ").Trim();
    }
}
