import { authService } from "@/services/authService";
import {
  electionHidesOnlineVoting,
  electionHidesTellerOnline,
  electionOnlineVotingRestricted,
  type OnlineVotingElectionState,
} from "@/utils/onlineVotingGate";
import { computed, ref } from "vue";

const loaded = ref(false);
const supported = ref(false);
let pending: Promise<void> | null = null;

export function resetOnlineVotingGateForTests(): void {
  loaded.value = false;
  supported.value = false;
  pending = null;
}

/** Tests that are not about this gate start with the host supporting it. */
export function primeOnlineVotingGateForTests(options: {
  loaded: boolean;
  supported: boolean;
}): void {
  loaded.value = options.loaded;
  supported.value = options.supported;
  pending = null;
}

function loadCapabilities() {
  return authService.getSignInCapabilities();
}

export function useOnlineVotingGate() {
  async function ensureLoaded(): Promise<void> {
    if (loaded.value) {
      return;
    }
    if (!pending) {
      pending = loadCapabilities()
        .catch(() => loadCapabilities())
        .then((caps) => {
          supported.value = caps.onlineVotingSupported === true;
          loaded.value = true;
        })
        .catch(() => {
          // Leave loaded false so the next navigation tries again. A failed
          // answer is not "this host does not offer online voting".
          supported.value = false;
          loaded.value = false;
        })
        .finally(() => {
          pending = null;
        });
    }
    await pending;
  }

  function hidesOnlineVoting(
    election: OnlineVotingElectionState | null | undefined,
  ): boolean {
    return electionHidesOnlineVoting(loaded.value, supported.value, election);
  }

  function hidesTellerOnline(
    election: OnlineVotingElectionState | null | undefined,
    hasOnlineData = false,
  ): boolean {
    return electionHidesTellerOnline(
      loaded.value,
      supported.value,
      election,
      hasOnlineData,
    );
  }

  return {
    capabilitiesLoaded: computed(() => loaded.value),
    serverSupportsOnlineVoting: computed(() => supported.value),
    ensureLoaded,
    hidesOnlineVoting,
    hidesTellerOnline,
    electionShowsOnlineVoting: (
      election: OnlineVotingElectionState | null | undefined,
    ) => !hidesOnlineVoting(election),
    electionOnlineVotingRestricted,
  };
}
