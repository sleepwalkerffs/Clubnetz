# Release hardening – test plan (December 2026)

Base: `master` at `2c67fe5` (Teams and team practice, PR #65), the last merge before the paid release.
Goal: test every feature once more, find what breaks, fix it before stage → production.

## How we test

| Layer | What | Who |
|---|---|---|
| Automated suite | `dotnet build` + `dotnet test` (Domain + Api, handler tests, security sweeps) must be green | baseline run, again after the fixes |
| Spec audit | Each area's rules in `src/.github/copilot-instructions.md` read against the handlers, controllers, policies and FE. Every rule that the code breaks is a finding, proven with a failing test where possible | one agent per area (below), in its own worktree |
| Attack tests | For every endpoint of the area: API key, other club, plain member, not active member, member of another role. Anything not covered by `Bookennis.Api.Tests/Security` is added | the area agent |
| Edge cases | Time zones (non-Vienna club, DST days), midnight, empty states, limits (max lengths, counts), concurrency (locks), repeated webhooks | the area agent |
| UI walkthrough | Every page as admin and as plain member, 390×844 and 1280×800, light and dark; console errors, untranslated text, broken layouts, dead buttons | browser pass on the local dev app |
| i18n | Every `.resx` key exists in English and German, no hard-coded UI text, emails localized | FE agent |

Finding format: area, severity (P0 data loss / security / money, P1 wrong behaviour, P2 UI/text), file:line, how to reproduce, proposed fix.

## Areas and checklist

### A. Booking core
- Book / edit / delete a booking; players, family children, staff booking for anyone; `UserNotAllowedToBook`.
- Play modes: allowed roles, fixed player count, overbooking, fixed duration, recurring allowed, courts per play mode, quotas (week / day / same time / season), counting flags (`CountsInStatistics`, `CountsForRanking`).
- Opening hours, prime time (incl. `RestrictGuests`), grace period, season enrollment, booking ahead limits.
- Recurring series: create, edit Single / ThisAndFollowing, delete both scopes, skipped occurrences, DST weeks, club time zone not the browser's.
- Booking planner (desktop): moves never break play mode rules.
- Court blockings (create/edit/delete, bookings removed + notified), deleting courts, inactive courts.
- Anonymized calendar for not-active members; `GET Players` limits.
- Weather forecast.
- Locks: every booking path takes `LockCourts` before the overlap check.

### B. Money: court sales, memberships, club billing
- Court sales: settings, price rules (overlap, midnight, DST), quote, buy with credit / free / Stripe, holds and release job, webhook kinds, cancel, compensation on removal, credits balance never < 0, cookie only.
- Memberships & payments: plans, orders, approve / cancel / mark paid / record payment, Stripe Connect, families covered by a plan, exports.
- Club billing: modules, packages, grants (overlap rules, end change), locked club (412), trial, subscription start / renewal / pause / resume, invoices, billing emails, platform webhook, price lists in use, public catalog / quote.
- Never reachable with a club API key.

### C. Clubhouse & accounting
- Items, tabs (one unpaid per member, lines, rounds merged, 300 lines, discard), pay by hand, board ordering, history sums per local day.
- SumUp: connect / choose merchant / disconnect, online payment lock, settlement (PAID / EXPIRED / FAILED), webhook, job, token refresh.
- Accounting: entries, receipts, reconcile, bank import, rules, reports, invoices, automation, audit; roles Treasurer / Auditor.

### D. People: teams, play requests, families, privacy, permissions
- Teams: board, create / rename / delete (upcoming practices), members, move / copy (Ctrl), captain rules, copy season, practice windows, book practice (several courts, court hours budget, skipped dates, dry run), in / out, attendance, quotas skipped, cannot edit practice, `DeleteSeason` guard, youth managers only youth teams.
- Play requests: create (dry check), accept race (last spot), decline, cancel, expiry, privacy of invitees, groups.
- Families: parent / child rights, treasurer editing, child account owner.
- Active membership helper used everywhere; member profile only name + picture; profile pictures; trophy case.
- Permissions: role matrix, custom grants (module gated), API keys.

### E. Platform: accounts, clubs, admin, security
- Register / confirm / login / lockout / forgot + reset / change email / change password / delete account / export personal data.
- Clubs register themselves, moderation (deactivated clubs, blocked users), contact support, support requests.
- Admin panel, support mode, audit log explorer, club switcher / navigation.
- Rate limiting, health, security headers / CSP, API keys + OpenAPI, demo mode, legal pages, PWA / staleness.

### F. Community & gamification
- Badges (seasonal tiers, tracks per sport, one-time badges, awarding, emails, trophy case, progress, display settings), leaderboards, statistics (member + club), Wrapped, sports in statistics.
- Club calendar & events (registration, deep links), announcements (email sending), club email templates.
- Notifications: push types, email preferences, recipients, event reminders.
- Subscription planner (Abo-Planer).

### G. Frontend quality
- EN / DE parity of all `.resx`, no hard-coded strings, MudBlazor `Variant.Outlined`, stores (`RunInLoadingContext` / `RunInSavingContext`), errors via `ShowErrorDetails`, dark mode, mobile layout, nav hidden per module / role.

## Exit criteria
- Build and all tests green, including the new tests for the findings.
- Every P0 and P1 finding fixed or consciously deferred (listed in the PR with reason).
- UI walkthrough done on the main flows without console errors.
