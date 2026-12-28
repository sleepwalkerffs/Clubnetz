#!/usr/bin/env dotnet
#:property PublishAot=false
// Builds the static landing page (website/) from website-src/. Run from anywhere in the repository:
//
//     dotnet run scripts/website/build.cs                                  build all pages, the sitemap, and check them
//     dotnet run scripts/website/build.cs -- --prices https://my.clubnetz.app/api/Billing/catalog
//                                                                          refresh the price snapshot first, then build
//
// The pages are plain HTML fragments in website-src/pages/<lang>/ with a front matter comment at the top. The generator puts
// them into website-src/layout.html, writes head, hreflang pairs, breadcrumbs and the sitemap, renders the video cards and
// price tables, and fails when an internal link points nowhere or a {{placeholder}} is left over. The output is committed, so
// the server only serves files: there is no build step when deploying.
#:property Nullable=enable
#:property ImplicitUsings=enable

using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

const string Site = "https://clubnetz.app";
const string App = "https://my.clubnetz.app";
const string Demo = "https://demo.clubnetz.app";
string[] languages = ["en", "de"];

var root = FindRoot();
var src = Path.Combine(root, "website-src");
var output = Path.Combine(root, "website");
var errors = new List<string>();
var warnings = new List<string>();

if (args.Length >= 2 && args[0] == "--prices")
{
    using var http = new HttpClient();
    var json = await http.GetStringAsync(args[1]);
    var node = JsonNode.Parse(json) ?? throw new InvalidOperationException("Empty catalog");
    if (node["priceList"] is not JsonObject list || list["licenseCents"] is null || list["courtTiers"] is not JsonArray { Count: > 0 } || list["modulePrices"] is not JsonArray || list["packages"] is not JsonArray)
    {
        Console.Error.WriteLine("error: the catalog has no current price list; prices.json was not changed");
        return 1;
    }

    File.WriteAllText(Path.Combine(src, "data", "prices.json"), node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
    Console.WriteLine("Price snapshot refreshed from " + args[1]);
}

var strings = JsonNode.Parse(File.ReadAllText(Path.Combine(src, "data", "strings.json")))!.AsObject();
var prices = JsonNode.Parse(File.ReadAllText(Path.Combine(src, "data", "prices.json")))!["priceList"]!.AsObject();
var videosFile = Path.Combine(src, "data", "videos.json");
var videos = File.Exists(videosFile) ? JsonNode.Parse(File.ReadAllText(videosFile))!.AsArray().Select(v => v!.AsObject()).OrderBy(v => (int)v["order"]!).ToList() : [];
var media = JsonNode.Parse(File.ReadAllText(Path.Combine(src, "data", "media.json")))!.AsObject();
var layout = File.ReadAllText(Path.Combine(src, "layout.html"));
string T(string lang, string key) => strings[lang]?[key]?.GetValue<string>() ?? throw new InvalidOperationException($"Missing string {lang}.{key}");

// ---------- collect pages ----------
var pages = new List<Page>();
foreach (var lang in languages)
{
    var dir = Path.Combine(src, "pages", lang);
    foreach (var file in Directory.EnumerateFiles(dir, "*.html", SearchOption.AllDirectories).Order())
    {
        var text = File.ReadAllText(file).Replace("\r\n", "\n");
        var match = Regex.Match(text, @"\A<!--\n(.*?)\n-->\n", RegexOptions.Singleline);
        if (!match.Success)
        {
            errors.Add($"{file}: missing front matter");
            continue;
        }

        var meta = match.Groups[1].Value.Split('\n').Where(l => l.Contains(':'))
            .ToDictionary(l => l[..l.IndexOf(':')].Trim(), l => l[(l.IndexOf(':') + 1)..].Trim());
        var body = text[match.Length..];
        var head = "";
        var headMatch = Regex.Match(body, @"<!--head-->\n?(.*?)<!--/head-->\n?", RegexOptions.Singleline);
        if (headMatch.Success)
        {
            head = headMatch.Groups[1].Value;
            body = body.Remove(headMatch.Index, headMatch.Length);
        }

        var missing = new[] { "key", "title", "description" }.Where(k => !meta.ContainsKey(k)).ToList();
        if (missing.Count > 0)
        {
            errors.Add($"{file}: front matter lacks {string.Join(", ", missing)}");
            continue;
        }

        var relative = Path.GetRelativePath(dir, file).Replace('\\', '/');
        var url = meta.GetValueOrDefault("url") ?? (lang == "en" ? "" : "/" + lang) + "/" +
            (relative == "index.html" ? "" : relative.EndsWith("/index.html") ? relative[..^"index.html".Length] : relative[..^".html".Length] + "/");
        if (!SafeUrl(url))
        {
            errors.Add($"{file}: url '{url}' is not a plain path like /a/b/ or /name.html");
            continue;
        }

        pages.Add(new Page(lang, meta["key"], url, meta["title"], meta["description"], meta.GetValueOrDefault("crumb"),
            meta.GetValueOrDefault("parent"), meta.GetValueOrDefault("nav") ?? "", meta.GetValueOrDefault("og"),
            meta.GetValueOrDefault("robots"), head, body));
    }
}

// The tutorial pages come from videos.json
foreach (var video in videos)
{
    foreach (var lang in languages.Where(l => Ready(video, l)))
    {
        var v = video[lang]!.AsObject();
        var url = lang == "en" ? $"/tutorials/{video["slug"]}/" : $"/de/anleitungen/{video["slugDe"]}/";
        if (!SafeUrl(url))
        {
            errors.Add($"videos.json: slug makes the url '{url}'");
            continue;
        }

        pages.Add(new Page(lang, "video-" + video["slug"], url, $"{v["title"]} – {T(lang, "videoTitleSuffix")}", (string)v["description"]!,
            (string)v["title"]!, "tutorials", "tutorials", (string?)v["poster"], null, VideoHead(video, lang), VideoPage(video, lang)));
    }
}

foreach (var group in pages.GroupBy(p => (p.Key, p.Lang)).Where(g => g.Count() > 1))
    errors.Add($"Page key '{group.Key.Key}' used twice in {group.Key.Lang}");
foreach (var group in pages.GroupBy(p => p.Url, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
    errors.Add($"Two pages write {group.Key}");
pages = pages.DistinctBy(p => (p.Key, p.Lang)).DistinctBy(p => p.Url.ToLowerInvariant()).ToList();

var byKey = pages.GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.ToDictionary(p => p.Lang));
foreach (var (key, group) in byKey)
    foreach (var lang in languages.Where(l => !group.ContainsKey(l)))
        if (key != "404" && !key.StartsWith("video-"))
            warnings.Add($"Page '{key}' has no {lang} version");

foreach (var group in pages.GroupBy(p => (p.Lang, p.Title)).Where(g => g.Count() > 1))
    errors.Add($"Title used twice: {group.Key.Title}");

// ---------- render ----------
var assetVersion = new Dictionary<string, string>();
string Version(string file)
{
    if (!assetVersion.TryGetValue(file, out var v))
        assetVersion[file] = v = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(output, file))))[..8].ToLowerInvariant();
    return v;
}

var manifestFile = Path.Combine(src, ".generated");
var previous = File.Exists(manifestFile) ? File.ReadAllLines(manifestFile).ToHashSet(StringComparer.OrdinalIgnoreCase) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
var written = new List<string>();

foreach (var page in pages)
{
    var html = layout
        .Replace("{{lang}}", page.Lang)
        .Replace("{{head}}", Head(page))
        .Replace("{{header}}", Partial("header", page))
        .Replace("{{footer}}", Partial("footer", page))
        .Replace("{{content}}", page.Body.Replace("{{breadcrumb}}", Breadcrumb(page)))
        .Replace("{{t:skip}}", T(page.Lang, "skip"))
        .Replace("{{v:site.js}}", Version("site.js"));
    html = Expand(html, page);
    html = AddSrcSet(html);

    foreach (Match left in Regex.Matches(html, @"\{\{[^}]*\}\}"))
        errors.Add($"{page.Url}: unknown placeholder {left.Value}");

    if (page.Title.Length > 65)
        warnings.Add($"{page.Url}: title has {page.Title.Length} characters (keep it under 65): {page.Title}");
    if (page.Description.Length is < 70 or > 165)
        warnings.Add($"{page.Url}: description has {page.Description.Length} characters (70-165)");

    var relative = (page.Url.EndsWith('/') ? page.Url + "index.html" : page.Url).TrimStart('/');
    Write(relative, html);
}

Write("sitemap.xml", Sitemap());

foreach (var stale in previous.Except(written, StringComparer.OrdinalIgnoreCase))
{
    var path = Path.GetFullPath(Path.Combine(output, stale));
    if (!path.StartsWith(Path.GetFullPath(output) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !stale.EndsWith(".html") || stale.StartsWith("docs/") || stale.StartsWith("de/docs/"))
    {
        errors.Add($".generated lists '{stale}', which the generator never deletes; remove the line by hand");
        continue;
    }

    if (File.Exists(path))
    {
        File.Delete(path);
        Console.WriteLine("Removed " + stale);
    }
}

File.WriteAllLines(manifestFile, written.Order());

// ---------- check links ----------
foreach (var file in written.Where(f => f.EndsWith(".html")))
{
    var html = File.ReadAllText(Path.Combine(output, file));
    foreach (Match m in Regex.Matches(html, @"(?:href|src|poster)=""(/[^""#?]*)[^""]*"""))
        if (!Exists(m.Groups[1].Value))
            errors.Add($"/{file}: broken link {m.Groups[1].Value}");
    foreach (Match m in Regex.Matches(html, @"https://clubnetz\.app(/[^""\s#?<]*)"))
        if (!Exists(m.Groups[1].Value))
            errors.Add($"/{file}: broken link {m.Value}");
    foreach (Match m in Regex.Matches(html, @"srcset=""([^""]*)"""))
        foreach (var candidate in m.Groups[1].Value.Split(',').Select(c => c.Trim().Split(' ')[0]).Where(c => c.StartsWith('/')))
            if (!Exists(candidate))
                errors.Add($"/{file}: broken srcset {candidate}");
}

foreach (var w in warnings)
    Console.WriteLine("warning: " + w);
foreach (var e in errors)
    Console.Error.WriteLine("error: " + e);

Console.WriteLine($"{written.Count} files, {pages.Count} pages, {warnings.Count} warnings, {errors.Count} errors.");
return errors.Count == 0 ? 0 : 1;

// ---------- helpers ----------

bool Exists(string url)
{
    var path = Path.Combine(output, WebUtility.UrlDecode(url).TrimStart('/'));
    return url.EndsWith('/') ? File.Exists(Path.Combine(path, "index.html")) : File.Exists(path) || File.Exists(Path.Combine(path, "index.html"));
}

void Write(string relative, string content)
{
    var path = Path.Combine(output, relative);
    if (File.Exists(path) && previous.Count > 0 && !previous.Contains(relative))
    {
        errors.Add($"{relative} exists and was not generated: not overwritten (delete it or add it to website-src/.generated on purpose)");
        return;
    }

    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    content = content.Replace("\r\n", "\n");
    if (!File.Exists(path) || File.ReadAllText(path) != content)
        File.WriteAllText(path, content, new UTF8Encoding(false));
    written.Add(relative);
}

string Partial(string name, Page page)
{
    var html = File.ReadAllText(Path.Combine(src, "partials", $"{name}.{page.Lang}.html")).Replace("\r\n", "\n");
    html = Regex.Replace(html, @"\{\{nav:([a-z-]+)\}\}", m => m.Groups[1].Value == page.Nav ? " aria-current=\"page\"" : "");
    var other = page.Lang == "en" ? "de" : "en";
    var target = byKey[page.Key].GetValueOrDefault(other) ?? byKey["home"][other];
    return html.Replace("{{lang-switch}}",
        $"<a class=\"lang\" href=\"{target.Url}\" hreflang=\"{other}\" lang=\"{other}\">{T(other, "languageName")}</a>");
}

string Head(Page page)
{
    var b = new StringBuilder();
    var alternates = byKey[page.Key];
    b.AppendLine("    <meta charset=\"utf-8\" />");
    b.AppendLine("    <meta name=\"viewport\" content=\"width=device-width, initial-scale=1\" />");
    b.AppendLine($"    <title>{E(page.Title)}</title>");
    b.AppendLine($"    <meta name=\"description\" content=\"{E(page.Description)}\" />");
    if (page.Robots is not null)
        b.AppendLine($"    <meta name=\"robots\" content=\"{page.Robots}\" />");
    else
    {
        b.AppendLine($"    <link rel=\"canonical\" href=\"{Site}{page.Url}\" />");
        foreach (var lang in languages.Where(alternates.ContainsKey))
            b.AppendLine($"    <link rel=\"alternate\" hreflang=\"{lang}\" href=\"{Site}{alternates[lang].Url}\" />");
        b.AppendLine($"    <link rel=\"alternate\" hreflang=\"x-default\" href=\"{Site}{(alternates.GetValueOrDefault("en") ?? page).Url}\" />");
    }

    b.AppendLine("    <meta name=\"theme-color\" content=\"#064e3b\" />");
    b.AppendLine("    <link rel=\"icon\" href=\"/icon.svg\" type=\"image/svg+xml\" />");
    b.AppendLine("    <link rel=\"apple-touch-icon\" href=\"/apple-touch-icon.png\" />");
    var image = page.Og ?? $"/og/{page.Lang}.jpg";
    b.AppendLine("    <meta property=\"og:type\" content=\"website\" />");
    b.AppendLine("    <meta property=\"og:site_name\" content=\"Clubnetz\" />");
    b.AppendLine($"    <meta property=\"og:title\" content=\"{E(page.Title)}\" />");
    b.AppendLine($"    <meta property=\"og:description\" content=\"{E(page.Description)}\" />");
    b.AppendLine($"    <meta property=\"og:url\" content=\"{Site}{page.Url}\" />");
    b.AppendLine($"    <meta property=\"og:image\" content=\"{Site}{image}\" />");
    b.AppendLine($"    <meta property=\"og:locale\" content=\"{(page.Lang == "de" ? "de_AT" : "en_GB")}\" />");
    b.AppendLine("    <meta name=\"twitter:card\" content=\"summary_large_image\" />");
    b.AppendLine($"    <link rel=\"stylesheet\" href=\"/styles.css?v={Version("styles.css")}\" />");

    var crumbs = Crumbs(page);
    if (crumbs.Count > 1)
    {
        var items = crumbs.Select((c, i) => $"{{ \"@type\": \"ListItem\", \"position\": {i + 1}, \"name\": {J(c.Key == "home" ? "Clubnetz" : c.Crumb ?? c.Title)}, \"item\": \"{Site}{c.Url}\" }}");
        b.AppendLine("    <script type=\"application/ld+json\">");
        b.AppendLine($"    {{ \"@context\": \"https://schema.org\", \"@type\": \"BreadcrumbList\", \"itemListElement\": [ {string.Join(", ", items)} ] }}");
        b.AppendLine("    </script>");
    }

    b.Append(page.Head);
    return b.ToString().TrimEnd();
}

List<Page> Crumbs(Page page)
{
    var list = new List<Page> { page };
    var current = page;
    while (current.Parent is not null && byKey.TryGetValue(current.Parent, out var parents) && parents.TryGetValue(page.Lang, out var parent))
    {
        if (list.Contains(parent))
        {
            errors.Add($"{page.Url}: parent pages form a loop");
            break;
        }

        list.Insert(0, parent);
        current = parent;
    }

    if (list[0].Key != "home" && page.Key != "home" && page.Parent is not null)
        list.Insert(0, byKey["home"][page.Lang]);
    return list;
}

string Breadcrumb(Page page)
{
    var crumbs = Crumbs(page);
    if (crumbs.Count < 2)
        return "";

    var items = crumbs.Select((c, i) => i == crumbs.Count - 1
        ? $"<li aria-current=\"page\">{E(c.Crumb ?? c.Title)}</li>"
        : $"<li><a href=\"{c.Url}\">{E(c.Key == "home" ? "Clubnetz" : c.Crumb ?? c.Title)}</a></li>");
    return $"<nav class=\"crumbs\" aria-label=\"{T(page.Lang, "breadcrumb")}\"><ol>{string.Concat(items)}</ol></nav>";
}

string Sitemap()
{
    var b = new StringBuilder();
    b.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
    b.AppendLine("<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\" xmlns:xhtml=\"http://www.w3.org/1999/xhtml\">");
    var entries = pages.Where(p => p.Robots is null).Select(p => (p.Url, Alternates: byKey[p.Key].Values.Select(a => (a.Lang, a.Url)).ToList())).ToList();

    // Hand-written pages that are not generated
    var api = new List<(string, string)> { ("en", "/docs/api/"), ("de", "/de/docs/api/") };
    entries.AddRange(api.Select(a => (a.Item2, api)));

    foreach (var (url, alternates) in entries.OrderBy(e => e.Url, StringComparer.Ordinal))
    {
        b.AppendLine("  <url>");
        b.AppendLine($"    <loc>{Site}{url}</loc>");
        foreach (var (lang, alt) in alternates.OrderBy(a => a.Item1 == "en" ? 0 : 1))
            b.AppendLine($"    <xhtml:link rel=\"alternate\" hreflang=\"{lang}\" href=\"{Site}{alt}\" />");
        b.AppendLine("  </url>");
    }

    b.AppendLine("</urlset>");
    return b.ToString();
}

// ---------- placeholders ----------

string Expand(string html, Page page)
{
    var lang = page.Lang;
    html = Regex.Replace(html, @"\{\{url:([a-z0-9-]+)(#[a-z0-9-]+)?\}\}", m =>
    {
        var key = m.Groups[1].Value;
        if (byKey.TryGetValue(key, out var group) && group.TryGetValue(lang, out var target))
            return target.Url + m.Groups[2].Value;
        errors.Add($"{page.Url}: link to unknown page '{key}'");
        return "/";
    });
    html = Regex.Replace(html, @"\{\{demo(?::([A-Za-z]+))?\}\}", m =>
        $"{Demo}/account/login?club={(lang == "de" ? "eu" : "us")}" + (m.Groups[1].Success ? "&amp;as=" + m.Groups[1].Value : ""));
    html = html.Replace("{{app}}", App).Replace("{{register}}", App + "/register-club").Replace("{{calculator}}", App + "/pricing");
    html = Regex.Replace(html, @"\{\{videos(?::([a-z0-9,-]+))?\}\}", m => VideoCards(lang, m.Groups[1].Success ? m.Groups[1].Value.Split(',') : null));
    html = Regex.Replace(html, @"\{\{video:([a-z0-9-]+)\}\}", m => VideoCards(lang, [m.Groups[1].Value]));
    html = html.Replace("{{prices}}", PriceTables(lang));
    html = html.Replace("{{changelog}}", Changelog(lang));
    html = html.Replace("{{courttiers}}", CourtTiers(lang));
    // The least a year can cost (structured data): the license and one court
    html = Regex.Replace(html, @"\{\{plain:lowest\}\}", _ => (YearCents(1, 0, "") / 100m).ToString("0.##", CultureInfo.InvariantCulture));
    html = Regex.Replace(html, @"\{\{media:([a-z-]+)\}\}", m => Media(lang, m.Groups[1].Value));
    if (html.Contains("{{tutorials-teaser}}"))
        html = html.Replace("{{tutorials-teaser}}", !videos.Any(v => Ready(v, lang)) ? "" : Expand(Partial("tutorials-teaser", page), page));
    html = Regex.Replace(html, @"\{\{price:([A-Za-z:-]+)\}\}", m => PriceValue(lang, m.Groups[1].Value));
    html = Regex.Replace(html, @"\{\{example:(\d+):(\d+):([a-z]*)\}\}", m =>
        PriceExample(lang, int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), m.Groups[3].Value));
    return html;
}

// ---------- what's new ----------

// The released notes of src/release-notes (the same files the app shows under "What's new"), newest first. The folder
// "unreleased" is left out: it is not released yet.
string Changelog(string lang)
{
    var notes = Path.Combine(root, "src", "release-notes");
    var releases = new List<(string Version, DateOnly Date, List<JsonObject> Entries)>();
    foreach (var dir in Directory.Exists(notes) ? Directory.EnumerateDirectories(notes) : [])
    {
        var version = Path.GetFileName(dir);
        var releaseFile = Path.Combine(dir, "_release.json");
        if (version == "unreleased" || !File.Exists(releaseFile))
            continue;

        var date = DateOnly.ParseExact((string)JsonNode.Parse(File.ReadAllText(releaseFile))!["date"]!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var entries = Directory.EnumerateFiles(dir, "*.json").Where(f => !Path.GetFileName(f).StartsWith('_'))
            .Select(f => (File: Path.GetFileNameWithoutExtension(f), Node: JsonNode.Parse(File.ReadAllText(f))!.AsObject()))
            .OrderBy(e => (int?)e.Node["order"] ?? 0).ThenBy(e => e.File, StringComparer.Ordinal)
            .Select(e => e.Node).ToList();
        if (entries.Count > 0)
            releases.Add((version, date, entries));
    }

    if (releases.Count == 0)
        return $"<p class=\"soft\">{E(T(lang, "changelogEmpty"))}</p>";

    var culture = CultureInfo.GetCultureInfo(lang == "de" ? "de-AT" : "en-GB");
    var b = new StringBuilder();
    foreach (var (version, date, entries) in releases.OrderByDescending(r => r.Date).ThenByDescending(r => r.Version, StringComparer.Ordinal))
    {
        b.AppendLine($"<article class=\"release\" id=\"v{E(version.Replace('.', '-'))}\">");
        b.AppendLine($"    <header class=\"release__head\"><h2>Clubnetz {E(version)}</h2><time datetime=\"{date:yyyy-MM-dd}\">{E(date.ToString("d MMMM yyyy", culture))}</time></header>");
        b.AppendLine("    <ul class=\"release__list\">");
        foreach (var entry in entries)
        {
            var text = entry[lang]!.AsObject();
            var audience = (string?)entry["audience"] ?? "members";
            b.AppendLine($"        <li><h3>{E((string)text["title"]!)}</h3><p class=\"release__for\">{E(T(lang, "changelogFor-" + audience))}</p><p>{E((string)text["text"]!)}</p></li>");
        }

        b.AppendLine("    </ul>");
        b.AppendLine("</article>");
    }

    return b.ToString().TrimEnd();
}

// ---------- prices ----------

long L(JsonNode? node) => node!.GetValue<long>();

string Money(string lang, long cents)
{
    var culture = CultureInfo.GetCultureInfo(lang == "de" ? "de-AT" : "en-GB");
    var amount = (cents / 100m).ToString(cents % 100 == 0 ? "#,0" : "#,0.00", culture);
    return lang == "de" ? $"{amount} €" : $"€{amount}";
}

string Span(string key, string value) => $"<span data-price=\"{key}\">{value}</span>";

string PriceValue(string lang, string name) => name switch
{
    "license" => Span("license", Money(lang, L(prices["licenseCents"]))),
    "member" => Span("member", Money(lang, L(prices["perMemberCents"]))),
    "discount" => Span("discount", L(prices["firstYearDiscountPercent"]) + " %"),
    // The dearest court (the first tier) and the cheapest (the last tier)
    "courtmax" => Span("courtmax", Money(lang, Tiers()[0].PerCourtCents)),
    "courtmin" => Span("courtmin", Money(lang, Tiers()[^1].PerCourtCents)),
    "guarantee" => Span("guarantee", L(prices["priceGuaranteeYears"]).ToString(CultureInfo.InvariantCulture)),
    _ when name.StartsWith("module:") && prices["modulePrices"]!.AsArray().FirstOrDefault(m => (string)m!["module"]! == name[7..]) is { } module
        => Span(name, Money(lang, L(module["perCourtCents"]))),
    _ when name.StartsWith("package:") && prices["packages"]!.AsArray().FirstOrDefault(p => (string)p!["key"]! == name[8..]) is { } package
        => Span(name, Money(lang, L(package["perCourtCents"]))),
    _ => Fail($"unknown price '{name}'"),
};

string Fail(string message)
{
    errors.Add(message);
    return "";
}

long PackagePerCourt(string key)
{
    if (key.Length == 0)
        return 0;
    if (prices["packages"]!.AsArray().FirstOrDefault(p => (string)p!["key"]! == key) is { } package)
        return L(package["perCourtCents"]);
    Fail($"unknown package '{key}' in an example");
    return 0;
}

// The court tiers of the price list, sorted (the first starts at court 1).
List<(int FromCourt, long PerCourtCents)> Tiers()
    => prices["courtTiers"]!.AsArray().Select(t => ((int)t!["fromCourt"]!, L(t["perCourtCents"]))).OrderBy(t => t.Item1).ToList();

// What a year costs, like BillingCalculator.YearPrice: license + courts tier by tier + courts × package + members.
long YearCents(int courts, int members, string package)
{
    var tiers = Tiers();
    long courtsCents = 0;
    for (var court = 1; court <= courts; court++)
        courtsCents += tiers.Last(t => t.FromCourt <= court).PerCourtCents;
    return L(prices["licenseCents"]) + courtsCents + courts * PackagePerCourt(package) + members * L(prices["perMemberCents"]);
}

string PriceExample(string lang, int courts, int members, string package)
    => $"<span class=\"example__year\" data-price=\"example:{courts}-{members}-{package}\">{Money(lang, YearCents(courts, members, package))}</span>";

// The court prices as a list: "Courts 1–3 · €59", ..., "From court 10 · €29". The list names its tiers (data-price-tiers), so the live
// prices of site.js only replace them when the catalog has the same tiers.
string CourtTiers(string lang)
{
    var tiers = Tiers();
    var b = new StringBuilder();
    b.AppendLine($"<ul class=\"court-tiers\" data-price-tiers=\"{string.Join(",", tiers.Select(t => t.FromCourt))}\">");
    for (var i = 0; i < tiers.Count; i++)
    {
        var from = tiers[i].FromCourt;
        var to = i == tiers.Count - 1 ? 0 : tiers[i + 1].FromCourt - 1;
        var label = to == 0 ? string.Format(T(lang, "tierFrom"), from)
            : to == from ? string.Format(T(lang, "tierOne"), from)
            : string.Format(T(lang, "tierRange"), from, to);
        b.AppendLine($"  <li><span>{label}</span> <strong>{Span("tier:" + from, Money(lang, tiers[i].PerCourtCents))}</strong></li>");
    }

    b.AppendLine("</ul>");
    return b.ToString();
}

string PriceTables(string lang)
{
    var b = new StringBuilder();
    var modulePrices = prices["modulePrices"]!.AsArray().ToDictionary(m => (string)m!["module"]!, m => L(m!["perCourtCents"]));
    b.AppendLine("<div class=\"price-grid\">");
    foreach (var package in prices["packages"]!.AsArray().OrderBy(p => (int)p!["sortOrder"]!))
    {
        var key = (string)package!["key"]!;
        var modules = package["modules"]!.AsArray().Select(m => (string)m!).ToList();
        var single = modules.Sum(m => modulePrices.GetValueOrDefault(m));
        b.AppendLine($"  <article class=\"price-card{(key == "komplett" ? " price-card--top" : "")}\">");
        b.AppendLine($"    <h3>{E((string)package[lang == "de" ? "nameDe" : "nameEn"]!)}</h3>");
        b.AppendLine($"    <p class=\"price-card__price\">+ {Span("package:" + key, Money(lang, L(package["perCourtCents"])))} <small>{T(lang, "perCourtYear")}</small></p>");
        b.AppendLine($"    <p class=\"price-card__instead\">{T(lang, "instead")} {Span("package-single:" + key, Money(lang, single))}</p>");
        b.AppendLine("    <ul class=\"checks\">");
        foreach (var module in modules)
            b.AppendLine($"      <li><strong>{T(lang, "module" + module)}</strong> – {T(lang, "moduleText" + module)}</li>");
        b.AppendLine("    </ul>");
        b.AppendLine("  </article>");
    }

    b.AppendLine("</div>");
    b.AppendLine($"<h3 class=\"price-sub\">{T(lang, "singleModules")} <small>{T(lang, "perCourtYear")}</small></h3>");
    b.AppendLine("<table class=\"price-table\">");
    b.AppendLine($"  <thead><tr><th scope=\"col\">{T(lang, "module")}</th><th scope=\"col\">{T(lang, "contains")}</th><th scope=\"col\" class=\"num\">{T(lang, "perCourtYear")}</th></tr></thead>");
    b.AppendLine("  <tbody>");
    foreach (var (module, cents) in modulePrices)
        b.AppendLine($"    <tr><th scope=\"row\">{T(lang, "module" + module)}</th><td>{T(lang, "moduleText" + module)}</td><td class=\"num\">{Span("module:" + module, Money(lang, cents))}</td></tr>");
    b.AppendLine("  </tbody>");
    b.AppendLine("</table>");
    return b.ToString();
}

// ---------- videos ----------

string Clock(int seconds) => $"{seconds / 60}:{seconds % 60:00}";

string VideoUrl(JsonObject video, string lang) => lang == "en" ? $"/tutorials/{video["slug"]}/" : $"/de/anleitungen/{video["slugDe"]}/";

string VideoCards(string lang, string[]? slugs)
{
    var list = slugs is null ? videos : slugs.Select(s => videos.FirstOrDefault(v => (string)v["slug"]! == s)).Where(v => v is not null).Select(v => v!).ToList();
    if (slugs is not null && list.Count < slugs.Length)
        warnings.Add($"videos.json lacks some of: {string.Join(", ", slugs)}");
    // A video shows up in a language once it is recorded there (its poster exists)
    list = list.Where(v => Ready(v, lang)).ToList();
    if (list.Count == 0)
        return slugs is null ? $"<p class=\"videos-soon\">{T(lang, "noVideos")}</p>" : "";

    var b = new StringBuilder("<div class=\"video-grid\">\n");
    foreach (var video in list)
    {
        var v = video[lang]!.AsObject();
        b.AppendLine($"  <a class=\"video-card\" href=\"{VideoUrl(video, lang)}\">");
        b.AppendLine("    <span class=\"video-card__thumb\">");
        b.AppendLine($"      <img src=\"{v["poster"]}\" width=\"1280\" height=\"720\" loading=\"lazy\" alt=\"\" />");
        b.AppendLine($"      <span class=\"video-card__play\" aria-hidden=\"true\"></span><span class=\"video-card__time\">{Clock((int)v["seconds"]!)}</span>");
        b.AppendLine("    </span>");
        b.AppendLine($"    <span class=\"video-card__title\">{E((string)v["title"]!)}</span>");
        b.AppendLine($"    <span class=\"video-card__text\">{E((string)v["description"]!)}</span>");
        b.AppendLine("  </a>");
    }

    return b.Append("</div>").ToString();
}

string VideoHead(JsonObject video, string lang)
{
    var v = video[lang]!.AsObject();
    var id = (string?)v["youtubeId"];
    if (string.IsNullOrEmpty(id))
        return "";
    if (!Regex.IsMatch(id, "^[A-Za-z0-9_-]{6,20}$"))
        return Fail($"videos.json: youtubeId '{id}' of {video["slug"]} is not a YouTube id");

    // Only a video that can be watched is described: Google ignores a VideoObject without a player or file
    return $$"""
        <script type="application/ld+json">
        { "@context": "https://schema.org", "@type": "VideoObject", "name": {{J((string)v["title"]!)}}, "description": {{J((string)v["description"]!)}},
          "thumbnailUrl": {{J(Site + (string)v["poster"]!)}}, "uploadDate": {{J((string?)v["uploadDate"] ?? "")}}, "duration": {{J((string?)v["duration"] ?? "")}}, "inLanguage": "{{lang}}",
          "embedUrl": {{J("https://www.youtube-nocookie.com/embed/" + id)}} }
        </script>

    """;
}

string VideoPage(JsonObject video, string lang)
{
    var v = video[lang]!.AsObject();
    var id = (string?)v["youtubeId"];
    var title = E((string)v["title"]!);
    var b = new StringBuilder();
    b.AppendLine("<div class=\"page-hero page-hero--slim\">");
    b.AppendLine("    <div class=\"wrap\">");
    b.AppendLine("        {{breadcrumb}}");
    b.AppendLine($"        <h1>{title}</h1>");
    b.AppendLine($"        <p class=\"page-hero__lead\">{E((string)v["description"]!)}</p>");
    b.AppendLine("    </div>");
    b.AppendLine("</div>");
    b.AppendLine("<section class=\"video-page\">");
    b.AppendLine("    <div class=\"wrap video-page__grid\">");
    b.AppendLine("        <div>");
    if (!string.IsNullOrEmpty(id))
    {
        b.AppendLine($"            <button class=\"player\" type=\"button\" data-youtube=\"{id}\" data-title=\"{title}\" aria-label=\"{E(T(lang, "play"))}: {title}\">");
        b.AppendLine($"                <img src=\"{v["poster"]}\" width=\"1280\" height=\"720\" alt=\"\" fetchpriority=\"high\" />");
        b.AppendLine("                <span class=\"player__play\" aria-hidden=\"true\"></span>");
        b.AppendLine("            </button>");
        b.AppendLine($"            <p class=\"player__note\">{T(lang, "youtubeNote")}</p>");
    }
    else
    {
        b.AppendLine("            <div class=\"player player--soon\">");
        b.AppendLine($"                <img src=\"{v["poster"]}\" width=\"1280\" height=\"720\" alt=\"\" fetchpriority=\"high\" />");
        b.AppendLine($"                <span class=\"player__soon\">{T(lang, "videoSoon")}</span>");
        b.AppendLine("            </div>");
    }

    b.AppendLine($"            <h2 class=\"video-page__h\">{T(lang, "transcript")}</h2>");
    b.AppendLine("            <div class=\"transcript\">");
    foreach (var line in v["transcript"]!.AsArray())
        b.AppendLine($"                <p>{E((string)line!)}</p>");
    b.AppendLine("            </div>");
    b.AppendLine("        </div>");
    b.AppendLine("        <aside class=\"video-page__side\">");
    var chapters = v["chapters"]?.AsArray() ?? [];
    if (chapters.Count > 1)
    {
        b.AppendLine($"            <h2 class=\"video-page__h\">{T(lang, "chapters")}</h2>");
        b.AppendLine("            <ol class=\"chapters\">");
        foreach (var chapter in chapters)
            b.AppendLine($"                <li><span class=\"chapters__time\">{Clock((int)chapter!["start"]!)}</span> {E((string)chapter["title"]!)}</li>");
        b.AppendLine("            </ol>");
    }

    var persona = (string)video["audience"]! switch
    {
        "treasurer" => "Treasurer",
        "clubhouse" => "ClubhouseHost",
        "board" => "Admin",
        _ => "Member",
    };
    b.AppendLine("            <div class=\"side-cta\">");
    b.AppendLine($"                <p><strong>{T(lang, "tryItTitle")}</strong> {T(lang, "tryItText")}</p>");
    b.AppendLine($"                <a class=\"btn btn--primary\" href=\"{{{{demo:{persona}}}}}\">{T(lang, "openDemo")}</a>");
    b.AppendLine("            </div>");
    b.AppendLine($"            <p><a href=\"{{{{url:tutorials}}}}\">← {T(lang, "allTutorials")}</a></p>");
    b.AppendLine("        </aside>");
    b.AppendLine("    </div>");
    b.AppendLine("</section>");
    return b.ToString();
}

// ---------- media ----------

// A desktop screenshot with a phone in front of it. A set with a loop shows the short video in its slot once the file exists.
string Media(string lang, string name)
{
    if (media["sets"]?[name] is not JsonObject set)
        return Fail($"unknown media set '{name}'");

    var eager = set["eager"]?.GetValue<bool>() == true;
    var loop = (string?)set["loop"];
    var loopSlot = loop is not null && File.Exists(Path.Combine(output, "videos", lang, loop + ".mp4")) ? (string?)set["loopSlot"] : null;

    string Shot(string slot)
    {
        var shot = (string)set[slot]!;
        var alt = E((string)media["shots"]![shot]![lang]!);
        var css = slot == "desktop" ? "shot__desktop" : "shot__phone";
        if (loopSlot == slot)
        {
            // A loop shows other content than the screenshot it replaces: its own description, when media.json has one
            var label = media["shots"]![loop!]?[lang] is { } own ? E((string)own!) : alt;
            return $"<video class=\"{css} shot__video\" autoplay muted loop playsinline preload=\"metadata\" poster=\"/videos/{lang}/{loop}.jpg\" aria-label=\"{label}\">" +
                   $"<source src=\"/videos/{lang}/{loop}.mp4\" type=\"video/mp4\" /></video>";
        }

        var (width, height) = slot == "desktop" ? (2560, 1600) : (780, 1688);
        var loading = eager && slot == "desktop" ? "fetchpriority=\"high\"" : "loading=\"lazy\"";
        return $"<img class=\"{css}\" src=\"/screenshots/{lang}/{shot}.webp\" width=\"{width}\" height=\"{height}\" {loading} alt=\"{alt}\" />";
    }

    return Shot("desktop") + "\n                    " + Shot("phone");
}

// ---------- images ----------

// Screenshots with a smaller copy next to them (name-1280.webp, name-390.webp) get a srcset, so phones don't load 2560 px images
string AddSrcSet(string html) => Regex.Replace(html, @"<img ([^>]*?)src=""(/screenshots/[^""]+?)\.webp""([^>]*?)(/?)>", m =>
{
    var path = m.Groups[2].Value;
    var phone = path.Contains("/phone-");
    var small = $"{path}-{(phone ? 390 : 1280)}.webp";
    if (m.Value.Contains("srcset") || !File.Exists(Path.Combine(output, small.TrimStart('/'))))
        return m.Value;

    var srcset = phone ? $"{small} 390w, {path}.webp 780w" : $"{small} 1280w, {path}.webp 2560w";
    var sizes = phone ? "(min-width: 900px) 180px, 34vw" : "(min-width: 1100px) 640px, 92vw";
    return $"<img {m.Groups[1].Value}src=\"{path}.webp\" srcset=\"{srcset}\" sizes=\"{sizes}\"{m.Groups[3].Value}{m.Groups[4].Value}>";
});

static string E(string text) => WebUtility.HtmlEncode(text).Replace("&#39;", "'");

static string J(string text) => JsonSerializer.Serialize(text, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }).Replace("</", "<\\/");

static bool Ready(JsonObject video, string lang) => video[lang]?["poster"] is JsonValue poster && !string.IsNullOrEmpty((string?)poster);

static bool SafeUrl(string url) => Regex.IsMatch(url, @"^/(?:[a-z0-9-]+/)*(?:[a-z0-9-]+\.html)?$");

static string FindRoot()
{
    var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
    while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "website-src")))
        dir = dir.Parent;
    return dir?.FullName ?? throw new InvalidOperationException("Run this inside the repository (website-src not found).");
}

record Page(string Lang, string Key, string Url, string Title, string Description, string? Crumb, string? Parent, string Nav, string? Og,
    string? Robots, string Head, string Body);
