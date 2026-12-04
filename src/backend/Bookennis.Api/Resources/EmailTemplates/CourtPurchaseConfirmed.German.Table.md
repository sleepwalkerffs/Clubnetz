Dein Tisch ist gebucht: {{ purchase.date }}, {{ purchase.time }}

Liebe\*r {{ member.first_name }},

dein Tisch bei {{ club.name }} ist gebucht. Viel Spaß beim Spielen!

- **Tisch:** {{ purchase.court }}
- **Datum:** {{ purchase.date }}
- **Uhrzeit:** {{ purchase.time }}
- **Preis:** {{ purchase.price }}
- **Bezahlt:** {{ purchase.paid }}

[Buchungskalender öffnen]({{ purchase.url }}){.btn}

Sportliche Grüße

**{{ club.name }} 🎾**
