using System.Globalization;
using System.Text.Json;
using Microsoft.Playwright;

namespace Recorder;

public enum Mode { Desktop, Phone }

/// <summary>One on-screen sentence of a segment: seconds from the start of the segment.</summary>
/// <summary>One on-screen sentence of a segment: seconds from the start of the segment. <paramref name="Spoken"/> is what the voice says, when it says more.</summary>
public record Caption(string Text, double Start, double End, string? Spoken = null)
{
    public string Said => Spoken ?? Text;
}

/// <summary>A chapter mark: seconds from the start of the segment.</summary>
public record Chapter(string Title, double Start);

/// <summary>A recorded segment: the frames (with their time), the captions and chapters, the mode it was recorded in.</summary>
public record SegmentRecording(Mode Mode, string FramesDir, List<(string File, double Time)> Frames, double Duration, List<Caption> Captions, List<Chapter> Chapters, List<VoiceCue> Voice);

/// <summary>
/// Records one segment of a video: a browser context logged in as one demo person, a single page whose screen is captured with
/// the DevTools screencast (a frame whenever something changes, with its time). The script drives the page with a visible fake
/// cursor and tells the captions; the captions are drawn later by <see cref="Renderer"/> next to or below the app.
/// </summary>
public sealed class Take : IAsyncDisposable
{
    public const int DesktopWidth = 1200, DesktopHeight = 675;   // CSS pixels; × 4/3 = 1600 × 900 frames
    public const double DesktopScale = 4.0 / 3.0;
    public const int PhoneWidth = 390, PhoneHeight = 844;        // × 2 = 780 × 1688 frames

    public Mode Mode { get; }
    public string Lang { get; }
    public IPage Page { get; private set; } = null!;
    public string BaseUrl { get; }
    public int ClubId { get; private set; }

    /// <summary>Values a scenario finds while preparing (e.g. a free day) and uses while recording.</summary>
    public Dictionary<string, object> Bag { get; } = [];

    private IBrowser browser = null!;
    private readonly IPlaywright playwright;
    private IBrowserContext context = null!;
    private ICDPSession cdp = null!;
    private readonly string framesDir;
    private readonly List<(string File, double Time)> frames = [];
    private readonly List<Caption> captions = [];
    private readonly List<Chapter> chapters = [];
    private readonly List<VoiceCue> voice = [];
    private double startTime = double.NaN;
    private string? currentCaption, currentSpoken;
    private double captionStart, captionMinEnd, voiceEnd;
    private bool recording;
    private int frameNo;

    private Take(IPlaywright playwright, Mode mode, string lang, string baseUrl, string framesDir)
    {
        this.playwright = playwright;
        Mode = mode;
        Lang = lang;
        BaseUrl = baseUrl.TrimEnd('/');
        this.framesDir = framesDir;
    }

    public static async Task<Take> Start(IPlaywright playwright, Mode mode, string lang, string baseUrl, string framesDir)
    {
        if (Directory.Exists(framesDir))
            Directory.Delete(framesDir, true);
        Directory.CreateDirectory(framesDir);
        var take = new Take(playwright, mode, lang, baseUrl, framesDir);
        await take.Open();
        return take;
    }

    private async Task Open()
    {
        // The screencast delivers frames in CSS pixels unless the browser itself runs at the scale factor
        var scale = Mode == Mode.Phone ? "2" : DesktopScale.ToString("0.######", CultureInfo.InvariantCulture);
        browser = await playwright.Chromium.LaunchAsync(new() { Channel = "msedge", Headless = true, Args = ["--hide-scrollbars", "--disable-features=Translate", $"--force-device-scale-factor={scale}"] });
        var locale = Lang == "de" ? "de-AT" : "en-US";
        var options = Mode == Mode.Phone
            ? new BrowserNewContextOptions
            {
                ViewportSize = new() { Width = PhoneWidth, Height = PhoneHeight },
                DeviceScaleFactor = 2, IsMobile = true, HasTouch = true, Locale = locale,
                UserAgent = "Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Mobile Safari/537.36",
            }
            : new BrowserNewContextOptions
            {
                ViewportSize = new() { Width = DesktopWidth, Height = DesktopHeight },
                DeviceScaleFactor = (float)DesktopScale, Locale = locale,
            };
        options.ColorScheme = ColorScheme.Light;
        options.TimezoneId = Lang == "de" ? "Europe/Vienna" : "America/New_York";
        context = await browser.NewContextAsync(options);
        await context.AddInitScriptAsync(Overlay.InitScript(Mode == Mode.Phone));
        Page = await context.NewPageAsync();
        Page.SetDefaultTimeout(20000);
    }

    /// <summary>Logs in as a demo person through the account picker (not recorded) and waits for the club.</summary>
    public async Task LogIn(string region, string persona, string? path = null)
    {
        await Page.GotoAsync($"{BaseUrl}/account/login?club={region}&as={persona}");
        var button = Page.Locator("button.demo-accounts__login");
        await button.WaitForAsync();
        await Page.WaitForTimeoutAsync(800);
        await button.ClickAsync();
        await Page.WaitForURLAsync(new System.Text.RegularExpressions.Regex("/clubs/\\d+/"));
        ClubId = int.Parse(System.Text.RegularExpressions.Regex.Match(Page.Url, "/clubs/(\\d+)/").Groups[1].Value);
        if (path is not null)
            await GotoQuiet(path);
        await Page.WaitForTimeoutAsync(2500);
    }

    /// <summary>Logs in with an email and password on the normal login page (not recorded).</summary>
    public async Task LogInWithPassword(string email, string password, string? path = null)
    {
        await Page.GotoAsync($"{BaseUrl}/account/login");
        await Page.WaitForTimeoutAsync(1500);
        var status = await Page.EvaluateAsync<int>("""
            async ([email, password]) => (await fetch('/api/Account/Login', { method: 'POST', headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ email, password, rememberMe: false }) })).status
            """, new object[] { email, password });
        if (status != 200)
            throw new InvalidOperationException($"Login of {email} failed: {status}");
        await Page.GotoAsync($"{BaseUrl}/");
        await Page.WaitForURLAsync(new System.Text.RegularExpressions.Regex("/clubs/\\d+/"), new() { Timeout = 20000 });
        ClubId = int.Parse(System.Text.RegularExpressions.Regex.Match(Page.Url, "/clubs/(\\d+)/").Groups[1].Value);
        if (path is not null)
            await GotoQuiet(path);
        await Page.WaitForTimeoutAsync(2500);
    }

    /// <summary>Replaces {club} with the club id of the logged in person.</summary>
    public string P(string path) => path.Replace("{club}", ClubId.ToString(CultureInfo.InvariantCulture));

    /// <summary>A full page load (shows the app's loading screen: only before recording or for a hard cut).</summary>
    public async Task GotoQuiet(string path)
    {
        await Page.GotoAsync(BaseUrl + P(path));
        await Page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await Page.WaitForTimeoutAsync(1500);
    }

    /// <summary>Navigates inside the app without reloading it (like following a link).</summary>
    public async Task Nav(string path, double wait = 1.8)
    {
        await Page.EvaluateAsync("p => Blazor.navigateTo(p)", P(path));
        await Wait(wait);
    }

    public async Task Record()
    {
        cdp = await context.NewCDPSessionAsync(Page);
        cdp.Event("Page.screencastFrame").OnEvent += OnFrame;
        var (w, h) = Mode == Mode.Phone ? (PhoneWidth * 2, PhoneHeight * 2) : ((int)Math.Round(DesktopWidth * DesktopScale), (int)Math.Round(DesktopHeight * DesktopScale));
        recording = true;
        await cdp.SendAsync("Page.startScreencast", new() { ["format"] = "jpeg", ["quality"] = 92, ["maxWidth"] = w, ["maxHeight"] = h, ["everyNthFrame"] = 1 });
        // Something must paint so the first frame arrives
        await Page.EvaluateAsync("() => window.__rec && window.__rec.nudge()");
        for (var i = 0; i < 50 && double.IsNaN(startTime); i++)
            await Task.Delay(100);
        if (double.IsNaN(startTime))
            startTime = Now();
        await Wait(0.6);
    }

    private void OnFrame(object? sender, JsonElement? e)
    {
        if (e is not { } ev)
            return;
        var sessionId = ev.GetProperty("sessionId").GetInt32();
        _ = cdp.SendAsync("Page.screencastFrameAck", new() { ["sessionId"] = sessionId });
        if (!recording)
            return;
        var time = ev.GetProperty("metadata").TryGetProperty("timestamp", out var ts) ? ts.GetDouble() : Now();
        var data = Convert.FromBase64String(ev.GetProperty("data").GetString()!);
        var file = Path.Combine(framesDir, $"{Interlocked.Increment(ref frameNo):D6}.jpg");
        File.WriteAllBytes(file, data);
        lock (frames)
        {
            if (double.IsNaN(startTime))
                startTime = time;
            frames.Add((file, time));
        }
    }

    private static double Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
    private double T => Now() - startTime;

    public Task Wait(double seconds) => Page.WaitForTimeoutAsync((float)(seconds * 1000));

    /// <summary>
    /// Shows a sentence. Waits first until the previous sentence was on screen long enough to read it (and was spoken).
    /// <paramref name="speak"/> is what the voice says instead, when it explains more than fits on screen; it runs on while the script clicks.
    /// </summary>
    public async Task Say(string text, bool waitToRead = false, double lead = 1.1, string? speak = null)
    {
        await FinishCaption();
        var clip = await Voice.Get(speak ?? text, Lang);   // fetched before the caption starts, so a slow answer never cuts into it
        currentCaption = text;
        currentSpoken = speak;
        captionStart = T;
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        captionMinEnd = captionStart + Math.Min(9, 2.2 + 0.3 * words);
        if (clip is not null)
        {
            // The voice starts just after the caption, and the caption stays until the sentence is finished
            voice.Add(new VoiceCue(clip.File, captionStart + Voice.Lead));
            voiceEnd = captionStart + Voice.Lead + clip.Duration;
            captionMinEnd = Math.Max(captionMinEnd, voiceEnd + Voice.Tail);
        }
        // The viewer reads what happens next before it happens
        await Wait(waitToRead ? captionMinEnd - T : lead);
    }

    /// <summary>
    /// Says one more sentence under the current caption, while the script goes on clicking: it follows the sentence being spoken,
    /// and the caption stays until it is finished. For steps that take longer than their caption is spoken.
    /// </summary>
    public async Task Narrate(string speak)
    {
        if (currentCaption is null || await Voice.Get(speak, Lang) is not { } clip)
            return;
        var start = Math.Max(T + 0.1, voiceEnd + 0.35);
        voice.Add(new VoiceCue(clip.File, start));
        voiceEnd = start + clip.Duration;
        captionMinEnd = Math.Max(captionMinEnd, voiceEnd + Voice.Tail);
        currentSpoken = (currentSpoken ?? currentCaption) + " " + speak;
    }

    /// <summary>A chapter starts with the next sentence.</summary>
    public async Task Chapter(string title, string say, bool waitToRead = false, string? speak = null)
    {
        await FinishCaption();
        chapters.Add(new Chapter(title, T));
        await Say(say, waitToRead, speak: speak);
    }

    private async Task FinishCaption()
    {
        if (currentCaption is null)
            return;
        var rest = captionMinEnd - T;
        if (rest > 0)
            await Wait(rest);
        captions.Add(new Caption(currentCaption, captionStart, T, currentSpoken));
        currentCaption = null;
    }

    // ---------- the fake cursor ----------

    private async Task<(double X, double Y)> Center(ILocator locator)
    {
        await locator.ScrollIntoViewIfNeededAsync();
        var box = await locator.BoundingBoxAsync() ?? throw new InvalidOperationException("Element has no box: " + locator);
        return (box.X + box.Width / 2, box.Y + box.Height / 2);
    }

    public async Task MoveTo(ILocator locator, double ms = 750)
    {
        var (x, y) = await Center(locator);
        await Page.EvaluateAsync("a => window.__rec.move(a[0], a[1], a[2])", new[] { x, y, ms });
        await Page.WaitForTimeoutAsync((float)ms + 120);
    }

    public async Task Click(ILocator locator, double after = 0.7)
    {
        locator = locator.Filter(new() { Visible = true }).First;
        await locator.WaitForAsync(new() { State = WaitForSelectorState.Visible });
        await MoveTo(locator);
        var (x, y) = await Center(locator);
        await Page.EvaluateAsync("a => window.__rec.ripple(a[0], a[1])", new[] { x, y });
        await Page.WaitForTimeoutAsync(180);
        await locator.ClickAsync();
        await Wait(after);
    }

    public async Task Type(ILocator locator, string text, double after = 0.5)
    {
        await Click(locator, 0.25);
        await locator.First.PressSequentiallyAsync(text, new() { Delay = 65 });
        await Wait(after);
    }

    /// <summary>Clears an input and types a new value.</summary>
    public async Task Retype(ILocator locator, string text, double after = 0.5)
    {
        await Click(locator, 0.25);
        await locator.First.SelectTextAsync();
        await Page.Keyboard.PressAsync("Backspace");
        await locator.First.PressSequentiallyAsync(text, new() { Delay = 65 });
        await Wait(after);
    }

    /// <summary>Scrolls an element smoothly to the middle of its scroll container.</summary>
    public async Task ScrollTo(ILocator locator, string block = "center", double after = 1.0)
    {
        await locator.First.EvaluateAsync("(e, b) => e.scrollIntoView({ behavior: 'smooth', block: b, inline: 'nearest' })", block);
        await Wait(after);
    }

    public async Task ScrollBy(double y, double after = 1.0)
    {
        await Page.EvaluateAsync("y => { const m = document.querySelector('.mud-dialog-content') && document.querySelector('.mud-dialog .mud-dialog-content'); (m && m.scrollHeight > m.clientHeight ? m : window).scrollBy({ top: y, behavior: 'smooth' }) }", y);
        await Wait(after);
    }

    public async Task HideCursor() => await Page.EvaluateAsync("() => window.__rec.hide()");

    /// <summary>Stops recording: the last sentence stays until now.</summary>
    public async Task<SegmentRecording> Stop(double hold = 1.5)
    {
        await Wait(hold);
        await FinishCaption();
        var duration = T;
        recording = false;
        try { await cdp.SendAsync("Page.stopScreencast"); } catch { }
        List<(string, double)> list;
        lock (frames)
            list = frames.Select(f => (f.File, f.Time - startTime)).Where(f => f.Item2 < duration).ToList();
        if (list.Count == 0)
            throw new InvalidOperationException("No frames were captured.");
        return new SegmentRecording(Mode, framesDir, list, duration, [.. captions], [.. chapters], [.. voice]);
    }

    public async ValueTask DisposeAsync()
    {
        try { await context.CloseAsync(); } catch { }
        try { await browser.CloseAsync(); } catch { }
    }
}

/// <summary>The page side of the recording: the fake cursor, the click ripple and hiding demo-only parts of the app.</summary>
public static class Overlay
{
    public static string InitScript(bool phone) => """
        (() => {
          try { localStorage.setItem('bookennis-theme', 'light'); } catch {}
          const PHONE = __PHONE__;
          function setup() {
            if (document.getElementById('__rec-style')) return;
            const style = document.createElement('style');
            style.id = '__rec-style';
            style.textContent = `
              .demo-banner { display: none !important; }
              #__rec-cursor { position: fixed; left: 0; top: 0; z-index: 2147483647; pointer-events: none;
                transition-property: transform; transition-timing-function: cubic-bezier(.45,.05,.25,1); will-change: transform; }
              #__rec-cursor.hidden { opacity: 0; }
              .__rec-ripple { position: fixed; z-index: 2147483646; pointer-events: none; width: 44px; height: 44px; margin: -22px 0 0 -22px;
                border-radius: 50%; border: 3px solid rgba(5,150,105,.9); background: rgba(5,150,105,.18); animation: __rec-r .55s ease-out forwards; }
              @keyframes __rec-r { from { transform: scale(.3); opacity: 1 } to { transform: scale(1.5); opacity: 0 } }
              #__rec-nudge { position: fixed; left: 0; top: 0; width: 1px; height: 1px; z-index: 2147483647; pointer-events: none; }`;
            document.documentElement.appendChild(style);
            const c = document.createElement('div');
            c.id = '__rec-cursor';
            c.innerHTML = PHONE
              ? '<div style="width:34px;height:34px;margin:-17px 0 0 -17px;border-radius:50%;background:rgba(15,23,42,.28);border:2px solid rgba(255,255,255,.9);box-shadow:0 2px 8px rgba(0,0,0,.25)"></div>'
              : '<svg width="28" height="28" viewBox="0 0 28 28" style="filter: drop-shadow(0 2px 3px rgba(0,0,0,.35))"><path d="M3 2 L3 22 L8.5 17 L12.5 26 L16 24.5 L12 15.8 L19.5 15.5 Z" fill="#0f172a" stroke="white" stroke-width="1.6" stroke-linejoin="round"/></svg>';
            const x0 = window.innerWidth * (PHONE ? .7 : .62), y0 = window.innerHeight * (PHONE ? .62 : .55);
            c.style.transform = `translate(${x0}px, ${y0}px)`;
            if (PHONE) c.classList.add('hidden');
            document.documentElement.appendChild(c);
            const n = document.createElement('div'); n.id = '__rec-nudge'; document.documentElement.appendChild(n);
          }
          window.__rec = {
            move(x, y, ms) {
              setup();
              const c = document.getElementById('__rec-cursor');
              c.classList.remove('hidden');
              c.style.transitionDuration = ms + 'ms';
              c.style.transform = `translate(${x}px, ${y}px)`;
            },
            ripple(x, y) {
              const r = document.createElement('div'); r.className = '__rec-ripple';
              r.style.left = x + 'px'; r.style.top = y + 'px';
              document.documentElement.appendChild(r); setTimeout(() => r.remove(), 700);
            },
            hide() { const c = document.getElementById('__rec-cursor'); if (c) c.classList.add('hidden'); },
            nudge() { setup(); const n = document.getElementById('__rec-nudge'); n.style.background = n.style.background ? '' : 'rgba(0,0,0,.01)'; },
          };
          if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', setup); else setup();
        })();
        """.Replace("__PHONE__", phone ? "true" : "false");
}
