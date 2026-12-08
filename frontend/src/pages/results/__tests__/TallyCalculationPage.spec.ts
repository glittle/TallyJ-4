import { flushPromises, mount } from "@vue/test-utils";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { i18n } from "@/test/setup";
import TallyCalculationPage from "../TallyCalculationPage.vue";
import type { CountReconciliationReportDto, TallyResultDto } from "@/types";

const {
  mockFetchReconciliation,
  mockCalculateTally,
  mockShowError,
  mockShowSuccess,
} = vi.hoisted(() => ({
  mockFetchReconciliation: vi.fn(),
  mockCalculateTally: vi.fn(),
  mockShowError: vi.fn(),
  mockShowSuccess: vi.fn(),
}));

vi.mock("vue-router", () => ({
  useRoute: () => ({ params: { id: "election-1" } }),
  useRouter: () => ({ push: vi.fn() }),
}));

vi.mock("@/composables/useNotifications", () => ({
  useNotifications: () => ({
    showSuccessMessage: mockShowSuccess,
    showErrorMessage: mockShowError,
  }),
}));

vi.mock("@/composables/useApiErrorHandler", () => ({
  useApiErrorHandler: () => ({ handleApiError: vi.fn() }),
}));

const blockedReport: CountReconciliationReportDto = {
  isReconciled: false,
  frontDeskCount: 2,
  ballotCount: 1,
  pendingOnlineCount: 1,
  spoiledBallotCount: 0,
  mismatches: [
    {
      kind: "PendingOnline",
      personName: "Ada Lovelace",
      onlineStatus: "Submitted",
    },
  ],
};

const readyReport: CountReconciliationReportDto = {
  isReconciled: true,
  frontDeskCount: 1,
  ballotCount: 1,
  pendingOnlineCount: 0,
  spoiledBallotCount: 0,
  mismatches: [],
};

const storeState = {
  calculating: false,
  loading: false,
  results: null as TallyResultDto | null,
  tallyProgress: null,
  reconciliation: blockedReport as CountReconciliationReportDto | null,
  currentElection: { numberToElect: 9 },
  fetchElectionById: vi.fn().mockResolvedValue(undefined),
  initializeSignalR: vi.fn().mockResolvedValue(undefined),
  joinTallySession: vi.fn().mockResolvedValue(undefined),
  leaveTallySession: vi.fn().mockResolvedValue(undefined),
  fetchResults: vi.fn().mockResolvedValue(undefined),
  fetchReconciliation: mockFetchReconciliation,
  fetchManualCounts: vi.fn().mockResolvedValue({
    calculated: {},
    manual: {},
    final: {},
  }),
  saveManualCounts: vi.fn(),
  analyzeCounts: null,
  calculateTally: mockCalculateTally,
  clearError: vi.fn(),
};

vi.mock("@/stores/resultStore", () => ({
  useResultStore: () => storeState,
}));

vi.mock("@/stores/electionStore", () => ({
  useElectionStore: () => ({
    currentElection: storeState.currentElection,
    fetchElectionById: storeState.fetchElectionById,
  }),
}));

const stubs = {
  AnalyzeManualCountsPanel: {
    template: "<div class='manual-counts-stub' />",
  },
  ReconciliationReportPanel: {
    props: ["report"],
    template:
      "<div class='recon-panel'>{{ report && report.isReconciled ? 'ready' : 'blocked' }}</div>",
  },
  ElCard: { template: "<div><slot /></div>" },
  ElAlert: { template: "<div><slot /></div>" },
  ElForm: { template: "<form><slot /></form>" },
  ElFormItem: { template: "<div><slot /></div>" },
  ElButton: {
    props: ["disabled", "loading"],
    template:
      "<button :disabled='disabled' @click='$emit(\"click\")'><slot /></button>",
  },
  ElIcon: { template: "<span />" },
  ElDivider: { template: "<hr />" },
  ElProgress: { template: "<div />" },
  ElDescriptions: { template: "<div />" },
  ElDescriptionsItem: { template: "<div />" },
  ElTable: { template: "<div />" },
  ElTableColumn: { template: "<div />" },
  ElTag: { template: "<span />" },
  Operation: { template: "<span />" },
};

describe("TallyCalculationPage reconciliation gate", () => {
  beforeEach(() => {
    mockFetchReconciliation.mockReset();
    mockCalculateTally.mockReset();
    mockShowError.mockReset();
    mockShowSuccess.mockReset();
    mockFetchReconciliation.mockResolvedValue(blockedReport);
    storeState.initializeSignalR.mockReset();
    storeState.initializeSignalR.mockResolvedValue(undefined);
    storeState.joinTallySession.mockClear();
    storeState.fetchElectionById.mockClear();
    storeState.fetchResults.mockClear();
    storeState.reconciliation = blockedReport;
    storeState.results = null;
    storeState.calculating = false;
  });

  it("fetches reconciliation without waiting for the Analyze hub", async () => {
    let releaseSignalR: (() => void) | undefined;
    storeState.initializeSignalR.mockReturnValue(
      new Promise<void>((resolve) => {
        releaseSignalR = resolve;
      }),
    );

    mount(TallyCalculationPage, {
      global: { plugins: [i18n], stubs },
    });
    await flushPromises();

    expect(mockFetchReconciliation).toHaveBeenCalledWith("election-1");
    expect(storeState.fetchElectionById).toHaveBeenCalledWith("election-1");
    expect(storeState.joinTallySession).not.toHaveBeenCalled();

    releaseSignalR?.();
    await flushPromises();

    expect(storeState.joinTallySession).toHaveBeenCalledWith("election-1");
    expect(storeState.fetchResults).toHaveBeenCalledWith("election-1");
  });

  it("loads the report and disables Analyze when mismatches exist", async () => {
    const wrapper = mount(TallyCalculationPage, {
      global: { plugins: [i18n], stubs },
    });
    await flushPromises();

    expect(mockFetchReconciliation).toHaveBeenCalledWith("election-1");
    expect(wrapper.find(".recon-panel").text()).toBe("blocked");
    expect(
      wrapper.find('[data-testid="analyze-calculate"]').attributes("disabled"),
    ).toBeDefined();
  });

  it("does not call calculate when Analyze is clicked while blocked", async () => {
    const wrapper = mount(TallyCalculationPage, {
      global: { plugins: [i18n], stubs },
    });
    await flushPromises();

    await wrapper.find('[data-testid="analyze-calculate"]').trigger("click");
    expect(
      wrapper.find('[data-testid="analyze-calculate"]').attributes("disabled"),
    ).toBeDefined();
    expect(mockCalculateTally).not.toHaveBeenCalled();
  });

  it("enables Analyze when the report is reconciled", async () => {
    storeState.reconciliation = readyReport;
    mockFetchReconciliation.mockResolvedValue(readyReport);

    const wrapper = mount(TallyCalculationPage, {
      global: { plugins: [i18n], stubs },
    });
    await flushPromises();

    expect(
      wrapper.find('[data-testid="analyze-calculate"]').attributes("disabled"),
    ).toBeUndefined();
  });

  it("translates hey-api stage-change errors when Calculate fails", async () => {
    storeState.reconciliation = readyReport;
    mockFetchReconciliation.mockResolvedValue(readyReport);
    mockCalculateTally.mockRejectedValue({
      message: "elections.stageChangeError.ballotsOutstanding|count=3",
    });

    const wrapper = mount(TallyCalculationPage, {
      global: { plugins: [i18n], stubs },
    });
    await flushPromises();

    await wrapper.find('[data-testid="analyze-calculate"]').trigger("click");
    await flushPromises();

    expect(mockShowError).toHaveBeenCalledWith(
      "3 ballots have outstanding issues",
    );
  });

  it("does not preview a zeroed result when no tally is stored", async () => {
    storeState.results = {
      electionGuid: "election-1",
      electionName: "Blocked",
      calculatedAt: null,
      analysisBlocker:
        "elections.stageChangeError.countsDoNotReconcile|count=1",
      statistics: {
        totalBallots: 0,
        ballotsReceived: 0,
        spoiledBallots: 0,
        ballotsNeedingReview: 0,
        totalVotes: 0,
        validVotes: 0,
        invalidVotes: 0,
        numVoters: 0,
        numEligiblePeople: 0,
        numberToElect: 9,
        numberExtra: 0,
      },
      results: [],
      ties: [],
    };

    const wrapper = mount(TallyCalculationPage, {
      global: { plugins: [i18n], stubs },
    });
    await flushPromises();

    expect(wrapper.find(".results-preview").exists()).toBe(false);
  });
});
