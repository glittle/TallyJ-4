<template>
  <div class="monitoring-dashboard">
    <el-card>
      <template #header>
        <div class="card-header">
          <div class="header-actions">
            <el-button
              type="primary"
              :loading="loading"
              icon="Refresh"
              @click="refreshData"
            >
              {{ $t("common.refresh") }}
            </el-button>
          </div>
        </div>
      </template>

      <div
        v-if="loading && !monitorInfo"
        class="loading-container"
        data-testid="monitor-loading"
      >
        <el-skeleton :rows="8" animated />
      </div>

      <div v-else-if="monitorInfo">
        <!-- Summary Cards -->
        <el-row :gutter="20" class="summary-row">
          <el-col :span="6">
            <el-card class="summary-card">
              <div class="summary-content">
                <div class="summary-icon">
                  <el-icon size="32" color="#409EFF"
                    ><DocumentChecked
                  /></el-icon>
                </div>
                <div class="summary-text">
                  <div class="summary-value">
                    {{ monitorInfo.totalBallots }}
                  </div>
                  <div class="summary-label">
                    {{ $t("monitoring.totalBallots") }}
                  </div>
                </div>
              </div>
            </el-card>
          </el-col>
          <el-col :span="6">
            <el-card class="summary-card">
              <div class="summary-content">
                <div class="summary-icon">
                  <el-icon size="32" color="#67C23A"><Check /></el-icon>
                </div>
                <div class="summary-text">
                  <div class="summary-value">{{ monitorInfo.totalVotes }}</div>
                  <div class="summary-label">
                    {{ $t("monitoring.totalVotes") }}
                  </div>
                </div>
              </div>
            </el-card>
          </el-col>
          <el-col :span="6">
            <el-card class="summary-card">
              <div class="summary-content">
                <div class="summary-icon">
                  <el-icon size="32" color="#E6A23C"><Monitor /></el-icon>
                </div>
                <div class="summary-text">
                  <div class="summary-value">
                    {{ visibleComputers.length }}
                  </div>
                  <div class="summary-label">
                    {{ $t("monitoring.activeComputers") }}
                  </div>
                </div>
              </div>
            </el-card>
          </el-col>
          <el-col :span="6">
            <el-card class="summary-card">
              <div class="summary-content">
                <div class="summary-icon">
                  <el-icon size="32" color="#F56C6C"><Location /></el-icon>
                </div>
                <div class="summary-text">
                  <div class="summary-value">
                    {{ visibleLocations.length }}
                  </div>
                  <div class="summary-label">
                    {{ $t("monitoring.locations") }}
                  </div>
                </div>
              </div>
            </el-card>
          </el-col>
        </el-row>

        <el-card
          v-if="monitorInfo.ballotsByMethod"
          class="method-breakdown-card"
          data-testid="ballots-by-method"
          style="margin-bottom: 20px"
        >
          <template #header>
            <span>{{ $t("monitoring.ballotsByMethod.title") }}</span>
          </template>
          <p class="online-ballot-breakdown-note">
            {{
              $t(
                showOnlineMethodCount
                  ? "monitoring.ballotsByMethod.note"
                  : "monitoring.ballotsByMethod.noteInPerson",
              )
            }}
          </p>
          <el-descriptions :column="showOnlineMethodCount ? 5 : 4" border>
            <el-descriptions-item
              :label="$t('monitoring.ballotsByMethod.inPerson')"
            >
              <span data-testid="method-count-in-person">{{
                monitorInfo.ballotsByMethod.inPerson
              }}</span>
            </el-descriptions-item>
            <el-descriptions-item
              :label="$t('monitoring.ballotsByMethod.mailed')"
            >
              <span data-testid="method-count-mailed">{{
                monitorInfo.ballotsByMethod.mailed
              }}</span>
            </el-descriptions-item>
            <el-descriptions-item
              :label="$t('monitoring.ballotsByMethod.droppedOff')"
            >
              <span data-testid="method-count-dropped-off">{{
                monitorInfo.ballotsByMethod.droppedOff
              }}</span>
            </el-descriptions-item>
            <el-descriptions-item
              :label="$t('monitoring.ballotsByMethod.kiosk')"
            >
              <span data-testid="method-count-kiosk">{{
                monitorInfo.ballotsByMethod.kiosk
              }}</span>
            </el-descriptions-item>
            <el-descriptions-item
              v-if="showOnlineMethodCount"
              :label="$t('monitoring.ballotsByMethod.online')"
            >
              <span data-testid="method-count-online">{{
                monitorInfo.ballotsByMethod.online
              }}</span>
            </el-descriptions-item>
          </el-descriptions>
        </el-card>

        <!-- Last Updated -->
        <el-alert
          :title="
            $t('monitoring.lastUpdated', {
              time: formatDateTime(monitorInfo.lastUpdated),
            })
          "
          type="info"
          :closable="false"
          style="margin: 20px 0"
        />

        <!-- Computers Table -->
        <el-card style="margin-bottom: 20px">
          <template #header>
            <span>{{ $t("monitoring.computers") }}</span>
          </template>
          <el-table :data="visibleComputers" stripe style="width: 100%">
            <el-table-column
              prop="computerCode"
              :label="$t('monitoring.computerCode')"
              width="150"
            />
            <el-table-column
              prop="locationName"
              :label="$t('monitoring.location')"
              width="200"
            >
              <template #default="scope">
                {{ translateIfPhraseKey(scope.row.locationName || "") }}
              </template>
            </el-table-column>
            <el-table-column
              prop="ballotCount"
              :label="$t('monitoring.ballotsEntered')"
              width="150"
              align="center"
            />
            <el-table-column
              prop="lastContact"
              :label="$t('monitoring.lastContact')"
              width="180"
            >
              <template #default="scope">
                {{ formatDateTime(scope.row.lastContact) }}
              </template>
            </el-table-column>
            <el-table-column
              prop="status"
              :label="$t('monitoring.status')"
              width="120"
            >
              <template #default="scope">
                <el-tag :type="getStatusType(scope.row.status)">
                  {{ scope.row.status }}
                </el-tag>
              </template>
            </el-table-column>
          </el-table>
        </el-card>

        <!-- Locations Table -->
        <el-card style="margin-bottom: 20px">
          <template #header>
            <span>{{ $t("monitoring.locations") }}</span>
          </template>
          <el-table :data="visibleLocations" stripe style="width: 100%">
            <el-table-column
              prop="locationName"
              :label="$t('monitoring.location')"
              width="200"
            >
              <template #default="scope">
                {{ translateIfPhraseKey(scope.row.locationName || "") }}
              </template>
            </el-table-column>
            <el-table-column
              prop="voterCount"
              :label="$t('monitoring.registeredVoters')"
              width="150"
              align="center"
            />
            <el-table-column
              prop="ballotCount"
              :label="$t('monitoring.ballotsEntered')"
              width="150"
              align="center"
            />
            <el-table-column
              prop="voteCount"
              :label="$t('monitoring.totalVotes')"
              width="120"
              align="center"
            />
            <el-table-column
              :label="$t('monitoring.turnout')"
              width="120"
              align="center"
            >
              <template #default="scope">
                {{
                  calculateTurnout(scope.row.voterCount, scope.row.ballotCount)
                }}%
              </template>
            </el-table-column>
            <el-table-column
              prop="status"
              :label="$t('monitoring.status')"
              width="120"
            >
              <template #default="scope">
                <el-tag :type="getStatusType(scope.row.status)">
                  {{ scope.row.status }}
                </el-tag>
              </template>
            </el-table-column>
          </el-table>
        </el-card>

        <OnlineVotingMonitorPanel
          v-if="showOnlinePanel && onlineVotingPanelInfo"
          :info="onlineVotingPanelInfo"
          :close-countdown="closeCountdown"
          :close-line="closeSummary.closeLine"
          :close-remaining-clock="closeRemainingClock"
          :can-manage="canAcceptOnlineBallots"
          :accepting="accepting"
          :updating-window="updatingWindow"
          :allow-window-open="showOnlineVotingFeatures"
          @accept-all="confirmAcceptAll"
          @schedule-close="scheduleCloseInMinutes(5)"
          @close-now="closeOnlineNow"
          @open-for-minutes="openOnlineForMinutes(5)"
        />
      </div>

      <div
        v-else-if="loadFailed"
        class="monitor-load-error"
        data-testid="monitor-load-error"
      >
        <el-alert
          type="error"
          :title="$t('error.somethingWentWrong')"
          :closable="false"
          show-icon
        />
      </div>

      <el-empty
        v-else
        data-testid="monitor-empty"
        :description="$t('monitoring.noData')"
      />
    </el-card>
  </div>
</template>

<script setup lang="ts">
import OnlineVotingMonitorPanel from "@/components/results/OnlineVotingMonitorPanel.vue";
import { useOnlineVotingGate } from "@/composables/useOnlineVotingGate";
import { useApiErrorHandler } from "@/composables/useApiErrorHandler";
import { useNotifications } from "@/composables/useNotifications";
import { isFullTeller } from "@/domain/guestTellerAccess";
import { electionService } from "@/services/electionService";
import { useElectionStore } from "@/stores/electionStore";
import { getComputerCode } from "@/utils/computerCodeStorage";
import {
  extractApiErrorMessage,
  translateIfPhraseKey,
} from "@/utils/errorHandler";
import {
  closeOnlineVotingNowAt,
  formatCloseRemainingClock,
  getOnlineVotingCloseCountdown,
  scheduleOnlineCloseAt,
} from "@/utils/onlineVotingCloseCountdown";
import { isEmptyOnlineMonitorRow } from "@/utils/monitorOnlineRows";
import { isOnlineVotingOn } from "@/utils/onlineVotingWindowOpen";
import { buildOnlineWindowSummary } from "@/utils/onlineVotingWindowSummary";
import {
  Check,
  DocumentChecked,
  Location,
  Monitor,
} from "@element-plus/icons-vue";
import { ElMessageBox } from "element-plus";
import { DateTime } from "luxon";
import { computed, onMounted, onUnmounted, ref, watch } from "vue";
import { useI18n } from "vue-i18n";
import { useRoute } from "vue-router";
import { signalrService } from "../../services/signalrService";
import { useResultStore } from "../../stores/resultStore";
import type { MonitorInfoDto } from "../../types";

const route = useRoute();
const resultStore = useResultStore();
const electionStore = useElectionStore();
const onlineVotingGate = useOnlineVotingGate();
const showOnlineVotingFeatures = computed(
  () => !onlineVotingGate.hidesOnlineVoting(electionStore.currentElection),
);
const hasOnlineTellerData = computed(() => {
  const info = monitorInfo.value;
  if (!info) {
    return false;
  }
  if ((info.onlineVotingInfo?.pendingOnlineBallots ?? 0) > 0) {
    return true;
  }
  if ((info.onlineVotingInfo?.totalOnlineBallots ?? 0) > 0) {
    return true;
  }
  return (info.ballotsByMethod?.online ?? 0) > 0;
});
const hideTellerOnline = computed(() =>
  onlineVotingGate.hidesTellerOnline(
    electionStore.currentElection,
    hasOnlineTellerData.value,
  ),
);
const { handleApiError } = useApiErrorHandler();
const { showSuccessMessage, showErrorMessage } = useNotifications();
const { t, locale } = useI18n();

function routeParamId(value: unknown): string {
  if (Array.isArray(value)) {
    return typeof value[0] === "string" ? value[0] : "";
  }
  return typeof value === "string" ? value : "";
}

/** Read at call time. A snapshot taken in setup is empty if the param is not ready yet. */
function electionId(): string {
  return routeParamId(route.params.id);
}

const monitorInfo = ref<MonitorInfoDto | null>(null);
// True on first paint so a slow fetch shows the skeleton, not "No monitor data".
const loading = ref(true);
const loadFailed = ref(false);
let lastLoadError: unknown = null;
let pageUnmounted = false;
let loadGeneration = 0;
/** True while the first-load retry loop is still running, so a side fetch cannot flash the error. */
let initialLoadActive = false;
const pendingTimers = new Set<ReturnType<typeof setTimeout>>();
const pendingDelayResolvers = new Set<() => void>();
const accepting = ref(false);
const canAcceptOnlineBallots = computed(() => isFullTeller());
const refreshInterval = ref<ReturnType<typeof setInterval> | null>(null);
const updatingWindow = ref(false);
const nowTick = ref(DateTime.now());
let closeCountdownTimer: ReturnType<typeof setInterval> | null = null;
let frontDeskConnection: Awaited<
  ReturnType<typeof signalrService.connectToFrontDeskHub>
> | null = null;
let mainConnection: Awaited<
  ReturnType<typeof signalrService.connectToMainHub>
> | null = null;
let onlineElectionHandler: ((data: unknown) => void) | null = null;
let onlineBallotsChangedHandler: ((data: unknown) => void) | null = null;
let monitorUpdatedHandler: ((data: unknown) => void) | null = null;

const MONITOR_POLL_MS = 30_000;

const closeIsEstimate = computed(() => {
  const current = electionStore.currentElection;
  if (!current || current.electionGuid !== electionId()) {
    return true;
  }
  return current.onlineCloseIsEstimate ?? true;
});

/** Loaded election that carries the setup flag and window. */
const electionForOnlineVoting = computed(() => {
  const current = electionStore.currentElection;
  if (!current || current.electionGuid !== electionId()) {
    return null;
  }
  if (current.useOnlineVoting === undefined) {
    return null;
  }
  return current;
});

/**
 * Shared with the dashboard list. A loaded election uses the window rule
 * against nowTick, which advances every second before the window opens and
 * after it closes. Before that election is loaded, the monitor payload's
 * flag is the same rule.
 */
const onlineVotingOn = computed(() => {
  if (electionForOnlineVoting.value) {
    return isOnlineVotingOn(
      electionForOnlineVoting.value,
      nowTick.value.toMillis(),
    );
  }
  return monitorInfo.value?.onlineVotingInfo.onlineVotingEnabled === true;
});

const pendingOnlineBallots = computed(
  () => monitorInfo.value?.onlineVotingInfo.pendingOnlineBallots ?? 0,
);
const showOnlineMethodCount = computed(
  () =>
    !hideTellerOnline.value ||
    (monitorInfo.value?.ballotsByMethod?.online ?? 0) > 0,
);
const showOnlinePanel = computed(
  () =>
    !hideTellerOnline.value ||
    pendingOnlineBallots.value > 0 ||
    onlineVotingOn.value,
);
const visibleComputers = computed(() =>
  (monitorInfo.value?.computers ?? []).filter(
    (row) =>
      !isEmptyOnlineMonitorRow({
        hideOnline: hideTellerOnline.value,
        name: row.locationName,
        computerCode: row.computerCode,
        ballotCount: row.ballotCount,
        onlineLabel: t("locations.typeOnline"),
      }),
  ),
);
const visibleLocations = computed(() =>
  (monitorInfo.value?.locations ?? []).filter(
    (row) =>
      !isEmptyOnlineMonitorRow({
        hideOnline: hideTellerOnline.value,
        name: row.locationName,
        ballotCount: row.ballotCount,
        voteCount: row.voteCount,
        onlineLabel: t("locations.typeOnline"),
      }),
  ),
);

const onlineVotingPanelInfo = computed(() => {
  const info = monitorInfo.value?.onlineVotingInfo;
  if (!info) {
    return info;
  }
  return { ...info, onlineVotingEnabled: onlineVotingOn.value };
});

const closeCountdown = computed(() => {
  const countdown = getOnlineVotingCloseCountdown(
    monitorInfo.value?.onlineVotingInfo.onlineVotingStart,
    monitorInfo.value?.onlineVotingInfo.onlineVotingEnd,
    nowTick.value.toJSDate(),
  );
  if (!onlineVotingOn.value) {
    return { ...countdown, isWindowOpen: false, isClosingSoon: false };
  }
  return countdown;
});

const closeSummary = computed(() =>
  buildOnlineWindowSummary(
    monitorInfo.value?.onlineVotingInfo.onlineVotingStart,
    monitorInfo.value?.onlineVotingInfo.onlineVotingEnd,
    nowTick.value,
    (key, params) => t(key, params ?? {}),
    String(locale.value),
    closeIsEstimate.value,
  ),
);

const closeRemainingClock = computed(() =>
  formatCloseRemainingClock(closeCountdown.value.remainingMs),
);

onMounted(() => {
  void onlineVotingGate.ensureLoaded();
  // The monitor GET must not wait on the election fetch. That wait left
  // loading false, so a slow or stuck fetch showed "No monitor data" until
  // Refresh, which calls the API on its own. A failed first GET is retried.
  // The empty state is not used for a failed or in-flight load. The election
  // fetch retries separately so the sidebar can leave its skeleton.
  void loadInitial();
  void loadElectionWithRetry();
  startAutoRefresh();
  startCloseCountdownTick();
  void initializeOnlineElectionListener();
  void initializeMonitorListener();
});

watch(
  () => route.params.id,
  (id, previous) => {
    const next = routeParamId(id);
    const prev = routeParamId(previous);
    if (next === prev) {
      return;
    }
    cancelInitialLoad();
    monitorInfo.value = null;
    loading.value = true;
    loadFailed.value = false;
    lastLoadError = null;
    if (!next || pageUnmounted) {
      return;
    }
    void loadInitial();
    void loadElectionWithRetry();
  },
);

onUnmounted(async () => {
  pageUnmounted = true;
  cancelInitialLoad();
  stopAutoRefresh();
  stopCloseCountdownTick();
  await teardownOnlineElectionListener();
  teardownMonitorListener();
});

function cancelInitialLoad() {
  loadGeneration += 1;
  for (const finish of [...pendingDelayResolvers]) {
    finish();
  }
}

function delay(ms: number) {
  return new Promise<void>((resolve) => {
    let settled = false;
    const finish = () => {
      if (settled) {
        return;
      }
      settled = true;
      clearTimeout(timer);
      pendingTimers.delete(timer);
      pendingDelayResolvers.delete(finish);
      resolve();
    };
    const timer = setTimeout(finish, ms);
    pendingTimers.add(timer);
    pendingDelayResolvers.add(finish);
  });
}

const ELECTION_LOAD_RETRY_MS = [400, 1200, 2500];
const MONITOR_LOAD_RETRY_MS = [400, 1200, 2500];

async function tryLoadElection(): Promise<boolean> {
  const guid = electionId();
  if (!guid) {
    return false;
  }
  if (electionStore.currentElection?.electionGuid === guid) {
    return true;
  }
  try {
    await electionStore.fetchElectionById(guid);
    return electionStore.currentElection?.electionGuid === guid;
  } catch {
    // Countdown still works from monitor times; estimate wording falls back.
    return false;
  }
}

/** Fills the sidebar. Independent of the monitor GET so a hung hub join cannot block either. */
async function loadElectionWithRetry() {
  const generation = loadGeneration;
  if (await tryLoadElection()) {
    return;
  }
  for (const waitMs of ELECTION_LOAD_RETRY_MS) {
    await delay(waitMs);
    if (pageUnmounted || generation !== loadGeneration) {
      return;
    }
    if (await tryLoadElection()) {
      return;
    }
  }
}

async function loadInitial() {
  const generation = loadGeneration;
  const stale = () => pageUnmounted || generation !== loadGeneration;
  initialLoadActive = true;
  loading.value = true;
  try {
    for (let attempt = 0; attempt <= MONITOR_LOAD_RETRY_MS.length; attempt++) {
      if (stale()) {
        return;
      }
      const ok = await loadData(false);
      if (stale() || ok) {
        return;
      }
      const waitMs = MONITOR_LOAD_RETRY_MS[attempt];
      if (waitMs === undefined) {
        if (!monitorInfo.value) {
          loadFailed.value = true;
          loading.value = false;
          if (lastLoadError) {
            handleApiError(lastLoadError);
          }
        }
        return;
      }
      // Keep the skeleton up across the gap. A side fetch must not clear it.
      loading.value = true;
      await delay(waitMs);
    }
  } finally {
    if (generation === loadGeneration) {
      initialLoadActive = false;
    }
  }
}

function onMonitorVisible() {
  if (document.visibilityState === "visible") {
    void loadData();
  }
}

async function loadData(reportError = true): Promise<boolean> {
  const guid = electionId();
  if (!guid || pageUnmounted) {
    return false;
  }
  try {
    loading.value = true;
    const data = await resultStore.fetchMonitorInfo(guid);
    // The page may have unmounted, or the route may have moved on, while this
    // request was in flight. A payload for another election is dropped too.
    if (pageUnmounted || electionId() !== guid) {
      return false;
    }
    if (!data) {
      throw new Error("Monitor data was empty");
    }
    if (!sameElection(data.electionGuid)) {
      return false;
    }
    monitorInfo.value = data;
    loadFailed.value = false;
    lastLoadError = null;
    return true;
  } catch (error) {
    if (pageUnmounted || electionId() !== guid) {
      return false;
    }
    lastLoadError = error;
    // loadFailed is set only by loadInitial, after its retries are exhausted.
    // Setting it here flashes the error when a visibility reload fails during
    // that wait.
    if (reportError) {
      handleApiError(error);
    }
    return false;
  } finally {
    const stillCurrent = !pageUnmounted && electionId() === guid;
    if (stillCurrent && !(initialLoadActive && !monitorInfo.value)) {
      loading.value = false;
    }
  }
}

async function refreshData() {
  const computerCode = getComputerCode(electionId());
  if (!computerCode) {
    await loadData();
    return;
  }
  try {
    loading.value = true;
    const data = await resultStore.refreshMonitor(electionId(), computerCode);
    monitorInfo.value = data;
    if (data) {
      loadFailed.value = false;
    }
  } catch (error) {
    handleApiError(error);
  } finally {
    loading.value = false;
  }
}

function sameElection(value: unknown): boolean {
  if (value === null || value === undefined || value === "") {
    return false;
  }
  return String(value).toLowerCase() === electionId().toLowerCase();
}

/** Apply a refresh from this page or another teller on the Main hub base group. */
async function initializeMonitorListener() {
  try {
    mainConnection = await signalrService.connectToMainHub();
    monitorUpdatedHandler = (data: unknown) => {
      const payload = data as MonitorInfoDto | null;
      if (!payload || !sameElection(payload.electionGuid)) {
        return;
      }
      monitorInfo.value = payload;
    };
    mainConnection.on("MonitorUpdated", monitorUpdatedHandler);
    await signalrService.joinElection(electionId());
  } catch (e) {
    console.error("Failed to listen for monitor updates:", e);
  }
}

function teardownMonitorListener() {
  try {
    if (mainConnection && monitorUpdatedHandler) {
      mainConnection.off("MonitorUpdated", monitorUpdatedHandler);
    }
  } catch (e) {
    console.error("Failed to remove monitor update handler:", e);
  } finally {
    monitorUpdatedHandler = null;
    mainConnection = null;
  }
}

/** Soft refresh when the online window changes, or a voter submits a ballot. */
async function initializeOnlineElectionListener() {
  try {
    frontDeskConnection = await signalrService.connectToFrontDeskHub();
    onlineElectionHandler = (data: unknown) => {
      const payload = data as { electionGuid?: string } | null;
      if (!sameElection(payload?.electionGuid)) {
        return;
      }
      void loadData();
    };
    onlineBallotsChangedHandler = (data: unknown) => {
      const id =
        typeof data === "string"
          ? data
          : (data as { electionGuid?: string } | null)?.electionGuid;
      if (!sameElection(id)) {
        return;
      }
      void loadData();
    };
    frontDeskConnection.on("updateOnlineElection", onlineElectionHandler);
    frontDeskConnection.on("onlineBallotsChanged", onlineBallotsChangedHandler);
    await signalrService.joinFrontDeskElection(electionId());
  } catch (e) {
    console.error("Failed to listen for online voting updates on monitor:", e);
  }
}

/**
 * Drop this page's handler only. This page joins the FrontDesk election group
 * so it can receive updateOnlineElection events; we intentionally do not leave
 * the group here because FrontDesk connection/group membership may be shared
 * with other parts of the app in the same tab.
 */
async function teardownOnlineElectionListener() {
  try {
    if (frontDeskConnection && onlineElectionHandler) {
      frontDeskConnection.off("updateOnlineElection", onlineElectionHandler);
    }
    if (frontDeskConnection && onlineBallotsChangedHandler) {
      frontDeskConnection.off(
        "onlineBallotsChanged",
        onlineBallotsChangedHandler,
      );
    }
  } catch (e) {
    console.error("Failed to remove online voting monitor handlers:", e);
  } finally {
    onlineElectionHandler = null;
    onlineBallotsChangedHandler = null;
    frontDeskConnection = null;
  }
}

async function confirmAcceptAll() {
  try {
    const summary =
      await electionService.getAcceptAllOnlineBallotsSummary(electionId());
    if (summary.pendingCount === 0) {
      showErrorMessage(t("monitoring.acceptAll.none"));
      await loadData();
      return;
    }

    await ElMessageBox.confirm(
      t("monitoring.acceptAll.confirmMessage", {
        pending: summary.pendingCount,
      }),
      t("monitoring.acceptAll.confirmTitle"),
      {
        confirmButtonText: t("monitoring.acceptAll.button"),
        cancelButtonText: t("common.cancel"),
        type: "warning",
      },
    );

    accepting.value = true;
    const result = await electionService.acceptAllOnlineBallots(electionId());
    const messageKey = result.messageKey || "monitoring.acceptAll.complete";
    showSuccessMessage(t(messageKey, { accepted: result.acceptedCount ?? 0 }));
    await loadData();
  } catch (error: unknown) {
    if (error === "cancel" || error === "close") {
      return;
    }
    const fromBody = error as {
      messageKey?: string;
      response?: { data?: { messageKey?: string } };
    };
    const key = fromBody.messageKey ?? fromBody.response?.data?.messageKey;
    showErrorMessage(
      key ? t(key) : extractApiErrorMessage(error) || t("common.error"),
    );
  } finally {
    accepting.value = false;
  }
}

function startAutoRefresh() {
  stopAutoRefresh();
  // Session counts are in-memory on this host; the poll picks those up.
  // Skip hidden tabs so a background monitor does not keep hitting the API.
  refreshInterval.value = setInterval(() => {
    if (document.visibilityState !== "visible") {
      return;
    }
    void loadData();
  }, MONITOR_POLL_MS);
  document.addEventListener("visibilitychange", onMonitorVisible);
}

function stopAutoRefresh() {
  if (refreshInterval.value) {
    clearInterval(refreshInterval.value);
    refreshInterval.value = null;
  }
  document.removeEventListener("visibilitychange", onMonitorVisible);
}

function startCloseCountdownTick() {
  stopCloseCountdownTick();
  // Always, including before the window opens. The loaded-election "on"
  // rule reads this tick, so a monitor left on the screen crosses both instants.
  nowTick.value = DateTime.now();
  closeCountdownTimer = setInterval(() => {
    nowTick.value = DateTime.now();
  }, 1000);
}

function stopCloseCountdownTick() {
  if (closeCountdownTimer) {
    clearInterval(closeCountdownTimer);
    closeCountdownTimer = null;
  }
}

function currentOpenIso(): string | null {
  const open = monitorInfo.value?.onlineVotingInfo.onlineVotingStart;
  if (!open) {
    return null;
  }
  const date = new Date(open);
  return Number.isNaN(date.getTime()) ? null : date.toISOString();
}

async function applyCloseTime(close: Date, nextEstimate: boolean) {
  if (updatingWindow.value) {
    return;
  }
  updatingWindow.value = true;
  try {
    await electionStore.updateOnlineVotingWindow(electionId(), {
      onlineWhenOpen: currentOpenIso(),
      onlineWhenClose: close.toISOString(),
      onlineCloseIsEstimate: nextEstimate,
    });
    showSuccessMessage(t("monitoring.onlineWindow.saved"));
    await loadData();
  } catch (error) {
    handleApiError(error);
  } finally {
    updatingWindow.value = false;
  }
}

/** v3 Schedule close in 5 minutes — firm deadline, not an estimate. */
function scheduleCloseInMinutes(minutes: number) {
  void applyCloseTime(scheduleOnlineCloseAt(minutes), false);
}

function closeOnlineNow() {
  void applyCloseTime(closeOnlineVotingNowAt(), closeIsEstimate.value);
}

function openOnlineForMinutes(minutes: number) {
  void applyCloseTime(scheduleOnlineCloseAt(minutes), closeIsEstimate.value);
}

function formatDateTime(date?: string | Date | null) {
  if (!date) {
    return "-";
  }
  return new Date(date).toLocaleString();
}

function getStatusType(status: string) {
  const statusMap: Record<string, string> = {
    Online: "success",
    Offline: "danger",
    Active: "success",
    Inactive: "warning",
    Closed: "info",
  };
  return statusMap[status] || "info";
}

function calculateTurnout(registered: number, ballots: number) {
  if (registered === 0) {
    return 0;
  }
  return Math.round((ballots / registered) * 100);
}
</script>

<style lang="less">
.monitoring-dashboard {
  max-width: 1400px;
  margin: 0 auto;

  .monitor-load-error {
    padding: 8px 0 16px;
  }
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

.online-ballot-breakdown-note {
  margin: 0 0 12px;
  color: var(--el-text-color-secondary);
}

.summary-row {
  margin-bottom: 20px;
}

.summary-card {
  height: 100px;
}

.summary-content {
  display: flex;
  align-items: center;
  gap: 15px;
  height: 100%;
}

.summary-icon {
  flex-shrink: 0;
}

.summary-text {
  flex: 1;
}

.summary-value {
  font-size: 24px;
  font-weight: bold;
  color: #303133;
  line-height: 1.2;
}

.summary-label {
  font-size: 14px;
  color: #909399;
  margin-top: 4px;
}

.loading-container {
  padding: 40px;
}
</style>
