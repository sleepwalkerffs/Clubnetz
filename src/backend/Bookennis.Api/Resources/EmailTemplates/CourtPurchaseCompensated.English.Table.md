Your table had to make room – you got booking credits

Hi {{ member.first_name }},

unfortunately {{ club.name }} needs the table you bought, so your booking was removed. {{ reason }}

- **Table:** {{ purchase.court }}
- **Date:** {{ purchase.date }}
- **Time:** {{ purchase.time }}
- **Paid:** {{ purchase.paid }}

Instead you got **{{ credits }}**. One credit pays for up to an hour at a table – simply pick a free time in the booking calendar. Please get in touch with the club if you have any questions.

[Book another time]({{ purchase.url }}){.btn}

Sporty regards

**{{ club.name }} 🎾**
