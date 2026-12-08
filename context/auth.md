# Auth

## JWT user id claim lookup on .NET 10

**Status:** active  
**Evidence:** confirmed  
**Source:** project agent notes (`AGENTS.md`)  
**Revisit when:** identity/JWT middleware or claim mapping changes, or .NET major upgrade changes claim defaults again

User IDs are stored in JWT `sub` claims. Code that reads the current user ID must check both:

```csharp
User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst("sub")?.Value
```

**Reason:** on .NET 10, claim type mapping for the subject claim is not always the same as older stacks; reading only `ClaimTypes.NameIdentifier` or only `"sub"` fails depending on token and middleware configuration.

**Rejected alternative:** assume a single claim type everywhere. That breaks in one of the two common configurations and produces hard-to-spot auth bugs (null user id, wrong scoping).

## Online-voter session is a distinct httpOnly cookie

**Status:** active  
**Evidence:** confirmed  
**Source:** issue #250; CodeQL `js/clear-text-storage-of-sensitive-data` on `voter_token` / `voter_id` in localStorage; teller cookie pattern in `SecureCookieMiddleware`  
**Revisit when:** voter JWT lifetime or cookie attributes change, or teller/voter sessions must be mutually exclusive

Online voters use the same JWT claims as before (`voterType=online`, `voterId`, `voterIdType`). Only transport changed.

- **Cookie `voter_token`:** httpOnly, **always** Secure + SameSite=Strict + host-only (no Domain), Path=/ — the session JWT (24h). Never written to `localStorage` / `sessionStorage` and not returned in auth JSON.
- **Cookie `voter_session=1`:** same attributes except **not** httpOnly — a boolean flag so the SPA can detect a session and call `GET /api/online-voting/me` to restore `voterId`.
- **Cookie name is not `auth_token`.** Teller and voter JWTs can coexist in one browser. `OnMessageReceived` prefers `voter_token` on `/api/online-voting/*`, `/hubs/all-voters`, and `/hubs/voter-personal`; everywhere else it prefers `auth_token`. Bearer and hub `access_token` query still win when present (tests / tools).
- **Logout:** `POST /api/online-voting/logout` clears only voter cookies, using the same Secure/Strict/host-only attributes so the browser expires them. Teller logout still clears only teller cookies.
- **Dev / prod:** local Vite is HTTPS (`:8095`) and proxies `/api` and `/hubs` to HTTP `:5016`. The backend therefore sees `Request.IsHttps == false`. Voter cookies ignore that and stay Secure. UAT/prod are HTTPS.

**Rejected alternative:** copy the teller HTTP-dev exception (`Secure`/`SameSite`/`Domain` from `Request.IsHttps`). Rejected — Vite already presents HTTPS to the browser; issuing `Secure=false` voter cookies behind the proxy is not what operators want. Teller cookies keep that exception in this slice.

**Multi-tab:** cookies are shared across tabs on the same origin. Logging out in one tab clears cookies for all tabs; other tabs discover this on the next `/me` or `availableElections` call (401 → treat as logged out).

**Multi-device:** each device has its own cookie. A new login still notifies other sessions via VoterPersonal `updateVoter` (`login: true`). Logout on device A does not revoke device B’s JWT; B’s cookie lasts until expiry or its own logout.

**Rejected alternative:** reuse `auth_token` for voters. A teller who then votes (or the reverse) would overwrite the other session.

**Rejected alternative:** keep the JWT in the auth response body and only stop persisting it. XSS can still read the response; teller auth already omits tokens from the body.

**Rejected alternative:** encrypt the JWT in `localStorage`. Not a fix under XSS (issue #250 / #249).

## Open sign-up starts restricted (issue #414)

**Status:** active  
**Evidence:** confirmed  
**Source:** issue #414 and the owner's answers on that issue (approval is per owner)  
**Revisit when:** review should require a captcha, or invited accounts should start restricted

Anyone can create a teller account again. `POST /api/auth/registerAccount` creates a local email/password user, sends the existing verification email, and stays on the per-IP rate limit. Google, and the other teller sign-in methods that create an account, do the same. The new row is `OwnerSendControls.RestrictionStatus = Restricted`. Login still requires a confirmed email. Local login with an authenticator shows the code step before any session cookie is set.

Officer and voter sign-in methods are separate host settings under `SignIn` (see `docs/SIGN_IN_METHODS.md`). A method is offered only when its flag is on and, outside Development and Testing, the provider settings it already uses are present. Guest teller passcode login is not one of those methods: it stays the election passcode gate. Turning a method off does not end a session that is already signed in. Local officer login stays on unless the host turns that flag off. Voter methods may all be off.

A SuperAdmin one-time invite still creates one local account. That account is **Approved**, because a super admin already issued the link. The invitee still confirms the email.

What a restricted election cannot do is enforced on the server: send voter codes or messages (email, SMS, voice, and the head-teller WhatsApp notify), and turn on or open online voting. An election is restricted only when none of its owners or co-admins is approved. One approved owner keeps the election open, so adding a restricted co-admin does not close it. A rejected owner freezes and later deletes only elections that are not shared with an owner or admin who is not rejected. The account-level send freeze is a separate kill switch and is not set by rejection.

A restricted or review-requested owner can email a test code to their own account address from `POST /api/account/owner-test-code`. That mail is not a voter login code and does not open online voting. One account can send one test code a minute and five a UTC day. Voter `requestCode` still requires an open election, so it is not the test path. Voters also keep seeing an open election that still has an approved owner after a co-admin is rejected. An election is hidden from voters for rejection only when no owner or co-admin is approved and at least one is rejected. Setup, people upload, teller entry, tallying, and reports stay available. A package import that had online voting on is saved with it off when the importing account is not approved and the election has no approved owner.

The owner sees a banner and can request a review at most once every 24 hours. That emails every address in `SuperAdmin:Emails` with the subject prefix `[TallyJ review request]`. The super-admin review page can approve, reject, or hold. Approve also approves paid sends. Reject freezes and later deletes only elections that are not shared with a non-rejected owner or admin. A background job deletes those 30 days later unless a super admin deletes them sooner. An election shared with any non-rejected owner or admin is neither frozen nor deleted, and voters stop seeing it only when no owner or co-admin is approved. The banner says this is site-administrator approval, separate from the verified email required to sign in. It reloads when the browser tab is shown again and when the route changes. When that reload finds the account no longer blocked, the open election is loaded again so online voting is not left on the restricted state from before approval.

Existing accounts are migrated to Approved, including paid sends. A missing restriction row does not block email codes or online voting, so rows written before this column are not treated as new sign-ups.

**Rejected alternative:** keep approval per election. The owner answered that trust belongs to the account: once approved, every election of that account is unrestricted, and a later list upload re-restricts an election only when the existing bad-contact checks flag it.

**Rejected alternative:** leave open email/password registration disabled. The invite-only gate was the response to spam; restricted mode plus review is the replacement, and invites stay for communities that should start trusted.

> Superseded 2026-11: open `POST /api/auth/registerAccount` returned `auth.errors.openRegisterDisabled`. See the IdP-first section below for what was true then.

## IdP account creation writes AccountCreated (issue #371 slice 6)

**Status:** active  
**Evidence:** confirmed  
**Source:** issue #371  
**Revisit when:** a new teller sign-in method creates accounts, or older IdP accounts are backfilled with AccountCreated

Google (redirect and One Tap), Telegram, Facebook, and Kakao each write one `AccountCreated` row when that sign-in creates the `AppUser`. A later sign-in on the same account writes none. `Details` is `Account created via {provider}`. It does not include the email, a Telegram id, or a display name. The address stays on the audit row's email column, the same as local registration and the SuperAdmin invite. `SecurityAuditService` copies `Details` into the application log, so an address in `Details` would be logged. The IP stays on the IP column.

The owner review signup time is the earliest `AccountCreated` row for that user. When that row is missing (accounts created before this write), it is the earliest `OAuthLoginSuccess`.

**Rejected alternative:** use whichever of `AccountCreated` and `OAuthLoginSuccess` is earlier. An older login row would hide the create event.

**Rejected alternative:** put the provider and the email address in `Details`. The email is already a column, and `Details` is written to the log.

## Co-admins are existing officer accounts

**Status:** active  
**Evidence:** confirmed  
**Revisit when:** co-admins should be invited before they have an account, or ownership should be transferable

An election owner adds a co-admin from the election settings page by the email of an account that already exists and has confirmed that email. The row is `JoinElectionUsers` with role `Admin`, the same role `CreateElection` writes for the person who created the election. Role `Owner` is the older ownership row. Both roles are the owners and co-admins in the #414 restriction rule. There is no invite email and no new role.

Who may list, add, or remove is `FullTellerAccess`: an Owner or Admin join on that election, an Identity `Admin`, or an address in `SuperAdmin:Emails`. A guest teller and a `Teller` join cannot. A role `Owner` row cannot be removed. The last remaining Owner or Admin cannot be removed, so an election created with a single `Admin` row cannot be left with nobody. The person who created the election is stored as `Admin`, and that row can be removed once another owner or admin exists. Adding an email that is already an Owner or Admin does not insert a second row.

An unknown email is `elections.admins.noAccount` (“No account found for that email. Ask them to sign up first.”). Open registration already answers `auth.errors.emailAlreadyExists` when the address is taken, and the admin list shows whether the add created a row, so a vague “if they have an account, they’ve been added” would still reveal the same fact and would look like success when nothing changed. Password reset stays neutral; this screen is only for someone who already manages the election.

An account that exists but has not confirmed its email is `elections.admins.emailNotConfirmed` (“That account hasn't confirmed its email yet. Ask them to confirm it first.”) and is not added. Sign-in already requires a confirmed email, so that account could not manage the election until then.

Adding or removing a co-admin does not write a restriction flag, freeze sends, or turn online voting off. `OwnerRestrictionQueries` reads the Owner and Admin joins on the next check. One approved owner or co-admin keeps the election unrestricted, so a restricted co-admin does not close it. Removing the only approved co-admin leaves it restricted when every remaining owner or admin is explicitly restricted, in review, or rejected. That re-restriction blocks new voter codes and turning online voting on or open. An open online-voting window stays on the row.

**Rejected alternative:** make the creating `Admin` row sticky, the way role `Owner` is. The creator can leave once another admin remains; only the last owner or admin, and any role `Owner` row, stay.

**Rejected alternative:** add an unconfirmed account and rely on the sign-in gate. The add itself refuses, and the message tells the other person to confirm first.

**Rejected alternative:** clearing `UseOnlineVoting` or freezing sends when the last approved co-admin is removed. The existing send and open gates already stop a restricted election.

**Rejected alternative:** store a new “election is restricted” bit and recompute it inside add and remove. The gates already recompute from the joins. A second flag would drift from them.

**Rejected alternative:** invite an address that has no account, or transfer the `Owner` row. Both were out of this change.

## IdP-first teller signup (issue #347)

**Status:** superseded  
**Evidence:** confirmed  
**Source:** issue #347; product decision 2026-09-16 (Glen)  
**Revisit when:** another teller IdP is added

> Superseded 2026-11: open registration is back, and new accounts start restricted. See [Open sign-up starts restricted](#open-sign-up-starts-restricted-issue-414).

New teller/admin accounts were created through Google (teller external auth: `google/login`, `google/one-tap`). Open anonymous `POST /api/auth/registerAccount` was disabled and returned the i18n key `auth.errors.openRegisterDisabled`. Existing local email/password **login** was unchanged.

The SPA `/register` page without an invite query explained Google-first signup and sent the user to Google or `/login`.

**Rejected alternative:** keep v3-style open email/password register and add captcha. Live v3 already saw spam Admin Registered accounts; captcha was not the strategy. Issue #414 later reopened registration with a restricted account instead of captcha.

> Superseded 2026-09: “build invite-only email signup later.” That leftover is the SuperAdmin one-time invite path below.

**Rejected alternative:** remove `POST /api/auth/registerAccount` entirely. Leftover clients got a clear i18n error instead of a silent 404. The endpoint stayed rate-limited, which is why it could be reopened without a new route.

Testing/Development accept the same `dev-google:{email}` credential as voter Google tests so teller create/login can be mocked without calling Google.

## SuperAdmin one-time invite for local email/password signup (issue #347 leftover)

**Status:** active  
**Evidence:** confirmed  
**Source:** issue #347 leftover after #348; product rule for communities that cannot use Google  
**Revisit when:** invites should be bound to a pre-filled email, Head Teller should issue them, or captcha is added on this path only

Communities that should start trusted still get a **one-time invite link**. SuperAdmin (`POST /api/superadmin/account-invites`) issues the link. The raw token is returned once and stored only as SHA-256. Anonymous `GET /api/auth/account-invite` peeks it; `POST /api/auth/registerWithInvite` consumes it and calls existing `LocalAuthService.RegisterAsync` (same Identity `AppUser` store, same verification email), then marks that account Approved. After use or expiry (7 days) the invite is dead. Open `registerAccount` creates a Restricted account instead.

`/register?invite=` shows the email/password form only when peek says the token is still usable. SuperAdmin Users has “Issue email/password invite.”

**Rejected alternative:** let Head Teller issue invites. Policy `HeadTellerAccess` (handler `ElectionMemberAccessHandler`) is election-route-scoped (user + election GUID). Creating a site-wide login account is not an election privilege, so SuperAdmin is the issuer.

**Rejected alternative:** a second user table or a parallel register service. Invite redeem must go through `RegisterAsync` so password rules, unique email, and verification stay one path.

**Rejected alternative:** bind the invite to a SuperAdmin-chosen email in this slice. The product asked for a one-time link that creates one account; the invitee picks the address. Binding can be added later if leaked-link squat becomes a problem.

**Rejected alternative:** captcha on this path. Optional later hardening only; not the strategy and not in this slice.

**Rejected alternative:** skip email verification on invite create so login works immediately. Invite only authorizes *creating* the row; proving inbox ownership stays the existing local-account pattern. Tests confirm the email, then password login succeeds.

## Proxy-aware auth rate limits (issue #192 leftover)

**Status:** active  
**Evidence:** confirmed  
**Source:** issue #192 remaining work; PR #328 review — leftmost XFF is client-spoofable; Azure Front Door docs (append socket IP)  
**Revisit when:** ingress changes (no longer App Service / Front Door), venue halls regularly exceed the 60/min IP ceiling, or rate limits move off the in-memory middleware

> Superseded 2026-09: keying on the **leftmost** X-Forwarded-For / Forwarded IP. Azure Front Door and App Service **append** the connecting socket IP. Leftmost is whatever the client sent (`fake` or `fake, real`), so a new leftmost address opened a new 5/min bucket and bypassed the limit.

> Superseded 2026-09: keying on `RemoteIpAddress` after `UseForwardedHeaders` applies XFF with ForwardLimit 2. Tried after the rightmost-public design and reverted — trust-all + a hop limit can still rewrite RemoteIp from a client-controlled chain.

Auth rate-limit keys use the IP the **trusted ingress** saw, not a client-supplied leftmost address.

- **No proxy hop** (public `RemoteIpAddress`): key is that address. XFF / Forwarded are ignored so a direct client cannot pick a bucket.
- **Infrastructure peer** (`RemoteIpAddress` is null, loopback, or private — TestServer, App Service ARR, or any other host that presents a private socket address): parse XFF (else RFC 7239 `Forwarded`) and take the **rightmost public** IP. That is the socket address the platform appended. Private / loopback / link-local / CGNAT (100.64/10) suffix hops are skipped. Two connecting clients behind one proxy therefore get two buckets; changing only the leftmost XFF stays in the same bucket.

> Superseded 2026-11: proto-only `UseForwardedHeaders`. See [Platform proxy forwarded headers](#platform-proxy-forwarded-headers-issue-410). Leaving `X-Forwarded-For` unapplied kept `RemoteIpAddress` on the platform hop, so login events, unusual-location checks, and audit rows never saw the client.

Rate-limit keying still reads the client through `GetClientIpAddress` (rightmost public address when the TCP peer is an infrastructure hop). A public `RemoteIpAddress` is the client and forwarded headers are ignored. See the platform-proxy section for the one-hop middleware in front of that helper.

The same in-memory middleware still owns the limits. Account `POST /api/auth/login` and guest teller `POST /api/auth/teller-login` count **failed attempts only** (`LoginIpMaxRequests` and `TellerLoginIpMaxRequests`, 20 per minute per trusted-ingress IP). A successful login does not consume the bucket. The middleware still returns 429 `error.tooManyRequests` up front when that bucket is already full, and it records the timestamp only after the endpoint runs and only for a counted failure: bad credentials or an invalid two-factor code on login, or an unknown election / wrong passcode on teller-login. Not-open, no-main-teller, and locked teller replies do not count, and neither do account-locked or unverified-email replies. An invalid two-factor code on `POST /api/auth/login` does count. That failure also calls `AccessFailedAsync`, so the account locks after `MaxFailedAccessAttempts` (5), the same as a bad password. The attempt that crosses that lock returns the account-locked reply and does not also consume the IP bucket. Only a full success clears the access-failed count: the password, and the two-factor code when one is required. A correct password with no code is the prompt. It does not count as a failure and it does not clear the count. Clearing it there would let a password holder send four wrong codes, one empty-code request, and repeat, including from rotating IPs, and the account would never lock. A user without two-factor still has the count cleared by a successful password login. Venues often share one public IP behind NAT, so counting every request, including a successful teller join, would 429 the next person in the hall. The failure is recorded after the endpoint returns, so parallel failures from one IP can all pass the check before any is recorded and a burst can go past 20. The per-IP cap is approximate under concurrency. The per-election lockout (10 consecutive wrong passcodes) and the account lockout are the real guards; see the guest teller login lockout section. Other teller routes (the disabled register endpoint, 2FA, password reset, teller OAuth) stay **tight per trusted-ingress IP** and still count every request. Anonymous voter `requestCode` / `verifyCode` do **not** use that login IP bucket: elections often share one venue WiFi / community NAT, so a public `RemoteIp` is the whole hall. Those routes use a **5/min per VoterId** bucket (JSON body peek capped at 16 KiB even when ContentLength is missing / chunked; a fitting body is replaced with a MemoryStream at position 0 so model binding still works) plus a **60/min per trusted-ingress IP** venue ceiling. Oversized / peek-overflow bodies are **413** (`error.payloadTooLarge`) and do not continue to model binding — they must not be demoted to `missing:{ip}`, or a padded body with a real voterId would opt out of the cross-IP identifier ceiling. `missing:{ip}` is only for a genuinely empty, malformed, or absent `voterId`. Voter OAuth (`/api/online-voting/*Auth`) has no VoterId in the body — venue IP ceiling only. Teller OAuth stays on the tight IP table.

429 bodies return the i18n key `error.tooManyRequests` (same pattern as voter verify keys). That string lives only in `frontend/src/locales/en/errors.json`; other locales are not given English placeholders (missing keys fall back to English). The SPA resolves those keys instead of a single generic verify message. `VerifyAttempts` on `OnlineVoter` still locks five failed codes for that row; the middleware 429 is a cheap pre-service cap. The fifth mismatch returns `tooManyAttempts` on that call so the row lock is reachable under the 5/min per-VoterId middleware ceiling (a sixth HTTP call would otherwise be 429 first).

**Rejected alternative:** leftmost XFF as “original client.” Front Door’s own docs say an existing XFF is appended; the left side is attacker-controlled.

**Rejected alternative:** `UseForwardedHeaders` for XFF with KnownProxies cleared and ForwardLimit 2. That trust-all walk can set `RemoteIpAddress` to a spoofed entry, after which a “use RemoteIp” key is also spoofable. ForwardLimit stays 1; the helper still skips a private hop the middleware did not peel. See the platform-proxy section.

**Rejected alternative:** keep keying on `RemoteIpAddress` only. On Azure UAT that address is the platform hop, so one client locks everyone out or the limit never isolates a single attacker.

> Superseded 2026-09: treat used and never-issued as one `noCodeFound` key. A consumed OTP still leaves `VerifyCodeDate` set after `VerifyCode` is cleared, so tellers can tell “already used” from “never issued.” See the verify-error keys section below.

**Rejected alternative:** split venue clients by trusting leftmost XFF. That reopens the spoof bypass. Two clients Azure actually distinguishes (two public RemoteIps, or two rightmost-public hops behind an infrastructure peer) stay two IP buckets; people behind one real public NAT share the venue ceiling and are separated by VoterId.

**Rejected alternative:** keep 5/min per IP on `requestCode` / `verifyCode`. A hall on one public address locks after a few voters — the opposite of the Front Door “one proxy hop” problem.

**Rejected alternative:** treat a too-large peek as a missing voterId (`missing:{ip}`). The request would still bind and send SMS/email for the real voterId, so padding past 16 KiB evaded the global per-identifier cap (N IPs × 5/min).

**Rejected alternative:** endpoint filter or service-level identifier limit as the primary mechanism. An endpoint filter sees the bound DTO but would split IP vs identifier across two pipeline stages. Service-level already has `VerifyAttempts`; it runs after routing/DB work and still needs an IP ceiling in middleware. Reading a capped body prefix in the existing middleware keeps both buckets in one place.

**Rejected alternative:** rebuild on ASP.NET `RateLimiter` or add a new auth flow. #192 said do not rebuild auth; this slice only fixes keying, coverage, and i18n bodies.

> Superseded 2026-10: count every `POST /api/auth/login` and `POST /api/auth/teller-login` request, including successes, at 5 per minute per trusted-ingress IP. See the guest teller login lockout section.

## Platform proxy forwarded headers (issue #410)

**Status:** active  
**Evidence:** confirmed  
**Source:** issue #410 — on Linux Azure App Service every request arrived as `::ffff:169.254.129.1` over http; review of the first fix, which trusted every peer  
**Revisit when:** a proxy's address is a public IP that is not listed in `ForwardedHeaders:KnownProxies`, or the platform inserts more than one proxy hop

> Superseded 2026-11: clearing `KnownProxies`, `KnownIPNetworks`, and `KnownNetworks` while `TrustPlatformProxy` defaults to true. An empty known-proxy list makes the middleware apply `X-Forwarded-For` from any peer. With `ForwardLimit` 1 the client-supplied value becomes `RemoteIpAddress`. IIS in-process (`backend/web.config`, `hostingModel="inprocess"`) does not add `X-Forwarded-For`, and neither does Kestrel when nothing sits in front of it, so that value is whatever the client typed. Login and teller-login buckets, the voter venue ceiling, audit logs, and unusual-location checks would then use a chosen IP.

`ForwardedHeaders:TrustPlatformProxy` defaults to true (`backend/appsettings.json`). The pipeline calls `UseForwardedHeaders` before rate limiting, authentication, security-event and audit logging, and HTTPS redirection. The options apply `X-Forwarded-For` and `X-Forwarded-Proto` with `ForwardLimit` 1. The peer is trusted only when it is an infrastructure address, the same kind of hop `GetClientIpAddress` already treats as a proxy:

- loopback `127.0.0.0/8` and `::1/128` (nginx or Apache on the same machine, and the test host)
- RFC 1918 `10.0.0.0/8`, `172.16.0.0/12`, `192.168.0.0/16`
- link-local `169.254.0.0/16`, which covers Azure App Service `169.254.129.1`
- IPv6 unique-local `fc00::/7` and link-local `fe80::/10`
- the IPv4-mapped form of each IPv4 range. The middleware also maps `::ffff:a.b.c.d` to IPv4 before the check, so the App Service peer matches `169.254.0.0/16` either way

`ForwardedHeaders:KnownProxies` adds extra proxy IPs or CIDRs, for a load balancer whose address is public. There is no Azure-only setting. A public `RemoteIpAddress` is not a trusted proxy, so a direct client cannot replace it. Set `TrustPlatformProxy` false to ignore the headers entirely.

Login protection, unusual-login location, audit logs, and rate limits take the client from `HttpContext.GetClientIpAddress()`. After the middleware, a public `RemoteIpAddress` is that client and a leftover `X-Forwarded-For` is ignored. If the single consumed hop is still an infrastructure address, the helper uses the rightmost public address left on `X-Forwarded-For` or `Forwarded`.

**Rejected alternative:** leave forwarding proto-only. The scheme was corrected and the client IP was not, so unusual-location, per-IP limits, and audit rows collapsed onto the platform hop.

**Rejected alternative:** clear the known-proxy lists. That trusts every directly connected client. IIS in-process would accept a spoofed `X-Forwarded-For` as the client IP.

**Rejected alternative:** default `TrustPlatformProxy` to false and turn it on only for Azure. nginx or Apache on loopback, and App Service, would keep the platform hop until someone found the switch.

**Rejected alternative:** ForwardLimit 2, or an unlimited walk, even limited to infrastructure peers. A longer walk continues into the client-supplied prefix. That is the design reverted in 2026-09.

**Rejected alternative:** read only `Connection.RemoteIpAddress` and drop the helper. When the rightmost header entry is the private platform address, one hop leaves `RemoteIpAddress` on that hop.

## Distinct voter verify error keys (issue #192 leftover)

**Status:** active  
**Evidence:** inferred  
**Source:** issue #192 remaining checklist; existing `{ error }` 400 bodies and `messageKey` i18n keys; `OnlineVoter.VerifyCodeDate` is not cleared on success  
**Revisit when:** used OTPs must be remembered across a later `requestCode`, or mismatch remaining-attempts should move off the 400 body

`POST /api/online-voting/verifyCode` keeps the existing `{ error }` body. The keys are stable phrase keys, not English and not a second error protocol.

- `voting.auth.verify.codeExpired` — live row, code older than 15 minutes
- `voting.auth.verify.alreadyUsed` — `VerifyCode` empty and `VerifyCodeDate` set (consumed OTP; date is the issue time of the code that was used)
- `voting.auth.verify.noCodeFound` — `VerifyCode` empty and `VerifyCodeDate` null (never issued)
- `voting.auth.verify.tooManyAttempts` — five failed mismatches on that row (`VerifyAttempts`)
- `voting.auth.verify.invalidCode` — mismatch with attempts left; 400 also includes `attempts` (remaining). The service still encodes `invalidCode:N` internally; the controller splits that into the stable key plus `attempts` so the SPA can interpolate `{attempts}`
- `error.tooManyRequests` — middleware 429, not a verify-row lock

The voter login page runs those keys through `resolveUserFacingApiError` (and understands a leftover `invalidCode:N` string). It does not collapse them into `voting.auth.verify.failed`.

**Rejected alternative:** keep used and never-issued as one `noCodeFound`. The issue asked for an “already used” key. Distinguishing them does not need a new column: success clears `VerifyCode` and leaves `VerifyCodeDate`.

**Rejected alternative:** keep `voting.auth.verify.invalidCode:4` as the public `error` string. That is not a stable i18n key; `te()` misses it and the UI shows the raw suffix. Remaining count stays a sibling field.

**Rejected alternative:** store a used-code hash so a later `requestCode` can still say “already used” for the old code. After a new code is issued the old one is simply a mismatch; only a replay with no new request is `alreadyUsed`.

## Online ballot identity is the voter session (issue #371 slice 0)

**Status:** active  
**Evidence:** confirmed  
**Source:** issue #371; product rule that a pending online ballot stays editable until a teller Accept-all (#188)  
**Revisit when:** voter JWTs are pinned to one election, or `submitBallot` / `voteStatus` drop the client voter id from the contract

`POST /api/online-voting/{electionGuid}/submitBallot` and `GET /api/online-voting/{electionGuid}/{voterId}/voteStatus` require policy `OnlineVoter`. The person is the `voterId` claim on the httpOnly `voter_token` (or a Bearer voter JWT in tests). A body or route id that is present and not exactly that claim is 403. Unknown election and “not on this election’s list” are the same 403 body (`error: forbidden`) — no phrase key and no id. No voter session is 401. A teller JWT is authenticated but fails `OnlineVoter` (403); it is not a voter session.

List membership is a `Person` row on that election (email, phone, or kiosk code). A missing person does not create an `OnlineVotingInfo` under a new guid. Email and phone sessions are not pinned to one election: one login may submit on every open election that lists that address (`availableElections`). A kiosk id already embeds its election; using it on another election is the same 403. Window, Finalized, and “already processed” still apply only after the person is on the list. Vote status for that person stays readable when the window is closed. Accept-all stays a teller action and does not take a voter id.

**Rejected alternative:** ignore a mismatched client id and silently write the session’s ballot. A wrong id must fail, so a buggy client cannot look like success while the request named someone else.

**Rejected alternative:** remove `voterId` from the route and submit DTO in this slice. The server never uses a non-matching value, and the SPA already sends the session id. Dropping it is a client regen with no extra safety.

**Rejected alternative:** put `electionGuid` on the voter JWT. Email and phone voters pick among every open election that lists them. Kiosk scope stays inside the voter id.

## Guest teller login lockout (issue #371 slice 1)

**Status:** active  
**Evidence:** confirmed  
**Source:** issue #371 slice 1; PR #374 review  
**Revisit when:** shared passcodes are stored hashed, or lockout should notify the owner by email

Guest tellers sign in with `POST /api/auth/teller-login` and the election's shared passcode. That path had no rate limit and no lockout. Account login for owners and admins is not covered by this lockout row and still works while guest teller login is locked.

- **Per trusted-ingress IP:** 20 failed attempts per minute, in `RateLimitingMiddleware` (`TellerLoginIpMaxRequests`). Successes do not consume the bucket. An unknown election or a wrong passcode counts; not-open, no-main-teller, and locked replies do not. The middleware records the failure after the action and still rejects with 429 `error.tooManyRequests` before the action when the bucket is already full; that 429 is not a passcode failure. Many tellers at one venue share a public IP behind NAT, so the cap counts failures only. The per-election lockout is the guessing guard. This cap is a code constant, like the other teller routes, not a config value. Account login uses the same failure-only shape at `LoginIpMaxRequests` (20 per minute). A bad password or an invalid two-factor code counts. The per-IP cap is approximate under concurrency, because the failure is recorded after the endpoint returns; the per-election lockout and the account lockout are the real guards.
- **Per election, across IPs:** table `TellerLoginLockouts` (migration `AddTellerLoginLockouts`), one row keyed by `ElectionGuid`. After `TellerLoginProtection:MaxConsecutiveFailures` wrong passcodes in a row (default 10), guest teller login stays locked until `LockedUntil` (`CooldownMinutes`, default 15). A successful login sets the count back to 0 and clears `LockedUntil`. When `LockedUntil` is already in the past, the next wrong passcode starts the count at 1. Only the statement that crosses the threshold writes one `TellerLoginLocked` audit row (details include the UTC end time and the failure count). Later attempts during the lock do not write another lockout row.
- **Atomic count on SQL Server:** `RecordPasscodeFailureAsync` is one `UPDATE ... OUTPUT inserted.ConsecutiveFailures, inserted.LockedUntil, deleted.LockedUntil`. `ConsecutiveFailures` becomes 1 when `LockedUntil` is already in the past, otherwise it increments. `LockedUntil` stays put while that lock is still in the future, and is set only when the new count reaches the threshold and no lock is active. A missing row is inserted, and a duplicate-key error is retried. `LockoutStarted` is true only for the update that crossed the threshold. A failure never writes `LockedUntil = NULL` over a lock that is still active.
- **SQLite tests cannot show that race.** The test host has no `OUTPUT deleted.*`. Its `UPDATE` only matches a row whose lock is missing or already expired, and `RETURNING` is the values that statement wrote. A parallel test still asserts one `TellerLoginLocked` row and a count no higher than the failures that were processed. It does not prove the SQL Server statement is free of lost updates.
- **Who is locked:** only the shared-passcode path. While locked, every teller-login attempt for that election returns 400 `auth.tellerJoin.locked`, including a correct passcode. `GET` election sets `tellerLoginLockedUntil` when the lock is still in the future. The guest-teller share control shows `elections.tellerLoginLocked`.
- **Check order:** load the election; a missing election returns `auth.tellerJoin.invalidElection` (the compare against a placeholder still runs). `IsGuestTellerAccessOpen` and `HasActiveMainTeller` run next, before the passcode compare and before the lockout counter. A closed election returns `auth.tellerJoin.notOpen`. No connected main teller returns `auth.tellerJoin.noMainTeller`. Those two are not passcode failures. A wrong passcode on an open election returns the same `auth.tellerJoin.invalidElection` body as a missing election. `TellerJoinPage` shows the server text, so those replies are phrase keys.
- **Owner remedy:** `GET /api/public/elections` lists the GUIDs of open elections, so a caller who is not a guest teller can keep posting wrong passcodes and hold the lock. Changing the passcode to a different value in `UpdateElectionAsync` resets that election's lockout row. `TellerLoginUnlocked` is written only when that row had a failure count or a lock. `POST /api/elections/{guid}/teller-login-unlock` (`FullTellerAccess`: election Owner or Admin, or a global Admin) clears the same row and writes the audit even when nothing was locked, and the share drawer has an Unlock button beside the lockout alert. Unlock alone does not stop the next burst; changing the passcode does, because the old code no longer matches.
- **Compare:** `CryptographicOperations.FixedTimeEquals` on UTF-8 bytes. Unequal lengths still run that compare (the stored bytes against themselves) and then return false. An empty stored passcode does not match.
- **Minimum length:** `TellerLoginProtection:MinimumPasscodeLength` (default 6) applies when an owner creates or changes the passcode. Empty clears it. Saving the same stored value is allowed when that value is already shorter. Login still accepts a stored short passcode. The validation message is `elections.form.electionPasscodeMinLength`. The update check reads the stored passcode with a synchronous query: ASP.NET automatic validation cannot run `MustAsync`. The SPA constant and that English sentence are fixed at 6; the client is not sent `MinimumPasscodeLength`. JSON import and Duplicate clear a passcode shorter than that length, leave it blank, and return `elections.form.electionPasscodeNotCopied`. The dashboard shows that key as a warning toast after the success message. The package-import log sends the same key; the loader dialog translates a line when `te(line.message)` is true, and leaves ordinary English loader lines as they are. v2 package import (`TallyJv2ElectionImportService`) is unchanged and can still store a short passcode.

**Rejected alternative:** count every login and teller-login request, including successes, at 5 per minute per IP. A venue behind one NAT then 429s the next teller who has the right passcode. The per-election row, not that IP bucket, is what stops passcode guessing.

> Superseded 2026-10 — earlier rule, replaced: an invalid two-factor code on account login did not consume the per-IP bucket, and a correct password cleared the access-failed count before the code was checked. That is no longer the rule. `VerifyAsync` had no attempt counter, so guessing a TOTP on `POST /api/auth/login` was unlimited per IP and per user. TOTP accepts any of 11 codes in a ±5 step window, which made that route easier than `/api/auth/verify2fa` (still 10 requests a minute, every request).

**Rejected alternative:** leave a wrong TOTP off the IP bucket and off `AccessFailedAsync`, because the password was already correct. The login body would stay an easier guess than `verify2fa`.

**Rejected alternative:** clear the access-failed count when the password is correct and no two-factor code is sent, because that request is only the prompt. A password holder can then send that request between guesses and the account never locks, including from rotating IPs.

**Rejected alternative:** an in-memory per-election bucket in `RateLimitStore` (the issue's first sketch was a fail window inside the existing limiter). That count resets on restart and is not shared by a second instance, and a per-IP bucket does not stop an attacker who rotates addresses.

**Rejected alternative:** rebuild this limit on ASP.NET `RateLimiter`. The IP cap stays on the middleware that already keys teller routes; the lockout needs a row that outlives the process.

**Rejected alternative:** enforce the minimum length at login. Elections that already stored a shorter passcode would be unable to sign tellers in.

**Rejected alternative:** leave the failure count at the threshold after the cooldown, so the next wrong passcode locks again immediately. The cooldown is the penalty; the next run of consecutive failures starts at 1.

**Rejected alternative:** `SELECT ... WITH (UPDLOCK, HOLDLOCK)` or a `rowversion` retry around the read-increment-save. One `UPDATE ... OUTPUT` is the increment and the lock decision, so two requests cannot both observe the old count.

**Rejected alternative:** compare the passcode before the open and main-teller checks, so a closed election can return "not open" only when the code matches. That reply is different from a wrong code, so the passcode can be guessed while the election is closed.

**Rejected alternative:** send `MinimumPasscodeLength` to the client. The create and edit forms and `elections.form.electionPasscodeMinLength` stay fixed at the default of 6.

## Pre-auth voter-code delivery channel (issue #229)

**Status:** active  
**Evidence:** confirmed  
**Source:** issue #229 security notes; v3 VoterCodeHub used a short client key; 2026-09-20 product decision to ship live status  
**Revisit when:** channel tokens must survive a multi-instance farm, or join should be one-shot with no reconnect

Live delivery status for SMS/voice/email login uses an **anonymous** SignalR hub (`/hubs/voter-code`). Isolation is the unguessability of a **server-issued** token, not JWT (the voter is not authenticated yet).

- Token is 256 bits of CSPRNG, returned once on `requestCode`, stored only as SHA-256, TTL 10 minutes.
- One live joiner; reconnect after disconnect is allowed until TTL.
- Hub payloads are status + i18n key only. The one-time code is never sent on the hub (dev echo remains HTTP-only in Development/Testing).
- No extra PII: the verify step already shows the contact the voter typed; status strings do not repeat phone/email.
- Rate limits and SMS-pumping gates are unchanged and run **before** a channel exists.

**Rejected alternative:** reuse AllVoters / VoterPersonal (need an online-voter JWT). Rejected — this is the login request, before verify.

**Rejected alternative:** client-generated channel key (v3). Rejected as too weak.

**Why 10 minutes, not 15:** the OTP window is 15 minutes; the status channel only needs to cover send + Twilio callbacks + a reconnect. A leaked token should die before the code does.

See `context/realtime.md` for hub groups, replay-on-join, and provider wiring.

## Site-wide super admin is an email list (issue #371)

**Status:** active  
**Evidence:** confirmed  
**Source:** existing `SuperAdmin:Emails` policy; issue #371 slice 3a  
**Revisit when:** super admin should be a database role instead of a config list

A site-wide super admin is an account whose email is in `SuperAdmin:Emails`. `SuperAdminHandler` compares that list to the email claim. The policy name is `SuperAdmin`. Paid-send approval, cap raises, freeze, and clearing a voter-list flag use that policy. Other authenticated users get 403.

`appsettings.json` lists `admin@tallyj.test` so local and test hosts have one super admin. Production and UAT set the real addresses outside the repo (user secrets or the host config file).

**Rejected alternative:** add a new `SuperAdmin` Identity role. The email list and handler already decide who can call `/api/superadmin/*`.

Paid-send caps, the kill switch, and voter-list flags are in `context/anti-abuse.md`.

## Local password minimum is 8 characters

**Status:** active  
**Evidence:** confirmed  
**Revisit when:** the minimum length changes again

New local passwords must be at least 8 characters, plus the existing lowercase, uppercase, digit, and special-character rules. Identity `RequiredLength` is 8. Signup and reset forms use the same check. Login compares the stored hash only, so an older shorter password still signs in and nobody is forced to reset. The reset page still does not list the rules before submit.

**Rejected alternative:** drop the character-class rules when lowering the length. Only the minimum changed.

**Rejected alternative:** reject sign-in until an existing password meets the new minimum. That would lock accounts that were valid when created.

## Local password reset uses Identity tokens and the public origin

**Status:** active  
**Evidence:** confirmed  
**Revisit when:** reset links should expire on a different clock than email confirmation, lost-authenticator recovery is added, or reset mail needs a shared store across hosts

Officer local accounts request a reset from the login page. `POST /api/auth/forgotPassword` answers with the same body for an unknown address, an OAuth-only account, and a local account. Only a local account that already has a password is emailed. The link is `ClientEnv:frontendUrl` plus `/reset-password`, with the Identity reset token in the query. That origin is the same resolver used for verification mail. The request host and any extra JSON field are not a base URL. The token is the ASP.NET Identity data-protection token from `PasswordResetTokenProvider` (one hour, separate from the one-day email-confirmation provider). `ResetPasswordAsync` consumes it. A second use, a bad token, and an expired token are the same invalid-link reply. The password rules and the 15-minute lockout are unchanged. Reset does not sign the user in, does not turn off an authenticator, and does not clear lockout. The password change and refresh-token revocation commit in one database transaction. If revocation does not commit, the password change rolls back and the reset link stays usable. Refresh checks revocation, not the security stamp, so a committed new password with the old refresh tokens still valid is not a successful reset. An access token already issued stays valid until it expires. Lost-authenticator recovery is not this flow.

`SignIn:Officers:Local` false hides the link and both routes return `auth.errors.signInMethodDisabled`. Voter sign-in flags are not involved. The reset message uses the request UI culture when that catalog has the leaf, then English, then a built-in English sentence, so a host without locale files still sends a link. The link is not taken from the catalog.

Mail is capped twice, both in memory, both before the action, both the same 3 per hour: per trusted-ingress IP, and per submitted address. The address is hashed before it is used as a key. One email field is read with the same case-insensitive name the model binder uses, wherever it sits among other fields. Two email fields in one body are rejected, so the cap cannot count one address while the handler mails another. An unknown address and a local account get the same 200, and the same 429 once that address or that IP is over the cap. `POST /api/auth/verifyEmail` is on the same IP table as other anonymous token checks (10 per minute). It does not send mail.

**Rejected alternative:** keep the random value in `PasswordResetToken` and mail that string. It was stored in plaintext, was not the Identity token (a new Identity token was minted only when the form was submitted), and the message had no link.

**Rejected alternative:** build the link from the Host header or a caller-supplied return URL. A self-hosted site behind a proxy, and a forged host, would mail a credential to the wrong origin. `ClientEnv:frontendUrl` is already required outside Development and Testing.

**Rejected alternative:** a per-address cap that counts only addresses which already have an account, or that returns a different body when the address is known. Rotating IPs could still fill one inbox, but a different status for known addresses would show which inboxes exist. The cap counts every submitted address the same way.

**Rejected alternative:** count the first `email` field and let model binding keep the last. `{"email":"decoy","Email":"target"}` would cap the decoy and mail the target.

**Rejected alternative:** report success when the password save commits and revocation throws. The reset link is already spent, and refresh still accepts the old token because it checks revocation and expiry, not the security stamp.

**Rejected alternative:** sign the user in after a successful reset, or turn off the authenticator so they are not stuck. Inbox access is not possession of the authenticator. Lost-authenticator recovery stays a separate slice.

## Teller APIs are election-scoped

**Status:** active  
**Evidence:** confirmed  
**Source:** launch review of teller controllers that used only `[Authorize]`; existing `DuplicateElection_WhenUserIsNotOwner_ReturnsForbidden` and `ResetElection_WhenUserIsNotOwner_ReturnsForbidden` (403); `ResultsControllerTests.CalculateTally_WithInvalidElectionGuid_ReturnsNotFound` (404 when the election row is absent)  
**Revisit when:** guest-teller permissions change, or a missing election on a route policy should be 403 instead of reaching the action

A signed-in principal is not enough. Teller and owner endpoints authorize the election the request touches.

- Route `electionGuid` / `guid` / `electionId` / `id` (when that value is the election) uses `ElectionAccess` or `FullTellerAccess`.
- A person, ballot, vote, location, or teller guid is resolved to its election first (`RequireElectionAccess`). Body `ElectionGuid` (create person, create ballot, dashboard more-info) is checked the same way.
- `ElectionAccess` allows a guest teller only for the election on the token, plus any `JoinElectionUsers` row, plus the `SuperAdmin:Emails` list and Identity role `Admin`.
- `FullTellerAccess` is Owner/Admin join, Identity Admin, or super admin. Guests are denied. Used for teller update/delete, people import, setup step 2, results writes, and dashboard listing/teller assignment.
- Operational reads and writes that the guest teller UI already performs stay on `ElectionAccess`. That includes people, ballots, votes, locations, result reads, reports, exports, and the teller name list plus create. `ActiveTellerSelector` lists and adds names from Front Desk and ballot entry, which guests are allowed to open. The tellers admin page (update and delete) stays `FullTellerAccess`. Guest paper-entry writes (create, update, delete, and reorder of ballots and votes, plus CDN ballot import) also require Processing Ballots; other stages are 403. See `context/election-state.md`.
- A vote's body `BallotGuid` must belong to the same election as the vote. `PersonGuid` is loaded only from that election. A mismatch returns 404 `{ error: "error.notFound" }` and does not copy the other person's `CombinedInfo` or move the vote. Reorder only updates votes already on the authorized ballot. Create-ballot already requires the location to be in the body election.
- Online-voter tokens (`voterType=online`) fail the default `[Authorize]` policy and every election policy. Online voting endpoints stay on `OnlineVoter`.
- Site-wide `GET /api/security-audit-logs` (no election) is super admin only (403). An `electionGuid` filter requires membership (policy `HeadTellerAccess`, handler `ElectionMemberAccessHandler`: any join, not a guest). A log row the caller cannot see returns the same not-found body as a missing id.
- An existing election the caller cannot access is 403 on route policies (same as duplicate/reset). Entity and body checks return 404 `{ error: "error.notFound" }` so the guid does not confirm that the row exists. A route policy still succeeds when the election row is absent, so the action can return 404 (or 400 when validation runs first).
- `RequireElectionAccessAttribute` implements `IOrderedFilter` at -2500. The MVC pipeline orders the attribute, not the filter instance created later, and that has to run before `ModelStateInvalidFilter` (-2000). Otherwise an invalid body returns 400 and confirms the caller reached the action.

The unused `Backend.Services.Auth` election-access handler was a second requirement type and was not registered. The live handlers are `Backend.Authorization` and share `IElectionAccessEvaluator`.

**Rejected alternative:** class-level `ElectionAccess` on People, Ballots, and Votes. The route key `guid` would be treated as an election guid, and a person or ballot guid that is not an election would pass the missing-election exception.

**Rejected alternative:** 404 for every election the caller cannot access, including route policies. Existing owner-only election actions already return 403 when the election exists.

**Rejected alternative:** `FullTellerAccess` on the whole teller controller. Guest ballot entry would get 403 on the name list and could not add a teller name.

**Rejected alternative:** allow `UpdateVote` to retarget `BallotGuid` and look up `PersonGuid` globally. That moves a vote onto another election and copies that person's combined info.

## Officer `/login?mode=voter` is the voter sign-in page

**Status:** active  
**Evidence:** confirmed  
**Source:** issue #463  
**Revisit when:** voter sign-in moves off `voter-auth`

The landing page and the voter shortcut already open `voter-auth`, which requests a real code. `/login?mode=voter` used to stay on the officer login page, show a one-time-code form, and toast that an email was sent without calling the server.

**Chosen:** the router sends that query to `voter-auth` before the officer page loads. The officer page does not request a voter code.

**Rejected alternative:** finish a second code form on the officer login page. Rejected — `voter-auth` already requests and checks the code. A second form is how the false "code sent" toast happened.
