using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.Playwright;

namespace Recorder;

/// <summary>
/// Turns recorded segments into the final 1920 × 1080 video: the app framed on the Clubnetz green (desktop above the caption bar,
/// phone left of the caption), a title card first and an end card last. Backgrounds, captions and cards are HTML rendered to PNG
/// by the same browser; ffmpeg does the rest.
/// </summary>
public sealed class Renderer(IBrowser browser, string workDir, string iconSvg)
{
    public const int W = 1920, H = 1080, Fps = 30;
    /// <summary>The shortest title and end card; with a voice-over they last as long as their spoken sentence needs.</summary>
    public const double TitleSeconds = 3.2, EndSeconds = 5.0;

    // Desktop: app 1600 × 900 at (160, 26), caption bar below it
    private const int DX = 160, DY = 26, DW = 1600, DH = 900, CapDY = 938, CapDH = 132;
    // Phone: screen 462 × 1000 at (250, 40), caption right of it
    private const int PX = 250, PY = 40, PW = 462, PH = 1000, CapPX = 820, CapPW = 1000, CapPY = 140, CapPH = 800;

    private IPage? page;
    private const string Font = "'Segoe UI Variable Display', 'Segoe UI', system-ui, sans-serif";

    private async Task<IPage> Page()
    {
        if (page is not null)
            return page;
        var context = await browser.NewContextAsync(new() { ViewportSize = new() { Width = W, Height = H }, DeviceScaleFactor = 1 });
        page = await context.NewPageAsync();
        return page;
    }

    private string IconImg(int size) => $"<img src=\"data:image/svg+xml;base64,{Convert.ToBase64String(Encoding.UTF8.GetBytes(iconSvg))}\" width=\"{size}\" height=\"{size}\" />";

    private async Task Png(string html, string file, int width, int height, bool transparent)
    {
        var p = await Page();
        await p.SetViewportSizeAsync(width, height);
        await p.SetContentAsync($"<!DOCTYPE html><html><head><meta charset=\"utf-8\"><style>html,body{{margin:0;width:{width}px;height:{height}px;overflow:hidden;{(transparent ? "background:transparent" : "")}}} *{{box-sizing:border-box}}</style></head><body>{html}</body></html>");
        await p.WaitForTimeoutAsync(60);
        await p.ScreenshotAsync(new() { Path = file, OmitBackground = transparent, Type = ScreenshotType.Png });
    }

    private const string Green = "background: radial-gradient(1200px 800px at 20% 10%, #0b6b50 0%, #064e3b 45%, #022c22 100%);";

    private async Task<string> Background(Mode mode)
    {
        var file = Path.Combine(workDir, $"bg-{mode}.png");
        if (File.Exists(file))
            return file;
        var brand = $"<div style=\"position:absolute;right:34px;bottom:26px;display:flex;align-items:center;gap:10px;color:rgba(236,253,245,.75);font:600 22px {Font}\">{IconImg(30)}clubnetz.app</div>";
        var html = mode == Mode.Desktop
            ? $"<div style=\"position:absolute;inset:0;{Green}\"></div><div style=\"position:absolute;left:{DX}px;top:{DY}px;width:{DW}px;height:{DH}px;border-radius:14px;box-shadow:0 18px 50px rgba(0,0,0,.45);background:#fff\"></div>"
            : $"<div style=\"position:absolute;inset:0;{Green}\"></div><div style=\"position:absolute;left:{PX - 14}px;top:{PY - 14}px;width:{PW + 28}px;height:{PH + 28}px;border-radius:58px;background:#0b1512;box-shadow:0 24px 60px rgba(0,0,0,.5), inset 0 0 0 2px #26352f\"></div>{brand}";
        await Png(html, file, W, H, false);
        return file;
    }

    private async Task<string> Mask(Mode mode)
    {
        var file = Path.Combine(workDir, $"mask-{mode}.png");
        if (File.Exists(file))
            return file;
        var (w, h, r) = mode == Mode.Desktop ? (DW, DH, 14) : (PW, PH, 44);
        await Png($"<div style=\"position:absolute;inset:0;background:#000\"></div><div style=\"position:absolute;inset:0;background:#fff;border-radius:{r}px\"></div>", file, w, h, false);
        return file;
    }

    private async Task<string> CaptionPng(Mode mode, string? text, int index, string dir)
    {
        var file = Path.Combine(dir, $"cap-{index:D3}.png");
        var (w, h) = mode == Mode.Desktop ? (DW, CapDH) : (CapPW, CapPH);
        var t = WebUtility.HtmlEncode(text ?? "");
        var html = text is null
            ? ""
            : mode == Mode.Desktop
                ? $"<div style=\"position:absolute;inset:0;display:flex;align-items:center;justify-content:center;padding:0 60px\"><div style=\"color:#ecfdf5;font:600 40px/1.25 {Font};text-align:center;text-wrap:balance;letter-spacing:-.2px\">{t}</div></div>"
                : $"<div style=\"position:absolute;inset:0;display:flex;align-items:center;padding:0 40px 0 30px\"><div style=\"color:#ecfdf5;font:650 62px/1.18 {Font};text-wrap:balance;letter-spacing:-.6px\"><div style=\"width:70px;height:7px;border-radius:4px;background:#34d399;margin-bottom:30px\"></div>{t}</div></div>";
        await Png(html, file, w, h, true);
        return file;
    }

    public async Task<string> Card(string kind, string title, string sub, string file)
    {
        var html = $"""
            <div style="position:absolute;inset:0;{Green}"></div>
            <div style="position:absolute;inset:0;display:flex;flex-direction:column;align-items:center;justify-content:center;gap:34px;color:#ecfdf5;font-family:{Font};text-align:center;padding:0 160px">
              <div style="display:flex;align-items:center;gap:18px;font:700 40px {Font};opacity:.95">{IconImg(70)}Clubnetz</div>
              <div style="font:700 {(kind == "title" ? 84 : 70)}px/1.1 {Font};letter-spacing:-1.5px;text-wrap:balance">{WebUtility.HtmlEncode(title)}</div>
              <div style="font:500 38px/1.35 {Font};color:#a7f3d0;text-wrap:balance">{sub}</div>
            </div>
            """;
        await Png(html, file, W, H, false);
        return file;
    }

    private static string Q(string path) => path.Replace('\\', '/').Replace("'", "'\\''");
    private static string F(double d) => d.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Renders one segment (frames + captions on the background) to an MP4 of exactly its duration.</summary>
    public async Task<string> Segment(SegmentRecording seg, string name)
    {
        var dir = Path.Combine(workDir, name);
        Directory.CreateDirectory(dir);

        // Frames with their real durations
        var frames = new StringBuilder("ffconcat version 1.0\n");
        for (var i = 0; i < seg.Frames.Count; i++)
        {
            var start = i == 0 ? 0 : seg.Frames[i].Time;
            var end = i + 1 < seg.Frames.Count ? seg.Frames[i + 1].Time : seg.Duration;
            frames.Append($"file '{Q(seg.Frames[i].File)}'\nduration {F(Math.Max(0.001, end - start))}\n");
        }
        frames.Append($"file '{Q(seg.Frames[^1].File)}'\n");
        var framesList = Path.Combine(dir, "frames.txt");
        await File.WriteAllTextAsync(framesList, frames.ToString());

        // Captions (and blank between them)
        var caps = new StringBuilder("ffconcat version 1.0\n");
        var blank = await CaptionPng(seg.Mode, null, 999, dir);
        var t = 0.0;
        var n = 0;
        string last = blank;
        foreach (var c in seg.Captions)
        {
            if (c.Start > t + 0.01)
                caps.Append($"file '{Q(blank)}'\nduration {F(c.Start - t)}\n");
            last = await CaptionPng(seg.Mode, c.Text, n++, dir);
            caps.Append($"file '{Q(last)}'\nduration {F(Math.Max(0.05, c.End - Math.Max(t, c.Start)))}\n");
            t = Math.Max(t, c.End);
        }
        if (seg.Duration > t + 0.01)
        {
            caps.Append($"file '{Q(blank)}'\nduration {F(seg.Duration - t)}\n");
            last = blank;
        }
        caps.Append($"file '{Q(last)}'\n");
        var capsList = Path.Combine(dir, "caps.txt");
        await File.WriteAllTextAsync(capsList, caps.ToString());

        var bg = await Background(seg.Mode);
        var mask = await Mask(seg.Mode);
        var (ax, ay, aw, ah, cx, cy) = seg.Mode == Mode.Desktop ? (DX, DY, DW, DH, DX, CapDY) : (PX, PY, PW, PH, CapPX, CapPY);
        var output = Path.Combine(workDir, name + ".mp4");
        var filter =
            $"[1:v]fps={Fps},scale={aw}:{ah}:flags=lanczos,format=rgba[app];" +
            $"[2:v]scale={aw}:{ah},format=gray[m];[app][m]alphamerge[am];" +
            $"[0:v][am]overlay={ax}:{ay}:format=auto[b];" +
            $"[3:v]fps={Fps},format=rgba[c];[b][c]overlay={cx}:{cy}:format=auto,fps={Fps},format=yuv420p[o]";
        await Ffmpeg($"-y -loop 1 -framerate {Fps} -i \"{bg}\" -f concat -safe 0 -i \"{framesList}\" -loop 1 -framerate {Fps} -i \"{mask}\" -f concat -safe 0 -i \"{capsList}\" " +
                     $"-filter_complex \"{filter}\" -map \"[o]\" -t {F(seg.Duration)} -r {Fps} -c:v libx264 -preset medium -crf 18 -pix_fmt yuv420p \"{output}\"");
        return output;
    }

    /// <summary>Title card, the segments, end card; fades between them.</summary>
    public async Task<string> Final(string titlePng, string endPng, IReadOnlyList<(string File, double Duration)> segments, string output,
        IReadOnlyList<VoiceCue>? voice = null, double titleSeconds = TitleSeconds, double endSeconds = EndSeconds)
    {
        var inputs = new StringBuilder();
        var filter = new StringBuilder();
        inputs.Append($"-loop 1 -framerate {Fps} -t {F(titleSeconds)} -i \"{titlePng}\" ");
        filter.Append($"[0:v]fps={Fps},format=yuv420p,fade=t=in:st=0:d=0.4,fade=t=out:st={F(titleSeconds - 0.45)}:d=0.45,setsar=1[v0];");
        for (var i = 0; i < segments.Count; i++)
        {
            inputs.Append($"-i \"{segments[i].File}\" ");
            var d = segments[i].Duration;
            filter.Append($"[{i + 1}:v]fps={Fps},format=yuv420p,fade=t=in:st=0:d=0.35,fade=t=out:st={F(Math.Max(0, d - 0.35))}:d=0.35,setsar=1[v{i + 1}];");
        }
        var endIndex = segments.Count + 1;
        inputs.Append($"-loop 1 -framerate {Fps} -t {F(endSeconds)} -i \"{endPng}\" ");
        filter.Append($"[{endIndex}:v]fps={Fps},format=yuv420p,fade=t=in:st=0:d=0.45,setsar=1[v{endIndex}];");
        for (var i = 0; i <= endIndex; i++)
            filter.Append($"[v{i}]");
        filter.Append($"concat=n={endIndex + 1}:v=1:a=0[o]");
        var audio = "";
        if (voice is { Count: > 0 })
        {
            // Every spoken sentence at its time on the timeline (cues are seconds from the start of the final video), mixed into one track
            var total = titleSeconds + segments.Sum(x => x.Duration) + endSeconds;
            for (var i = 0; i < voice.Count; i++)
            {
                inputs.Append($"-i \"{voice[i].File}\" ");
                var ms = (int)Math.Round(voice[i].Start * 1000);
                filter.Append($";[{endIndex + 1 + i}:a]aresample=48000,adelay={ms}:all=1[a{i}]");
            }
            filter.Append(';');
            for (var i = 0; i < voice.Count; i++)
                filter.Append($"[a{i}]");
            filter.Append($"amix=inputs={voice.Count}:duration=longest:normalize=0,apad=whole_dur={F(total)},atrim=0:{F(total)}[au]");
            audio = "-map \"[au]\" -c:a aac -b:a 160k ";
        }
        await Ffmpeg($"-y {inputs}-filter_complex \"{filter}\" -map \"[o]\" {audio}-c:v libx264 -preset slow -crf 20 -pix_fmt yuv420p -r {Fps} -movflags +faststart \"{output}\"");
        return output;
    }

    public static async Task Ffmpeg(string args)
    {
        var info = new ProcessStartInfo("ffmpeg", "-hide_banner -loglevel error " + args) { RedirectStandardError = true, UseShellExecute = false };
        using var p = Process.Start(info)!;
        var err = await p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        if (p.ExitCode != 0)
            throw new InvalidOperationException("ffmpeg failed: " + err + "\nargs: " + args);
    }
}
