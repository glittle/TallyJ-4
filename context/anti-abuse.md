# Paid sends and voter-list abuse

## Owner paid-send gate (issue #371 slice 3a)

**Status:** superseded  
**Evidence:** confirmed  
**Source:** issue #371 comments of 2026-10-06 (owner abuse, flagged-upload threshold, block Online); issue #414  
**Revisit when:** a second paid provider is added

> Superseded 2026-11: paid-send approval is no longer a separate step. See [context/auth.md](auth.md). An election may send when any owner or co-admin is approved. A restricted co-admin does not close it. Caps are counted on an approved owner. The account freeze kill switch still stops every election that owner belongs to. Rejection does not use that kill switch.

An owner who creates an election can upload any phone list and then trigger Twilio (SMS and voice) or GreenAPI (WhatsApp). Checking the request against that list does not help, because the attacker owns the list.

Before issue #414, SMS, voice, and WhatsApp login codes waited until a super admin approved every owner and admin on the election. The flag was `OwnerSendControls.PaidSendsApproved`. Email codes were not gated by that approval and were not counted against the caps. Voice was included because it is a paid Twilio channel, same as SMS. Those caps, the freeze, the prefix cap, and the voter-list flag still apply after an owner is approved. A new list upload re-restricts that election only when those bad-contact checks flag it. It does not put the approved owner back into restricted mode.

The owner is a `JoinElectionUsers` row with role `Owner` or `Admin`. `CreateElection` stores `Admin`, not `Owner`. An election with no such row cannot send a paid code. When several owners or admins exist, paid codes go out when any one of them is approved. The send is counted against the first approved account that is still under its daily cap. A restricted co-admin does not have to be approved and does not block the send.

> Superseded 2026-11: “paid codes go out only if every owner is approved.” That was the #371 rule. Issue #414’s owner decision is that one approved owner or co-admin is enough. The manual freeze kill switch is unchanged: one frozen owner still stops the election.

A blocked `requestCode` returns the same phrase key as a successful send (`voting.auth.requestCode.sentIfListed`), with no verification code and no delivery-status channel. The election screen shows `elections.paidChannels.*` so the owner can see why SMS, voice, and WhatsApp are unavailable.

**Grandfather:** migration `20261007052253_AddPaidSendControls` inserts an approved `OwnerSendControls` row, once, for each `Owner` or `Admin` on an election that already has `UseOnlineVoting`, and for a user whose email matches `Elections.OwnerLoginId` on such an election (`TRY_CAST` of `AspNetUsers.Id`). A later restart does not re-approve anyone. Seed data calls `ApproveSeededOnlineOwnersIfMissingAsync` only for `SpringfieldLSA2024`, `OnlineVotingRandom2024`, and `OnlineVotingBoth2024`, and only inserts a row when that user has none. A super admin who clears approval is not undone by seed.

**Rejected alternative:** approve every owner who turns on online voting, including on the next process start. That would approve a new attacker election after a restart and would undo a super-admin revoke.

**Rejected alternative:** let a paid send proceed when any one owner or admin is approved. An unapproved account added as co-owner would keep sending, and an approved account added onto an unapproved election would do the same.

## Caps and the kill switch

**Status:** active  
**Evidence:** confirmed  
**Source:** issue #371 slice 3a  
**Revisit when:** the daily cap should follow the election timezone instead of UTC

Each election has a free SMS/voice/WhatsApp allowance (`AntiAbuse:ElectionPaidSendAllowance`, default 25). Each owner has a daily cap across their elections (`AntiAbuse:OwnerDailyPaidSendCap`, default 100). The daily row is keyed by UTC date. Raising the cap unblocks the same day. The next UTC day starts at 0. A super admin raises an allowance or daily cap only to a number strictly above the one in effect. The config default counts as the current cap when no override is stored.

Counters are `ElectionSendControls.PaidSendsUsed` and `OwnerDailyPaidSends.SendCount`. On SQL Server the increment is one `UPDATE ... OUTPUT` that matches only while the count is under the limit, the same shape as `TellerLoginLockoutService`. The slot is taken before the provider is called. A failed provider send is not refunded. If the election slot is taken and the owner day is already full, the election slot is given back.

`SendsFrozen` on the election stops every login code, including email. `SendsFrozen` on an owner or admin does the same for every election they belong to, even when another owner or admin on that election is not frozen. The voter still sees the neutral sent reply.

Every outcome is a `CodeSendLogs` row: election, owner, channel, masked destination, and outcome. `SmsLog` stays the phone-delivery log; it has no owner or channel column.

## Alerts

**Status:** active  
**Evidence:** confirmed  
**Source:** issue #371; Sentry ASP.NET Core default `MinimumEventLevel` is Error  
**Revisit when:** Sentry is configured to capture warnings as events

A flagged election, a cap hit, and an owner's first paid send email `AntiAbuse:AlertEmails`, or `SuperAdmin:Emails` when that list is empty. The From address is `Email:FromAddress` and the From name is `Email:FromName`, the same pair the other mail uses. A recipient that is not an email address is skipped and logged. An alert failure, including a lost throttle-row insert, is logged and does not fail `requestCode`. The same events call `SentrySdk.CaptureMessage` at warning. An `ILogger` warning is only a Sentry breadcrumb with the default event level, so the explicit capture is what becomes an event. `AbuseAlertStates` keeps one row per alert key and skips another email inside `AntiAbuse:AlertThrottleHours` (default 24). The first paid send alerts once per owner. A cap alerts once per election, or once per owner per UTC day. The logged destination is masked.

**Rejected alternative:** set the global Sentry minimum event level to Warning. Ordinary warnings would become events.

## Voter-list flag

**Status:** active  
**Evidence:** confirmed  
**Source:** issue #371 slice 3a; issue #397 product decision  
**Revisit when:** the disposable-domain file is refreshed, or either cap changes

Checked when send-time prefix limits were added: flagging still stops every channel. The prefix cap below is a separate limit and does not clear or replace a flag.

Every path that writes people rechecks the election's phones and emails: CSV/Excel import, JSON import, v2/v3 package import, Duplicate, and manual add or edit. `libphonenumber` flags a number that does not parse, and a valid number whose region is not in `Elections.ExpectedPhoneRegions`. When that column is empty the check uses `AntiAbuse:DefaultPhoneRegionCode` (default `CA`). A run of `AntiAbuse:ConsecutivePhoneRunLength` sequential valid numbers (default 4) flags each number in the run. An email is flagged when its domain is in `backend/Data/disposable-email-domains.txt` (source note is the first lines of that file) or when the domain has no MX or only the Null MX from RFC 7505. An MX timeout or DNS failure is unknown and is not flagged. Domains are looked up once per review, at most `AntiAbuse:MxLookupParallelism` at a time (default 8), and successful answers are cached for six hours.

Active rows are stored in `VoterContactFlags` (masked value truncated to 80 characters, reason, file row number). `ContactKey` is the SHA-256 of the normalized phone or email so a 250-character address still fits the column and the same contact is counted once. A phone key is the E.164 form when the number parses, including a number that is not valid, so `+1 555 0100` and `+15550100` are one contact. A value that already starts with `+` uses those digits with the same `+` prefix, which is how a consecutive-run flag matches the parsed key. Anything else uses its digits only. A person with no phone and no email is not a bad contact, and blank fields are not counted.

The election is flagged when either count is over its limit. One upload flags when it has more distinct bad contacts than `AntiAbuse:FlaggedEntryThreshold` (default 3). Exactly 3 in that upload do not. CSV/Excel import counts the rows that file added. JSON import and a v2/v3 package count every person in that package, so the package is one upload. Separately, the election flags when the distinct bad contacts stored on it are more than `AntiAbuse:ElectionBadContactCap` (default 10). Exactly 10 do not. That total includes earlier uploads, a manual add or edit, and Duplicate. Those three pass no upload map, so they do not use the per-upload threshold; they flag only through the election cap. `ExpectedPhoneRegions` accepts only libphonenumber region codes, at most 80 characters (`CA, US`). A code such as `USA` or `UK` is rejected. Duplicate and the JSON package copy that list. A manual add or edit reruns the review only when the phone or email changed, including when the value is cleared.

If the review throws, the saved people stay and the election is flagged with reason `review-failed`, which stops online voting and every login code the same way. The error is logged and the super admin is emailed. An MX lookup error is caught for that domain, stored as unknown, and does not throw the review, so one DNS failure does not flag by itself. Flagging writes `ElectionFlagged`, emails the super admin with the masked rows, and sets `ElectionSendControls.Flagged`. That stops online voting and every login code (email, SMS, voice, and WhatsApp). The owner cannot turn `UseOnlineVoting` on or save an open online window (`elections.onlineVotingSuspended`). A window that is already open stays on the row, but `requestCode` sends nothing, sign-in is refused with `voting.auth.noOpenElections` when every matching open election is flagged, and ballot submit returns `voting.submit.notOpen`. Teller ballot entry is unchanged. Ballots already stored are not deleted. Clearing the flag deactivates the rows and writes `ElectionFlagCleared`. The next review flags the election again when that upload is over the threshold or the stored total is over the cap.

**Rejected alternative:** count only the current upload. Files of 3 would never flag, however many bad contacts the election stored.

**Rejected alternative:** apply the upload threshold of 3 to every stored contact. Four bad numbers spread across small uploads would flag. The election cap is 10 so a short list can be fixed without a flag.

**Rejected alternative:** leave a thrown review as a log and keep sending open. A review bug would leave codes and online voting available.

**Rejected alternative:** let one MX lookup failure throw the whole review and flag `review-failed`. A single DNS error would flag a clean list. That failure stays unknown for the domain.

**Rejected alternative:** treat a DNS timeout as no MX. A slow resolver would flag real addresses.

**Rejected alternative:** auto-clear the flag when a later review is under the threshold. Only a super admin clears it.

## Neutral requestCode reply (issue #371 slice 2)

**Status:** active  
**Evidence:** confirmed  
**Source:** issue #371  
**Revisit when:** requestCode is scoped to one election link

`POST /api/online-voting/requestCode` returns `voting.auth.requestCode.sentIfListed` ("If you are on the voter list, a code has been sent.") for every channel when the identifier is listed, unlisted, the window is closed, the phone is blocked, the election is flagged, a cap or prefix limit is hit, or the identifier is a kiosk code. The real reason stays in the server log and, when a guard ran, in `CodeSendLogs`. Validator 400s for a malformed body stay, because they do not say whether a well-formed address is on a list. A provider failure still returns `voting.auth.requestCode.sendFailed` so the voter can retry; that path has already matched a listed voter. `channelToken` is still issued only after a send is attempted.

The reply waits at least `AntiAbuse:RequestCodeMinimumMilliseconds` (default 200, and 0 is allowed). That stops an instant reject from standing apart from the database work. It does not copy a provider round trip.

**Rejected alternative:** issue a channel token when nothing is sent, so the JSON body is byte-for-byte the same. A joiner would still see silence versus `sent`, and a token for a rejected request was already rejected.

**Rejected alternative:** hold every unknown address for as long as a Twilio call. That makes the form slow and lets a client pin request threads.

## Phone-prefix cap (issue #371)

**Status:** active  
**Evidence:** confirmed  
**Source:** issue #371  
**Revisit when:** the prefix length or the default cap blocks a real congregation

SMS, voice, and WhatsApp also count against a system-wide sliding window per destination prefix, on top of the per-voter and per-election/owner caps. The prefix is the first `AntiAbuse:PhonePrefixDigits` digits of the libphonenumber E.164 form after `+` (default 6). The cap is `AntiAbuse:PhonePrefixSendLimit` per `AntiAbuse:PhonePrefixWindowMinutes` (defaults 100 and 60). Email is not counted and is not blocked by this cap.

The row is `PhonePrefixSendCounters`: the current hour-aligned bucket and the previous bucket. The estimate is the previous count scaled by how much of that hour is still inside the window, plus the current count. On SQL Server the increment is one `UPDATE ... OUTPUT` that matches only while the estimate is under the cap, the same shape as `TellerLoginLockoutService`. SQLite uses `RETURNING`. A hit does not send, returns the neutral reply, writes a masked `CodeSendLogs` row (`blocked-prefix-limit`), and emails the super admin. The alert key is `cap:prefix:{prefix}` and uses the existing throttle. The election and owner slots taken for that attempt are given back. A number that does not parse is not sent and is not alerted.

**Rejected alternative:** a counter that resets in full at the hour boundary. A walk could send the cap at :59 and the cap again at :00.

**Rejected alternative:** block email when a phone prefix is hot. Email is not the paid pump this cap is for.

## Election screen paid-channel status is cached for five seconds

**Status:** active  
**Evidence:** confirmed  
**Source:** issue #495  
**Revisit when:** the election screen must show a cap, freeze, or approval change on the next GET with no delay

`GetElectionByGuid` fills `PaidChannelBlockReason`, the allowance, and the used counts. Those lookups are cached in memory for five seconds, keyed by election, UTC date, and the configured allowance and daily cap. The election row and the teller-login lockout are read in the same query. Send enforcement (`CodeSendGuard` and the counters) does not read this cache. The owner-restriction banner, after a block clears, reloads the open election with `X-TallyJ-Refresh-Paid-Channels: 1`. That GET skips the stored snapshot and replaces it. A normal GET can still be up to five seconds behind.

**Reason:** opening an election loads it for the sidebar, and a ballot drawer can load it again. Each uncached load was an election-control read plus owner and daily-count reads. The drawer itself only needs fields such as number to elect.

**Rejected alternative:** omit the paid-channel fields unless the caller asks. The header and the election form use this same GET. Storing a partial payload as the current election would hide the block reason.

**Rejected alternative:** leave the lookups uncached. That is current on every GET, and slow when the same election is loaded again within a few seconds.

## Turnstile on anonymous sends and public writes

**Status:** active  
**Evidence:** confirmed for the two keys, the off-when-unset behavior, which routes are checked, and fail-open on a timeout, a network error, or an HTTP 5xx. The default of `Turnstile:FailOpenWhenUnreachable` is true; Glen will confirm that default. Inferred for not keeping a second hostname list.  
**Source:** issue #371 slice for bot friction; both keys must be set or the check stays off  
**Revisit when:** Glen confirms the fail-open default, or a public form that sends or writes is added

Cloudflare Turnstile runs only when `Turnstile:SiteKey` and `Turnstile:SecretKey` are both set. There is no separate enabled flag. Empty or placeholder values leave it off, the widget is not rendered, and the server skips the check. Startup logs one line either way. The SPA reads `turnstile.enabled` and `turnstile.siteKey` from `GET /api/auth/sign-in-capabilities`. The secret stays on the server.

The gate is server-side. The browser sends the token in `CF-Turnstile-Response`. The API posts that token, the secret, and the visitor IP to `https://challenges.cloudflare.com/turnstile/v0/siteverify`. A missing token, `success: false`, or an action that does not match the form refuses the request with `auth.errors.turnstileFailed`, writes `TurnstileRejected`, and does not send or write. The phrase does not say whether an address is listed or an account exists. The audit row does not store the token.

> Superseded 2026-12: this slice first refused every siteverify failure, including when Cloudflare could not be reached. That is now the opt-in. `Turnstile:FailOpenWhenUnreachable` defaults to true.

A timeout, a network error, or an HTTP 5xx allows the request when `Turnstile:FailOpenWhenUnreachable` is true. The server logs a warning and writes `TurnstileBypassed`. The token is not stored. Set the flag to false to refuse those requests the same way as a rejected token. An HTTP 4xx, or a body that cannot be read, still refuses the request: siteverify answered, and the answer was not a pass.

Checked routes: `POST /api/online-voting/requestCode` (email, SMS, voice, WhatsApp), `POST /api/auth/forgotPassword`, `POST /api/auth/teller-login`, `POST /api/auth/registerAccount`, `POST /api/auth/registerWithInvite`, and `POST /api/auth/resetPassword`. Officer login, ballot entry, voter code verify, direct kiosk login, and the IdP buttons are not checked. Email-link pages that confirm an address on their own are not checked: the visitor never fills a form, and a widget would race that automatic submit.

The widget is Managed and invisible until Cloudflare asks for a check (`appearance: interaction-only`). The script is loaded only on those pages. A token is refreshed when it expires. Hostname enforcement stays with the widget's hostname list in Cloudflare (`uat.v4.tallyj.com` and `v4.tallyj.com`). The server does not keep a second hostname list.

**Rejected alternative:** a `Turnstile:Enabled` flag that can be on without a secret. The server could not verify, and a missing key would have to fail closed and block voters.

**Rejected alternative:** always refuse when siteverify cannot be reached. An outage would stop voter codes and password reset until Cloudflare answered. That behavior is `Turnstile:FailOpenWhenUnreachable` set to false.

**Rejected alternative:** Turnstile on officer login or ballot entry. Those are not the anonymous send and public-write paths.

**Rejected alternative:** check the hostname in siteverify against a configured list. Cloudflare already binds the token to the widget hostname. A second list drifts between localhost, UAT, and production.
