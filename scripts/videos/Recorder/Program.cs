using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Playwright;
using Recorder;

// Records the tutorial videos and the website loops from a local demo instance. See ../README.md.
//   dotnet run -- [--lang en,de] [--only slug,slug] [--loops] [--no-videos] [--silent] [--base http://localhost:5082] [--setup-base http://localhost:5083]
var opts = Args.Parse(args);
var repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../.."));
if (!File.Exists(Path.Combine(repo, "website/icon.svg")))
    repo = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "../../.."));
var outRoot = Path.Combine(repo, "artifacts/videos");
var work = Path.Combine(repo, "artifacts/videos/_work");
Directory.CreateDirectory(work);
var icon = await File.ReadAllTextAsync(Path.Combine(repo, "website/icon.svg"));

using var playwright = await Playwright.CreateAsync();
await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = "msedge", Headless = true, Args = ["--hide-scrollbars", "--disable-features=Translate"] });
var renderer = new Renderer(browser, work, icon);
Voice.CacheDir = Path.Combine(repo, "artifacts/videos/_voice");
Voice.Off = opts.Silent;
Voice.Windows = args.Contains("--windows-voice");
Console.WriteLine(Voice.Enabled ? $"Voice-over: {Voice.VoiceName("en")} / {Voice.VoiceName("de")}" : "Voice-over: off (no AZURE_SPEECH_KEY / AZURE_SPEECH_REGION, or --silent)");
var jsonPath = Path.Combine(repo, "website-src/data/videos.json");

foreach (var lang in opts.Langs)
{
    if (opts.Videos)
    {
        foreach (var video in Scenarios.All.Where(v => opts.Only.Count == 0 || opts.Only.Contains(v.Slug)))
        {
            Console.WriteLine($"== {video.Slug} ({lang})");
            var s = new S(lang, opts.Base, opts.SetupBase);
            var recorded = new List<(SegmentRecording Rec, string File)>();
            var i = 0;
            foreach (var segment in video.Segments(s))
            {
                var name = $"{video.Slug}-{lang}-{++i}";
                Console.WriteLine($"   segment {i}: {segment.Persona}");
                await using var take = await Take.Start(playwright, segment.Mode, lang, segment.BaseUrl ?? opts.Base, Path.Combine(work, name + "-frames"));
                await segment.Prepare(take);
                await take.Record();
                await segment.Script(take);
                var rec = await take.Stop(segment.Hold);
                recorded.Add((rec, await renderer.Segment(rec, name)));
            }

            var dir = Path.Combine(outRoot, lang);
            Directory.CreateDirectory(dir);
            var title = await renderer.Card("title", video.Title(s), s.T("Clubnetz tutorial", "Clubnetz-Anleitung"), Path.Combine(work, $"{video.Slug}-{lang}-title.png"));
            var end = await renderer.Card("end", s.T("Try it yourself", "Selbst ausprobieren"),
                s.T("<b style=\"color:#fff\">demo.clubnetz.app</b> – no registration<br/>More at clubnetz.app", "<b style=\"color:#fff\">demo.clubnetz.app</b> – ohne Anmeldung<br/>Mehr auf clubnetz.app/de"),
                Path.Combine(work, $"{video.Slug}-{lang}-end.png"));
            var mp4 = Path.Combine(dir, video.Slug + ".mp4");
            // The title card reads the title, the end card points to the demo; both last as long as their sentence needs
            var cues = new List<VoiceCue>();
            var titleSeconds = Renderer.TitleSeconds;
            if (await Voice.Get(video.Title(s), lang) is { } titleClip)
            {
                cues.Add(new VoiceCue(titleClip.File, 0.35));
                titleSeconds = Math.Max(titleSeconds, 0.35 + titleClip.Duration + 0.7);
            }
            var at = titleSeconds;
            foreach (var (rec, _) in recorded)
            {
                cues.AddRange(rec.Voice.Select(v => v with { Start = v.Start + at }));
                at += rec.Duration;
            }
            var endSeconds = Renderer.EndSeconds;
            if (await Voice.Get(s.T("Try it yourself, in the demo at demo dot clubnetz dot app.", "Probiert es selbst aus, in der Demo auf demo punkt clubnetz punkt app."), lang) is { } endClip)
            {
                cues.Add(new VoiceCue(endClip.File, at + 0.4));
                endSeconds = Math.Max(endSeconds, 0.4 + endClip.Duration + 1.2);
            }
            await renderer.Final(title, end, recorded.Select(r => (r.File, r.Rec.Duration)).ToList(), mp4, cues, titleSeconds, endSeconds);

            // Timeline of the final video: captions, chapters, length
            var offset = titleSeconds;
            var captions = new List<Caption>();
            var chapters = new List<Chapter>();
            foreach (var (rec, _) in recorded)
            {
                captions.AddRange(rec.Captions.Select(c => c with { Start = c.Start + offset, End = c.End + offset }));
                chapters.AddRange(rec.Chapters.Select(c => c with { Start = c.Start + offset }));
                offset += rec.Duration;
            }
            var seconds = (int)Math.Round(offset + endSeconds);
            if (chapters.Count > 0)
                chapters[0] = chapters[0] with { Start = 0 };
            await File.WriteAllTextAsync(Path.Combine(dir, video.Slug + ".vtt"), Vtt(captions));

            // Poster for the website
            var posterDir = Path.Combine(repo, "website/videos", lang);
            Directory.CreateDirectory(posterDir);
            var posterAt = titleSeconds + (video.PosterAt ?? Math.Min(6, recorded[0].Rec.Duration / 2));
            await Renderer.Ffmpeg($"-y -ss {posterAt.ToString(CultureInfo.InvariantCulture)} -i \"{mp4}\" -frames:v 1 -vf scale=1280:720:flags=lanczos -q:v 5 \"{Path.Combine(posterDir, video.Slug + ".jpg")}\"");

            Json.Update(jsonPath, video, lang, s, seconds, chapters, captions, titleSeconds);
            Console.WriteLine($"   done: {seconds} s");
        }
    }

    if (opts.Loops)
        await Loops.Record(browser, lang, opts.Base, work, Path.Combine(repo, "website/videos", lang));
}

await File.WriteAllTextAsync(Path.Combine(outRoot, "UPLOAD.md"), Upload.Markdown(jsonPath));
Console.WriteLine("Finished.");

static string Vtt(List<Caption> captions)
{
    static string Ts(double s) => TimeSpan.FromSeconds(s).ToString(@"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture);
    var b = new StringBuilder("WEBVTT\n\n");
    var n = 0;
    foreach (var c in captions)
        b.Append($"{++n}\n{Ts(c.Start)} --> {Ts(c.End)}\n{c.Said.Replace("**", "")}\n\n");
    return b.ToString();
}

/// <summary>Language helper handed to every scenario.</summary>
public sealed class S(string lang, string baseUrl, string setupBase)
{
    public string Lang { get; } = lang;
    public string Base { get; } = baseUrl;
    public string SetupBase { get; } = setupBase;
    public bool De => Lang == "de";
    public string Region => De ? "eu" : "us";
    public string T(string en, string de) => De ? de : en;
}

/// <summary>A part of a video recorded as one person in one browser.</summary>
public sealed record Segment(Mode Mode, string Persona, Func<Take, Task> Prepare, Func<Take, Task> Script, double Hold = 1.5, string? BaseUrl = null);

public sealed record VideoDef(string Slug, string SlugDe, int Order, string Audience, Func<S, string> Title, Func<S, string> Description,
    Func<S, string[]> Tags, Func<S, IEnumerable<Segment>> Segments, double? PosterAt = null);

internal sealed record Args(List<string> Langs, HashSet<string> Only, bool Loops, bool Videos, string Base, string SetupBase, bool Silent)
{
    public static Args Parse(string[] a)
    {
        string? Get(string name) { var i = Array.IndexOf(a, name); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }
        return new Args(
            (Get("--lang") ?? "en,de").Split(',', StringSplitOptions.RemoveEmptyEntries).ToList(),
            (Get("--only") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet(),
            a.Contains("--loops"), !a.Contains("--no-videos"),
            Get("--base") ?? "http://localhost:5082", Get("--setup-base") ?? "http://localhost:5083", a.Contains("--silent"));
    }
}

internal static class Json
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static void Update(string path, VideoDef video, string lang, S s, int seconds, List<Chapter> chapters, List<Caption> captions, double intro)
    {
        var root = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path))!.AsArray() : new JsonArray();
        var entry = root.FirstOrDefault(e => e!["slug"]!.GetValue<string>() == video.Slug)?.AsObject();
        if (entry is null)
        {
            entry = new JsonObject();
            root.Add(entry);
        }
        entry["slug"] = video.Slug;
        entry["slugDe"] = video.SlugDe;
        entry["order"] = video.Order;
        entry["audience"] = video.Audience;
        var old = entry[lang]?.AsObject();
        entry[lang] = new JsonObject
        {
            ["title"] = video.Title(s),
            ["description"] = video.Description(s),
            ["seconds"] = seconds,
            ["intro"] = Math.Round(intro, 2), // length of the title card: where the app starts (the loops are cut from here)
            ["duration"] = $"PT{seconds / 60}M{seconds % 60}S",
            ["uploadDate"] = old?["uploadDate"]?.GetValue<string>() ?? DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["poster"] = $"/videos/{lang}/{video.Slug}.jpg",
            ["youtubeId"] = old?["youtubeId"]?.DeepClone(),
            ["chapters"] = new JsonArray(chapters.Select(c => (JsonNode)new JsonObject { ["start"] = (int)Math.Floor(c.Start), ["title"] = c.Title }).ToArray()),
            ["transcript"] = new JsonArray(captions.Select(c => (JsonNode)JsonValue.Create(c.Said)!).ToArray()),
            ["tags"] = new JsonArray(video.Tags(s).Select(t => (JsonNode)JsonValue.Create(t)!).ToArray()),
        };
        // The site build fails on a missing poster: list a poster only once its file exists
        var site = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(path))!)!)!, "website");
        foreach (var e in root)
            foreach (var l in new[] { "en", "de" })
                if (e![l] is JsonObject o)
                {
                    var poster = $"/videos/{l}/{e["slug"]!.GetValue<string>()}.jpg";
                    o["poster"] = File.Exists(Path.Combine(site, poster.TrimStart('/'))) ? poster : null;
                }
        var sorted = new JsonArray(root.OrderBy(e => e!["order"]!.GetValue<int>()).Select(e => e!.DeepClone()).ToArray());
        File.WriteAllText(path, sorted.ToJsonString(Options) + "\n");
    }
}

internal static class Upload
{
    public static string Markdown(string jsonPath)
    {
        var root = JsonNode.Parse(File.ReadAllText(jsonPath))!.AsArray();
        var b = new StringBuilder();
        b.AppendLine("# Clubnetz tutorial videos – upload sheet");
        b.AppendLine();
        b.AppendLine("Upload every file as a **public** video (unlisted videos don't show up in YouTube search). Make one playlist per language:");
        b.AppendLine("*Clubnetz – Tutorials* (en) and *Clubnetz – Anleitungen* (de). Add the `.vtt` file of the same name as subtitles (YouTube: Subtitles → Upload file → With timing).");
        b.AppendLine("Use the poster from `website/videos/<lang>/<slug>.jpg` as the thumbnail, or let YouTube choose. Category: *Science & Technology*. Not made for kids.");
        b.AppendLine("When the videos are online, send the video IDs (the part after `watch?v=`) so they can go into `website-src/data/videos.json` (`youtubeId`).");
        b.AppendLine();
        foreach (var lang in new[] { "de", "en" })
        {
            b.AppendLine(lang == "de" ? "## Deutsch" : "## English");
            b.AppendLine();
            foreach (var v in root)
            {
                var l = v![lang];
                if (l is null)
                    continue;
                var slug = v["slug"]!.GetValue<string>();
                var page = lang == "de" ? $"https://clubnetz.app/de/anleitungen/{v["slugDe"]!.GetValue<string>()}/" : $"https://clubnetz.app/tutorials/{slug}/";
                b.AppendLine($"### {l["title"]}  (`{lang}/{slug}.mp4`, {l["seconds"]} s)");
                b.AppendLine();
                b.AppendLine("**Title:** " + Clip($"{l["title"]} | Clubnetz", 70));
                b.AppendLine();
                b.AppendLine("**Description:**");
                b.AppendLine();
                b.AppendLine("```");
                b.AppendLine(l["description"]!.GetValue<string>());
                b.AppendLine();
                b.AppendLine(lang == "de"
                    ? $"Selbst ausprobieren, ohne Anmeldung: https://demo.clubnetz.app/\nAnleitung zum Nachlesen: {page}\nClubnetz – Platzbuchung und Vereinsverwaltung für Tennis- und Padelvereine: https://clubnetz.app/de/"
                    : $"Try it yourself, no registration: https://demo.clubnetz.app/\nRead along: {page}\nClubnetz – court booking and club management for tennis and padel clubs: https://clubnetz.app/");
                var chapters = l["chapters"]!.AsArray();
                if (chapters.Count >= 3)
                {
                    b.AppendLine();
                    b.AppendLine(lang == "de" ? "Kapitel:" : "Chapters:");
                    foreach (var c in chapters)
                    {
                        var s = c!["start"]!.GetValue<int>();
                        b.AppendLine($"{s / 60}:{s % 60:D2} {c["title"]}");
                    }
                }
                b.AppendLine("```");
                b.AppendLine();
                b.AppendLine("**Tags:** " + string.Join(", ", l["tags"]?.AsArray().Select(t => t!.GetValue<string>()) ?? []));
                b.AppendLine();
            }
        }
        return b.ToString();
    }

    private static string Clip(string s, int max) => s.Length <= max ? s : s[..max];
}
