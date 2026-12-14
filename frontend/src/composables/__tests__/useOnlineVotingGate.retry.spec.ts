import { authService } from "@/services/authService";
import { beforeEach, describe, expect, it, vi } from "vitest";
import {
  resetOnlineVotingGateForTests,
  useOnlineVotingGate,
} from "../useOnlineVotingGate";

describe("useOnlineVotingGate when the capabilities fetch fails", () => {
  beforeEach(() => {
    resetOnlineVotingGateForTests();
    vi.restoreAllMocks();
  });

  it("retries once and stays unloaded so the next call tries again", async () => {
    resetOnlineVotingGateForTests();
    const fetchCapabilities = vi
      .spyOn(authService, "getSignInCapabilities")
      .mockRejectedValue(new Error("down"));

    const gate = useOnlineVotingGate();
    await gate.ensureLoaded();

    expect(fetchCapabilities).toHaveBeenCalledTimes(2);
    expect(gate.capabilitiesLoaded.value).toBe(false);
    expect(gate.serverSupportsOnlineVoting.value).toBe(false);
    expect(gate.hidesOnlineVoting({ useOnlineVoting: true })).toBe(false);

    await gate.ensureLoaded();
    expect(fetchCapabilities).toHaveBeenCalledTimes(4);
  });

  it("uses the second answer when the first fetch fails", async () => {
    resetOnlineVotingGateForTests();
    const fetchCapabilities = vi
      .spyOn(authService, "getSignInCapabilities")
      .mockRejectedValueOnce(new Error("down"))
      .mockResolvedValueOnce({
        onlineVotingSupported: true,
        officers: {
          local: true,
          google: false,
          facebook: false,
          kakao: false,
          telegram: false,
        },
        voters: {
          google: false,
          facebook: false,
          kakao: false,
          telegram: false,
          emailCode: true,
          phoneCode: false,
          sms: false,
          voice: false,
          whatsApp: false,
          directCode: false,
        },
      });

    const gate = useOnlineVotingGate();
    await gate.ensureLoaded();

    expect(fetchCapabilities).toHaveBeenCalledTimes(2);
    expect(gate.serverSupportsOnlineVoting.value).toBe(true);
    expect(gate.hidesOnlineVoting({ useOnlineVoting: true })).toBe(false);
  });
});
