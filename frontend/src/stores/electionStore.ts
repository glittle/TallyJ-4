import { isFullTeller, isGuestTeller } from "@/domain/guestTellerAccess";
import { defineStore } from "pinia";
import { computed, ref } from "vue";
import { electionService } from "../services/electionService";
import { signalrService } from "../services/signalrService";
import { useAuthStore } from "./authStore";

import type {
  CreateElectionDto,
  DuplicateElectionDto,
  ElectionDto,
  ElectionSummaryDto,
  UpdateElectionDto,
} from "../types";
import type {
  ElectionUpdateEvent,
  OnlineElectionUpdateEvent,
} from "../types/SignalREvents";
import { setComputerCode } from "../utils/computerCodeStorage";
import { extractApiErrorMessage } from "../utils/errorHandler";
import {
  getActiveElectionHubGuid,
  setActiveElectionHubGuid,
} from "../utils/activeElectionHubStorage";
import { STAGE_META, type ElectionStage } from "../domain/electionStages";
import { notifyElectionStageChanged } from "../utils/electionStageNotice";

/** How long to suppress remote stage toasts after a local setStage (covers SignalR racing HTTP). */
const LOCAL_STAGE_NOTIFY_SUPPRESS_MS = 5000;

export function sameElectionGuid(
  a?: string | null,
  b?: string | null,
): boolean {
  return !!a && !!b && a.toLowerCase() === b.toLowerCase();
}

function stageNotifyKey(electionGuid: string): string {
  return electionGuid.trim().toLowerCase();
}

function parseStage(value: unknown): ElectionStage | undefined {
  if (typeof value !== "string") {
    return undefined;
  }
  return Object.hasOwn(STAGE_META, value)
    ? (value as ElectionStage)
    : undefined;
}

/** Accept camelCase or PascalCase payloads from SignalR JSON. */
function parseElectionUpdatePayload(data: unknown): ElectionUpdateEvent | null {
  if (!data || typeof data !== "object") {
    return null;
  }
  const record = data as Record<string, unknown>;
  const electionGuid = String(
    record.electionGuid ?? record.ElectionGuid ?? "",
  ).trim();
  if (!electionGuid) {
    return null;
  }
  return {
    electionGuid,
    name:
      typeof record.name === "string"
        ? record.name
        : typeof record.Name === "string"
          ? record.Name
          : undefined,
    electionStage: parseStage(record.electionStage ?? record.ElectionStage),
    updatedAt: String(
      record.updatedAt ?? record.UpdatedAt ?? new Date().toISOString(),
    ),
  };
}

export const useElectionStore = defineStore("election", () => {
  const elections = ref<Array<ElectionDto | ElectionSummaryDto>>([]);
  const currentElection = ref<ElectionDto | null>(null);
  const loading = ref(false);
  const error = ref<string | null>(null);
  const signalrInitialized = ref(false);
  /** In-flight GET election, so a drawer open does not start a second paid-channel load. */
  const electionLoads = new Map<string, Promise<ElectionDto>>();
  /** electionGuid → suppress remote stage toast until this timestamp (ms). */
  const suppressRemoteStageNotifyUntil = new Map<string, number>();

  const activeElections = computed(() =>
    elections.value.filter((e) => e.electionStage !== "ProcessingBallots"),
  );

  const finalizedElections = computed(() =>
    elections.value.filter((e) => e.electionStage === "ProcessingBallots"),
  );

  const currentStage = computed<ElectionStage>(
    () => currentElection.value?.electionStage ?? "SettingUp",
  );

  async function fetchElections() {
    loading.value = true;
    error.value = null;
    try {
      elections.value = await electionService.getAll();
    } catch (e: any) {
      error.value = extractApiErrorMessage(e);
      throw e;
    } finally {
      loading.value = false;
    }
  }

  async function fetchElectionById(
    electionGuid: string,
    refreshPaidChannels = false,
  ) {
    if (!refreshPaidChannels) {
      const inFlight = electionLoads.get(electionGuid);
      if (inFlight) {
        return inFlight;
      }
    }

    const load = loadElectionById(electionGuid, refreshPaidChannels);
    electionLoads.set(electionGuid, load);
    try {
      return await load;
    } finally {
      if (electionLoads.get(electionGuid) === load) {
        electionLoads.delete(electionGuid);
      }
    }
  }

  async function loadElectionById(
    electionGuid: string,
    refreshPaidChannels = false,
  ) {
    loading.value = true;
    error.value = null;
    try {
      const election = refreshPaidChannels
        ? await electionService.getById(electionGuid, true)
        : await electionService.getById(electionGuid);
      currentElection.value = election;

      const index = elections.value.findIndex(
        (e) => e.electionGuid === electionGuid,
      );
      if (index !== -1) {
        elections.value[index] = election;
      } else {
        elections.value.push(election);
      }

      return election;
    } catch (e: any) {
      error.value = extractApiErrorMessage(e);
      // A failed load of a different election must not keep showing the
      // previous one (stale link, 403, or 404). Refreshing the election
      // already on screen leaves it in place.
      if (currentElection.value?.electionGuid !== electionGuid) {
        currentElection.value = null;
      }
      throw e;
    } finally {
      loading.value = false;
    }
  }

  async function duplicateElection(
    electionGuid: string,
    dto: DuplicateElectionDto = {},
  ) {
    loading.value = true;
    error.value = null;
    try {
      const { election, warning } = await electionService.duplicate(
        electionGuid,
        dto,
      );
      elections.value.push(election);
      return { election, warning };
    } catch (e: any) {
      error.value = extractApiErrorMessage(e);
      throw e;
    } finally {
      loading.value = false;
    }
  }

  async function resetElection(electionGuid: string) {
    loading.value = true;
    error.value = null;
    try {
      const election = await electionService.reset(electionGuid);

      const index = elections.value.findIndex(
        (e) => e.electionGuid === electionGuid,
      );
      if (index !== -1) {
        elections.value[index] = election;
      }

      if (currentElection.value?.electionGuid === electionGuid) {
        currentElection.value = election;
      }

      return election;
    } catch (e: any) {
      error.value = extractApiErrorMessage(e);
      throw e;
    } finally {
      loading.value = false;
    }
  }

  async function createElection(dto: CreateElectionDto) {
    loading.value = true;
    error.value = null;
    try {
      const election = await electionService.create(dto);
      elections.value.push(election);
      currentElection.value = election;
      return election;
    } catch (e: any) {
      error.value = extractApiErrorMessage(e);
      throw e;
    } finally {
      loading.value = false;
    }
  }

  async function updateElection(electionGuid: string, dto: UpdateElectionDto) {
    loading.value = true;
    error.value = null;
    try {
      const election = await electionService.update(electionGuid, dto);

      const index = elections.value.findIndex(
        (e) => e.electionGuid === electionGuid,
      );
      if (index !== -1) {
        elections.value[index] = election;
      }

      if (currentElection.value?.electionGuid === electionGuid) {
        currentElection.value = election;
      }

      return election;
    } catch (e: any) {
      error.value = extractApiErrorMessage(e);
      throw e;
    } finally {
      loading.value = false;
    }
  }

  async function updateOnlineVotingWindow(
    electionGuid: string,
    options: {
      onlineWhenOpen?: string | null;
      onlineWhenClose?: string | null;
      onlineCloseIsEstimate: boolean;
    },
  ) {
    loading.value = true;
    error.value = null;
    try {
      const election = await electionService.updateOnlineVotingWindow(
        electionGuid,
        options,
      );

      const index = elections.value.findIndex(
        (e) => e.electionGuid === electionGuid,
      );
      if (index !== -1) {
        elections.value[index] = election;
      }

      if (currentElection.value?.electionGuid === electionGuid) {
        currentElection.value = election;
      }

      return election;
    } catch (e: any) {
      error.value = extractApiErrorMessage(e);
      throw e;
    } finally {
      loading.value = false;
    }
  }

  async function deleteElection(electionGuid: string) {
    loading.value = true;
    error.value = null;
    try {
      await electionService.delete(electionGuid);

      elections.value = elections.value.filter(
        (e) => e.electionGuid !== electionGuid,
      );

      if (currentElection.value?.electionGuid === electionGuid) {
        currentElection.value = null;
      }
    } catch (e: any) {
      error.value = extractApiErrorMessage(e);
      throw e;
    } finally {
      loading.value = false;
    }
  }

  function setCurrentElection(election: ElectionDto | null) {
    currentElection.value = election;
  }

  function clearError() {
    error.value = null;
  }

  async function initializeSignalR() {
    if (signalrInitialized.value) {
      return;
    }

    try {
      // Main and Front Desk are independent sockets. Connecting one after
      // the other made the first election open wait for two handshakes.
      const [connection, frontDeskConnection] = await Promise.all([
        signalrService.connectToMainHub(),
        signalrService.connectToFrontDeskHub(),
      ]);

      connection.on("statusChanged", (data: unknown) => {
        const updateEvent = parseElectionUpdatePayload(data);
        if (updateEvent) {
          handleElectionUpdate(updateEvent);
        }
      });

      connection.on("electionClosed", () => {
        if (isGuestTeller()) {
          void handleGuestTellerClosedOut();
          return;
        }

        const electionGuid = currentElection.value?.electionGuid ?? "";
        const updateEvent: ElectionUpdateEvent = {
          electionGuid,
          updatedAt: new Date().toISOString(),
        };
        handleElectionUpdate(updateEvent);
      });

      frontDeskConnection.on("updateOnlineElection", (data: any) => {
        if (data && typeof data === "object") {
          const updateEvent: OnlineElectionUpdateEvent = {
            electionGuid: data.electionGuid || "",
            onlineWhenOpen: data.onlineWhenOpen ?? null,
            onlineWhenClose: data.onlineWhenClose ?? null,
            onlineCloseIsEstimate: data.onlineCloseIsEstimate,
            onlineSelectionProcess: data.onlineSelectionProcess ?? null,
          };
          handleOnlineElectionUpdate(updateEvent);
        }
      });

      // Session join also puts this connection in the FrontDesk group (online
      // window updates). Bulk people/ballot import then sends reloadPage to
      // that group. People, ballots, and Front Desk register the real refresh;
      // acknowledge here so Import / settings / monitor do not log
      // "No client method with the name 'reloadPage' found."
      frontDeskConnection.on("reloadPage", () => {});

      signalrInitialized.value = true;
    } catch (e) {
      console.error("Failed to initialize SignalR for election store:", e);
    }
  }

  function handleOnlineElectionUpdate(data: OnlineElectionUpdateEvent) {
    if (!data.electionGuid) {
      return;
    }

    const patch = {
      onlineWhenOpen: data.onlineWhenOpen ?? undefined,
      onlineWhenClose: data.onlineWhenClose ?? undefined,
      onlineCloseIsEstimate: data.onlineCloseIsEstimate,
      onlineSelectionProcess: data.onlineSelectionProcess ?? undefined,
    };

    if (currentElection.value?.electionGuid === data.electionGuid) {
      currentElection.value = {
        ...currentElection.value,
        ...patch,
      };
    }

    const index = elections.value.findIndex(
      (e) => e.electionGuid === data.electionGuid,
    );
    if (index !== -1) {
      elections.value[index] = {
        ...elections.value[index],
        ...patch,
      };
    }
  }

  async function handleGuestTellerClosedOut() {
    const authStore = useAuthStore();
    await authStore.logout("/teller-join?electionClosed=1");
  }

  function isRemoteStageNotifySuppressed(electionGuid: string): boolean {
    const key = stageNotifyKey(electionGuid);
    const until = suppressRemoteStageNotifyUntil.get(key);
    if (until === undefined) {
      return false;
    }
    if (Date.now() >= until) {
      suppressRemoteStageNotifyUntil.delete(key);
      return false;
    }
    return true;
  }

  function handleElectionUpdate(data: ElectionUpdateEvent) {
    const index = elections.value.findIndex((e) =>
      sameElectionGuid(e.electionGuid, data.electionGuid),
    );
    const listMatch = index !== -1 ? elections.value[index] : undefined;
    const currentMatch = sameElectionGuid(
      currentElection.value?.electionGuid,
      data.electionGuid,
    )
      ? currentElection.value
      : undefined;

    // Prefer list stage when both exist (they should match); fall back to current.
    const previousStage =
      listMatch?.electionStage ?? currentMatch?.electionStage;

    if (listMatch && index !== -1) {
      elections.value[index] = {
        ...listMatch,
        name: data.name ?? listMatch.name,
        electionStage: data.electionStage ?? listMatch.electionStage,
      } as ElectionDto;
    }

    if (currentMatch) {
      currentElection.value = {
        ...currentMatch,
        name: data.name ?? currentMatch.name,
        electionStage: data.electionStage ?? currentMatch.electionStage,
      } as ElectionDto;
    }

    const stageChanged =
      !!data.electionStage &&
      previousStage !== undefined &&
      data.electionStage !== previousStage;

    if (
      stageChanged &&
      data.electionStage &&
      !isRemoteStageNotifySuppressed(data.electionGuid)
    ) {
      notifyElectionStageChanged(data.electionGuid, data.electionStage);
    }
  }

  async function joinElection(electionGuid: string) {
    try {
      const assignedCode = await signalrService.joinElection(electionGuid);
      if (assignedCode) {
        setComputerCode(electionGuid, assignedCode);
      }
    } catch (e) {
      console.error("Failed to join election group:", e);
    }
  }

  async function leaveElection(electionGuid: string) {
    try {
      await signalrService.leaveElection(electionGuid);
    } catch (e) {
      console.error("Failed to leave election group:", e);
    }
  }

  /**
   * Known tellers on the elections dashboard: listen to statusChanged for all
   * managed elections (v3 MainHub JoinAll). No-op for guest tellers.
   */
  async function joinDashboardElections(electionGuids: string[]) {
    if (!isFullTeller()) {
      return;
    }

    try {
      await initializeSignalR();
      await signalrService.joinDashboardElections(electionGuids);
    } catch (e) {
      console.error("Failed to join dashboard election groups:", e);
    }
  }

  async function leaveDashboardElections() {
    try {
      await signalrService.leaveDashboardElections();
    } catch (e) {
      console.error("Failed to leave dashboard election groups:", e);
    }
  }

  async function setActiveElectionHub(electionGuid: string) {
    const previousGuid = getActiveElectionHubGuid();
    if (previousGuid && !sameElectionGuid(previousGuid, electionGuid)) {
      await leaveElection(previousGuid);
    }

    setActiveElectionHubGuid(electionGuid);
    await initializeSignalR();
    await joinElection(electionGuid);
  }

  async function ensureActiveElectionHubConnection() {
    const electionGuid = getActiveElectionHubGuid();
    if (!electionGuid) {
      return;
    }

    await initializeSignalR();
    await joinElection(electionGuid);
  }

  async function clearActiveElectionHubConnection() {
    const electionGuid = getActiveElectionHubGuid();
    if (!electionGuid) {
      return;
    }

    setActiveElectionHubGuid(null);
    await leaveElection(electionGuid);
  }

  async function setStage(
    electionGuid: string,
    stage: ElectionStage,
    confirmLeavingFinalized = false,
  ) {
    loading.value = true;
    error.value = null;
    // The operator already sees the stage control change. Suppress the
    // statusChanged echo, including when the hub guid casing differs.
    suppressRemoteStageNotifyUntil.set(
      stageNotifyKey(electionGuid),
      Date.now() + LOCAL_STAGE_NOTIFY_SUPPRESS_MS,
    );
    try {
      const election = await electionService.changeStage(
        electionGuid,
        stage,
        confirmLeavingFinalized,
      );

      const index = elections.value.findIndex(
        (e) => e.electionGuid === electionGuid,
      );
      if (index !== -1) {
        elections.value[index] = election;
      }

      if (currentElection.value?.electionGuid === electionGuid) {
        currentElection.value = election;
      }

      return election;
    } catch (e: any) {
      suppressRemoteStageNotifyUntil.delete(stageNotifyKey(electionGuid));
      error.value = extractApiErrorMessage(e);
      throw e;
    } finally {
      loading.value = false;
    }
  }

  async function unlockTellerLogin(electionGuid: string) {
    loading.value = true;
    error.value = null;
    try {
      const election = await electionService.unlockTellerLogin(electionGuid);

      const index = elections.value.findIndex(
        (e) => e.electionGuid === electionGuid,
      );
      if (index !== -1) {
        elections.value[index] = election;
      }

      if (currentElection.value?.electionGuid === electionGuid) {
        currentElection.value = election;
      }

      return election;
    } catch (e: any) {
      error.value = extractApiErrorMessage(e);
      throw e;
    } finally {
      loading.value = false;
    }
  }

  async function toggleTellerAccess(electionGuid: string, isOpen: boolean) {
    loading.value = true;
    error.value = null;
    try {
      const election = await electionService.toggleTellerAccess(
        electionGuid,
        isOpen,
      );

      const index = elections.value.findIndex(
        (e) => e.electionGuid === electionGuid,
      );
      if (index !== -1) {
        elections.value[index] = election;
      }

      if (currentElection.value?.electionGuid === electionGuid) {
        currentElection.value = election;
      }

      return election;
    } catch (e: any) {
      error.value = extractApiErrorMessage(e);
      throw e;
    } finally {
      loading.value = false;
    }
  }

  return {
    elections,
    currentElection,
    loading,
    error,
    activeElections,
    finalizedElections,
    currentStage,
    fetchElections,
    fetchElectionById,
    createElection,
    duplicateElection,
    resetElection,
    updateElection,
    updateOnlineVotingWindow,
    deleteElection,
    setCurrentElection,
    clearError,
    initializeSignalR,
    joinElection,
    leaveElection,
    joinDashboardElections,
    leaveDashboardElections,
    setActiveElectionHub,
    ensureActiveElectionHubConnection,
    clearActiveElectionHubConnection,
    setStage,
    toggleTellerAccess,
    unlockTellerLogin,
  };
});
