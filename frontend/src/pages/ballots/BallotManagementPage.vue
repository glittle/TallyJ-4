<script setup lang="ts">
import BallotViewFilterSelect from "@/components/ballots/BallotViewFilterSelect.vue";
import ActiveTellerSelector from "@/components/tellers/ActiveTellerSelector.vue";
import { useActiveTellers } from "@/composables/useActiveTellers";
import { useApiErrorHandler } from "@/composables/useApiErrorHandler";
import { useComputerCode } from "@/composables/useComputerCode";
import { useNotifications } from "@/composables/useNotifications";
import { useOnlineVotingGate } from "@/composables/useOnlineVotingGate";
import { useElectionStore } from "@/stores/electionStore";
import { useRequiredFieldFlash } from "@/composables/useRequiredFieldFlash";

import type { ComputerDto } from "@/types/Computer";
import { getActiveTellerPayload } from "@/utils/activeTellerStorage";
import {
  BALLOT_START_BLOCK_MESSAGE_KEY,
  getBallotStartBlockReason,
  isImportedLocationType,
  isOnlineLocationType,
  isReservedLocationType,
  locationTypeForGuid,
  type BallotStartBlockReason,
} from "@/utils/ballotStartRequirements";
import {
  formatLocationLabel,
  formatLocationLabelForGuid,
} from "@/utils/locationDisplay";
import {
  ballotGuidFromRouteParams,
  electionBallotsPath,
} from "@/utils/ballotRoutes";
import { formatBallotDisplayCode } from "@/utils/ballotDisplayCode";
import { resolveUserFacingApiError } from "@/utils/errorHandler";
import { getBallotStatusLabel } from "@/utils/ballotStatusLabel";
import type { BallotSummaryDto } from "@/utils/ballotSummary";
import {
  computerFilterValue,
  defaultBallotViewFilter,
  filterBallotsByView,
} from "@/utils/ballotViewFilter";
import { Location, Plus, Refresh } from "@element-plus/icons-vue";
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { useI18n } from "vue-i18n";
import { useRoute, useRouter } from "vue-router";
import BallotEntryPanel from "../../components/ballots/BallotEntryPanel.vue";
import { useBallotStore } from "../../stores/ballotStore";
import { useLocationStore } from "../../stores/locationStore";
import { usePeopleStore } from "../../stores/peopleStore";

const route = useRoute();
const router = useRouter();
const { t } = useI18n();
const ballotStore = useBallotStore();
const locationStore = useLocationStore();
const electionStore = useElectionStore();
const onlineVotingGate = useOnlineVotingGate();
const hideOnlineFromEntry = computed(() =>
  onlineVotingGate.hidesOnlineVoting(electionStore.currentElection),
);
function locationHasOnlineBallots(locationGuid: string): boolean {
  const location = locationStore.locations.find(
    (item) => item.locationGuid === locationGuid,
  );
  if ((location?.ballotsCollected ?? 0) > 0) {
    return true;
  }
  return ballotStore.ballots.some(
    (ballot) => ballot.locationGuid === locationGuid,
  );
}
/** Entry picker. Online is not a place a teller starts a new ballot. */
const selectableLocations = computed(() => {
  const locations = locationStore.sortedLocations;
  if (!hideOnlineFromEntry.value) {
    return locations;
  }
  return locations.filter(
    (location) => !isOnlineLocationType(location.locationType),
  );
});
/** View filter. Keep Online when ballots were already cast there. */
const viewFilterLocations = computed(() => {
  const locations = locationStore.sortedLocations;
  if (!hideOnlineFromEntry.value) {
    return locations;
  }
  return locations.filter(
    (location) =>
      !isOnlineLocationType(location.locationType) ||
      locationHasOnlineBallots(location.locationGuid),
  );
});
const peopleStore = usePeopleStore();
const { computerCode, refreshComputerCode } = useComputerCode();
const { showSuccessMessage, showErrorMessage } = useNotifications();
const { handleApiError } = useApiErrorHandler();
const electionGuid = computed(() => route.params.id as string);

const showDrawer = ref(false);
const drawerBallotGuid = ref<string | null>(null);
const isNewBallot = ref(false);
const creatingBallot = ref(false);
const listLoading = ref(false);
const refreshing = ref(false);
const { tellers: activeTellers, refreshActiveTellers } = useActiveTellers();
refreshActiveTellers();
const selectedViewFilter = ref(
  defaultBallotViewFilter("", locationStore.selectedLocationGuid),
);
const computersByLocation = ref<Record<string, ComputerDto[]>>({});

const { flashing: locationFlashing, flash: flashLocation } =
  useRequiredFieldFlash();
const { flashing: tellerFlashing, flash: flashTeller } =
  useRequiredFieldFlash();

/** Teller 1 must be non-blank. Teller 2 is not required to start a ballot. */
const hasKeyboardTeller = computed(() =>
  Boolean(activeTellers.value.teller1.trim()),
);

const selectedLocationType = computed(() =>
  locationTypeForGuid(
    locationStore.locations,
    locationStore.selectedLocationGuid,
  ),
);

const isReservedLocationSelected = computed(() =>
  isReservedLocationType(selectedLocationType.value),
);

const reservedLocationBlockMessage = computed(() => {
  if (isOnlineLocationType(selectedLocationType.value)) {
    return t(BALLOT_START_BLOCK_MESSAGE_KEY.onlineLocation);
  }
  if (isImportedLocationType(selectedLocationType.value)) {
    return t(BALLOT_START_BLOCK_MESSAGE_KEY.importedLocation);
  }
  return undefined;
});

/** Disabled for a reserved location, or until the keyboard teller is chosen. */
const addBallotDisabled = computed(
  () => isReservedLocationSelected.value || !hasKeyboardTeller.value,
);

const addBallotTitle = computed(() => {
  if (reservedLocationBlockMessage.value) {
    return reservedLocationBlockMessage.value;
  }
  if (!hasKeyboardTeller.value) {
    return t("ballots.keyboardTellerRequired");
  }
  return undefined;
});

const showKeyboardTellerHint = computed(
  () => !hasKeyboardTeller.value && !isReservedLocationSelected.value,
);

const showLocationColumn = computed(() => locationStore.locations.length > 1);

function ballotLocationLabel(ballot: {
  locationGuid: string;
  locationName: string;
}): string {
  return formatLocationLabelForGuid(
    t,
    locationStore.locations,
    ballot.locationGuid,
    ballot.locationName,
  );
}

const filteredBallots = computed(() =>
  filterBallotsByView(ballotStore.ballots, selectedViewFilter.value),
);

const drawerBallot = computed(() => {
  if (!drawerBallotGuid.value) {
    return null;
  }

  if (ballotStore.currentBallot?.ballotGuid === drawerBallotGuid.value) {
    return ballotStore.currentBallot;
  }

  return (
    ballotStore.ballots.find((b) => b.ballotGuid === drawerBallotGuid.value) ??
    null
  );
});

const drawerTitle = computed(() => {
  const ballot = drawerBallot.value;
  if (!ballot?.ballotCode) {
    return t("ballots.entryPage");
  }

  let statusLabel = getBallotStatusLabel(t, ballot.statusCode, {
    isNewSession: isNewBallot.value,
  });
  if (ballot.statusCode === "TooFew" || ballot.statusCode === "TooMany") {
    // The list shows the summary count. The open ballot prefers currentBallot,
    // whose voteCount is the loaded vote rows and can omit a name not in the list.
    const listed = ballotStore.ballots.find(
      (item) => item.ballotGuid === ballot.ballotGuid,
    );
    const voteCount = listed?.voteCount ?? ballot.voteCount;
    statusLabel = `${statusLabel} (${voteCount})`;
  }

  return t("ballots.entryDrawerTitle", {
    code: formatBallotDisplayCode(t, ballot),
    status: statusLabel,
  });
});

watch(computerCode, (code) => {
  selectedViewFilter.value = defaultBallotViewFilter(
    code,
    locationStore.selectedLocationGuid,
  );
});

/** Keep the open ballot bookmarkable and restorable on reload. */
function syncBallotRoute(ballotGuid: string | null) {
  const target = electionBallotsPath(electionGuid.value, ballotGuid);
  if (route.path === target) {
    return;
  }
  void router.replace(target);
}

/** Align list filter to the ballot's location + computer (e.g. bookmark restore). */
function applyViewFilterForBallot(ballotGuid: string) {
  const ballot =
    ballotStore.ballots.find((b) => b.ballotGuid === ballotGuid) ??
    (ballotStore.currentBallot?.ballotGuid === ballotGuid
      ? ballotStore.currentBallot
      : null);

  if (!ballot?.computerCode) {
    return;
  }

  selectedViewFilter.value = computerFilterValue(
    ballot.locationGuid ?? null,
    ballot.computerCode,
  );
}

function openBallotByGuid(
  ballotGuid: string,
  options?: { isNew?: boolean; alignViewFilter?: boolean },
) {
  if (!ballotGuid) {
    return;
  }
  isNewBallot.value = options?.isNew ?? false;
  drawerBallotGuid.value = ballotGuid;
  showDrawer.value = true;
  if (options?.alignViewFilter) {
    applyViewFilterForBallot(ballotGuid);
  }
  syncBallotRoute(ballotGuid);
}

function closeBallotDrawer() {
  isNewBallot.value = false;
  drawerBallotGuid.value = null;
  showDrawer.value = false;
  ballotStore.clearCurrentBallot();
  syncBallotRoute(null);
}

onMounted(async () => {
  void onlineVotingGate.ensureLoaded();
  refreshComputerCode();
  selectedViewFilter.value = defaultBallotViewFilter(
    computerCode.value,
    locationStore.selectedLocationGuid,
  );

  listLoading.value = true;
  try {
    // Search names and person-name events are needed when the drawer opens.
    // Start them with the list instead of after the teller clicks Add Ballot.
    void peopleStore.initializePeopleCache(electionGuid.value).catch(() => {
      // The drawer reports a cache failure if it is still empty when opened.
    });
    await ballotStore.initializeSignalR();
    // Bind person events on the Front Desk connection the ballot store just
    // opened. Starting this earlier races a second hub connection.
    void peopleStore.initializeSignalR();
    await Promise.all([
      locationStore.fetchLocations(electionGuid.value),
      ballotStore.fetchBallots(electionGuid.value),
      ballotStore.joinElection(electionGuid.value),
    ]);

    const ballotFromUrl = ballotGuidFromRouteParams(route.params);
    if (ballotFromUrl) {
      openBallotByGuid(ballotFromUrl, { alignViewFilter: true });
    }
  } catch (error) {
    showErrorMessage(resolveUserFacingApiError(error, t("ballots.loadError")));
  } finally {
    listLoading.value = false;
  }
});

onBeforeUnmount(async () => {
  try {
    await ballotStore.leaveElection(electionGuid.value);
  } catch (error) {
    console.error("Failed to leave election group for ballot updates:", error);
  }
});

watch(
  () => ballotGuidFromRouteParams(route.params),
  (ballotGuid) => {
    if (ballotGuid) {
      if (drawerBallotGuid.value !== ballotGuid || !showDrawer.value) {
        isNewBallot.value = false;
        drawerBallotGuid.value = ballotGuid;
        showDrawer.value = true;
        applyViewFilterForBallot(ballotGuid);
      }
      return;
    }

    if (showDrawer.value || drawerBallotGuid.value) {
      isNewBallot.value = false;
      drawerBallotGuid.value = null;
      showDrawer.value = false;
      ballotStore.clearCurrentBallot();
    }
  },
);

function openBallot(ballot: BallotSummaryDto) {
  if (!ballot?.ballotGuid) {
    return;
  }
  openBallotByGuid(ballot.ballotGuid);
}

function handleDrawerClosed() {
  // el-drawer emits `closed` *before* `update:modelValue=false` (use-dialog
  // afterLeave). Do not gate on showDrawer — it is still true at this point.
  isNewBallot.value = false;
  drawerBallotGuid.value = null;
  showDrawer.value = false;
  ballotStore.clearCurrentBallot();
  syncBallotRoute(null);
}

async function handleRefresh() {
  refreshing.value = true;
  try {
    await ballotStore.fetchBallots(electionGuid.value);
  } catch (error) {
    showErrorMessage(resolveUserFacingApiError(error, t("ballots.loadError")));
  } finally {
    refreshing.value = false;
  }
}

function handleBallotDeletedFromEntry() {
  closeBallotDrawer();
}

function handleBallotCreatedFromEntry(ballotGuid: string) {
  openBallotByGuid(ballotGuid, { isNew: true });
  selectedViewFilter.value = computerFilterValue(
    locationStore.selectedLocationGuid,
    computerCode.value,
  );
}

function flashStartBlockField(reason: BallotStartBlockReason) {
  if (
    reason === "location" ||
    reason === "onlineLocation" ||
    reason === "importedLocation"
  ) {
    void flashLocation();
  } else if (reason === "teller") {
    void flashTeller();
  }
}

function blockBallotStart(reason: BallotStartBlockReason) {
  showErrorMessage(t(BALLOT_START_BLOCK_MESSAGE_KEY[reason]));
  flashStartBlockField(reason);
}

async function handleAddBallot() {
  const reason = getBallotStartBlockReason({
    computerCode: computerCode.value,
    locationGuid: locationStore.selectedLocationGuid,
    locationType: selectedLocationType.value,
    teller1: activeTellers.value.teller1,
  });
  if (reason) {
    blockBallotStart(reason);
    return;
  }

  creatingBallot.value = true;
  try {
    const ballot = await ballotStore.createBallot({
      electionGuid: electionGuid.value,
      computerCode: computerCode.value,
      locationGuid: locationStore.selectedLocationGuid!,
      ...getActiveTellerPayload(),
    });
    showSuccessMessage(t("ballots.createSuccess"));
    openBallotByGuid(ballot.ballotGuid, { isNew: true });
    selectedViewFilter.value = computerFilterValue(
      locationStore.selectedLocationGuid,
      computerCode.value,
    );
  } catch (error) {
    handleApiError(error);
  } finally {
    creatingBallot.value = false;
  }
}

function getStatusType(status: string | undefined) {
  if (!status) {
    return "info";
  }
  switch (status.toLowerCase()) {
    case "ok":
      return "success";
    case "review":
      return "danger";
    case "duplicate":
      return "info";
    default:
      return "warning";
  }
}

function handleLocationChange(locationGuid: string | null) {
  locationStore.selectLocation(locationGuid);
  if (computerCode.value) {
    selectedViewFilter.value = defaultBallotViewFilter(
      computerCode.value,
      locationGuid,
    );
  }
  showSuccessMessage(t("locations.locationSelected"));
}
</script>

<template>
  <div class="enter-ballots-page">
    <el-card>
      <template #header>
        <div class="card-header">
          <div class="header-actions">
            <div class="add-ballot-control">
              <el-button
                type="primary"
                :loading="creatingBallot"
                :disabled="addBallotDisabled"
                :title="addBallotTitle"
                @click="handleAddBallot"
              >
                <el-icon>
                  <Plus />
                </el-icon>
                {{
                  creatingBallot
                    ? $t("ballots.creating")
                    : $t("ballots.addBallot")
                }}
              </el-button>
              <p v-if="showKeyboardTellerHint" class="add-ballot-hint">
                {{ $t("ballots.keyboardTellerRequired") }}
              </p>
            </div>
          </div>

          <ActiveTellerSelector
            :election-guid="electionGuid"
            class="header-tellers"
            :highlight-teller1="tellerFlashing"
          />

          <div
            v-if="locationStore.locations?.length > 0"
            class="location-selector"
          >
            <el-icon class="location-icon">
              <Location />
            </el-icon>
            <el-select
              :model-value="locationStore.selectedLocationGuid"
              :placeholder="$t('locations.selectLocation')"
              clearable
              :aria-label="$t('locations.currentLocation')"
              class="location-select"
              :class="{ 'required-field-flash': locationFlashing }"
              @update:model-value="handleLocationChange"
            >
              <el-option
                v-for="location in selectableLocations"
                :key="location.locationGuid"
                :label="formatLocationLabel($t, location)"
                :value="location.locationGuid"
              />
            </el-select>
          </div>
        </div>
      </template>

      <div v-if="listLoading" class="loading-container">
        <el-skeleton :rows="5" animated />
      </div>

      <div v-else class="ballot-list-section">
        <div class="ballot-list-toolbar">
          <BallotViewFilterSelect
            v-model="selectedViewFilter"
            :locations="viewFilterLocations"
            :ballots="ballotStore.ballots"
            :computers-by-location="computersByLocation"
            :ensure-computer-code="computerCode"
            :ensure-location-guid="locationStore.selectedLocationGuid"
          />

          <el-button
            text
            class="refresh-button"
            :loading="refreshing"
            :aria-label="$t('common.refresh')"
            @click="handleRefresh"
          >
            <el-icon>
              <Refresh />
            </el-icon>
          </el-button>
        </div>

        <el-table
          :data="filteredBallots"
          row-key="ballotGuid"
          class="ballot-list-table"
        >
          <el-table-column prop="ballotCode" :label="$t('ballots.code')">
            <template #default="scope">
              <el-button
                link
                type="primary"
                class="ballot-code-link"
                @click="openBallot(scope.row)"
              >
                {{ formatBallotDisplayCode($t, scope.row) }}
              </el-button>
            </template>
          </el-table-column>
          <el-table-column
            v-if="showLocationColumn"
            prop="locationName"
            :label="$t('ballots.location')"
            min-width="140"
          >
            <template #default="scope">
              {{ ballotLocationLabel(scope.row) }}
            </template>
          </el-table-column>
          <el-table-column prop="statusCode" :label="$t('ballots.status')">
            <template #default="scope">
              <el-tag :type="getStatusType(scope.row?.statusCode)">
                {{ getBallotStatusLabel($t, scope.row?.statusCode) || "-" }}
                <span
                  v-if="
                    scope.row?.statusCode === 'TooFew' ||
                    scope.row?.statusCode === 'TooMany'
                  "
                >
                  ({{ scope.row.voteCount }})</span
                >
              </el-tag>
            </template>
          </el-table-column>
        </el-table>
      </div>
    </el-card>

    <el-drawer
      v-model="showDrawer"
      :title="drawerTitle"
      direction="rtl"
      size="80%"
      :lock-scroll="false"
      modal-class="ballot-entry-drawer"
      @closed="handleDrawerClosed"
    >
      <BallotEntryPanel
        v-if="drawerBallotGuid"
        v-show="showDrawer"
        :key="drawerBallotGuid"
        :election-guid="electionGuid"
        :ballot-guid="drawerBallotGuid"
        :manage-ballot-signal-r="false"
        :manage-people-signal-r="false"
        :has-keyboard-teller="hasKeyboardTeller"
        @ballot-created="handleBallotCreatedFromEntry"
        @ballot-deleted="handleBallotDeletedFromEntry"
        @ballot-start-blocked="flashStartBlockField"
      />
    </el-drawer>
  </div>
</template>

<style lang="less">
.enter-ballots-page {
  max-width: 1400px;
  margin: 0 auto;
  .el-drawer__title {
    font-size: 18px;
    font-weight: bold;
  }
  .card-header {
    display: flex;
    justify-content: space-between;
    align-items: center;
  }

  .header-actions {
    display: flex;
    gap: 10px;
  }

  .add-ballot-control {
    display: flex;
    flex-direction: column;
    align-items: flex-start;
    gap: 4px;
    max-width: 16rem;
  }

  .add-ballot-hint {
    margin: 0;
    color: var(--el-text-color-secondary);
    font-size: var(--font-size-xs);
    line-height: var(--line-height-tight);
  }

  .loading-container {
    padding: 40px;
  }

  .ballot-list-section {
    display: flex;
    flex-direction: column;
    gap: 8px;
  }

  .ballot-list-toolbar {
    display: flex;
    align-items: center;
    gap: 4px;
    max-width: 420px;
  }

  .ballot-list-table {
    width: 100%;
    max-width: 520px;
  }

  .refresh-button {
    color: var(--el-text-color-secondary);
    padding: 4px;
    flex-shrink: 0;

    &:hover {
      color: var(--el-text-color-regular);
    }
  }

  .ballot-code-link {
    padding: 2px 5px;
  }

  .location-selector {
    display: flex;
    align-items: center;
    gap: 8px;
    margin-left: 16px;
    padding-left: 16px;
    border-left: 1px solid var(--el-border-color-lighter);

    .location-icon {
      color: var(--el-color-primary);
      font-size: 16px;
    }

    .location-select {
      min-width: 180px;
      max-width: 250px;
    }
  }
}

.ballot-entry-drawer {
  .el-drawer__title {
    text-align: center;
    font-size: 1.5em;
  }
  .el-drawer {
    // transition: none;
  }
}
</style>
