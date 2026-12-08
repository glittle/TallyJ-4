import { flushPromises, mount } from "@vue/test-utils";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { i18n } from "@/test/setup";
import TallyCalculationPage from "../TallyCalculationPage.vue";
import type {
  CountReconciliationReportDto,
  PersonResultDto,
  TallyResultDto,
} from "@/types";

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

  it("does not warn about spoiled ballots when the count is zero", async () => {
    storeState.reconciliation = readyReport;

    const wrapper = mount(TallyCalculationPage, {
      global: { plugins: [i18n], stubs },
    });
    await flushPromises();

    expect(
      wrapper.find('[data-testid="spoiled-ballots-warning"]').exists(),
    ).toBe(false);
  });

  it("warns before Calculate when spoiled ballots will be left out", async () => {
    storeState.reconciliation = { ...readyReport, spoiledBallotCount: 1 };

    const wrapper = mount(TallyCalculationPage, {
      global: { plugins: [i18n], stubs },
    });
    await flushPromises();

    expect(wrapper.get('[data-testid="spoiled-ballots-warning"]').text()).toBe(
      "1 spoiled ballot (Too Few, Too Many, and similar) will not be counted.",
    );
  });

  it("uses the plural when more than one spoiled ballot will be left out", async () => {
    storeState.reconciliation = { ...readyReport, spoiledBallotCount: 4 };

    const wrapper = mount(TallyCalculationPage, {
      global: { plugins: [i18n], stubs },
    });
    await flushPromises();

    expect(wrapper.get('[data-testid="spoiled-ballots-warning"]').text()).toBe(
      "4 spoiled ballots (Too Few, Too Many, and similar) will not be counted.",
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

const previewStubs = {
  ...stubs,
  ElTable: {
    props: ["data"],
    template: '<div class="el-table"><slot /></div>',
  },
  ElTableColumn: {
    props: ["label"],
    template: `
      <div class="col">
        <span class="label">{{ label }}</span>
        <span v-for="row in ($parent.data || [])" :key="row.personGuid" class="cell">
          <slot :row="row" />
        </span>
      </div>
    `,
  },
  ElTag: {
    props: ["type"],
    template: '<span class="section-tag" :data-type="type"><slot /></span>',
  },
};

function previewPerson(
  overrides: Partial<PersonResultDto> & Pick<PersonResultDto, "personGuid">,
): PersonResultDto {
  return {
    fullName: overrides.personGuid,
    voteCount: 10,
    rank: 1,
    section: "E",
    isTied: false,
    tieBreakRequired: false,
    closeToNext: false,
    closeToPrev: false,
    ...overrides,
  };
}

function previewResult(results: PersonResultDto[]): TallyResultDto {
  return {
    electionGuid: "election-1",
    electionName: "Preview",
    calculatedAt: "2026-12-07T00:00:00Z",
    statistics: {
      totalBallots: 1,
      ballotsReceived: 1,
      spoiledBallots: 0,
      ballotsNeedingReview: 0,
      totalVotes: 10,
      validVotes: 10,
      invalidVotes: 0,
      numVoters: 1,
      numEligiblePeople: 1,
      numberToElect: 9,
      numberExtra: 0,
    },
    results,
    ties: [],
  };
}

function sectionLabels(wrapper: ReturnType<typeof mount>) {
  const column = wrapper
    .findAll(".col")
    .find((col) => col.get(".label").text() === "Section");
  expect(column, "Section").toBeTruthy();
  return column!.findAll(".cell").map((cell) => cell.text());
}

describe("TallyCalculationPage results preview sections", () => {
  beforeEach(() => {
    storeState.results = null;
    storeState.calculating = false;
  });

  it("labels an unresolved boundary tie as tie-break required instead of elected or other", async () => {
    storeState.results = previewResult([
      previewPerson({
        personGuid: "tied-elected",
        fullName: "Adams, Ann",
        section: "E",
        isTied: true,
        tieBreakRequired: true,
      }),
      previewPerson({
        personGuid: "tied-other",
        fullName: "Baker, Bo",
        section: "O",
        isTied: true,
        tieBreakRequired: true,
      }),
      previewPerson({
        personGuid: "clear-elected",
        fullName: "Clark, Cy",
        section: "E",
      }),
    ]);

    const wrapper = mount(TallyCalculationPage, {
      global: { plugins: [i18n], stubs: previewStubs },
    });
    await flushPromises();

    expect(sectionLabels(wrapper)).toEqual([
      "Tie-break Required",
      "Tie-break Required",
      "Elected",
    ]);
    const tags = wrapper.findAll(".section-tag");
    expect(tags[0].attributes("data-type")).toBe("danger");
    expect(tags[1].attributes("data-type")).toBe("danger");
    expect(tags[2].attributes("data-type")).toBe("success");
  });

  it("keeps elected and other for a resolved tie and for a tie that does not need a break", async () => {
    storeState.results = previewResult([
      previewPerson({
        personGuid: "resolved-elected",
        fullName: "Davis, Di",
        section: "E",
        isTied: false,
        tieBreakRequired: false,
      }),
      previewPerson({
        personGuid: "resolved-other",
        fullName: "Ellis, Ev",
        section: "O",
        isTied: false,
        tieBreakRequired: false,
      }),
      previewPerson({
        personGuid: "elected-only-tie",
        fullName: "Fox, Fran",
        section: "E",
        isTied: true,
        tieBreakRequired: false,
      }),
    ]);

    const wrapper = mount(TallyCalculationPage, {
      global: { plugins: [i18n], stubs: previewStubs },
    });
    await flushPromises();

    expect(sectionLabels(wrapper)).toEqual(["Elected", "Other", "Elected"]);
    expect(wrapper.text()).not.toContain("Tie-break Required");
  });
});
