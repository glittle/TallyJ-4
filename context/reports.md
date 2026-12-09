# Teller reports

## VotersByArea 18+ / 18–21 use V01, not AgeGroup

**Status:** active  
**Evidence:** inferred (issue #185 names the columns; AgeGroup was removed — see [people.md](people.md))  
**Source:** issue #185 remaining checklist; TallyJ-3.0 `Site/Reports/VotersByArea.cshtml`  
**Revisit when:** a demographic age field is restored separately from eligibility

v3’s **Eligible and Voted by Area** table labeled the CanVote total **Adults**. It never had 18+ / 18–21 headers. AgeGroup (`A`/`Y`) is gone in v4. The only stored signal for “youth who can vote” is eligibility **V01** (“Youth aged 18/19/20”).

**Chosen:** keep the existing `VotersByArea` report. **18+** is every `CanVote` person (same population as v3 Adults / `TotalEligible`). **18–21** is the V01 subset. **Imported** stays a method column, shown when the election lists imported (`I` / `IM`) or any row has imported votes (`ShowImported`).

**Rejected alternative:** restore AgeGroup for these columns. Rejected — [people.md](people.md) already dropped that field; V01 and X05 are different rows.

**Rejected alternative:** treat 18+ as 21+ only (`CanReceiveVotes`). Rejected — the name would not match “18+”, and v3 Adults included V01 youth.

**Rejected alternative:** invent golden v3 totals for the report. Rejected — #168 comparison is parked; there are no known-good v3 packages here.

## One-click download is the existing report list as CSV zip

**Status:** active  
**Evidence:** inferred (issue #185 “if missing”; v3 Reports page is print + per-report CSV only)  
**Source:** issue #185; TallyJ-3.0 `Site/Views/After/Reports.cshtml`  
**Revisit when:** tellers need a single PDF of every report

v3 had no “download all”. v4 already had print and a separate advanced export (`ReportExportService`) that is not this teller family.

**Chosen:** `GET /api/Reports/{guid}/DownloadAll` returns a zip of one CSV per `GetAvailableReports` code. Same names and payloads as the on-screen reports, including Custom1/2/3 columns when those method names are set (same `v-if` rule as the Vue tables).

**Rejected alternative:** a new report family or the advanced PDF/Excel export. Rejected — #185 asked to test download-all if missing, not invent another catalog.

## Vote counts show `/ tie-break` only when a count was entered

**Status:** active  
**Evidence:** inferred (follows #198 unset vs explicit 0; #322 persist/analyze already shipped)  
**Source:** issue #198; [election-analysis.md](election-analysis.md)

Main and Votes-by-* reports used to append `" / " + TieBreakCount` whenever `TieBreakRequired` was true. After required ties stopped filling 0, unset became a dangling slash (C#) or the literal `"null"` (Vue). Download-all CSV already used empty for null and `"0"` for 0.

**Chosen:** format the suffix whenever a count is present, including explicit 0 and after the tie is resolved. Unset omits the suffix. `HasTies` on the main report and `HasUnresolvedTie` on Votes-by-* are any tie group whose saved counts do not yet decide the needed positions, not only the elected/extra slice and not whether the display string contains `/`. A stored `TieBreakRequired` bit left true after those counts were saved does not keep the banner. On-screen reports and the download-all CSV say "Tie-break Required" only while the group is still unresolved.

**Rejected alternative:** keep string-concatenating the nullable count. Rejected — it hid the unset vs 0 distinction that #198 asked for.

## Front Desk / ballots / analysis share one voted rule

**Status:** active  
**Evidence:** inferred (issue #185 “verify counts match”; Accept-all does not set `VotingMethod` or `RegistrationTime`)  
**Source:** issue #185; [ballot-validation.md](ballot-validation.md); [online-ballots.md](online-ballots.md)

Analysis `NumVoters`, VotersByArea `Voted`, and count reconciliation already use `VotingMethodCodes.HasVotedForCounts` (method **or** Processed online). Front Desk stats and `IsCheckedIn` used `RegistrationTime` only, so accepted online voters disappeared from the Front Desk total.

**Chosen:** Front Desk checked-in / registered uses the same `HasVotedForCounts` rule. Pending Submitted is not checked in.

**Rejected alternative:** set `RegistrationTime` / `VotingMethod=O` on Accept-all so the old Front Desk query would match. Rejected — online stays voter-initiated; Processed is the accepted record.

## Ballots received on the Main report include spoiled ballots

**Status:** active  
**Evidence:** confirmed (v3 `Main.cshtml` and `ResultSummary.NumBallotsWithManual`; issue #427)  
**Source:** TallyJ-3.0 `Site/Reports/Main.cshtml`; issue #427  
**Revisit when:** the Main report stops warning when Voted and ballots received differ

Voted on the Main report is `NumVoters`. The warning row "Ballots received ≠ Voted" shows `BallotsReceived + SpoiledBallots` when that total differs. Too Few ballots are spoiled and still received. Showing only Ok ballots made a reconciled election look short by those ballots.

The presentation screen uses that same received total for its ballot count. v3 Presenter's "Number who Voted" is `ResultSummary.NumBallotsWithManual` (valid + spoiled). The vote figure on that screen stays the awarded votes.

Monitor "Ballots entered" for a location is every ballot at that location, the same count v3 `BallotHelper.BallotCount` uses and the same count the computer row uses. Vote lines on that row stay the lines typed, including lines on a non-Ok ballot.

**Rejected alternative:** show the numeric difference on the warning row. Rejected — v3 shows the ballot total there.

**Rejected alternative:** count only Ok ballots as entered on the monitor. Rejected — a Too Few ballot was still entered, and the location row then disagreed with the computer row while still adding that ballot's lines into the vote total.

**Rejected alternative:** count only Ok ballots on the presentation screen. Rejected — a Too Few ballot was still received, and the screen then showed 1 ballot for an election that received 3.

## Voting Locations Ballots Entered matches the monitor

**Status:** active  
**Evidence:** confirmed (issue #512; `Location.BallotsCollected` is written on location create, import, and test reset only)  
**Source:** issue #512  
**Revisit when:** ballot create/delete starts maintaining `Location.BallotsCollected`, or the monitor stops counting non-Ok ballots

The Voting Locations page shows the same count as Election Monitor for that location: ballots whose `LocationGuid` is the location, every status. The locations list fills `LocationDto.BallotsCollected` on read with one grouped query for the page. The stored `Location.BallotsCollected` column is set to 0 on create, copied on import, and cleared on test reset. Ballot create and delete do not update it, so the list must not return that stored value.

The locations page loads that list when it opens. It does not subscribe to ballot SignalR. A reload or a return to the page reads the computed count. Ballots are hard-deleted, so the next read no longer includes them.

**Rejected alternative:** increment `BallotsCollected` when a ballot is created or deleted. Rejected — rows already in the database are stale, and a second write on every ballot is another place the locations page and the monitor can drift.

**Rejected alternative:** count only Ok ballots on the locations page. Rejected — the monitor counts Too Few and other non-Ok ballots, and the two screens would disagree again.

## Area turnout counts every received ballot

**Status:** active  
**Evidence:** confirmed (issue #470, owner decision 2026-11-29)

Demographic area turnout counts people who can vote in that area and have a received ballot. Received is the same rule as VotersByArea voted: a Front Desk method (in person, mailed, dropped off, and the other recorded methods) or a Processed online ballot. A person with both counts once. People with no area are omitted.

**Rejected alternative:** count `Person.HasOnlineBallot`. That ignored paper ballots and counted a Draft, which is not a received ballot. A Submitted online row that is not yet accepted is not received either.

## Presentation is a projector view

**Status:** active  
**Evidence:** confirmed (Glen, issue #442, 2026-11-15)  
**Revisit when:** tellers need to run the presentation from inside the election sidebar

The presentation page is for a projector in the room. It is full screen and does not include the teller sidebar, header chips, or other teller menus. It stays the authenticated in-app page. It is not an anonymous public results URL.

The presentation route hides the teller sidebar, header, test and owner banners, and the branch pill, and the page fills the screen. Escape leaves for that election's results. An Escape that is exiting browser fullscreen, including a second event from that same press, does not navigate. Banner colour for the server statuses `Final` and `In Progress` already shipped (#460). Before a result summary exists the screen says the tally has not been run instead of a zero ballot count.

**Rejected alternative:** keep the teller chrome so the operator can change pages without leaving presentation. Rejected — the audience is the room, and the menus compete with the result.

## Ballot-report counts follow the Oth tally, not Convention/NSA

**Status:** active  
**Evidence:** confirmed  
**Source:** issue #455  
**Revisit when:** Convention or NSA ballots stop being ordered by name, or election type Oth stops being the single-name tally

The ballots report used to expose one flag, `IsSingleNameElection`, set true for Convention (`Con`) and NSA. Those elections list many names, and the ballots and duplicate-ballot reports order vote lines by name when that is true. The single-name tally is election type `Oth`: each vote line carries `SingleNameElectionCount`. The count UI read the Convention/NSA flag, so Convention/NSA reports showed an empty count and `Oth` reports hid the count.

**Chosen:** `IsSingleNameTally` is true only for `Oth` and is what the ballots report uses to show the count. `IsConventionOrNsa` is the old flag renamed, and it still selects name order for Convention and NSA. Analysis already treats `Oth` as the single-name tally; that analyzer check is unchanged.

**Rejected alternative:** make `IsSingleNameElection` mean `Oth`. Rejected — that flag already selected Convention/NSA name order. Flipping it would show the counts and also sort those ballots by position.
