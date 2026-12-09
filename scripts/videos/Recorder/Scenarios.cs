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
        Overview,
        BookACourt,
        FindPlayers,
        MembershipFees,
        EventsAndNews,
        Clubhouse,
        Accounting,
        CourtSales,
        SetUpYourClub,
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

    public static ILocator Field(Take t, string label) => t.Page.GetByLabel(label, new() { Exact = true }).Filter(new() { Visible = true }).First;
    public static ILocator DialogField(Take t, string label) => Dialog(t).GetByLabel(label, new() { Exact = true }).Filter(new() { Visible = true }).First;
    public static ILocator MenuItem(Take t, string text) => t.Page.Locator(".mud-popover-open .mud-menu-item, .mud-popover-open .mud-list-item").Filter(new() { HasText = text });

    // ---------- events and news ----------

    private static VideoDef EventsAndNews => new("events-and-news", "veranstaltungen-und-news", 6, "board",
        s => s.T("Club events and news in Clubnetz", "Termine und Neuigkeiten in Clubnetz"),
        s => s.T("Put work efforts, parties and tournaments in the club calendar, collect registrations with your own questions and post news.",
                 "Arbeitseinsätze, Feste und Turniere in den Vereinskalender stellen, Anmeldungen mit eigenen Fragen sammeln und Neuigkeiten posten."),
        s => s.T("club calendar, event registration, club news, tennis club app", "Vereinskalender, Veranstaltung Anmeldung, Vereinsnews, Vereins-App").Split(", "),
        s =>
        [
            new Segment(Mode.Desktop, "Admin", t => t.LogIn(s.Region, "Admin", "/clubs/{club}/calendar"), async t =>
            {
                await t.Chapter(s.T("Plan an event", "Einen Termin planen"), s.T("Work efforts, parties and tournaments: all in one club calendar.", "Arbeitseinsätze, Feste und Turniere: alles in einem Vereinskalender."), true);
                await t.Click(t.Page.GetByRole(AriaRole.Link, new() { Name = s.T("New event", "Neuer Termin") }), 2.0);
                await t.Type(Field(t, s.T("Title", "Titel")), s.T("Season opening party", "Saisoneröffnungsfest"), 0.6);
                await t.Click(t.Page.Locator("button.choice-chip").Filter(new() { HasText = s.T("Social", "Geselliges") }), 0.6);
                await t.Type(Field(t, s.T("Location (optional)", "Ort (optional)")), s.T("Clubhouse", "Clubhaus"), 0.8);
                await t.Say(s.T("Members register in the app. You set the places and the deadline.", "Mitglieder melden sich in der App an. Plätze und Frist legt ihr fest."));
                var max = Field(t, s.T("Max. participants (optional)", "Max. Teilnehmer (optional)"));
                await t.ScrollTo(max, "center", 1.2);
                await t.Type(max, "60", 1.0);
                await t.Say(s.T("Ask what you need to know, like who stays for food.", "Fragt, was ihr wissen müsst, zum Beispiel wer zum Essen bleibt."));
                await t.Click(Button(t, s.T("Add question", "Frage hinzufügen")), 1.0);
                await t.Click(MenuItem(t, s.T("Yes / No question", "Ja / Nein Frage")), 1.0);
                var q = Field(t, s.T("Question", "Frage"));
                await t.ScrollTo(q, "center", 1.0);
                await t.Type(q, s.T("Staying for the barbecue?", "Bleibt ihr zum Grillen?"), 1.0);
                await t.Say(s.T("When you publish, members get a push message and an email.", "Beim Veröffentlichen bekommen Mitglieder eine Push-Nachricht und eine E-Mail."), true);
                await t.Click(Button(t, s.T("Create event", "Termin erstellen")), 3.0);
            }, Hold: 1.0),
            new Segment(Mode.Phone, "Member", async t =>
            {
                await t.LogIn(s.Region, "Member", "/clubs/{club}/calendar");
                // A registration left from an earlier run is withdrawn first
                await t.Page.Locator("a[href*='/calendar/']").Filter(new() { HasText = s.T("Holiday Party", "Weihnachtsfeier") }).First.ClickAsync();
                await t.Page.WaitForTimeoutAsync(2500);
                t.Bag["event"] = new Uri(t.Page.Url).AbsolutePath;
                var withdraw = t.Page.GetByRole(AriaRole.Button, new() { Name = s.T("Withdraw", "Abmelden"), Exact = true });
                if (await withdraw.CountAsync() > 0)
                {
                    await withdraw.First.ClickAsync();
                    await t.Page.WaitForTimeoutAsync(1200);
                    var confirm = t.Page.Locator(".mud-dialog button").Filter(new() { HasText = s.T("Withdraw", "Abmelden") });
                    if (await confirm.CountAsync() > 0) await confirm.Last.ClickAsync();
                    await t.Page.WaitForTimeoutAsync(1500);
                }
                await t.GotoQuiet("/clubs/{club}/calendar");
            }, async t =>
            {
                await t.Chapter(s.T("Members register", "Mitglieder melden sich an"), s.T("Members see every event in the calendar.", "Mitglieder sehen alle Termine im Kalender."));
                await t.Click(t.Page.Locator("a[href*='/calendar/']").Filter(new() { HasText = s.T("Holiday Party", "Weihnachtsfeier") }), 2.0);
                await t.Say(s.T("They register with family and answer your questions.", "Sie melden sich mit Familie an und beantworten eure Fragen."));
                var plus = t.Page.GetByRole(AriaRole.Button, new() { Name = "+", Exact = true });
                await t.ScrollTo(plus, "center", 1.2);
                await t.Click(plus, 1.0);
                await t.Click(t.Page.Locator("button.choice-chip").Filter(new() { HasText = s.T("Mushroom risotto (vegetarian)", "Gemüsestrudel (vegetarisch)") }), 1.0);
                var register = t.Page.GetByRole(AriaRole.Button, new() { Name = s.T("Register (2)", "Anmelden (2)") });
                await t.ScrollTo(register, "center", 1.0);
                await t.Click(register, 2.0);
                await t.Say(s.T("The organizers see the participants and the totals for food.", "Die Organisatoren sehen Teilnehmer und die Summen fürs Essen."));
                await t.ScrollBy(500, 3.0);
            }, Hold: 1.0),
            new Segment(Mode.Desktop, "Admin", t => t.LogIn(s.Region, "Admin", "/clubs/{club}/news"), async t =>
            {
                await t.Chapter(s.T("Post news", "Neuigkeiten posten"), s.T("News reach everyone in the app, no mailing list needed.", "Neuigkeiten erreichen alle in der App, ohne Verteilerliste."), true);
                await t.Click(t.Page.GetByRole(AriaRole.Link, new() { Name = s.T("New announcement", "Neue Mitteilung") }), 2.0);
                await t.Type(Field(t, s.T("Title", "Titel")), s.T("Courts open on April 3", "Plätze ab 3. April offen"), 0.6);
                await t.Type(Field(t, "Text"), s.T("The outdoor courts open on **April 3**. See you there!", "Die Freiplätze öffnen am **3. April**. Bis bald am Platz!"), 1.0);
                await t.Say(s.T("Pin it to the top, attach files, or also send it as an email.", "Oben anheften, Dateien anhängen oder auch als E-Mail senden."), true);
                await t.Click(t.Page.GetByLabel(s.T("Pin to the top", "Oben anheften")), 1.0);
                await t.Click(Button(t, s.T("Publish", "Veröffentlichen")), 2.5);
                await t.Say(s.T("Published. Pinned news also show on My club.", "Veröffentlicht. Angeheftete Neuigkeiten stehen auch auf Mein Verein."));
                await t.Wait(2.0);
            }, Hold: 2.0),
        ],
        PosterAt: 10);

    // ---------- clubhouse ----------
    // The demo's clubhouse host persona can't open its club (reported), so the admin, who also holds the host permission, plays the host.

    private static VideoDef Clubhouse => new("clubhouse", "clubhaus", 7, "clubhouse",
        s => s.T("Clubhouse tabs in Clubnetz", "Clubhaus-Rechnungen in Clubnetz"),
        s => s.T("Put food and drinks on a member's tab with a tap. Members see their tab in the app, and the host takes the payment.",
                 "Speisen und Getränke mit einem Tipp auf die Rechnung buchen. Mitglieder sehen ihre Rechnung in der App, der Wirt kassiert."),
        s => s.T("clubhouse, bar tab, club bar, tennis club app", "Clubhaus, Vereinsheim, Getränkeliste, Strichliste, Vereins-App").Split(", "),
        s =>
        [
            new Segment(Mode.Desktop, "Admin", t => t.LogIn(s.Region, "Admin", "/clubs/{club}/clubhouse"), async t =>
            {
                await t.Chapter(s.T("A tab for every guest", "Eine Rechnung für jeden Gast"), s.T("No more tally sheet: every guest gets a tab in the app.", "Schluss mit der Strichliste: Jeder Gast bekommt eine Rechnung in der App."), true);
                await t.Say(s.T("Who is playing today comes first. Or search by name.", "Wer heute spielt, steht oben. Oder per Name suchen."));
                var search = Field(t, s.T("Find a guest", "Gast suchen"));
                await t.Type(search, s.T("Sarah", "Sabine"), 1.2);
                await t.Click(t.Page.Locator("button.clubhouse-guest").Filter(new() { HasText = s.T("Sarah Miller", "Sabine Huber") }), 2.0);
                await t.Say(s.T("One tap per item puts it on the tab.", "Ein Tipp pro Artikel bucht ihn auf die Rechnung."));
                var item1 = t.Page.Locator("button.clubhouse-item__tap").Filter(new() { HasText = s.T("Draft beer", "Bier 0,5 l") });
                var item2 = t.Page.Locator("button.clubhouse-item__tap").Filter(new() { HasText = s.T("Club sandwich", "Schnitzelsemmel") });
                await t.Click(item1, 1.0);
                await t.Click(item1, 1.0);
                await t.Click(item2, 1.5);
                await t.Say(s.T("The menu and prices are yours to set.", "Karte und Preise legt ihr selbst fest."), true);
            }, Hold: 0.8),
            new Segment(Mode.Phone, "Parent", t => t.LogIn(s.Region, "Parent"), async t =>
            {
                await t.Chapter(s.T("Members see their tab", "Mitglieder sehen ihre Rechnung"), s.T("Members see their open tab on My club.", "Mitglieder sehen ihre offene Rechnung auf Mein Verein."));
                var card = t.Page.Locator(".clubhouse-card");
                await t.ScrollTo(card, "center", 1.5);
                await t.Click(card.GetByRole(AriaRole.Button, new() { Name = "Details" }), 2.0);
                await t.Say(s.T("With SumUp connected, they can also pay right in the app.", "Mit SumUp können sie auch direkt in der App bezahlen."), true);
            }, Hold: 1.0),
            new Segment(Mode.Desktop, "Admin", t => t.LogIn(s.Region, "Admin", "/clubs/{club}/clubhouse"), async t =>
            {
                await t.Chapter(s.T("Pay at the bar", "An der Bar bezahlen"), s.T("Time to pay: open the tab ...", "Zeit zu zahlen: Rechnung öffnen ..."));
                await t.Click(t.Page.Locator("a.clubhouse-tab").Filter(new() { HasText = s.T("Sarah Miller", "Sabine Huber") }), 1.8);
                await t.Say(s.T("... and note how the guest paid.", "... und notieren, wie der Gast bezahlt hat."));
                await t.Click(t.Page.Locator("button.clubhouse-pay"), 1.5);
                await t.Click(Dialog(t).GetByText(s.T("Cash", "Bar"), new() { Exact = true }), 2.5);
                await t.Say(s.T("Every payment of the day is listed for the cash count.", "Jede Zahlung des Tages steht in der Liste für die Kassa."), true);
                await t.Click(Chip(t, s.T("Paid", "Bezahlt")), 2.5);
            }, Hold: 2.0),
        ],
        PosterAt: 8);

    public static ILocator Chip(Take t, string text) => t.Page.Locator("button.choice-chip").Filter(new() { HasTextRegex = new System.Text.RegularExpressions.Regex(@"^\s*" + System.Text.RegularExpressions.Regex.Escape(text) + @"\s*$") });

    // ---------- accounting ----------

    private static VideoDef Accounting => new("accounting", "buchhaltung", 8, "treasurer",
        s => s.T("Club accounting in Clubnetz", "Vereinsbuchhaltung in Clubnetz"),
        s => s.T("Income and expenses with receipts, bank statement import and the annual report: the club's books, right next to the members.",
                 "Einnahmen und Ausgaben mit Belegen, Kontoauszug-Import und Jahresbericht: die Vereinsbuchhaltung direkt neben den Mitgliedern."),
        s => s.T("club accounting, treasurer, nonprofit bookkeeping, annual report, tennis club software", "Vereinsbuchhaltung, Kassier, Einnahmen-Ausgaben-Rechnung, Rechnungsprüfer, Vereinssoftware").Split(", "),
        s =>
        [
            new Segment(Mode.Desktop, "Treasurer", t => t.LogIn(s.Region, "Treasurer", "/clubs/{club}/finances"), async t =>
            {
                await t.Chapter(s.T("The club's books", "Die Bücher des Vereins"), s.T("Income, expenses and every money account at a glance.", "Einnahmen, Ausgaben und alle Geldkonten auf einen Blick."), true);
                await t.ScrollBy(320, 2.0);
                await t.ScrollBy(-320, 0.6);
                await t.Chapter(s.T("Book an expense", "Eine Ausgabe buchen"), s.T("A new expense takes a few seconds.", "Eine neue Ausgabe dauert ein paar Sekunden."));
                await t.Click(Chip(t, s.T("Entries", "Buchungen")), 1.5);
                await t.Click(Button(t, s.T("New entry", "Neue Buchung")), 1.5);
                await t.Click(Dialog(t).Locator("button.choice-chip").Filter(new() { HasText = s.T("Expense", "Ausgabe") }), 0.8);
                await t.Type(DialogField(t, "Text"), s.T("New nets for courts 3 and 4", "Neue Netze für Platz 3 und 4"), 0.8);
                var category = DialogField(t, s.T("Category", "Kategorie"));
                await t.Page.Keyboard.PressAsync("Tab");
                await t.Wait(0.5);
                await t.Click(category, 1.0);
                await t.Click(Option(t).Filter(new() { HasText = s.T("Court maintenance", "Platzpflege") }).First, 0.8);
                await t.Retype(DialogField(t, s.T("Amount", "Betrag")), "240", 0.8);
                await t.Say(s.T("Attach the receipt as a photo or PDF for the auditors.", "Den Beleg als Foto oder PDF anhängen, für die Rechnungsprüfer."), true);
                await t.Click(DialogButton(t, s.T("Save", "Speichern")), 2.0);
                await t.Chapter(s.T("Bank statements", "Kontoauszüge"), s.T("Import the bank statement and match each line with its entry.", "Kontoauszug importieren und jede Zeile ihrer Buchung zuordnen."), true);
                await t.Click(Chip(t, s.T("Reconcile", "Abgleich")), 1.0);
                await t.Say(s.T("Membership fees, court sales and the clubhouse can be booked automatically.", "Mitgliedsbeiträge, Platzverkauf und Clubhaus können automatisch gebucht werden."), true);
                await t.Chapter(s.T("Reports", "Auswertungen"), s.T("Reports by category, next to the year before.", "Auswertungen nach Kategorie, neben dem Vorjahr."));
                await t.Click(Chip(t, s.T("Reports", "Auswertungen")), 2.0);
                await t.Say(s.T("The annual report for the general meeting is one click: PDF or Excel.", "Der Jahresbericht für die Hauptversammlung ist ein Klick: PDF oder Excel."), true);
                await t.ScrollBy(250, 1.5);
            }, Hold: 2.0),
        ],
        PosterAt: 6);

    // ---------- court sales ----------
    // No Stripe keys locally: the video shows the credit path, which really works, and says so.

    public static string DemoEmail(string fullName)
    {
        static string Local(string n)
        {
            var b = new System.Text.StringBuilder();
            foreach (var c in n.ToLowerInvariant())
                b.Append(c switch { 'ä' => "ae", 'ö' => "oe", 'ü' => "ue", 'ß' => "ss", _ => c is >= 'a' and <= 'z' or >= '0' and <= '9' ? c.ToString() : "" });
            return b.ToString();
        }
        var parts = fullName.Trim().Split(' ', 2);
        return $"{Local(parts[0])}.{Local(parts[1])}@demo.clubnetz.app";
    }

    private static string? buyer;

    private static VideoDef CourtSales => new("court-sales", "platzverkauf", 9, "board",
        s => s.T("Sell court time to non-members", "Platzzeit an Nichtmitglieder verkaufen"),
        s => s.T("Sell free court time to non-members: prices per court, weekday and time, booking credits, and online payment with Stripe.",
                 "Freie Platzzeiten an Nichtmitglieder verkaufen: Preise je Platz, Wochentag und Uhrzeit, Buchungsguthaben und Online-Zahlung mit Stripe."),
        s => s.T("court rental, sell court time, guest booking, tennis club software", "Platzvermietung, Platzzeit verkaufen, Gastbuchung, Tennisverein Software").Split(", "),
        s =>
        [
            new Segment(Mode.Desktop, "Admin", async t =>
            {
                await t.LogIn(s.Region, "Admin", "/clubs/{club}/membership-payments");
                await t.Page.Locator("button.choice-chip").Filter(new() { HasText = s.T("Open ·", "Offen ·") }).First.ClickAsync();
                await t.Page.WaitForTimeoutAsync(1500);
                buyer = (await t.Page.Locator(".payment-row__name").First.InnerTextAsync()).Trim();
                await t.GotoQuiet("/clubs/{club}/court-sales");
            }, async t =>
            {
                await t.Chapter(s.T("Prices for court time", "Preise für Platzzeit"), s.T("Members who are not enrolled can buy free court time.", "Wer nicht eingeschrieben ist, kann freie Platzzeit kaufen."), true);
                var prices = t.Page.GetByRole(AriaRole.Button, new() { Name = s.T("Add price", "Preis hinzufügen") });
                await t.ScrollTo(prices, "start", 1.2);
                await t.Say(s.T("You set the price per hour, by court, weekday and time.", "Ihr legt den Stundenpreis fest, je Platz, Wochentag und Uhrzeit."), true);
                await t.Chapter(s.T("Credits and online payment", "Guthaben und Online-Zahlung"), s.T("With Stripe, they pay by card. This demo has no Stripe account.", "Mit Stripe zahlen sie mit Karte. Diese Demo hat kein Stripe-Konto."), true);
                await t.ScrollBy(-2000, 0.6);
                await t.Say(s.T("So here the club gives a booking credit instead.", "Hier vergibt der Verein deshalb ein Buchungsguthaben."));
                await t.Click(Chip(t, s.T("Credits", "Guthaben")), 1.2);
                await t.Click(Button(t, s.T("Give credits", "Guthaben vergeben")), 1.2);
                await t.Type(DialogField(t, s.T("Member", "Mitglied")), buyer!.Split(' ')[0], 1.0);
                await t.Click(Dialog(t).Locator("button").Filter(new() { HasText = buyer }), 1.0);
                await t.Click(DialogButton(t, s.T("Give 1", "1 vergeben")), 2.5);
            }, Hold: 0.8),
            new Segment(Mode.Phone, "Buyer", async t =>
            {
                await t.LogInWithPassword(DemoEmail(buyer!), "Clubnetz-Demo1!", "/clubs/{club}/booking");
            }, async t =>
            {
                await t.Chapter(s.T("Buy a slot", "Einen Platz kaufen"), s.T("Non-members see the prices right on the booking page.", "Nichtmitglieder sehen die Preise direkt auf der Buchungsseite."), true);
                await t.Click(t.Page.Locator(".day-pill").Nth(2), 1.5);
                var slot = await FreeSlot(t, s.T("10:00 AM", "10:00"));
                await t.ScrollTo(slot, "center", 1.0);
                await t.Say(s.T("They tap a free slot and pick how long.", "Sie tippen auf einen freien Platz und wählen die Dauer."));
                await t.Click(slot, 2.0);
                await t.Click(Dialog(t).GetByText("1 h", new() { Exact = true }), 1.2);
                await t.Say(s.T("One credit pays for up to an hour.", "Ein Guthaben zahlt bis zu einer Stunde."), true);
                await t.Click(DialogButton(t, s.T("Book with 1 credit", "Mit 1 Guthaben buchen")), 2.5);
                await t.Say(s.T("Booked. The treasurer sees every sale in one list.", "Gebucht. Der Kassier sieht jeden Verkauf in einer Liste."));
                await t.Wait(2.0);
            }, Hold: 2.0),
        ],
        PosterAt: 6);

    // ---------- set up your club ----------
    // Runs against a second, normal instance (club registration is off in the demo) on an empty scratch database.
    // The email is confirmed off camera through the local Mailpit (http://localhost:5180), which catches every mail.

    private static string? setupEmail;
    private const string SetupPassword = "Video-Setup1!";

    private static async Task ConfirmEmail(Take t, string email)
    {
        using var http = new HttpClient { BaseAddress = new Uri("http://localhost:5180") };
        string? link = null;
        for (var i = 0; i < 20 && link is null; i++)
        {
            await Task.Delay(1000);
            var search = System.Text.Json.JsonDocument.Parse(await http.GetStringAsync($"/api/v1/search?query=to:{Uri.EscapeDataString(email)}"));
            var messages = search.RootElement.GetProperty("messages");
            if (messages.GetArrayLength() == 0) continue;
            var id = messages[0].GetProperty("ID").GetString();
            var message = System.Text.Json.JsonDocument.Parse(await http.GetStringAsync($"/api/v1/message/{id}"));
            var html = message.RootElement.GetProperty("HTML").GetString() ?? message.RootElement.GetProperty("Text").GetString() ?? "";
            var m = System.Text.RegularExpressions.Regex.Match(html, @"https?://[^""'\s<>]+/Account/ConfirmEmail\?[^""'\s<>]+");
            if (m.Success) link = System.Net.WebUtility.HtmlDecode(m.Value);
        }
        if (link is null) throw new InvalidOperationException("No confirmation mail for " + email);
        var uri = new Uri(link);
        await t.Page.GotoAsync(t.BaseUrl + uri.PathAndQuery);
        await t.Page.WaitForTimeoutAsync(2500);
    }

    private static VideoDef SetUpYourClub => new("set-up-your-club", "verein-einrichten", 2, "board",
        s => s.T("Set up your club in Clubnetz", "Euren Verein in Clubnetz einrichten"),
        s => s.T("Create an account, register your club, set courts, opening hours and seasons, and invite your members: a walkthrough for the board.",
                 "Konto anlegen, Verein registrieren, Plätze, Öffnungszeiten und Saison festlegen und die Mitglieder einladen: eine Anleitung für den Vorstand."),
        s => s.T("tennis club software, club setup, court booking system, club management", "Tennisverein Software, Verein einrichten, Platzbuchungssystem, Vereinsverwaltung").Split(", "),
        s =>
        [
            new Segment(Mode.Desktop, "New admin", async t =>
            {
                setupEmail = $"{s.T("daniel.brooks", "markus.hofer")}+{DateTime.Now:MMddHHmmss}@example.test";
                await t.GotoQuiet("/account/register");
            }, async t =>
            {
                await t.Chapter(s.T("Create your account", "Konto anlegen"), s.T("Start with a free account for yourself.", "Zuerst legt ihr ein kostenloses Konto für euch an."));
                await t.Type(Field(t, s.T("First name", "Vorname")), s.T("Daniel", "Markus"), 0.3);
                await t.Type(Field(t, s.T("Last name", "Nachname")), s.T("Brooks", "Hofer"), 0.3);
                await t.Type(Field(t, "Email"), setupEmail!, 0.4);
                await t.Type(Field(t, s.T("Password", "Passwort")), SetupPassword, 0.3);
                await t.Type(Field(t, s.T("Repeat password", "Passwort wiederholen")), SetupPassword, 0.5);
                await t.Say(s.T("No credit card. You confirm your email with one click.", "Ohne Kreditkarte. Die E-Mail bestätigt ihr mit einem Klick."));
                var consent = t.Page.Locator(".mud-checkbox").Last;
                await t.ScrollTo(consent, "center", 0.8);
                await t.Click(consent, 0.6);
                await t.Click(t.Page.Locator("button[type=submit]"), 3.0);
            }, Hold: 1.0, BaseUrl: s.SetupBase),
            new Segment(Mode.Desktop, "New admin", async t =>
            {
                await t.GotoQuiet("/account/login");
                await ConfirmEmail(t, setupEmail!);
                await t.Page.GotoAsync(t.BaseUrl + "/account/login");
                await t.Page.WaitForTimeoutAsync(1500);
                var status = await t.Page.EvaluateAsync<int>("""
                    async ([email, password]) => (await fetch('/api/Account/Login', { method: 'POST', headers: { 'Content-Type': 'application/json' },
                        body: JSON.stringify({ email, password, rememberMe: false }) })).status
                    """, new object[] { setupEmail!, SetupPassword });
                if (status != 200) throw new InvalidOperationException("Login failed: " + status);
                await t.GotoQuiet("/register-club");
                await t.Page.WaitForTimeoutAsync(1500);
            }, async t =>
            {
                await t.Chapter(s.T("Register your club", "Verein registrieren"), s.T("Then register your club. You become its admin.", "Dann registriert ihr den Verein. Ihr werdet sein Admin."), true);
                await t.Type(Field(t, s.T("Name of the club", "Name des Vereins")), s.T("Riverside Tennis Club", "TC Seewinkel"), 0.8);
                await t.Say(s.T("The sport sets the play modes. The country sets time zone and currency.", "Die Sportart bringt die Spielarten mit, das Land Zeitzone und Währung."));
                if (!s.De)
                {
                    await t.Click(t.Page.Locator(".mud-select").Filter(new() { HasText = "Country" }).First, 1.0);
                    await t.Click(Option(t).Filter(new() { HasText = "United States" }).First, 1.5);
                }
                await t.Wait(1.5);
                var courts = t.Page.GetByText(s.T("Number of courts", "Anzahl der Plätze"));
                await t.ScrollTo(courts, "start", 1.0);
                await t.Say(s.T("How many courts, opening hours and prime time ...", "Wie viele Plätze, Öffnungszeiten und Hauptspielzeit ..."));
                var plus = t.Page.GetByRole(AriaRole.Button, new() { Name = "+" }).First;
                await t.Click(plus, 0.5);
                await t.Click(plus, 1.2);
                await t.Say(s.T("... and the dates of your first season.", "... und die Daten der ersten Saison."), true);
                var submit = t.Page.GetByRole(AriaRole.Button, new() { Name = s.T("Register club", "Verein registrieren") });
                await t.ScrollTo(submit, "center", 1.0);
                await t.Say(s.T("You try everything free for 30 days, without obligation.", "Ihr testet alles 30 Tage kostenlos und unverbindlich."), true);
                await t.Click(submit, 4.0);
                await t.Chapter(s.T("Courts, hours and seasons", "Plätze, Zeiten und Saisonen"), s.T("Everything can be changed later in the club settings.", "Alles lässt sich später in den Vereinseinstellungen ändern."), true);
                await t.ScrollBy(450, 2.5);
                await t.Say(s.T("Limit bookings per week, keep prime time for adults ...", "Buchungen pro Woche begrenzen, Hauptspielzeit für Erwachsene ..."), true);
                await t.ScrollBy(650, 2.5);
                await t.Say(s.T("... add seasons, rename or close courts and set play modes.", "... Saisonen anlegen, Plätze umbenennen oder sperren, Spielarten festlegen."), true);
                await t.ScrollBy(650, 2.5);
                await t.Chapter(s.T("Modules and price", "Module und Preis"), s.T("Pick the modules you need: memberships, accounting, clubhouse and more.", "Wählt die Module, die ihr braucht: Mitgliedschaften, Buchhaltung, Clubhaus und mehr."), true);
                await OpenMenuItem(t, "/billing");
                await t.Wait(2.0);
                await t.ScrollBy(500, 3.0);
                await t.Chapter(s.T("Your members join", "Die Mitglieder kommen dazu"), s.T("Members create their own free account and pick your club.", "Mitglieder legen selbst ein kostenloses Konto an und wählen euren Verein."), true);
                await OpenMenuItem(t, "/members");
                await t.Wait(1.5);
                await t.Say(s.T("Then they show up here, and you give roles like treasurer or trainer.", "Dann erscheinen sie hier, und ihr vergebt Rollen wie Kassier oder Trainer."), true);
            }, Hold: 2.0, BaseUrl: s.SetupBase),
        ],
        PosterAt: 25);

    // ---------- overview ----------

    private static VideoDef Overview => new("overview", "ueberblick", 1, "everyone",
        s => s.T("Clubnetz in 90 seconds", "Clubnetz in 90 Sekunden"),
        s => s.T("A quick tour of Clubnetz: court booking and player search for members, members, fees, accounting and the clubhouse for the board.",
                 "Ein kurzer Rundgang durch Clubnetz: Platzbuchung und Spielersuche für Mitglieder, Mitglieder, Beiträge, Buchhaltung und Clubhaus für den Vorstand."),
        s => s.T("tennis club app, club management software, court booking, padel club", "Tennisverein App, Vereinsverwaltung, Platzbuchung, Padel Verein").Split(", "),
        s =>
        [
            new Segment(Mode.Phone, "Member", t => t.LogIn(s.Region, "Member"), async t =>
            {
                await t.Chapter(s.T("For members", "Für Mitglieder"), s.T("Clubnetz brings your whole club into one app.", "Clubnetz bringt euren ganzen Verein in eine App."));
                await t.ScrollBy(350, 2.0);
                await t.Say(s.T("Members book courts in seconds, on their phone.", "Mitglieder buchen Plätze in Sekunden, am Handy."));
                await OpenMenuItem(t, "/booking", 3.0);
                await t.Say(s.T("They find partners and answer play requests.", "Sie finden Partner und beantworten Spielanfragen."));
                await OpenMenuItem(t, "/play-requests", 3.0);
                await t.Say(s.T("Events, news and their stats are always at hand.", "Termine, Neuigkeiten und eigene Statistiken immer dabei."));
                await OpenMenuItem(t, "/calendar", 2.5);
            }, Hold: 0.5),
            new Segment(Mode.Desktop, "Admin", t => t.LogIn(s.Region, "Admin", "/clubs/{club}/members"), async t =>
            {
                await t.Chapter(s.T("For the board", "Für den Vorstand"), s.T("The board manages members, roles and seasons in one list.", "Der Vorstand verwaltet Mitglieder, Rollen und Saisonen in einer Liste."), true);
                await t.Say(s.T("Statistics show how busy your courts are.", "Statistiken zeigen, wie ausgelastet eure Plätze sind."));
                await OpenMenuItem(t, "/club-statistics", 3.5);
                await t.Say(s.T("Membership fees: who has paid and who has not.", "Mitgliedsbeiträge: wer bezahlt hat und wer nicht."));
                await OpenMenuItem(t, "/membership-payments", 3.5);
                await t.Say(s.T("The club's books with receipts and annual report.", "Die Vereinsbuchhaltung mit Belegen und Jahresbericht."));
                await OpenMenuItem(t, "/finances", 3.5);
                await t.Say(s.T("And clubhouse tabs instead of the tally sheet.", "Und Clubhaus-Rechnungen statt Strichliste."));
                await OpenMenuItem(t, "/clubhouse", 3.0);
                await t.Say(s.T("Try it yourself in the demo, no registration needed.", "Probiert es selbst in der Demo aus, ohne Anmeldung."), true);
            }, Hold: 1.0),
        ],
        PosterAt: 4);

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
