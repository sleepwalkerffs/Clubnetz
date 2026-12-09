using Microsoft.Playwright;

namespace Recorder;

/// <summary>
/// The tutorial videos: what is shown and what is said, in English (Lakeview Racquet Club) and German (TC Lindenau).
/// Only the demo data is ever recorded. Nothing is faked: online payments stop where the demo stops (it has no Stripe keys).
/// </summary>
public static partial class Scenarios
{
    public static IReadOnlyList<VideoDef> All =>
    [
        BookACourt,
        FindPlayers,
        MembershipFees,
    ];

    // ---------- helpers ----------

    public static ILocator Button(Take t, string name) => t.Page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });
    public static ILocator Dialog(Take t) => t.Page.Locator(".mud-dialog").Last;
    public static ILocator DialogButton(Take t, string name) => Dialog(t).GetByRole(AriaRole.Button, new() { Name = name, Exact = true });
    public static ILocator Option(Take t) => t.Page.Locator(".mud-popover-open .mud-list-item");

    /// <summary>Phone: opens the menu and follows the link whose address contains the path; desktop: clicks the link in the side menu.</summary>
    public static async Task OpenMenuItem(Take t, string hrefPart, double after = 2.2)
    {
        if (t.Mode == Mode.Phone)
            await t.Click(t.Page.Locator(".bookennis-appbar button").First, 1.0);
        await t.Click(t.Page.Locator($".bookennis-nav a[href*='{hrefPart}']"), after);
    }

    /// <summary>Before recording: the first day of the booking strip (from tomorrow) on which none of these first names plays.</summary>
    public static async Task FindFreeDay(Take t, params string[] firstNames)
    {
        await t.GotoQuiet("/clubs/{club}/booking");
        for (var i = 1; i < 7; i++)
        {
            await t.Page.Locator(".day-pill").Nth(i).ClickAsync();
            await t.Page.WaitForTimeoutAsync(1500);
            var names = await t.Page.Locator(".booking-block__names").AllInnerTextsAsync();
            if (!names.Any(n => firstNames.Any(f => n.Contains(f, StringComparison.Ordinal))))
            {
                t.Bag["day"] = i;
                t.Bag["dayNumber"] = (await t.Page.Locator(".day-pill").Nth(i).Locator(".day-pill__day").InnerTextAsync()).Trim();
                break;
            }
        }
        await t.GotoQuiet("/clubs/{club}/my-club");
    }

    /// <summary>Marks the first free slot of the booking grid at a time (label without "+") and returns it, the given court column first.</summary>
    public static async Task<ILocator> FreeSlot(Take t, string time, int preferredColumn = 4)
    {
        var found = await t.Page.EvaluateAsync<bool>("""
            ([time, col]) => {
              document.querySelectorAll('[data-rec-slot]').forEach(e => e.removeAttribute('data-rec-slot'));
              const slots = [...document.querySelectorAll('.day__slot')].filter(e => e.innerText.replace('+', '').trim() === time);
              const pick = slots.find(e => e.style.gridColumn.split('/')[0].trim() === String(col)) || slots[0];
              if (!pick) return false;
              pick.setAttribute('data-rec-slot', '1');
              return true;
            }
            """, new object[] { time, preferredColumn });
        if (!found)
            throw new InvalidOperationException($"No free slot at {time}");
        return t.Page.Locator("[data-rec-slot]");
    }

    /// <summary>Picks a day in an open MudDatePicker (dialog variant): clicks the input, then the day.</summary>
    public static async Task PickDate(Take t, ILocator input, string dayNumber)
    {
        await t.Click(input, 1.2);
        await t.Click(t.Page.Locator(".mud-picker-paper button.mud-day").Filter(new() { HasTextRegex = new System.Text.RegularExpressions.Regex(@$"^\s*{dayNumber}\s*$") }).Filter(new() { Visible = true }), 1.0);
    }

    // ---------- find players ----------

    private static VideoDef FindPlayers => new("find-players", "spielersuche", 4, "members",
        s => s.T("Find players without the group chat", "Spielersuche ohne Gruppenchat"),
        s => s.T("Ask members to play at a set time. They answer with one tap, and when the last spot is filled, Clubnetz books the court.",
                 "Fragt Mitglieder für eine bestimmte Zeit an. Sie sagen mit einem Tipp zu, und sobald alle Plätze voll sind, bucht Clubnetz den Platz."),
        s => s.T("find tennis partner, play request, tennis club app, court booking", "Tennispartner finden, Spielersuche, Vereins-App, Platzbuchung").Split(", "),
        s =>
        [
            new Segment(Mode.Phone, "Member", async t =>
            {
                await t.LogIn(s.Region, "Member");
                await FindFreeDay(t, s.T("Mike", "Lukas"), s.T("Sarah", "Sabine"));
            }, async t =>
            {
                await t.Chapter(s.T("Ask members to play", "Mitglieder anfragen"), s.T("Looking for a partner? Ask members directly in Clubnetz.", "Partner gesucht? Fragt Mitglieder direkt in Clubnetz an."));
                await OpenMenuItem(t, "/play-requests");
                await t.Say(s.T("Start a new request.", "Eine neue Anfrage starten."));
                await t.Click(t.Page.GetByText(s.T("New request", "Neue Anfrage"), new() { Exact = true }), 2.0);
                await t.Say(s.T("Choose the day, the time and the courts you like.", "Tag, Uhrzeit und passende Plätze wählen."));
                await PickDate(t, Dialog(t).Locator("input").First, (string)t.Bag["dayNumber"]);
                await t.Wait(1.5);
                await t.Say(s.T("Start from a saved group, or pick members by name.", "Mit einer gespeicherten Gruppe beginnen oder Mitglieder per Name auswählen."));
                var group = Dialog(t).Locator(".choice-chip").Filter(new() { HasText = s.T("Thursday crew", "Donnerstagsrunde") });
                await t.ScrollTo(group, "center", 1.2);
                await t.Click(group, 1.2);
                var search = Dialog(t).Locator(".pick input").First;
                await t.ScrollTo(search, "start", 1.2);
                await t.Type(search, s.T("Sarah", "Sabine"), 1.0);
                var row = Dialog(t).Locator("button.pick__row").Filter(new() { HasText = s.T("Sarah Miller", "Sabine Huber") });
                if (await row.First.GetAttributeAsync("aria-selected") != "true")
                    await t.Click(row, 1.2);
                await t.Say(s.T("Send it. No court is blocked while you wait for answers.", "Absenden. Solange ihr auf Antworten wartet, ist kein Platz blockiert."), true);
                await t.Click(DialogButton(t, s.T("Send request", "Anfrage senden")), 2.5);
                await t.Say(s.T("Everyone asked gets a push message.", "Alle Angefragten bekommen eine Push-Nachricht."));
                await t.Wait(2.5);
            }, Hold: 1.0),
            new Segment(Mode.Phone, "Parent", t => t.LogIn(s.Region, "Parent", "/clubs/{club}/play-requests"), async t =>
            {
                await t.Chapter(s.T("Say yes with one tap", "Mit einem Tipp zusagen"), s.T("The invited members answer with one tap.", "Die Angefragten antworten mit einem Tipp."));
                var card = t.Page.Locator(".request-card:not(.request-card--mine)").Filter(new() { HasText = s.T("Mike", "Lukas") }).First;
                await t.ScrollTo(card, "center", 1.5);
                await t.Click(card.GetByRole(AriaRole.Button, new() { Name = s.T("I'm in", "Ich bin dabei") }), 0.6);
                await t.Say(s.T("The last spot is filled: Clubnetz books the first free court.", "Der letzte Platz ist voll: Clubnetz bucht den ersten freien Platz."));
                await t.Wait(3.0);
                await t.Say(s.T("Booking rules and quotas are checked like for any booking.", "Buchungsregeln und Kontingente gelten wie bei jeder Buchung."));
            }, Hold: 2.0),
        ],
        PosterAt: 12);

    // ---------- membership fees ----------

    private static VideoDef MembershipFees => new("membership-fees", "mitgliedsbeitraege", 5, "treasurer",
        s => s.T("Membership fees in Clubnetz", "Mitgliedsbeiträge in Clubnetz"),
        s => s.T("Plans per season, members choose their plan themselves, and the treasurer sees who has paid and records transfers.",
                 "Tarife je Saison, Mitglieder wählen ihren Tarif selbst, und der Kassier sieht, wer bezahlt hat, und trägt Überweisungen ein."),
        s => s.T("membership fees, club treasurer, membership plans, tennis club software", "Mitgliedsbeitrag, Kassier, Tarife, Vereinsverwaltung, Tennisverein Software").Split(", "),
        s =>
        [
            new Segment(Mode.Desktop, "Treasurer", t => t.LogIn(s.Region, "Treasurer", "/clubs/{club}/membership-plans"), async t =>
            {
                await t.Chapter(s.T("Plans per season", "Tarife je Saison"), s.T("The treasurer enters the price list once per season.", "Der Kassier legt die Tarife einmal pro Saison an."));
                await t.Wait(1.0);
                var plans = t.Page.GetByText(s.T("In the order members see them", "In der Reihenfolge, in der Mitglieder sie sehen"));
                await t.ScrollTo(plans, "start", 1.5);
                await t.Say(s.T("Plans for one member, couples or families, for every sport or just one.", "Tarife für Einzelne, Paare oder Familien, für alle Sportarten oder nur eine."), true);
                await t.Click(Button(t, s.T("Plan", "Tarif")), 1.8);
                await t.Say(s.T("Each plan has a price, who it covers and which sports.", "Jeder Tarif hat einen Preis, gilt für bestimmte Personen und Sportarten."), true);
                await t.ScrollBy(300, 1.5);
                await t.Click(DialogButton(t, s.T("Cancel", "Abbrechen")), 1.0);
                await t.ScrollTo(t.Page.GetByText(s.T("Connect your club with Stripe", "Verbinde euren Verein mit Stripe")).First, "center", 1.2);
                await t.Say(s.T("With Stripe connected, members pay online straight to the club's account.", "Mit Stripe zahlen Mitglieder online direkt aufs Vereinskonto."), true);
            }, Hold: 0.8),
            new Segment(Mode.Phone, "Member", async t =>
            {
                await t.LogIn(s.Region, "Member", "/clubs/{club}/membership");
                // An order left from an earlier run is withdrawn first
                var withdraw = t.Page.GetByRole(AriaRole.Button, new() { Name = s.T("Withdraw", "Zurückziehen"), Exact = true });
                if (await withdraw.CountAsync() > 0)
                {
                    await withdraw.First.ClickAsync();
                    await t.Page.WaitForTimeoutAsync(1200);
                    var confirm = t.Page.Locator(".mud-dialog button").Filter(new() { HasText = s.T("Withdraw", "Zurückziehen") });
                    if (await confirm.CountAsync() > 0)
                        await confirm.Last.ClickAsync();
                    await t.Page.WaitForTimeoutAsync(1500);
                    await t.GotoQuiet("/clubs/{club}/membership");
                }
            }, async t =>
            {
                await t.Chapter(s.T("Members choose their plan", "Mitglieder wählen ihren Tarif"), s.T("Members choose their plan themselves.", "Mitglieder wählen ihren Tarif selbst."));
                var choose = t.Page.GetByRole(AriaRole.Button, new() { Name = s.T("Choose this plan", "Diesen Tarif wählen") });
                await t.ScrollTo(choose.First, "center", 1.5);
                await t.Click(choose, 2.0);
                await t.Say(s.T("Without online payment, they pay by transfer or in cash.", "Ohne Online-Zahlung zahlen sie per Überweisung oder bar."), true);
                await t.Wait(1.0);
            }, Hold: 1.0),
            new Segment(Mode.Desktop, "Treasurer", t => t.LogIn(s.Region, "Treasurer", "/clubs/{club}/membership-payments"), async t =>
            {
                await t.Chapter(s.T("Who has paid", "Wer hat bezahlt"), s.T("The treasurer sees at a glance who has paid.", "Der Kassier sieht auf einen Blick, wer bezahlt hat."), true);
                var search = t.Page.GetByPlaceholder(s.T("Search name or plan", "Name oder Tarif suchen"));
                await t.ScrollTo(search, "center", 1.4);
                await t.Say(s.T("The transfer came in? Find the member ...", "Die Überweisung ist da? Mitglied suchen ..."));
                await t.Type(search, s.T("Mike", "Lukas"), 1.5);
                await t.Say(s.T("... and mark the fee as paid.", "... und den Beitrag als bezahlt markieren."));
                await t.Click(Button(t, s.T("Mark as paid", "Als bezahlt markieren")), 1.8);
                await t.Click(Dialog(t).GetByText(s.T("Bank transfer", "Überweisung"), new() { Exact = true }), 1.0);
                await t.Click(DialogButton(t, s.T("Mark as paid", "Als bezahlt markieren")), 0.8);
                await t.Say(s.T("The member is enrolled for the season and gets a confirmation.", "Das Mitglied ist für die Saison eingeschrieben und bekommt eine Bestätigung."));
                await t.Wait(2.5);
                await t.Retype(search, " ", 0.3);
                await t.Page.Keyboard.PressAsync("Backspace");
                await t.Say(s.T("Received, open, who has no plan yet: everything in one list.", "Bezahlt, offen, wer noch keinen Tarif hat: alles in einer Liste."));
                await t.ScrollBy(-250, 2.5);
            }, Hold: 2.0),
        ],
        PosterAt: 8);

    // ---------- book a court ----------

    private static VideoDef BookACourt => new("book-a-court", "platz-buchen", 3, "members",
        s => s.T("Book a court on your phone", "Einen Platz am Handy buchen"),
        s => s.T("How members book a court with a partner in a few taps, see their next matches and add Clubnetz to the home screen.",
                 "So buchen Mitglieder in wenigen Schritten einen Platz mit Partner, sehen ihre nächsten Spiele und holen Clubnetz auf den Startbildschirm."),
        s => s.T("court booking, tennis club, padel, book a tennis court, club app", "Platzbuchung, Tennisverein, Padel, Tennisplatz buchen, Vereins-App").Split(", "),
        s =>
        [
            new Segment(Mode.Phone, "Member", async t =>
            {
                await t.LogIn(s.Region, "Member");
                await FindFreeDay(t, s.T("Mike", "Lukas"), s.T("Sarah", "Sabine"));
            }, async t =>
            {
                await t.Chapter(s.T("Open the booking grid", "Buchungsplan öffnen"), s.T("Members book a court in a few taps.", "Mitglieder buchen einen Platz in wenigen Schritten."));
                await t.Wait(1.5);
                await OpenMenuItem(t, "/booking");
                await t.Say(s.T("The grid shows every court of the day.", "Der Plan zeigt alle Plätze des Tages."));
                await t.Wait(2.5);
                await t.Click(t.Page.Locator(".day-pill").Nth((int)t.Bag.GetValueOrDefault("day", 2)), 1.8);

                await t.Chapter(s.T("Book with a partner", "Mit Partner buchen"), s.T("Pick a day, then tap a free slot.", "Tag wählen, dann auf eine freie Zeit tippen."));
                var slot = await FreeSlot(t, s.T("10:00 AM", "10:00"));
                await t.ScrollTo(slot, "center", 1.4);
                await t.Click(slot, 1.8);
                await t.Say(s.T("Choose the play mode and how long you play.", "Spielmodus und Dauer auswählen."));
                await t.Wait(1.2);
                await t.Click(Dialog(t).GetByText("1.5 h", new() { Exact = true }), 1.2);
                await t.Say(s.T("Add your partner by name.", "Den Partner mit Namen hinzufügen."));
                var search = Dialog(t).Locator(".player-selection input[type=text]");
                await t.ScrollTo(search, "center", 1.2);
                await t.Type(search, s.T("Sar", "Sab"), 1.2);
                await t.Click(Option(t), 1.2);
                await t.Say(s.T("Opening hours, prime time and quotas are checked automatically.", "Öffnungszeiten, Primetime und Kontingente prüft Clubnetz automatisch."), true);
                await t.Click(DialogButton(t, s.T("Book", "Buchen")), 0.6);
                await t.Say(s.T("Booked. Your partner is in the booking too.", "Gebucht. Euer Partner steht auch in der Buchung."));
                await t.Wait(3.5);

                await t.Chapter(s.T("Your next matches", "Eure nächsten Spiele"), s.T("Your next matches are on your start page.", "Eure nächsten Spiele stehen auf der Startseite."));
                await t.Nav("/clubs/{club}/my-club", 2.5);
                await t.ScrollBy(380, 2.5);

                await t.Chapter(s.T("Add to the home screen", "Auf den Startbildschirm"), s.T("Tip: add Clubnetz to your home screen from the browser menu.", "Tipp: Clubnetz über das Browsermenü zum Startbildschirm hinzufügen."));
                await t.Say(s.T("Then it opens like an app and can send push messages.", "Dann öffnet es sich wie eine App und kann Push-Nachrichten schicken."));
            }, Hold: 2),
        ],
        PosterAt: 14);
}
