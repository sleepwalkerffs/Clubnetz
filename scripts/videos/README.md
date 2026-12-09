# Tutorial videos

The tutorial videos of the website and their short loops are recorded from the **demo** (invented clubs and people,
never the dev database with real members) by a small Playwright program in `Recorder/`.

What it makes:

| Output | Where | In git |
|---|---|---|
| Videos, 1920 × 1080, H.264, no sound, with title and end card | `artifacts/videos/<lang>/<slug>.mp4` | no (uploaded to YouTube) |
| Subtitles of the on-screen texts | `artifacts/videos/<lang>/<slug>.vtt` | no |
| Upload sheet: titles, descriptions, chapters, tags | `artifacts/videos/UPLOAD.md` | no |
| Posters, 1280 × 720 | `website/videos/<lang>/<slug>.jpg` | yes |
| Loops, silent, 15–16 s, ≤ 1.5 MB, with a poster of the first frame | `website/videos/<lang>/loop-*.mp4` / `.jpg` | yes |
| Titles, descriptions, lengths, chapters, transcripts, tags | `website-src/data/videos.json` | yes |

## How it works

- Every video is a list of **segments** (`Recorder/Scenarios.cs`). A segment logs in as one demo person, on a phone
  (390 × 844, 2×) or a desktop (1200 × 675, 4/3×), and drives the app with a visible fake cursor while it shows short
  sentences. The screen is captured with the DevTools screencast of Microsoft Edge (`Recorder/Engine.cs`).
- `Recorder/Renderer.cs` puts the frames on the brand background with ffmpeg: the desktop app framed with the sentence
  below, the phone with the sentence beside it, plus title and end card.
- `Recorder/Loops.cs` cuts the loops out of the finished videos (the app window or the phone screen, no captions).
- Only what really works locally is shown. There are no Stripe or SumUp keys, so online payments are only mentioned,
  and the court sales video uses a booking credit.

## Run it

Needs: .NET 10 SDK, Microsoft Edge, ffmpeg with libx264 on the PATH, the dev services (PostgreSQL on 8432, Mailpit on
5125/5180).

1. Start the demo app on port 5082 (launch config `clubnetz-demo`, or
   `dotnet run -c Release --project src/backend/Bookennis.Api -- --urls http://localhost:5082 --Demo:Enabled=true --ConnectionString="Server=127.0.0.1;Port=8432;Database=clubnetz_demo;User Id=postgres;Password=password"`).
   It seeds the demo fresh on start: restart it before a full run, because the videos change data (bookings, payments).
2. For `set-up-your-club` only: start a normal instance (no demo mode, club registration is off in the demo) on an
   empty scratch database, e.g. create `clubnetz_video_setup` and run the built API with
   `--urls http://localhost:5085 --ConnectionString=...Database=clubnetz_video_setup...` and `ASPNETCORE_ENVIRONMENT=Development`
   (so its mails land in Mailpit, where the recorder confirms the new account).
3. Record:

   ```
   cd scripts/videos/Recorder
   dotnet run -- --lang en,de --setup-base http://localhost:5085
   dotnet run -- --lang en,de --loops --no-videos
   ```

   `--only slug,slug` records single videos. A video takes about as long as it lasts plus a minute.

4. Look at a few frames of every video before you use them, e.g. `ffmpeg -ss 20 -i video.mp4 -frames:v 1 check.jpg`.

## Notes

- The German texts use "ihr/euch" like the website; the app itself says "du".
- The demo's clubhouse host persona can't open its club yet, so the clubhouse video uses the club admin, who also holds
  the host permission.
- A poster is listed in `videos.json` only once its file exists, so the site build never points at a missing image.
