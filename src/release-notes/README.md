# Release notes

What clubs and members read under **What's new** in the app, on the website and in the GitHub release. One small file per change.

## Adding an entry

Every pull request that changes something a club or member can see adds one file to `unreleased/`:

```json
{
  "audience": "members",
  "link": "my-teams",
  "order": 10,
  "en": {
    "title": "Your team matches at a glance",
    "text": "Under \"My teams\" you say Yes, Maybe or No to a match and get a reminder five days ahead."
  },
  "de": {
    "title": "Deine Mannschaftsspiele auf einen Blick",
    "text": "Unter „Meine Mannschaften“ sagst du zu einem Spiel Ja, Vielleicht oder Nein und bekommst fünf Tage vorher eine Erinnerung."
  }
}
```

| Field | Meaning |
| --- | --- |
| file name | The key of the entry: letters, digits and `-`, unique across all versions. Never rename it after a release. |
| `audience` | `members` (everybody), `staff` (the people who run the club) or `admins`. |
| `permissions` | Optional. Names of `Permission`; the entry is shown to people with any of them (admins always see it). |
| `module` | Optional. Name of a `ClubModule`. Clubs without the module don't see the entry; their admins see it with a link to the modules. |
| `link` | Optional. The page below `/clubs/{id}/` where the feature is, e.g. `accounting/budget`. |
| `highlight` | Optional. Highlights come first on "My club" and in the push notification. |
| `order` | Optional. Smaller numbers come first. |
| `en`, `de` | `title` (at most 90 characters) and `text` (at most 600), plain text. German uses "du". |

Write for the reader: what they can do now and where to find it. No ticket numbers, no technical terms.

## Releasing

```
dotnet run scripts/release-notes/release.cs -- 2.2.0
```

moves `unreleased/` to `2.2.0/`, writes `2.2.0/_release.json` with the date and writes the Markdown for the GitHub release. After the deployment the version waits as a **draft** under *Admin panel > What's new*. Nobody sees it until it is published there; the email to the people who run a club and the push notification are options of that button.

The files are checked by `ReleaseNotesFilesTests`.
