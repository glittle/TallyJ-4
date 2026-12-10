import { describe, expect, it } from "vitest";
import {
  electionHidesOnlineVoting,
  electionHidesTellerOnline,
} from "../onlineVotingGate";

describe("electionHidesOnlineVoting", () => {
  it("hides when the host has loaded and does not support online voting", () => {
    expect(
      electionHidesOnlineVoting(true, false, { useOnlineVoting: true }),
    ).toBe(true);
  });

  it("keeps the current screens until the host answer has loaded", () => {
    expect(
      electionHidesOnlineVoting(false, false, { useOnlineVoting: true }),
    ).toBe(false);
  });

  it("hides when the election has online voting off", () => {
    expect(
      electionHidesOnlineVoting(true, true, { useOnlineVoting: false }),
    ).toBe(true);
  });

  it("hides a restricted election even when the switch is still on", () => {
    expect(
      electionHidesOnlineVoting(true, true, {
        useOnlineVoting: true,
        onlineVotingSuspended: true,
      }),
    ).toBe(true);
  });

  it("leaves an unknown election flag alone", () => {
    expect(electionHidesOnlineVoting(true, true, {})).toBe(false);
    expect(electionHidesOnlineVoting(true, true, null)).toBe(false);
  });
});

describe("electionHidesTellerOnline", () => {
  it("keeps the Online location when the election is restricted", () => {
    expect(
      electionHidesTellerOnline(
        true,
        true,
        { useOnlineVoting: true, onlineVotingSuspended: true },
        false,
      ),
    ).toBe(false);
  });

  it("keeps the Online location when online ballots were already cast", () => {
    expect(
      electionHidesTellerOnline(true, false, { useOnlineVoting: false }, true),
    ).toBe(false);
  });

  it("hides an empty Online location when the host is off", () => {
    expect(
      electionHidesTellerOnline(true, false, { useOnlineVoting: true }, false),
    ).toBe(true);
  });

  it("hides an empty Online location when the election never used online voting", () => {
    expect(
      electionHidesTellerOnline(true, true, { useOnlineVoting: false }, false),
    ).toBe(true);
  });
});
