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

## Results (12 December 2026)

Seven agents audited one area each in their own worktree, wrote a failing test per finding, fixed it and ran the full suite; a reviewer agent checked the merged diff. Tests: 641 + 1785 on master → 666 domain + about 1870 API tests, all green. UI: every club and admin page loaded without console errors (admin, desktop and phone, dark); a club closing at 00:00 checked in the booking grid.

### Fixed – P0
- Account lockout never counted wrong passwords (the request transaction rolled the count back): passwords could be guessed without limit except for the per-IP limit. (E1)
- Forgot password sent the reset link to the typed address; a look-alike address ("ſ") matched the real account → account takeover. (E2)
- Editing a recurring series with an interval of 0 weeks looped forever (server hang). (A1)

### Fixed – P1
- Bookings: members could book in the name of partner (ATP) club players alone (A2); bought slots editable/deletable through the series endpoints (A3); deleting a play mode deleted all its bookings, now refused (A4); closing a court from a past day deleted history (A5); opening hours and prime time ending at 00:00 (A6, A8); bookings across midnight or several days passed the opening hours (A7); series ran past the season end, onto closed courts or to a non-recurring play mode (A9–A11); US clubs' evening bookings missing from the grid (A12); blockings and court closing without the court lock (A13).
- Billing: every renewing club would have been locked on 1 January until the nightly job (B2); resuming a lapsed subscription left the club locked and overcharged (B1).
- Clubhouse/accounting: SumUp connect followed a role list instead of the permission (C-F1); webhook and member return settling a payment at once failed (C-F2); an invoice's income category could become an expense (C-F3).
- Teams: practice used up members' limits in weekly series (D1); a captain leaving the club deleted the team's practice (D3).
- Gamification/events: one-time badges awarded to and revoked from other clubs' members (F1, F2); badges awarded twice under concurrency (F4); event capacity overbooked by concurrent registrations (F5); event reminders sent twice (F6).
- Platform: a look-alike of a configured admin email could become platform administrator (E3); admin panel could remove the last club admin and skipped the member removal rules (E5, E6); GDPR export missed teams, play requests, groups, families (E7); open redirect in the login return url (E8).
- Frontend: German error texts and error bodies that crashed the app; requests failing offline crashed the app (G1–G4).

### Open – needs a decision (not changed)
- Families: any member can add any member without a family as their "child" (rights to book, sees birthday). (D9)
- Registration and login reveal whether an address is registered. (E13, E14)
- Trainers/sports directors can book and move any booking but not cancel it. (A19)
- Recurring series only check quotas on the first occurrence. (A20)
- Bare URLs in member values become links in club emails. (F10)
- Invoices with more than 20 category/cost-center groups can't be paid (R1); clubhouse items in an old currency after a currency change (R2).
- Past team practices lose their team marker when the team is deleted and then count in quotas – needs a migration. (D10)

### Not covered
- Real Stripe and SumUp accounts (only substitutes); push on real devices.
- ~~Handler tests run without the tenant query filter.~~ Fixed afterwards: handler tests now run with the test club as tenant (admin, registration and other club-less handlers without one, like in the app). The switch uncovered no handler bug; only tests had relied on seeing every club.
