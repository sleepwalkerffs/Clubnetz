using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Playwright;

namespace Recorder;

/// <summary>
/// The short silent loops of the website, cut from the finished tutorial videos (real recordings of the demo, no captions):
/// a desktop loop is the app window of a video, a phone loop is the phone screen. Run after the videos of the language exist.
/// </summary>
public static class Loops
{
    // name, video, chapter (index in videos.json), seconds after the chapter start, length, phone screen or desktop window
    private static readonly (string Name, string Slug, int Chapter, double Offset, double Seconds, bool Phone)[] All =
    [
        // The slot of each loop is set in website-src/data/media.json: hero and members are phones, the others desktops
        ("loop-hero", "book-a-court", 0, 8.5, 16, true),          // the booking grid, another day, a free time
        ("loop-members", "find-players", 1, 0.0, 16, true),       // the play request on the phone, answered with one tap
        ("loop-board", "overview", 1, 0.5, 10.5, false),          // the members list (the statistics page loads after it)
        ("loop-treasurer", "membership-fees", 2, 2.0, 16, false),
        ("loop-clubhouse", "clubhouse", 0, 3.0, 15, false),
    ];

    private const long MaxBytes = 1_500_000;

    public static async Task Record(IBrowser browser, string lang, string baseUrl, string work, string outDir)
    {
        var videos = Path.GetFullPath(Path.Combine(work, "..", lang));
        var json = JsonNode.Parse(File.ReadAllText(Path.Combine(work, "..", "..", "..", "website-src", "data", "videos.json")))!.AsArray();
        Directory.CreateDirectory(outDir);
        foreach (var loop in All)
        {
            var source = Path.Combine(videos, loop.Slug + ".mp4");
            if (!File.Exists(source))
            {
                Console.WriteLine($"   {loop.Name}: skipped, {loop.Slug}.mp4 is missing");
                continue;
            }
            var entry = json.First(e => e!["slug"]!.GetValue<string>() == loop.Slug)![lang]!;
            var chapters = entry["chapters"]!.AsArray();
            var intro = entry["intro"]?.GetValue<double>() ?? Renderer.TitleSeconds;
            // Chapter starts count from the start of the video; the first one is set to 0 (the title card), so it starts after the title card
            var start = (loop.Chapter == 0 || loop.Chapter >= chapters.Count ? intro : chapters[loop.Chapter]!["start"]!.GetValue<int>()) + loop.Offset;
            // Desktop: the app window (1600 × 900 at 160,26) → 960 × 540. Phone: the screen (462 × 1000 at 250,40) → 432 × 936.
            var crop = loop.Phone ? "crop=462:1000:250:40,scale=432:936:flags=lanczos" : "crop=1600:900:160:26,scale=960:540:flags=lanczos";
            var output = Path.Combine(outDir, loop.Name + ".mp4");
            foreach (var crf in new[] { 26, 29, 32, 35 })
            {
                await Renderer.Ffmpeg($"-y -ss {F(start)} -t {F(loop.Seconds)} -i \"{source}\" -an -vf \"{crop},fps=30,format=yuv420p\" -c:v libx264 -preset slow -crf {crf} -profile:v high -movflags +faststart \"{output}\"");
                if (new FileInfo(output).Length <= MaxBytes)
                    break;
            }
            await Renderer.Ffmpeg($"-y -i \"{output}\" -frames:v 1 -q:v 4 \"{Path.ChangeExtension(output, ".jpg")}\"");
            Console.WriteLine($"   {loop.Name}: {new FileInfo(output).Length / 1024} KB");
        }
    }

    private static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
}
