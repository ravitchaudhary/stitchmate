# StitchMate

Online tailoring & stitching management platform (PRD v1.1). One .NET API shared by three apps.

| Folder | App | Tech |
|---|---|---|
| `API/` | Backend | .NET 10 Web API, Clean Architecture (Domain / Application / Infrastructure / API), EF Core, SQL Server |
| `AdminAPP/` | Admin console (web) | React 19 + Vite + TypeScript + Tailwind v4 |
| `CustomerApp/` | Customer app (mobile) | Expo / React Native + TypeScript |
| `TailorAssistentApp/` | Assistant Tailor field app (mobile) | Expo / React Native + TypeScript |

## Run it

**1. API** (applies migrations and seeds demo data on first start)
```
cd API/src/StitchMate.API
dotnet run --launch-profile http        # http://localhost:5033  (Swagger at /swagger)
```
Connection string is in `appsettings.json` (`ConnectionStrings:DefaultConnection`). For anything beyond local dev, move it
and `Jwt:Key` to user-secrets / environment variables.

**2. Admin web** â€” `cd AdminAPP && npm install && npm run dev` â†’ http://localhost:5173
(API URL: `VITE_API_URL`, see `.env.example`)

**3. Mobile apps** â€” `cd CustomerApp` (or `TailorAssistentApp`) `&& npm install && npx expo start`
The apps derive the API host from the Expo dev server, so a phone on the same Wi-Fi reaches the API on your PC
(allow port 5033 through Windows Firewall). Override with `EXPO_PUBLIC_API_URL`.

## Pricing and payment (no quotations)

There is no quotation to prepare, send or accept. When the assistant tailor verifies the measurements (or an admin
approves a reviewed correction), the server prices the order by itself: stitching + design options (+ fabric, when the
shop supplies it) + the pickup/delivery fee of the customer's service area + tax. The order moves to **Awaiting
payment**, the customer is told the amount is ready, and in the app they can pay the deposit, the full amount, or any
amount in between; the balance is paid later. Staff can still record cash/UPI/card payments at the counter.

- Own-fabric orders are priced without a fabric consumption rule, so a missing rule never blocks payment.
- If the tailor's verification is corrected again before any payment, the price is recalculated; after a payment it is fixed.
- The endpoints `/orders/{id}/quote`, `/accept` and `/reject` are gone. Orders that were waiting for a customer's answer
  are moved to Awaiting payment by the `NoQuotation` migration, and orders stuck at Verified are priced at start-up
  (when `Seed:Enabled` is on).
- There is no discount field any more. Ask if you need one back.

## Android APKs

`.\build-apk.ps1` builds all three apps on this PC and puts the APKs in `C:\Android\apk` (needs JDK 17 in
`C:\Android\jdk` and the Android SDK in `C:\Android\sdk`). `-Apps DeliveryApp` builds one. The built-in API address is
the live server, `https://stitchmate-api.premiumasp.net`; `-Server host:port` builds against a local test server instead.
In Expo Go (development) the apps use the PC that serves them. In any installed app the address can be changed under
**Server → Change** on the sign-in and profile screens; saving it empty returns to the live server.

These APKs are for testing and direct installation, **not for the Play Store**:

- they are signed with the public Android debug key; publishing needs your own signing key;
- they still allow plain HTTP so a local test server can be used; once you no longer need that, remove
  `usesCleartextTraffic` from each `app.json` so the apps only ever talk over HTTPS;
- remote push notifications are not configured (no Firebase / EAS project), so only the in-app inbox works;
- the live API must be running (a local test server also needs port 5033 allowed through Windows Firewall).

Raise `version` and add `android.versionCode` in `app.json` before sending an update to people.

## Demo accounts (seeded, development only)

Demo seeding is **off** by default (`Seed:Enabled` is false) so it can never put demo accounts into a real database. To get a throwaway database with the demo accounts, set `Seed__Enabled=true` as well as the connection string. Migrations are applied automatically on start (`Database:AutoMigrate`, default on).


| Role | Email | Password |
|---|---|---|
| Admin | admin@stitchmate.com | Admin@123 |
| Order manager | manager@stitchmate.com | Manager@123 |
| Supervisor | supervisor@stitchmate.com | Super@123 |
| Assistant tailor | tailor@stitchmate.com / tailor2@stitchmate.com | Tailor@123 |
| Production tailor | production@stitchmate.com | Prod@123 |
| Quality checker | quality@stitchmate.com | Quality@123 |
| Inventory | inventory@stitchmate.com | Stock@123 |
| Customer | customer@stitchmate.com | Customer@123 |

**Change or remove these before any real deployment.**

## Payments (Razorpay)

Customers pay online through a gateway-hosted checkout opened in a WebView. The flow: `POST /orders/{id}/payments/initiate` â†’
server creates a Razorpay order and a Pending transaction â†’ checkout â†’ the callback signature **and** the webhook confirm it.
The order is confirmed and stock reserved server-side only after verification, never from the client's say-so.

- **Development:** `Payments:Provider = Mock` (default in `appsettings.Development.json`). The checkout page offers "simulate success/failure"; no money moves. The mock uses the same HMAC verification as Razorpay.
- **Production:** set via user-secrets / environment variables (never commit them):
  `Payments__Provider=Razorpay`, `Payments__KeyId`, `Payments__KeySecret`, `Payments__WebhookSecret`.
  The API refuses to start with the Mock provider outside Development.
- **Razorpay dashboard:** add a webhook to `https://<your-api>/api/v1/payments/webhooks/razorpay` with events
  `payment.captured`, `order.paid`, `payment.failed`, using the same secret as `WebhookSecret`. Keep payment capture on **automatic**.
- Staff record counter payments (cash / card / UPI) from the order page; admins can refund a payment (full) until production starts.

## Notifications (in-app inbox + push + SMS)

Every notification is saved to the user's in-app inbox first, then delivered by push (Expo Push Service) and, for key milestones, SMS.
Delivery runs in a background dispatcher with retries, so slow providers never delay an API call. Text is deliberately generic:
**no measurements or amounts** in push/SMS (PRD Â§13). Users can switch push/SMS off in their profile; OTPs are always sent.

| Event | Who is notified |
|---|---|
| Visit assigned / scheduled | Assistant tailor (push); customer (push + SMS) |
| Tailor en route / arrived | Customer |
| Measurements verified or corrected | Customer |
| Large correction / unmeasurable field | Admins and supervisors |
| Visit failed / needs rescheduling | Admins and order managers |
| Fabric receipt to confirm | Customer |
| Amount ready to pay | Customer (push + SMS) |
| Payment received / refund | Customer |
| In production, ready, out for delivery, delivered, on hold | Customer (ready / out for delivery also by SMS) |

- **Development:** SMS provider `Log` writes messages (including OTPs) to the API console. The API refuses to start with `Log` outside Development.
- **Production SMS (MSG91):** set `Notifications__Sms__Provider=Msg91`, `Notifications__Sms__Msg91__AuthKey`, and template ids in
  `Notifications__Sms__Msg91__Templates__otp`, `...__visit_scheduled`, `...__quotation_ready`, `...__order_ready`, `...__out_for_delivery`.
  Indian DLT rules require pre-approved templates, so free text is never sent; a key without a template id is skipped. Template variables are
  `otp`; `date`; `order`. Confirm the request format against your MSG91 account/docs before go-live.
- **Push (Expo):** works with no server config. On the phone it needs a **real device**, notification permission, and an EAS `projectId`
  (`eas init`, then it is written to `app.json` â†’ `extra.eas.projectId`). Since Expo SDK 53, remote push does not work in **Expo Go on Android** â€” use a development build (`eas build --profile development`).
  Optional: `Notifications__Push__ExpoAccessToken` if you enable Expo's enhanced push security.
- Times in messages are shown in IST.

## Photos (private storage)

Assistant tailors can photograph customer fabric at handover and attach evidence to measurement corrections; quality checkers can attach defect photos.
Photos are **private**: there are no public URLs. The API checks access on every view (order owner, assigned tailor, back-office roles) and hands out
10-minute signed links for display.

- **Upload rules:** JPEG/PNG only, validated by file signature (not file name or declared type), max 10 MB, 80 per order. EXIF/GPS and other metadata are stripped on the server (the apps also re-encode on the device).
- **Who can upload:** assistant tailor only during their *active* visit for that order; quality checker / supervisor / admin for defect photos.
- **Housekeeping:** photos not attached to a record within 24 h are purged automatically. Attached photos can't be deleted by the uploader; admins can delete.
- **Storage:** `Storage:Provider = Local` (default, files under `API/src/StitchMate.API/App_Data/uploads`, outside the web root; fine for development or a single server â€” back it up).
  For production on Azure: `Storage__Provider=AzureBlob`, `Storage__ConnectionString` (secret), optional `Storage__Container` (created private).
- **Catalogue images (admin):** admins upload images for garments, design options, fabric swatches and measurement guides in the admin app. They are stored in the same private storage, visible to any signed-in user (customers see them in the Customer app, tailors see guide images while measuring), and replaced/cleared images are deleted from storage.
- **Azure Blob setup (local development):** keep secrets out of source control with user-secrets, run from `API/src/StitchMate.API`:
  ```
  dotnet user-secrets set "Storage:Provider" "AzureBlob"
  dotnet user-secrets set "Storage:ConnectionString" "<connection string>"
  dotnet user-secrets set "Storage:Container" "<container>"
  dotnet user-secrets set "Storage:KeyPrefix" "stitchmate"     # optional: everything this app writes goes under stitchmate/
  ```
  The container is created **private** if it doesn't exist. `GET /api/v1/admin/storage/health` (admin only; also shown on the admin dashboard) writes, reads back and deletes a probe object and reports whether the container allows public access.
- **Azure Blob in production:** prefer a managed identity over an account key: set `Storage__AccountUrl=https://<account>.blob.core.windows.net` (no connection string) and grant the app's identity **Storage Blob Data Contributor** on the container.
- Phones need camera permission; the Tailor app asks on first use. Customers see handover and evidence photos in the Customer app. The photo link is a bearer secret for 10 minutes, so don't log it.

### Company-supplied fabric is switched OFF by default

**Settings â†’ Fabric â†’ Company-supplied fabric** turns the facility on or off (no code change). While off: customers can only bring their own fabric (the API rejects company-fabric orders), and the admin app hides Fabrics & Stock, the fabric filter on Orders, low-stock alerts and the fabric inventory report. Existing orders are unaffected. Note: the `smoke*.mjs` test scripts place company-fabric orders, so switch it on before running them (and never run them against data you want to keep).

## Fabrics: brands, categories and the customer's choice

- **Admin â†’ Fabrics & Stock** has three tabs: **Fabrics**, **Brands** (name, description, logo, display order, active) and **Categories** (Shirt, Pant, Kurta, Suit & Blazer, Blouse, Dress to start; add your own).
- Each fabric gets a **brand** and one or more categories it is **suitable for**; the list filters by search, category and brand.
- Each category can be linked to **garments** (a garment has one category). When a customer picks fabric for that garment, the category is pre-selected.
- **Customer app â†’ Choose fabric:** category and brand chips with counts (only choices that have fabrics), search by name, brand or colour, brand shown on each card, and *All* to see everything.
- Switching a brand off hides its fabrics from customers and stops them being ordered. Switching a category off removes only the filter.
- Permissions: `fabric.view` to see, `fabric.manage` to change. Uploading logos and swatch images still needs `catalog.manage`. Changes are audited under Catalogue.

## Delivery (DeliveryApp + admin â†’ Deliveries)

A third mobile app for the delivery person: `cd DeliveryApp && npm ci && npx expo start --port 8083`. Demo account **delivery@stitchmate.com / Delivery@123**; add more on the Staff page with the role *Delivery person*.

1. An order that passes quality check is **Ready**. In admin â†’ **Deliveries**, click **Send**, choose the person and date. The customer needs a saved address.
2. Delivery app: open the parcel (customer, call, directions, items, amount to collect), tap **I have the parcel â€” start delivery**. The order becomes *Out for delivery*.
3. The customer's app shows who is coming, the amount due and a **6-digit handover code**.
4. At the door the delivery person enters the code and the receiver's name, records how any balance was paid (Cash / UPI / Card, full amount only), optionally takes a photo, and completes. The order becomes *Delivered* and the payment is recorded. Staff then mark it *Completed*.
5. **Could not deliver** (with a reason) returns the order to *Ready* and notifies the office. Five wrong codes lock the delivery; admin cancels and re-assigns, which issues a new code.

Security: the delivery person sees only their own parcels (no order list, order detail, measurements, fabric receipts or direct payment recording). The code is never sent to their app; staff with `deliveries.assign` can read it to a customer who has no access to the app. Permissions: `deliveries.view` (order manager, supervisor), `deliveries.assign` (order manager). The app needs a connection (no offline mode). End-to-end test: `API/scripts/smoke15.mjs <url>` (creates orders; run against a throw-away database only).

## Order management (admin app â†’ Orders)

- **The board:** stage chips with live counts (verification, awaiting payment, fabric & prep, in production, ready & delivery, on hold, completed, cancelled), quick views (**needs action**, **overdue**, **rush**, **payment due**), and filters for search (order #, customer name, email, phone), created dates (India days), service, fabric source, payment state and sort order (rush first by default). Everything is in the URL, so a view can be bookmarked. It refreshes every minute.
- **What next?** Every order states its next step in plain words ("Assign a field visit", "Waiting for the customer to pay", "Receive the customer's fabric", "Collect the balance and hand over"â€¦) and carries flags: Rush, Overdue, Due soon, On hold, Rework, Deposit due, Balance due, Payment pending.
- **Promised date:** set automatically at confirmation (confirmation + the longest lead time of the garments; existing confirmed orders were back-filled). Staff with `orders.status` can move it with a reason (audited). **Overdue** now means *past the promised date* (orders without one fall back to the ageing setting), and the dashboard uses the same rule.
- **Rush flag:** mark an order rush (reason required, audited) and it sorts to the top of the board.
- **Order workspace:** the order page shows the next step and promised date up front, links to the customer, and has **private staff notes** (never shown to customers; the text is not copied into the audit log) and one **activity trail** combining status changes, payments, visits, production, quality checks, fabric receipts, notes and date/rush changes. **Print** gives a clean order sheet.
- **Permissions:** `orders.view` (board and workspace), `orders.notes` (add notes; default order manager, supervisor, inventory, production, QC), `orders.status` (rush, promised date), `orders.export` (CSV, default Admin only). **Prices and balances are shown only to roles that can see order prices, take payments or see sales figures**; others see the same orders without money, in the list, activity trail and CSV.
- The mobile apps' order API is unchanged.
- **Not built:** bulk status changes (deliberately: each status change has side effects such as fabric release and customer notifications), automatic customer notification when a promised date moves, and a production job-card print with measurements.

## Customer management (admin app â†’ Customers)

- **Find anyone fast:** search by name, email, phone *or order number*; segment chips with live counts (new in 30 days, repeat, with open orders, no orders yet, lapsed 90+ days, disabled); filter by service area; sort by newest, name, most orders, latest order or (with the sales permission) value. Filters live in the URL, so a view can be bookmarked or shared.
- **Customer profile:** contact details, addresses, measurement profiles (status only; values stay inside orders), consent and notification preferences, order history, stats (orders, lifetime value, average order, balance due), a timeline of account events and orders, and private **staff notes**.
- **Permissions:** `customers.view` (read), `customers.manage` (edit contact details, disable/enable, sign out, notes) and `customers.export` (CSV list, one customer's data). Money appears only with the sales permission, and is absent from the response otherwise.
- **Privacy by design:** opening a profile is itself written to the audit log (once per 10 minutes per person); every change needs a reason and records old â†’ new values; note text is *not* copied into the audit log; exports are audited, CSVs neutralise formula-looking cells and carry a BOM for Excel.
- **Disabling an account** signs the customer out everywhere and blocks their existing access token *immediately* (the API now checks account status on every authenticated request, briefly cached), for all three apps. Orders are untouched. Re-enable at any time.
- **Data export for access requests:** one JSON file with profile, addresses, measurement profiles and values, and orders. Credentials and internal staff notes are excluded.
- **Not built:** permanent erasure/anonymisation of a customer (needs a retention policy decision: orders, payments and audit records have legal retention periods), merging duplicate customers, and customer self-service data export in the app.

## Dashboard & Analytics (admin app)

**Dashboard** (`dashboard.view`) is the page you open each morning. All days are India (IST) days, and it refreshes itself every minute.
- **Needs attention** â€” only things that need a person, each with a count, a plain explanation and a link to the affected records, sorted urgent first: orders waiting for a field visit, measurement corrections to review, visits that should have started (using the on-time grace setting), failed visits, orders open past the critical-ageing setting, customers who have not paid 3 days after the price was ready, finished garments not collected for 7 days, rework, failed payments (24 h), fabrics at reorder level. "All clear" when empty.
- **Key numbers** compared fairly: today vs yesterday; month-to-date vs the *same number of days* of last month (so the first week of a month is not "down 80%"). Collected today / this month and the outstanding balance appear only with the sales & collections permission.
- 30-day trend (orders and collections), pipeline by stage, today's visit schedule with late flags, low stock, most-ordered garments, most-corrected measurements.
- **Permission-aware on the server:** each section is returned only if the role holds the matching permission, so a supervisor's response contains no money at all (tested).

**Analytics** (`analytics.view`) answers "how is the business doing and why":
- Pick a period (presets or custom, up to a year) and group by day, week (Monday start) or month â€” or leave on auto. Every KPI shows the change against the previous period of the same length.
- KPIs: orders received and confirmed, booked value, cash collected, average order value, requestâ†’confirmed conversion, cancellation rate, new customers (money KPIs need the sales permission).
- **Order funnel** (received â†’ verified â†’ price ready â†’ confirmed â†’ production â†’ ready â†’ delivered) with step-to-step conversion, **cycle times** (typical and 9-in-10 days per stage, from the status history), order mix (whose fabric, home vs shop, new vs returning customers), garments, service areas, top customers, payment methods and cancellation reasons. Every table exports to CSV.
- **Consistent with Reports:** orders confirmed, booked value and cash collected use the same definitions as the Sales report and are tested to match it exactly.
- Caveat shown in the page: recent orders have not had time to progress, so compare equal-length periods.

## Roles & permissions (admin app â†’ Roles & permissions, Admin only)

Access is decided by **what a role may do**, not by its name.
- **Permissions:** ~35 named permissions in 9 modules (orders, visits, measurements, production, catalogue, fabric, customers, reports, administration). Every back-office API endpoint requires one; the admin app shows menus and buttons only for what you hold.
- **Roles:** Admin (always everything, cannot be reduced, so no lock-out), five configurable roles (Order manager, Supervisor, Inventory staff, Production tailor, Quality checker) and the fixed Assistant tailor field role. Defaults reproduce the original behaviour; only your differences from the default are stored.
- **Editor:** switch permissions on or off per role. Dependencies are enforced (a role that can see order prices must be able to view orders; switching a prerequisite off switches its dependants off). Sensitive permissions (payments, refunds, price edits, audit, settings) are flagged. **Access matrix** tab shows every permission against every role, with customised cells outlined.
- **Safe by design:** `staff.manage` and `roles.manage` can only ever be held by Admin (no privilege escalation); every change needs a reason and is audited (old vs new, who, when); Reset to default per role.
- **Live:** permission changes apply within seconds without anyone signing in again. A person's role and active status are checked from the database on each protected request (briefly cached), so a demotion or deactivation takes effect immediately even though their access token is still valid.
- **Move people between roles:** *Change role* on the Roles page or the Staff page (reason required, ends their sessions, you cannot change your own role, the last active admin cannot be demoted, assistant tailors stay field staff).
- Reports are per permission (operational, sales & collections, production & quality, inventory). Row-level rules (a production tailor sees only their own tasks, a customer only their own orders) are unchanged and not part of the matrix.
- Endpoint rule of thumb for developers: use `[Permission("orders.quote")]` (any-of if several); `[Authorize(Roles=â€¦)]` remains only for the customer and field apps.

## Notification templates (admin app â†’ Notification templates, Admin only)

Edit the wording of every notification the system sends, or switch individual ones off.
- **20 templates** across Customer, Assistant tailor and Back office: visit scheduled / on the way / arrived, measurements verified / corrected, fabric receipt, amount ready to pay, payment received / refund, production, ready (shop / home), out for delivery, delivered, on hold, cancelled, visit assigned, visit failed / rescheduled, measurement review.
- **Placeholders** such as `{order}`, `{when}` are inserted with one click; each template allows only its own. A live lock-screen preview uses sample values.
- **Safe by design:** title 3â€“65 and message 5â€“240 characters, plain text only (no `<` `>`), unknown placeholders rejected, and **no amounts** (push/SMS text must not carry payment details). Server-side rules are the authority; the page mirrors them for instant feedback.
- **Switches:** *Send this notification* and, where SMS exists, *Also send SMS*. The **SMS wording is fixed** â€” it must match the provider-approved (India DLT) template, so admins can only turn it on or off. User opt-outs and the global push/SMS switches in Settings still apply. OTP is not templated.
- **Send a test to me** delivers the saved wording to your own inbox only (not counted in volume). **Reset to default** restores the built-in text; saving text identical to the default also clears the override.
- Every change is audited (category *Settings*). The list shows how many of each were sent in the last 7 days, and each delivered notification records its channels (inbox / push / SMS), shown on the Notifications page. Changes apply within ~20 s on all instances.

## Audit log & Settings (admin app, Admin only)

**Audit log** â€” a sealed, append-only record of who did what, when, from where.
- **Captured automatically** (old â†’ new values, no code to remember): garments, categories, design options, measurement fields, fabric prices and stock settings, consumption rules, service areas, staff accounts. Plus orders, measurements, visits, payments, refunds, settings, photos, exports, and **security events**: successful and failed sign-ins (with the real reason, never the password), sign-outs, password resets, forced sign-outs, and refresh-token reuse (possible token theft).
- **Every entry** carries the person, role, source IP and request id, and is **sealed** with a keyed hash. Editing a row directly in the database makes it fail verification (*Verify integrity* in the page; the failure is itself logged). Sealing cannot detect a row that was *deleted* from the database, so also restrict direct DB access and back the table up.
- **Find things fast:** category chips (Security, Catalogue & pricing, People, Orders, Measurements, Payments, Settings, Photos), India-day date range, person, role, action, record type, free-text search, paging, and a per-record history link (e.g. *Audit history* on an order). **Export CSV** (Excel-ready, formulas neutralised; the export is audited too).
- Config: `Audit:SealKey` (a secret; falls back to a key derived from `Jwt:Key`). **Do not rotate it casually** â€” entries sealed with the old key would read as tampered. Nothing is ever deleted by the app; decide your retention/archiving policy separately.
- Staff page: **Reset password** (cryptographically random temporary password, shown once, signs the user out everywhere) and **Sign out**; staff passwords now need 10+ characters with a letter and a digit.

**Settings** â€” business policies, each validated, defaulted, described, and changed only with a recorded reason:
tax rate, minimum deposit %, correction-review threshold %, on-time arrival grace, offline visits per download, order-ageing thresholds, and master push/SMS switches (OTP is always sent). Only settings the code actually reads are listed, and the apps follow them (e.g. the customer app shows the configured deposit instead of a fixed 50%). Changes take effect immediately on the server that saved them and within ~20 s on other instances.

## Reports (admin app â†’ Reports)

Nine reports, each with KPI cards, charts, sortable tables, a date range (presets or custom, in India time, up to a year), **CSV export per table** and Print / Save as PDF.

| Report | Answers | Who can open it |
|---|---|---|
| Sales & collections | Booked value, cash collected, refunds, outstanding balance; by garment, payment method, fabric source | Admin, Order manager |
| Order ageing | How old are open orders, and which are stuck (snapshot) | Admin, Order manager, Supervisor |
| On-time delivery | Orders ready vs the promised lead time (confirmation + the garments' estimated days); late list | Admin, Order manager, Supervisor |
| Production & quality | Throughput, cycle time, first-pass quality, common defects, work in progress | + Quality checker |
| Fabric estimate vs actual | How far the consumption rules are from what cutting really used, per garment and **per rule version** | Admin, Order manager, Supervisor |
| Fabric inventory | Stock, reservations, value, reorder status, days of cover, movements | + Inventory staff |
| Field visit performance | Completion, punctuality, duration, correction rate per assistant tailor; failure reasons | Admin, Order manager, Supervisor |
| Tailor workload | Next 7 days of visits against each tailor's daily limit; orders waiting for a visit (snapshot) | Admin, Order manager, Supervisor |
| Measurement quality | Which measurements customers get wrong and by how much (with bias), tailor correction rates, verification and review turnaround | Admin, Order manager, Supervisor |

- Access is enforced on the server per report (a supervisor cannot fetch Sales by calling the API; the menu is not the control).
- **Actual fabric:** the system now records the metres actually used when cutting finishes (the production screen asks when you press *Finish cutting*; it can be skipped). Without this, "estimated vs actual" could not be reported honestly. Stock is still issued at the estimate, so differences are reconciled through stock adjustments.
- CSV files open correctly in Excel (UTF-8 with BOM) and neutralise spreadsheet formulas in user-entered text (names, defect notes).
- Reports are computed on demand from live data (fine for a pilot's volume). If volumes grow large, the heavy ones (sales, measurement quality) are the first candidates for pre-aggregated tables.

## Offline mode (Assistant Tailor app)

The field app keeps working with no signal (basements, lifts, rural visits) and catches up when the connection returns.

- **Before you leave:** the app downloads all of the tailor's open visits (customer, address, submitted measurements, measuring guides) via `GET /assistant-tailor/offline-pack` whenever it is online (start, foreground, reconnect, pull-to-refresh).
- **Works offline:** viewing visits, accept / en route / arrived / start, measuring and correcting (with reasons and evidence photos), fabric pickup receipts with photos, the customer's signature, failed/reschedule, and submitting the visit. The screen updates immediately; a banner shows "Offline Â· N changes waiting".
- **Needs a connection:** sending/entering an OTP and the customer confirming in their own app (the signature option works offline), notifications, and viewing already-uploaded photos.
- **Sync:** queued actions are replayed **in the order they were performed** on reconnect, on app foreground, and every 20 s while work is waiting. Each carries an `Idempotency-Key`, so if the phone never hears the server's reply, the retry is applied **exactly once** (no duplicate measurement versions or receipts). Events keep their real capture time (the server accepts device time only within the last 7 days and never in the future); a late "I've arrived" does not notify the customer hours later.
- **Conflicts are never silently overwritten (PRD Â§13):**
  - measurements the office changed while the tailor was offline â†’ the tailor's save is rejected (`MEASUREMENTS_CHANGED`) and offered as **Review & re-measure** with their readings pre-filled, or **Discard**;
  - a visit reassigned/closed meanwhile â†’ rejected with `NOT_ASSIGNED` / `INVALID_TRANSITION`;
  - a rejected action holds back later steps for that visit (a submit can never run after its measurement was rejected) while other visits keep syncing. Everything is visible in **Sync status** (tap the banner).
- **Security:** every cached visit, queued action and queued photo is encrypted on the phone (XChaCha20-Poly1305, authenticated; key in the OS keychain/Keystore, `WHEN_UNLOCKED_THIS_DEVICE_ONLY`). Tampered or wrong-key data reads as missing. **Signing out deletes all of it** (with a warning if anything is unsynced), and data from a previous user on a shared phone is purged. Photos are re-encoded on the device and the temporary files deleted.
- **Test it:** with the API running, `cd TailorAssistentApp && npm run test:offline` runs the real engine against the real API while simulating the network dropping, replies getting lost, an admin editing mid-visit, reassignments, app restarts and sign-out (52 checks). It does not need a phone.
- **Limits to know:** the pack holds up to 30 open visits; one active device per tailor is assumed; a phone restored from backup can't decrypt old cache (the key is device-bound) and simply re-downloads; the queue lives in AsyncStorage (fine for a day's work; thousands of photos are not intended).

## Tests

Run the scripts against a throwaway database (they create data): set `ConnectionStrings__DefaultConnection` to another database name and `ASPNETCORE_URLS` to another port, turn on **Company-supplied fabric** in Settings (most scripts order company fabric), and set `TEST_DB_CONNECTION` to the same connection string for the script that edits SQL directly (smoke8). Wait about a minute between scripts: sign-in is limited to 20 a minute.

With the API running: `node API/scripts/smoke.mjs` and `node API/scripts/smoke2.mjs` drive the full workflow over HTTP
(66 checks: measurement versioning, verification, production gate, pricing, payment, QC, permissions).
The auth endpoints are rate-limited (20/min/IP), so wait a minute between runs.

## Key rules implemented

- Customer measurements are never overwritten: every correction creates a new locked version with before/after, actor, role, time and reason.
- Production and the final price require a Verified/Approved measurement version (or an audited admin exception).
- Large corrections (>10%) or unmeasurable fields route to the supervisor review queue.
- Customer-fabric handover: receipt, customer acknowledgement (in-app / OTP / signature), inventory inspection before production.
- Order confirmation snapshots measurements, design, calculation and price; stock is reserved in a transaction.
- Permissions are enforced on the API (role + assignment scoping), not just in app menus.

## Not yet built / known gaps

See the project summary: photo upload to blob storage, offline sync, background worker,
reports beyond the dashboard, automated unit/integration test projects.
