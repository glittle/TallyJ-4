<script setup lang="ts">
import { useNotifications } from "@/composables/useNotifications";
import { getActiveTellerPayload } from "@/utils/activeTellerStorage";
import type { BallotStartBlockReason } from "@/utils/ballotStartRequirements";
import { computed, onMounted, onUnmounted, ref, watch } from "vue";
import { useI18n } from "vue-i18n";
import InlineBallotEntry, {
  type VoteAddedOptions,
} from "./InlineBallotEntry.vue";
import { useBallotStore } from "../../stores/ballotStore";
import { useElectionStore } from "../../stores/electionStore";
import { usePeopleStore } from "../../stores/peopleStore";
import type { CreateVoteDto, VoteDto } from "../../types";
import { formatComputerCodeLabel } from "@/utils/ballotDisplayCode";
import { resolveUserFacingApiError } from "@/utils/errorHandler";
import { formatLocationLabelForGuid } from "@/utils/locationDisplay";
import { useLocationStore } from "../../stores/locationStore";

const emit = defineEmits<{
  "ballot-created": [ballotGuid: string];
  "ballot-deleted": [ballotGuid: string];
  "ballot-start-blocked": [reason: BallotStartBlockReason];
}>();

const props = withDefaults(
  defineProps<{
    electionGuid: string;
    ballotGuid: string;
    showMetadata?: boolean;
    manageBallotSignalR?: boolean;
    managePeopleSignalR?: boolean;
    hasKeyboardTeller?: boolean;
  }>(),
  {
    showMetadata: true,
    manageBallotSignalR: true,
    managePeopleSignalR: true,
    hasKeyboardTeller: true,
  },
);

const { t } = useI18n();
const ballotStore = useBallotStore();
const electionStore = useElectionStore();
const peopleStore = usePeopleStore();
const locationStore = useLocationStore();
const { showSuccessMessage, showErrorMessage, showInfoMessage } =
  useNotifications();

const panelLoading = ref(false);
const voteResyncKey = ref(0);
const ballot = computed(() => ballotStore.currentBallot);
const election = computed(() => electionStore.currentElection);
const ballotLocationLabel = computed(() =>
  formatLocationLabelForGuid(
    t,
    locationStore.locations,
    ballot.value?.locationGuid,
    ballot.value?.locationName,
  ),
);

function hasCachedPanelData(): boolean {
  return (
    ballotStore.currentBallot?.ballotGuid === props.ballotGuid &&
    electionStore.currentElection?.electionGuid === props.electionGuid
  );
}

async function ensureBallotLocationLoaded(locationGuid: string | undefined) {
  if (
    !locationGuid ||
    locationStore.locations.some((item) => item.locationGuid === locationGuid)
  ) {
    return;
  }

  try {
    await locationStore.fetchLocations(props.electionGuid);
  } catch {
    // Keep ballot.locationName as the display fallback.
  }
}

function storedTeller(value?: string | null): string {
  return value?.trim() ?? "";
}

/** Create already stored these names. Skip the extra updateBallot round trip. */
function tellersAlreadyMatch(ballot: {
  teller1?: string | null;
  teller2?: string | null;
}): boolean {
  const payload = getActiveTellerPayload();
  return (
    storedTeller(ballot.teller1) === storedTeller(payload.teller1) &&
    storedTeller(ballot.teller2) === storedTeller(payload.teller2)
  );
}

function sameGuid(a?: string | null, b?: string | null): boolean {
  return !!a && !!b && a.toLowerCase() === b.toLowerCase();
}

async function loadBallotData() {
  const showLoading = !hasCachedPanelData();
  if (showLoading) {
    panelLoading.value = true;
  }
  try {
    const tasks: Promise<unknown>[] = [];
    if (!sameGuid(ballotStore.currentBallot?.ballotGuid, props.ballotGuid)) {
      tasks.push(ballotStore.fetchBallotById(props.ballotGuid));
    }
    if (
      !sameGuid(electionStore.currentElection?.electionGuid, props.electionGuid)
    ) {
      tasks.push(electionStore.fetchElectionById(props.electionGuid));
    }
    if (tasks.length > 0) {
      await Promise.all(tasks);
    }

    const loadedBallot = ballotStore.currentBallot;
    await ensureBallotLocationLoaded(loadedBallot?.locationGuid);
    if (loadedBallot && !tellersAlreadyMatch(loadedBallot)) {
      await ballotStore.updateBallot(props.ballotGuid, {
        ...getActiveTellerPayload(),
        statusCode: loadedBallot.statusCode,
      });
    }
  } catch (_error) {
    showErrorMessage(t("ballots.loadError"));
  } finally {
    panelLoading.value = false;
  }
}

let unsubscribePersonUpdated: (() => void) | undefined;
let panelDisposed = false;

function subscribeToPersonUpdates() {
  unsubscribePersonUpdated = peopleStore.onPersonUpdated((data) => {
    if (data.firstName || data.lastName) {
      const fullName = [data.firstName, data.lastName]
        .filter(Boolean)
        .join(" ");
      showInfoMessage(t("ballots.personUpdated", { name: fullName }));
    }
  });
}

onMounted(() => {
  // The ballot createBallot already returned is shown from the store.
  // Hub joins stay off that path: a slow JoinElection must not hold the drawer.
  void loadBallotData();
  if (props.managePeopleSignalR) {
    void (async () => {
      await peopleStore.initializeSignalR();
      await peopleStore.joinElection(props.electionGuid);
      if (!panelDisposed) {
        subscribeToPersonUpdates();
      }
    })();
  } else {
    // The ballots page already joined FrontDesk. Subscribe for name toasts
    // without joining again or leaving that group when the drawer closes.
    void peopleStore.initializeSignalR().then(() => {
      if (!panelDisposed) {
        subscribeToPersonUpdates();
      }
    });
  }
  if (props.manageBallotSignalR) {
    void (async () => {
      await ballotStore.initializeSignalR();
      await ballotStore.joinElection(props.electionGuid);
    })();
  }
});

onUnmounted(async () => {
  panelDisposed = true;
  unsubscribePersonUpdated?.();
  unsubscribePersonUpdated = undefined;

  try {
    const leaveTasks = [];
    if (props.manageBallotSignalR) {
      leaveTasks.push(ballotStore.leaveElection(props.electionGuid));
    }
    if (props.managePeopleSignalR) {
      leaveTasks.push(peopleStore.leaveElection(props.electionGuid));
    }
    await Promise.all(leaveTasks);
  } catch (error) {
    console.error("Failed to leave election group for ballot entry:", error);
  }
});

watch(
  () => props.ballotGuid,
  async (newGuid, oldGuid) => {
    if (newGuid && newGuid !== oldGuid) {
      await loadBallotData();
    }
  },
);

/**
 * A person vote sends the person and no reason code. The server sets
 * Spoiled from that person's eligibility. A person-less vote sends the
 * reason code and no person.
 */
function toCreateVoteDto(vote: VoteDto): CreateVoteDto {
  return {
    ballotGuid: vote.ballotGuid,
    positionOnBallot: vote.positionOnBallot,
    personGuid: vote.personGuid || undefined,
    ineligibleReasonCode: vote.personGuid
      ? undefined
      : vote.ineligibleReasonCode,
  };
}

async function handleVoteAdded(vote: VoteDto, _options?: VoteAddedOptions) {
  try {
    await ballotStore.createVote(toCreateVoteDto(vote));
  } catch (error: any) {
    voteResyncKey.value++;
    showErrorMessage(
      resolveUserFacingApiError(error, t("ballots.voteAddedError")),
    );
  }
}

async function handleVoteUpdated(vote: VoteDto) {
  try {
    await ballotStore.updateVote(vote.rowId, toCreateVoteDto(vote));
  } catch (error: any) {
    voteResyncKey.value++;
    showErrorMessage(
      resolveUserFacingApiError(error, t("ballots.voteSaveError")),
    );
  }
}

async function handleVoteRemoved(positionOnBallot: number) {
  try {
    await ballotStore.deleteVote(props.ballotGuid, positionOnBallot);
    voteResyncKey.value++;
    showSuccessMessage(t("ballots.voteRemovedSuccess"));
  } catch (error: any) {
    voteResyncKey.value++;
    showErrorMessage(
      resolveUserFacingApiError(error, t("ballots.voteRemovedError")),
    );
  }
}

async function handleVotesReordered(voteRowIds: number[]) {
  try {
    await ballotStore.reorderVotes({
      ballotGuid: props.ballotGuid,
      voteRowIds,
    });
    showSuccessMessage(t("ballots.votesReorderedSuccess"));
  } catch (error: any) {
    voteResyncKey.value++;
    showErrorMessage(
      resolveUserFacingApiError(error, t("ballots.votesReorderedError")),
    );
  }
}
</script>

<template>
  <div class="ballot-entry-panel">
    <div v-if="panelLoading" class="loading-container">
      <el-skeleton :rows="5" animated />
    </div>

    <div v-else-if="ballot && election">
      <div v-if="showMetadata" class="ballot-info">
        <el-descriptions :column="2" border>
          <el-descriptions-item :label="$t('ballots.location')">
            {{ ballotLocationLabel }}
          </el-descriptions-item>
          <el-descriptions-item :label="$t('ballots.computer')">
            {{ formatComputerCodeLabel($t, ballot.computerCode) }}
          </el-descriptions-item>
        </el-descriptions>
      </div>

      <div class="votes-section">
        <InlineBallotEntry
          :election-guid="electionGuid"
          :ballot="ballot"
          :required-votes="election.numberToElect || 9"
          :resync-key="voteResyncKey"
          :has-keyboard-teller="hasKeyboardTeller"
          @vote-added="handleVoteAdded"
          @vote-updated="handleVoteUpdated"
          @vote-removed="handleVoteRemoved"
          @votes-reordered="handleVotesReordered"
          @ballot-created="emit('ballot-created', $event)"
          @ballot-deleted="emit('ballot-deleted', $event)"
          @ballot-start-blocked="emit('ballot-start-blocked', $event)"
        />
      </div>
    </div>
  </div>
</template>

<style lang="less">
.ballot-entry-panel {
  .ballot-info {
    margin-bottom: 24px;
  }

  .votes-section {
    margin-top: 8px;
  }

  .loading-container {
    padding: 24px;
  }
}
</style>
