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
              // A booking that starts earlier can still lie over the slot, so skip every slot a booking block overlaps
              const blocks = [...document.querySelectorAll('.booking-block, .day__blocking')].map(b => b.getBoundingClientRect());
              const covered = e => { const r = e.getBoundingClientRect();
                return blocks.some(b => b.left < r.right - 2 && b.right > r.left + 2 && b.top < r.bottom - 2 && b.bottom > r.top + 2); };
              const slots = [...document.querySelectorAll('.day__slot')].filter(e => e.innerText.replace('+', '').trim() === time && !covered(e));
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
                await t.Chapter(s.T("Ask members to play", "Mitglieder anfragen"), s.T("Looking for a partner? Ask members directly in Clubnetz.", "Partner gesucht? Fragt Mitglieder direkt in Clubnetz an."),
                    speak: s.T("Looking for someone to play with? Instead of asking around in the group chat, you ask members directly in Clubnetz.",
                               "Partner gesucht? Statt in der WhatsApp-Gruppe herumzufragen, fragt ihr Mitglieder direkt in Clubnetz an."));
                await OpenMenuItem(t, "/play-requests");
                await t.Say(s.T("Start a new request.", "Eine neue Anfrage starten."),
                    speak: s.T("Open Looking for players and start a new request.", "Unter Spielersuche startet ihr eine neue Anfrage."));
                await t.Click(t.Page.GetByText(s.T("New request", "Neue Anfrage"), new() { Exact = true }), 2.0);
                await t.Say(s.T("Choose the day, the time and the courts you like.", "Tag, Uhrzeit und passende Plätze wählen."),
                    speak: s.T("Choose the day and the time you want to play, and the courts that suit you.",
                               "Wählt den Tag und die Uhrzeit, zu der ihr spielen wollt, und die Plätze, die euch passen."));
                await PickDate(t, Dialog(t).Locator("input").First, (string)t.Bag["dayNumber"]);
                await t.Wait(1.5);
                await t.Say(s.T("Start from a saved group, or pick members by name.", "Mit einer gespeicherten Gruppe beginnen oder Mitglieder per Name auswählen."),
                    speak: s.T("Start from a saved group, like your Thursday crew, or add members by name. You can ask more people than you need: whoever says yes first, plays.",
                               "Beginnt mit einer gespeicherten Gruppe, etwa der Donnerstagsrunde, oder fügt Mitglieder per Name hinzu. Ihr könnt mehr Leute fragen als nötig: Wer zuerst zusagt, spielt."));
                var group = Dialog(t).Locator(".choice-chip").Filter(new() { HasText = s.T("Thursday crew", "Donnerstagsrunde") });
                await t.ScrollTo(group, "center", 1.2);
                await t.Click(group, 1.2);
                var search = Dialog(t).Locator(".pick input").First;
                await t.ScrollTo(search, "start", 1.2);
                await t.Type(search, s.T("Sarah", "Sabine"), 1.0);
                var row = Dialog(t).Locator("button.pick__row").Filter(new() { HasText = s.T("Sarah Miller", "Sabine Huber") });
                if (await row.First.GetAttributeAsync("aria-selected") != "true")
                    await t.Click(row, 1.2);
                await t.Say(s.T("Send it. No court is blocked while you wait for answers.", "Absenden. Solange ihr auf Antworten wartet, ist kein Platz blockiert."), true,
                    speak: s.T("Then send it. While you wait for answers, no court is blocked, so the other members can still book.",
                               "Dann absenden. Solange ihr auf Antworten wartet, ist kein Platz blockiert, und die anderen können weiter buchen."));
                await t.Click(DialogButton(t, s.T("Send request", "Anfrage senden")), 2.5);
                await t.Say(s.T("Everyone asked gets a push message.", "Alle Angefragten bekommen eine Push-Nachricht."),
                    speak: s.T("Everyone you asked gets a push message on their phone, and finds the request in the app.",
                               "Alle Angefragten bekommen eine Push-Nachricht aufs Handy und finden die Anfrage in der App."));
                await t.Wait(2.5);
            }, Hold: 1.0),
            new Segment(Mode.Phone, "Parent", t => t.LogIn(s.Region, "Parent", "/clubs/{club}/play-requests"), async t =>
            {
                await t.Chapter(s.T("Say yes with one tap", "Mit einem Tipp zusagen"), s.T("The invited members answer with one tap.", "Die Angefragten antworten mit einem Tipp."),
                    speak: s.T("On their phone, the invited members see the request and answer with one tap.",
                               "Am Handy sehen die Angefragten die Anfrage und sagen mit einem Tipp zu."));
                // The open request of the member: an earlier take may have left answered requests of the same member
                var card = t.Page.Locator(".request-card:not(.request-card--mine)")
                    .Filter(new() { HasText = s.T("Mike", "Lukas"), Has = t.Page.GetByRole(AriaRole.Button, new() { Name = s.T("I'm in", "Ich bin dabei") }) }).First;
                await t.ScrollTo(card, "center", 1.5);
                await t.Click(card.GetByRole(AriaRole.Button, new() { Name = s.T("I'm in", "Ich bin dabei") }), 0.6);
                await t.Say(s.T("The last spot is filled: Clubnetz books the first free court.", "Der letzte Platz ist voll: Clubnetz bucht den ersten freien Platz."),
                    speak: s.T("As soon as the last spot is filled, Clubnetz books the first free court automatically.",
                               "Sobald der letzte Platz vergeben ist, bucht Clubnetz automatisch den ersten freien Platz."));
                await t.Wait(3.0);
                await t.Say(s.T("Booking rules and quotas are checked like for any booking.", "Buchungsregeln und Kontingente gelten wie bei jeder Buchung."),
                    speak: s.T("Your club's booking rules and quotas apply, just like for any other booking. That's how you find players, without the group chat.",
                               "Es gelten die Buchungsregeln und Kontingente eures Vereins, wie bei jeder Buchung. So findet ihr Spieler, ganz ohne Gruppenchat."));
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
                await t.Chapter(s.T("Plans per season", "Tarife je Saison"), s.T("The treasurer enters the price list once per season.", "Der Kassier legt die Tarife einmal pro Saison an."),
                    speak: s.T("Membership fees start with the price list: the treasurer sets up the plans once per season.",
                               "Mitgliedsbeiträge beginnen mit der Preisliste: Der Kassier legt die Tarife einmal pro Saison an."));
                await t.Wait(1.0);
                var plans = t.Page.GetByText(s.T("In the order members see them", "In der Reihenfolge, in der Mitglieder sie sehen"));
                await t.ScrollTo(plans, "start", 1.5);
                await t.Narrate(s.T("Members see the plans in this order when they choose.", "In dieser Reihenfolge sehen die Mitglieder die Tarife, wenn sie wählen."));
                await t.Say(s.T("Plans for one member, couples or families, for every sport or just one.", "Tarife für Einzelne, Paare oder Familien, für alle Sportarten oder nur eine."), true,
                    speak: s.T("There are plans for single members, couples or whole families, for every sport of the club or just for one.",
                               "Es gibt Tarife für einzelne Mitglieder, Paare oder ganze Familien, für alle Sportarten des Vereins oder nur für eine."));
                await t.Click(Button(t, s.T("Plan", "Tarif")), 1.8);
                await t.Say(s.T("Each plan has a price, who it covers and which sports.", "Jeder Tarif hat einen Preis, gilt für bestimmte Personen und Sportarten."), true,
                    speak: s.T("Each plan has its price, and says who it covers and which sports it includes.",
                               "Jeder Tarif hat seinen Preis und legt fest, für wen er gilt und welche Sportarten dabei sind."));
                await t.ScrollBy(300, 1.5);
                await t.Click(DialogButton(t, s.T("Cancel", "Abbrechen")), 1.0);
                await t.ScrollTo(t.Page.GetByText(s.T("Connect your club with Stripe", "Verbinde euren Verein mit Stripe")).First, "center", 1.2);
                await t.Say(s.T("With Stripe connected, members pay online straight to the club's account.", "Mit Stripe zahlen Mitglieder online direkt aufs Vereinskonto."), true,
                    speak: s.T("If your club connects Stripe, members pay online by card, and the money goes straight to the club's account.",
                               "Wenn euer Verein Stripe verbindet, zahlen Mitglieder online mit Karte, und das Geld geht direkt aufs Vereinskonto."));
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
                await t.Chapter(s.T("Members choose their plan", "Mitglieder wählen ihren Tarif"), s.T("Members choose their plan themselves.", "Mitglieder wählen ihren Tarif selbst."),
                    speak: s.T("Members choose their plan themselves, right in the app.",
                               "Die Mitglieder wählen ihren Tarif selbst, direkt in der App."));
                var choose = t.Page.GetByRole(AriaRole.Button, new() { Name = s.T("Choose this plan", "Diesen Tarif wählen") });
                await t.ScrollTo(choose.First, "center", 1.5);
                await t.Click(choose, 2.0);
                await t.Say(s.T("Without online payment, they pay by transfer or in cash.", "Ohne Online-Zahlung zahlen sie per Überweisung oder bar."), true,
                    speak: s.T("Without online payment, they pay the way they always have, by bank transfer or in cash.",
                               "Ohne Online-Zahlung zahlen sie wie gewohnt, per Überweisung oder bar."));
                await t.Wait(1.0);
            }, Hold: 1.0),
            new Segment(Mode.Desktop, "Treasurer", t => t.LogIn(s.Region, "Treasurer", "/clubs/{club}/membership-payments"), async t =>
            {
                await t.Chapter(s.T("Who has paid", "Wer hat bezahlt"), s.T("The treasurer sees at a glance who has paid.", "Der Kassier sieht auf einen Blick, wer bezahlt hat."), true,
                    speak: s.T("Back to the treasurer: one list shows at a glance who has paid and who hasn't yet.",
                               "Zurück beim Kassier: Eine Liste zeigt auf einen Blick, wer schon bezahlt hat und wer noch nicht."));
                var search = t.Page.GetByPlaceholder(s.T("Search name or plan", "Name oder Tarif suchen"));
                await t.ScrollTo(search, "center", 1.4);
                await t.Say(s.T("The transfer came in? Find the member ...", "Die Überweisung ist da? Mitglied suchen ..."),
                    speak: s.T("When a transfer comes in, the treasurer looks up the member ...",
                               "Ist eine Überweisung eingegangen, sucht der Kassier das Mitglied ..."));
                // The list opens on "to confirm" when a member waits there; the member who just chose a plan is "open"
                await t.Click(t.Page.Locator("button.choice-chip").Filter(new() { HasTextRegex = new System.Text.RegularExpressions.Regex(@"^\s*(All|Alle)\b") }).First, 0.6);
                await t.Type(search, s.T("Mike", "Lukas"), 1.5);
                await t.Say(s.T("... and mark the fee as paid.", "... und den Beitrag als bezahlt markieren."),
                    speak: s.T("... and marks the fee as paid.",
                               "... und markiert den Beitrag als bezahlt."));
                await t.Click(Button(t, s.T("Mark as paid", "Als bezahlt markieren")), 1.8);
                await t.Narrate(s.T("Note how the member paid, here by bank transfer.", "Notieren, wie das Mitglied bezahlt hat, hier per Überweisung."));
                await t.Click(Dialog(t).GetByText(s.T("Bank transfer", "Überweisung"), new() { Exact = true }), 1.0);
                await t.Click(DialogButton(t, s.T("Mark as paid", "Als bezahlt markieren")), 0.8);
                await t.Say(s.T("The member is enrolled for the season and gets a confirmation.", "Das Mitglied ist für die Saison eingeschrieben und bekommt eine Bestätigung."),
                    speak: s.T("That's it: the member is enrolled for the season, can book courts, and gets a confirmation.",
                               "Fertig: Das Mitglied ist für die Saison eingeschrieben, kann Plätze buchen und bekommt eine Bestätigung."));
                await t.Wait(2.5);
                await t.Retype(search, " ", 0.3);
                await t.Page.Keyboard.PressAsync("Backspace");
                await t.Say(s.T("Received, open, who has no plan yet: everything in one list.", "Bezahlt, offen, wer noch keinen Tarif hat: alles in einer Liste."),
                    speak: s.T("Paid, still open, and who hasn't picked a plan yet: the treasurer has everything in one list, no spreadsheet needed.",
                               "Bezahlt, noch offen und wer noch keinen Tarif gewählt hat: Der Kassier hat alles in einer Liste, ganz ohne Excel-Tabelle."));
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
                await t.Chapter(s.T("Plan an event", "Einen Termin planen"), s.T("Work efforts, parties and tournaments: all in one club calendar.", "Arbeitseinsätze, Feste und Turniere: alles in einem Vereinskalender."), true,
                    speak: s.T("Work days, parties and tournaments: everything your club plans goes into one club calendar.",
                               "Arbeitseinsätze, Feste und Turniere: Alles, was euer Verein plant, kommt in einen gemeinsamen Vereinskalender."));
                await t.Click(t.Page.GetByRole(AriaRole.Link, new() { Name = s.T("New event", "Neuer Termin") }), 2.0);
                await t.Narrate(s.T("Give it a title, a category, here a social event, and the place.", "Gebt ihm einen Titel und eine Kategorie, hier etwas Geselliges, und den Ort."));
                await t.Type(Field(t, s.T("Title", "Titel")), s.T("Season opening party", "Saisoneröffnungsfest"), 0.6);
                await t.Click(t.Page.Locator("button.choice-chip").Filter(new() { HasText = s.T("Social", "Geselliges") }), 0.6);
                await t.Type(Field(t, s.T("Location (optional)", "Ort (optional)")), s.T("Clubhouse", "Clubhaus"), 0.8);
                await t.Say(s.T("Members register in the app. You set the places and the deadline.", "Mitglieder melden sich in der App an. Plätze und Frist legt ihr fest."),
                    speak: s.T("Members register right in the app. You decide how many places there are, and until when they can sign up.",
                               "Die Mitglieder melden sich direkt in der App an. Ihr legt fest, wie viele Plätze es gibt und bis wann man sich anmelden kann."));
                var max = Field(t, s.T("Max. participants (optional)", "Max. Teilnehmer (optional)"));
                await t.ScrollTo(max, "center", 1.2);
                await t.Type(max, "60", 1.0);
                await t.Say(s.T("Ask what you need to know, like who stays for food.", "Fragt, was ihr wissen müsst, zum Beispiel wer zum Essen bleibt."),
                    speak: s.T("Add the questions you need answered, for example who stays for food, so you know how much to order.",
                               "Stellt die Fragen, die ihr beantwortet haben wollt, zum Beispiel wer zum Essen bleibt, damit ihr wisst, wie viel ihr bestellen müsst."));
                await t.Click(Button(t, s.T("Add question", "Frage hinzufügen")), 1.0);
                await t.Click(MenuItem(t, s.T("Yes / No question", "Ja / Nein Frage")), 1.0);
                await t.Narrate(s.T("Members simply answer yes or no when they register.", "Die Mitglieder antworten bei der Anmeldung einfach mit Ja oder Nein."));
                var q = Field(t, s.T("Question", "Frage"));
                await t.ScrollTo(q, "center", 1.0);
                await t.Type(q, s.T("Staying for the barbecue?", "Bleibt ihr zum Grillen?"), 1.0);
                await t.Say(s.T("When you publish, members get a push message and an email.", "Beim Veröffentlichen bekommen Mitglieder eine Push-Nachricht und eine E-Mail."), true,
                    speak: s.T("When you publish the event, your members get a push message and an email, so nobody misses it.",
                               "Sobald ihr den Termin veröffentlicht, bekommen eure Mitglieder eine Push-Nachricht und eine E-Mail, damit ihn niemand verpasst."));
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
                await t.Chapter(s.T("Members register", "Mitglieder melden sich an"), s.T("Members see every event in the calendar.", "Mitglieder sehen alle Termine im Kalender."),
                    speak: s.T("On their phone, members see every upcoming event in the calendar.",
                               "Am Handy sehen die Mitglieder alle kommenden Termine im Kalender."));
                await t.Click(t.Page.Locator("a[href*='/calendar/']").Filter(new() { HasText = s.T("Holiday Party", "Weihnachtsfeier") }), 2.0);
                await t.Say(s.T("They register with family and answer your questions.", "Sie melden sich mit Familie an und beantworten eure Fragen."),
                    speak: s.T("They register themselves and their family in one go, and answer your questions.",
                               "Sie melden sich und ihre Familie in einem Schritt an und beantworten eure Fragen."));
                var plus = t.Page.GetByRole(AriaRole.Button, new() { Name = "+", Exact = true });
                await t.ScrollTo(plus, "center", 1.2);
                await t.Click(plus, 1.0);
                await t.Click(t.Page.Locator("button.choice-chip").Filter(new() { HasText = s.T("Mushroom risotto (vegetarian)", "Gemüsestrudel (vegetarisch)") }), 1.0);
                var register = t.Page.GetByRole(AriaRole.Button, new() { Name = s.T("Register (2)", "Anmelden (2)") });
                await t.ScrollTo(register, "center", 1.0);
                await t.Click(register, 2.0);
                await t.Say(s.T("The organizers see the participants and the totals for food.", "Die Organisatoren sehen Teilnehmer und die Summen fürs Essen."),
                    speak: s.T("The organizers see who is coming, and the totals for food, without counting by hand.",
                               "Die Organisatoren sehen, wer kommt, und die Summen fürs Essen, ohne selbst zu zählen."));
                await t.ScrollBy(500, 3.0);
            }, Hold: 1.0),
            new Segment(Mode.Desktop, "Admin", t => t.LogIn(s.Region, "Admin", "/clubs/{club}/news"), async t =>
            {
                await t.Chapter(s.T("Post news", "Neuigkeiten posten"), s.T("News reach everyone in the app, no mailing list needed.", "Neuigkeiten erreichen alle in der App, ohne Verteilerliste."), true,
                    speak: s.T("News work the same way: they reach every member in the app, without a mailing list to keep up to date.",
                               "Neuigkeiten funktionieren genauso: Sie erreichen jedes Mitglied in der App, ohne Verteilerliste, die ihr pflegen müsst."));
                await t.Click(t.Page.GetByRole(AriaRole.Link, new() { Name = s.T("New announcement", "Neue Mitteilung") }), 2.0);
                await t.Narrate(s.T("Write a title and the text. Formatting like bold text works, too.", "Titel und Text schreiben. Formatierungen wie Fettschrift gehen auch."));
                await t.Type(Field(t, s.T("Title", "Titel")), s.T("Courts open on April 3", "Plätze ab 3. April offen"), 0.6);
                await t.Type(Field(t, "Text"), s.T("The outdoor courts open on **April 3**. See you there!", "Die Freiplätze öffnen am **3. April**. Bis bald am Platz!"), 1.0);
                await t.Say(s.T("Pin it to the top, attach files, or also send it as an email.", "Oben anheften, Dateien anhängen oder auch als E-Mail senden."), true,
                    speak: s.T("Pin important news to the top, attach files like an invitation, or send it as an email as well.",
                               "Wichtiges heftet ihr oben an, hängt Dateien wie eine Einladung an oder schickt es zusätzlich als E-Mail."));
                await t.Click(t.Page.GetByLabel(s.T("Pin to the top", "Oben anheften")), 1.0);
                await t.Click(Button(t, s.T("Publish", "Veröffentlichen")), 2.5);
                await t.Say(s.T("Published. Pinned news also show on My club.", "Veröffentlicht. Angeheftete Neuigkeiten stehen auch auf Mein Verein."),
                    speak: s.T("Published. Pinned news also show on My club, the start page every member sees.",
                               "Veröffentlicht. Angeheftete Neuigkeiten stehen auch auf Mein Verein, der Startseite jedes Mitglieds."));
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
                await t.Chapter(s.T("A tab for every guest", "Eine Rechnung für jeden Gast"), s.T("No more tally sheet: every guest gets a tab in the app.", "Schluss mit der Strichliste: Jeder Gast bekommt eine Rechnung in der App."), true,
                    speak: s.T("No more tally sheet behind the bar: in Clubnetz, every guest gets their own tab.",
                               "Schluss mit der Strichliste hinter der Bar: In Clubnetz bekommt jeder Gast seine eigene Rechnung."));
                await t.Say(s.T("Who is playing today comes first. Or search by name.", "Wer heute spielt, steht oben. Oder per Name suchen."),
                    speak: s.T("Members who are playing today are at the top, so you find them fast. Or search by name.",
                               "Wer heute spielt, steht ganz oben, so findet ihr die Leute schnell. Oder ihr sucht nach dem Namen."));
                var search = Field(t, s.T("Find a guest", "Gast suchen"));
                await t.Type(search, s.T("Sarah", "Sabine"), 1.2);
                await t.Click(t.Page.Locator("button.clubhouse-guest").Filter(new() { HasText = s.T("Sarah Miller", "Sabine Huber") }), 2.0);
                await t.Say(s.T("One tap per item puts it on the tab.", "Ein Tipp pro Artikel bucht ihn auf die Rechnung."),
                    speak: s.T("Then one tap per item: two draft beers and a club sandwich.",
                               "Dann ein Tipp pro Artikel: zwei Bier und eine Schnitzelsemmel."));
                var item1 = t.Page.Locator("button.clubhouse-item__tap").Filter(new() { HasText = s.T("Draft beer", "Bier 0,5 l") });
                var item2 = t.Page.Locator("button.clubhouse-item__tap").Filter(new() { HasText = s.T("Club sandwich", "Schnitzelsemmel") });
                await t.Click(item1, 1.0);
                await t.Click(item1, 1.0);
                await t.Click(item2, 1.5);
                await t.Say(s.T("Book the round, and the next guest is up.", "Runde buchen, und der nächste Gast ist dran."),
                    speak: s.T("Book the round, and the bar is ready for the next guest.",
                               "Runde buchen, und die Bar ist frei für den nächsten Gast."));
                await t.Click(t.Page.Locator("button.clubhouse-bar__book"), 2.0);
                await t.Say(s.T("The menu and prices are yours to set.", "Karte und Preise legt ihr selbst fest."), true,
                    speak: s.T("Your club sets the menu and the prices itself.",
                               "Karte und Preise legt euer Verein selbst fest."));
            }, Hold: 0.8),
            new Segment(Mode.Phone, "Parent", t => t.LogIn(s.Region, "Parent"), async t =>
            {
                await t.Chapter(s.T("Members see their tab", "Mitglieder sehen ihre Rechnung"), s.T("Members see their open tab on My club.", "Mitglieder sehen ihre offene Rechnung auf Mein Verein."),
                    speak: s.T("Members see their open tab in the app, on My club, with every item.",
                               "Die Mitglieder sehen ihre offene Rechnung in der App, auf Mein Verein, mit jedem Artikel."));
                var card = t.Page.Locator(".clubhouse-card");
                await t.ScrollTo(card, "center", 1.5);
                await t.Click(card.GetByRole(AriaRole.Button, new() { Name = "Details" }), 2.0);
                await t.Say(s.T("With SumUp connected, they can also pay right in the app.", "Mit SumUp können sie auch direkt in der App bezahlen."), true,
                    speak: s.T("If your club connects SumUp, they can also pay their tab right in the app.",
                               "Wenn euer Verein SumUp verbindet, können sie ihre Rechnung auch direkt in der App bezahlen."));
            }, Hold: 1.0),
            new Segment(Mode.Desktop, "Admin", t => t.LogIn(s.Region, "Admin", "/clubs/{club}/clubhouse"), async t =>
            {
                await t.Chapter(s.T("Pay at the bar", "An der Bar bezahlen"), s.T("Time to pay: open the tab ...", "Zeit zu zahlen: Rechnung öffnen ..."),
                    speak: s.T("When the guest wants to pay, open their tab ...",
                               "Will der Gast zahlen, öffnet ihr seine Rechnung ..."));
                await t.Click(t.Page.Locator("a.clubhouse-tab").Filter(new() { HasText = s.T("Sarah Miller", "Sabine Huber") }), 1.8);
                await t.Say(s.T("... and note how the guest paid.", "... und notieren, wie der Gast bezahlt hat."),
                    speak: s.T("... and note how they paid: cash, card or other.",
                               "... und notiert, wie bezahlt wurde: bar, mit Karte oder anders."));
                await t.Click(t.Page.Locator("button.clubhouse-pay"), 1.5);
                await t.Click(Dialog(t).GetByText(s.T("Cash", "Bar"), new() { Exact = true }), 2.5);
                await t.Say(s.T("Every payment of the day is listed for the cash count.", "Jede Zahlung des Tages steht in der Liste für die Kassa."), true,
                    speak: s.T("Every payment of the day ends up in one list, so counting the cash at the end of the night is easy.",
                               "Jede Zahlung des Tages landet in einer Liste, so ist die Kassa am Abend schnell gezählt."));
                await t.Click(Chip(t, s.T("Paid", "Bezahlt")), 2.5);
                await t.Narrate(s.T("That's the clubhouse in Clubnetz: quick at the bar, and clear for the treasurer.", "So läuft das Clubhaus in Clubnetz: schnell an der Bar und übersichtlich für den Kassier."));
            }, Hold: 2.0),
        ],
        PosterAt: 8);

    public static ILocator Chip(Take t, string text) => t.Page.Locator("button.choice-chip").Filter(new() { HasTextRegex = new System.Text.RegularExpressions.Regex(@"^\s*" + System.Text.RegularExpressions.Regex.Escape(text) + @"\s*$") });

    // ---------- accounting ----------

    /// <summary>A page in the menu of the accounting.</summary>
    private static ILocator AccountingLink(Take t, string slug) => t.Page.Locator($".acc-nav__link[href$='/finances/{slug}']");

    private static VideoDef Accounting => new("accounting", "buchhaltung", 8, "treasurer",
        s => s.T("Club accounting in Clubnetz", "Vereinsbuchhaltung in Clubnetz"),
        s => s.T("Income and expenses with receipts, bank statement import and the annual report: the club's books, right next to the members.",
                 "Einnahmen und Ausgaben mit Belegen, Kontoauszug-Import und Jahresbericht: die Vereinsbuchhaltung direkt neben den Mitgliedern."),
        s => s.T("club accounting, treasurer, nonprofit bookkeeping, annual report, tennis club software", "Vereinsbuchhaltung, Kassier, Einnahmen-Ausgaben-Rechnung, Rechnungsprüfer, Vereinssoftware").Split(", "),
        s =>
        [
            new Segment(Mode.Desktop, "Treasurer", t => t.LogIn(s.Region, "Treasurer", "/clubs/{club}/finances"), async t =>
            {
                await t.Chapter(s.T("The club's books", "Die Bücher des Vereins"), s.T("Income, expenses and every money account at a glance.", "Einnahmen, Ausgaben und alle Geldkonten auf einen Blick."), true,
                    speak: s.T("The accounting page shows income, expenses and every money account of the club at a glance.",
                               "Die Buchhaltung zeigt Einnahmen, Ausgaben und alle Geldkonten des Vereins auf einen Blick."));
                await t.ScrollBy(320, 2.0);
                await t.ScrollBy(-320, 0.6);
                await t.Chapter(s.T("Book an expense", "Eine Ausgabe buchen"), s.T("A new expense takes a few seconds.", "Eine neue Ausgabe dauert ein paar Sekunden."),
                    speak: s.T("Booking a new expense takes a few seconds: what it was for, the category and the amount.",
                               "Eine neue Ausgabe ist in ein paar Sekunden gebucht: wofür, welche Kategorie und welcher Betrag."));
                await t.Click(AccountingLink(t, "entries"), 1.5);
                await t.Click(Button(t, s.T("New entry", "Neue Buchung")), 1.5);
                await t.Narrate(s.T("Choose expense, and write what it was for, here new nets for courts three and four.", "Ausgabe wählen und notieren, wofür, hier neue Netze für Platz drei und vier."));
                await t.Click(Dialog(t).Locator("button.choice-chip").Filter(new() { HasText = s.T("Expense", "Ausgabe") }), 0.8);
                await t.Type(DialogField(t, "Text"), s.T("New nets for courts 3 and 4", "Neue Netze für Platz 3 und 4"), 0.8);
                var category = DialogField(t, s.T("Category", "Kategorie"));
                await t.Page.Keyboard.PressAsync("Tab");
                await t.Wait(0.5);
                await t.Click(category, 1.0);
                await t.Click(Option(t).Filter(new() { HasText = s.T("Court maintenance", "Platzpflege") }).First, 0.8);
                await t.Narrate(s.T("Then the category from your chart of accounts, and the amount.", "Dann die Kategorie aus eurem Kontenplan und den Betrag."));
                await t.Retype(DialogField(t, s.T("Amount", "Betrag")), "240", 0.3);
                await t.Page.Keyboard.PressAsync("Tab"); // the amount counts only once the field loses focus
                await t.Wait(0.5);
                await t.Say(s.T("Attach the receipt as a photo or PDF for the auditors.", "Den Beleg als Foto oder PDF anhängen, für die Rechnungsprüfer."), true,
                    speak: s.T("Attach the receipt as a photo or PDF, so the auditors can check every entry.",
                               "Den Beleg hängt ihr als Foto oder PDF an, damit die Rechnungsprüfer jede Buchung prüfen können."));
                await t.Click(DialogButton(t, s.T("Save", "Speichern")), 2.0);
                await t.Chapter(s.T("Bank statements", "Kontoauszüge"), s.T("Import the bank statement and match each line with its entry.", "Kontoauszug importieren und jede Zeile ihrer Buchung zuordnen."), true,
                    speak: s.T("Import the bank statement from your online banking, and match each line with its entry.",
                               "Importiert den Kontoauszug aus dem Online-Banking und ordnet jede Zeile ihrer Buchung zu."));
                await t.Click(AccountingLink(t, "reconcile"), 1.0);
                await t.Say(s.T("Membership fees, court sales and the clubhouse can be booked automatically.", "Mitgliedsbeiträge, Platzverkauf und Clubhaus können automatisch gebucht werden."), true,
                    speak: s.T("Membership fees, court sales and the clubhouse can even be booked automatically, so nothing is typed twice.",
                               "Mitgliedsbeiträge, Platzverkauf und Clubhaus können sogar automatisch gebucht werden, so wird nichts doppelt eingetippt."));
                await t.Chapter(s.T("Reports", "Auswertungen"), s.T("Reports by category, next to the year before.", "Auswertungen nach Kategorie, neben dem Vorjahr."),
                    speak: s.T("Reports show every category next to the year before, so you see what has changed.",
                               "Die Auswertungen zeigen jede Kategorie neben dem Vorjahr, so seht ihr, was sich verändert hat."));
                await t.Click(AccountingLink(t, "income"), 2.0);
                await t.Say(s.T("The annual report for the general meeting is one click: PDF or Excel.", "Der Jahresbericht für die Hauptversammlung ist ein Klick: PDF oder Excel."), true,
                    speak: s.T("And the annual report for the general meeting is a single click, as PDF or Excel.",
                               "Und der Jahresbericht für die Hauptversammlung ist ein einziger Klick, als PDF oder Excel."));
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
                await t.Chapter(s.T("Prices for court time", "Preise für Platzzeit"), s.T("Members who are not enrolled can buy free court time.", "Wer nicht eingeschrieben ist, kann freie Platzzeit kaufen."), true,
                    speak: s.T("Not everyone plays a full season. Members who are not enrolled can buy free court time by the hour.",
                               "Nicht jeder spielt eine ganze Saison. Wer nicht eingeschrieben ist, kann freie Platzzeit stundenweise kaufen."));
                var prices = t.Page.GetByRole(AriaRole.Button, new() { Name = s.T("Add price", "Preis hinzufügen") });
                await t.ScrollTo(prices, "start", 1.2);
                await t.Say(s.T("You set the price per hour, by court, weekday and time.", "Ihr legt den Stundenpreis fest, je Platz, Wochentag und Uhrzeit."), true,
                    speak: s.T("You set the price per hour, by court, weekday and time of day, for example more in the evening.",
                               "Ihr legt den Stundenpreis fest, je Platz, Wochentag und Uhrzeit, zum Beispiel abends mehr als tagsüber."));
                await t.Chapter(s.T("Credits and online payment", "Guthaben und Online-Zahlung"), s.T("With Stripe, they pay by card. This demo has no Stripe account.", "Mit Stripe zahlen sie mit Karte. Diese Demo hat kein Stripe-Konto."), true,
                    speak: s.T("If your club connects Stripe, they pay by card when they book. This demo has no Stripe account, though.",
                               "Wenn euer Verein Stripe verbindet, zahlen sie beim Buchen mit Karte. Diese Demo hat allerdings kein Stripe-Konto."));
                await t.ScrollBy(-2000, 0.6);
                await t.Say(s.T("So here the club gives a booking credit instead.", "Hier vergibt der Verein deshalb ein Buchungsguthaben."),
                    speak: s.T("So here the club gives the player a booking credit instead.",
                               "Hier vergibt der Verein deshalb ein Buchungsguthaben an den Spieler."));
                await t.Click(Chip(t, s.T("Credits", "Guthaben")), 1.2);
                await t.Click(Button(t, s.T("Give credits", "Guthaben vergeben")), 1.2);
                await t.Narrate(s.T("Pick the member, and how many credits they get.", "Das Mitglied auswählen, und wie viele Guthaben es bekommt."));
                await t.Type(DialogField(t, s.T("Member", "Mitglied")), buyer!.Split(' ')[0], 1.0);
                await t.Click(Dialog(t).Locator("button").Filter(new() { HasText = buyer }), 1.0);
                await t.Click(DialogButton(t, s.T("Give 1", "1 vergeben")), 2.5);
            }, Hold: 0.8),
            new Segment(Mode.Phone, "Buyer", async t =>
            {
                await t.LogInWithPassword(DemoEmail(buyer!), "Clubnetz-Demo1!", "/clubs/{club}/booking");
            }, async t =>
            {
                await t.Chapter(s.T("Buy a slot", "Einen Platz kaufen"), s.T("Non-members see the prices right on the booking page.", "Nichtmitglieder sehen die Preise direkt auf der Buchungsseite."), true,
                    speak: s.T("On their phone, they see the prices right on the booking page, before they book.",
                               "Am Handy sehen sie die Preise direkt auf der Buchungsseite, schon vor dem Buchen."));
                await t.Click(t.Page.Locator(".day-pill").Nth(2), 1.5);
                var slot = await FreeSlot(t, s.T("10:00 AM", "10:00"));
                await t.ScrollTo(slot, "center", 1.0);
                await t.Say(s.T("They tap a free slot and pick how long.", "Sie tippen auf einen freien Platz und wählen die Dauer."),
                    speak: s.T("They tap a free slot and pick how long they want to play.",
                               "Sie tippen auf eine freie Zeit und wählen, wie lange sie spielen wollen."));
                await t.Click(slot, 2.0);
                await t.Click(Dialog(t).GetByText(s.T("1 h", "1 Std."), new() { Exact = true }), 1.2);
                await t.Say(s.T("One credit pays for up to an hour.", "Ein Guthaben zahlt bis zu einer Stunde."), true,
                    speak: s.T("One credit pays for up to an hour of court time.",
                               "Ein Guthaben zahlt bis zu einer Stunde Platzzeit."));
                await t.Click(DialogButton(t, s.T("Book with 1 credit", "Mit 1 Guthaben buchen")), 2.5);
                await t.Say(s.T("Booked. The treasurer sees every sale in one list.", "Gebucht. Der Kassier sieht jeden Verkauf in einer Liste."),
                    speak: s.T("Booked. And the treasurer sees every sale in one list, ready for the books.",
                               "Gebucht. Und der Kassier sieht jeden Verkauf in einer Liste, fertig für die Buchhaltung."));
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
                await t.Chapter(s.T("Create your account", "Konto anlegen"), s.T("Start with a free account for yourself.", "Zuerst legt ihr ein kostenloses Konto für euch an."),
                    speak: s.T("Setting up your club takes a few minutes. Start with a free account for yourself.",
                               "Euren Verein einzurichten dauert nur ein paar Minuten. Zuerst legt ihr ein kostenloses Konto für euch an."));
                await t.Type(Field(t, s.T("First name", "Vorname")), s.T("Daniel", "Markus"), 0.3);
                await t.Narrate(s.T("Your name, your email address and a password are all it takes.", "Mehr als Name, E-Mail-Adresse und Passwort braucht es nicht."));
                await t.Type(Field(t, s.T("Last name", "Nachname")), s.T("Brooks", "Hofer"), 0.3);
                await t.Type(Field(t, "Email"), setupEmail!, 0.4);
                await t.Type(Field(t, s.T("Password", "Passwort")), SetupPassword, 0.3);
                await t.Type(Field(t, s.T("Repeat password", "Passwort wiederholen")), SetupPassword, 0.5);
                await t.Say(s.T("No credit card. You confirm your email with one click.", "Ohne Kreditkarte. Die E-Mail bestätigt ihr mit einem Klick."),
                    speak: s.T("No credit card needed. You confirm your email address with one click on the link we send you.",
                               "Ohne Kreditkarte. Eure E-Mail-Adresse bestätigt ihr mit einem Klick auf den Link, den wir euch schicken."));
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
                await t.Chapter(s.T("Register your club", "Verein registrieren"), s.T("Then register your club. You become its admin.", "Dann registriert ihr den Verein. Ihr werdet sein Admin."), true,
                    speak: s.T("Then you register your club, and you become its admin.",
                               "Dann registriert ihr den Verein, und ihr werdet sein Admin."));
                await t.Type(Field(t, s.T("Name of the club", "Name des Vereins")), s.T("Riverside Tennis Club", "TC Seewinkel"), 0.8);
                await t.Say(s.T("The sport sets the play modes. The country sets time zone and currency.", "Die Sportart bringt die Spielarten mit, das Land Zeitzone und Währung."),
                    speak: s.T("The sport brings its play modes, like singles and doubles. The country sets the time zone and the currency.",
                               "Die Sportart bringt ihre Spielarten mit, etwa Einzel und Doppel. Das Land legt Zeitzone und Währung fest."));
                if (!s.De)
                {
                    await t.Click(t.Page.Locator(".mud-select").Filter(new() { HasText = "Country" }).First, 1.0);
                    await t.Click(Option(t).Filter(new() { HasText = "United States" }).First, 1.5);
                }
                await t.Wait(1.5);
                var courts = t.Page.GetByText(s.T("Number of courts", "Anzahl der Plätze"));
                await t.ScrollTo(courts, "start", 1.0);
                await t.Say(s.T("How many courts, opening hours and prime time ...", "Wie viele Plätze, Öffnungszeiten und Hauptspielzeit ..."),
                    speak: s.T("Next: how many courts you have, your opening hours and prime time ...",
                               "Dann: wie viele Plätze ihr habt, eure Öffnungszeiten und die Hauptspielzeit ..."));
                var plus = t.Page.GetByRole(AriaRole.Button, new() { Name = "+" }).First;
                await t.Click(plus, 0.5);
                await t.Click(plus, 1.2);
                await t.Say(s.T("... and the dates of your first season.", "... und die Daten der ersten Saison."), true,
                    speak: s.T("... and when your first season starts and ends.",
                               "... und wann eure erste Saison beginnt und endet."));
                var submit = t.Page.GetByRole(AriaRole.Button, new() { Name = s.T("Register club", "Verein registrieren") });
                await t.ScrollTo(submit, "center", 1.0);
                await t.Say(s.T("You try everything free for 30 days, without obligation.", "Ihr testet alles 30 Tage kostenlos und unverbindlich."), true,
                    speak: s.T("You try everything free for 30 days, without obligation. After that, you choose a package, or simply stop.",
                               "Ihr testet alles 30 Tage kostenlos und unverbindlich. Danach wählt ihr ein Paket, oder hört einfach auf."));
                await t.Click(submit, 4.0);
                await t.Chapter(s.T("Courts, hours and seasons", "Plätze, Zeiten und Saisonen"), s.T("Everything can be changed later in the club settings.", "Alles lässt sich später in den Vereinseinstellungen ändern."), true,
                    speak: s.T("Everything you entered can be changed later in the club settings.",
                               "Alles, was ihr eingegeben habt, lässt sich später in den Vereinseinstellungen ändern."));
                await t.ScrollBy(450, 2.5);
                await t.Say(s.T("Limit bookings per week, keep prime time for adults ...", "Buchungen pro Woche begrenzen, Hauptspielzeit für Erwachsene ..."), true,
                    speak: s.T("There you can limit bookings per week, keep prime time for adults ...",
                               "Dort könnt ihr Buchungen pro Woche begrenzen, die Hauptspielzeit für Erwachsene reservieren ..."));
                await t.ScrollBy(650, 2.5);
                await t.Say(s.T("... add seasons, rename or close courts and set play modes.", "... Saisonen anlegen, Plätze umbenennen oder sperren, Spielarten festlegen."), true,
                    speak: s.T("... add seasons, rename or close courts, and set your play modes.",
                               "... Saisonen anlegen, Plätze umbenennen oder sperren und eure Spielarten festlegen."));
                await t.ScrollBy(650, 2.5);
                await t.Chapter(s.T("Modules and price", "Module und Preis"), s.T("Pick the modules you need: memberships, accounting, clubhouse and more.", "Wählt die Module, die ihr braucht: Mitgliedschaften, Buchhaltung, Clubhaus und mehr."), true,
                    speak: s.T("Then pick only the modules you need, like memberships, accounting or the clubhouse.",
                               "Dann wählt ihr nur die Module, die ihr braucht, etwa Mitgliedschaften, Buchhaltung oder das Clubhaus."));
                await OpenMenuItem(t, "/billing");
                await t.Narrate(s.T("On the billing page, you see right away what your club would pay.", "Auf der Abrechnungsseite seht ihr gleich, was euer Verein zahlen würde."));
                await t.Wait(2.0);
                await t.ScrollBy(500, 3.0);
                await t.Chapter(s.T("Your members join", "Die Mitglieder kommen dazu"), s.T("Members create their own free account and pick your club.", "Mitglieder legen selbst ein kostenloses Konto an und wählen euren Verein."), true,
                    speak: s.T("Your members create their own free account and pick your club, so you don't have to type anyone in.",
                               "Eure Mitglieder legen selbst ein kostenloses Konto an und wählen euren Verein, ihr müsst niemanden abtippen."));
                await OpenMenuItem(t, "/members");
                await t.Wait(1.5);
                await t.Say(s.T("Then they show up here, and you give roles like treasurer or trainer.", "Dann erscheinen sie hier, und ihr vergebt Rollen wie Kassier oder Trainer."), true,
                    speak: s.T("Then they show up in your member list, and you give roles like treasurer or trainer.",
                               "Dann erscheinen sie in eurer Mitgliederliste, und ihr vergebt Rollen wie Kassier oder Trainer."));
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
                await t.Chapter(s.T("For members", "Für Mitglieder"), s.T("Clubnetz brings your whole club into one app.", "Clubnetz bringt euren ganzen Verein in eine App."),
                    speak: s.T("Clubnetz brings your whole club into one app: for members on their phone, and for the board on the computer.",
                               "Clubnetz bringt euren ganzen Verein in eine App: für die Mitglieder am Handy und für den Vorstand am Computer."));
                await t.ScrollBy(350, 2.0);
                await t.Say(s.T("Members book courts in seconds, on their phone.", "Mitglieder buchen Plätze in Sekunden, am Handy."),
                    speak: s.T("Members book courts in seconds on their phone, together with their partner.",
                               "Mitglieder buchen Plätze in Sekunden am Handy, gleich mit ihrem Partner."));
                await OpenMenuItem(t, "/booking", 3.0);
                await t.Say(s.T("They find partners and answer play requests.", "Sie finden Partner und beantworten Spielanfragen."),
                    speak: s.T("They find partners without the group chat, and answer play requests with one tap.",
                               "Sie finden Partner ohne Gruppenchat und beantworten Spielanfragen mit einem Tipp."));
                await OpenMenuItem(t, "/play-requests", 3.0);
                await t.Say(s.T("Events, news and their stats are always at hand.", "Termine, Neuigkeiten und eigene Statistiken immer dabei."),
                    speak: s.T("Events, club news and their own statistics are always at hand.",
                               "Termine, Vereinsnews und ihre eigenen Statistiken haben sie immer dabei."));
                await OpenMenuItem(t, "/calendar", 2.5);
            }, Hold: 0.5),
            new Segment(Mode.Desktop, "Admin", t => t.LogIn(s.Region, "Admin", "/clubs/{club}/members"), async t =>
            {
                await t.Chapter(s.T("For the board", "Für den Vorstand"), s.T("The board manages members, roles and seasons in one list.", "Der Vorstand verwaltet Mitglieder, Rollen und Saisonen in einer Liste."), true,
                    speak: s.T("The board manages members, roles and seasons in one list, instead of spreadsheets.",
                               "Der Vorstand verwaltet Mitglieder, Rollen und Saisonen in einer Liste, statt in Excel-Tabellen."));
                await t.Say(s.T("Statistics show how busy your courts are.", "Statistiken zeigen, wie ausgelastet eure Plätze sind."),
                    speak: s.T("Statistics show how busy your courts are, and when.",
                               "Statistiken zeigen, wie ausgelastet eure Plätze sind, und wann."));
                await OpenMenuItem(t, "/club-statistics", 3.5);
                await t.Say(s.T("Membership fees: who has paid and who has not.", "Mitgliedsbeiträge: wer bezahlt hat und wer nicht."),
                    speak: s.T("Membership fees: the treasurer sees who has paid and who has not.",
                               "Mitgliedsbeiträge: Der Kassier sieht, wer bezahlt hat und wer nicht."));
                await OpenMenuItem(t, "/membership-payments", 3.5);
                await t.Say(s.T("The club's books with receipts and annual report.", "Die Vereinsbuchhaltung mit Belegen und Jahresbericht."),
                    speak: s.T("The club's books, with receipts and the annual report for the general meeting.",
                               "Die Vereinsbuchhaltung, mit Belegen und dem Jahresbericht für die Hauptversammlung."));
                await OpenMenuItem(t, "/finances", 3.5);
                await t.Say(s.T("And clubhouse tabs instead of the tally sheet.", "Und Clubhaus-Rechnungen statt Strichliste."),
                    speak: s.T("And tabs for the clubhouse, instead of the tally sheet behind the bar.",
                               "Und Rechnungen fürs Clubhaus, statt der Strichliste hinter der Bar."));
                await OpenMenuItem(t, "/clubhouse", 3.0);
                await t.Say(s.T("Try it yourself in the demo, no registration needed.", "Probiert es selbst in der Demo aus, ohne Anmeldung."), true,
                    speak: s.T("You can try all of it yourself in the demo, with invented clubs and no registration.",
                               "Das alles könnt ihr selbst in der Demo ausprobieren, mit erfundenen Vereinen und ohne Anmeldung."));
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
                await t.Chapter(s.T("Open the booking grid", "Buchungsplan öffnen"), s.T("Members book a court in a few taps.", "Mitglieder buchen einen Platz in wenigen Schritten."),
                    speak: s.T("Booking a court takes just a few taps on the phone.",
                               "Einen Platz zu buchen dauert am Handy nur ein paar Tipps."));
                await t.Wait(1.5);
                await OpenMenuItem(t, "/booking");
                await t.Say(s.T("The grid shows every court of the day.", "Der Plan zeigt alle Plätze des Tages."),
                    speak: s.T("The booking grid shows every court of the day, what is free and what is taken.",
                               "Der Buchungsplan zeigt alle Plätze des Tages, was frei ist und was belegt."));
                await t.Wait(2.5);
                await t.Click(t.Page.Locator(".day-pill").Nth((int)t.Bag.GetValueOrDefault("day", 2)), 1.8);

                await t.Chapter(s.T("Book with a partner", "Mit Partner buchen"), s.T("Pick a day, then tap a free slot.", "Tag wählen, dann auf eine freie Zeit tippen."),
                    speak: s.T("Pick a day, then tap a free slot at the time you want to play.",
                               "Wählt einen Tag und tippt dann auf eine freie Zeit, zu der ihr spielen wollt."));
                var slot = await FreeSlot(t, s.T("10:00 AM", "10:00"));
                await t.ScrollTo(slot, "center", 1.4);
                await t.Click(slot, 1.8);
                await t.Say(s.T("Choose the play mode and how long you play.", "Spielmodus und Dauer auswählen."),
                    speak: s.T("Choose the play mode, like singles or doubles, and how long you want to play.",
                               "Wählt die Spielart, etwa Einzel oder Doppel, und wie lange ihr spielen wollt."));
                await t.Wait(1.2);
                await t.Click(Dialog(t).GetByText(s.T("1.5 h", "1,5 Std."), new() { Exact = true }), 1.2);
                await t.Say(s.T("Add your partner by name.", "Den Partner mit Namen hinzufügen."),
                    speak: s.T("Add your partner by typing their name.",
                               "Euren Partner fügt ihr hinzu, indem ihr den Namen eintippt."));
                var search = Dialog(t).Locator(".player-selection input[type=text]");
                await t.ScrollTo(search, "center", 1.2);
                await t.Type(search, s.T("Sar", "Sab"), 1.2);
                await t.Click(Option(t), 1.2);
                await t.Say(s.T("Opening hours, prime time and quotas are checked automatically.", "Öffnungszeiten, Primetime und Kontingente prüft Clubnetz automatisch."), true,
                    speak: s.T("Clubnetz checks opening hours, prime time and booking quotas automatically, so nobody has to.",
                               "Öffnungszeiten, Hauptspielzeit und Kontingente prüft Clubnetz automatisch, niemand muss nachrechnen."));
                await t.Click(DialogButton(t, s.T("Book", "Buchen")), 0.6);
                await t.Say(s.T("Booked. Your partner is in the booking too.", "Gebucht. Euer Partner steht auch in der Buchung."),
                    speak: s.T("Booked. Your partner is in the booking too, and sees it in the app.",
                               "Gebucht. Euer Partner steht auch in der Buchung und sieht sie in der App."));
                await t.Wait(3.5);

                await t.Chapter(s.T("Your next matches", "Eure nächsten Spiele"), s.T("Your next matches are on your start page.", "Eure nächsten Spiele stehen auf der Startseite."),
                    speak: s.T("Your next matches are always on your start page.",
                               "Eure nächsten Spiele stehen immer auf der Startseite."));
                await t.Nav("/clubs/{club}/my-club", 2.5);
                await t.ScrollBy(380, 2.5);

                await t.Chapter(s.T("Add to the home screen", "Auf den Startbildschirm"), s.T("Tip: add Clubnetz to your home screen from the browser menu.", "Tipp: Clubnetz über das Browsermenü zum Startbildschirm hinzufügen."),
                    speak: s.T("A tip: add Clubnetz to your home screen, from the menu of your browser.",
                               "Ein Tipp: Fügt Clubnetz über das Menü eures Browsers zum Startbildschirm hinzu."));
                await t.Say(s.T("Then it opens like an app and can send push messages.", "Dann öffnet es sich wie eine App und kann Push-Nachrichten schicken."),
                    speak: s.T("Then it opens like an app, and it can send you push messages, for example for play requests.",
                               "Dann öffnet es sich wie eine App und kann euch Push-Nachrichten schicken, zum Beispiel bei Spielanfragen."));
            }, Hold: 2),
        ],
        PosterAt: 14);
}
