Table bought by {{ buyer }}: please have a look

Hi {{ member.first_name }},

{{ reason }}

- **Buyer:** {{ buyer }}
- **Table:** {{ purchase.court }}
- **Date:** {{ purchase.date }}
- **Time:** {{ purchase.time }}
- **Price:** {{ purchase.price }}
- **Paid:** {{ purchase.paid }}

[Open the table sales]({{ purchase.url }}){.btn}

Sporty regards

**{{ club.name }} 🎾**
