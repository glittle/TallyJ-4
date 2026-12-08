<script setup lang="ts">
import { useApiErrorHandler } from "@/composables/useApiErrorHandler";
import { useNotifications } from "@/composables/useNotifications";
import { Operation } from "@element-plus/icons-vue";
import { computed, onMounted, onUnmounted } from "vue";
import { useI18n } from "vue-i18n";
import { useRoute, useRouter } from "vue-router";
import { extractApiErrorMessage } from "@/utils/errorHandler";
import { translateElectionStageChangeError } from "@/utils/electionStageErrorMessages";
import { translateTallyProgressMessage } from "@/utils/tallyProgressMessages";
import AnalyzeManualCountsPanel from "../../components/results/AnalyzeManualCountsPanel.vue";
import ReconciliationReportPanel from "../../components/results/ReconciliationReportPanel.vue";
import { useResultStore } from "../../stores/resultStore";
import { useElectionStore } from "../../stores/electionStore";
import type { PersonResultDto } from "../../types";

const router = useRouter();
const route = useRoute();
const { t } = useI18n();
const resultStore = useResultStore();
const electionStore = useElectionStore();
const { showSuccessMessage, showErrorMessage } = useNotifications();
const { handleApiError } = useApiErrorHandler();

const electionGuid = route.params.id as string;

const calculating = computed(() => resultStore.calculating);
const results = computed(() => resultStore.results);
const tallyProgress = computed(() => resultStore.tallyProgress);
const election = computed(() => electionStore.currentElection);
const reconciliation = computed(() => resultStore.reconciliation);
const reconciliationLoading = computed(
  () => resultStore.loading && !resultStore.reconciliation,
);
/** True only when the report says reconciled. A missing report is not ready. */
const canAnalyze = computed(() => reconciliation.value?.isReconciled === true);
/**
 * Same count the reconciliation report already loaded: every ballot whose
 * status is not Ok (Too Few, Too Many, empty, duplicate, review, and the rest).
 * Analyze awards votes only from Ok ballots.
 */
const spoiledBallotCount = computed(
  () => reconciliation.value?.spoiledBallotCount ?? 0,
);
const isFinalized = computed(
  () => election.value?.electionStage === "Finalized",
);
const showCalledIn = computed(() => election.value?.useCallInButton === true);

function customMethodName(index: number): string | undefined {
  const parts = (election.value?.customMethods ?? "").split("|");
  const name = parts[index]?.trim();
  return name || undefined;
}

/**
 * Query value for the calculate call. "singlename" is sent only when
 * Number to Elect is 1. Election type Oth is not this check. The server
 * runs the single-name tally for the literal "singlename" and the
 * normal tally for every other value.
 */
const tallyCalculationMode = computed<"normal" | "singlename">(() =>
  election.value?.numberToElect === 1 ? "singlename" : "normal",
);

const topResults = computed(() => results.value?.results.slice(0, 10) || []);

const tallyProgressMessage = computed(() => {
  if (!tallyProgress.value) {
    return "";
  }

  return translateTallyProgressMessage(
    tallyProgress.value.message,
    tallyProgress.value,
    t,
  );
});

onMounted(async () => {
  // The report is a REST read of the route id. It does not need the election
  // payload or the Analyze hub, so it starts with those instead of after the
  // hub handshake (that wait was the long skeleton). Calculate itself is the
  // HTTP call; the hub only streams progress, and joining still runs in
  // parallel so a later Calculate is usually already subscribed.
  const reconciliationPromise = resultStore.fetchReconciliation(electionGuid);
  try {
    await Promise.all([
      electionStore.fetchElectionById(electionGuid),
      resultStore
        .initializeSignalR()
        .then(() => resultStore.joinTallySession(electionGuid)),
      reconciliationPromise,
    ]);
    await resultStore.fetchResults(electionGuid);
  } catch (_error) {
    resultStore.clearError();
  }
});

onUnmounted(async () => {
  try {
    await resultStore.leaveTallySession(electionGuid);
  } catch (error) {
    console.error("Failed to leave tally session:", error);
  }
});

async function handleCalculate() {
  if (!canAnalyze.value) {
    showErrorMessage(
      t("tally.reconciliation.blocked", {
        count: reconciliation.value?.mismatches.length ?? 0,
      }),
    );
    return;
  }

  try {
    await resultStore.calculateTally(electionGuid, tallyCalculationMode.value);
    await resultStore.fetchReconciliation(electionGuid);
    showSuccessMessage(t("tally.calculateSuccess"));
  } catch (error: any) {
    const serverMessage = extractApiErrorMessage(error);
    if (serverMessage.startsWith("elections.stageChangeError")) {
      showErrorMessage(translateElectionStageChangeError(serverMessage, t));
      return;
    }

    handleApiError(error);
  }
}

function viewFullResults() {
  router.push(`/elections/${electionGuid}/results`);
}

function getSectionType(section: string) {
  const typeMap: Record<string, any> = {
    E: "success",
    X: "warning",
    O: "info",
  };
  return typeMap[section] || "";
}

function getSectionLabel(section: string) {
  const labelMap: Record<string, string> = {
    E: t("results.elected"),
    X: t("results.extra"),
    O: t("results.other"),
  };
  return labelMap[section] || section;
}

/**
 * Within an unresolved boundary tie, section is assigned by name order, so
 * Elected / Other is arbitrary until the tie-break is entered. Show the same
 * Tie-break Required flag the Results table uses. A resolved tie keeps its section.
 */
function getPreviewSectionLabel(row: PersonResultDto) {
  if (row.tieBreakRequired) {
    return t("results.tieBreakRequired");
  }
  return getSectionLabel(row.section);
}

function getPreviewSectionType(row: PersonResultDto) {
  if (row.tieBreakRequired) {
    return "danger";
  }
  return getSectionType(row.section);
}
</script>

<template>
  <div class="tally-calculation-page">
    <el-card>
      <ReconciliationReportPanel
        :report="reconciliation"
        :loading="reconciliationLoading"
        :election-guid="electionGuid"
      />

      <AnalyzeManualCountsPanel
        :election-guid="electionGuid"
        :finalized="isFinalized"
        :show-called-in="showCalledIn"
        :custom1-name="customMethodName(0)"
        :custom2-name="customMethodName(1)"
        :custom3-name="customMethodName(2)"
      />

      <el-alert
        :title="$t('tally.warning')"
        type="warning"
        :closable="false"
        style="margin-bottom: 20px"
      >
        {{ $t("tally.warningMessage") }}
      </el-alert>

      <el-alert
        v-if="spoiledBallotCount > 0"
        data-testid="spoiled-ballots-warning"
        :title="$t('tally.warning')"
        type="warning"
        :closable="false"
        show-icon
        style="margin-bottom: 20px"
      >
        {{
          $t("tally.spoiledBallotsNotCounted", { count: spoiledBallotCount })
        }}
      </el-alert>

      <el-form label-width="150px" label-position="left">
        <el-form-item>
          <el-button
            data-testid="analyze-calculate"
            type="primary"
            size="large"
            :loading="calculating"
            :disabled="!canAnalyze"
            @click="handleCalculate"
          >
            <el-icon><Operation /></el-icon>
            {{ $t("tally.calculate") }}
          </el-button>
        </el-form-item>
      </el-form>

      <div
        v-if="calculating && tallyProgress"
        class="progress-section"
        style="margin: 20px 0"
      >
        <h4>{{ $t("tally.calculatingProgress") }}</h4>
        <el-progress
          :percentage="tallyProgress.percentComplete"
          :status="tallyProgress.isComplete ? 'success' : undefined"
          :stroke-width="12"
          style="margin: 10px 0"
        />
        <div class="progress-details">
          <p>{{ tallyProgressMessage }}</p>
          <p class="progress-stats">
            {{ $t("tally.processedBallots") }}:
            {{ tallyProgress.processedBallots }} /
            {{ tallyProgress.totalBallots }}
          </p>
          <p class="progress-stats">
            {{ $t("tally.totalVotes") }}: {{ tallyProgress.totalVotes }}
          </p>
        </div>
      </div>

      <el-divider />

      <div v-if="results?.calculatedAt" class="results-preview">
        <h3>{{ $t("tally.resultsPreview") }}</h3>

        <el-descriptions :column="2" border style="margin-bottom: 20px">
          <el-descriptions-item :label="$t('results.totalBallots')">
            {{ results.statistics.totalBallots }}
          </el-descriptions-item>
          <el-descriptions-item :label="$t('results.ballotsReceived')">
            {{ results.statistics.ballotsReceived }}
          </el-descriptions-item>
          <el-descriptions-item :label="$t('results.totalVotes')">
            {{ results.statistics.totalVotes }}
          </el-descriptions-item>
          <el-descriptions-item :label="$t('results.validVotes')">
            {{ results.statistics.validVotes }}
          </el-descriptions-item>
        </el-descriptions>

        <el-table :data="topResults" style="width: 100%; margin-bottom: 20px">
          <el-table-column prop="rank" :label="$t('results.rank')" width="80" />
          <el-table-column
            prop="fullName"
            :label="$t('results.person')"
            min-width="200"
          />
          <el-table-column
            prop="voteCount"
            :label="$t('results.votes')"
            width="100"
            align="center"
          />
          <el-table-column
            prop="section"
            :label="$t('results.section')"
            min-width="180"
          >
            <template #default="scope">
              <el-tag :type="getPreviewSectionType(scope.row)">
                {{ getPreviewSectionLabel(scope.row) }}
              </el-tag>
            </template>
          </el-table-column>
        </el-table>

        <el-button type="primary" @click="viewFullResults">
          {{ $t("tally.viewFullResults") }}
        </el-button>
      </div>
    </el-card>
  </div>
</template>

<style lang="less">
.tally-calculation-page {
  max-width: 1000px;
  margin: 0 auto;
}

.card-header {
  display: flex;
  justify-content: space-between;
  align-items: center;
}

.results-preview h3 {
  margin-bottom: 20px;
  color: #303133;
}

.progress-section h4 {
  margin-bottom: 10px;
  color: #303133;
}

.progress-details p {
  margin: 5px 0;
  font-size: 14px;
}

.progress-stats {
  color: #909399;
  font-size: 13px;
}
</style>
