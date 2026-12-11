using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Security;
using System.Security.Cryptography;
using System.Text;

namespace Recorder;

/// <summary>A spoken sentence: the audio file and its length in seconds.</summary>
public record VoiceClip(string File, double Duration);

/// <summary>A spoken sentence placed on the timeline of a segment: seconds from the start of the segment.</summary>
public record VoiceCue(string File, double Start);

/// <summary>
/// The voice-over: every caption is read by a male Azure neural voice. Needs the environment variables AZURE_SPEECH_KEY and
/// AZURE_SPEECH_REGION (e.g. westeurope); without them the videos stay silent. Clips are cached by text and voice in
/// artifacts/videos/_voice, so recording again costs nothing. The key is never written anywhere.
/// </summary>
public static class Voice
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly string? Key = Environment.GetEnvironmentVariable("AZURE_SPEECH_KEY");
    private static readonly string? Region = Environment.GetEnvironmentVariable("AZURE_SPEECH_REGION");

    public static string CacheDir { get; set; } = "";
    public static bool Off { get; set; }

    /// <summary>Test mode: the robotic voices installed in Windows, only to check the timing without an Azure key.</summary>
    public static bool Windows { get; set; }

    public static bool Enabled => !Off && (Windows || (!string.IsNullOrWhiteSpace(Key) && !string.IsNullOrWhiteSpace(Region)));

    /// <summary>The voice per language: an Austrian voice for the Austrian demo club, an American one for the US club.</summary>
    public static string VoiceName(string lang) => Windows ? (lang == "de" ? "Microsoft Stefan" : "Microsoft David Desktop")
        : lang == "de" ? "de-DE-Florian:DragonHDLatestNeural" : "en-US-AndrewNeural";

    /// <summary>Pause after a spoken sentence before the next caption may start.</summary>
    public const double Lead = 0.25, Tail = 0.45;

    public static async Task<VoiceClip?> Get(string text, string lang)
    {
        if (!Enabled)
            return null;
        var voice = VoiceName(lang);
        var spoken = Spoken(text);
        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(voice + "\n" + spoken)))[..16].ToLowerInvariant();
        var dir = Path.Combine(CacheDir, lang);
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, hash + (Windows ? ".wav" : ".mp3"));
        if (Windows && !File.Exists(file))
            await WindowsVoice(spoken, voice, file);
        if (!File.Exists(file))
        {
            var locale = voice[..5];
            var ssml = $"<speak version=\"1.0\" xmlns=\"http://www.w3.org/2001/10/synthesis\" xml:lang=\"{locale}\">" +
                       (voice.Contains("HD") // HD voices keep their own pace, as in the sample the user picked
                           ? $"<voice name=\"{voice}\">{SecurityElement.Escape(spoken)}</voice></speak>"
                           : $"<voice name=\"{voice}\"><prosody rate=\"-4%\">{SecurityElement.Escape(spoken)}</prosody></voice></speak>");
            using var request = new HttpRequestMessage(HttpMethod.Post, $"https://{Region}.tts.speech.microsoft.com/cognitiveservices/v1");
            request.Headers.Add("Ocp-Apim-Subscription-Key", Key);
            request.Headers.Add("X-Microsoft-OutputFormat", "audio-48khz-192kbitrate-mono-mp3");
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("clubnetz-video-recorder", "1.0"));
            request.Content = new StringContent(ssml, Encoding.UTF8, "application/ssml+xml");
            using var response = await Http.SendAsync(request);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Azure Speech answered {(int)response.StatusCode} for \"{spoken}\"");
            var tmp = file + ".tmp";
            await File.WriteAllBytesAsync(tmp, await response.Content.ReadAsByteArrayAsync());
            File.Move(tmp, file, true);
        }
        return new VoiceClip(file, await Duration(file));
    }

    /// <summary>What is read aloud: the caption without markdown stars and with words the voice would read wrongly.</summary>
    public static string Spoken(string text) => text.Replace("**", "").Replace("...", ",").Replace("…", ",").Replace(" – ", ", ").Trim();

    private static async Task WindowsVoice(string text, string voice, string file)
    {
        var script = "Add-Type -AssemblyName System.Speech; $s = New-Object System.Speech.Synthesis.SpeechSynthesizer; " +
                     $"try {{ $s.SelectVoice('{voice}') }} catch {{ }}; $s.SetOutputToWaveFile('{file.Replace("'", "''")}'); " +
                     $"$s.Speak('{text.Replace("'", "''")}'); $s.Dispose()";
        var info = new ProcessStartInfo("powershell", ["-NoProfile", "-Command", script]) { UseShellExecute = false };
        using var p = Process.Start(info)!;
        await p.WaitForExitAsync();
    }

    private static async Task<double> Duration(string file)
    {
        var info = new ProcessStartInfo("ffprobe", $"-v error -show_entries format=duration -of csv=p=0 \"{file}\"") { RedirectStandardOutput = true, UseShellExecute = false };
        using var p = Process.Start(info)!;
        var output = await p.StandardOutput.ReadToEndAsync();
        await p.WaitForExitAsync();
        return double.Parse(output.Trim(), CultureInfo.InvariantCulture);
    }
}
