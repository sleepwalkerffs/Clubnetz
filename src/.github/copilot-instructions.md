# Copilot Instructions

## Project Guidelines

- All MudBlazor input components (MudTextField, MudNumericField, MudTimePicker, MudDatePicker, MudSelect, MudAutocomplete) should use Variant="Variant.Outlined".
- Always follow the Medaiator pattern for implementing controllers and command/query handlers.
- Use accessibility modifiers for interfaces
- FE calls to the BE should always be made via the store implementations in the FE. The stores should use the HttpClient to call the BE endpoints. The stores should be injected into the components via dependency injection. The components should not call the BE endpoints directly.
- For stores use the RunInLoadingContext for read methods and RunInSavingContext for write methods.
- For all FE implementations consider mobile first design and responsiveness.
- For all FE implementations it has to look good on mobile and desktop
- For every command/query handler in the backend make sure its unit tested
- Always respect DDD principles and best practices when implementing features in the backend
- Always localize all strings in the FE
- Always localize all string in emails in the BE
- For localization respect English and German
- For authorization in the BE use resource based authorization with policies and requirements
- Validation and BE errors that result from invalid user input should be returned as ErrorCodeResponse via the ExceptionFilter. The errors should the be displayed in the FE using the SnackbarExtensions.ShowErrorDetails. The user should stay on the same page
- This is a multi tenant application. Always consider the tenant context when implementing features in the BE. The tenant context can be accessed via the ITenantService service. The tenant context contains the TenantId and other tenant specific information. The Tenant is represented as the Club with the Club.Id beeing the TeanentId
- Every backend request handler needs to be tested so that the ef core query can be translated.
- Every feature that adds or changes an endpoint, a way to sign in, or data that belongs to a club has to hold up in the security tests (`Bookennis.Api.Tests/Security`, see "Security tests" below): run them, seed the new data in `ApiSecurityFixture` so the sweeps reach it, and add an attack test for every new rule about who may do what. A query that uses `IgnoreQueryFilters()` must filter its root entity by the club itself.
- Committing and opening pull requests is fine. Work on a branch, not on `master`, and never push to `stage` or `production` without being asked: those branches deploy.

## Members, Former Guests & Active Members

### Member Hierarchy

- `Member` (abstract) → `ClubMember` and `GuestMember` (TPH table `Members`, discriminator `MemberType`).
- **The guest system was removed** (guest cards, guest links, guest sessions, `GuestsController`, `LoginGuest`). Migration `AddCourtSales` turned the bookings left on guest cards into booking credits on a `ClubMember` (see Court Sales) and set `IsAllowedToBook = false` on every guest member.
- `GuestMember` and `MemberType.GuestMember`/`MemberRole.Guest` stay only for history: historic bookings reference guest members, leaderboards and histories still show them. A guest member gives **no rights**: `AuthorizationHandlerService.GetMember`, `GetClubProfile`, `GetBookingOptions` and `BecomeClubMember` only look at the `ClubMember` of a user. Never create guest members.
- A user can still have both a `ClubMember` and an old `GuestMember` for the same club: never use `Single*` on `Set<Member>()` filtered by `UserId`; filter by `MemberType.ClubMember` (or use `ClubMembers`) and `FirstOrDefault` with an `OrderBy`.
- `ClubMember.CanParticipate` is always `false` — ClubMembers book for free only if enrolled in the active season (`MemberSeasons`); members who are not enrolled buy court time (see Court Sales).
- Former guests have no password: they sign in after "Forgot password" (`ResetPassword` also confirms the email address).

### Active members (`Business/Members/ActiveMembership.cs`)

- **The one helper that decides it**: a member is active when enrolled in the active season (the season whose period contains today), a parent of a family with an enrolled child, or has a staff role (`ActiveMembership.StaffRoles`: Admin, Maintainer, Treasurer, SportsDirector, YouthSportsDirector, Trainer). `ClubhouseHost` is **not** a staff role: the host is a business partner of the club and only gets names and pictures in the clubhouse screens. Application administrators (support mode) count as active. Use `ActiveMembership.IsActive` / `IsEnrolledInActiveSeason` / `OwnAndChildMemberIds`, never write the rule again.
- Policy `AuthorizationPolicies.ActiveMember` (`ActiveMemberRequirement`, `ActiveMemberAuthorizationHandler`, accepts API keys like the other club policies; a key's creator is an admin and therefore active) guards everything that shows other members: `Leaderboards` (GET), own `Statistics`, `Wrapped` (GETs), `OneTimeBadges` (GET list with awardees), `Bookings/RecurringSeries/{id}`, and - for another member than oneself - `Members/{id}/profile`, `MemberBadges/Members/{id}/badges|trophy-case` (`IAuthorizationService.EnsureSelfOrActiveMember`).
- Members who are not active keep: their own profile and member record, the booking calendar **anonymized**, courts, club info, play modes, court blockings, news and the club calendar (without names of others: `CreatedByName` and other registrations are stripped in the controllers), the membership page (they must be able to buy a membership), notifications, court sales and the own family. `Families/AvailableFamilyMembers` returns an empty list to them (treasurers put their families together in the payments dialogs).
- **Anonymized calendar**: `GET Bookings` / `GET Bookings/{id}` pass `AnonymousViewerUserId` for members who are not active (`BookingsController.AnonymousViewer`). `BookingAnonymizer` empties `Players`, `Comment`, `RecurringBookingSeriesId` and replaces the play mode by `BookingAnonymizer.NeutralPlayMode` (id 0, empty name, gray) with `BookingResult.IsAnonymized = true` - except for bookings the caller or a child of their family plays in. `GET Players` returns only the caller and their family's children (`GetPlayers(OnlyMemberIds)`).
- `GetClubProfileResult.IsActiveMember` and `GetBookingOptionsResult.IsActiveMember` tell the FE what to hide (leaderboard, statistics, wrapped, subscription planner, trophy cases of others).
- `ActiveMemberSecurityTests` checks it over HTTP, including a sweep of every GET club endpoint for the name of an active member.

### Query Filter Note

- The tenant query filter IS applied to `Member` (the root type). `ClubMember` and `GuestMember` inherit it automatically (EF Core TPH inheritance). They are listed in the exclusion array of `AddQueryFilterToAllEntitiesAssignableFrom` only because EF Core does not allow applying filters directly to derived types — but the filter still works via the root `Member` entity.
- When `tenantService.GetTenantId()` is null (e.g., admin routes without `{clubId}`), the filter passes all records through.
- Existing `IgnoreQueryFilters()` on `Set<Member>()` in handlers like `GetBookings`, `GetLeaderboard`, `GetMemberBookingHistory`, etc. is used to show players from other clubs (ATP cross-club feature).

## Court Sales (bought court time)

### Overview

A member of the club who is **not enrolled in the active season** (joined with "Join another club", staff that is not enrolled, former guests) buys free court time: clicks a free slot, pays with Stripe (or a booking credit, or a free price rule) and the court is booked. Join first, then buy (no anonymous purchases). Enrolled members get `AlreadyEnrolled` and book for free as before. Treasurers and admins set the prices, see the sales, cancel purchases and give credits.

### Domain (`Bookennis.Domain/CourtSales`)

- `CourtSaleSettings` (`TenantDomainEntity`, unique per club, no row = switched off): `IsEnabled`, `PlayModeId?` (play mode of bought bookings, required to switch on, FK set null when the play mode is deleted), `TimeZoneId` (always the club's `Club.TimeZoneId`: `GetCourtSaleSettings` makes the settings follow it (`FollowClubTimeZone`), `UpdateCourtSaleSettings` ignores the value of the model; the column stays for old rows; the prices are local times of it - **never the client's time zone**), `MaxBookingMinutes` (30-240, multiple of 30, default 120), `MaxDaysInAdvance` (0-90, default 14), `MaxUpcomingBookings` (1-10, default 1). The play mode may not overbook (`CourtSalePlayModeCanOverbook`) or have a fixed duration (`CourtSalePlayModeHasFixedDuration`).
- `CourtPriceRule` (`TenantDomainEntity`): `CourtIds` (empty = all courts), `Weekdays`, `From`/`To` (local `TimeOnly` on full/half hours, `To` 00:00 = midnight), `PricePerHourCents` (≥ 0, 0 = free), `Currency` (the club's currency when created, kept afterwards), `Name?`. Rules of a club never overlap (shared weekday + shared court + intersecting times → `CourtPriceRulesOverlap` with name and times of the other rule, written with the club's clock). The DTOs carry the times as `TimeSpan` (24:00 = midnight).
- `CourtPricing.Quote(rules, courtId, interval, timeZone)` walks the slot minute by minute in local time (spans two rules, daylight saving days are priced by the time really played); a minute without a rule = not for sale (`null`). The amount is rounded to cents once at the end. `QuoteFirstMinutes(..., 60)` is what a credit covers. `CourtPricingTests` covers it.
- `CourtPurchase` (`TenantDomainEntity`): `MemberId?` (buyer, set null when the member is removed), `BookingId?` (set null), `CourtId`, `Interval`, `PriceCents`, `CreditUsed`, `AmountDueCents`, `Currency`, `Status`, `PaymentMethod?` (`Online`, `Credit`, `Free`), Stripe session/payment intent, `HoldExpiresAt?`, `PaidAt?`, `CancelledAt?`, `CancelledByMemberId?`. Status `AwaitingPayment` → `Processing` (SEPA) → `Paid`; `Expired` (hold released), `Failed`, `Cancelled`, `Refunded`, `Disputed`, `Compensated` (the club needed the court, `CompensationCredits?`). Transitions are methods (`CourtPurchaseInvalidStatus`), `MarkPaid/MarkProcessing/MarkFailed/MarkRefunded/MarkDisputed/Expire` are no-ops when repeated. `MarkPaid`/`MarkProcessing` also accept an `Expired` purchase (the money arrived late).
- `BookingCreditGrant` (`TenantDomainEntity`): `MemberId` (cascade), `Count` (≠ 0, negative to take back), `Reason` (`GuestCardMigration`, `GrantedByClub`), `Note?`, `GrantedByMemberId?`. **Balance** = Σ grants − purchases with `CreditUsed` in `CourtPurchase.CreditHoldingStatuses` (AwaitingPayment, Processing, Paid): a credit comes back by itself when its purchase expires, fails or is cancelled. A negative grant can't take the balance below 0 (`BookingCreditBalanceTooLow`).

### Buying (`Business/CourtSales`, `StartCourtPurchase`)

- The booking (buyer = only player, play mode of the settings) is created **when the purchase starts**, so the slot is held. It runs through `BookingDomainService.BookCourt` with `Context.IsPurchase = true`: the buyer needs no enrollment and no active season, `FixedPlayerCount` is not enforced, and prime time with `PrimeTimeSettings.RestrictGuests` ("no bought slots in prime time", the property kept its name) throws `CannotBuyWithinPrimeTime`. Opening hours, inactive/blocked courts, overlaps and the grace period apply as always.
- The handler also checks: settings switched on, slot starts on a full/half hour and lasts a multiple of 30 minutes up to `MaxBookingMinutes`, at most `MaxDaysInAdvance` days ahead (club time zone), upcoming purchases < `MaxUpcomingBookings`, the slot has a price. Everything after `LockCourts` (advisory lock per club, one-key form so it never collides with `LockMembershipOrders`). **Every handler that books a court takes the same lock before its overlap check** (`BookingContextBuilder.Load`, so `BookCourt`, `BookCourts`, `EditBooking`, `EditRecurringBooking`; `BookRecurringCourt`; purchases; a slot booked again after a late payment), so nothing is sold twice.
- Paying: a credit is never spent on free time (price 0 or a free first hour); credit and ≤ 60 minutes → `Credit`, paid at once; credit and longer → the credit pays the first hour, the rest online; no credit and price 0 → `Free`; otherwise a Stripe Checkout Session (direct charge, `price_data`, product "Court 2 · Sat, 18 Oct 17:00–18:00", `expires_at` = now + 31 minutes = `HoldExpiresAt`). Success/cancel url: `/clubs/{id}/booking?purchase={id}&date=yyyy-MM-dd&checkout=success|cancelled`. Stripe is checked before anything is held (`PaymentsNotConfigured`, `PaymentAccountNotReady`).
- **No self-cancel after payment**: `DeleteBooking`/`EditBooking` reject bought bookings (`BookingIsBought`). A treasurer cancels the purchase (`POST CourtSales/purchases/{id}/cancel`): the booking is deleted if it has not started, a credit comes back; money paid online is refunded **in the Stripe dashboard** (`CancelCourtPurchaseResult.RefundInStripeDashboard`).
- Releasing holds: `checkout.session.expired` (only for the session the purchase waits for), the buyer coming back with `checkout=cancelled` (`POST CourtSales/purchases/{id}/release`, buyer only: closes the session, books it when Stripe says it was completed after all), and the recurring job `CourtPurchaseHoldReleaseJob` (every 5 minutes, holds 2 minutes past `HoldExpiresAt`, asks Stripe first; every hold in its own command `ReleaseExpiredCourtPurchaseHold`, so its own transaction).
- Bookings of bought slots that the club removes (court blocked or set inactive, overbooked): `DeleteBookingsNotificationHandler` sends `NotifyBoughtBookingsRemoved` with the reason of each removal (`BoughtBookingRemoval`). A hold is released (purchase expired, payment page closed). A **paid** purchase is `Compensated`: the buyer gets **one credit per started hour** (`CourtPurchase.CreditsForCompensation`, none for a free slot; the credit the purchase used comes back by itself and counts toward it, the rest is a `BookingRemovedByClub` grant, `GrantedCompensationCredits`) and the email `CourtPurchaseCompensated` instead of the booking deleted email; the treasurers get no email. A purchase whose SEPA debit has not settled stays `Processing` and the treasurers get `NeedsAttention(BookingRemoved)`. When the money of a compensated purchase is refunded or disputed later, the granted credits are taken back as far as the buyer still has them, otherwise the treasurers get `CompensationNotTakenBack`.
- `BookingResult.IsBought` marks bought bookings (false when anonymized): `BookingDetail` shows no edit/delete for them but who can cancel, the planner can't move them.

### Stripe kind discrimination

- `StripeCheckoutData.Kind` (`StripeCheckoutKind.MembershipOrder` default, `CourtPurchase`) and `ExpiresAt`. Membership sessions keep the plain order id as `client_reference_id`; court purchases use `court_purchase:{id}` and metadata `court_purchase_id` (`StripeCheckoutReference.For/TryParse`, `StripeCheckoutSession.Kind/ReferenceId/IsForCourtPurchase`).
- `ProcessStripeEvent.HandleCheckout` branches on the kind; refunds and disputes look up `CourtPurchases` by payment intent before `MembershipOrders`. The club is always the one of the Stripe account; a purchase of another club changes nothing.
- `ICourtPurchaseSettlement` is the one place that books a court payment (webhook, `SyncCourtPurchaseCheckout` on `GET CourtSales/purchases/{id}`, release, hold job). A payment for an `Expired` purchase (or a hold whose booking was removed) books the slot again when it is still free (under `LockCourts`), otherwise the purchase is paid without booking and the treasurers are told (`PaidWithoutSlot`); when the credit of an expired purchase was spent in the meantime it is settled without credit and reported (`CreditNoLongerAvailable`); a payment for a cancelled/failed/refunded purchase is reported (`UnexpectedPayment`). A failed debit marks `Failed`, deletes the upcoming booking and mails buyer and treasurers. A full refund marks `Refunded` and deletes the upcoming booking; a dispute (also of a cancelled purchase) marks `Disputed`.

### Emails

`CourtPurchaseConfirmed`, `CourtPurchaseFailed` (to the buyer) and `CourtPurchaseNeedsAttention` (to Treasurers and Admins, reason text `CourtPurchase_Reason_…` in `Notifications(.de).resx`) are club emails without a notification preference. Send them with `ICourtPurchaseNotifier` (a substitute in `TestFixture`) after saving. The "paid" line comes from `CourtPurchaseTexts.Paid`.

### API (`CourtSalesController`, `api/Clubs/{clubId}/CourtSales`)

- **Cookie only, never an API key** (policies `CourtSalesMember` = any member, `CourtSalesManager` = Treasurer/Admin, `OwnsCourtPurchase` = buyer or Treasurer/Admin, the buyer only for `release`). Not in `ControllersOpenToKeys`.
- `GET|PUT settings`, `POST|PUT|DELETE price-rules[/{ruleId}]`, `GET purchases?from&to&status`, `POST purchases/{id}/cancel`, `GET|POST credits`, `GET credits/members?search` (names only): `CourtSalesManager`. `GET price-rules`, `GET options`, `GET quote?courtId&from&to`, `POST purchases`: `CourtSalesMember`. `GET purchases/{id}` (runs the sync), `POST purchases/{id}/release`: `OwnsCourtPurchase`.
- The treasurers' lists carry names only, never email, birthday or Stripe ids. `ExportPersonalData` lists `CourtPurchases` and `BookingCredits`.
- `CourtSalesSecurityTests` attack it over HTTP (other buyer, other club, members editing prices or credits, enrolled member buying, releasing a hold of somebody else, webhook of a foreign account).

## Clubhouse Tabs (Wirt)

### Overview

The clubhouse host ("Wirt", role `MemberRole.ClubhouseHost` = 8, English "Clubhouse host") rents the clubhouse and sells food and drinks. Instead of a paper list, the host books what a guest takes onto the guest's tab; the guest pays at the end. **The money goes to the host, not to the club**: Clubnetz keeps the list and records how it was paid (cash, the host's own card terminal, other), and members can pay their tab in the app to the host's own SumUp account (see Paying in the app).

### Domain (`Bookennis.Domain/Clubhouse`)

- `ClubhouseItem` (`TenantDomainEntity`): `Name` (≤ 60), `Category` (`Drink`, `Food`, `Other`), `PriceCents` (0-100000, 0 = free), `Currency` (the club's currency when created; tabs too), `IsAvailable` (hidden from the host's buttons when `false`, kept), `SortOrder`. Menu order: category, sort order, name (`InMenuOrder`).
- `ClubhouseTab` (`TenantDomainEntity`, aggregate root): for a member (`MemberId`) **or** a guest from outside (`GuestName` ≤ 80, e.g. "Table 3"), never both (`ClubhouseTabGuestInvalid`). `Status` `Open` → `Paid` (`MarkPaid(method, paidTo, now)`, not for an empty tab, never `Online`), or `Open` → `AwaitingPayment` (`StartOnlinePayment`, the member pays in the app: the tab is **locked**, every change throws `ClubhouseTabPaymentRunning`) → `Paid` (`MarkPaidOnline`) or back to `Open` (`EndOnlinePayment`). `OpenedAt`, `OpenedByMemberId?`, `PaidAt?`, `PaymentMethod?` (`Cash`, `Card`, `Other`, `Online`), `PaidToMemberId?`. **A member has one unpaid tab per club** (unique filtered index on `ClubId, MemberId` where `Open` or `AwaitingPayment`): opening again returns it. Only an open, empty tab can be discarded (deleted).
- **Every change of a tab takes `LockClubhouseTab` first** (`GetLockedClubhouseTab`, advisory lock per tab until the transaction ends): booking a round, removing a line, paying, discarding, starting an online payment and settling one. So the amount of a payment is always the amount of the tab.
- `ClubhouseTabLine`: a snapshot of the item (`Name`, `Category`, `UnitPriceCents`) plus `Quantity` (1-50), `AddedAt`, `AddedByMemberId?`, `ItemId?` (set null when the item is deleted). **Changing or deleting an item never changes a tab.** At most 300 lines per tab; a paid tab can't be changed (`ClubhouseTabNotOpen`).
- The tab stays as the host's record when the member leaves (FK set null, the name then shows as "former member"). `ExportPersonalData` lists the own tabs with their lines (`ClubhouseTabs`).

### API (`ClubhouseController`, `api/Clubs/{clubId}/Clubhouse`)

- **Cookie only, never an API key** (money), not in `ControllersOpenToKeys`. Policies: `ClubhouseHost` (ClubhouseHost or Admin) and `ClubhouseGuest` (any member).
- Host: `GET|POST items`, `PUT|DELETE items/{itemId}`, `GET board` (`GetClubhouseBoard`), `GET guests` (all members with name and picture, filtered on the device), `POST tabs` (open / get the open one), `GET tabs?from&to` (paid tabs by the local day they were paid, sums per method), `GET tabs/{tabId}`, `POST tabs/{tabId}/items` (one round: several items at once, the same item is merged into one line), `DELETE tabs/{tabId}/lines/{lineId}`, `POST tabs/{tabId}/pay`, `DELETE tabs/{tabId}` (discard an empty tab).
- Member: `GET my-tabs` - the unpaid and the last 10 paid tabs of the caller and of the children of the families they are a parent of (`ActiveMembership.OwnAndChildMemberIds`), and `CanPayOnline`.
- Paying in the app (see below): `GET|DELETE sumup`, `POST sumup/connect` (`ClubhouseHost`; connecting and disconnecting also need a member with ClubhouseHost or Admin, so not in support mode), `POST tabs/{tabId}/online-payment` and `GET tabs/{tabId}/online-payment/{paymentId}` (`ClubhouseGuest` + resource policy `PaysClubhouseTab` = the member of the tab or a parent of their family; not the host, not an application administrator). `SumUpController` (`api/SumUp`, no club route): `GET Callback` (OAuth, `AccountOwner`, cookie only) and `POST Webhook` (anonymous).
- **The board is built for speed**: open tabs (last booked first), then the members who play today (bookings of the local day, on court now first, members of other clubs left out), then the regulars (most tabs in the last 60 days); every member is listed once. Days are local days of the club's time zone (`ClubhouseQueries.LocalDate/LocalMidnight` with `ClubRegion.TimeZone`). "Playing today" shows that a member plays today, nothing else (no times, no courts).
- `ClubhouseSecurityTests` attack it over HTTP (keys, members, treasurers, the guest of a tab, a host of another club with ids of club A).

### FE

- `Pages/ClubShell/Clubhouse`: `Clubhouse.razor` (`/clubs/{id}/clubhouse`, `?view=menu|history`): the start screen with search (every word matches the start of the first or last name, `ClubhouseHelpers.Matches`), "Guest from outside" (`WalkInDialog`), open tabs, playing today and regulars; the menu (`ClubhouseMenu`, `ClubhouseItemDialog`) and the paid tabs (`ClubhouseHistory`). `ClubhouseTabPage.razor` (`/clubs/{id}/clubhouse/tabs/{tabId}`): big item buttons (a tap = one more, "−" one less), a bar at the bottom books the round and goes back to the start screen; "Pay" at the top opens `PayTabDialog` (one tap per method). Texts in `ClubhouseLocale(.de).resx`, store `IClubhouseStore`.
- My Club: `ClubhouseCard` (only while a tab is open or one was paid in the last 14 days).
- Nav: section "Clubhouse" for ClubhouseHost and Admin (also in support mode).

### Paying in the app (SumUp)

- **The installation is a SumUp OAuth app, the host is the merchant.** `AppSettings.SumUp` (`SumUp__ClientId`, `SumUp__ClientSecret`, scopes `payments user.profile_readonly`; `payments` must be approved by SumUp for the app). Without it `ISumUpGateway.IsConfigured` is `false` and the clubhouse works as before. The redirect URL registered at SumUp is `{AppUrl}/api/SumUp/Callback`. Never commit the secret.
- **One SumUp login, several merchant accounts.** A SumUp user may act for several merchants (a business and its sandbox, several businesses). Connecting takes the user's main merchant (`GET /v0.1/me`); the host can then choose another from `GET /v0.1/memberships?kind=merchant&status=accepted` (`sumup/merchants`, `PUT sumup/merchant`, sandbox from `resource.attributes.sandbox`), not while a member pays. Connecting again keeps the chosen merchant while the user still acts for it. To test with the sandbox, connect with the developer account and choose the sandbox merchant.
- **Nothing but `SumUpGateway` (`ISumUpGateway`) talks to SumUp** (a substitute in `TestFixture`). Hosted Checkout: `POST /v0.1/checkouts` with `hosted_checkout.enabled`, amounts in major units, `valid_until` = 30 minutes, `return_url` = the webhook, `redirect_url` = My Club with `?clubhouseTab=&clubhousePayment=`. The member leaves for `hosted_checkout_url` with a full page load (CSP unchanged).
- `ClubhouseSumUpAccount` (`TenantDomainEntity`, unique per club): `MerchantCode`, `MerchantName?`, `AccessToken`/`RefreshToken` **encrypted** with ASP.NET data protection (`SumUpTokenProtector`, the key ring volume of the container), `AccessTokenExpiresAt`, `ConnectedByMemberId?`, `NeedsReconnect`. The tokens never leave the server. Connecting: `StartClubhouseSumUpConnect` (state = `SumUpOAuthState`, time-limited and bound to the user) → SumUp → `CompleteClubhouseSumUpConnect` (exchanges the code, reads `/v0.1/me`, redirects to `?view=sumup&sumup=connected|failed`). Disconnecting is refused while a payment is pending (`ClubhouseSumUpPaymentsRunning`).
- **Tokens**: `ISumUpAccessTokens.Get` refreshes an access token that expires within 2 minutes. SumUp may rotate the refresh token, so `SumUpTokenRefresher` refreshes **in its own transaction and connection under an advisory lock per account** (a rolled back request never loses a new refresh token, two requests never refresh at once). A refused refresh or a token that can't be decrypted marks `NeedsReconnect` the same way. Tests use `InlineSumUpTokenRefresher` (same idea on the test database).
- `ClubhouseTabPayment` (`TenantDomainEntity`): one attempt per payment page: `TabId`, `PayerMemberId?`, `AmountCents`/`Currency` (the locked tab), `MerchantCode`, `Reference` (Guid; `CheckoutReference` = `clubhouse_tab:{tabId}:{guid}`), `CheckoutId`, `CheckoutUrl`, `Status` (`Pending`, `Paid`, `Expired`), `ExpiresAt`, `PaidAt?`, `TransactionCode?`. One pending payment per tab (unique filtered index). Starting again while the page is open returns the same page.
- **What the browser says proves nothing; only what SumUp answers counts.** `IClubhouseTabPaymentSettlement.Check` is the one place that books a payment: it asks SumUp with the host's account and only accepts a checkout with the payment's id, reference, merchant, amount and currency. `PAID` → paid (the tab is paid `Online` when it is locked for it, or still open with the same amount; otherwise the host gets `NeedsAttention` `PaidTwice`/`TabChanged`); `EXPIRED` → expired, tab unlocked; `FAILED` is only the last attempt (the member may retry on the same page). Three ways lead there: the member coming back (`GetClubhouseTabPayment`, polled a few times by `ClubhouseCard`), the webhook (`ReceiveSumUpWebhook`: unsigned, only `{event_type, id}`, an unknown id is ignored, a known one is checked by the `[OutOfBand]` `CheckClubhouseTabPayment`) and the recurring `ClubhouseTabPaymentJob` (every 5 minutes, pages that ran out 2 minutes ago: asks SumUp, closes an unpaid checkout at SumUp, unlocks the tab; when SumUp can't be asked any more it unlocks and tells the host `CouldNotVerify`).
- Refunds are made in the SumUp dashboard; Clubnetz does not see them (SumUp sends no event for them). Card payments on the host's own SumUp reader are still marked by hand as `Card`.
- Emails `ClubhouseTabPaid` (to the payer) and `ClubhouseTabNeedsAttention` (to the hosts, or the admins when the club has no host) are club emails without a preference, sent by `IClubhouseTabPaymentNotifier` (a substitute in `TestFixture`) after saving.
- FE: `ClubhouseSumUp.razor` (`?view=sumup`, connect/reconnect/disconnect), the lock banner on `ClubhouseTabPage`, the "Paying in the app" chip on the board, "Pay" on `ClubhouseCard`. `ClubhouseHelpers.PaymentMethods` (what the host may pick) leaves out `Online`.
- `ClubhouseSecurityTests` attacks it over HTTP: keys, other members, the host, another club, forged and foreign webhooks, a forged OAuth state.

### Not built yet

Receipts, stock, happy hours, a tab for a whole team, sending the amount to the host's SumUp reader (Cloud API), guests from outside paying in the app, reflecting refunds made in SumUp.

## Modules & Billing (what clubs pay the platform)

### Overview

The **Basis** (booking, courts, members, seasons, events, announcements) is a grant too (`ClubModule.Basis`, not in `ClubModules.All`, listed first in `ClubModules.Grantable`): a club without an active basis is **locked**. Six modules come on top (`Bookennis.Domain/Billing/ClubModule`): `Statistics` (all gamification: club and member stats, leaderboard, badges, streaks, trophies, Wrapped), `SubscriptionPlanner`, `Clubhouse` (standard, 6 €/court/year) and `MemberManagement` (custom permissions, API keys, email export, membership plans and fees), `OnlinePayments` (Stripe Connect, court sales, SumUp), `Accounting` (premium, 9 €). Packages (Clubleben, Verwaltung, Komplett) bundle modules for less. Prices (model B2, `BillingPriceList`, one version per `ValidFrom`): a license per club and year + courts in graduated tiers (`CourtTiers`: each tier's price applies to the courts inside it, e.g. 1–3 59 €, 4–6 49 €, 7–9 39 €, from 10 29 €; the first tier starts at court 1, later tiers never cost more) + modules/packages per court + per registered member, a first-year discount (`FirstYearDiscountPercent`, 20 % at first; the platform admin can set another percent for one club on its subscription, `ClubSubscription.FirstYearDiscountPercent`, `null` = the price list, 0 = none), price guarantee. No minimum price. **The calendar year is the billing period; everything is EUR, gross: all prices include 20 % VAT** (texts say "All prices include 20 % VAT." / "Alle Preise inkl. 20 % USt.").

### Which modules a club has

- **A module is on when the club has an active `ClubModuleGrant` and the basis** (`TenantDomainEntity`: `Module`, `Source` `Purchased`/`Granted`/`Founding`/`Legacy`/`Demo`/`Trial`, `ValidFrom`, `ValidUntil?` inclusive, `Note`, `GrantedByUserId?`, `SubscriptionId?`). `GetClubAccess` / `GetActiveClubModules` read them on the club's local today; without a basis `ActiveModules` is empty. New clubs (`CreateAdminClub` and `RegisterClub`, both through `ClubCreation.Create`) get a 30-day `Trial` basis; clubs that existed before got `Legacy` grants (open end, the basis in migration `ClubBillingBasisAndReminders`); demo clubs get `Demo` grants (basis included) in `DemoSeeder`. Test clubs (`TestDataSeed`, `ApiSecurityFixture`) get a basis grant.
- **Free grants never overlap** (`ClubModuleGrants.EnsureFreeGrantFits`): a new free grant that shares a day with another free grant of the module is refused (`BillingGrantOverlapsFreeGrant`, details module + last day ISO or empty), one that overlaps a purchase too (`BillingGrantOverlapsPurchase`). Change the end instead (`ChangeClubModuleGrantEnd`, `PUT api/Admin/Billing/clubs/{clubId}/grants/{grantId}/end`, free grants only, `BillingGrantNotFree`; the day before the start revokes it, shown as "revoked on"; only the days a grant gains are checked, so revoking or shortening always fits). Purchases may still overlap older gifts. The migration trimmed older overlaps (a newer free grant starts after the older one, or is revoked when covered).
- **Locked club** (no basis): `ClubModuleFilter` answers 412 `ClubBasisNotIncluded` unless the controller/action has `[AllowWithoutBasis]` (billing, club profile GET, clubs and courts); application administrators pass (support mode). API keys stop authenticating (no Member management). `GetClubProfileResult.HasBasis` → `IClubProfileStore.HasBasis` / `IsClubLocked` (`!HasBasis && !IsSupportMode`): `ClubWithStoreLayout` shows members the "club not active" page (`ClubLocked`), club admins only reach `billing` and `profile` (courts only) with a banner. Navigation should use `IsClubLocked`.
- Backend gating: `[RequiresModule(ClubModule.X)]` on controllers or actions, checked by `ClubModuleFilter` (global MVC filter) → 412 `ClubModuleNotIncluded` with the module name as detail 0. **New endpoints of a module need the attribute.** Handlers called directly (tests, jobs) are not gated. Part of a basis endpoint that belongs to a module: `mediator.EnsureClubModule(clubId, module, ct)` (member filters, other people's booking history, email templates of a module via `ClubEmailType.Module()`), or leave the data out (badges in bookings without Statistics). API keys stop authenticating without Member management; custom permissions (grants per member, a changed role matrix) only count with it, otherwise `PermissionEvaluator` uses the default matrix (they are kept and count again with the module); staff reach other people's families only with it; jobs of a module skip clubs without it (accounting automation).
- FE gating: `IClubProfileStore.HasModule` (from `GetClubProfileResult.Modules`), `ModuleGate` around module pages, nav links hidden. When a module ends its pages are hidden; **the data stays**.
- Parts of a basis page: `ModuleNotice` (one line with a link to billing for admins). **Member management vs. basis:** the basis keeps the member list with the name search and, on the member page, the season enrollment (with sports) and bookings per week, so members can book, and **the roles** (`PATCH Members/{id}/Roles`, a club must be able to name a second admin): a role of a module can only be given while the club has one of its modules (`MemberRoleModules`: Clubhouse host → Clubhouse, Auditor → Accounting, Treasurer → Member management, Online payments or Accounting; `RoleNeedsModule`), a member keeps such a role when the module ends; the FE `RoleEditor` offers the same (`MemberAdminHelpers.CanBeGiven`). Filters, quick filters, new/lapsed counts, email export, contact, custom permissions, fees (enrollment sources, paid seasons), family, numbers and booking history are Member management.
- The platform admin grants modules and the basis for free (`api/Admin/Billing/clubs/{clubId}/grants`, `GrantClubModules`), ends grants (`EndClubModuleGrant`, ends yesterday) and changes their end. The admin club card and the club's Billing page show one row per module (basis first) with state and why; ended grants are in the collapsed History of the admin card.

### Prices (`BillingPriceList`, not a tenant entity)

- Versions with `ValidFrom` (unique), prices in cents, `ModulePrices` and `Packages` as jsonb. Edited in the admin panel (`/admin/pricing`, `api/Admin/Billing/price-lists`); a version used by a subscription or invoice can't be changed or deleted (`BillingPriceListInUse`): make a new version instead.
- `BillingCalculator`: `Select` (cheapest packages + single modules for the wanted modules), `YearPrice`, `MonthsLeft` (the current month counts), `PercentOf`. `BillingInvoiceComposer` makes the invoice lines (year, added modules, added courts, member top-up, discounts, credit).

### Subscription (`ClubSubscription`, one per club)

- Started by the club admin (`api/Clubs/{clubId}/Billing`, policy `ClubBillingManager`: signed-in Admin, **cookie only, never an API key**, not in `ControllersOpenToKeys`) or by the platform admin (start year, discount, first-year discount, credit, terms). A start in the current year is invoiced right away for the months left and the modules are on at once (purchased grants until 31 December); the invoice is payable within 14 days.
- **Courts are a limit**: `PaidCourts`. While the subscription covers the current year, `AddCourt` refuses a court above it (`BillingCourtLimitReached`); the club books more courts first (`AddClubCourts`, pro rata; also after cancelling, until the end of the year paid for). The platform admin's `AdminAddCourt` has no limit. Removed courts and modules are never credited.
- **Members are billed at the peak of the previous year**: the nightly `ClubBillingJob` (03:40 Vienna) writes `ClubUsageSnapshot`s (courts, enrolled members per club and day); the renewal in January bills the new year with that peak and adds the members of the previous year that were not paid for, counted only from `ClubSubscription.BilledFrom` (the day that year was billed from), for those months and with the first-year discount when that year was the first. A subscription that lapsed (resumed in a later year) is billed like a start: from today, for the months left, without a top-up.
- Modules added during the year are charged pro rata; a module removed for next year stays until the end of the paid year and comes back for free. Cancel = not renewed.
- `ClubBillingJob` runs every club and invoice in its own command (usage, renewal, sending pending invoices, syncing open ones, then `ProcessUnpaidClubBillingInvoice` for unpaid ones).
- The subscription buys the basis too (`GrantPurchased`): purchased basis + module grants until the paid year ends; `Legacy` and `Trial` grants of those modules end the day before.
- **Unpaid invoices pause the booked modules** (never the basis): `PauseGraceDays` (3) after the due date, an Open/Uncollectible invoice without a payment on its way (`PaymentProcessing`, a Stripe payment intent in "processing", e.g. SEPA debit) ends the purchased module grants at the due date (`PauseModules`, `ModulesPausedOn`). Paying (webhook/sync or admin mark paid) or voiding (forgiven) brings them back from that day (`ResumeModulesIfPaid`). Pending ones (not at Stripe) never pause; a module a free grant keeps running is not reported as paused. While an invoice keeps modules paused, adding modules or courts (and their preview) is refused (`BillingPausedInvoiceUnpaid`). The job also syncs Uncollectible invoices that paused modules, so a late payment resumes them. No reminders while a payment is processing.
- **Billing emails** (`IBillingNotifier`, Razor view `Emails/BillingEmail`, texts `Resources/Localization/BillingEmails.resx`, platform emails): "invoice ready" with a pay button once the invoice is Open with its page (`ReadyEmailSentAt`), reminders 3 days before, on and every 7 days after the due date (`DueReminder`, `LastReminderOn`, never after Paid/Void), and "modules paused". To the billing contact (invoice language) and the club admins, each address once.
- Club side: `GET api/Clubs/{clubId}/Billing/status` (`GetClubBillingStatus`, cookie only like the rest) feeds the My Club banner for club admins (open invoices with pay button, red when overdue/paused, trial end). The start dialog (`StartSubscriptionDialog`) shows the order summary, starts, then polls until the invoice is open and offers "Pay now"; the invoices card polls every 3 s while an invoice is pending.

### Stripe (the platform's own account)

- **A second gateway, separate from Stripe Connect**: `IStripeBillingGateway` (`Business/Billing/Stripe`) uses the platform account (`Stripe__SecretKey`) with Stripe Invoicing (`send_invoice`, 14 days, customer per club, idempotency keys per invoice). Clubs need no Stripe account. `Billing__WebhookSecret` (endpoint `api/Billing/Webhook`, events of the platform account only, connected-account events are ignored) and optional `Billing__TaxRateId`. **The tax rate must be inclusive** (prices are gross): `IStripeBillingGateway.CanSendInvoices` reads it once (cached) and refuses an exclusive or inactive rate with an error log (a refusal is checked again after 10 minutes); the invoices stay `Pending` until it is replaced, and the admin's resend answers `BillingTaxRateNotInclusive`. Without the webhook secret billing is "not configured": invoices stay `Pending` and are sent once it is.
- `ClubBillingInvoice` (`Pending` → `Open` → `Paid`/`Void`/`Uncollectible`; total 0 is paid at once): `SendClubBillingInvoice` and `SyncClubBillingInvoice` are `[OutOfBand]`. The platform admin can mark paid (bank transfer), void (gives back the credit the invoice used) and send again. Stripe calls carry fixed idempotency keys and look up the customer and invoice first, so a retry after a rollback creates nothing twice.
- Public: `api/Billing/catalog` and `api/Billing/quote` (anonymous, the `/pricing` page).
- `ClubBillingSecurityTests` attack it over HTTP (keys, members, treasurers, another club's admin, the admin side, module gating, webhook signatures).

## Play Requests (Spielersuche)

### Overview

A member asks other members to play at a given time instead of writing around in a messenger: one exact slot, one or more alternative courts (in order of preference), a play mode and a list of members who may accept. **A request blocks nothing.** When the last spot is filled, the court is booked through the normal booking rules, so a request can never do what a booking could not. Push only, no email.

### Domain (`Bookennis.Domain/PlayRequests`)

- `PlayRequest` (`TenantDomainEntity`, aggregate root): `RequesterMemberId`, `PlayModeId`, `StartsAt`/`EndsAt`, `TimeZoneInfoId` (the club's, the client's value is ignored), `CourtIds` (`integer[]`, first free court is booked), `PlayersNeeded` (all players including the requester: the play mode's `FixedPlayerCount`, else the requested 2-8), `Comment?`, `ExpiresAt` (the start at the latest, or an earlier time the requester chose), `Status` (`Open`, `Filled`, `Cancelled`; **expired is not stored**, an open request past `ExpiresAt` is shown as `Expired` and can't be answered), `BookingId?` (set null when the booking is deleted). Transitions are methods with `PlayRequest.ErrorCode`: `Create` (validates window, expiry, player count, enough invitees), `Accept` (returns `true` when it took the last spot), `Decline` (also takes back a yes while open), `MarkFilled`, `Cancel` (requester only).
- `PlayRequestInvitee`: `MemberId`, `Status` (`Invited`, `Accepted`, `Declined`), `RespondedAt`. Unique per request and member.
- `PlayerGroup` + `PlayerGroupMember` (`TenantDomainEntity`): the **personal** reusable list of one member in one club (max 20 groups, 30 players, the owner is never in it). A request starts from a group and the requester changes the invitees for that request without touching the group.

### Rules (`Business/PlayRequests`)

- **Booking**: `AcceptPlayRequest` takes `LockCourts` first (two people who accept the last two spots at once must see each other), then loads the request, checks the acceptor (play mode `AllowedRoles`, `ActiveMembership.IsActive`), `Accept`s, and **when the request is full** builds the context with `BookingContextBuilder.Load` for the requester plus all acceptors and books the first free court through `IBookingDomainService.BookCourt` (`PlayRequestBooking.BookFirstFreeCourt`). Only `CourtOccupied`/`CourtBlocked`/`CourtInactive` make it try the next court, every other broken rule (quota, enrollment, opening hours, ...) is returned as it is. Everything runs in one transaction: if the booking fails nothing is saved and the request stays open as it was. Doubles are booked when the last spot is filled, never earlier (`FixedPlayerCount` is enforced by the booking rules).
- `CreatePlayRequest` does a dry check that the **requester** could book the slot on one of the courts (same call, the requester repeated up to the player count, `validateAsIfFull`), so no request is made that is doomed from the start. Requester and invitees must be **active members** (`ActiveMembership.ActiveMemberIds`, the bulk version of the one rule), invitees are never guests or other clubs' members.
- **Visibility - the privacy rule**: only the requester and the invitees ever see a request (`GetPlayRequests`, policy `TakesPartInPlayRequest`). The requester sees all invitees and their answers. An invitee only sees open requests, filled ones they play in, and only the **names of those who accepted** (not who else was asked, not who declined). Cancelled requests disappear for invitees. Admins are no exception. Names only, never email.
- Notifications (`IPlayRequestPushNotifier`, push only, `NotificationType.PlayRequest`, no email counterpart and no email switch in the FE): request created -> invitees; somebody accepted but spots are missing -> requester; cancelled -> invitees who have not declined. When the court is booked the players get the normal `BookingAdded` push. Open requests are listed in the app, so members without push still see them.

### API (`PlayRequestsController`, `PlayerGroupsController`, `api/Clubs/{clubId}/PlayRequests|PlayerGroups`)

- **Cookie only, never an API key** and not in `ControllersOpenToKeys`. Policy `PlayRequestMember` (any member who is also an active member) for everything, plus the resource policy `TakesPartInPlayRequest` (`PlayRequestAuthorizationModel`, requester or invitee of a request of this club) for `accept`, `decline` and `DELETE {id}`: everybody else gets 403 whether the request exists or not.
- `GET` (own and asked-for requests), `GET candidates` (active members, names only), `POST` (create), `POST {id}/accept` (`PlayRequestAcceptResult`: `IsFilled`, `BookingId`), `POST {id}/decline`, `DELETE {id}` (cancel). Groups: `GET`, `POST`, `PUT {id}`, `DELETE {id}` - somebody else's group is a 404.
- `PlayRequestSecurityTests` attack it over HTTP (keys, not active members even when asked, members who were not asked, other clubs, groups of others, what an invitee learns); `ApiSecurityFixture` seeds a request and a group per club.

### Not built yet

Several alternative date-times in one request (only alternative courts), a time range ("any time 18-21") where the system picks the slot, asking for substitutes after a decline, reminders before the start.

## Teams (Mannschaften), team practice and matches

### Overview

A club puts the members of a season into teams (men, women, youth). A member can be in several teams; a team has **at most one captain**, and the captaincy is not a role that lingers: it ends when the captain leaves or is moved out of the team or the team is deleted, and a new captain is picked on purpose (copying a season keeps the captain). The sports director gives a team practice time (periods inside the season with hours per week); the captain books practice within it, members say "I'm in".

### Domain (`Bookennis.Domain/Teams`)

- `Team` (`TenantDomainEntity`, aggregate root, per `SeasonId`): `Name` (unique per season ignoring case: `TeamGuard.EnsureNameFree`, `TeamNameTaken`), `IsYouth`, `Sport`, `SortOrder`, `CaptainMemberId?`, `Members` (`TeamMember`), `PracticeWindows` (`TeamPracticeWindow`: `From`/`To` dates inside the season, `MinutesPerWeek`, `PlayModeId`, `CourtIds` (empty = every court), `ExcludePrimeTime`). Methods with `Team.ErrorCode`: `AddMembers`, `RemoveMember` (clears the captain), `SetCaptain` (must be a member), `SetPracticeWindows`, `EnsurePracticeAllowed` (window, court, prime time, weekly budget), `CopyTo` (the enrolled members, the captain if still in, the practice windows shifted into the new season). Youth and other teams are copied as two groups (`CopyTeams` skips a group the target season already has), so the youth sports director can copy first.
- `Booking.TeamId?` marks a team practice (`MarkAsTeamPractice`); `JoinPractice`/`LeavePractice` are the "I'm in / out". A practice is a normal booking of the window's play mode, so occupancy, opening hours and blockings apply.

### Rules (`Business/Teams`)

- **Who manages**: permission `TeamsManage` (default SportsDirector, all teams) and `YouthTeamsManage` (default YouthSportsDirector, **only youth teams**: `TeamRights`). Admin can always. Members of a team must be enrolled in the team's season.
- **Who books practice** (`BookTeamPractice`): the captain and the team managers, for the team's members (`BookingContextBuilder.Load(userMayBookForPlayers: true)`); outsiders only when the captain adds them as players. `LockCourts` first, then every date is checked against the windows and the minutes already booked in that week (club week, local time, converted to UTC for the query). Weekly series book what fits and return `Skipped` dates (and courts) with the error; `DryRun` checks without saving.
- **Several courts at once**: one request books `CourtIds` at the same time, one booking per court. **The weekly budget counts court hours** (two courts for an hour = 2 h), the same court twice is refused (`TeamPracticeOverlaps`, also with a play mode that may overbook). A **practice** is the team's bookings with exactly the same interval (`TeamPracticeRules.LoadPracticeCourts`): "I'm in", attendance and cancelling act on all its courts, and **a player is on one court of a practice only** (`Join` picks the court with the fewest players, the players from the start go on the first court), so the statistics, which add up the bookings a player is in, count the practice once. `GetMyTeams` returns one `TeamPracticeDto` per practice with its `Courts`; `DeleteTeam` cancels per practice. Each booking gets its own `DateTimeOffsetInterval` instance (an EF owned value can't be shared). Push to the team (`ITeamPracticePushNotifier`, `NotificationType.TeamPractice`).
- **Quotas**: booking practice sets `BookingDomainService.Context.IsTeamPractice`, which skips the limits of the players (per week, per day, same time, per season) and a fixed player count; court, opening hours and blockings still apply. The quota queries of `BookingContextBuilder` ignore bookings with a `TeamId`, so practice never uses up a member's quota.
- **Changing practice**: only through the teams endpoints. `BookingEditRules.EnsureMayEdit` refuses team practices (`TeamPracticeCannotBeEdited`, also for admins), so window, court, prime time and budget can't be bypassed; practice is cancelled and booked again. Players don't own a practice (`AuthorizationModelService.GetPlayerIds` excludes team bookings), so they can't delete it; the club admin can. `DeleteSeason` refuses a season whose teams have upcoming practices (`SeasonHasTeamPractices`).
- **Counting flags of a play mode** (the old single "counts as match" flag is split): `PlayMode.CountsInStatistics` (member and club statistics, Wrapped) and `PlayMode.CountsForRanking` (leaderboard, badges; implies statistics). A new play mode without the flags takes them from `IsChargingBookingSubscription` (as before the split); an update without them keeps them. Practice should use a play mode that counts in statistics but not for the ranking; the practice dialog warns when it doesn't count in statistics.

### API (`TeamsController`, `api/Clubs/{clubId}/Teams`)

- **Cookie only, never an API key.** Base policy `TeamMember` (active member). `TeamManager` for the board (`GET`), `POST`, `copy`, `order`; resource policy `ManagesTeam` for `PUT|DELETE {teamId}`, `members`, `move`, `captain`, `practice-windows`; `BooksTeamPractice` for `practices` (book, cancel, attendance `PUT .../players`). `GET mine`, `GET {teamId}/practice`, `POST|DELETE .../players/{memberId}` (in/out, own member or own child only).
- Deleting a team with upcoming practices or matches needs a confirmation (`TeamHasUpcomingPractices`, details `[practices, matches]`) and cancels them (`DeleteTeamResult.PracticesCancelled`, `MatchesCancelled`).
- Tests: `TeamTests`, `TeamMatchTests` (domain), `TeamHandlerTests`, `TeamPracticeHandlerTests`, `TeamMatchHandlerTests`, `TeamSecurityTests` (keys, non-managers, players, not active, other clubs).

### Matches (Meisterschaftsspiele)

The sports directors plan the championship matches of their teams; a home match books courts for the team, the captain forms the lineup and frees the courts when the team is done, the members say whether they can play, and every member sees the week's matches of the club (what used to be a PDF or Excel sheet). No import (nuLiga etc.).

- `TeamMatch` (`Bookennis.Domain/Teams`, `TenantDomainEntity`, cascades with the team): `TeamId`, `Opponent` (≤ 100), `IsHome`, `StartsAt`, `EndsAt?` (required for home matches: the courts are booked until then; optional away), `CourtIds` (home only, ≤ 20), `PlayModeId?` (home only, the play mode the courts are booked with), `LineupSize` (1–20), `Round` (≤ 60), `Location` (≤ 150, away only), `Comment` (≤ 500), `Availabilities` (`TeamMatchAvailability`: `MemberId`, `TeamMatchAnswer` Yes/No/Maybe, `AnsweredAt`), `Lineup` (`TeamMatchLineupEntry`: `MemberId`, `Position`, `IsSubstitute`), `LineupPublishedAt?`, `AvailabilityReminderSentAt?`. Must lie on one local day inside the team's season. `Update` moves players beyond a smaller `LineupSize` to the substitutes. Answers close at the start; `EndEarly` only while running and never later.
- **Bookings**: a home match books one booking per court with `Booking.TeamId` **and** `Booking.TeamMatchId` (`MarkAsTeamMatch`); `IsTeamPractice` is `TeamId != null && TeamMatchId == null`, so practice queries, the practice budget and `GetMyTeams` practices **must filter `TeamMatchId == null`**. `BookingDomainService.Context.IsTeamMatch` skips the player limits like practice and **may overbook any play mode**: `SaveTeamMatch` (`DryRun`) lists the bookings on those courts in that time (`BookingsToRemove`) and court errors (opening hours, blockings, inactive courts: `CourtErrors`); the real save needs exactly those ids in `ConfirmedBookingIdsToRemove` (else `TeamMatchHasConflictingBookings`), then `DeleteIntersectingBookings` deletes them and tells their players. A change of time, courts, play mode or home/away removes the match's bookings and books again (refused once started: `TeamMatchStarted`); a change of texts keeps them and sends no push. Away matches book nothing. Match bookings can't be edited or deleted by players or through the booking endpoints (team bookings, see practice); the planner treats them as not editable.
- **Who**: plan, change, cancel (`SaveTeamMatch`, `CancelTeamMatch`, `GetTeamMatches`, `GetTeamMatchSetup`): the team managers (`TeamRights`). Lead (`GetTeamMatchLineup`, `SetTeamMatchLineup`, `EndTeamMatchEarly`): the captain and the managers (`TeamRights.MayBookPractice`). Answer (`AnswerTeamMatch`): a member of the team for themself or a parent for a child in the team (`TeamMatchNotInTeam`).
- **Lineup**: players in order (number 1 = top position) and up to 10 substitutes; new players must be active members (`TeamMatchPlayerNotActive`), so another member can step in; editable until 7 days after the start (`TeamMatchLineupClosed`). Players are placed round-robin on the courts by court sort order and become the players of the bookings (`Booking.SetMatchPlayers`). A draft is only visible to leaders; `Publish` sets `LineupPublishedAt` and pushes to the team.
- **We're done** (`EndTeamMatchEarly`): the selected courts (empty = all) end at the next half hour in club time (`TeamMatchPlayRules.NextSlot`, `Booking.EndMatchEarly`), `EndsAt` follows the latest booking.
- **Overview** (`GetClubTeamMatches`, at most 31 days): `TeamMatchesController` `GET api/Clubs/{clubId}/TeamMatches?from=&to=` with policy `TeamMatchViewer` (cookie, any member of the club, **no API key, not only active members**); members who are not active get the matches without names (no lineup). FE page `/clubs/{id}/matches` (week, print, copy as text), in the menu when `GetClubProfileResult.HasTeams` (teams in the active season).
- **Push** (`ITeamMatchPushNotifier`, `NotificationType.TeamMatch`, push only, to the team incl. parents via `PushRecipients.ForMembers`): planned, changed (bookings changed), cancelled, lineup published (team ∪ lineup), and a reminder 5 days ahead to members without an answer (`SendTeamMatchReminders`, recurring job `team-match-reminders` every 15 min, advisory lock, once per match, not for matches created inside the 5 days).
- API in `TeamsController`: `GET match-setup?date=` (`TeamManager`), `GET|POST {teamId}/matches`, `PUT|DELETE {teamId}/matches/{matchId}` (`ManagesTeam`), `PUT .../answers/{memberId}` (base policy), `GET|PUT .../lineup`, `POST .../end` (`BooksTeamPractice`). FE: `TeamMatchDialog` (planner "Plan team match" on a one-day selection, Teams page menu "Matches", debounced dry run), `TeamMatchCard` (My teams), `TeamMatchLineupDialog`, `TeamMatchEndDialog`, `TeamMatchesOverview`.

### FE

`/clubs/{id}/teams` (managers): season select, member pool with filters (gender, age group, without team) and ticks, drag and drop (drag adds, Ctrl+drag copies between teams, a plain drag moves, dropping on the pool removes; the pool is hidden below 960px, the cards then use "Add players"). `/clubs/{id}/my-teams`: practice budget of the week, book practice, in/out, attendance. Booking detail and calendar show the team.

## Member Data & Privacy

- **What a member gets to know about somebody else is name and picture, nothing more.** `GET Members/{memberId}/profile` (`GetMemberProfile`, `MemberProfileResult`, policy `Member`) returns exactly that, for members of the club and for players of a club it shares its players with (both `IsAtpClub`). Never add email, birthday, gender, roles or seasons to it.
- The full record `GET Members/{memberId}` (`GetMember`, `MembersDetailResult`: email, birthday, roles, seasons, ...) is only for the member themself and for `ClubMemberViewer` (Maintainer, Admin); the controller checks that and answers everybody else with 403. It only returns members of the own club, also for viewers: a partner club never gets the full record.
- In the FE, show another player with `IMembersStore.GetMemberProfile` (`TrophyCaseView` does). `IMembersStore.LoadMember` / `MemberDetail` is for the signed-in member and the member administration only; calling it for somebody else as a normal member ends on the access-denied page.
- New endpoints that return members to normal members follow the same rule; `MemberPrivacySecurityTests` checks it over HTTP.
- **Profile pictures** (`GET Profile/picture/{userId}`, `GetProfilePicture`) are only returned to the user, to application administrators and to users who share a club with them (or are both in ATP clubs); everybody else gets 404. The trophy case (`GetTrophyCase`) only shows members of the current club or of a sharing ATP club, like `GetMemberProfile`.
- **Uploaded images** are decoded with `UploadedImage.Decode`, which reads the size from the header first and refuses more than 50 megapixels (a small PNG can declare an image that needs gigabytes). Never call `SKBitmap.Decode` on uploaded data directly.

### Families

- **A family belongs to its members.** `FamiliesController` authorizes every action on a family with the resource `FamilyAuthorizationModel(FamilyId)`: `AuthorizationPolicies.FamilyMember` to read it (parents and children), `AuthorizationPolicies.FamilyParent` to change or delete it (parents only; a member may also take themself out). Admins and treasurers of the club pass both (`FamilyAuthorizationHandler`): a treasurer puts the family together when the fee of a couple or family is recorded. Never add a family endpoint without one of them.
- Why it matters: a family holds the birthdays of children, and whoever is a parent of a family may book for its children, so joining a family is a way to gain rights.
- **Who may book for players** (`BookingContextBuilder`, all booking create/edit handlers, and `BookRecurringCourt`): at least one player must be the user themself or a child of a family the user is a parent of, otherwise `UserNotAllowedToBook`. Being in some other family gives no rights; `BookingFamilyRightsTests` and `FamilySecurityTests.Parent_CanOnlyBookForTheOwnChildren` check it.
- **Staff may book for any member without playing** (`BookingRights.MayBookForAnyMember`, the one rule for both places above): members of the club with the role Admin, SportsDirector, YouthSportsDirector or Trainer (not Maintainer, not Treasurer), and application administrators **without a member** of the club (support mode; an administrator who is a member acts with the roles of the member). Then every local player counts as allowed and the staff member does not have to be one of the players. Nothing else changes: the play mode's `AllowedRoles` (`PlayModeAuthorizationHandler`, `CanBookPlayModeRequirement` in the controller, 403 otherwise), enrollment, quotas, fixed player count, overbooking, blockings and the club boundary (the tenant filter) still apply to the players. Not limited to youth members or to the players a trainer trains (no such link in the data model). The staff member is named as the one who booked in the notification and gets none of their own, because only the players are notified (`BookingEmailNotifier`, `Except(actor)`). FE: `PlannerHelpers.MayBookForAnyMember` (a convenience only, the server decides) switches `BookCourt` and `BookSelectionDialog` to a free player selection (the booker is only the default and can be removed). `FamilySecurityTests.Staff_CanBookForAnyMemberOfTheOwnClubOnly` checks it over HTTP.
- `POST Families` (`CreateFamily`) is only allowed when the caller is one of the parents of the new family (admins and treasurers may found any). `GET Families` (all families of the club) is for `ClubMemberViewer`; the app itself only loads the own family by id.
- `GetAvailableFamilyMembers` stays open to every club member: it only returns names of members without a family, to pick a partner or children from. A member can add any of them to the own family without their consent - that is how the feature works today.
- **The account of a new child belongs to a parent**, never to the admin or treasurer who typed it in: `FamilyCreateUpdateHelper.GetOwnerOfNewChildren` takes the caller when they are a parent of the family, otherwise the first parent. Whoever owns the account books for the child.
- FE: `Components/Family/Family.razor` is the one editor for a family: on *My club* (the own family), on the member page of the admins and inside `RecordPaymentDialog` and `ApproveOrderDialog` of the treasurers (`ManagedByClub="true"`, `Embedded` without the card; both use `CoveredMembers.razor`, the chips for who a couple or family plan covers with the family editor below). It only shows the add, edit and remove buttons to parents or with `ManagedByClub` (`CanManage`), because the API refuses everybody else and a 403 sends the user to the access-denied page. `OnChanged` tells the page to load what depends on the family. Members are picked with `MemberPickList` (search field + list, one or several), not with a `MudSelect`.
- `FamilySecurityTests` checks all of this over HTTP with two families in the same club.

### Member import (`Business/Members/Import`, `Bookennis.Domain/Members/Import`)

- **Admins of a club with Member management only, never an API key**: `MemberImportController` (`api/Clubs/{clubId}/MemberImport`) has `[RequiresModule(ClubModule.MemberManagement)]` and the policy `MemberImporter` (Cookie scheme, Admin, `!IsClubApiKey()`). It is not in `ControllersOpenToKeys`; `MemberImportSecurityTests` checks it over HTTP.
- Flow: `ReadMemberImportFile` (xlsx via ClosedXML, csv/txt/tsv via `BankStatementReader.Csv`, at most 5 MB and `MemberImportPlanner.MaxRows` rows) returns the cells; the FE wizard (`Pages/ClubShell/Members/MemberImport.razor`, columns guessed by `MemberImportColumns`) maps them to `MemberImportRowModel`s; `PreviewMemberImport` and `ImportMembers` both plan with `MemberImportPlanner` (pure, in the domain, `MemberImportPlannerTests`), so the import does exactly what the preview showed. One-time import: new people are added, members of the club are matched (adults by email, children by name + birthday) and left untouched, nothing is updated or removed.
- Rules: under 18 is a child (own row, own account without login owned by the parent, in the parent's family; the parent comes from `ParentRowNumber`, the parent email column or the child's own email). Adults need a valid email of their own; a second adult with the same email is skipped (`EmailUsedByOtherRow`). Every skipped row says why (`MemberImportIssue`).
- **Never reveal that an email has an account.** A row whose email belongs to an account that is no member of the club is shown as `New`, with nothing from the account. The import does not add that person: it stores a `ClubJoinInvitation` and the invitation email (`ClubEmailType.ClubJoinInvitation`) links to `/join-club/{clubId}`, where the person joins after signing in (`BecomeClubMember` removes the invitation). Their children wait until the parent joined (`ChildrenLater`; importing the file again adds them).
- New adults get an account without password (`NormalizedEmail`/`UserName` through `ILookupNormalizer`, role User). The admin invites them separately (`SendMemberInvitations`, at most once per `MemberInvitations.ResendAfter`, `ClubMember.InvitedAt`): the email `MemberInvitation` carries a link to `/account/accept-invitation` with a token of `InvitationTokenProvider` (14 days, made in the out-of-band job, bound to the security stamp, so it works once). `AcceptInvitation` sets the password, confirms the email and records the privacy consent; it only works for accounts without a password. "Forgot password" works for them as well.
- Enrolling imported members in the active season is optional and uses `MemberSeason.Imported`, which sends no welcome email and charges nothing.

## Recurring Bookings

### Overview

Recurring bookings allow members to reserve a court on a repeating weekly schedule. A recurring booking creates a `RecurringBookingSeries` entity that acts as the template, and individual `Booking` entities for each occurrence.

### Domain Model

- `RecurringBookingSeries` stores the series template: `ClubId`, `CourtId`, `PlayModeId`, `DayOfWeek`, `StartTime`, `EndTime`, `TimeZoneInfoId`, `RecurrenceIntervalWeeks`, `StartDate`, `EndDate`, `Comment`, and `SeriesPlayers`.
- Each individual `Booking` has a nullable `RecurringBookingSeriesId` FK linking it to its series.
- `Booking.IsExcludedFromSeries` marks bookings that were individually edited and should not be touched by series-wide operations.

### Creating a Recurring Booking (`BookRecurringCourt`)

- Requires: `CourtId`, `Interval` (first occurrence), `PlayModeId`, `Players`, `RecurrenceIntervalWeeks` (≥ 1). `TimeZoneInfoId` of the model is ignored (kept for old clients).
- Optional `EndDate`; defaults to the active season's end date (capped to season end).
- The `PlayMode.AllowRecurring` flag must be `true`.
- Only the **first occurrence** is fully validated via `BookingDomainService.BookCourt` (participants, opening hours, prime time, conflicts, season enrollment, etc.).
- Subsequent occurrences only check for court conflicts (unless `PlayMode.CanOverbook` is true). Conflicting occurrences are **skipped**, not rejected.
- All players must be enrolled in the current active season (`MemberSeasons`).
- Only enrolled `ClubMember`s create recurring bookings.

### Editing a Recurring Booking (`EditRecurringBooking`)

- Uses `RecurringEditScope` enum:
    - **`Single`**: Edits only the selected occurrence. The booking is validated via `BookingDomainService.EditBooking`, then marked as `ExcludeFromSeries()` so future series edits don't overwrite it.
    - **`ThisAndFollowing`**: Deletes all non-excluded future bookings from the edit date onward, updates the series template (`Update()`), and regenerates future occurrences. Individually edited (excluded) bookings on those dates are preserved/skipped.
- When regenerating, court conflicts are checked per occurrence (skipped if conflicting, unless `CanOverbook`).

### Deleting a Recurring Booking (`DeleteRecurringBooking`)

- Uses `RecurringDeleteScope` enum:
    - **`Single`**: Removes only the selected booking.
    - **`ThisAndFollowing`**: Removes the selected booking and all future bookings in the same series. If no bookings remain, the `RecurringBookingSeries` entity is also deleted. Otherwise, the series `EndDate` is updated to the day before the deleted booking.
- The club's `BookingGracePeriodInMinutes` is respected — cannot delete bookings that have already started (minus grace period).

### Key Considerations

- **Time zones**: All date/time calculations (local dates, day of week, DST) use the club's time zone (`Club.TimeZoneId`), never the browser's; series and occurrences store it as `TimeZoneInfoId`. Older rows may hold a browser zone: read times in the club's zone, not the stored one.
- **Season boundary**: Series end date is always capped to the active season's end. No occurrences are created beyond the season.
- **Conflict handling**: Non-first occurrences that conflict with existing bookings are silently skipped (not an error).
- **Excluded bookings**: When doing series-wide edits, bookings with `IsExcludedFromSeries == true` are never deleted or regenerated — they represent user-customized single occurrences.
- **Authorization**: Same as regular bookings — resource-based authorization. Creating a series uses the same "who may book for players" rule (the user plays themself, is a parent of a child who plays, or is staff, see Families). Editing or deleting needs the booking policy (own booking, a child's booking, or an elevated role).
- Recurring bookings are restricted to `ClubMember` participants enrolled in the active season.

## Clubs outside Europe (time zone, country, currency)

- **Foundation**: `Club.TimeZoneId` (IANA, default Europe/Vienna), `Club.Country` (`UnitedStates` too), `Club.Currency` ("eur"/"usd"/"chf"), set by application administrators (`Club.SetRegion`). `ClubTimeZone` (`Today`, `StartOfDay`, `At`, `ToLocal`), `RegionalCulture` (shared: reader's language + club's country + currency; US: 12-hour clock, M/d/yyyy, weeks from Sunday, "$12.50"; Europe: HH:mm, dd.MM.yyyy, Monday; English amounts always "€12.50").
- **Read the region once per request**: `context.GetClubRegion(clubId)` / `GetTenantRegion()` / `GetClubRegions(ids)` (cached per `AppDbContext`) → `ClubRegion` (`TimeZone`, `Today()`, `StartOfDay`, `LocalDate`, `ToLocalOffset`, `StartOfWeek`, `WeekDays`, `Culture(language)`, `InCulture(...)` for push). `ClubRegion.Of(club)` when the club is loaded anyway.
- **"Today" is the club's local day**, never `DateOnly.FromDateTime(DateTime.UtcNow)` (active season, children's age, announcements, memberships, wrapped, admin pages). Compute it before an EF query and pass it in; season windows of bookings are `StartOfDay(From)`..`StartOfDay(To + 1)` (UTC `DateTimeOffset`s for Npgsql). Multi-club pages decide per club in memory (`ClubsWithActiveSeason`).
- **The server decides the time zone**: bookings, series, court blockings, play requests and court sales use the club's; the `TimeZoneInfoId`/`TimeZoneId` of the models is ignored (kept for old clients). `BookingDomainService.Context.TimeZone` and `FormatTime` are set by every builder (`BookingContextBuilder`, `BookRecurringCourt`).
- **Texts in a club context** (emails, push, Excel exports, Stripe product names, error details with times) use `language.ToCultureInfo(region)` / `region.Culture(...)`, never `de-AT`/`en-AT` or "HH:mm"/"dd.MM.yyyy"/"€". `ToCultureInfo()` without a club stays for account emails and request localization. Amounts: `MembershipTexts.Amount(cents, culture, currency)`.
- **Currency**: new plans, price rules, clubhouse items and tabs get the club's currency; existing rows keep theirs. DTOs carry the currency.
- **Stripe**: `ConnectPaymentAccount.AccountCountry`: a US club gets a "US" account (card payments + transfers), European accounts card + SEPA debit as before.
- Statistics, wrapped, badges and leaderboard count days and weeks in the club's time zone with its first day of the week. Tests: `ClubRegionTests` (a New York club next to the Austrian one), `BookingDomainServiceTimeZoneTests`.

## Sports

### Overview

A club can have courts of more than one sport (`Court.Sport`: `Tennis` = 0, `Padel` = 1, `Squash` = 2, `Badminton` = 3, `Pickleball` = 4, `TableTennis` = 5, `Billiards` = 6; enum in `Bookennis.Domain.Courts`, copy in `Bookennis.Shared.Controller.Shared`, same values, stored as numbers, never change them). Clubs that charge separately sell memberships per sport: some members play tennis only, some padel only, some both. **A club whose courts all have one sport sees no change**: the FE shows sport controls only when the courts have more than one sport.

### Rules

- **Lists of sports where empty means every sport**: `MemberSeason.Sports` (what an enrollment books for free) and `MembershipPlan.Sports` (what an order enrolls for). Helpers in `Sports` (`Covers`, `Overlap`, `Union`, `Normalize`). Every enrollment and plan made before sports existed is for every sport.
- **Booking**: `BookingDomainService` rejects a player who is enrolled, but not for the sport of the court, with `PlayerNotEnrolledForSport` (details: name, sport). `PlayerContext.EnrolledSports` is filled by `BookingContextBuilder` and `BookRecurringCourt`. Bought slots (`IsPurchase`) and players of sharing (ATP) clubs are not checked. Staff stay active members for every sport (they see names, leaderboards, ...), but as players they need an enrollment for the sport like everybody else.
- **One membership per sport and season**: an order keeps a snapshot of its plan's sports (`MembershipOrder.Sports`, like name and amount: editing a plan never changes existing orders, except that narrowing a plan for every sport narrows its orders for every sport too, see `UpdateMembershipPlan`: a club that adds padel turns its plan into a tennis plan, and its members can then buy padel). An order conflicts with another active order of the member only when their sports overlap (`MembershipPerson.HasMembershipFor`, used by eligibility, `RecordMembershipPayment`, `MarkMembershipOrderPaid`/`SetMembers`, `StartMembershipCheckout`). `IMembershipFulfillment.Complete` adds the order's sports to an existing enrollment (`Sports.Union`, also to one made by hand) instead of skipping it, and records per member what it really added (`MembershipOrderMember.AddedSports`, spelled out, never "empty = every sport"). `Revoke` takes back exactly those sports, minus the ones another paid or processing order of the member pays for, from any enrollment, so a sport added by hand stays and a failed SEPA debit can't leave a paid-for sport on a hand-made enrollment; an enrollment the revoked order made goes when no other order pays for it (otherwise `MembershipOrderId` moves to the first other one). An order never fulfilled has no `AddedSports` and changes nothing; orders fulfilled before the column existed fall back to their sports for the enrollment they made. An enrolled parent's `EnrolledSports` in the booking options include the sports of the enrolled children (a tennis parent books padel for a padel child; the dialog starts with the child). The member's page offers plans as long as one is eligible (a tennis member orders padel).
- **By hand**: `UpdateMemberBookingOptions(..., SeasonSports)` sets the sports per season; a season without an entry keeps its sports, a new one is for every sport. `MembersDetailResult.SeasonEnrollments[].Sports` shows them. The admin-panel handler `AdminUpdateClubMember` does not touch sports.
- **Court sales**: a member enrolled for tennis buys padel time (and the other way round). `StartCourtPurchase` refuses `AlreadyEnrolled` only when the enrollment covers the sport of the court; `GetCourtSaleOptions` says `AlreadyEnrolled` only when it covers every sport of the club (`ActiveMembership.ClubSports`).
- **Play requests**: all courts of a request must be of one sport (`PlayRequestCourtsOfDifferentSports`); members enrolled for other sports only can't be asked or accept (`PlayRequestMemberNotEnrolledForSport`, details: names, sport; `PlayRequestBooking.EnrolledForOtherSports`). `GET PlayRequests/candidates?sport=` leaves them out.
- **What the FE gets**: `CourtResult.Sport`, `GetBookingOptionsResult.EnrolledSports` (a court of another sport is treated like for a member who is not enrolled: bought), `PlayerResult.Sports` (pickers only offer players who can play on the court), `MembershipPlanDto.Sports`.
- **"Every sport" is every sport there is**, also ones added later: pickers offer the club's sports (`SportExtensions.ClubSports`), and ticking all of them saves the empty list (`Normalize(sports, offered)`). Migration `AddClubMainSport` turned lists that spelled out tennis and padel (every sport until then) into empty lists, and `AddedSports` into every sport.
- Tests: `BookingDomainServiceSportTests`, `MembershipSportsTests`, `CourtSaleSportTests`, `PlayRequestSportTests`, `CourtSportTests`, `MainSportTests`, `CourtTermTextsTests`.

### Main sport, words and icons

Clubnetz books courts and tables of racket and cue sports, not anything: a new sport joins the enum only if members book a fixed court or table for a time slot. Clubs don't name things or upload icons themselves; everything follows from the sport.

- `Club.MainSport` (application admins set it when they create a club and in the club detail, club admins in the courts card of the club settings, `UpdateClubInformation(MainSport)`; `null` keeps it). New clubs get the play modes of the sport (`SportDefaults.PlayModes`: Einzel/Doppel, Padel, Pool/Snooker, in English for clubs in the United States). New courts without a sport are for the main sport and indoors when the sport is played indoors (`IsIndoorSport`: everything but tennis, padel, pickleball).
- **Words**: courts or tables (`SportFacts.Term`: tables for table tennis and billiards). A text that names the courts has a variant `Key@Table` in English and German next to `Key`; `ClubTermStringLocalizerFactory` (FE, registered in `Program.cs`) and `TermTexts` / `NotificationTexts.Get(culture, term, key)` (BE, the term comes with `ClubRegion.Term`) read it first for clubs of a table sport. Default club email templates do the same with `{Type}.{Language}.Table.md` next to the template (`ClubEmailDefaultTemplates.Get(type, language, term)`); hard-coded texts like the accounting entries pick their word with `ClubRegion.TermOf(MainSport)`. Write whole sentences per term, never put a word into a sentence ("auf Platz 3", "an Tisch 3"). `CourtTermTextsTests` fails for a new text or email template that says court/Platz without a variant: add one, or add the key to its list when "Platz" means a rank or a place at an event. Code names (`Court`, `CourtSales`, routes) stay as they are.
- **Icons and emojis**: `SportExtensions.Icon` / `ClubIcon` (own SVGs in `SportIcons` for every sport but tennis), `Emoji()`, and `ClubSport.MainSport.Emoji()` where the app showed 🎾. `ClubSport` (FE) holds the open club's main sport, set by `ClubWithStoreLayout` before a club page renders and reset by the layouts outside a club (the club profile also loads on admin pages); switching the main sport reloads the page. Hero backgrounds: court lines or a table (`*-hero__court--<sport>`), balls in the colour of the sport (`sport-<sport>` classes in `app.css`, `--sport-ball`), the mini courts of the courts card in the colours of the sport.
- Pages outside a club (login, account, admin) use the neutral or tennis look; the brand mark next to "Clubnetz" stays.

## Permissions (roles & resource grants)

- **The club admin decides what a role may do.** `Bookennis.Domain/Permissions`: `Permission` (enum, stored as text; `Bookennis.Shared.Controller.Permissions.Permission` mirrors it, `PermissionTests` checks that), `PermissionCatalog` (area, money flag, the resource type a permission can be limited to, and the **defaults = what the policies had before**), `RolePermission` (one cell of the matrix per club) and `PermissionGrant` (a single member, optional resource, `Allow`/`Deny`).
- **`Club.HasCustomPermissions = false` means defaults.** A club that never changed anything uses `PermissionCatalog.DefaultMatrix()` (no rows); the first change sets the flag and stores the whole matrix (`RolePermissionStorage.Replace`), from then on the rows are the matrix even when none are left (a matrix emptied on purpose stays empty); "reset all" deletes the rows and clears the flag. Grants for a court or play mode are removed with it (`PermissionGrantCleanup`). The matrix is read on every check (no cross-request cache), so a change works at once on every server. A permission added to the catalogue later has no row in a club with a stored matrix: give it to the roles by migration.
- **One decision point**: `PermissionEvaluator.Has` (Admin role always yes; a deny grant wins; a grant for the resource or a general grant allows; otherwise the matrix). Without a resource it means "may do it at all": a grant limited to one resource lets the member through the policy, and the code that touches the resource checks again with `ResourcePermissionService` (court blockings: every court of the request and of the blocking; `BookingRights.MayBookForAnyMember` per play mode). Admin is locked, `Admin` and `Guest` are not in `PermissionCatalog.EditableRoles`; an admin can't be given or denied grants.
- **Policies keep their names**: `PermissionRequirement(Permission)` + `PermissionAuthorizationHandler` replaced the role lists of `ClubTreasurer`, `OneTimeBadgeManager`, `ClubEventManager`, `ClubAnnouncementManager`, `CourtBlockingManager`, `ClubMemberViewer`, `ClubStatisticsViewer`, `CourtSalesManager`, `ClubhouseHost`, `AccountingReader/Manager/Auditor`; the family, membership order and court purchase handlers use `PaymentsManage` / `CourtSalesManage`. **Cookie-only stays cookie-only** whatever the matrix says (the policies' authentication scheme did not change). Still role based on purpose: `ClubAdministrator`, `ClubApiKeyManager`, `ClubPaymentAccountManager` (Admin only), `ActiveMembership.StaffRoles` (who is an active member), `BookingEditRules`/`CanEditBooking` (moving any booking) and who gets the emails of treasurers, hosts and admins. **Never add a new role list: add a permission.**
- **API** `PermissionsController` (`api/Clubs/{clubId}/Permissions`, policy `PermissionManager` = signed-in admin, never an API key): `GET|DELETE roles`, `PUT|DELETE roles/{role}`, `GET|POST grants`, `DELETE grants/{id}`. All commands are `[SecurityAudit]`.
- **Last admin**: `UpdateMemberRoles` rejects taking Admin from the last admin (`LastAdminCannotBeRemoved`); leaving a club, deleting the account and the admin-panel user delete (`UserIsLastClubAdmin`) use `MemberRemoval.FindClubLosingItsLastAdmin`. All take `LockClubAdmins` (advisory lock per club) first.
- `GetClubProfileResult.Permissions` is what the member has without a resource (support mode: everything). FE: `IClubProfileStore.HasPermission(...)` for nav and buttons (a convenience, the server decides). Page `/clubs/{id}/permissions` (matrix: table on desktop, a card per role on mobile; grants overview), card "Extra permissions" on the member page. `ExportPersonalData` lists the grants of the member.
- Tests: `PermissionTests` (defaults = old role lists, matrix, grants, last admin), `PermissionsSecurityTests` (keys, non-admins, other clubs, revoked permission, locked admin, last admin, a grant for one court); `ApiSecurityFixture` seeds a grant per club.

## Architecture & Project Structure

### Solution Layout

- `Bookennis.Api` — Backend ASP.NET Core Web API (controllers, mediator handlers, EF Core `AppDbContext`, infrastructure).
- `Bookennis.Domain` — Domain layer (entities, domain services, value objects, exceptions). No dependencies on infrastructure.
- `Bookennis.Client` — Frontend Blazor WebAssembly project (pages, components, stores).
- `Bookennis.Shared` — Shared DTOs/models referenced by both FE and BE (controller models, enums).
- `Bookennis.Global` — Cross-cutting utilities (e.g., `DateTimeOffsetInterval`).
- `Bookennis.Api.Tests` — Backend integration/unit tests.
- `Bookennis.Domain.Tests` — Domain logic unit tests.

### Dependency Injection

- The backend uses **SimpleInjector** as the DI container, integrated with ASP.NET Core via `AddSimpleInjector` / `UseSimpleInjector`.
- Registration is split into configuration classes under `Infrastructure/Configuration/ContainerRegistrations/`.
- The mediator is registered via `container.RegisterMediator(services, [...assemblies])` using `Fusonic.Extensions.Mediator`.

### Database

- **PostgreSQL** via Npgsql and EF Core.
- `AppDbContext` is the single DbContext.
- Entities inherit from `DomainEntity` (has `Id`, `EntityMetadata` with Created/Modified timestamps) or `TenantDomainEntity` (adds `ClubId` for multi-tenancy).
- Domain events are collected on entities (`Events` list) and dispatched via `IDomainEventDispatcher` after `SaveChangesAsync`.

### Controller Conventions

- `ControllerBase` — base class for non-tenant routes. Route: `api/[controller]`.
- `ClubControllerBase` — base class for tenant-scoped routes. Route: `api/Clubs/{clubId:int}/[controller]`. The `{clubId}` route parameter is picked up by `MultiTenantServiceMiddleware` to set the tenant context.
- Controllers use primary constructors, inject `IMediator`, and delegate to command/query handlers.

### Exception & Error Handling

- `ErrorDetailException` is the base for domain validation errors. It carries an optional `ErrorCode` enum and `ErrorDetails` string array.
- `PreconditionException` (HTTP 412) — thrown for business rule violations / invalid user input.
- The `ExceptionFilter` maps these to `ErrorCodeResponse` JSON responses.
- In the FE, `HttpResult` / `HttpResult<T>` wraps responses; use `SnackbarExtensions.ShowErrorDetails` to display errors.

### Club Time Zone, Country & Currency

- Every club has `TimeZoneId` (IANA), `Country` and `Currency` ("eur"/"usd"/"chf"), set by application administrators in the admin panel (club admins see them read only in the club settings). The server uses the club's zone for everything and ignores the `TimeZoneInfoId` a client sends.
- **The app runs on the club's clock and formats** (`Services/ClubRegion.cs`): when the club profile loads, it sets the `TZ` environment variable of the WebAssembly runtime + `TimeZoneInfo.ClearCachedData()` (so `TimeZoneInfo.Local`, `DateTime.Now`, `ToLocalTime()` and the JSON converter are club time) and `CultureInfo.DefaultThreadCurrentCulture` to `RegionalCulture.For(browser language, country, currency)`; the UI culture (texts) stays the browser's. The last club's region is kept in localStorage (`App.clubRegion` in `theme.js`) and applied in `App.razor` before the first render. Switching clubs reloads the page.
- **Never hardcode a date, time or currency format** (`"HH:mm"`, `"dd.MM."`, `"€ "`, `{h:00}:00`): use the standard formats (`"t"`, `"d"`) of the current culture or `RegionalCulture.Current` (`Time`, `Date`, `Money`, `HourLabel`/`FullHourLabel`, `DayMonthPattern`, `WeekDays`, `StartOfWeek`, ...) and `DateFormats.Localized` for day/month-name patterns. Every `MudTimePicker` gets `AmPm="@RegionalCulture.Current.UsesTwelveHourClock"`; calendars start on the club's first day of the week. US clubs see the 12-hour clock, M/d/yyyy, Sunday first, $, °F and mph.

### Menu search (`Business/Search/SearchClub.cs`, `Components/Navigation/NavSearch.razor`)

- The search on top of the menu has two parts. **Pages** are found in the app: title, group title and the text `Keywords_<last part of the address>` in `NavigationLocale`. Both files hold the words of both languages (a German member with an English browser types "Rechnung"). **A new page in `NavMenu` needs its keywords there.**
- Mostly the staff uses it, so while it is empty and not in use it is only a quiet line (CSS in `nav-menu.css`, no second component). Ctrl+K / Cmd+K opens it (`App.onSearchShortcut`, registered by `AuthorizedLayout`, which opens the drawer first).
- **Content** comes from `GET api/Clubs/{clubId}/Search?q=` (policy `ClubSearcher`: cookie only, never API keys, because it reads accounting data). At least 2 characters, every word has to match, 5 hits per kind.
- **The search must never show more than the pages.** Every kind in `SearchClub` checks the permission, module and active membership of its page. When a page gets other rules, change the search too. Members who are not active find no other members; who has no `MembersView` finds only the players of the active season, and only with the module Statistics (the hit opens the profile).
- A new kind: `SearchHitKind`, a query in `SearchClub`, the link, icon and `Search_Kind_*` text in `NavSearch`. Invoices and entries open with `/finances?invoice=` / `?entry=`.

### Club logo and "My club"

- `ClubLogo` (one per club, PNG, at most 256 px) is served by `GET api/Profile/ClubLogo/{clubId}` to every signed-in user, because the clubs to join show it too. Always show a club with `ClubAvatar` (logo, or initials without one). Uploading is for club admins and off in the demo.
- "My club" (`MyClub.razor`): every card is a case in `RenderCard` with its rule in `IsAvailable`. Members pin cards with the pin in the header of `SectionCard` (cascaded `CardPin`); the pinned cards are in `MemberStartPageSettings` and come first, in the order they were pinned. A new card needs a new value in **both** `MyClubCard` enums; the numbers are stored, never reuse one.
- The hero stays small (one row on desktop, below 190 px on phones): no statistics or chips there.
- The booking page collapses its header to one row on phones when the court plan is scrolled down (`App.onScrolledDown`, once per gesture; scrolling by code doesn't count).

### Frontend Store Pattern

- Every store interface extends `ISemaphoreStore` and is implemented by a class extending `SemaphoreStore`.
- `SemaphoreStore` provides `RunInLoadingContextAsync` (for reads) and `RunInSavingContextAsync` (for writes) which manage `IsLoading` / `IsSaving` state and cancellation.
- Stores expose `event Action OnXxxChanged` for components to subscribe to state changes.
- Stores use typed HTTP clients (`HttpClient`) to call backend endpoints and return `HttpResult` / `HttpResult<T>`.

### Testing Conventions

- Backend tests inherit from `TestBase` (which extends `DatabaseUnitTest<AppDbContext, TestFixture>`).
- `TestFixture` sets up SimpleInjector container, registers NSubstitute mocks for external services (`IBookingDomainService`, `IBackgroundJobClient`, etc.), and provides a real PostgreSQL test database.
- Use `SendAsync(new Command(...))` to dispatch commands/queries through the mediator in tests.
- `TestData()` extension provides seeded test entities (Club, User, Members, Courts, etc.).
- `SetTenantId(id)` sets the tenant context for a test.
- Domain services (e.g., `IBookingDomainService`) are mocked in handler tests; domain service logic is tested separately in `Bookennis.Domain.Tests`.
- The test database template (`bookennis_test`) is only created when it does not exist. After adding a migration, drop it once (`ALTER DATABASE bookennis_test IS_TEMPLATE false; DROP DATABASE bookennis_test;` in the `postgres_test` container), otherwise the tests fail with "relation does not exist".
- In the test container `[OutOfBand]` handlers run inline and `SendEmail` (Fusonic) has no handler: test handlers that send emails by constructing them with a substituted `IMediator`.

## Gamification & Badge System

### Overview

There are two kinds of badges, both **scoped to a season** and per-club (not per-play-mode). Tier badges can also be per sport (see "Tracks per sport" below):

- **Tier badges** — earned automatically by completing bookings within a season. Each season has its own set of tiers (e.g., Bronze, Silver, Gold) with configurable thresholds.
- **One-time badges** — manually awarded by club staff for special achievements (e.g., club champion). They have no level/threshold.

### Domain Model

- `BadgeTier` (`TenantDomainEntity`) — a badge variant for a club **and season**. Has `SeasonId`, `Name`, `Level` (int, higher = better), `MatchesRequired` (int threshold), `Description`, `SortOrder` and `Sport?` (the track: `null` = matches of every sport). Levels are unique per track: two partial unique indexes `(ClubId, SeasonId, Level) WHERE Sport IS NULL` and `(ClubId, SeasonId, Sport, Level) WHERE Sport IS NOT NULL` (instead of `NULLS NOT DISTINCT`, works on every Postgres version); FK to `Season` with cascade delete. Image is stored separately in `BadgeTierImage`.
- `MemberBadge` — awarded to a member when they reach a badge tier threshold within a season. Linked to `MemberId`, `BadgeTierId`, `SeasonId`, `EarnedAt`. Raises `MemberBadgeAwardedDomainEvent`.
- `OneTimeBadge` (`TenantDomainEntity`) — `SeasonId`, `Name`, `Description`. Unique index on `(ClubId, SeasonId, Name)`; cascade-deleted with its club/season. Image is stored separately in `OneTimeBadgeImage` (keyed by `OneTimeBadgeId`).
- `MemberOneTimeBadge` — award of a one-time badge to a member: `MemberId`, `OneTimeBadgeId`, `AwardedAt`. Unique on `(MemberId, OneTimeBadgeId)`. Raises `MemberOneTimeBadgeAwardedDomainEvent`.
- `MemberBadgeSettings` — the member's display preferences: `DisplayBadgeId` (a `MemberBadge.Id`), `DisplayOneTimeBadgeId` (a `MemberOneTimeBadge.Id`, FK with `SetNull` on delete), `TrophyCasePublic` (bool).
    - **Only one display badge at a time**: `SetDisplayBadge` clears `DisplayOneTimeBadgeId` and vice versa. `UpdateMemberBadgeSettings` rejects requests that set both (`ErrorCode.CannotSetBothDisplayBadgeTypes`) and ignores badge ids that don't belong to the member.

### Seasonal Badge Tiers

- All tier queries (`GetBadgeTiers`, `BadgeProgressionService`, `GetMemberBadgeProgress`) filter by `ClubId` **and** `SeasonId`. `GET BadgeTiers` requires a `seasonId` query parameter.
- `CreateBadgeTier` assigns the next `Level` (max level of that season **and track** + 1) automatically; `SortOrder` = `Level`. The sport is chosen when the tier is created and can't be changed afterwards (`UpdateBadgeTier` keeps it).
- `DeleteBadgeTier` is rejected once any member has earned the tier (`ErrorCode.BadgeTierAlreadyEarned`).
- `CopyBadgeTiers(SourceSeasonId, TargetSeasonId)` copies tiers + images (and their sport) into another season. Fails if the source has no tiers or the target already has tiers.

### Tracks per sport

- A club with courts of more than one sport (see `Court.Sport`) can give tiers a sport: such a tier only counts matches on courts of that sport; a tier without a sport counts every sport (the behaviour of clubs with one sport and of every tier made before sports existed; migration `AddBadgeTierSports` left them `null`). The tiers with the same sport form a **track** with its own levels 1, 2, 3, ...
- `BadgeMatches` (in `BadgeProgressionService.cs`) counts the matches of a track (`SportFilter.OfSport`: the sport of a booking is the sport of its court); `CheckAndAwardBadges` compares each tier with the count of its track.
- `GetBadgeTiers` returns the tiers ordered by track (every sport first, then by sport and level) plus `Sports` (the club's sports). `EarnedBadgeDto.Sport` / `WrappedBadgeDto.Sport` carry the sport of a tier badge; the app shows it next to the name (`SportNames.BadgeName`, "Gold · Padel") in the trophy case, profile, badge settings dialog and Wrapped.
- Migration `MakeBadgeTiersSeasonal` split the former club-global tiers into one copy per existing season, re-pointed existing `MemberBadges` to the copy of the season they were earned in, and deleted the old season-less tiers. Its `Down()` only reverts the schema, not the data.

### One-Time Badges

- `OneTimeBadgesController` (`api/Clubs/{clubId}/OneTimeBadges`): list per season (`GetOneTimeBadges`, includes awardees), create/update/delete, copy between seasons, upload image, award (`AwardOneTimeBadge` with a list of `MemberIds`; already-awarded members are skipped), revoke (`RevokeOneTimeBadge`, no-op if not awarded), and `season-members` (`GetSeasonClubMembers` — `ClubMember`s enrolled in the season, used as candidates in the award dialog).
- `DeleteOneTimeBadge` is rejected once the badge has been awarded (`ErrorCode.OneTimeBadgeAlreadyAwarded`) — revoke all awards first.
- `CopyOneTimeBadges` copies only name/description/image, **never the awardees** (the previous season's champion must not carry over). Same precondition rules as `CopyBadgeTiers`.
- Image upload (`UploadOneTimeBadgeImage`, same as tier images): JPEG/PNG/WebP/GIF, max 5 MB, resized to max 128px and stored as JPEG via SkiaSharp.
- Management is restricted by the `AuthorizationPolicies.OneTimeBadgeManager` policy: `MemberRole.SportsDirector`, `YouthSportsDirector` or `Admin`. Reading (`GetOneTimeBadges`, image) only needs `AuthorizationPolicies.Member`. Tier management stays `ClubAdministrator`-only.
- One-time badges are included (as `OneTimeBadges` lists of `OneTimeBadgeAwardDto`) in `GetMemberBadges`, `GetMemberBadgeProgress` (current season only) and `GetTrophyCase`. They have no level, so `DisplayBadgeLevel` / `BadgeLevel` is `null` when a one-time badge is displayed (`BadgeIcon` renders `Color.Tertiary` for `null`).

### Badge Awarding

- `BadgeProgressionService.CheckAndAwardBadges` handles the tier awarding logic: counts completed bookings for the member in the current season (only in play modes with `IsChargingBookingSubscription = true`, per track: a tier with a sport only counts bookings on courts of that sport), compares against each of **that season's** `BadgeTier.MatchesRequired`, and creates missing `MemberBadge` records.
- Awarding is triggered **inline** when `GetMemberBadgeProgress` is called (i.e., when the member loads their badge progress in My Club). There is no background job — the check runs on demand.
- An EF Core migration (`AddMissingMemberBadgesForPreviousSeasons`) backfills badges for past seasons based on historical booking counts.

### Badge Awarded Emails

- `SendMemberBadgeAwardedEmailHandler` and `SendMemberOneTimeBadgeAwardedEmailHandler` (in `Business/Badges/DomainEventHandlers`) handle the award domain events and send the club email `ClubEmailType.BadgeAwarded` (see Club Email Templates) with a link to the member's trophy case.
- The recipient is resolved via `EmailRecipients.ForMembers` (see Notifications): the member's own email, falling back to a parent's email (via `FamilyMembers`) for child members without an email, unless the owner of the address switched badge emails off. No email → no notification. `MemberEmailResolver.GetNotificationInfo` (`Business/Members`) applies the same fallback without preferences and is only for emails the member can't switch off.
- The badge image in the email uses the anonymous `.../public-image` endpoint (see Image Endpoint Security).

### Trophy Case

- `GetTrophyCase` query returns a member's earned tier badges and one-time badges grouped by club and season (`SeasonTrophiesDto` with `SeasonId`, `SeasonFrom`, `SeasonLabel`, `Badges`, `OneTimeBadges`). Seasons are ordered newest first; a season appears if it has either kind of badge.
- **Privacy**: If `TrophyCasePublic = false` and the viewer is not the owner, trophy/badge data is hidden but `ProfilePictureUrl` is still returned.
- `TrophyCase.razor` — self-view page (`/clubs/{id}/my-club/trophy-case`). Uses `MudTabs` with one tab per season ("Season {year}").
- `MemberProfile.razor` — public profile view. Also uses season tabs. Badge click opens `TrophyDetailDialog.razor`.
- `TrophyDetailDialog.razor` — shows large badge icon (96px via `ExtraStyle`), name, level (tier badges only), description, club, season, earned date.

### Badge Progress (My Club)

- `GetMemberBadgeProgress` returns the member's progress toward the next badge tier in the current season: `CurrentBadgeLevel`, `CurrentBadgeImageUrl`, `NextBadgeLevel`, `NextBadgeImageUrl`, `RequiredMatches`, `CurrentMatches`, `EarnedBadges` (list with season info), `OneTimeBadges` (current season), `DisplayOneTimeBadgeId`. The match/badge fields are those of the first track; `Tracks` (`BadgeTrackProgressDto`) lists every track of the season (every sport first, then the sports with tiers; one entry for every sport when the season has no tiers).
- `BadgeProgressCard.razor` — three-column layout per track: current badge icon + name (left) → progress bar + match count (center) → next badge icon at 55% opacity + name (right). With several tracks every row gets the sport and its "x matches to ..." above it. Settings gear at top-right. Trophy case link at bottom.

### Badge Display Settings

- `BadgeSettingsDialog.razor` — a season dropdown (pre-selected to the season of the current display badge or the most recent season) and a badge dropdown listing both tier badges and one-time badges of that season. Options are a `BadgeOption(Id, IsOneTime)` record struct; saving sends either `DisplayBadgeId` or `DisplayOneTimeBadgeId` via `UpdateBadgeSettings`.
- `EarnedBadgeDto` / `OneTimeBadgeAwardDto` carry `SeasonId`, `SeasonLabel`, `SeasonFrom` (populated by joining the `Seasons` table in `GetMemberBadges`, `GetMemberBadgeProgress`, `GetTrophyCase`).

### Badge Settings Page (Club Administration)

- `Pages/ClubShell/Club/BadgeSettings.razor` (`/clubs/{id}/badge-settings`) — season selector (defaults to the active season) plus two tabs: **Tiers** (add/edit/delete/copy tiers, upload images; admin only) and **One-Time Badges** (add/edit/delete/copy, upload images, award/revoke). With several sports (or tiers that have a sport) the tiers are shown as one ladder per track, and `CreateBadgeTierDialog` has a sport select ("All sports" or a sport; disabled when editing).
- Dialogs live in `Pages/ClubShell/Club/Dialogs/`: `CreateBadgeTierDialog`, `CopyBadgeTiersDialog`, `CreateOneTimeBadgeDialog`, `CopyOneTimeBadgesDialog`, `AwardOneTimeBadgeDialog`.
- `NavMenu.razor` shows the Badge Settings link to admins and additionally to `SportsDirector` / `YouthSportsDirector`.

### Nav Menu Badge State Isolation

- **CRITICAL**: `BadgesStore.TrophyCase` is shared state that gets overwritten by any `LoadTrophyCase(memberId)` call (including when viewing other members' profiles). Never use `TrophyCase` for the nav menu avatar.
- `IBadgesStore` / `BadgesStore` expose separate isolated properties: `MyDisplayBadgeImageUrl`, `MyDisplayBadgeLevel`, `OnMyDisplayBadgeChanged`, and `LoadMyDisplayBadge(memberId)`.
- `LoadMyDisplayBadge` uses a distinct semaphore context name (`nameof(LoadMyDisplayBadge)`) so it never cancels or conflicts with `LoadTrophyCase`.
- `NavMenu.razor` subscribes to `OnMyDisplayBadgeChanged` and reads from `MyDisplayBadgeImageUrl` / `MyDisplayBadgeLevel` exclusively.
- After `UpdateBadgeSettings`, always call `LoadMyDisplayBadge` (not `LoadTrophyCase`) to refresh the nav badge.

### Image Endpoint Security

- Profile picture and badge image endpoints (`BadgeTiers/{tierId}/image`, `OneTimeBadges/{id}/image`) are protected by `[Authorize]` (cookie-based auth) — the browser sends the auth cookie automatically with `<img src>` requests, so no frontend changes are needed.
- **Exception**: `BadgeTiers/{tierId}/public-image` and `OneTimeBadges/{id}/public-image` are `[AllowAnonymous]` on purpose, because they are embedded in badge-awarded emails and mail clients fetch them without a session. They use `[SecurityHeadersPolicy(SecurityHeadersConfiguration.PublicAssetPolicy)]` (cross-origin resource policy) so mail clients can load them. Use the public variant only for emails; the app itself uses the authorized endpoints.

### UserAvatar Component

- `UserAvatar.razor` renders a `MudAvatar` inside a relative-positioned `<div>` with a small badge icon overlaid at the top-right corner.
- Parameters: `FirstName`, `LastName`, `ProfilePictureUrl`, `BadgeImageUrl`, `BadgeLevel` (`int?` — `null` for one-time badges), `Size`, `Class` (outer div), `AvatarClass` (inner `MudAvatar`).
- **Important**: Use `AvatarClass` (not `Class`) when applying CSS classes that should style the circular avatar (e.g., gold/silver/bronze leaderboard rings). `Class` applies to the outer wrapper div.

## Booking Planner (desktop)

### Overview

Sports directors, admins and the other elevated booking roles plan bookings (e.g. tournaments) over several days on `Pages/ClubShell/Planner/Planner.razor` (`/clubs/{id}/planner?Start=&Days=`, link in the "Play & courts" group of the `NavMenu` for Admin, Maintainer, SportsDirector, YouthSportsDirector, Trainer). Desktop only: below 960px the page shows a hint to the booking page. Courts are rows, the opening hours of 3/7/14 days run horizontally in 30-minute slots.

- **Drag** a booking to move it (time, day, court), **drag its edges** to resize it (not for play modes with `FixedDuration`), **drag over free time** to select a region (courts × time within one day), **Ctrl/Cmd + drag** adds regions; "Book selection" opens `BookSelectionDialog`, which creates one booking per court per region.
- The pointer handling lives in `wwwroot/planner-interop.js` (instance id per timeline, `[JSInvokable]` callbacks on `PlannerTimeline`). It pre-checks drops (past, blockings, closed courts, opening hours, overlaps for play modes that can't overbook) only to give feedback - **the server decides**.
- Opening hours and prime time are local `TimeOnly`s of the club; `PlannerHelpers.DailyWindow` turns them into the times of each day, so days after a DST change are right.

### Rules (top priority: the play mode rules always hold)

- Moves and resizes use `EditBooking`, or `EditRecurringBooking` with `RecurringEditScope.Single` for occurrences of a series. Both build the domain context with `BookingContextBuilder` (with the edited booking left out of intersections and counts) and `BookingEditRules.EnsureMayEdit` - exactly the rules of a new booking.
- `POST Bookings/Batch` (`BookCourts`, policy `CanBookPlayMode`) books up to 100 slots with one play mode. Every slot runs through `BookingDomainService.BookCourt` with a context from `BookingContextBuilder` (shared with `BookCourt`); earlier slots of the batch count toward the quotas of later ones, and slots may not overlap each other on a court (`BookingSlotsOverlap`, also for overbooking modes). `DryRun` returns per-slot errors and the bookings an overbooking mode would remove without saving; a real run is all-or-nothing.
- **Overbooking only removes what the user confirmed**: the dialog sends the ids of the dry run's `BookingsToRemove` as `ExpectedBookingIdsToRemove`, and the server rejects the save with `BookingsToRemoveChanged` when they differ. A move with an overbooking mode reloads the bookings and asks with the fresh list before saving.
- Never send a comment for a play mode with `CommentAllowed = false` (the domain throws).
- `BookCourtsTests`, `EditRecurringBookingTests` and `BookingPlannerSecurityTests` cover it.

## Deleting courts

- The club admin deletes a court in `EditCourtDialog` (`DELETE api/Clubs/{clubId}/Courts/{courtId}`, `DeleteCourt`, policy `ClubAdministrator`) **only when it was never used**: no booking (also none in the past), no recurring series, no court purchase and no play request names it, otherwise `CourtHasBookings` (the foreign keys would delete bookings and purchases with the court; such a court is closed instead). Play modes, price rules and blockings for some courts no longer list it; a price rule or blocking that only had this court is deleted (an empty price rule would be for every court). Grants for the court go too. The platform admin's `AdminDeleteCourt` has no such check. `CourtDeleteSecurityTests` attack it over HTTP.

## Court Blockings

### Overview

Maintainers, sports directors and admins block one or more courts for a time window (tournament, maintenance, weather, weekly youth training). Blocked times are shown in the booking grid with the reason and can't be booked by anybody, not even with an overbooking play mode. This is separate from the single open/closed interval of a court (`Court.Inactive`, `EditCourtDialog`) and from bookings, so blockings never count toward statistics or badges.

### Domain Model (`Bookennis.Domain/Courts`)

- `CourtBlocking` (`TenantDomainEntity`, aggregate root): `Title` (the reason, max 100 characters), `StartDate`/`EndDate` + optional `StartTime`/`EndTime` (local times of the club, stored as `TimeZoneInfoId`; the handlers replace the client's value with `InClubTimeZone`; both `null` = all day), `RecurrenceIntervalWeeks?` + `RecurrenceEndDate?`, `Courts` (`CourtBlockingCourt`) and `Occurrences` (`CourtBlockingOccurrence` with a UTC `Interval`).
- A blocking lasts from the start date and time until the end date and time (one continuous window, also over several days). A recurring blocking repeats that window every n weeks until `RecurrenceEndDate` (last possible start date); the window must be shorter than the interval, at most `MaxOccurrences` (105).
- **The blocked time windows are materialized as occurrences** (calculated with the time zone, so a weekly blocking keeps its local time across daylight saving time). Always query `Occurrences` to check a time, never the dates/times of the blocking itself.
- `Update(BlockingData)` replaces all data; occurrences are only regenerated when the blocked time changed. It raises `CourtBlockedDomainEvent` when times or courts were added (not for renaming or removing a court).

### Bookings

- `BookingDomainService` rejects bookings with `ErrorCode.CourtBlocked` (error detail = titles) when `Context.CourtBlockingTitles` is not empty. `BookCourt`, `EditBooking`, `BookRecurringCourt` (first occurrence) and `EditRecurringBooking` (single edit) fill it with `context.GetCourtBlockingTitles(courtId, interval)`.
- Generating recurring bookings (`BookRecurringCourt`, `EditRecurringBooking` series edit) skips blocked occurrences (`context.IsCourtBlocked`), like court conflicts.
- **Deleting bookings**: `DeleteBookingsOnCourtBlocking` (`CourtBlockedDomainEvent`, built on `DeleteBookingsNotificationHandler`) deletes the bookings on the blocked courts that intersect an occurrence and **have not started yet**, and notifies the players (`BookingDeleted` club email with reason `ReasonCourtBlocked` + title, push). Bookings that started or are over are kept.
- Deleting has to be confirmed: `CreateCourtBlocking`/`UpdateCourtBlocking` throw `CourtBlockingHasConflictingBookings` when there are such bookings and `DeleteConflictingBookings` is not set. `GetCourtBlockingConflicts` returns them for an unsaved blocking. All three use `CourtBlockingQueryExtensions.GetConflictingBookings`.

### API / Authorization

- `CourtBlockingsController` (`api/Clubs/{clubId}/CourtBlockings`): `GET ?dayFrom=&dayTo=` (occurrences for the booking grid, `AuthorizationPolicies.Member`, also for members who are not active), `GET manage?includePast=` (blockings as entered, upcoming first), `POST conflicts`, `POST`, `PUT {id}`, `DELETE {id}`.
- Managing requires `AuthorizationPolicies.CourtBlockingManager` (`Maintainer`, `SportsDirector`, `Admin` - not `YouthSportsDirector`). The FE mirrors this in `CourtBlockingHelpers.CanManage`.
- The times in `SaveCourtBlockingModel`/`CourtBlockingDto` are `TimeSpan`s (local times of the club that the server combines with a date and the time zone).

### FE

- `Pages/ClubShell/Club/CourtBlockings.razor` (`/clubs/{id}/court-blockings`, list with status, edit, delete, past blockings toggle) and `Dialogs/EditCourtBlockingDialog.razor`: reason with templates, courts, period, all day, repetition. Saving first loads the conflicts; if there are any, they are listed and the submit button turns into "Delete n bookings and block" (second click confirms). Changing an input asks the server again.
- `Components/Booking/Day.razor` renders the occurrences (`Blockings` parameter, `.day__blocking`, violet stripes with title and time). `Booking.razor` loads them with the bookings (`ICourtBlockingsStore.LoadOccurrences`), shows chips, a legend entry and a dot in the day strip, and a lock button to the management page for managers.
- `NavMenu.razor` shows the link (group "Play & courts") to admins, maintainers and sports directors. Texts are in `CourtBlockingsLocale(.de).resx`.

## Weather Forecast

### Overview

The club admin enters where the courts are (`Club.Latitude`/`Longitude`, `GeoLocation`, 4 decimals, both or none). Members then see the weather forecast for the next 72 hours next to the hours of the booking grid, in the booking dialog and on the booking detail page. Courts with `Court.IsIndoor` show no weather (when every court is indoor, the grid shows none).

### Data (`Bookennis.Domain/Weather`, `Business/Weather`)

- Source: **MET Norway Locationforecast 2.0** (`MetNorwayWeatherProvider`, `WeatherSettings`: `Weather__IsEnabled`, `ApiUrl`, `UserAgent`). Free also for commercial use under **CC BY 4.0: every page that shows the data credits MET Norway** (`Booking.razor` shows the credit under the grid). Their terms: a `User-Agent` that names the app with a contact, at most 4 decimals, never ask again before the `Expires` header, `If-Modified-Since` with the last `Last-Modified`. Hourly for about 2-3 days, then 6-hour periods (`WeatherPeriod.Hours`).
- **Only the server calls the weather service**; browsers read the cached copy. `WeatherForecast` (`TenantDomainEntity`, one row per club, unique `ClubId`) holds the location it is for, `CheckedAt`, `ExpiresAt`, `LastModified` and the periods as jsonb (only those not over and starting within `Horizon`).
- `WeatherRefreshJob` (Hangfire, minutes 7/22/37/52) lists `GetClubsDueForWeather` and sends `RefreshClubWeather` per club (`[OutOfBand]`, own job). A failed fetch keeps the old forecast; a forecast older than `MaxAge` (6 h) is not shown. `UpdateClubLocation` throws the old forecast away and fetches the new one right away.
- `IWeatherProvider` is a substitute in `TestFixture`; the API security tests switch it off (`Weather:IsEnabled=false`).

### API / FE

- `WeatherController` (`api/Clubs/{clubId}/Weather`): `GET ?from&to` (`Member`, also for members who are not active - no personal data), `PUT location` (`ClubAdministrator`). Open to club API keys like `Courts`/`Clubs`. The location is also in `ClubInformationResult`, `IsIndoor` in `CourtResult`/`UpdateCourtRequest`.
- FE: `IWeatherStore` (loads now..+4 days, reloads after 10 minutes), `Components/Weather/WeatherMark.razor` (emoji, temperature, tooltip on hover/tap with rain, probability, wind) and `WeatherSymbols` (MET symbol codes → emoji and `WeatherLocale` keys). `Day.razor` shows a mark per hour in the time column (a 6-hour period only at its first hour; on phones without the temperature). Settings: `LocationCard.razor` on the club settings page (paste coordinates, `Coordinates.TryParse`, link to OpenStreetMap), indoor switch in `EditCourtDialog`.

## Season Wrapped (Saisonrückblick)

### Overview

At the end of a season every active club member gets a story-style review of their season ("Wrapped"): matches, hours, place among the enrolled members, favourite partners, play style, home court, records, regular slot, badges, events and the numbers of the whole club. A season is the club's existing `Season` (`Period`), nothing new to define.

- **The club admins release it** (`Season.WrappedPublishedAt`, `PublishWrapped`/`UnpublishWrapped`): any season that has started, also past ones and the running one (`ErrorCode.WrappedSeasonNotStarted` for upcoming seasons). Repeating keeps the first date. Before that only `ClubAdministrator`s can open it, as a preview.
- **Nothing is stored**: `GetSeasonWrapped` calculates it from the bookings whenever it is opened, so every past season can be generated and the numbers always match the statistics. Same counting rule as statistics and badges (`WrappedBookings.Load`: play modes with `IsChargingBookingSubscription`, local date of the booking within the season, with the sport of the court). Reuses `GetMemberStatistics.Handler.GetPlayerType`/`GetLongestWeekStreak`.
- `MatchesPerSport` (only sports with matches): a member who played more than one sport gets a line "By sport: 12 Tennis · 5 Padel" on the matches slide. Everything else (rank included) counts every sport.
- Rank: place by matches among the members enrolled in the season (ties share a place), only for a member who played. Other members only appear as top partners with name and picture (see Member Data & Privacy); club numbers are anonymous totals.

### API

- `WrappedController` (`api/Clubs/{clubId}/Wrapped`): `GET` (seasons the caller can open + `CanManage`; members get released seasons only), `GET {seasonId}` (`GetSeasonWrapped`, `ClubMember`; `ErrorCode.WrappedNotPublished` for members on an unreleased season), `PUT|DELETE {seasonId}/publish` (`ClubAdministrator`). `CanManage` comes from the controller (`IAuthorizationService`, like the announcements).
- Support mode has no member: the Wrapped then only shows the club.
- `WrappedSecurityTests` checks who may release and open it over HTTP.

### FE

- `Pages/ClubShell/Wrapped/WrappedSeasons.razor` (`/clubs/{id}/wrapped`, nav "Me" → Season Wrapped): one card per season, admins get release/take back and preview. `SeasonWrapped.razor` (`/clubs/{id}/wrapped/{seasonId}`): full-screen story player (fixed overlay above the app bar, phone-sized card on desktop) with progress segments, tap left/right, hold or space to pause, arrow keys, Escape, and a summary card with share (`App.shareOrCopy`). Slides without data are left out (`BuildSlides`).
- Auto-advance is driven by the CSS animation of the active progress segment (`@onanimationend`); pausing only pauses that animation, never the entrance animations of the slide content (they would stay invisible).
- `WrappedTeaser` on My Club advertises a season released within the last `WrappedHelpers.TeaserDays` (60) days. `SeasonsCard` links to the page and marks released seasons with 🎁. Store: `IWrappedStore`, texts in `WrappedLocale(.de).resx`. Times of day are sent as `TimeSpan`.
- Not built yet: a notification when a season is released, Wrapped for the children of a family.

## Sports in Statistics & Leaderboards

- A booking's sport is the sport of its court (`Court.Sport`). `Business/Shared/SportFilter.cs`: `OfSport(context, sport)` on `Booking`/`BookingPlayer` queries (no-op for `null`), `OrderedClubSports` (the club's sports, Tennis first) and the casts between the domain and shared `Sport` enums.
- `GET Leaderboards?sport=`, `GET Statistics?sport=` and `GET Statistics/club?sport=` take an optional sport (`Tennis`/`Padel` or the number). **Without it nothing changes**: every sport, so existing clients and API keys get the same numbers. The results carry `Sport` (what they are for) and `Sports` (the club's sports); the leaderboard also `DefaultSport` (the first sport the member is enrolled for in the active season, only for clubs with several sports).
- Member statistics with a sport: only bookings on its courts, and the club comparison only with the members whose enrollment covers it. The play mode quotas always count every sport.
- Club statistics with a sport: only the courts of the sport (occupancy, heatmaps), the bookings on them and the members whose enrollment covers it (demographics, activity).
- FE: `Components/Sports/SportFilter.razor` (chips "All sports" + one per sport, renders nothing for a club with one sport), `SportNames` (name, emoji, badge name), texts in `Localization/Components/Sports/SportLocale(.de).resx`. The leaderboard starts with `DefaultSport`, the statistics pages with all sports; switching reloads the store (`LoadLeaderboard(sport)`, `LoadStatistics(sport)`, `LoadClubStatistics(sport)`) and keeps the selected season/tab.

## Play Mode Quotas

### Overview

Some play modes have a `MaxBookingsPerSeason` (int?) limit. Members can track their usage on the Statistics page.

### Statistics Page Integration

- `SeasonStatisticsResult` includes `List<PlayModeQuotaEntry> PlayModeQuotas` (season-specific, not in All-Time tab).
- `PlayModeQuotaEntry`: `PlayModeName`, `MaxBookingsPerSeason`, `UsedBookings`.
- `GetMemberStatistics` now requires `ClubId` (passed from `[FromRoute]` in `StatisticsController`) to scope play mode queries to the current club.
- Only play modes with `MaxBookingsPerSeason` set AND accessible to the member (via `PlayMode.AllowedRoles` intersected with `Member.UserRoles`, or admin) are included.
- Quotas are always shown for activated seasons (even when `UsedBookings = 0`).
- Progress bar color: Primary (< 75%), Warning (75–99%), Error (≥ 100%).

## Play Modes on Courts

- `PlayMode.CourtIds` (Postgres `integer[]`): the courts a play mode can be booked on. **Empty = every court** (the default). `IsAllowedOnCourt(courtId)` on the entity and on `PlayModeDto` (Shared, for the FE).
- `BookingDomainService` rejects other courts with `ErrorCode.PlayModeNotAllowedOnCourt` (details: play mode name, court name), early in the checks. It holds for everyone (admins, staff, overbooking modes, bought slots, planner, recurring, play requests). `PlayRequestBooking` treats it like an occupied court and tries the next court.
- Admin: section "Courts" in `EditPlayModeDialog` (switch "every court" + court chips). `AddPlayMode`/`UpdatePlayMode` take `CourtIds` and check they are courts of the club (`PlayModeCourts.EnsureCourtsOfClub`, `EntityNotFoundException`). The admin-panel play mode handlers don't touch the courts. `AdminDeleteCourt` removes the court from the lists.
- **Existing bookings are kept** when a play mode is limited: `POST PlayModes/{id}/court-conflicts` (`GetPlayModeCourtConflicts`, `ClubAdministrator`) counts upcoming bookings on other courts; the dialog shows the count and the button turns into "Save anyway".
- FE booking dialogs only offer the allowed courts (`BookCourt`, `BookingDetail` edit, `CreatePlayRequestDialog`); the planner starts with a play mode that fits all selected courts and the dry run shows the rest. Tests: `BookingDomainServicePlayModeCourtTests`, `PlayModeCourtsTests`, `PlayModeCourtsSecurityTests`.

## Subscription Planner (Abo-Planer)

### Overview

Club members plan shared winter court subscriptions: a date range, free-text participants (no club membership needed) with a percentage share, weeks nobody plays, per-participant unavailable weeks and a fixed number of players per week. The planner computes a fair weekly schedule that can be edited manually and exported to Excel.

### Domain Model (`Bookennis.Domain/SubscriptionPlans`)

- `SubscriptionPlan` (`TenantDomainEntity`, aggregate root): `OwnerUserId`, `Name`, `StartDate`/`EndDate` (inclusive), `PlayersPerWeek`, `ExcludedWeeks` (`List<DateOnly>` of ISO-week Mondays, Postgres `date[]`), `Participants`, `Assignments`.
- `SubscriptionPlanParticipant`: `Name`, `Percentage` (1–100, relative weight), `ColorIndex` (into `SubscriptionPlanColors.Palette` in Shared), `SortOrder`, `UnavailableWeeks`.
- `SubscriptionPlanAssignment`: `WeekStart` (Monday) + participant.
- Weeks are ISO calendar weeks overlapping the range (`Bookennis.Global.CalendarWeeks`). Week lists passed to the domain are normalized to Mondays inside the range.
- `Update(...)` replaces all inputs and **clears the schedule** when a scheduling-relevant input changed (dates, players per week, excluded weeks, participants added/removed, percentages, unavailable weeks). Renaming or recoloring keeps it. The FE asks for confirmation before saving such changes.
- Plans are private: the `OwnsSubscriptionPlan` policy (`SubscriptionPlanAuthorizationHandler`) only allows the creating user. The controller itself requires `AuthorizationPolicies.ClubMember`.

### Scheduling (`SubscriptionScheduler`, `ISubscriptionScheduler`)

- Pure domain service. Targets: all slots are split proportionally to the percentages, capped by each participant's availability (surplus goes to the others). Expected pair counts are proportional to `t_i * t_j`.
- Greedy chronological construction (participants furthest behind their even pace first) followed by simulated annealing (replace/swap moves) minimizing `50 * Σ(count - target)² + Σ(pairCount - expected)² + 3 * spacing`, with 4 restarts (2 for large plans). A seed makes it deterministic; the "compute again" button sends no seed.
- **Spacing**: for every stretch of 2..N consecutive active weeks (N ≈ 2 / min(pace, 1 - pace), max 12) a participant should play `pace * availableWeeksInStretch ± 0.75` games; each game outside that band counts squared. This prevents long streaks and long breaks. Unavailable weeks reduce the fair share of a stretch, so forced breaks are not penalized, and the tolerance avoids rigid rotations that would split the group into halves that never meet. Excluded weeks don't count as a break.
- Weeks with fewer available participants than `PlayersPerWeek` are filled as far as possible and flagged `IsUnderstaffed`.

### API / FE

- `SubscriptionPlansController` (`api/Clubs/{clubId}/SubscriptionPlans`): list, get, create, update (full inputs), delete, `POST {id}/compute`, `PUT {id}/schedule` (manual swaps), `GET {id}/export` (ClosedXML workbook: schedule, overview matrix, statistics; texts localized via `Resources/Localization/Export.SubscriptionPlan(.de).resx` using the request culture).
- `SubscriptionPlanMapper.ToDto` computes the per-participant counts/targets and the pair matrix. Every write endpoint returns the updated `SubscriptionPlanDto`.
- FE: `Pages/ClubShell/SubscriptionPlanner` — plan list and a `MudStepper` wizard (period → participants → weeks off → availability → schedule). Inputs are held in `SubscriptionPlanDraft` and saved when changing steps or leaving the page. File downloads go through `App.downloadFileFromStream` in `js-helpers.js` and `HttpResultExtensions.AsFileHttpResult`.

## Club Email Templates

### Overview

Emails triggered by something happening in a club are club-agnostic and can be customized per club by club admins (EN + DE). Platform emails (`VerifyUser`, `ForgotPassword`, `ConfirmEmailChange`, `EmailChanged`) are not club emails and stay fixed Razor views.

- `ClubEmailType` (Domain + a copy in Shared): `Welcome`, `SeasonActivated`, `BadgeAwarded`, (3 was `GuestCard`, removed - the number is not used again), `BookingDeleted`, `Announcement` (see Club Announcements), `BookingAdded`, `BookingReminder`, `ClubEventCreated`, `ClubEventReminder`, `ClubEventRegistrationDeadline` (see Notifications), `MembershipPaymentReceived`, `MembershipApproved`, `MembershipPaymentFailed`, `MembershipNeedsAttention` (see Memberships & Payments), `CourtPurchaseConfirmed`, `CourtPurchaseFailed`, `CourtPurchaseNeedsAttention` (see Court Sales), `ClubhouseTabPaid`, `ClubhouseTabNeedsAttention` (see Clubhouse Tabs), `Invoice`, `InvoiceReminder` (see Accounting > Invoices).
- `ClubEmailTemplate` (`TenantDomainEntity`): `Type`, `Language`, `Subject`, `Body`. Unique on `(ClubId, Type, Language)`. No row = built-in default.
- `Club.WebsiteUrl` (`{{ club.website_url }}`) and `Club.ReplyToEmail` (used as `ReplyTo` of every club email), set via `UpdateClubEmailSettings`.
- Built-in defaults: embedded resources `Resources/EmailTemplates/{Type}.{German|English}.md` (first line = subject, rest = body), loaded by `ClubEmailDefaultTemplates`. They must stay club neutral (no club names or URLs).

### Sending

- **Never send club emails with `SendEmail` directly.** Build the email's variables record and send `SendClubEmail(ClubId, Type, Recipient, RecipientDisplayName, Language, Variables)`. Files are attached with the optional `Attachments` parameter (see Club Announcements > Sending as email).
- `SendClubEmail` loads the club (fills `ClubVariables`), resolves the template (`ClubEmailTemplateResolver`: club template in the recipient's language → club template in the other language → default), renders it and sends the generic `Views/Emails/ClubEmail.cshtml` (`ClubEmailViewModel(Title, BodyHtml)`). If a saved template fails to render, it falls back to the default.
- Fusonic uses `SubjectKey` as the subject when no resource matches and runs it through `string.Format`, so `SendClubEmail` escapes `{`/`}` in the rendered subject.

### Rendering (`ClubEmailRenderer`, `IClubEmailRenderer`)

- Pipeline: Liquid (Fluid) → Markdown (Markdig, `DisableHtml`, generic attributes for `[text](url){.btn}` buttons) → `HtmlSanitizer` (http/https/mailto only).
- String values are Markdown-escaped before they are inserted into the body, so member input can't inject links/formatting. The subject is rendered as plain text. Text that is meant to be Markdown (written by someone who may format the email, e.g. the announcement text) is passed as `MarkdownText` and inserted as it is.
- `Validate` walks the Liquid AST and rejects variables that are not part of the email type (`ClubEmailTemplateErrorCode.UnknownEmailTemplateVariable`) and syntax errors (`InvalidEmailTemplateSyntax`). `UpdateClubEmailTemplate` validates and test-renders before saving.
- **Variables are an allowlist**: only the public properties of the records in `ClubEmailVariables.cs` are exposed (snake_case, e.g. `MemberVariables.FirstName` → `{{ member.first_name }}`). Never expose entities or data the recipient must not see.

### Adding a new club email

1. Add the value to both `ClubEmailType` enums (Domain and Shared).
2. Add a `…EmailVariables` record (inherits `ClubEmailVariables`) in `ClubEmailVariables.cs` and an entry with sample data in `ClubEmailCatalog.All`.
3. Add `Resources/EmailTemplates/{Type}.German.md` and `.English.md`.
4. Send it via `SendClubEmail` from the handler.
5. FE: add `Type_…`/`TypeDescription_…` and `Variable_…` entries to `ClubEmailTemplatesLocale(.de).resx` and an emoji in `EmailTypeInfo`.

### API / FE

- `ClubEmailTemplatesController` (`api/Clubs/{clubId}/ClubEmailTemplates`, `ClubAdministrator` policy): list + settings, `PUT settings`, get/update/delete (reset) per type, `POST {type}/preview` (sample data, not persisted), `POST {type}/test` (sends the unsaved template to the current user).
- FE: `Pages/ClubShell/Club/EmailTemplates/EmailTemplates.razor` (`/clubs/{id}/email-templates`, list + club details) and `EmailTemplateEditor.razor` (`/clubs/{id}/email-templates/{type}`): language chips, subject/body editor, variable chips that insert at the cursor (`App.insertAtCursor` in `js-helpers.js`), formatting help, debounced live preview (side by side ≥ 1100px, Edit/Preview switch below). A language is saved as customized only if its text differs from the default. The preview intentionally stays light in dark mode, because it shows the email as it looks in a mail client.

## Club Calendar & Events

### Overview

Clubs plan events (work efforts, parties, tournaments, meetings) in a club calendar. Club members see upcoming events, open the details and optionally register with a head count (including themselves) and answers to the organizer's questions. Members who are not active see the events without the names of other members.

### Domain Model (`Bookennis.Domain/ClubEvents`)

- `ClubEvent` (`TenantDomainEntity`, aggregate root): `Title`, `Description?` (Markdown, max 4,000 characters), `Location?`, `Category` (`WorkEffort`, `Social`, `Tournament`, `Meeting`, `Other`), `StartDate` + optional `EndDate` (multi-day), optional club-local `StartTime`/`EndTime` (no time zone math, `null` = all day), `RegistrationEnabled`, `MaxParticipants?` (cap on the **total head count**), `RegistrationDeadline?` (stored in UTC), `NotifyMembers` (organizer's choice in the editor, default on: announce the event and remind of the deadline, see Notifications), `ReminderSentAt?`/`DeadlineReminderSentAt?` (reset when the start or the deadline is moved), `CreatedByMemberId?`, `Questions`, `Registrations`.
- `ClubEventQuestion`: `Text`, `SelectionMode` (`SingleChoice`/`MultipleChoice`), `IsRequired`, `AllowQuantities` (only for multiple choice: members enter a number per option, e.g. 2x Schnitzel), `LimitQuantityToHeadCount` (default `true`: a quantity can't exceed the registration's head count, e.g. meals; `false`: up to `ClubEvent.MaxQuantity` = 99, e.g. drinks; always `true` without quantities), `Options` (`ClubEventQuestionOption`: `Label`).
- `ClubEventRegistration`: `MemberId` (a `ClubMember`), `HeadCount` (1-50), `Comment?`, `RegisteredAt`, `Answers` (`ClubEventRegistrationAnswer`: option id + `Quantity`, 1 unless the question allows quantities, then 1..HeadCount). Unique on `(ClubEventId, MemberId)`.
- `Update(EventData)` syncs questions/options by id (like `SubscriptionPlan.SetParticipants`); answers to removed options are deleted, registrations are kept. Disabling the registration keeps existing registrations.
- `Register` creates or replaces the member's registration and validates: registration enabled, deadline not passed, event not over, capacity (others + new head count ≤ max, `ClubEventFull` carries the remaining places), required questions answered, single choice ≤ 1 option, options belong to the event. `Unregister` is blocked after the deadline; organizers use `RemoveRegistration` (no deadline check).

### API / Authorization

- `ClubEventsController` (`api/Clubs/{clubId}/ClubEvents`): list by date range (`GET ?from=&to=`, events overlapping the range), detail, create/update/delete, `PUT/DELETE {id}/registration` (own registration), `DELETE {id}/registrations/{registrationId}` (organizer), `GET {id}/export` (ClosedXML, texts in `Resources/Localization/Export.ClubEvent(.de).resx`).
- Reading and registering require `AuthorizationPolicies.ClubMember`. Planning requires `AuthorizationPolicies.ClubEventManager` (`Maintainer`, `SportsDirector`, `YouthSportsDirector`, `Admin`). Policies are set per action, not on the controller. The FE mirrors this in `ClubEventHelpers.CanManage`.
- The current member is resolved with `ClubEventQueryExtensions.GetClubMemberId` (`MemberType.ClubMember`, never `Single`).
- The description is Markdown and rendered like the announcement text (`IClubEmailRenderer.RenderMarkdown`, see Club Announcements): `ClubEventDto` carries `Description` (Markdown, for the editor) and `DescriptionHtml`. `POST preview` (`PreviewClubEventDescription`, `ClubEventManager`) renders an unsaved description for the editor. The FE shows it with `AnnouncementBody`.
- `SaveClubEventModel` has nullable texts on purpose: MVC treats non-nullable strings as required and would answer with a generic 400 instead of the domain's localized error code.

### FE

- `Pages/ClubShell/Calendar`: `Calendar.razor` (`/clubs/{id}/calendar`, hero with the next event, "Upcoming" list grouped by month with a past-events toggle, and a CSS-grid `MonthCalendar` that shows dots on phones), `ClubEventDetail.razor` (`/clubs/{id}/calendar/{eventId}`, share target), `ClubEventEditor.razor` (`/new` and `/{eventId}/edit`, Markdown description with an Edit/Preview switch and formatting help, question builder with templates). `UpcomingEvents.razor` shows the next 3 events on My Club.
- `ClubEventsStore.UpcomingEvents` is isolated from `Events` (calendar range) so the calendar can't overwrite the My Club card.
- Sharing: `App.shareOrCopy` (native share sheet, clipboard fallback) and `App.copyToClipboard` in `js-helpers.js`, plus a `https://wa.me/?text=` link with title, date, location and the absolute event url (`ClubEventHelpers.ShareText`).

### Deep links / login return url

- Shared links require a login. `RedirectToLogin` and the 401 handler call `NavigationManager.NavigateToLoginAndReturn()`, which passes the current page as `returnUrl`. `LogIn.razor` only follows local return urls (`NavigationManagerExtensions.IsLocalReturnUrl`, prevents open redirects).
- `ClubWithStoreLayout` stops when the profile could not be loaded (not signed in) instead of redirecting to access denied, and `App.razor` keeps the club of a `/clubs/{id}/...` deep link after login instead of switching to the favorite club.

## Club Announcements (News)

### Overview

The club posts news for its members: a title and a Markdown text, optionally pinned, with an expiry date and attached files. Members see the news on My Club (latest 3) and in the news list. An announcement can additionally be sent as email (with its attachments) to a group of members. Members who are not active see them without the author.

### Domain Model (`Bookennis.Domain/ClubAnnouncements`)

- `ClubAnnouncement` (`TenantDomainEntity`, aggregate root): `Title`, `Body` (Markdown, max 10,000 characters), `IsPinned`, `ExpiresOn?` (last day it is shown to members, compared with the UTC date), `PublishedAt`, `CreatedByMemberId?`, `Attachments`, and the last email dispatch (`EmailSentAt?`, `EmailAudience?`, `EmailRecipientCount?`, set by `MarkEmailSent`).
- `ClubAnnouncementAttachment`: `FileName`, `ContentType`, `Size`. The file itself is in `ClubAnnouncementAttachmentContent` (own table, navigation `Content`), so including the attachments never loads the files - only load `Content` when the bytes are needed.
- `AddAttachment(fileName, data)` validates: file type by extension (`ClubAnnouncementAttachment.AllowedFileTypes`: PDF, images, Office/OpenDocument, txt, csv, ics - **the content type always comes from this map, never from the upload**), not empty, max 5 attachments, 5 MB per file, 10 MB in total (emails!). The file name is normalized (no path, no control characters, max 150 characters). The limits are mirrored in `ClubAnnouncementLimits` (Shared) for the FE.
- `ClubAnnouncementAudience` (Domain + a copy in Shared): `AllMembers`, `ActiveSeasonMembers`, `Youth` (under 18), `Roles` (members with one of the given `MemberRole`s).

### API / Authorization

- `ClubAnnouncementsController` (`api/Clubs/{clubId}/ClubAnnouncements`): list (`GET ?includeExpired=&take=`, pinned first, then newest), detail, create/update/delete, `POST preview` (renders unsaved Markdown), `POST|DELETE|GET {id}/attachments[/{attachmentId}]`, `POST email-recipients` (number of addresses of an audience) and `POST {id}/email`.
- Reading requires `AuthorizationPolicies.ClubMember`, writing and emailing `AuthorizationPolicies.ClubAnnouncementManager` (`Maintainer`, `SportsDirector`, `YouthSportsDirector`, `Admin`). Policies are set per action; the FE mirrors this in `NewsHelpers.CanManage`.
- **Expired announcements (and their attachments) only exist for managers.** The controller checks the manager policy with `IAuthorizationService` and passes `CanManage` to the read handlers, which also hide the email details from other members.
- The text is rendered by `IClubEmailRenderer.RenderMarkdown` (same Markdown pipeline and sanitizer as the emails, but links open in a new tab and images are removed because the CSP only allows images from the app). DTOs carry `Body` (Markdown, for the editor) and `BodyHtml`; list items carry a plain text `Excerpt`.
- Attachments are always served as a download (`Content-Disposition: attachment`), never inline.

### Sending as email

- `SendClubAnnouncementEmail` resolves the recipients (`ClubAnnouncementRecipients.Resolve`, built on `MemberFilterQuery`: one recipient per email address, children without an email are reached via a parent, the owner of an address is the one addressed; addresses of users who switched announcement emails off in their notification preferences are left out, also in the recipient count), stores the dispatch on the announcement and sends one `SendClubAnnouncementEmailBatch` (`[OutOfBand]`, Hangfire) per 50 recipients.
- The batch sends the club email `ClubEmailType.Announcement` via `SendClubEmail` to each recipient. `{{ announcement.body }}` is a `MarkdownText`, which is inserted into the template as Markdown instead of being escaped like plain strings.
- **Email attachments**: `SendClubEmail` has an optional `Attachments` list (`Fusonic.Extensions.Email.Attachment(name, uri)`). The email job only carries the uri; `ClubAnnouncementAttachmentResolver` (`IEmailAttachmentResolver`, appended in `SimpleInjectorConfiguration`) loads `club-announcement-attachment:{id}` from the database when the email is sent. For other sources add another resolver.
- Sending again is possible (the FE warns); nothing prevents a recipient from getting an announcement twice.

### FE

- `Pages/ClubShell/News`: `News.razor` (`/clubs/{id}/news`, list, managers can show expired ones), `NewsDetail.razor` (`/clubs/{id}/news/{announcementId}`, target of the email and push link; managers get a "Manage" card with the email status, send, edit, delete) and `NewsEditor.razor` (`/new` and `/{announcementId}/edit`: Markdown text with debounced preview, pin, expiry, attachments, and for new announcements "also send as email").
- Attachment changes in the editor are applied on save: create/update, then remove, then upload, then (optionally) send the email. Files are read into memory when they are selected, because the browser file is gone once the `InputFile` is re-created.
- `AudiencePicker` (audience + roles + live recipient count) is shared by the editor and `SendAnnouncementEmailDialog`. `AnnouncementBody` renders the sanitized html with the Markdown styles.
- `ClubAnnouncementsStore.LatestAnnouncements` (My Club card `LatestNews.razor`) is isolated from `Announcements` (news list). Texts are in `NewsLocale(.de).resx`.

## Account & Onboarding

- The account pages (`Pages/Account`: login, register, forgot/reset password, email confirmations) use `Components/Shared/AuthShell.razor`: a brand panel ("club management & booking for every club", **100% free**, feature list) plus the page card. Secondary pages pass `ShowFeatures="false"`; on phones the panel is compacted so the form stays above the fold.
- `PasswordRequirements.razor` shows the rules of `PasswordValidation.Rules` as a live checklist (use `PasswordField` with `Immediate="true"`).
- The address (`Street`, `City`, `ZipCode`) is optional everywhere (registration, profile, DTOs send `null`/empty). The profile completion banner only asks for first/last name, birthday and profile picture, and can be dismissed for good (`User.ProfileCompletionBannerDismissedAt`, `DismissProfileCompletionBanner`).
- Users change their own email via `RequestEmailChange` (current password required, lockout on failure) → `SendEmailChangeLink` mails a link to the new address → `ConfirmEmailChange` changes it and notifies the old address (`EmailChanged`). Admins use `ChangeUserEmail`, which shares `SendEmailChangeLink`. Password changes go through `ChangePassword`.
- Credential changes require the `AuthorizationPolicies.AccountOwner` policy (a signed-in user with a cookie, never an API key). Guest links were removed; the old guest link (`/account/guestLogin`) shows an info page (`LoginGuest.razor`) that explains how to sign in instead.
- The router re-creates the current page when the auth state is (re)notified, e.g. on app start. Pages that consume single-use tokens (`ConfirmEmail`, `ConfirmEmailChange`) share one request per token and the handlers are idempotent; never call `IAuthStateChanged.AuthStateChanged()` from `OnInitializedAsync` of such a page (it loops), reload with `forceLoad` instead. `ConfirmEmailChange` uses `NoNavigationLayout` because `NotAuthorizedLayout` redirects signed-in users.

### Clubs register themselves (`RegisterClub`)

- `/register-club` (`Pages/ClubRegistration/RegisterClub.razor`, `NoNavigationLayout`, public page; the form only for signed-in users) → `POST api/ClubRegistration` (`ClubRegistrationController`, policy `AccountOwner` = cookie only, never an API key, `EmailPolicy` rate limit, `[DisabledInDemo]`). Linked from the landing pages, the club picker (`SelectClubDialog`, also shown to a user without a club; `App.razor` lets such a user stay on `/register-club`) and the club switcher.
- `RegisterClub` needs a confirmed email (`ClubRegistrationEmailNotConfirmed`) and refuses a user who became admin of a club in the last 7 days (`ClubRegistrationTooSoon`; more clubs are set up by the platform administrator). It creates the club like `CreateAdminClub` (`ClubCreation`: play modes of the sport, region, 30-day `Trial` basis), `CourtCount` courts of the main sport ("Platz 1"/"Tisch 1", English names in the United States, alias = number, indoor by sport), the first season and the user as `ClubMember` with `Admin`. Invalid answers: `ClubRegistrationInvalid` with the field as detail 0.
- Member count, current system and phone are **not stored**: `IClubRegistrationNotifier` sends them to the support mailbox `Platform__SupportEmail` (default `support@clubnetz.app` in `appsettings.json`, in German; without it to the platform administrators), reply-to = the registrant, and welcomes the registrant (trial end, next steps, reply-to = the support mailbox). Texts in `Resources/Localization/ClubRegistrationEmails(.de).resx`, view `Emails/BillingEmail` (`BillingEmailViewModel` keeps plain lists: Hangfire can't read back lists made with collection expressions).

### Platform moderation: deactivated clubs and blocked users

- **Deactivate a club** (`SetAdminClubDeactivated`, `Club.DeactivatedAt`, admin panel club page): it disappears from `GetAvailableClubs`, `BecomeClubMember` refuses it, `GetClubAccess` reports `IsDeactivated` (no basis, no modules) and `ClubModuleFilter` answers 412 `ClubDeactivated` to everybody but application administrators on every club endpoint except those marked `[AllowWhenDeactivated]` (club profile, club information: the app needs them to show the deactivated page). `AuthenticateClubApiKey` rejects keys of a deactivated club. Booking and event reminders and the weather skip it; billing goes on, but `BillingNotifier` sends it no emails (its admins can't open the billing page), so support settles a paying club directly. The FE shows `ClubLocked` in its deactivated form (`IClubProfileStore.IsClubDeactivated`), also to club admins (no billing, no settings). New jobs or club-wide emails must skip deactivated clubs too. Its admin may still register a new club (`RegisterClub`); the notice to support then warns about the deactivated club.
- **Block a user** (`SetAdminUserBlocked`, `User.BlockedAt`, admin panel user page): `LoginUser` answers `AccountBlocked` (only with the right password), `BlockedUsers` signs a blocked user out on the next request (cookie `OnValidatePrincipal`, cached 30 s, chained before the security stamp check; blocking also renews the stamp), `AuthenticateClubApiKey` rejects their keys and `ImpersonateUser` refuses them. A password reset does not lift a block (unlike the lockout). Platform administrators can't be blocked. The user stays in their clubs and is not told.

### Contact support (`ContactSupport`) and support requests

- "Contact support" in the account section of the menu (`NavMenu`, `SupportDialog`: type question/problem/wish, subject, message) for the staff roles of the selected club (`ActiveMembership.StaffRoles`, the menu keeps a copy) and support mode, hidden in the demo. `POST api/Clubs/{clubId}/Support` (`SupportController`, policy `ClubStaff` = cookie only, never an API key; `[AllowWithoutBasis]` and `[AllowWhenDeactivated]` because locked clubs need support most; `SupportPolicy` rate limit, 5 an hour per user, apart from the per-IP `EmailPolicy`; `[DisabledInDemo]`) returns the number of the request.
- The request is stored (`SupportRequest`: club, sender, type, subject, message, page = path only without query, browser, app version, `DoneAt`/`DoneByUserId`; gone with the club and with the sender's account, cascades). Subject ≤ 120, message ≤ 4,000 characters (`SupportRequestInvalid`, field as detail 0); page, browser and version are cut to 300, never refused. It is not written to the audit log (`AuditChangeCollector.IgnoredTypes`: the text must go with the account), it is part of the personal data export, and `scripts/review/pseudonymize.sql` / `scripts/screenshots/pseudonymize.sql` delete it.
- Emails: to `SupportRecipients` (the support mailbox `Platform__SupportEmail`, else the platform administrators; shared with `ClubRegistrationNotifier`) with number, type, club, sender, roles and context, reply-to = the sender, button to `/admin/support?request={id}`. The sender gets a confirmation with the number in their language, reply-to = the support mailbox (never the address of an administrator; without a mailbox no reply-to); a failing confirmation is logged and keeps the request. Texts in `Resources/Localization/SupportEmails(.de).resx`, view `Emails/BillingEmail`.
- Admin panel "Support" (`/admin/support`, `SupportRequests.razor`, `SupportRequestDialog`): open/done/all, the request with its context, "reply by email" (mailto) and mark as done / open again. `api/Admin/SupportRequests` (`ApplicationAdministrator`): list (newest 200), detail, `{id}/Done`, `{id}/Reopen`. The answer itself goes by email.

## Login Protection, Rate Limiting & Health

- **Sessions end with the security stamp**: the cookie events in `IdentityAndAuthenticationConfiguration` set `OnValidatePrincipal = SecurityStampValidator.ValidatePrincipalAsync` (replacing the events had dropped Identity's check). A changed password, email or a deleted account ends the other sessions within the validation interval (30 minutes); a rejected cookie answers 401 on `/api`. Keep it when changing the events, chain an extra handler instead of replacing it. The security tests check the stamp on every request (`SessionSecurityTests`).
- Failed password checks lock the account (`IdentityAndAuthenticationConfiguration`: 5 attempts, 15 minutes). Always call `CheckPasswordSignInAsync(..., lockoutOnFailure: true)` when checking a password (login, re-authentication for email change / account deletion). A successful `ResetPassword` lifts the lockout.
- Don't reveal whether an email is registered: `LoginUser` answers unknown email and wrong password with `InvalidCredentials` (and only reports `NotAllowed`/unconfirmed email when the password was right), `ConfirmEmail`/`ResetPassword` treat an unknown email like an invalid token, `ForgotPassword` always succeeds.
- `RateLimitingConfiguration` adds per-IP fixed-window policies: `AuthenticationPolicy` (10/min: login, confirm email, reset password, change password, delete account) and `EmailPolicy` (5/15 min: register, forgot password, change email). Apply them with `[EnableRateLimiting(...)]` on anonymous or credential-checking endpoints. Rejections are 429 with an `ErrorCodeResponse` (`TooManyRequests`), which `SnackbarExtensions.ShowErrorDetails` localizes. The client IP comes from `X-Forwarded-For` (`UseForwardedHeaders`, rightmost entry only).
- The Swagger UI and the OpenAPI document with all endpoints are only exposed in Development; the document of the club API is public (see Club API Keys & OpenAPI). `/health` is an anonymous health check (includes the database).

## Club API Keys & OpenAPI

### Overview

Club admins connect their own scripts and tools to their club with an API key (`Authorization: Bearer cnz_...`). There is no separate public API: a key is accepted by the club endpoints the app itself uses (`api/Clubs/{clubId}/...`).

- **A key acts as the user who created it** (`ClubApiKey.CreatedByUserId`), limited to its club. The request runs with that user's id, so handlers, the audit metadata and "don't notify the user who caused it" work unchanged. There is no user-less service account - don't build handlers that expect one.
- A key is rejected (401) when it is unknown, expired, used for another club or for a route without `{clubId}`, or **when its creator is no longer a `ClubMember` with `MemberRole.Admin` in the club** (`ClubApiKeyStatus.CreatorNotAdmin` in the list). An administrator in support mode has no member and therefore can't create a key (`ApiKeyCreatorNotClubAdmin`), only view and revoke.
- A read-only key (`IsReadOnly`) may only send GET/HEAD requests; `ClubApiKeyReadOnlyFilter` (global MVC filter) answers everything else with 403 `ApiKeyReadOnly`, also POST endpoints that only read (previews, conflicts).

### Domain / handlers

- `ClubApiKey` (`Bookennis.Domain/Clubs/ApiKeys`, `TenantDomainEntity`): `Name`, `KeyHash` (SHA-256 hex of the key, unique), `KeyPrefix` (first characters, for the list), `IsReadOnly`, `CreatedByUserId` (cascade), `ExpiresAt?`, `LastUsedAt?`. `ClubApiKey.Create` returns the entity and the key; **the key is never stored and only returned by `CreateClubApiKey`**. Revoking deletes the row.
- `Business/ClubApiKeys`: `GetClubApiKeys`, `CreateClubApiKey` (max `ClubApiKey.MaxKeysPerClub` = 20), `DeleteClubApiKey` and `AuthenticateClubApiKey` (used by the authentication handler; writes `LastUsedAt` at most every 5 minutes; ignores the tenant filter on purpose, see `ClubApiKeyQueryExtensions.ClubAdmins`).

### Authentication / authorization

- `ClubApiKeyAuthenticationHandler` (scheme `CustomAuthenticationSchemes.ClubApiKey`, not a default scheme) builds a principal with the creator's `sub`, the role `User` (**never `Administrator`**, even if the creator is one) and the `ClubApiKeyClaims`.
- **Closed by default**: a key only reaches endpoints whose policy lists the scheme (`CustomAuthenticationSchemes.CookieOrClubApiKey`). These are the club policies in `AuthorizationConfiguration`; `ApplicationUser`, `AccountOwner`, `ApplicationAdministrator`, `OwnsSubscriptionPlan` and `ClubApiKeyManager` stay cookie-only, so profile, account, push, admin panel and the key management itself can't be called with a key. A new club endpoint is reachable with a key as soon as it uses a club policy; a club endpoint that only has `ApplicationUser` at the controller needs `AuthorizationPolicies.AnyMember` (see `MembersController.GetBookingHistory`).
- `ClubApiKeysController` (`api/Clubs/{clubId}/ClubApiKeys`, policy `ClubApiKeyManager` = signed-in Admin): list, create, delete.
- Requests with a key are limited to `RateLimitingConfiguration.ClubApiKeyRequestsPerMinute` (120) per key by the global limiter; signed-in users are not limited there.

### OpenAPI

- `Infrastructure/Swagger/ClubApiDocument`: the document `club` contains exactly the endpoints whose policies accept the key scheme (derived from the endpoint metadata, nothing to maintain by hand) and is served in every environment at `/api/openapi/club.json`. The document with all endpoints (`/api/openapi/v1.json`) and the Swagger UI only exist in Development.
- The description in `ClubApiDocument.Info` is the documentation integrators read; update it when the rules above change.
- `OperationNameFilter` gives every operation an id and a summary derived from the action name ("Get club announcements") unless the action has an XML `<summary>`; the XML comments of controllers, actions and models are included in the documents. A comment on a controller, action or shared model is therefore public documentation.
- The club document is sent with `Access-Control-Allow-Origin: *` (`Program.cs`) so the landing page can load it. The only other CORS exception is `GET api/Billing/catalog` (the price page of the landing page, `ClubBillingSecurityTests` checks that `quote` stays closed); the API itself is not callable from other websites.

### Security tests (`Bookennis.Api.Tests/Security`)

- `ApiSecurityFixture` starts **the real app** (`Program.cs`, Production environment, `WebApplicationFactory`) against its own copy of the test database and seeds two clubs. `ClubApiKeySecurityTests` attack it over HTTP. They run with `dotnet test`, so also in CI.
- **The sweeps read every endpoint from the running app** (`ApiEndpoint.All`), nothing is listed by hand: a new endpoint is attacked automatically. They check that a key is only accepted on the routes of its club, that every kind of rejected key (unknown, expired, revoked, other club, creator no longer admin) gets 401 everywhere, that a read-only key gets 403 on every write, and that a key of club A never reads or changes anything of club B.
- Leaks are detected with a canary: every text of club B contains `ApiSecurityFixture.Canary`, which must never appear in an answer to club A. Changes are detected with `Fingerprint` (a hash over all rows with the club's `ClubId`). A probe middleware reports who a request really ran as (`ApiResponse.RanAsKey`), so the tests don't have to guess from status codes.
- `ControllersOpenToKeys` in the test is the reviewed list of controllers a key can reach. **A new club controller fails the test until it is added there on purpose**; `ClubApiKeys`, `PaymentAccount`, `Payments`, `MembershipPlans`, `Memberships`, `MembershipPayments`, `CourtSales`, `Clubhouse`, `PlayRequests`, `PlayerGroups` and `Accounting` must never be in it.
- When you add a tenant entity that a club endpoint returns or changes by id, seed one in `ApiSecurityFixture.AddClub` (with the canary text) and add its route parameter to `ApiEndpoint.Value`, otherwise the sweeps call that endpoint with an id that does not exist.
- **`IgnoreQueryFilters()` switches the tenant filter off for the whole query, not only for the set it is called on.** A query that uses it for players of other clubs must filter its root entity by the club explicitly (`booking.ClubId == currentClub.Id`). The sweeps found exactly this in `GetBookings`, `GetBooking`, `GetUpcomingBookings`, `GetMemberBookingHistory` and `GetMember`.
- Handler tests (`TestBase`) can't test tenant isolation: the tenant set with `SetTenantId` does not reach the handler's `AppDbContext`, so the tenant filter is off there. Test isolation between clubs in the security tests.

### The website (clubnetz.app)

- `website/` is served as plain files (no build step when deployed) by the Coolify app `clubnetz:master-landing-page` (build pack Static, base directory `/website`, nginx with `try_files … $uri/index.html` and `error_page 404 /404.html`). **It is published with production**: Coolify builds it from the `production` branch, and `deploy.yml` triggers it after the app (secret `COOLIFY_WEBSITE_WEBHOOK_URL`). Merging to `master` publishes nothing; links on the website to new app features go live together with them. Keep every link root-relative (`/de/…`). **The pages are generated**: edit `website-src/`, then run `dotnet run scripts/website/build.cs` from the repository root and commit both. Never edit a generated page in `website/` by hand; `website/.generated` lists them, and the generator deletes a generated file whose source is gone. Hand-written: `website/docs/**`, `styles.css`, `site.js`, images.
- Sources: `website-src/layout.html`, `partials/{header,footer,tutorials-teaser}.{en,de}.html`, `pages/{en,de}/**.html` (the path is the URL; English at `/`, German at `/de/`), data in `website-src/data/`: `strings.json` (texts of the generator), `prices.json` (snapshot of `api/Billing/catalog`; refresh with `-- --prices https://my.clubnetz.app/api/Billing/catalog`), `media.json` (screenshot sets with alt texts), `videos.json` (tutorials).
- A page starts with front matter in an HTML comment: `key` (the same in both languages, makes the hreflang pair), `title`, `description`, optional `crumb`, `parent` (breadcrumb), `nav`, `url`, `robots`, `og`. `<!--head-->…<!--/head-->` adds JSON-LD. Placeholders: `{{url:key}}`, `{{demo}}` / `{{demo:Persona}}` (demo login with club and person preselected), `{{app}}`, `{{register}}`, `{{calculator}}`, `{{price:license|member|courtmax|courtmin|discount|guarantee|module:X|package:key}}` (courtmax = first tier, courtmin = last tier), `{{courttiers}}`, `{{example:courts:members:package}}`, `{{prices}}`, `{{media:set}}`, `{{video:slug}}`, `{{videos}}`, `{{breadcrumb}}`. An unknown key, placeholder or a broken internal link fails the build; titles over 65 and descriptions outside 70–165 characters are warnings.
- **Prices are live**: every price is a `<span data-price>` with the value of the snapshot, and `website/site.js` replaces it with the value from `GET https://my.clubnetz.app/api/Billing/catalog` (the CORS exception above), using the same formulas as `BillingCalculator` (list = license + Σ tier price × courts in that tier + courts × package/modules + members × perMember). Change both when the formula changes. Locally: `?catalog=http://localhost:<port>/api/Billing/catalog` (only honoured on localhost).
- Tutorial videos: recorded from the demo seeding (`scripts/videos/`), the files are uploaded to YouTube by hand; a video with a `youtubeId` in `videos.json` gets a click-to-load `youtube-nocookie.com` player (nothing loads from YouTube before the click) and a `VideoObject`, without one the page shows the poster and the steps. Short silent loops in `website/videos/{lang}/` play in the screenshot frames.
- `scripts/website/og/render.sh` renders the link previews `website/og/{en,de}.jpg`.
- What the website says about features must hold in the app: module names and what they gate (`[RequiresModule]`), the demo personas, members join themselves or are imported from a file by an admin (Member management) and invited by email.

### Documentation on the landing page

- `website/docs/api/index.html` and `website/de/docs/api/index.html` (static, like the rest of `website/`): guide, tested examples, errors, limits and the endpoint reference. The landing pages link to them (nav, card in "For the board", section `#api`, FAQ, footer) and the API keys page of the app links to the guide.
- The reference is not written by hand: `website/docs/api/reference.js` (plain JavaScript, no dependencies, inserts everything as text) loads `https://my.clubnetz.app/api/openapi/club.json` and renders it. For a local preview serve `website/` on localhost and append `?openapi=http://localhost:<port>/api/openapi/club.json` (only honoured on localhost).
- **Keep both languages and the app in sync**: when the rules of the keys change (limits, status codes, what a key can reach), update both docs pages, `ClubApiDocument.Info` and the how-to card in `ApiKeys.razor`.

### FE

- `Pages/ClubShell/Club/ApiKeys.razor` (`/clubs/{id}/api-keys`, admins only, link in the "Settings" group of the `NavMenu`) and `Dialogs/CreateApiKeyDialog.razor` (name, validity, read-only or read and write). The new key is shown once in the page and only kept in the component. The page also explains the usage (curl example, link to the OpenAPI document and to the guide on the landing page). Texts are in `ClubApiKeysLocale(.de).resx`, store: `IClubApiKeysStore`.

## Navigation & Club Switcher

- `Shared/NavMenu.razor` keeps member pages and staff pages apart; all role rules are in two properties. `Sections` holds what members use: the untitled club section (My Club, Book, News, Calendar, Looking for players; support mode shows the booking plan instead of My Club/Book), "Me" (My membership, My statistics, Season Wrapped, Subscription planner; not in support mode) and "Club" (Leaderboard). `StaffGroups` holds the staff pages below the "Management" divider (shown only when a group has items), as collapsible groups: "Play & courts" (Planner, Court blockings, Badges, Club statistics), "Members" (Members, Membership plans, Membership fees), "Money" (Clubhouse tabs, Court sales, Accounting) and "Settings" (Club settings, Email templates, Permissions, API keys, Plan & billing). "Account" stays at the bottom. A link is only listed in the place of its topic, whatever role sees it; empty sections and groups are hidden. Support mode shows the staff groups as for an admin.
- The staff groups start expanded; the keys of the groups the user collapsed are kept in localStorage `clubnetz-nav-groups` (JSON array of `play`, `members`, `money`, `settings`). The group of the open page is always expanded again (on navigation and when the club profile arrives).
- Club admins (not support mode) whose club lacks at least one `ClubModule` get "Add modules" in "Settings": it links to the billing page with a chip counting the missing modules, and is never shown as the active page (the billing link is). Members never see it.
- Texts are in `NavigationLocale(.de).resx`: `Section_*` for sections and the divider, `Group_*` for the staff groups (`Group_Play@Table` for table sports).
- Who sees what must match the backend policies: Clubhouse (ClubhouseHost, Admin), Members (Admin, Maintainer), Court sales / Membership plans / Membership fees (Admin, Treasurer), Finances (Admin, Treasurer, Auditor), Court blockings (Admin, Maintainer, SportsDirector), Badges (Admin, SportsDirector, YouthSportsDirector), Club statistics (Admin, Maintainer), Club setup (Admin).
- Members who are not active (`IClubProfileStore.IsActiveMember`, see Members, Former Guests & Active Members) don't get Leaderboard, own statistics, Season Wrapped and the subscription planner.
- Pages have no title heading in the content (no `PageHeader`): the nav shows where the user is, the browser tab gets the `<PageTitle>`.
- `Components/Shared/ClubSwitcher.razor` (top of the drawer) shows the open club with the own roles and lists the clubs of the user (`IProfileStore.Clubs`, from `GetUserProfileResult.Clubs` with name and roles). Switching is `NavigationManager.SwitchToClub` (full page load, the stores still hold the data of the other club). "Join another club" opens `SelectClubDialog` (searchable cards, without the clubs the user is already a member of), which `App.razor` also shows to a user without a club. `ClubAvatar` draws the club initials on a color derived from the club id.

## Admin Panel & Support Mode

### Overview

The operator of the installation (ASP.NET role `Administrator`, policy `ApplicationAdministrator`) supports the club admins. **Club features are never rebuilt in the admin panel**: the administrator opens the club itself and works in the same pages as its club admin (support mode). The admin panel (`/admin`) only holds what belongs to the platform.

### Support mode

- The backend lets application administrators pass every club policy (`ClubAuthorizationHandler` and the booking/play mode handlers succeed for `IsAdministrator()`), also for clubs they are not a member of.
- `GetClubProfile` gets `SupportClubId` from the controller for administrators. Without a member in that club it returns `IsSupportMode = true`, `MemberId = 0` and the role `Admin`; with a member the administrator is treated as that member. The FE exposes it as `IClubProfileStore.IsSupportMode`.
- `ClubWithStoreLayout` and `App.razor` let administrators open `/clubs/{id}/...` of any club. `NavMenu` then shows what a club admin manages (no My Club, statistics, leaderboard, subscription planner), `SupportModeBanner` (in `AuthorizedLayout`) shows whose club is being changed and leads back to the admin panel, and My Club redirects to the club settings.
- **There is no member in support mode.** Handlers that are reachable for club admins must not require one: resolve it with `GetClubMemberId` (nullable, e.g. `CreatedByMemberId` stays `null`), never with `GetRequiredClubMemberId`. In the FE, guard everything that uses `ClubProfileStore.MemberId` (`MembersStore.LoadMember`, own bookings, the event registration form) with `IsSupportMode`.
- Entering and leaving support mode is a full page load (`NavigationManager.OpenClubAsAdministrator` / `LeaveSupportMode`), because the stores still hold the data of the club that was open before.

### Admin panel

- `Pages/Admin` (`AdminLayout`, `@attribute [Authorize(Roles = "Administrator")]`): `Dashboard.razor` (`/admin`, `GetAdminOverview`), `Clubs/Clubs.razor` (cards with the club admins as contacts, create a club), `Clubs/ClubDetail.razor` (open the club, quick links into it, club admins, add an existing user as member or first admin, name and ATP flag, delete), `Users/Users.razor` and `Users/UserDetail.razor` (clubs of the user, personal data, email, password reset, impersonation, delete).
- **Platform administrators come from the configuration only**: `Platform__AdministratorEmails` (`PlatformSettings`, separated by `;` or `,`). `PlatformAdministratorsJob` runs `SyncPlatformAdministrators` after every start and every hour: the listed accounts get the role `Administrator`, every other account loses it (both get a new security stamp, so sessions follow); only accounts with a confirmed email count; an empty or missing setting, or one where no listed email has a confirmed account, changes nothing; an email without an account is skipped. **Never add a way to make an administrator in the app**: whoever takes over an administrator's session must not be able to make more. The dashboard lists them read only.
- The styles shared by the admin pages (`admin-page`, `admin-row`, `admin-chip`, `admin-club-card`, `admin-fields`, ...) are in `AdminLayout.razor.css`; they reach the pages via `.admin-shell ::deep`.
- `Controllers/Admin/ClubsController` still has endpoints for play modes, courts, seasons, members and families of a club (`Admin*` handlers). Except for adding a member the FE no longer uses them, these things are edited in support mode - don't add new ones.

## Audit Log

### Overview

Everything that happens in the installation is recorded in one table, `AuditEvents` (`Infrastructure/Audit`), for the application administrator, who explores it at `/admin/audit`. Club admins may get a filtered view of their own club later (`ClubId` is on every entry). Decisions: no request payloads are stored, only sensitive reads are logged, entries are kept 3 years (security entries 2 years), deleted users are pseudonymized.

### What is recorded

- **Data changes** (`AuditChangeCollector`, called from `DbContextHelpers.WrapSaveChanges`): one entry per created, modified or deleted row with `{"Property": {"old": .., "new": ..}}`, in the same transaction as the change. Owned types are folded into their owner, `EntityMetadata` is left out. `IgnoredTypes` (weather, Stripe webhook payloads, push keys, identity tokens) are not logged; `RedactedProperties` (password hash, security stamp, key hash, SumUp tokens) are logged as `***`. **A new entity that holds a secret or a token must be added to one of the two lists.** `ExecuteUpdate`/`ExecuteDelete` bypass the change tracker and are not logged as data changes (only the command that ran them).
- **Commands** (`AuditRequestHandlerDecorator`, the outermost decorator): every top-level command with outcome (`Succeeded`, `Failed` with the `ErrorCode`, `Denied`), duration and actor, written outside the transaction (`AuditWriter`), so failures stay. Commands sent by a command are part of it. Queries and the older reads declared as `ICommand<T>` whose name starts with `Get` are not logged. Background commands that succeed and change nothing are left out.
- Mark commands about accounts and access with `[SecurityAudit]` (login, password, email, impersonation, API keys, deleting users). They take the subject (who it is about) from `IAuditContext.SetSubject` or the `UserId` of the request. Mark queries that hand out sensitive data (exports) with `[AuditedRead]`, and commands that run on every request with `[NotAudited]`.
- **Access denied**: requests a policy forbids (`AuditingAuthorizationResultHandler`) and `AccessDeniedException` from resource checks in controllers (`ExceptionFilter`), for signed-in users and API keys.
- **The actor** (`AuditContext`): user, name and email from the claims, the API key, the impersonating administrator, IP, user agent and `METHOD /path` (never the query string), or the job name (`AuditJobFilter`) in background jobs. One `CorrelationId` per request or job ties a command to its data changes.

### Rules

- The table is append-only: a trigger refuses UPDATE and DELETE unless `AuditWriter` sets its maintenance flag (retention job `AuditRetentionJob`, `PseudonymizeUserAsync`). Never change or delete entries elsewhere.
- A handler that deletes a user calls `IAuditContext.PseudonymizeAfterCommand(userId)` (`DeleteAdminUser`, `DeleteOwnAccount`).
- **Impersonation** (`ImpersonateUser`) keeps the administrator in the session (`ImpersonationClaims`, kept across the security stamp refresh). Entries of an impersonated session name the administrator in `ImpersonatorUserId`. `ImpersonationBanner` (in `AuthorizedLayout`) shows it and calls `POST api/Account/Impersonation/Stop` (`StopImpersonation`), which only signs the administrator back in while they still are one.
- `AuditEvents` is no club data: the security fixture leaves it out of `Fingerprint`.

### Explorer (`/admin/audit`)

- API: `Controllers/Admin/AuditController` (`api/Admin/Audit`, policy `ApplicationAdministrator`, cookie only): `GetAuditEvents` (all filters of `AuditEventFilter`, keyset paging with `Cursor` on `OccurredAt`/`Id`, no total count), `GetAuditEvent` (the parsed field changes and the other entries with the same correlation id), `GetAuditFilterOptions` (clubs, entity types of the EF model, `AuditRequestKinds.LoggedActions`: taken from the code, never a scan of the table).
- **Readable values** (`AuditReadableValues`): the explorer shows what an entry means, not only what was stored. `GetAuditEvent` returns every field with the stored value (`Old`/`New`) and a readable one (`OldText`/`NewText`, null when there is nothing better): the name behind an id as `Name (#id)`, id lists as names, times in the club's time zone (`AuditEventDetail.TimeZoneId`; the viewer's offset for entries without a club), `X.From`/`X.To` as one time span, lists of nested values one line per element, `…Cents` as money. All of it is looked up **when the log is read**, never stored (the table stays append-only, old entries get names too, a deleted record shows its id). Which record an id points to comes from the foreign keys of the EF model, then from the name (`CourtIds`, `courtId`, `DecidedByMemberId` end in an entity name). An entity is called by its `Name`, `Title`, `Opponent` or `Text` (`LabelProperties`); members and users by their name, seasons by their period. A new entity with another kind of name gets a case in `LoadLabels`.
- **A request as a whole**: `GetAuditEvent` returns the other entries of the request with their field changes (`AuditRelatedEvent`), the dialog shows the command first and each changed record below it. The list groups a request that ran one command into one row with its data changes folded in (`AuditDisplay.Group`). A page can end in the middle of a request: `AuditEventPage.RequestTail` brings the rest, the next page returns those entries again and `AuditStore` adds them by id. List items carry `EntityLabel` (the record's name of today).
- The search looks in `SearchText`, a stored generated column over the text columns with a trigram index (`pg_trgm`). A new text column that should be searchable goes into `AuditEventConfiguration.SearchedColumns` (with a migration).
- FE: `Pages/Admin/Audit` (`AuditLog.razor`, `AuditEventDialog.razor`, `AuditDisplay`), `IAuditStore`/`IAuditHttpClient`. Every filter is a query parameter of the page (`range`, `club`, `user`, `kinds`, `outcomes`, `type`, `id`, `action`, `imp`, `key`, `q`, `request`, `event` opens one entry), so views can be shared and the back button works. The links in the dialog (user, club, record, request) filter the list.
- Above the list: quick views (plain links with preset filters), a "History of …" header when the list is narrowed to a user, record or club, and the chart (`AuditChart`, `GetAuditEventCounts`: buckets of 5 minutes / hours / days / months by the time span, in the viewer's time zone via `utcOffsetMinutes`; a day or month bar narrows the range). The admin user and club pages link to their history (`?range=all&user=…` / `&club=…`).
- `ExportAuditEvents` (CSV, newest first, at most 10,000 rows) is `[AuditedRead]`: every export is logged. Values that start with `=`, `+`, `-` or `@` are prefixed with `'` so spreadsheets don't run them as formulas.

## Memberships & Payments

### Overview

A club enters its price list as membership plans per season. Members choose a plan for themselves or their family and pay the fee: online with Stripe (card, SEPA direct debit), or by bank transfer or cash, which the treasurer records. A paid order enrolls its members in the season. **Plans, the treasurer's list and "mark as paid" work without Stripe**; only the online checkout needs it.

**Enrolling by hand stays as it was.** `UpdateMemberBookingOptions` and `SeasonEnrollmentEditor` are untouched. An order is one more way to create a `MemberSeason`: removing an enrollment by hand never changes an order, and an order never removes an enrollment (not when it is cancelled, refunded, disputed or its debit fails - the treasurer decides).

### Domain Model (`Bookennis.Domain/Memberships`)

- `MembershipPlan` (`TenantDomainEntity`, aggregate root): `SeasonId` (cascade), `Name` (unique per club and season), `Description?` (plain text), `PriceCents` (0 = free plan, confirmed instead of paid), `Currency` (the club's currency when created or copied), and the rules: `MaxAdults` (1-2) + `IncludesChildren` (1/false = one member, 2/false = couple, otherwise a family: `IsGroupPlan`), `BirthYearFrom?`/`BirthYearTo?`, `RequiresApproval`, `NewMembersOnly`, `RequiresEnrolledFamilyAdult` (partner card, discount on children; only for plans for one member), `GrantsSeasonEnrollment` (`false` = passive member: paid, but not enrolled), `AvailableFrom?`/`AvailableUntil?`, `IsSelfService` (off = only the treasurer assigns it), `SortOrder`. **The price is per order, however many members it covers.**
- `MembershipOrder` (`TenantDomainEntity`, aggregate root): plan, season, a snapshot of `PlanName`/`AmountCents`/`Currency` (a plan that changes later never changes an order), `PayerMemberId?`, `Members` (`MembershipOrderMember`), `Status`, `PaymentMethod?` (`Online`, `BankTransfer`, `Cash`, `Other`; `null` for a confirmed free plan), `StripeCheckoutSessionId?`, `StripePaymentIntentId?`, `ApprovedAt?`, `PaidAt?`, `MarkedPaidByMemberId?`, `Note?` (treasurers only).
    - `MembershipOrderStatus` (Domain + a copy in Shared): `AwaitingApproval` → `AwaitingPayment` → `Processing` (SEPA debit started) → `Paid`; `Failed`, `Cancelled`, `Refunded`, `Disputed`. The transitions are methods of the order (`Approve`, `Reject`, `StartCheckout`, `MarkProcessing`, `MarkPaid`, `ConfirmFree`, `MarkFailed`, `CancelByMember`, `CancelByTreasurer`, `MarkRefunded`, `MarkDisputed`); an invalid one throws `MembershipOrderInvalidStatus`. **`MarkPaid`, `MarkProcessing`, `MarkFailed`, `MarkRefunded` and `MarkDisputed` are no-ops when repeated**, because Stripe reports things twice.
    - **A member has one membership per season and sport** (see Sports): one order whose status is in `MembershipOrder.ActiveStatuses` and whose plan shares a sport (everything except `Cancelled`, `Failed`, `Refunded`). The join table can't carry a unique index for that, so every handler that creates an order (or reopens a failed one) calls `context.LockMembershipOrders(clubId, seasonId)` (advisory lock until the transaction ends) before it checks.
- `MembershipEligibility` (static domain service): `Check(plan, today, candidates, otherFamilyAdults)` returns the reasons a plan can't be chosen (`BirthYearOutOfRange`, `TooManyAdults`, `ChildrenNotIncluded`, `NotANewMember`, `NoEnrolledFamilyAdult`, `PlanNotAvailable`, `MemberNotInFamily`, `AlreadyHasMembership`, `OnlyOneMember`, `AdultRequired`). For a plan for one member the birth years and "new member" apply to that member, for couples and families to the adults. Its tests (`Bookennis.Domain.Tests/Memberships`) are the price lists of three real clubs - add a case there when a rule changes.
- `ClubPaymentAccount` (`TenantDomainEntity`, unique per club): `StripeAccountId`, `ChargesEnabled`, `PayoutsEnabled`, `DetailsSubmitted`. Deleting the row disconnects the club.
- `StripeWebhookEvent` (not tenant specific): `EventId` (unique), `Type`, `StripeAccountId?`, `ObjectId`, `ProcessedAt?`. No payload is stored.
- `MemberSeason.MembershipOrderId?` (set null): the order that enrolled the member, `null` = by hand.

### Rules of the handlers (`Business/Memberships`)

- `MembershipPeople.Load` gives the handlers what the rules need about members (family, birth year, earlier seasons, enrollment, active order). `OrderableBy(memberId)` is who a member may order for: themself and, **as a parent**, the family - the same right that lets a parent book for children. `CreateMembershipOrder` answers anything else with 403.
- `IMembershipFulfillment.Complete(order)` is the **only** place that turns an order into `MemberSeason`s (unless the plan does not enroll). Call it when an order becomes paid or its debit starts, and save together with the status change. It adds the order's sports to members who are already enrolled, so calling it twice does no harm. `Revoke(order)` takes back what **this order** added (`MembershipOrderMember.AddedSports`, the enrollment it created via `MemberSeason.MembershipOrderId`), never what was set by hand or another order pays for. It runs when a SEPA debit fails (`checkout.session.async_payment_failed`; paying again enrolls again), when a member withdraws an order, and when a treasurer cancels a paid order with "also remove from the season" (`cancel?removeEnrollments=true`, ticked by default in `CancelOrderDialog`). Refunds and disputes don't revoke: the treasurers get an email and decide. Bookings already made stay.
- The treasurer decides who gets which plan: `RecordMembershipPayment` does **not** check the rules of the plan, only that the members belong to the club and have no membership yet.
- The payments list (`GetMembershipPayments`) is the treasurers' only list of members (they are no `ClubMemberViewer`). It carries names, family, plan and payment - **never email, birthday or address**. The one exception outside the list: treasurers may open and change a family (`FamiliesController`) to set it up for a couple or family plan, and a family shows the birthdays of its children. `MembershipOrderDto` (what members see) never carries the note or anything of Stripe.
- Support mode has no member: treasurer handlers use the nullable `GetClubMemberId` (`MarkedPaidByMemberId` stays `null`). The member's own endpoints (`MembershipsController`) need a member.
- `DeleteSeason` is rejected with `SeasonHasPayments` when the season has orders that are `Paid` or `Processing`; unpaid orders are deleted with the season. `DeleteMembershipPlan` is rejected once the plan has any order (`MembershipPlanHasOrders`).
- `MemberRemoval`: paid orders stay as the club's record without the person (the database takes the member out and empties the payer); open orders that would cover nobody are deleted. `ExportPersonalData` lists `MembershipOrders` without Stripe ids.

### Stripe (`Business/Payments`)

- Two kinds of Checkout Sessions exist: membership orders and court purchases (see Court Sales > Stripe kind discrimination). Membership behaviour is unchanged.
- **Nothing but `StripeGateway` (`IStripeGateway`) talks to Stripe.** It is a substitute in `TestFixture`; wrap calls made for a user in `StripeCalls.Run`, which turns a failure into the localized `PaymentProviderUnavailable`.
- Settings: `AppSettings.Stripe` (`SecretKey`, `WebhookSecret`, `ApplicationFeePercent` = 0). Without keys `IStripeGateway.IsConfigured` is `false`: the FE hides the online part and the endpoints answer `PaymentsNotConfigured`. Never commit keys.
- **Connect**: the installation is the platform, the club is the merchant. `ConnectPaymentAccount` creates a connected account with the full Stripe dashboard (the club pays the Stripe fees and answers its disputes, Stripe collects the requirements) and returns the link to Stripe's onboarding. The account and the onboarding link are created with the **Accounts v2 API** (`Client.V2.Core.Accounts` / `AccountLinks`, `merchant` configuration, `dashboard: full`, fees and losses collected by Stripe): Stripe refuses Accounts v1 for new Connect platforms. The account is still read with the v1 endpoint (`charges_enabled`, `payouts_enabled`, `details_submitted`), which answers for v2 accounts too. `account.updated` and `RefreshPaymentAccount` keep the status current.
- **Checkout**: `StartMembershipCheckout` creates a Checkout Session **on the connected account** (direct charge) with the name and amount inline (`price_data`) - nothing is kept in Stripe's product catalog. Payment methods are not listed in code: Stripe shows what the club switched on. A new session closes the previous one, and cancelling or marking an order as paid closes its open session (`IMembershipCheckout.ExpireSession`).
- **What the browser says proves nothing; only what Stripe answers counts.** Three ways lead to an order change, all idempotent:
  - The webhook: `POST api/Stripe/Webhook` (`StripeController`, anonymous, not a club route) → `ReceiveStripeWebhook` verifies the signature and hands the event to `StripeEventInbox.Accept`, which stores it (a known event id is acknowledged and ignored) and enqueues `ProcessStripeEvent` (`[OutOfBand]`).
  - The member coming back (Stripe recommends both): `GET Memberships/orders/{id}` first runs `SyncMembershipCheckout`, which asks Stripe for the Checkout Session of an order that waits for its payment and books a completed one. The session must name the order (`client_reference_id`). Best effort: errors are logged, the webhook books it later.
  - Missed events: the recurring `StripeEventRecoveryJob` (hourly) lists the undelivered events of every connected account (`delivery_success=false`, kept 30 days by Stripe, which retries for only 3) and feeds them into `StripeEventInbox.Accept`. The account of the listing counts, not what the event says. This does not catch events missed by `stripe listen`: the CLI is no registered endpoint.
  - `IMembershipSettlement.Settle` is the one place that books an online payment (used by the webhook and the sync); a second arrival finds the order settled. A race between the two ends in a concurrency error for one of them (`Metadata.Modified` is the concurrency token): the job is retried by Hangfire, the sync ignores it.
- `ProcessStripeEvent` **loads the object again from Stripe** instead of trusting the payload. **The club is the one the Stripe account of the event belongs to** (`ClubPaymentAccount.StripeAccountId`), and an order is only touched when it belongs to that club (the queries use `IgnoreQueryFilters()` and filter by `ClubId` themselves). An order id of another club in a session changes nothing.
- SEPA: `checkout.session.completed` with an unpaid session marks the order `Processing` and enrolls right away; `async_payment_succeeded` marks it paid; `async_payment_failed` marks it failed and mails the payer and the treasurers. A full refund (`charge.refunded`) or a dispute only changes the status and mails the treasurers.

### API / Authorization

- **Cookie only, never an API key** (money; not in `ControllersOpenToKeys`): `ClubTreasurer`, `MembershipMember` (= `ClubMember` with the cookie) and `OwnsMembershipOrder` reject keys.
- `MembershipPlansController` (`MembershipPlans`): read `MembershipMember` (members only get self-service plans, treasurers also the rest and the order counts), write `ClubTreasurer` (create, update, delete, `copy`, `sort`). Copying shifts birth years and dates by the difference of the season years.
- `MembershipsController` (`Memberships`, `MembershipMember`): `options`, `orders` (create), and per order get, `checkout`, `confirm` (free plan), delete (withdraw). **Every action on an order is authorized with the resource `MembershipOrderAuthorizationModel` and the policy `OwnsMembershipOrder`**: the payer, a covered member, a parent of a covered child, or a Treasurer/Admin of the club.
- `MembershipPaymentsController` (`MembershipPayments`, `ClubTreasurer`): list, `summary`, record a payment, `approve`, `reject`, `mark-paid`, `cancel`, `export` (ClosedXML, `Export.MembershipPayments(.de).resx`). `approve` and `mark-paid` take optional `memberIds`: the treasurer corrects who the order covers, e.g. adds the partner the member forgot (`MembershipPayments.SetMembers` -> `MembershipOrder.SetMembers`, only while `AwaitingApproval`, `AwaitingPayment` or `Failed`; once money is on its way the members are enrolled by the order). The price is per order, so it stays. As in `RecordMembershipPayment` the rules of the plan are not enforced for the treasurer, only that the members belong to the club and have no other membership in the season. In the FE a plan for one member is confirmed with one click, a couple or family plan opens `ApproveOrderDialog`; `MarkPaidDialog` shows the same block for such a plan.
- `PaymentsController` (`Payments`, `ClubTreasurer`): `configuration`, `account` (status only, never the Stripe account id).
- `PaymentAccountController` (`Payments/account/connect|refresh`, `DELETE Payments/account`): policy `ClubPaymentAccountManager` = a signed-in Admin, cookie only. **Where the money of a club goes is never decided by a treasurer or an API key.** It is its own controller because it needs the Admin role; `Payments` (status) is cookie only as well.
- `MembershipSecurityTests` attacks all of this over HTTP, including the webhook with forged, foreign and replayed signatures (the fixture runs with a known webhook secret).

### Emails

`MembershipPaymentReceived`, `MembershipApproved`, `MembershipPaymentFailed` (to the payer, or a parent for a child without email) and `MembershipNeedsAttention` (to Treasurers and Admins; the reason is a text of `Notifications(.de).resx`, `Membership_Reason_…`). They are club emails that are always sent and have no notification preference. Send them with `IMembershipNotifier` (a substitute in `TestFixture`) **after** the changes are saved.

### FE

- Stores (`Services/Store/Memberships`): `IMembershipPlansStore`, `IMembershipsStore` (`Options` for the membership page, `Current` isolated for My Club), `IMembershipPaymentsStore`, `IPaymentAccountStore`. Texts are in `MembershipsLocale(.de).resx`, helpers (amounts, chips, the sentences that read a plan back, status colors) in `MembershipHelpers`.
- `Pages/ClubShell/Club/Memberships`: `MembershipPlans.razor` (`/clubs/{id}/membership-plans`, plan cards per season, `EditMembershipPlanDialog` with a live summary, copy, sort, and `PaymentAccountCard` for the Stripe account) and `MembershipPayments.razor` (`/clubs/{id}/membership-payments`, summary tiles, filter chips with counts, rows as table on desktop and cards on phones, `RecordPaymentDialog`, `MarkPaidDialog`, export). Both for Treasurers and Admins (`MembershipHelpers.CanManage`), linked in the `NavMenu`.
- `Pages/ClubShell/Membership/Membership.razor` (`/clubs/{id}/membership`): the member's page. State of the season on top, the own orders with their next step, then the plans. A plan for one member is offered per person, a couple or family plan once with the members it can cover. Coming back from Stripe with `checkout=success` it **polls the order** (the webhook may arrive after the redirect) and then removes the query parameters. Leaving for Stripe is `NavigateTo(url, forceLoad: true)`; the CSP needs no change because nothing of Stripe is embedded.
- My Club: `MembershipCard` (only when there is something to do or to wait for), the "not enrolled" chip of `MyClubHero` links to the page, `AccountCard` shows the plan. Member administration: `SeasonEnrollmentEditor` marks how a season was entered (`MembersDetailResult.SeasonEnrollments`) and asks before a paid season (`MemberResult.PaidSeasonIds`) is switched off.

### Not built yet

Add-ons (e.g. a locker fee), booking rules per plan (a "light" membership is a price only), automatic renewal, pro-rated prices, refunds from within Clubnetz, receipts as PDF, reminders for unpaid fees.

## Accounting (Finances)

### Overview

The treasurer keeps the club's books in Clubnetz (phase 1 of issue #30: the ledger; bank import, automatic entries from payments, invoices, SEPA and importers come later). Target: Austrian clubs (Vereinsgesetz § 21: income/expense statement plus overview of assets, audited by two auditors). Simple on screen, but every entry has a money account and categories, so a balance sheet can be added without migrating.

**US clubs** (`Club.Country == UnitedStates`) keep their books too; Austrian clubs behave exactly as before. Handlers read the club's region with `context.GetAccountingRegion(clubId)` (`AccountingRegion`: `TimeZone`, `Country`, `Currency`): **"today" is always `region.Today(now)`** (local day of the club: fiscal years, invoice dates and overdue, automatic entries, audit date), `StartOfDay`/`LocalDate` for the automatic entries, `region.Culture(german)` (`RegionalCulture`) for every date and amount written by the server. Amounts stay plain cents in the club's currency. Differences for a US club: bank accounts with account + ABA routing number instead of IBAN, EIN instead of ZVR, US starting chart without tax spheres (the UI hides them), US Letter PDFs, no EPC QR code (only euros to an IBAN), CSV dates month first.

### Domain (`Bookennis.Domain/Accounting`)

- `AccountingSettings` (unique per club, no row = not set up): `FiscalYearStartMonth` (fixed once set up). `POST setup` also creates the first `FiscalYear`, a bank account, a cash box and the categories of `AccountingTemplate` (Austrian tennis club with tax spheres, or for a US club a US chart all in `NonProfit`; German or English by the request language).
- `FiscalYear`: `StartDate`/`EndDate` (12 months), `Label` ("2026" or "2025/26"), `Status` `Open`/`Closed`, `NextEntryNumber` (numbers are never reused), `OpeningBalances` (`FiscalYearOpeningBalance` per money account), `OpeningBalancesCarried`, audit (`AuditStatus`, `AuditedAt`, `AuditedByMemberId`, `AuditComment`). Closing needs the year before closed (`AccountingPreviousYearOpen`), may happen before the year ends (on purpose: the treasurer decides, reopening is possible) and creates the next year if missing (also more than a year ahead). **The years after a year follow it live**: after every change in a year (entries, opening balances, creating the next year, closing) the handler calls `AccountingBalances.CarryForward`, which gives every open following year the closing balances of the accounts the year before used (`CarryOver`, `FiscalYearOpeningBalance.IsCarried`). Those can't be set by hand (`AccountingOpeningBalancesCarried`); accounts the year before didn't use get theirs by hand in any year. Reopening needs the next year open and drops the audit; corrections in the reopened year reach the next one at once. The next year can be created by hand at most a year ahead.
- `MoneyAccount` (`Bank` with optional IBAN checked by `IbanNumber` and/or a US `AccountNumber` (4-17 digits, `UsBankAccount`) + `RoutingNumber` (9 digits, ABA check digit, `AbaRoutingNumber`; both or neither: `AccountingAccountNumberInvalid`/`AccountingRoutingNumberInvalid`), `HasBankDetails`; `Cash`, `PaymentProvider`), `AccountingCategory` (`Kind` income/expense, optional `Number`, `TaxSphere` per §§ 34 ff. BAO: non-profit area, asset management, auxiliary operation, commercial operation; the kind can't change once used), `CostCenter`. All three share `AccountingMasterData`: unique name per club (categories per kind), **archived instead of deleted once used** (`AccountingInUse`); an archived one stays on old entries but is refused for new ones (`AccountingArchived`), except on an entry that already used it.
- `AccountingEntry` (aggregate root): `FiscalYearId`, `Number`, `Date` (must stay in its year), `Text`, `Kind` `Booking` (lines `AccountingEntryLine`: category, cost center, `AmountCents` in the direction of the category, negative = refund) or `Transfer` (`MoneyAccountId` → `ToMoneyAccountId`, `TransferAmountCents`, no lines), `CounterpartyMemberId?` (set null when the member leaves) + `CounterpartyName` (kept). **Never deleted**: `Cancel` keeps number and receipts and leaves it out of every sum. Every create/change/cancel adds an `AccountingEntryChange` with a JSON snapshot (`EntrySnapshot`, incl. the receipt ids). Nothing in a closed year can change.
- `AccountingReceipt`: PDF/JPEG/PNG/WebP up to 10 MB (content type from the extension, file in `AccountingReceiptContent`), `EntryId?` (`null` = inbox). Filed under the entry number. Only inbox receipts can be deleted; saving an entry attaches the receipts it lists and puts the others back into the inbox.
- FKs from entries to years, accounts, categories and cost centers are NO ACTION. `DeleteAdminClub` deletes receipts, entries and years of the club first, because Postgres checks those FKs before the cascade of the club reaches the lines.

### Rules of the handlers (`Business/Accounting`)

- Everything that numbers entries, changes balances or closes years takes `LockAccounting(clubId)` (advisory lock per club) first.
- Reports are computed in memory from the active entries of a year (`AccountingBalances`): `GetAccountingSummary` (overview of assets per money account), `GetIncomeStatement` (by tax sphere and category, with the year before), `GetCostCenterReport`, `GetAccountSheet` (cash book with running balance), `ExportAccounting` (ClosedXML, `Export.Accounting(.de).resx`: journal, statement, money accounts; dates in the club's formats, amount headers name a currency other than euros, a US club gets the statement without spheres and masked US account numbers).
- `RecordFiscalYearAudit` needs a member with the role `Auditor` who doesn't keep the books, so neither `Treasurer` nor `Admin` (`AccountingAudit.Refusal`: `AccountingAuditorRequired`, `AccountingAuditorIsTreasurer`); support mode can't audit. `GetAccounting` narrows `CanAudit` with the same rule, because admins pass every policy.
- A category used in a closed year keeps its tax sphere (`AccountingCategorySphereInUse`): the reports of a closed, maybe audited year never change. The Excel journal lists cancelled entries without amounts.
- Receipts must start like their type (PDF, JPEG, PNG, WebP signatures); the file endpoint sends `X-Content-Type-Options: nosniff`.
- `ExportPersonalData` lists the entries that name the user as counterparty; `scripts/review/pseudonymize.sql` replaces texts and names (also of money accounts and cost centers) and deletes receipts and the history.

### API / Authorization (`AccountingController`, `api/Clubs/{clubId}/Accounting`)

- **Cookie only, never an API key** (money; not in `ControllersOpenToKeys`). `AccountingReader` = Treasurer, Admin, Auditor (all GETs incl. receipts and export), `AccountingManager` = Treasurer, Admin (every change, `members` search), `AccountingAuditor` = Auditor (`fiscal-years/{id}/audit`).
- `MemberRole.Auditor` (9, "Rechnungsprüfer") is no staff role in `ActiveMembership`: it gives no booking rights and shows no other members.
- `AccountingSecurityTests` attack it over HTTP (keys, members, host, sports director, auditor writing, treasurer auditing, the treasurer of another club with ids of club A); `ApiSecurityFixture` seeds a year, account, category, cost center, entry and receipts per club and the `AuditorOfA`.

### FE

- `Pages/ClubShell/Accounting/Accounting.razor` (`/clubs/{id}/finances`, nav section "Finances" for Treasurer, Admin, Auditor): `AccountingSetUp` until set up, then a menu of its own (`AccountingMenu`, grouped: day to day, planning and tax, reports, setup) with an address per page: `/clubs/{id}/finances/{slug}`. **The pages are the list in `AccountingPages.cs`** (slug, icon, title, who sees it); the menu, the shell and the menu search use it, and a new page needs `Keywords_finances-{slug}` in `NavigationLocale`. The menu is next to the page from 900px of page width (container query in `wwwroot/css/components/accounting-menu.css`), below that a button opens it. A hidden or unknown page leads to the overview, VAT of a club that does not charge it to the options. Parts: `AccountingOverview` (with the tax limits the club is close to), `AccountingEntries`, `AccountingReceipts` (upload from the phone into the inbox, "Book" opens the entry dialog with the receipt), `AccountingReports` (income, assets, cost centers; annual report, Excel, DATEV) and `AccountingSettings` (years, accounts, categories with cost centers). The parts inherit `AccountingComponentBase` (render on store changes, reload when the selected year changes). Dialogs: `AccountingEntryDialog`, `AccountingEntryDetailDialog`, `AccountingMasterDataDialog`, `AccountingOpeningBalancesDialog`, `AccountingAuditDialog`, `AccountingReceiptImageDialog` (images; PDFs are downloaded). Store `IAccountingStore`, texts `AccountingLocale(.de).resx`, helpers `AccountingHelpers`. The store hands `AccountingDto.Country/Currency/TimeZoneId` to `AccountingHelpers.UseRegion`: `Amount`, `Date`, `DateTime` (club time zone), `CurrencySymbol` (amount adornments) follow the club; `IsUnitedStates` hides tax spheres and BIC and shows account/routing number instead of IBAN; `L[AccountingHelpers.Regional(key)]` reads `{key}_Us` for a US club (texts without Vereinsgesetz, spheres, ZVR).
- `wwwroot/css/app.css` hides the app bar and the drawer when printing; `.no-print`/`.print-only` mark what the annual report leaves out or adds.

### Automatic entries (phase 2)

- Sources (`AccountingSource`): `MembershipFees` (paid orders: online → online account, bank transfer/other → bank, cash → cash; refunds of online payments as negative entries, dated when Clubnetz learns of them), `CourtSales` (purchases paid online, refunds), `Clubhouse` (paid tabs per club-local day and way of paying, only for days that are over; `Other` is left out), `Stripe` (fees per day as an expense on the online account, payouts/payout failures as transfers to/from the bank, disputes from the `adjustment` balance transactions of `dp_...` lost and won, in the fee category; from `IStripeGateway.ListBalanceTransactions`). Disputes don't come from the order or purchase status: it stays `Disputed` also when the club wins.
- `AccountingSourceSetting` per club and source: `Mode` `Off`/`Review`/`Book`, `Since` (payments before are left alone), `CategoryId` (income; for Stripe the expense category of the fees). The money accounts are on `AccountingSettings` (`OnlineMoneyAccountId`, `BankMoneyAccountId`, `CashMoneyAccountId`, `CardMoneyAccountId`), plus `GermanTexts` (the language of who set it up, for the texts of the entries). `UpdateAccountingAutomation` refuses a source that is on without its category or accounts (`AccountingAutomationIncomplete`).
- `SyncAccountingProposals` (hourly `AccountingAutomationJob`: one `Send` per club, so each club has its own transaction and lock; and `POST proposals/sync`) collects candidates (`AccountingProposalCollector`) into `AccountingProposal`s. `SourceKey` (`membership-order:12`, `clubhouse:2026-05-01:cash`, `stripe-payout:po_1`, ...) is unique per club: **a payment is suggested once**, whether it was booked, dismissed or is still open. Sources in `Book` mode book every open proposal; a precondition (no open fiscal year, archived account) leaves it open with `Problem` (the error code) and it is tried again next time. A Stripe error only skips Stripe (`StripeFailed`).
- Entries are created through `AccountingEntryCreation.Create` (also used by `CreateAccountingEntry` and the bank): year by date, receipts, `CarryForward`.

### Bank import (phase 2)

- `BankStatementReader` (Domain, pure) reads camt.053 (also .052/.054; only `BOOK` entries; batches with several `TxDtls` become one line each; balances `PRCD`/`OPBD` and `CLBD`), MT940 (structured `:86:` with `?20..?63` or free text) and CSV. CSV columns are recognized by German/English/US header names after any account lines (and the headerless Raiffeisen ELBA layout; for US clubs also Wells Fargo); else the import returns `NeedsCsvLayout` with a preview and the treasurer maps the columns once (`BankCsvLayout` per money account, JSON column), which wins over recognition afterwards. Amounts: decimal comma or point, thousands separators, S/H and trailing minus, `$`/`USD`, `(12.00)`, separate debit/credit (withdrawal/deposit) columns. Dates day first, for US clubs (`monthFirst`) month first. Decoding: UTF-8, else Latin-1. `BankCsvLayoutDialog` defaults to `,` for US clubs.
- `ImportBankStatement`: a file with statements of several accounts is read only for the account's IBAN (without IBAN on the account it is refused, `AccountingBankFileSeveralAccounts`); a file whose IBAN differs from the account's is refused (`AccountingBankFileOtherAccount`). `BankTransaction.Fingerprint` (hash of date, amount, reference, name, IBAN, bank id + the number of equal lines that day) is unique per money account: overlapping files add nothing twice. `BankStatementImport` keeps the stated closing balance; `GetBankStatementImports` compares it with the books (`BankMapper.BalanceAt`).
- `GetBankTransactions` gives open lines their matches (`BankMatchFinder`: active, unmatched entries and open proposals with exactly the amount on the account within 7 days) and the first fitting `BankRule` (text in name/reference or IBAN, direction, optional account). `MatchBankTransaction` (entry, or a proposal that is booked then), `BookBankTransaction` (new entry that must book the amount: `AccountingBankTransactionAmountMismatch`), `BookBankTransactionsByRules` (only lines without a match, skips what can't be booked), `Ignore`/`Reopen`. An entry is matched with at most one line per money account (filtered unique index on `EntryId, MoneyAccountId`): a transfer between two imported accounts is matched on both sides. Cancelling or changing an entry so it no longer books the amount puts the line back on the list (`BankMapper.ReopenLinesNoLongerBooked`).
- Money accounts, categories and cost centers referenced by settings, proposals, bank data or rules can't be deleted (`IsReferenced`). `DeleteAdminClub` deletes bank lines, imports, rules, layouts, proposals, source settings and settings first. `pseudonymize.sql` replaces their names, IBANs and texts.
- FE: page `AccountingReconcile` ("Bankabgleich"): suggestions (book, change and book via `AccountingDialogs.OpenDraft`, dismiss, fetch now, `AccountingAutomationDialog`), bank lines (account and status filter, import with `BankCsvLayoutDialog` when needed, match chips, book with rule, `BankRulesDialog`, ignore/reopen) and the imports with the balance check. `AccountingEntryDialog` takes a `Draft` and a `SaveFunc` for that.

### Invoices (phase 3)

- `InvoiceSettings` (one per club, `AccountingInvoicingNotSetUp` without it): address, ZVR number (shown as EIN for US clubs), contact line, the bank `MoneyAccountId` (`InvoiceMapper.EnsurePayable`: must have an IBAN, `AccountingInvoiceAccountWithoutIban`; for a US club an IBAN or account + routing number, `AccountingInvoiceAccountWithoutBankDetails`), BIC, `NumberPrefix`, `PaymentTermDays`, `Footer` (e.g. the VAT note). The club name comes from the club.
- `Invoice` (aggregate root): recipient (`RecipientMemberId?` + name, address, email as written), subject, notes, service period, `InvoiceDate`, `DueDate`, lines (`InvoiceLine`: text, `Quantity` with 2 decimals, `UnitPriceCents`, income `CategoryId`, `CostCenterId?`; a negative line is a discount, the total must be > 0), `German` (language of the PDF and emails, from who wrote it).
- Status `Draft` (changed, deleted) → `Issued` (`IssueInvoice` under `LockAccounting`: the next `NumberSequence` of the year of the invoice date, `Number` = prefix + year + `-0001`; unique filtered index, **never reused**, also when cancelled; a draft dated in the past moves to the issue day and its due date by the same term: `MoveDatesForIssue`) → `Paid` (`PayInvoice` / bank match: `InvoicePayment.Pay` books an income entry with the lines grouped by category and cost center, counterparty the recipient, and the invoice PDF as its receipt) or `Cancelled` (Storno of an unpaid invoice, keeps its number). Issued invoices are final.
- PDF: `InvoicePdf` (SkiaSharp, `PdfPaper` A4, US Letter for US clubs, embedded Lato font from `Resources/Fonts`, OFL): club, invoice details, recipient, lines with wrapping and page breaks, total, payment box with IBAN/BIC (or account and routing number)/reference and the EPC QR code (`EpcQrPayload`, QRCoder) for issued invoices in euros to an IBAN (`InvoicePdfData.HasQrCode`), footer; drafts, cancelled and paid invoices are stamped across the page. `GET invoices/{id}/pdf` (served with `nosniff`).
- Emails: `SendInvoice` sends the club emails `Invoice` / `InvoiceReminder` (`InvoiceEmailVariables`, templates `Resources/EmailTemplates/Invoice*.md`: `invoice.iban`, or `invoice.account_number`/`routing_number` when it is null; `invoice.qr_code`) to the recipient or another address, with the PDF attached through `InvoiceAttachmentResolver` (`accounting-invoice:{id}`, drawn when the email job sends it, without tenant). Reminders count (`ReminderCount`). `SendInvoice` runs under `LockAccounting`, accepts one plain address (`Invoice.IsEmail`: no lists, names or line breaks) and refuses cancelled invoices (a paid one can be sent as a copy). Sent/reminded is recorded when the email is queued, not when it is delivered.
- Bank: open invoices with exactly the amount of an incoming line are matches (`BankMatchKind.Invoice`, the one whose number is in the reference first); `MatchBankTransaction` with `InvoiceId` pays it on the account and day of the line.
- The money account of the invoice settings keeps its bank details (`UpdateMoneyAccount` refuses to clear them, `EnsurePayable`). Paying an invoice takes its categories and cost centers even when they were archived after it was written (`AccountingEntryCreation.Create(..., allowArchivedLines: true)`).
- PDFs (invoice, annual report) use `region.Culture(german)`: the club's currency and formats (Austria: `dd.MM.yyyy` in German, `d MMM yyyy` in English; US: `MMM d, yyyy`). Long head, recipient, subject and notes wrap; the footer height decides where the content ends.
- Money accounts, categories and cost centers used by invoices can't be deleted. `DeleteAdminClub` deletes invoices and settings first. `ExportPersonalData` lists the issued invoices to the user (`Invoices`); `pseudonymize.sql` replaces recipients, texts and the contact line.
- FE: page `AccountingInvoices` (status filter, open/overdue sums, `InvoiceSettingsDialog`, `InvoiceDialog` for drafts, `InvoiceDetailDialog` with PDF, issue, send, remind, pay, cancel, delete); the overview lists overdue invoices.

### Tax limits, member receipts, budget, VAT, exports, donations (issue #36)

- **Tax limits** (`ClubTaxLimit`, `TaxLimitHandlers`): `TaxLimitDefaults` (Domain) holds the suggested limits per country (Austria, Germany, Switzerland; others start empty) with the year they apply from. A club's own rows win, limits of other kinds are added by hand (`GetTaxLimits`, `SaveTaxLimits`, `SetTaxLimitValue` for days and hours the books do not know). The overview shows used/limit and warns from 80 %. They are hints, not tax advice: say so in every text. A canteen belongs to the sphere `CommercialOperation`, small club parties to `AuxiliaryOperation`.
- **Receipts from members** (`ExpenseClaim`, `ExpenseClaimsController`, page `/clubs/{id}/my-receipts`): permission `ReceiptsSubmit` (every member with a season by default; policy `ExpenseClaimSender`, cookie only). `Submitted` → `Question` ↔ `Submitted` → `Approved` → `Booked`, or `Rejected`. Files are `AccountingReceipt`s with `ExpenseClaimId`; they stay out of the inbox and become receipts of the entry on `BookExpenseClaim`. The treasurer decides about the version they saw (`SubmittedAt` travels with every decision: `AccountingExpenseClaimChanged`). Members see only their own claims, the member can delete everything that is not approved or booked. Limits: 5 files of 10 MB, 30 waiting claims, 50 MB not booked per member and 2 GB per club, 30 requests per hour and 2 at a time per user; counts and sizes are checked from the declared file sizes before anything is read. Only active members send or change claims (`ExpenseClaimSender` on POST and PUT); a former member can still see and withdraw them. Auditors get claim files only once they are booked. When a member leaves, `ExpenseClaimFiles.RemoveMembers` (called by `MemberRemoval`) deletes what nobody accepted; the IBAN goes when a claim is rejected or, for members who left, booked; a rejected claim of a former member is deleted with its files. Push only, no email. Reading receipts (`ReadAccountingReceipt`): off in the demo, PDFs up to 4 MB, 300 per club and day (`ReceiptReadingQuota`, in memory) on top of 100 per user and hour. The receipts ZIP is limited to 5 per user and hour.
- **Budget** (`BudgetLine` per fiscal year, category and optional cost center): `GetBudget` compares it with the entries of the year; closed years can't be changed.
- **Reading receipts** (`IReceiptReader`, `ReceiptReading.cs`): Claude on Amazon Bedrock (`bedrock-runtime` with the EU geo profile `eu.anthropic.claude-haiku-4-5-20251001-v1:0`, so receipts stay in EU regions; `bedrock-mantle` has no EU profiles; Haiku 5.5 needs months of usage on the AWS account, then only `ReceiptReading:Model` changes; `OutputFor` leaves out the effort for models that refuse it), off without `ReceiptReading:Region` and off per club until an admin or treasurer switches it on (`AccountingSettings.ReadsReceipts`). Photos are turned upright, scaled down and lose their metadata before they are sent. The answer only prefills the entry dialog and never overwrites what somebody typed; a failure returns nothing and the treasurer types. The text of a receipt is data, never an instruction. Rate limit `ReceiptReadingPolicy`. Tests use a substitute and never call the model.
- **VAT** (`AccountingSettings.ChargesVat`, `VatRateBp` in basis points on lines, categories and invoice lines, `Vat.Included`): amounts stay gross, the VAT is computed, never stored. The report rounds once per entry and rate. Rates per country are in `Vat`. Switching it off hides the fields, but rows that already have a rate keep showing it.
- **Exports for the tax adviser** (`AccountingExports`): DATEV booking batch (EXTF, Windows-1252, needs consultant and client number), journal as CSV (guarded against formulas), all receipts of a year as ZIP named after the entry numbers. BMD and RZL formats are not built: they need a sample file.
- **Donations** (`AccountingCategory.IsDonation`, `DonationCertificate`, `DonationSettings`): list and donors per calendar year; numbered certificates as PDF only for clubs in Germany (Austrian donations are reported to the tax office by the club itself). An entry with a valid certificate can't be changed or cancelled until the certificate is cancelled; entries with certificates always stay in the list.
- Security: all routes are cookie only and covered by `AccountingSecurityTests`. New columns with names, IBANs or free text are handled in both `pseudonymize.sql` files, `ExportPersonalData` and `DeleteAdminClub`.

### Not built yet

- A live bank connection (PSD2) and a balance sheet: left out on purpose. BMD/RZL exports: waiting for a sample file.

## What's New (Release Notes for the Clubs)

### Overview

- How clubs and members hear about new features: every user-visible change ships with a short entry in `src/release-notes/`, the app shows the entries under **What's new** (`/clubs/{id}/whats-new`), and the operator decides in the admin panel (`/admin/whats-new`) when a release is published and whether an email and a push notification go out. GitHub releases are for people who host or build Clubnetz; clubs never have to read them.
- **Every change a club or member can see needs an entry**: add `src/release-notes/unreleased/<key>.json` in the same pull request (format in `src/release-notes/README.md`). Write it for the reader, not for developers: what they can do now and where, in English and German ("du"), title at most 90 and text at most 600 characters. Pure refactorings, fixes nobody noticed and admin panel changes need none.
- **Nothing is announced automatically.** A new version arrives as a draft; publishing is always a click of the platform administrator. Exceptions that publish by themselves, in the app only (never email or push): the public demo and installations with `Platform__AutoPublishReleaseNotes=true` (for people who host Clubnetz themselves).

### Files (`src/release-notes/<version>/<key>.json`)

- One file per entry; the file name is the **key** and is unique across all versions (letters, digits, `-`). `unreleased/` holds what was merged since the last release; `scripts/release-notes/release.cs` moves it to `<version>/`, writes `_release.json` (`{ "date": "yyyy-MM-dd" }`) and the Markdown for the GitHub release.
- Fields: `audience` (`members` = everybody, `staff` = the people who run the club, `admins`), optional `permissions` (names of `Permission`, any of them is enough), optional `module` (name of `ClubModule`), optional `link` (page below `/clubs/{id}/`, e.g. `my-teams`), `highlight`, `order`, and `en` / `de` with `title` and `text`.
- The files are embedded into the API (`Bookennis.Api.csproj`, logical name `ReleaseNotes/<version>/<file>.json`; the Docker image only has `src/`). `ReleaseNotes.Parse` is strict: an unknown property, permission or module, a missing language or a too long text fails the import and `ReleaseNotesFilesTests`.
- Folders named `Releases` are ignored by `.gitignore`: the code lives in folders named `WhatsNew`.

### Domain and handlers (`Bookennis.Domain/WhatsNew`, `Business/WhatsNew`)

- `ProductRelease` (version, `ReleasedOn`, `PublishedAt`, `PublishedByUserId`, `EmailSentAt`, `EmailRecipientCount`, `PushSentAt`) with `ProductReleaseEntry` (key, audience, permissions, module, link, texts in both languages, `IsHighlight`, `IsIncluded`, `IsEdited`). Not tenant specific: the same for every club.
- `ImportReleaseNotes` (`ReleaseNotesImportJob`, triggered at every start and after the reset of the demo): upserts by key. The files are the source for who an entry is for; texts follow the files **until the operator edited the entry** (`IsEdited`). When `unreleased` gets its version the release is renamed and keeps its state. Entries whose file is gone are removed from drafts only, and only in versions the running build knows (an older build after a rollback leaves newer drafts alone); a published release never loses or hands over an entry, and an entry that joins a published release starts hidden (`IsIncluded = false`) until the operator switches it on.
- `PublishProductRelease(ReleaseId, UserId, SendEmail, Push)`: publishes (in the app), and sends the email and the push notification **each at most once per release** (`EmailSentAt` / `PushSentAt` are saved before sending, and only when there is somebody to write to and push is configured). Called for a published release it only sends what was not sent yet. `UnpublishProductRelease` takes it back to a draft; what was sent stays sent. `UpdateProductReleaseEntry` edits texts, highlight and "shown"; `SendProductReleaseTestEmail` sends the email in both languages to the administrator who asks.
- **Who is told** (`ProductReleaseRecipients`): the email only goes to the people who run a club (the staff roles plus the auditor, not the clubhouse host) of clubs that are not deactivated, with a confirmed address, not blocked, and not opted out (`NotificationType.ProductUpdate`), each address once. Members never get an email from the platform: the club tells them ("Tell my members"). Push is the operator's choice per release: nobody, the staff, or all members (members only hear the entries for members).
- `GetWhatsNewReleases(UserId)` returns the last 12 published releases with their included entries, the same for everybody, in both languages. A release is unread when it was published after `User.WhatsNewSeenAt` (never opened: after the user registered). `MarkWhatsNewSeen` sets it.
- Email: `ProductUpdateEmail.cshtml`, texts in `ProductUpdateEmails(.de).resx`, sent in batches of 50 (`SendProductReleaseEmailBatch`, `[OutOfBand]`). The link is `/whats-new` without a club; `WhatsNewRedirect.razor` opens the page in the reader's club.

### API / Authorization

- `api/WhatsNew` (`ApplicationUser`, cookie): `GET`, `POST Seen`. Drafts are never returned.
- `api/Admin/Releases` (`ApplicationAdministrator`): `GET`, `PUT {id}/Entries/{entryId}`, `POST {id}/Publish`, `POST {id}/Unpublish`, `POST {id}/TestEmail`.

### FE

- `IWhatsNewStore` (singleton) holds the releases; `WhatsNewVisibility` picks what a reader sees with the profile of the open club: audience, any of the permissions, and the module (a feature of a module the club does not have is only shown to admins, with a link to the modules). This is a filter for relevance, not security: the notes are public. **Keep its `StaffRoles` equal to `ProductReleaseRecipients.StaffRoles`.**
- `Pages/ClubShell/WhatsNew/WhatsNew.razor` marks everything as seen when opened; `NavMenu` shows "What's new" in the account section with a "New" chip; `WhatsNewCard` on top of My Club lists the unread entries (highlights first) with "Got it".
- **Tell my members**: users with `AnnouncementsManage` get a button per release that opens the news editor with a draft (`NewsEditor` `?fromRelease=<id>`, `WhatsNewPost`): title and Markdown of the entries for members, in the language of the writer. Nothing is posted or sent without the club.
- Admin panel: `Pages/Admin/WhatsNew/AdminWhatsNew.razor` (drafts first, edit dialog, publish dialog with the number of email recipients, test email, back to draft). The dashboard reminds of drafts (`AdminOverviewResult.UnpublishedReleases`).
- Website: `scripts/website/build.cs` renders the released versions into `/whats-new/` and `/de/neuigkeiten/` (`{{changelog}}`); run it after a release.

## Privacy (GDPR) & Legal Pages

- `Pages/Legal`: `/legal/imprint` and `/legal/privacy` (public, `NoNavigationLayout`), texts in `LegalLocale(.de).resx` (`LegalSection` renders lines starting with "- " as a list). The operator details differ per installation and are never committed: they come from the `Legal` section of the server settings (`AppSettings.Legal`, e.g. the environment variable `Legal__OperatorName`), are served by the anonymous `GET api/Legal` (`GetLegalSettings`) and loaded once by `ILegalStore`; the pages show a warning while the operator is not configured. Update `LegalDocument.LastUpdated` when the texts change. `LegalLinks` is shown in `AuthShell` and at the bottom of the `NavMenu`.
- Registration requires `AcceptPrivacyPolicy` (`User.PrivacyPolicyAcceptedAt`, `ErrorCode.PrivacyPolicyNotAccepted`).
- Self-service in the profile (`AccountOwner` policy): `GET api/Profile/export` (`ExportPersonalData`, JSON download of all personal data - extend `PersonalDataExport` when adding new personal data), `POST api/Profile/LeaveClub` (`LeaveClub`, removes the `ClubMember` only, never a `GuestMember`) and `POST api/Profile/DeleteAccount` (`DeleteOwnAccount`, requires the password, signs out).
- Removing members/users always goes through `MemberRemoval` (`Business/Members`) and `UserDeletion` (`Business/Users`, also used by the admin `DeleteAdminUser`): `FamilyMember.MemberId` has no FK, so family links are removed explicitly and families without a parent are deleted; upcoming bookings/recurring series without remaining players are deleted; children (`BelongsToUserId`) are handed over to another parent of their family or deleted. The last admin of a club can't leave it or delete the account (`LastClubAdmin`).
- A member can only be in one family (unique index on `FamilyMembers.MemberId`).
- Review environments of pull requests run on a pseudonymized copy of production (`scripts/review`, see its README). A new column or table that can hold personal data, free text or a secret must also be handled in `scripts/review/pseudonymize.sql`.

## Public Demo (`Demo__Enabled`)

- `AppSettings.Demo` (`DemoSettings`: `Enabled`, `ResetTime` "HH:mm" Europe/Vienna, default 04:00). Meant for its own installation (e.g. demo.clubnetz.app) with its own database and Mailpit as SMTP, **never for a real one**.
- **Data**: `Business/Demo`. `DemoContent` holds everything written in a club's language: the EU club (Austria, EUR, Europe/Vienna, German texts, tennis + padel) and the US club (USD, America/Chicago, English). `DemoSeeder` writes the entities directly (no handlers, so nothing is mailed, pushed or audited): users and members, two seasons (last year with released Wrapped, this year running), bookings relative to today (fixed random seed), recurring series, court blockings (winter break of the outdoor courts), badges, events with registrations, news, play requests, teams with practice and championship matches (home and away around today; men and youth have a home match on `visitorDay`, the day visitors see until the next reset, planned until the evening so "We're done" can be tried), a family, memberships, clubhouse tabs, court sales prices and accounting entries. When a feature gets new data that a visitor should see, add it there.
- **Reset**: `DemoReset` locks `AspNetUsers`, checks, truncates the tables of the EF model except `__EFMigrationsHistory` and `AspNetRoles`, then seeds, all in one transaction: after the migrations at startup (`MigrationStartupFilter`) and every night (`DemoResetJob`, registered only in demo mode). `DemoReset.EnsureOnlyDemoData` refuses a database with any user whose email is not `@demo.clubnetz.app` (`DemoAccounts`, children of demo users have none) or with members or bookings of a club that is not a demo club, whatever the settings say. The demo runs as **one instance**: the time of the last reset (`DemoSignIn`) lives in memory.
- **Sample bank statement** (`DemoBankStatement`, texts and amounts in `DemoBankSample` of `DemoContent`): the seeder adds open invoices, bank rules and two announced membership fees (suggestions, `AccountingAutomationMode.Review`; their plan is one nobody else paid, so the amounts are unambiguous). `POST .../Accounting/demo-bank-statement/import` (button on the Reconcile page, only with `DemoStore.IsDemo`) and `POST .../demo-bank-statement` (the same camt.053 as a file) build the statement from the books of the moment, so dates, amounts and the closing balance fit. Both first put the sample back to its start: the entries booked from it are **deleted** (real books only cancel), its invoices and suggestions are open again, missing rules come back. 404 outside the demo (`CreateDemoBankStatement` checks `Demo.Enabled`), `AccountingManager`, never with an API key. Tests: `DemoBankStatementTests`, `AccountingSecurityTests`.
- **Accounts**: `DemoPersona` (Admin, Member, Parent, Trainer, Treasurer, ClubhouseHost, TwoClubs), one public password `DemoAccounts.Password`. `GET api/Demo` (anonymous, `GetDemoInfo`) tells the FE whether it is the demo and lists the accounts; outside the demo it returns only `IsEnabled = false`.
- **Switched off in the demo**: `[DisabledInDemo]` (412 `DisabledInDemo`) on registering, changing email or password, leaving a club, deleting the account, every file upload that others see (profile picture, news attachments, badge images, receipts; the bank statement import stays, it publishes no file), connecting a Stripe or SumUp account and push subscriptions (other visitors could push text to a real device). Add it to new endpoints that would let one visitor take over a demo account, publish a file to the next visitors or reach a real person. The demo accounts have no lockout (they are public).
- **Email**: `DemoEmailGuard` (decorator of `SendEmail`) drops every email to an address outside the demo domain, so nothing reaches a real person even with a wrong SMTP setting. Still point the demo's SMTP at Mailpit and give it no live Stripe or SumUp keys.
- **What a visitor can still break until the next reset**: the admin persona may remove members, change roles (also its own) or delete courts. Accepted: the data comes back every night and after every deployment. Demo mode also sends `X-Robots-Tag: noindex` and signs out cookies issued before the last reset (`DemoSignIn`, the reset replaces every user), chained in front of the security stamp check.
- **FE**: `IDemoStore`, `Components/Demo/DemoBanner` (in `AuthorizedLayout`), `DemoAccountPicker` on the login page (a club select and a person select, each entry with its region or role, then one button logs in; German speakers start with the EU club; the register button is hidden), texts in `DemoLocale(.de).resx`. The landing pages (`website/`) link to `https://demo.clubnetz.app/account/login` (first hero button with a "no registration" note, nav, closing call to action). A link may preselect the club and the person: `?club=eu|us&as=<DemoPersona>` (e.g. `?club=eu&as=Treasurer`, case-insensitive; the visitor still clicks the login button), read by `DemoAccountPicker`.
- Tests: `DemoResetTests` (refuses real users, seeds both clubs, no double bookings, sports and winter break respected).
- The winter break crosses the change to summer time in Vienna. The client reads times in local time, so a `DateTimeOffsetInterval` may have two different offsets (`DateTimeOffsetIntervalTests`); don't require equal offsets.

## Security Headers

- All responses get security headers from `NetEscapades.AspNetCore.SecurityHeaders`, configured in `Infrastructure/Configuration/SecurityHeadersConfiguration.cs` (`builder.AddSecurityHeaders()` + `app.UseSecurityHeaders()`, registered first in the pipeline). It also emits HSTS, so there is no separate `app.UseHsts()`.
- The default policy includes a strict **Content Security Policy**: scripts only from `'self'` (+ `'wasm-unsafe-eval'` for Blazor WASM), styles from `'self'`, inline and Google Fonts, fonts from `'self'`/`fonts.gstatic.com`, images from `'self'`/`data:`, `frame-ancestors 'none'`.
    - **No inline `<script>` blocks** in `index.html` or elsewhere — put JS in a file under `wwwroot` (e.g. `pwa.js`, `js-helpers.js`).
    - Any new external script/style/font/image/API origin must be added to the CSP in `SecurityHeadersConfiguration`, otherwise the browser blocks it.
- Endpoints that must be loadable cross-origin (e.g. images embedded in emails) use `[SecurityHeadersPolicy(SecurityHeadersConfiguration.PublicAssetPolicy)]`.

## Branding

- The product is called **Clubnetz** (future domain `clubnetz.app`). All user-visible texts, the app manifest, emails and notifications use this name. Namespaces, project names and storage keys still say `Bookennis` - don't rename them and never show that name to users.

## Installable App (PWA) & Staleness

- The app is installable: `wwwroot/manifest.webmanifest`, icons in `wwwroot/icons` (`icon.svg` / `icon-maskable.svg` / `badge.svg` are the sources of the PNGs and of `favicon.ico`).
- **`wwwroot/service-worker.js` must never get a `fetch` handler or use Cache Storage.** It only handles push notifications, so every request goes to the network and the HTTP cache headers set in `Program.cs` (`no-cache` for everything except the fingerprinted `_framework`/`_content` files) stay the single source of truth. A caching worker is what made deployments show up late in the past. There is no offline mode on purpose.
- `wwwroot/pwa.js` registers the worker (`updateViaCache: 'none'`) and holds the browser side of installing (`App.install`), push (`App.push`) and reloading (`App.appUpdate`).
- **Version check**: every API response carries `X-App-Version` (`AppVersionConfiguration`, the assembly's informational version = `1.0.0+<commit>`). The client compares it with its own version in `AppVersionHandler` (added to all HttpClients via `ConfigureHttpClientDefaults`) / `AppVersionService`. On a mismatch `AppUpdateNotifier` (in `BaseLayout`) shows a "new version" snackbar and loads the next navigation with a full page load. `App.appUpdate` remembers the version in sessionStorage so a persistent mismatch can't cause a reload loop.

## Push Notifications

### Overview

Web Push (VAPID) to the browsers/installed apps of a user. Notifications are per device: the user switches them on in the profile (`AppAndNotificationsCard`). On iOS they only work in the installed app.

- Settings: `AppSettings.Push` (`PushSettings`: `PublicKey`, `PrivateKey`, `Subject`, `BookingReminderLeadMinutes`). Without keys push is switched off everywhere (nothing is sent, the FE shows "not available"). Create keys with `scripts/New-VapidKeys.ps1`; **never replace the keys of a running environment**, all subscriptions are bound to them.
- `PushSubscription` (`Bookennis.Domain/User`, not tenant specific): `UserId`, `Endpoint` (unique - a device belongs to whoever signed in on it last), `P256dh`, `Auth`. Deleted with the user (cascade), listed in `ExportPersonalData` (`PushDevices`).
- `PushController` (`api/Push`): `GET Configuration`, `PUT Subscription`, `POST Unsubscribe`, `POST Test`.
- `SavePushSubscription` only accepts endpoints of the browser vendors' push services (`PushEndpoint.IsAllowed`) because the server posts to that url (SSRF). Add new push services there.

### Sending

- **Never call `IPushSender` or `SendPushNotification` directly.** Resolve the recipients with `PushRecipients` (`ForMembers` maps children without login to the user they belong to, `ForClub`, `ForUsers`; only users with a device are returned, and not those who switched push off for the `NotificationType` you pass - see Notifications) and call `IPushNotificationService.Notify(recipients, culture => new PushNotification(title, body, url, tag), ct)`. It creates the notification once per language and sends `SendPushNotification`, an `[OutOfBand]` (Hangfire) command that delivers to all devices and removes subscriptions the push service reports as gone (404/410).
- Texts live in `Resources/Localization/Push(.de).resx` and are read with `PushTexts.Get(culture, key, args)`. Use `PushTexts.DateAndTime`/`Date`/`Time` for dates (pass the time in the club's time zone and the club's culture: build the notification with `region.InCulture(culture => ...)`). Keep notifications short and neutral - they are also delivered to parents of child members.
- `Url` is a relative path of the app; the service worker opens it on tap. `Tag` makes notifications replace each other (e.g. `booking-{id}`).
- Don't notify the user who caused the change (pass their id as `exceptUserId`).

### Push notification types

Every one of them has a `NotificationType` and, except where noted, an email counterpart (see Notifications).

- **Booking added**: `NotifyBookingPlayersHandler` (`BookingAddedDomainEvent`) -> `IBookingPushNotifier.BookingAdded`. Bookings of a series are skipped; the series is announced once via `EntityCreated<RecurringBookingSeries>` -> `RecurringBookingAdded`.
- **Booking deleted**: `DeleteBooking`, `DeleteRecurringBooking` (one notification for "this and following") and `DeleteBookingsNotificationHandler` (overbooked / court set inactive / court blocked) call `IBookingPushNotifier.BookingDeleted` / `RecurringBookingDeleted` **before** removing the booking, because the players are read from it.
- **Booking reminder**: `SendBookingReminders`, run every 5 minutes for all clubs by the recurring Hangfire job `BookingReminderJob` (scheduled in `Program.cs`). **Every recurring job class must also be registered in the container** (`ServicesConfiguration.AddServices`, checked by `RecurringJobRegistrationTests`): Hangfire resolves it from SimpleInjector, which does not create unregistered types, and the job would only fail when it runs. Reminds the players of bookings that start within `BookingReminderLeadMinutes` (default 120) by push and email and marks them with `Booking.ReminderSentAt` (reset when a booking is moved). Bookings made within the lead time are marked without a reminder. The emails are also sent when push is not configured.
- **Club event created**: `NotifyClubEventCreatedHandler` (`EntityCreated<ClubEvent>`) -> `IClubEventNotifier.EventCreated`, all club members except the creator. Not for events in the past or with `NotifyMembers = false`.
- **Club event reminder / registration deadline**: `SendClubEventReminders` (see Notifications).
- **Club announcement published**: `NotifyClubAnnouncementCreatedHandler` (`EntityCreated<ClubAnnouncement>`), all club members except the author; not for announcements that are already expired. The email is only sent when a manager sends the announcement as email.
- **Badge awarded**: `NotifyBadgeAwardedHandler` (tier and one-time badges).
- **Play requests**: `IPlayRequestPushNotifier` (request created, somebody accepted, request cancelled). Push only, no email counterpart.

### FE

- `IPushStore` / `PushStore` (`Services/Store/Push`): `Load()` (called from `App.razor` after sign-in and by the card) registers the device's subscription again on every start, because browsers replace or drop subscriptions. `Enable()` must be called directly from a click (permission dialog needs a user gesture). `DetachDevice()` is called before logout.
- The service worker shows the notification (`push` event) and opens `data.url` on tap (`notificationclick`). It must always show a notification for a push, browsers revoke subscriptions that receive pushes silently.
- Blazor caches the JS functions it calls: when debugging in the browser, replacing `App.push.getState` after the first call has no effect.

## Notifications (push + email) & Notification Preferences

### Overview

Members are notified about what happens to them by push notification and by email. For every `NotificationType` the user chooses the channels in the profile: push, email, both or none. The push side is described in Push Notifications, the emails are club emails (see Club Email Templates).

| `NotificationType` | Push | Email (`ClubEmailType`) | Recipients |
| --- | --- | --- | --- |
| `BookingAdded` | `IBookingPushNotifier` | `BookingAdded` | the other players (a series is announced once) |
| `BookingDeleted` | `IBookingPushNotifier` | `BookingDeleted` | the other players; by a player or by the system (overbooked, court inactive/blocked) |
| `BookingReminder` | `SendBookingReminders` | `BookingReminder` | all players |
| `ClubEventCreated` | `IClubEventNotifier` | `ClubEventCreated` | all club members except the creator |
| `ClubEventReminder` | `IClubEventNotifier` | `ClubEventReminder` | the registered members |
| `ClubEventRegistrationDeadline` | `IClubEventNotifier` | `ClubEventRegistrationDeadline` | club members who have not registered |
| `ClubAnnouncement` | `NotifyClubAnnouncementCreatedHandler` | `Announcement` (only when a manager sends it) | club members / the chosen audience |
| `BadgeAwarded` | `NotifyBadgeAwardedHandler` | `BadgeAwarded` | the member |
| `PlayRequest` | `IPlayRequestPushNotifier` | none (**push only**) | invitees of a request; the requester when somebody accepts (see Play Requests) |
| `TeamMatch` | `ITeamMatchPushNotifier` | none (**push only**) | the team (parents for children): match planned, changed, cancelled, lineup out, answer reminder (see Teams) |

`Welcome`, `SeasonActivated`, the four membership emails, the court purchase emails and the two clubhouse payment emails (they are about money) are not notifications: they are always sent and have no preference.

### Preferences

- `NotificationPreference` (`Bookennis.Domain/Notifications`, per user, not tenant specific): `UserId`, `Type`, `Push`, `Email`. Unique on `(UserId, Type)`, deleted with the user, part of `ExportPersonalData`.
- **No row = default, and both defaults are "on"** (`NotificationPreference.DefaultPush`/`DefaultEmail`). The recipient queries only look for rows that switch a channel off, so a default can't be changed to "off" without changing those queries.
- `NotificationType` exists in Domain and Shared (keep in sync). `NotificationPreferencesController` (`api/NotificationPreferences`): `GET` (one entry per type) and `PUT` (`UpdateNotificationPreferences`, types that are missing keep their channels).
- Preferences belong to the user who receives the notification: a parent's preferences also apply to what they receive for their children.

### Resolving recipients

- **Always pass the `NotificationType`** to `PushRecipients.ForMembers/ForClub/ForUsers` and resolve email recipients with `EmailRecipients.ForMembers/ForClub` (`Business/Notifications`). Both leave out users who switched the channel off. Never collect email addresses of members yourself for a notification.
- `EmailRecipients` returns one `EmailRecipient` per address (`MemberId`, `UserId` = owner of the address, `Email`, the member's name and language). Children without an own email are reached via a parent (`FamilyMembers`, same rule as the members list); if a parent and their child are both recipients, only the parent is addressed. `exceptUserIds` removes the user who caused the change.
- For bookings, `IBookingEmailNotifier` (`BookingAdded`, `RecurringBookingAdded`, `BookingDeleted`, `RecurringBookingDeleted`) is the email counterpart of `IBookingPushNotifier`; call both next to each other. `DeleteBookingsNotificationHandler` sends its own `BookingDeleted` emails with the reason.
- `IClubEventNotifier` (`EventCreated`, `EventReminder`, `RegistrationDeadlineReminder`) sends push and email for club events. The emails go out in `SendClubEventEmailBatch` jobs (`[OutOfBand]`, 50 recipients each), like announcements.
- Text fragments that are passed to the emails as variables (e.g. "every Tuesday from ...", the cancellation reason) are in `Resources/Localization/Notifications(.de).resx` (`NotificationTexts`).

### Club event reminders

- `SendClubEventReminders`, run every 15 minutes by the recurring Hangfire job `ClubEventReminderJob` (registered in `Program.cs`), lead time 24 hours for both reminders.
- **Event reminder**: registered members of events that start within the lead time (all-day events count as starting at 08:00), marked with `ClubEvent.ReminderSentAt`.
- **Registration deadline reminder**: club members who have not registered, when the deadline ends within the lead time, marked with `ClubEvent.DeadlineReminderSentAt`. Not for events with `NotifyMembers = false` or that are full.
- Events planned (or deadlines set) within the lead time are marked without a reminder.
- Club events have club-local dates and times without a time zone. `ClubEventInfo.Region` (the event's club) tells when an event starts, when it is over (`ClubEvent.IsOver(now, timeZone)`) and shows the deadline in emails and push notifications.
- In tests, `IBookingEmailNotifier` is a substitute in `TestFixture` (`SendEmail` has no handler); test the notifiers directly with a substituted `IMediator`.

### FE

- `INotificationPreferencesStore` / `NotificationPreferencesStore` (`Services/Store/Notifications`) and `Pages/Account/Components/NotificationPreferencesCard.razor` in the profile (below `AppAndNotificationsCard`, which stays per device): one row per type with a switch per channel, saved immediately; the column headers switch a whole channel on or off. Texts are `Notif_*` in `AccountLocale(.de).resx`.
- **Adding a notification type**: add it to both `NotificationType` enums, to `Groups` in `NotificationPreferencesCard` and `Notif_Type_…`/`Notif_Hint_…` to `AccountLocale(.de).resx`, and pass it when resolving the recipients.

## Build & Dependencies

- The .NET SDK version is pinned in `global.json` at the repo root.
- NuGet versions are managed centrally in `src/Directory.Packages.props`. Vulnerable transitive dependencies are pinned to patched versions by adding a direct `PackageReference` (e.g. `AngleSharp`, `Microsoft.OpenApi` in `Bookennis.Api.csproj`) — keep these until the parent packages ship fixed versions.
- `.claude/launch.json` defines the `bookennis-api` dev server (`dotnet run` on `https://localhost:5000`).

## Frontend Misc

- **Error pages** (`Pages/Errors`): `AccessDenied` (`/accessdenied`, shown for a 403), `NotFound` (`/notfound` and, rendered in place by `App.razor`, every unknown address) and `Error` (`/error`, shown for a 500) all use `ErrorPage.razor` (emoji, optional status code, title, text, hint, buttons). Texts are in `ErrorsLocale(.de).resx`. A new error page uses the same component. The bar Blazor shows when the app itself crashed (`#blazor-error-ui` in `index.html`) is plain HTML: styled in `app.css`, German text set by `App.localizeErrorBar` in `js-helpers.js`.

- Pickers with `PickerVariant.Dialog` inside a `MudDialog` only work because `app.css` drops the transform MudBlazor leaves on `.mud-dialog` after its opening animation (`animation-fill-mode: backwards`). Without it the picker is squeezed into the dialog and cut off on desktop. Don't add `transform`, `filter` or `backdrop-filter` to a dialog for the same reason.
- `PlayerSelection.razor` search splits the input on whitespace; every term must match the start of the first or last name, so "first last" and "last first" both work.

## Dark Mode

- The FE supports **System / Light / Dark** (`ThemeToggle.razor` in the app bar of every layout). `ThemeService` (`Services/Theme`) holds the mode; `wwwroot/theme.js` stores it in localStorage (`bookennis-theme`) and sets `data-theme="dark|light"` on `<html>` before Blazor starts.
- Both palettes live in `Shared/BaseLayout.razor` (`PaletteLight` / `PaletteDark`). When adding a palette color, set it in both.
- **Every new FE feature must look good in light AND dark mode.** Prefer `var(--mud-palette-*)` (e.g. `surface`, `text-primary`, `text-secondary`, `lines-default`, `background-gray`) over hardcoded colors — they switch automatically.
- Never use hardcoded white backgrounds (`#FFFFFF`) or dark text colors (`#0F172A`, `#475569`, ...) on neutral surfaces. Exception: white pills/text on the colored hero gradients, which work in both modes.
- For accent text colors that are too dark on a dark surface, use the dark-only tokens from `wwwroot/css/app.css` with the light color as fallback, e.g. `color: var(--bk-dark-red, #B91C1C);` (`green`, `amber`, `red`, `blue`, `indigo`, `violet`, `pink`, heatmap levels `heat-1..4`, `day-0`, `heat-mix`). They are only defined under `:root[data-theme="dark"]`, so light mode stays unchanged.
- For component-specific tweaks, add a scoped rule: `:root[data-theme="dark"] .my-class { ... }`.
- Heatmaps/intensity scales must go from dim (low) to bright (high) in dark mode.
- Verify UI changes in both modes (toggle in the app bar, or set `localStorage['bookennis-theme']` to `light`/`dark`).
