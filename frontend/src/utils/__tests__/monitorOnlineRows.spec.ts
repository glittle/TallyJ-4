import { describe, expect, it } from "vitest";
import { primeOnlineVotingGateForTests } from "@/composables/useOnlineVotingGate";
import { electionHidesOnlineVoting } from "../onlineVotingGate";
import { isEmptyOnlineMonitorRow } from "../monitorOnlineRows";

describe("isEmptyOnlineMonitorRow when the host does not support online voting", () => {
  it("drops an empty Online or OL row and keeps one that has ballots", () => {
    primeOnlineVotingGateForTests({ loaded: true, supported: false });
    const hideOnline = electionHidesOnlineVoting(true, false, {
      useOnlineVoting: true,
    });

    expect(
      isEmptyOnlineMonitorRow({
        hideOnline,
        computerCode: "OL",
        ballotCount: 0,
        onlineLabel: "Online",
      }),
    ).toBe(true);
    expect(
      isEmptyOnlineMonitorRow({
        hideOnline,
        name: "Online",
        ballotCount: 0,
        voteCount: 0,
        onlineLabel: "Online",
      }),
    ).toBe(true);
    expect(
      isEmptyOnlineMonitorRow({
        hideOnline,
        computerCode: "OL",
        ballotCount: 2,
        onlineLabel: "Online",
      }),
    ).toBe(false);
    expect(
      isEmptyOnlineMonitorRow({
        hideOnline,
        name: "Hall",
        ballotCount: 0,
        onlineLabel: "Online",
      }),
    ).toBe(false);
  });
});
