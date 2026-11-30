import { beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("@/api/gen/configService/sdk.gen", async (importOriginal) => {
  const actual =
    await importOriginal<typeof import("@/api/gen/configService/sdk.gen")>();
  return {
    ...actual,
    getApiElectionsGetElections: vi.fn(),
  };
});

import { getApiElectionsGetElections } from "@/api/gen/configService/sdk.gen";
import { electionService } from "../electionService";

describe("electionService.getAll online voting", () => {
  beforeEach(() => {
    vi.mocked(getApiElectionsGetElections).mockReset();
  });

  it("marks the dashboard list on only when the shared window is open", async () => {
    vi.mocked(getApiElectionsGetElections).mockResolvedValue({
      data: {
        items: [
          {
            electionGuid: "open",
            name: "Open",
            useOnlineVoting: true,
            onlineWhenOpen: new Date("2026-09-09T11:00:00.000Z"),
            onlineWhenClose: new Date("2099-09-09T13:00:00.000Z"),
            isOnlineVotingEnabled: false,
          },
          {
            electionGuid: "flag-only",
            name: "Flag only",
            useOnlineVoting: true,
            onlineWhenOpen: null,
            onlineWhenClose: null,
            isOnlineVotingEnabled: true,
          },
          {
            electionGuid: "stored-open",
            name: "Stored open",
            useOnlineVoting: false,
            onlineWhenOpen: new Date("2026-09-09T11:00:00.000Z"),
            onlineWhenClose: new Date("2099-09-09T13:00:00.000Z"),
            isOnlineVotingEnabled: true,
          },
        ],
      },
    } as never);

    const elections = await electionService.getAll();

    expect(
      elections.map((e) => [e.electionGuid, e.isOnlineVotingEnabled]),
    ).toEqual([
      ["open", true],
      ["flag-only", false],
      ["stored-open", false],
    ]);
  });
});
