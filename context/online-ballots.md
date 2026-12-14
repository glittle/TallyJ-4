# Online Ballot Acceptance & Name Resolution

## Status: active

## Evidence: confirmed (issues #188 / #169 / #187 / #256; v3 BallotNormal Find flow)

Highest-risk functionality. Random name resolution and online acceptance introduce failure modes that did not exist (or were rare) in paper-only flows.

### Design posture

Treat online ballot paths with the same rigor as core analysis. Prefer explicit failure and recovery over silent best-effort behavior.

## Draft autosave vs Submitted

**Status:** active  
**Evidence:** confirmed (Glen, #303 UAT; voter ballot page)

While the voter fills names, the ballot page silently autosaves to `OnlineVotingInfo` as status **Draft** (payload in `ListPool`). Reload restores those votes. Draft is not Accept-all pending and does not inflate monitor Submitted counts. Clearing the last name overwrites a Draft. A non-draft submit that is short of Number to Elect is refused, so it no longer clears a Submitted ballot (see below). Empty `Votes` is still allowed on Draft validation for that overwrite. A first visit with no names still does not create a Draft. Monitor `TotalOnlineBallots` is Submitted + Processing + Processed — Draft is not in that total or in pending.

The explicit **Submit Ballot** action writes the same payload as **Submitted**. Accept-all still takes only `Submitted` + `Processing`.

Once a row is **Submitted**, later autosaves (reload restore, notify toggle, or a debounced save after Submit) update the payload only. They do not demote Status back to Draft. Allowed writes are Draft→Draft, Draft→Submitted, Submitted→Submitted. The client sends `isDraft: false` after Submit so it agrees with the server; the server also refuses demotion if a stale Draft flag arrives. A non-draft write that is no longer exactly Number to Elect is refused, so a half-edited ballot does not replace the complete one until every slot is filled again.

**Rejected alternative:** autosave as `Submitted`. Incomplete ballots would appear in pending counts and could be Accept-all’d while the voter was still editing.

**Rejected alternative:** follow `IsDraft` even after Submit. That dropped a finished ballot out of Accept-all pending / monitor Submitted counts on silent autosave.

**Reason:** survive reload without treating an in-progress ballot as ready for tellers, and keep a submitted ballot pending until Accept-all.

A hard reload of `/vote` must not paint “Election not found” while the voter cookie is still being read, and must not wait on the SignalR connection before loading the ballot. The election id comes from the route when it is present. If the address has none, a kiosk session still carries it inside the voter id (`{letters}.{guid:N}`). Otherwise this tab’s last ballot is used only when that election is in the current voter’s available list; if it is not, the only open election is used. Logout removes the remembered id. The route is updated to match. The draft itself stays on the server either way. The ballot-page presence join is kept and finished before leave, and skipped if the page is already gone, so a slow hub does not leave a session counted.

**Rejected alternative:** require the election id only from the page URL. A reload that lands on `/vote` with the session still valid then has nowhere to read the election back from.

**Rejected alternative:** trust the remembered id without checking this voter’s elections, and leave it in the tab after logout. The next email or phone voter on a shared device would open the previous person’s election.

## Online submit requires exactly Number to Elect

**Status:** active  
**Evidence:** confirmed (issue #425; owner decision 2026-11-14)

An online ballot that is Submitted must contain exactly the election's Number to Elect distinct valid names. The voter page disables Submit until that count is met and shows `Choose {count} names ({chosen} chosen)`. The submit API returns 400 `voting.submit.exactCount` for fewer or more, including a direct call. Draft autosave is unchanged and may be short.

A valid name is a person in this election who can receive votes, counted once. The same display name does not count again. A typed name with no person id counts only when Name Selection is Random (`B`) or Both (`C`). List (`A`), and a missing code (the ballot page treats that as List), does not accept typed names: the help text already says voters cannot add names. A person id for someone who cannot receive votes does not count.

When online voting is on, Name Selection is List, and fewer people can receive votes than Number to Elect, the online voting settings tab warns the owner. Otherwise those voters could never submit. Random and Both can type a name, so that warning is not shown. A brand-new election has no people yet; the warning appears on the existing election's settings once that count is known.

Paper ballots entered by tellers, imported ballots, and the tally's Too Few spoiling are unchanged. A short paper ballot can still be recorded and spoiled as before.

**Rejected alternative:** warn on the ballot and still accept it (the original #425 report). After Accept-all the short ballot is spoiled as Too Few and the voter cannot fix it.

**Rejected alternative:** apply the same block to paper and imported ballots. Tellers still need to record a short paper ballot; the analyzer still marks it Too Few.

**Rejected alternative:** count any non-empty typed text in List mode. That would let a voter invent names on a list that was supposed to be complete, and tellers would have to match ballots List mode was chosen to avoid.

**Reason:** a short online ballot was accepted with no warning and later spoiled. The voter has to fill every slot before submit, and the API enforces the same rule.

## One online voting window

**Status:** active  
**Evidence:** confirmed (issue #453; Glen approved the proposed fix on 2026-11-15). Monitor and dashboard use this same window for "online voting is on": confirmed (issue #470, owner decision 2026-11-29)

Every voter path uses `OnlineVotingWindow`: Google, Facebook, Kakao, and Telegram sign-in, email and phone login-code request and verify, kiosk code verify, ballot submit, and the available-elections list. The monitor's `OnlineVotingEnabled`, the dashboard live-stats `onlineVotingActive`, and the election-list `IsOnlineVotingEnabled` use that same check for "online voting is on". The client helper `isOnlineVotingOn` is the same rule for the monitor page and the dashboard list. Online voting is on, the open time is set and has been reached, and the close time is unset or still ahead. The exact close instant is closed. An unset open time is not open. The setup flag alone is not on, and a stored open time alone is not on. Telegram sign-in applies that rule to the elections that list the Telegram id (email, phone, or kiosk code), not to whichever election happens to be open. Email and phone login-code requests drop flagged elections and elections with no approved owner or co-admin when one is rejected. Kiosk code verify uses the same open window and does not drop those elections.

**Rejected alternative:** keep three clocks. External sign-in required both ends and treated the close instant as still open. Login-code and kiosk required a set open time and treated a missing close as open. Submit and the available-elections list treated a missing open time as open. A voter could sign in on one path and be refused on submit, or keep submitting after the open time was cleared.

**Rejected alternative:** let the monitor treat a stored open time as on, and let the dashboard treat the setup flag as on. Those disagreed when the flag was on before the open time, after the close time, or while the flag was off.

## Accept-all of pending online ballots

**Status:** active  
**Evidence:** confirmed (issue #188, Glen; v3 `ElectionHelper.ProcessOnlineBallots`)

A voter submit stores a pending payload on `OnlineVotingInfo` (status `Submitted`). It does not create a regular `Ballot`. Submit (create or update a pending online ballot) is refused while the election is Finalized (`voting.submit.finalized`), even if the online window is still open. Window-based open/close still applies when the election is not Finalized.

Advancing **to** Finalized is refused while that same window is currently open (`elections.stageChangeError.onlineVotingStillOpen`). Close the window first; Finalize does not close it. The window is open only when online voting is on, the open time is set and has been reached, and the close time is unset or still ahead. The exact close instant is closed. An unset open time is not open.

> Superseded 2026-11-16: a null open and close used to count as open. See "One online voting window" above.

A logged-in teller may Accept-all current pending online ballots while the online voting window is still open, and may do so more than once. Each run only accepts rows that are `Submitted` or already `Processing` at that moment.

> Superseded 2026-11 for new submits: a voter can no longer save a short or empty non-draft ballot. See "Online submit requires exactly Number to Elect" above.

An empty Submitted row that is already stored stays `Submitted` — never demoted to Draft. It still counts as pending on the monitor. Accept-all does not claim that payload and does not set `Processed`: there are no votes to turn into an OL ballot, and finalizing would lock the voter out with nothing counted. That row is pending-but-skipped until names are written again. A leftover `Processing` claim with an empty payload is restored to `Submitted` instead of wiped.

Accept-all creates a regular ballot at the Online location (computer code `OL`) as if a teller had typed from paper, then wipes the online payload (`ListPool`, `PoolLocked`, `BallotGuid`) and sets status `Processed`. After that, the voter cannot change the vote. Acceptance is not reversible: we do not keep a link from the online row to the regular ballot.

v3 required the window to be closed before processing. That was rejected here so tellers can accept current pending ballots up to the last moment without shutting voters out.

A second overlapping Accept-all for the same election on one host is refused (process-wide election-scoped lock, HTTP 409). That lock is only a fast same-host gate. Two app servers can share one database, so uniqueness is in the row status, not in process memory.

Accept-all is two passes:

1. Load the expected `Submitted` (and already-`Processing`) row ids, then persist `Processing` with `UPDATE … SET Status = Processing WHERE Status = Submitted`. Another server can see that claim. `Processing` is a real stored status (varchar(10); the word fits). Empty Submitted rows (no votes, no legacy `BallotGuid`) are left out of this claim set.
2. For each expected id, open a transaction and process **only if the row is still `Processing`** (`UPDATE … SET Status = Processed WHERE Status = Processing`). 0 rows means the other server already took it. Ballot create and payload wipe share that transaction; a rollback restores `Processing` so a later run can retry. If the taken row has no votes and no legacy `BallotGuid`, Status is restored to `Submitted` (not Draft, not Processed).

Submit updates with `WHERE Status = Submitted AND BallotGuid IS NULL`, and rejects when `BallotGuid` is set or status is `Processing`/`Processed`, so it cannot revive a claimed row or mint a second ballot from a legacy submitted row.

In v3, a second call that started while the first was still creating ballots produced duplicates. The in-process lock serializes Accept-all on one host; the two-pass DB claim is what makes duplicates impossible across instances and vs Submit.

Rows that already have a `BallotGuid` from the older submit-creates-ballot path are marked `Processed` and unlinked without creating a second ballot. The voter cannot resubmit those rows (`BallotGuid` is not nulled).

**Rejected alternative:** keep creating the regular ballot on voter submit, and treat Accept-all as only a status flip. That would not match “create a new regular ballot and wipe the online content,” and a concurrent accept that also created ballots is the failure mode from #188.

**Rejected alternative:** treat the in-process lock plus a Status re-read as enough to prevent duplicates. Two Azure instances can both read `Submitted` under READ COMMITTED, and a Submit that loaded `Submitted` can overwrite `Processed` if it UPDATEs by primary key only.

**Rejected alternative:** jump `Submitted` → `Processed` in one transaction with no stored interim. That CAS is atomic, but while one server is still creating ballots the row still looks `Submitted` to everyone else until commit. A persisted `Processing` claim is visible to the other server for the whole run.

**Rejected alternative:** require the online window to be closed before Accept-all (v3). Tellers need to accept what is in hand without closing voting.

**Rejected alternative:** Accept-all an empty Submitted overwrite as `Processed` with no OL ballot (the path `Votes: []` opened). That locks the voter out (`CannotChangeOnlineVote`) with nothing counted if a teller Accept-alls while names are cleared mid-edit.

**Rejected alternative:** demote empty Submitted to Draft so Accept-all ignores it. Draft vs Submitted is never-demote; an emptied resubmit stays Submitted and pending-but-skipped.

**Reason:** pending votes stay changeable until a teller accepts them; accepted votes become ordinary ballots with no remaining online payload.

### Automated coverage for submit → Accept-all → counts

**Status:** active  
**Evidence:** confirmed (issue #169 remaining; HTTP integration in `OnlineVotingBallotFlowTests`)

Issue #169 is the test script for this process, not a second product build. Coverage is the HTTP integration path (voter submit → teller Accept-all → monitor/summary counts, ListPool wipe, OL regular ballot, tally) plus the existing Accept-all service tests and monitor Vitest counts. That HTTP test uses the shared SQLite `CustomWebApplicationFactory`, which is relational, so it exercises the `ExecuteUpdate` claim that in-memory unit tests skip.

**Rejected alternative:** Playwright browser E2E. Frontend tests stay Vitest + jsdom; the monitor already locks counts-only (no named pending/accepted list) and a reload after Accept-all.

**Rejected alternative:** run these automated tests against Azure SQL. Backend.Tests stay on the local SQLite factory. Live app runs use a local SQL Server database, migrations, and SeedOnStartup, not production Azure SQL.

**Reason:** lock the already-shipped Accept-all contract (including anonymity: counts only) without a browser driver and without a production database.

Two tellers at once (paper create + Accept-all + Front Desk) is issue #191, not a second Accept-all product. Coverage is SQLite multi-context in `Issue191ConcurrentTellerTests` (and a small HTTP two-client slice). Ordered Accept-all vs check-in stays #336; two Accept-alls stay `OnlineVotingServiceAcceptAllConcurrencyTests`. See [election-state.md](election-state.md).

## Pending vs accepted on the monitor (counts only)

**Status:** active  
**Evidence:** confirmed (issue #188 remaining slice; Glen, PR #296)

> Superseded 2026-09: a named pending/accepted row list (person + WhenStatus) was rejected — see below.

The monitor tells pending from accepted using `OnlineVotingInfo.Status` counts only:

- **Pending** = `Submitted` + `Processing` for people who have **no** Front Desk method other than Online (same set Accept-all will take).
- **Pending, voted another way** = leftover `Submitted`/`Processing` after a paper/mail/kiosk/imported check-in. Count only. Accept-all will not create a ballot.
- **Submitted** = still changeable.
- **Processing** = claimed by Accept-all; submit is already blocked.
- **Accepted** = `Processed`.

The same monitor page also shows **ballots by method** (In Person, Mailed, Dropped Off, Kiosk, Online) as people counts. Online includes Processed rows that have no other Front Desk method — v4 Accept-all does not set `VotingMethod`.

No person name, email, phone, kiosk, voter id, row id, or WhenStatus is returned or rendered for these rows. Front Desk / people roll may still show who voted; that is a different surface and is not paired with the OL ballots Accept-all creates.

**Rejected alternative:** list person names (or hide names in the UI while the API still sends them). Pairing a named pending/accepted list with the regular OL ballots created by Accept-all identifies how that person voted. Worst when n=1.

**Rejected alternative:** suppress names only when the pending or accepted count is under 10. Watching names (or named rows) move during Accept-all still matches a voter to the new OL ballot.

**Rejected alternative:** keep anonymous per-row Status/WhenStatus lists. A timestamped or shrinking row list can be watched the same way during Accept-all.

**Rejected alternative:** treat the accepted side as a join to the regular `Ballot`. Acceptance is not reversible and must not reconnect the online row to the counted ballot.

**Reason:** tellers need pending vs accepted (and Submitted vs Processing) across multiple Accept-all runs while the window stays open, without a secret-ballot leak.

## Mixed methods: do not accept a second ballot

**Status:** active  
**Evidence:** inferred (issue #194; Accept-all still creates an OL ballot unless skipped; Front Desk check-in used to ignore online status)

If a voter submits online and then votes another way, the Front Desk method wins for that person: the pending Draft/Submitted row is withdrawn on check-in. Accept-all also skips (and removes) leftover Submitted/Processing rows when the person already has P/M/D/C/I/K/1/2/3. Online submit is refused after those methods. Processed online still locks cannot-vote and refuses Front Desk check-in.

Kiosk on Front Desk is a recorded method (`K`), counted separately from Online. Kiosk *login* (kiosk code → online ballot) is still the online path until a teller records `K`.

**Rejected alternative:** treat `Person.HasOnlineBallot` or a Draft row as already voted. Rejected — Draft is restore-only; pending Submitted is still changeable; the accepted signal is Processed or a Front Desk method.

**Rejected alternative:** set `VotingMethod=O` on Accept-all. Rejected — existing recon/people docs treat Processed without a method as the online record; changing Accept-all would relitigate #188.

**Reason:** real elections mix methods; the counted ballot must be one path per person.

## Monitor: 5-minute close countdown

**Status:** active  
**Evidence:** confirmed (issue #184 remaining slice; v3 `Monitor.cshtml` / `closeOnline`)

The Monitor Progress Online Voting panel leads with **Open** / **Closing soon** / **Closed**, a relative close line, and a `m:ss` clock in the last five minutes. Full tellers can **Schedule close in 5 minutes** (firm — `OnlineCloseIsEstimate = false`), **Close now** (one second ago, estimate unchanged), or **Open for 5 minutes** when already closed (estimate unchanged). Those buttons call the existing online-window API; they do not invent a second close path.

v3 used “Expected to close” when the close was an estimate and “Will close” when firm. The last-five-minute highlight is `minutes <= 5` (same as v3 `onlineSoon`).

**Rejected alternative:** put the 5-minute / close-now buttons only on the header Online Voting drawer. Rejected — v3 tellers used them on Monitor Progress; the header already has the date pickers.

**Rejected alternative:** implement named “active voters building a ballot” in the same slice. Rejected — Draft is restore-only and is not Accept-all pending; a named list next to pending/accepted OL counts would reopen the secret-ballot pairing #188 closed. Anonymous ballot-page sessions are the later #184 item (see below).

**Reason:** tellers need a visible, testable 5-minute close on the monitor without pairing voters to ballots.

These shortcuts stay on the production monitor. They are not a development-only control.

**Rejected alternative:** hide Schedule close in 5 minutes, Close now, and Open for 5 minutes outside Development. Rejected — Glen, issue #442, 2026-11-15.

## Monitor: connected online voters (sessions, not names)

**Status:** active  
**Evidence:** confirmed (issue #184 remaining slice; Draft autosave exists for restore only; v3 `AllVotersHub` docs in `docs/Hubs-in-v3.md` have no connection-count API and no named composing list)

v3 Monitor (this repo’s hub docs) pushed online window changes via FrontDeskHub. It did not document a named “who is building a ballot” list, and v3 `AllVotersHub` was a global notify group with no membership-count API.

v4 Draft is silent autosave only (not Accept-all pending). The monitor still does not list who is composing. “Building a ballot” is not shown as names.

The monitor count strip includes **Ballot-page sessions**: an anonymous count of AllVotersHub connections that called `JoinElection` for this election (the voter ballot page). One person with two tabs counts as two. The API and UI return that integer only — no person name, email, phone, kiosk, voter id, row id, or WhenStatus. `IOnlineVoterPresenceService` stores connection id → election GUID only.

The count is same-host in-memory. Two app servers do not share it. While the monitor tab is visible it re-fetches every 30s, and again when the tab becomes visible, so a new session number shows up without Refresh. A submitted ballot does not wait for that timer: after commit the server sends FrontDesk `onlineBallotsChanged` (election id only) and the monitor re-fetches. Draft autosave does not send it. Draft is not in the monitor totals, and autosave would be noisy.

`VoterPersonalHub` cannot do this safely: its group is `Voter{voterId}` (identifying) and the voter JWT has no election claim.

**Rejected alternative:** a named list of voters on the ballot page. Pairing that list with pending/accepted OL / Accept-all identifies how that person voted.

**Rejected alternative:** put the site-wide `AllVoters` connection count on a per-election monitor. A voter on another election’s list would inflate this election. Misleading.

**Rejected alternative:** use Draft (or a composing heartbeat) as a named “building a ballot” list. Draft exists for reload restore; putting those names next to pending/accepted OL counts would reopen the secret-ballot pairing #188 closed. Not needed for “is anyone currently on this election’s ballot page?”

**Rejected alternative:** count unique voter ids (hashed) instead of sessions. Rejected for this slice — the product ask is sessions, and storing voter ids next to an election (even hashed) is extra identity surface for no teller gain.

**Reason:** tellers need a live anonymous signal that this election’s voting UI is in use, without a secret-ballot leak and without calling it “building a ballot.”

## Monitor Online Voting layout (status, then action, then counts)

**Status:** active  
**Evidence:** confirmed (issue #345; monitor UAT screenshot of stacked boxes)  
**Source:** issue #345

The Online Voting block used a header Accept-all, a bordered descriptions row (total / pending / accepted / “enabled”), a separate colored **Closing** box that repeated “Online voting is Open/Closed”, then two more bordered tables (sessions; pending vs accepted) and two anonymity notes. Head tellers could not see window state and the next action at a glance.

The panel is now one card:

1. **Status row** — Open / Closing soon / Closed, the close line, last-five-minute clock, and the existing window buttons.
2. **Count strip** — Pending, Still changeable, Processing, Accepted, Ballot-page sessions, and Pending-voted-another-way. Online ballots is under that strip; see the next section. No second descriptions table.
3. **One counts-only note** and the Accept-all history.

Setup **enabled** is not the operational status. It is shown only when online voting is disabled. Accept-all stays in the header as **Accept pending**; the confirm dialog still uses the longer irreversible wording.

**Rejected alternative:** keep the bordered `el-descriptions` blocks and only tighten copy. The competing boxes were the scan problem.

**Rejected alternative:** drop Accept-all history, sessions, voted-another-way, or total from the monitor. Those are live capabilities, not dead UI.

**Rejected alternative:** change the monitor API so the UI can invent a single “next action” field. Layout was enough; the payload already has window times and the counts.

**Rejected alternative:** restyle the whole Election Monitor page in the same pass. Out of scope for #345.

**Reason:** during an election the teller needs window state and the pending/accept action first; counts and history are secondary and should not each get their own boxed section.

## Online ballots total can sit outside the three statuses

**Status:** active  
**Evidence:** inferred (count rules in `TallyService.Monitor.cs`; seeded rows use `Used` and `Sent`; critique #442 screenshot of 1 against six zeros)

`TotalOnlineBallots`, Still changeable, Processing, and Accepted all use the live set: rows whose person has not recorded a Front Desk method other than Online. Accepted is `Processed` on that set. A `Processed` row for someone who later voted another way is in neither the total nor Accepted. A stored status that is none of `Submitted`, `Processing`, or `Processed` (seeded `Used` / `Sent` are one case) is in the total and in none of the three, so the note is not cancelled by that other Processed row. Ballot-page sessions are connections, not rows in that total. The method breakdown still sees every Processed person, so a later Front Desk method stays on its own method count.

The total sits under the count strip. When it is higher than those three figures, the panel says how many ballots are only in the total. Close now is the danger button. Schedule close in 5 minutes and Open for 5 minutes stay, and the window is still the same online-window API.

**Rejected alternative:** recode `Used` / `Sent` into one of the three statuses, or change the total so it always equals those three. That would hide a real stored row, or change the monitor numbers, to make the strip add up.

**Rejected alternative:** leave Accepted counting every Processed row, including people who later voted another way. That subtraction can hide a Used or Sent row (1 Used and 1 Processed-voted-another-way is 1 − 0 − 0 − 1).

**Rejected alternative:** leave Online ballots as a seventh equal figure in the strip. That is the quick-read disagreement the critique names.

**Reason:** a teller should see why 1 online ballot can sit next to zeros in the status counts, without a new count or a second close path.

## Accept-all audit record

**Status:** active  
**Evidence:** confirmed (issue #188 remaining slice; `SecurityAuditLogs` replaced `Logs` / C_Log in `20260713054353_MergeLogsIntoSecurityAuditLogs`)

Each successful Accept-all persists one operational `SecurityAuditLog` row: who accepted (logged-in teller `UserId`, plus `DisplayName` when the account has one), when, and pending / accepted counts before and after that run. A teller may Accept-all more than once; each run is its own row. Failed runs and overlapping 409 refusals do not write a success audit.

Tellers see those rows on the monitor page (same place as Accept-all). They also appear on the existing Audit Logs page because that page reads `SecurityAuditLogs`.

`OnlineVotingInfo.HistoryStatus` is not this record. Accept-all still appends a per-voter `Processed|{timestamp}` there. That string has no teller identity and no before/after counts.

The generic `AuditMiddleware` POST path log is skipped for Accept-all so a second, count-less “success” row is not stored next to the real one.

The audit stores teller user id and optional display name only. It does not store voter email, phone, kiosk code, or voter id (CodeQL `cs/exposure-of-sensitive-information` on #294). Teller email is also left off the row.

**Rejected alternative:** treat `HistoryStatus` as the teller-run audit. It is per voter and cannot answer who accepted or the run counts.

**Rejected alternative:** add a new Accept-all audit table. `SecurityAuditLogs` with `OperationalActivity` is already the election activity log that replaced C_Log.

**Reason:** issue #188 asked for a durable who/when/counts record in the existing TallyJ log, visible to tellers, without a parallel system and without voter contact details.

## Teller resolution of free-text names

**Status:** active  
**Evidence:** confirmed (issue #256, v3 `BallotNormal.cshtml.js` `findWithRawVotePart`; Glen on issue #187)

In TallyJ, **random name** means a vote on an **online ballot** (selection process random / both) where the voter typed a name. It is not paper teller entry and not a general people-search feature. After Accept-all, those lines become regular votes; tellers resolve the typed name on that ballot — they do not get a new empty line. Import mismatches reuse the same `OnlineVoteRaw` payload; that is not a paper random-name flow.

- Persist free-text as v3-compatible `OnlineRawVote` JSON (`First` / `Last` / `OtherInfo`) on `Vote.OnlineVoteRaw`. Legacy plain strings are still parsed.
- Unresolved votes stay `VoteStatus.Raw`; the ballot is `BallotStatus.Raw` until every line has a person or a spoil reason.
- Matching a name **updates that vote** and keeps `OnlineVoteRaw` so the voter-entered text is never discarded (issue #187).
- **Find** copies first + last into search. Each extra click drops the last letter of both names (same as v3). The teller then picks a search hit for the current line and the next unresolved line is selected.
- The open-ballot list marks unresolved `OnlineVoteRaw` (`isUnresolvedRawVote`: truthy raw, no person, no spoil). That includes online typed names and CDN/import mismatches. v3 used a saturated peach (`#f1b787` / `rawDonefalse`) so unfinished lines jumped out next to matched green. v4 uses a warning-tinted row, left stripe, and **Find** — no text chip. A matched line keeps the original text above the person name. The **raw** line uses `--el-color-warning-dark`; the matched person name stays the normal vote-name color. Paper votes without `onlineVoteRaw` are not marked.
- Row fills mix the warning/success token onto `--el-bg-color` so they stay pale on white and dark on navy. Text on those rows is `--color-text-primary`. EP `*-light-9` stays mint/peach in dark while inherited text goes near-white (Glen UAT).

**Rejected alternative:** keep treating free-text as a display-only string and let tellers add new votes underneath. That dropped the v3 process, hid the original names (and treated `Raw` as spoiled in the UI), and could duplicate lines instead of resolving the submitted vote.

**Rejected alternative:** treat any vote without a person — including paper empty slots — as needing resolution. That would invent a paper random-name flow.

**Rejected alternative:** key the mark off `OnlineVoteRaw` alone. Matching keeps the original text, so resolved lines would stay highlighted.

**Rejected alternative:** keep the pale `warning-light-8` / `*-light-9` fills (with or without a **Needs matching** chip). The chip was redundant with Find + the warning row. Those EP light tints stay pale in dark theme, so `--el-text-color-*` (near-white) failed contrast.

**Reason:** tellers already know this workflow from v3; shortening is how they widen a misspelled search without retyping. They must also see which raw lines are still unmatched.

## Teller-created ballots stay off the Online location

**Status:** active  
**Evidence:** confirmed (issue #287; maintainer)

The reserved location is only for voter-initiated ballots (computer code `OL`). Identify it by `LocationTypeCode` / `LocationType.Online`, never by the display name. Names are user-facing and translated; the English word “Online” is not a stable key.

A teller starting a paper ballot must store it at the location currently selected in that browser. If that selection has type Online, starting is blocked.

Create used to ignore the requested location and take `Locations.FirstOrDefault` for the election, so new teller ballots could land on the reserved location.

Older submit code (and the locations form) could store a row *named* “Online” with a null type. `LocationTypeEnum` treats a missing code as Manual, so that row is a normal paper location as far as create-ballot is concerned.

**Rejected alternative:** allow tellers to create ballots at the Online-typed location (the original #287 wording). Mixing teller-entered paper ballots into the voter-submitted set hides which ballots came from voters.

**Rejected alternative:** treat a location named “Online” as reserved. The product is multilingual; English names cannot be used as identifiers.

**Reason:** the browser location is the teller's workstation context; the Online *type* is not a paper station.

The typed Online location is added when setup enables online voting, and removed if online voting is turned off and that location has no ballots (or computers). Voter submit still ensures the row exists if setup enabled voting but the location is missing.

**Rejected alternative:** create the location only on the first voter ballot. Tellers would not see it in the location list until a vote arrived, and disabling unused online voting would leave an empty reserved location behind.

## Reserved location display (Online and Imported)

**Status:** active  
**Evidence:** confirmed (issue #287; Glen, 4 Sep 2026; Imported parity, Glen, #303 UAT)

Online and Imported are both reserved `LocationType` rows. Identity is the type code, never the stored name. Display uses the current-language label (`locations.typeOnline` / `locations.typeImported` via `formatLocationLabel` / `LocationDisplayHelper`). The stored `Name` is a fallback for reports and logs, not what tellers edit.

On the Locations page each reserved row is a single i18n tag (no text+badge duplicate), contact shows `-`, and the row is highlighted by type. A paper location whose name happens to be “Online” or “Imported” is not that row.

Editing a reserved row may change sort order only. Name is read-only (the i18n label). Contact, latitude, and longitude are not offered. The API ignores those fields on a reserved-type update and refuses delete. Teller create never assigns Online or Imported; `OnlineLocationHelper` creates Online, and CDN ballot import creates Imported.

Teller-started paper ballots are blocked at both reserved locations (FE start checks + `BallotService.CreateBallotAsync`). Online remains voter-initiated (`OL`); Imported remains import-initiated (`IM`).

**Rejected alternative:** treat a location named “Online” / “Imported” as reserved, or POST the translated label as the stored name. Names are user-facing and translated; writing the current language back would change the stored fallback and still would not identify the row.

**Rejected alternative:** give Imported a weaker Locations UX than Online (editable name/contact while Online is locked). Both are system-managed stations; tellers should not dress them up as paper locations.

Ballot entry panels and the votes dialog load locations when the ballot’s `locationGuid` is not already in the location store, so `formatLocationLabel` can use type. If that fetch fails, the stored `locationName` remains the display fallback.

The ballots report projects location name + type with `AsNoTracking` instead of materializing the full ballot/location/vote/person graph, then formats reserved types the same way. That keeps the report label correct without tracking entities for a read-only export.

**Rejected alternative:** rely only on `ballot.locationName` in the UI, or keep `Include` graphs for the report. The stored name is the English (or setup-time) fallback and can disagree with the teller’s language; the Include path also tracked entities the report never updates.

**Reason:** tellers need to see which rows are system stations, in their language, without being able to rename them or start paper ballots there.

## Online and imported ballot codes

**Status:** active  
**Evidence:** confirmed (issue #256 follow-up; v3 used `OL` / `IM`)

Online ballots use reserved computer code `OL` and a per-location sequence (`OL1`, `OL2`, …). Imported ballots use `IM`. Tellers see **Online 3** / **Imported 3**, not `OL3` or `WW0`.

`WW` was a leftover stand-in for “online” and every new ballot was stored as number `0`, so they all displayed as `WW0`. Existing `WW` / `0` online ballots are renumbered when the election’s ballots are loaded or another online ballot is submitted.

**Rejected alternative:** treat `WW` as a normal workstation code and keep `WW03`. That collides with teller computers (`A`–`ZZ`) and hides that these ballots did not come from a paper station.

Tellers do not delete votes, delete the ballot, or drag-reorder names on online/imported ballots. Those lines arrived as a submitted set; the work is to match names, not edit the set.

A missing name or spoiled vote (U01 / U02) is applied **to the selected line**. **Set as spoiled vote or new name** stays hidden until the teller is finding a name for that line (Find / Change), then appears above **Start another ballot**. The drawer shows the voter-entered name and, for a new person, prefills first and last from that text. A small **Swap** on the person form (ballot drawer and People Management) reverses first and last when the split guessed the order wrong. Eligibility starts empty and must be chosen — a write-in is not assumed eligible. Search matches work the same way: they replace the selected vote instead of appending a new one.

**Rejected alternative:** keep the paper flow (always show the button and add a new line). That would grow a submitted set instead of resolving the line the voter already sent.

## Name selection process codes

**Status:** active  
**Evidence:** confirmed (voter ballot page, seed data, `OnlineElectionInfoDto`)

v4 stores `OnlineSelectionProcess` as `A` (list), `B` (random / free text), or `C` (both). v3 stored `L` / `R` / `B` for the same three modes.

**Rejected alternative:** keep v3's `L`/`R`/`B` letters. Existing v4 elections, seeders, and the voter UI already use `A`/`B`/`C`.

## When online voting is offered

**Status:** active  
**Evidence:** confirmed (issue #419, Glen 2026-12-10; existing restriction rows from #371 slice 3)

One host answer and one election answer. `SignInCapabilitySet.OnlineVotingSupported` is true when any voter login in the existing sign-in capabilities is on. The frontend reads that boolean. It does not OR the method list itself. A failed capabilities fetch is tried once more in that call. If both fail, the gate stays unloaded so the next navigation tries again, and voter routes stay reachable until a successful answer says the host is off. `Election.UseOnlineVoting` is the setup switch, shown only when the host supports online voting. New online voting is hidden when the host is off, the switch is off, or `ElectionDto.OnlineVotingSuspended` is true.

`OnlineVotingSuspended` is the existing bit. A flagged voter-list upload, `SendsFrozen` on the election or an owner, or an owner restriction (no approved owner, and one owner explicitly restricted) sets it. A send cap does not. Setup keeps the switch visible and shows a short neutral note. The switch cannot be turned on while the bit is set. A super admin clears it on the existing review screens.

Routes refuse as well as the UI. Voter routes use `voting.auth.methodDisabled` when the host is off. Teller routes use `elections.onlineVotingUnavailable` or `elections.onlineVotingDisabled`. A restriction still uses `elections.onlineVotingSuspended` or the owner-restricted phrase. Logout stays available.

**Rejected alternative:** a new server configuration key for “online voting”. The voter sign-in methods already say whether a voter can sign in.

**Rejected alternative:** hide the setup switch with no explanation when the election is restricted. The owner needs to see that a site administrator has to clear it.

**Rejected alternative:** treat a send cap as the restriction. Email and Google login still work when only the cap is hit.

## Hiding online voting does not trap data

**Status:** active  
**Evidence:** confirmed (review of the host gate: the gate stops new online voting; ballots, reports, and an open window that are already there stay usable; Glen 2026-12-14: kiosk stays available on a restricted election)

The gate refuses a new online ballot and refuses turning the online switch on. A setup save that leaves an already-open window as it is still succeeds (`OnlineVotingWindow.OpensOrExtends`). Turning kiosk on may also turn `UseOnlineVoting` on, and that save is allowed while the election is restricted. A restricted election that lists kiosk may also open or extend the window, from setup and from the header chip, because kiosk sign-in needs an open window. A restricted election that does not list kiosk is still refused. The window update itself gates only when the requested times are an open window (`IsCurrentlyOpen`), so closing or clearing is allowed even when the host is off. A window whose open time is still in the future is not refused here. Voter sign-in still checks the host and the restriction when that time arrives. A kiosk code for this election does not: sign-in and submit succeed on a restricted election while the window is open. A kiosk session minted for another election does not skip the restriction. Email, phone, and external sign-in stay refused. The monitor can show that scheduled window. The ballot entry picker does not offer Online as a new location when online voting is hidden. The ballot view filter and the locations list keep an Online location that already has ballots, so a teller can still find ballots Accept-all created. The monitor online counts and panel, and Accept-all, stay available. Front Desk, Monitor, and People keep the kiosk control when kiosk is on, and keep SMS, WhatsApp, and Monitor's Open-for-5 and schedule-close hidden while the election is restricted. The header chip can open or extend the window when the election lists kiosk and the host offers a voter login. Turning the online switch on stays blocked except when turning kiosk on sets it. Turning kiosk on and minting a new kiosk code stay blocked only while the host offers no voter login.

Pending online ballots (`Submitted` or `Processing`) stay acceptable. Accept-all and its summary still run when any are waiting, including on a flagged, frozen, or owner-restricted election and when the host does not offer online voting. An empty run that is blocked only by an owner restriction uses `elections.ownerRestricted.onlineBlocked`. A flag or freeze still uses the suspended phrase. A finalized election is still reported as finalized before that. An empty summary stays hidden.

An open window on a hidden or restricted election still has a close control. Finalize does not close the window, so hiding the close control would leave no way to reach Finalized.

Reports omit "Ballots (Online Only)", "Voted Online", the online rows and columns, and the reconciliation pending-online line only when online voting is hidden and there is no online data. A downloaded CSV does the same for an empty online count. Recorded method labels stay "Online" or "Kiosk". Online is not offered as a new choice.

A JSON or v3 package that had online voting on is imported with `UseOnlineVoting` false when this host does not offer it. The import log records that the switch was turned off. Window dates on the package are left as imported. The note is skipped when the package already had the switch off.

The create-election restriction check includes the owner freeze (`SendsFrozen`) as well as `blocksSends`.

**Rejected alternative:** hide every online surface, including Accept-all and the close control, whenever the gate is on. That traps submitted ballots and an open window, because Finalize still refuses while the window is open.

**Rejected alternative:** close the window automatically when the election becomes hidden. Finalize already does not close the window; the teller closes it.

## Related

- Ballot validation
- Election state management
