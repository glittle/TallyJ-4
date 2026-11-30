import { describe, expect, it } from "vitest";
import {
  isOnlineVotingCurrentlyOpen,
  isOnlineVotingOn,
} from "../onlineVotingWindowOpen";

const now = Date.parse("2026-09-09T12:00:00.000Z");

describe("isOnlineVotingCurrentlyOpen", () => {
  it("is closed when online voting is not enabled", () => {
    expect(
      isOnlineVotingCurrentlyOpen(
        {
          useOnlineVoting: false,
          onlineWhenOpen: "2026-09-09T11:00:00.000Z",
          onlineWhenClose: "2026-09-09T13:00:00.000Z",
        },
        now,
      ),
    ).toBe(false);
  });

  it("treats a missing open time as closed", () => {
    expect(
      isOnlineVotingCurrentlyOpen(
        { useOnlineVoting: true, onlineWhenOpen: null, onlineWhenClose: null },
        now,
      ),
    ).toBe(false);
    expect(
      isOnlineVotingCurrentlyOpen(
        {
          useOnlineVoting: true,
          onlineWhenOpen: null,
          onlineWhenClose: "2026-09-09T13:00:00.000Z",
        },
        now,
      ),
    ).toBe(false);
  });

  it("is open when only the open time is set and has been reached", () => {
    expect(
      isOnlineVotingCurrentlyOpen(
        {
          useOnlineVoting: true,
          onlineWhenOpen: "2026-09-09T11:00:00.000Z",
          onlineWhenClose: null,
        },
        now,
      ),
    ).toBe(true);
  });

  it("is closed before the scheduled open", () => {
    expect(
      isOnlineVotingCurrentlyOpen(
        {
          useOnlineVoting: true,
          onlineWhenOpen: "2026-09-09T13:00:00.000Z",
          onlineWhenClose: "2026-09-09T14:00:00.000Z",
        },
        now,
      ),
    ).toBe(false);
  });

  it("is closed at or after the close time", () => {
    expect(
      isOnlineVotingCurrentlyOpen(
        {
          useOnlineVoting: true,
          onlineWhenOpen: "2026-09-09T11:00:00.000Z",
          onlineWhenClose: "2026-09-09T12:00:00.000Z",
        },
        now,
      ),
    ).toBe(false);
  });

  it("is open inside a scheduled window", () => {
    expect(
      isOnlineVotingCurrentlyOpen(
        {
          useOnlineVoting: true,
          onlineWhenOpen: "2026-09-09T11:00:00.000Z",
          onlineWhenClose: "2026-09-09T13:00:00.000Z",
        },
        now,
      ),
    ).toBe(true);
  });
});

describe("isOnlineVotingOn", () => {
  const now = Date.parse("2026-09-09T12:00:00.000Z");
  const openWindow = {
    useOnlineVoting: true,
    onlineWhenOpen: "2026-09-09T11:00:00.000Z",
    onlineWhenClose: "2026-09-09T13:00:00.000Z",
  };

  it("is the same window the monitor and the dashboard use", () => {
    expect(isOnlineVotingOn(openWindow, now)).toBe(
      isOnlineVotingCurrentlyOpen(openWindow, now),
    );
    expect(
      isOnlineVotingOn({ ...openWindow, useOnlineVoting: false }, now),
    ).toBe(false);
    // The open instant counts. The close instant does not.
    expect(
      isOnlineVotingOn(
        { ...openWindow, onlineWhenOpen: "2026-09-09T12:00:00.000Z" },
        now,
      ),
    ).toBe(true);
    expect(
      isOnlineVotingOn(
        { ...openWindow, onlineWhenClose: "2026-09-09T12:00:00.000Z" },
        now,
      ),
    ).toBe(false);
    expect(
      isOnlineVotingOn({ ...openWindow, onlineWhenClose: null }, now),
    ).toBe(true);
    expect(isOnlineVotingOn({ ...openWindow, onlineWhenOpen: null }, now)).toBe(
      false,
    );
  });
});
