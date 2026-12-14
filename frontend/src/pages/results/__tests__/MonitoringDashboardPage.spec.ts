import { enableAutoUnmount, flushPromises, mount } from "@vue/test-utils";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { primeOnlineVotingGateForTests } from "@/composables/useOnlineVotingGate";
import { i18n } from "@/test/setup";
import MonitoringDashboardPage from "../MonitoringDashboardPage.vue";
import type { MonitorInfoDto } from "@/types";

enableAutoUnmount(afterEach);

const {
  mockGetSummary,
  mockAcceptAll,
  mockConfirm,
  mockShowSuccess,
  mockShowError,
  mockUpdateWindow,
  mockFetchElection,
  mockFetchMonitor,
  mockElection,
  mockFrontDeskOn,
  mockFrontDeskOff,
  mockMainOn,
  mockMainOff,
  mockJoinElection,
  mockRefreshMonitor,
  mockGetComputerCode,
  mockHandleApiError,
  routeBox,
} = vi.hoisted(() => ({
  mockGetSummary: vi.fn(),
  mockAcceptAll: vi.fn(),
  mockConfirm: vi.fn(),
  mockShowSuccess: vi.fn(),
  mockShowError: vi.fn(),
  mockUpdateWindow: vi.fn(),
  mockFetchElection: vi.fn(),
  mockFetchMonitor: vi.fn(),
  mockFrontDeskOn: vi.fn(),
  mockFrontDeskOff: vi.fn(),
  mockMainOn: vi.fn(),
  mockMainOff: vi.fn(),
  mockJoinElection: vi.fn(),
  mockRefreshMonitor: vi.fn(),
  mockGetComputerCode: vi.fn(),
  mockHandleApiError: vi.fn(),
  routeBox: {
    route: null as { params: { id: string } } | null,
  },
  mockElection: {
    electionGuid: "election-1",
    onlineCloseIsEstimate: true,
    useOnlineVoting: undefined as boolean | undefined,
    onlineVotingSuspended: undefined as boolean | undefined,
    onlineWhenOpen: undefined as string | null | undefined,
    onlineWhenClose: undefined as string | null | undefined,
  },
}));

vi.mock("vue-router", async () => {
  const { reactive } = await import("vue");
  const route = reactive({ params: { id: "election-1" } });
  routeBox.route = route;
  return {
    useRoute: () => route,
    useRouter: () => ({ push: vi.fn() }),
  };
});

beforeEach(() => {
  if (routeBox.route) {
    routeBox.route.params.id = "election-1";
  }
});

vi.mock("@/domain/guestTellerAccess", () => ({
  isFullTeller: () => true,
}));

vi.mock("@/services/electionService", () => ({
  electionService: {
    getAcceptAllOnlineBallotsSummary: (...args: unknown[]) =>
      mockGetSummary(...args),
    acceptAllOnlineBallots: (...args: unknown[]) => mockAcceptAll(...args),
  },
}));

vi.mock("@/stores/electionStore", () => ({
  useElectionStore: () => ({
    currentElection: mockElection,
    fetchElectionById: (...args: unknown[]) => mockFetchElection(...args),
    updateOnlineVotingWindow: (...args: unknown[]) => mockUpdateWindow(...args),
  }),
}));

vi.mock("@/composables/useNotifications", () => ({
  useNotifications: () => ({
    showSuccessMessage: mockShowSuccess,
    showErrorMessage: mockShowError,
  }),
}));

vi.mock("@/composables/useApiErrorHandler", () => ({
  useApiErrorHandler: () => ({
    handleApiError: (...args: unknown[]) => mockHandleApiError(...args),
  }),
}));

vi.mock("element-plus", async (importOriginal) => {
  const actual = await importOriginal<typeof import("element-plus")>();
  return {
    ...actual,
    ElMessageBox: {
      confirm: (...args: unknown[]) => mockConfirm(...args),
    },
  };
});

const mockMonitor: MonitorInfoDto = {
  electionGuid: "election-1",
  computers: [],
  locations: [],
  onlineVotingInfo: {
    totalOnlineBallots: 4,
    processedOnlineBallots: 1,
    pendingOnlineBallots: 3,
    submittedOnlineBallots: 2,
    processingOnlineBallots: 1,
    onlineVotingEnabled: true,
    onlineVotingStart: new Date(Date.now() - 60 * 60 * 1000).toISOString(),
    onlineVotingEnd: new Date(Date.now() + 60 * 60 * 1000).toISOString(),
    connectedOnlineVoterSessions: 2,
    acceptAllRuns: [],
  },
  ballotsByMethod: {
    inPerson: 4,
    mailed: 2,
    droppedOff: 1,
    kiosk: 1,
    online: 3,
  },
  totalBallots: 10,
  totalVotes: 20,
  lastUpdated: new Date().toISOString(),
};

vi.mock("@/stores/resultStore", () => ({
  useResultStore: () => ({
    fetchMonitorInfo: (...args: unknown[]) => mockFetchMonitor(...args),
    refreshMonitor: (...args: unknown[]) => mockRefreshMonitor(...args),
  }),
}));

function copyMonitor(
  online: Partial<MonitorInfoDto["onlineVotingInfo"]> = {},
  extras: Partial<MonitorInfoDto> = {},
): MonitorInfoDto {
  return {
    ...mockMonitor,
    ...extras,
    onlineVotingInfo: {
      ...mockMonitor.onlineVotingInfo,
      ...online,
    },
  };
}

vi.mock("@/utils/computerCodeStorage", () => ({
  getComputerCode: (...args: unknown[]) => mockGetComputerCode(...args),
}));

vi.mock("@/services/signalrService", () => ({
  signalrService: {
    connectToFrontDeskHub: vi.fn().mockResolvedValue({
      on: mockFrontDeskOn,
      off: mockFrontDeskOff,
    }),
    joinFrontDeskElection: vi.fn().mockResolvedValue(undefined),
    connectToMainHub: vi.fn().mockResolvedValue({
      on: mockMainOn,
      off: mockMainOff,
    }),
    joinElection: (...args: unknown[]) => mockJoinElection(...args),
  },
}));

const stubs = {
  ElCard: {
    template: "<div class='el-card'><slot name='header' /><slot /></div>",
  },
  ElButton: {
    template: "<button v-bind='$attrs'><slot /></button>",
  },
  ElIcon: { template: "<span />" },
  ElRow: { template: "<div><slot /></div>" },
  ElCol: { template: "<div><slot /></div>" },
  ElSkeleton: { template: "<div />" },
  ElAlert: { template: "<div><slot /></div>" },
  ElTable: {
    props: ["data"],
    template: `
      <table>
        <tbody>
          <tr v-for="row in data || []" :key="row.rowId || row.when">
            <td class="person-name">{{ row.personName }}</td>
            <td class="row-status">{{ row.status }}</td>
          </tr>
        </tbody>
        <slot />
      </table>
    `,
  },
  ElTableColumn: { template: "<td />" },
  ElTag: { template: "<span><slot /></span>" },
  ElDescriptions: { template: "<div><slot /></div>" },
  ElDescriptionsItem: {
    props: ["label"],
    template: "<div>{{ label }}<slot /></div>",
  },
  ElEmpty: { template: "<div class='el-empty'><slot /></div>" },
};

describe("MonitoringDashboardPage Accept all", () => {
  beforeEach(() => {
    mockGetSummary.mockReset();
    mockAcceptAll.mockReset();
    mockConfirm.mockReset();
    mockShowSuccess.mockReset();
    mockShowError.mockReset();
    mockUpdateWindow.mockReset();
    mockFetchElection.mockReset();
    mockFetchMonitor.mockReset();
    mockFetchMonitor.mockResolvedValue(mockMonitor);
    mockFrontDeskOn.mockReset();
    mockFrontDeskOff.mockReset();
    mockMainOn.mockReset();
    mockMainOff.mockReset();
    mockJoinElection.mockReset();
    mockJoinElection.mockResolvedValue(null);
    mockRefreshMonitor.mockReset();
    mockRefreshMonitor.mockResolvedValue(copyMonitor({}, { totalBallots: 17 }));
    mockGetComputerCode.mockReset();
    mockGetComputerCode.mockReturnValue("");
    mockHandleApiError.mockReset();
    mockElection.electionGuid = "election-1";
    mockElection.onlineCloseIsEstimate = true;
    mockElection.useOnlineVoting = undefined;
    mockElection.onlineVotingSuspended = undefined;
    mockElection.onlineWhenOpen = undefined;
    mockElection.onlineWhenClose = undefined;
    mockMonitor.onlineVotingInfo.onlineVotingEnabled = true;
    mockMonitor.onlineVotingInfo.pendingOnlineBallots = 3;
    mockMonitor.onlineVotingInfo.submittedOnlineBallots = 2;
    mockMonitor.onlineVotingInfo.processingOnlineBallots = 1;
    mockMonitor.onlineVotingInfo.processedOnlineBallots = 1;
    mockMonitor.onlineVotingInfo.acceptAllRuns = [];
    mockMonitor.onlineVotingInfo.connectedOnlineVoterSessions = 2;
    mockMonitor.onlineVotingInfo.onlineVotingStart = new Date(
      Date.now() - 60 * 60 * 1000,
    ).toISOString();
    mockMonitor.onlineVotingInfo.onlineVotingEnd = new Date(
      Date.now() + 60 * 60 * 1000,
    ).toISOString();
    mockUpdateWindow.mockResolvedValue({
      electionGuid: "election-1",
      onlineCloseIsEstimate: false,
    });
  });

  async function mountPage() {
    const wrapper = mount(MonitoringDashboardPage, {
      global: {
        plugins: [i18n],
        stubs,
      },
    });
    await flushPromises();
    return wrapper;
  }

  it("refetches when a voter submits, without pressing Refresh", async () => {
    const wrapper = await mountPage();
    const handler = mockFrontDeskOn.mock.calls.find(
      (call) => call[0] === "onlineBallotsChanged",
    )?.[1] as ((id: string) => void) | undefined;
    expect(handler).toBeTypeOf("function");

    mockFetchMonitor.mockClear();
    mockFetchMonitor.mockResolvedValue(
      copyMonitor({ submittedOnlineBallots: 9, totalOnlineBallots: 10 }),
    );
    handler!("election-1");
    await flushPromises();

    expect(mockFetchMonitor).toHaveBeenCalledWith("election-1");
    expect(
      wrapper.find("[data-testid='submitted-online-ballots-count']").text(),
    ).toBe("9");
  });

  it("ignores online ballot changes for a different election", async () => {
    await mountPage();
    const handler = mockFrontDeskOn.mock.calls.find(
      (call) => call[0] === "onlineBallotsChanged",
    )?.[1] as (id: string) => void;
    mockFetchMonitor.mockClear();
    handler("other-election");
    await flushPromises();
    expect(mockFetchMonitor).not.toHaveBeenCalled();
  });

  it("polls while the monitor tab is visible and refreshes when it is shown again", async () => {
    vi.useFakeTimers({
      toFake: ["setInterval", "clearInterval", "setTimeout", "clearTimeout"],
    });
    try {
      const wrapper = await mountPage();
      mockFetchMonitor.mockClear();

      await vi.advanceTimersByTimeAsync(30_000);
      expect(mockFetchMonitor).toHaveBeenCalledWith("election-1");

      mockFetchMonitor.mockClear();
      Object.defineProperty(document, "visibilityState", {
        configurable: true,
        get: () => "hidden",
      });
      await vi.advanceTimersByTimeAsync(30_000);
      expect(mockFetchMonitor).not.toHaveBeenCalled();

      Object.defineProperty(document, "visibilityState", {
        configurable: true,
        get: () => "visible",
      });
      document.dispatchEvent(new Event("visibilitychange"));
      await flushPromises();
      expect(mockFetchMonitor).toHaveBeenCalledWith("election-1");

      wrapper.unmount();
      mockFetchMonitor.mockClear();
      document.dispatchEvent(new Event("visibilitychange"));
      await flushPromises();
      expect(mockFetchMonitor).not.toHaveBeenCalled();
    } finally {
      Object.defineProperty(document, "visibilityState", {
        configurable: true,
        get: () => "visible",
      });
      vi.useRealTimers();
    }
  });

  it("shows Accept all when there are pending online ballots", async () => {
    const wrapper = await mountPage();
    const button = wrapper.find("[data-testid='accept-all-online-ballots']");
    expect(button.exists()).toBe(true);
    expect(button.attributes("disabled")).toBeUndefined();
  });

  it("shows ballots-by-method counts without voter names", async () => {
    const wrapper = await mountPage();
    expect(wrapper.find("[data-testid='ballots-by-method']").exists()).toBe(
      true,
    );
    expect(wrapper.find("[data-testid='method-count-in-person']").text()).toBe(
      "4",
    );
    expect(wrapper.find("[data-testid='method-count-mailed']").text()).toBe(
      "2",
    );
    expect(
      wrapper.find("[data-testid='method-count-dropped-off']").text(),
    ).toBe("1");
    expect(wrapper.find("[data-testid='method-count-kiosk']").text()).toBe("1");
    expect(wrapper.find("[data-testid='method-count-online']").text()).toBe(
      "3",
    );
    expect(wrapper.text()).not.toContain("Ada");
  });

  it("disables Accept all when nothing is pending", async () => {
    mockMonitor.onlineVotingInfo.pendingOnlineBallots = 0;
    const wrapper = await mountPage();
    const button = wrapper.find("[data-testid='accept-all-online-ballots']");
    expect(button.attributes("disabled")).toBeDefined();
  });

  it("shows the Accept-all record when runs exist", async () => {
    mockMonitor.onlineVotingInfo.acceptAllRuns = [
      {
        when: "2026-09-02T12:00:00.000Z",
        acceptedByUserId: "teller-1",
        acceptedBy: "Jane Teller",
        pendingBefore: 3,
        acceptedBefore: 1,
        pendingAfter: 0,
        acceptedAfter: 4,
      },
    ];
    const wrapper = await mountPage();
    expect(wrapper.find("[data-testid='accept-all-history']").exists()).toBe(
      true,
    );
    expect(
      wrapper.find("[data-testid='accept-all-history-empty']").exists(),
    ).toBe(false);
  });

  it("does not label Submitted-only as Pending", async () => {
    const wrapper = await mountPage();
    const submittedLabel = i18n.global.t(
      "monitoring.onlineBallots.status.Submitted",
    );
    const pendingLabel = i18n.global.t("monitoring.pendingOnlineBallots");

    expect(pendingLabel).toBe("Pending");
    expect(submittedLabel).toBe("Still changeable");
    expect(submittedLabel).not.toBe(pendingLabel);
    expect(
      wrapper.find("[data-testid='online-ballot-status-breakdown']").exists(),
    ).toBe(true);
  });

  it("shows Submitted, Processing, and Accepted counts without voter names", async () => {
    const wrapper = await mountPage();
    const breakdown = wrapper.find(
      "[data-testid='online-ballot-status-breakdown']",
    );

    expect(breakdown.exists()).toBe(true);
    expect(
      wrapper.find("[data-testid='submitted-online-ballots-count']").text(),
    ).toBe("2");
    expect(
      wrapper.find("[data-testid='processing-online-ballots-count']").text(),
    ).toBe("1");
    expect(
      wrapper.find("[data-testid='accepted-online-ballots-count']").text(),
    ).toBe("1");
    expect(wrapper.text()).not.toContain("Ada");
    expect(wrapper.text()).not.toContain("Bea");
    expect(wrapper.text()).not.toContain("Cara");
    expect(wrapper.text()).not.toContain("personName");
    expect(
      wrapper.find("[data-testid='connected-online-voter-sessions']").exists(),
    ).toBe(true);
    expect(
      wrapper
        .find("[data-testid='connected-online-voter-sessions-count']")
        .text(),
    ).toBe("2");
    expect(
      wrapper.find("[data-testid='pending-online-ballots-table']").exists(),
    ).toBe(false);
    expect(
      wrapper.find("[data-testid='accepted-online-ballots-table']").exists(),
    ).toBe(false);
  });

  it("still shows the status breakdown when every count is zero", async () => {
    mockMonitor.onlineVotingInfo.pendingOnlineBallots = 0;
    mockMonitor.onlineVotingInfo.submittedOnlineBallots = 0;
    mockMonitor.onlineVotingInfo.processingOnlineBallots = 0;
    mockMonitor.onlineVotingInfo.processedOnlineBallots = 0;
    mockMonitor.onlineVotingInfo.totalOnlineBallots = 0;
    const wrapper = await mountPage();
    expect(
      wrapper.find("[data-testid='online-ballot-status-breakdown']").exists(),
    ).toBe(true);
    expect(
      wrapper.find("[data-testid='submitted-online-ballots-count']").text(),
    ).toBe("0");
    expect(
      wrapper.find("[data-testid='accepted-online-ballots-count']").text(),
    ).toBe("0");
  });

  it("shows anonymous ballot-page session count, not names or building-a-ballot", async () => {
    mockMonitor.onlineVotingInfo.connectedOnlineVoterSessions = 4;
    const wrapper = await mountPage();

    expect(
      wrapper
        .find("[data-testid='connected-online-voter-sessions-count']")
        .text(),
    ).toBe("4");
    expect(wrapper.text()).toContain("Ballot-page sessions");
    expect(wrapper.text()).toContain("composing is not stored until submit");
    expect(wrapper.text()).not.toContain("Ada");
    expect(wrapper.text()).not.toContain("alice@");
    expect(wrapper.text()).not.toContain("building a ballot");
  });

  it("shows an empty Accept-all record when there are no runs", async () => {
    mockMonitor.onlineVotingInfo.acceptAllRuns = [];
    const wrapper = await mountPage();
    expect(
      wrapper.find("[data-testid='accept-all-history-empty']").exists(),
    ).toBe(true);
    expect(wrapper.find("[data-testid='accept-all-history']").exists()).toBe(
      false,
    );
  });

  it("loads a summary and confirms before accepting", async () => {
    mockGetSummary.mockResolvedValue({ pendingCount: 3, processedCount: 1 });
    mockConfirm.mockResolvedValue("confirm");
    mockAcceptAll.mockResolvedValue({
      success: true,
      acceptedCount: 3,
      messageKey: "monitoring.acceptAll.complete",
    });
    mockFetchMonitor
      .mockReset()
      .mockResolvedValueOnce(copyMonitor())
      .mockResolvedValueOnce(
        copyMonitor({
          pendingOnlineBallots: 0,
          submittedOnlineBallots: 0,
          processingOnlineBallots: 0,
          processedOnlineBallots: 4,
          totalOnlineBallots: 4,
        }),
      );

    const wrapper = await mountPage();
    expect(
      wrapper.find("[data-testid='submitted-online-ballots-count']").text(),
    ).toBe("2");
    expect(
      wrapper.find("[data-testid='accepted-online-ballots-count']").text(),
    ).toBe("1");

    await wrapper
      .find("[data-testid='accept-all-online-ballots']")
      .trigger("click");
    await flushPromises();

    expect(mockGetSummary).toHaveBeenCalledWith("election-1");
    expect(mockConfirm).toHaveBeenCalled();
    const confirmMessage = String(mockConfirm.mock.calls[0]?.[0] ?? "");
    expect(confirmMessage).toContain("3");
    expect(mockAcceptAll).toHaveBeenCalledWith("election-1");
    expect(mockShowSuccess).toHaveBeenCalled();
    expect(mockFetchMonitor).toHaveBeenCalledTimes(2);
    expect(
      wrapper.find("[data-testid='submitted-online-ballots-count']").text(),
    ).toBe("0");
    expect(
      wrapper.find("[data-testid='processing-online-ballots-count']").text(),
    ).toBe("0");
    expect(
      wrapper.find("[data-testid='accepted-online-ballots-count']").text(),
    ).toBe("4");
    expect(
      wrapper
        .find("[data-testid='accept-all-online-ballots']")
        .attributes("disabled"),
    ).toBeDefined();
  });

  it("does not accept when the teller cancels the confirmation", async () => {
    mockGetSummary.mockResolvedValue({ pendingCount: 3, processedCount: 1 });
    mockConfirm.mockRejectedValue("cancel");

    const wrapper = await mountPage();
    await wrapper
      .find("[data-testid='accept-all-online-ballots']")
      .trigger("click");
    await flushPromises();

    expect(mockAcceptAll).not.toHaveBeenCalled();
  });

  it("surfaces 409 inProgress from the hey-api throwOnError body", async () => {
    mockGetSummary.mockResolvedValue({ pendingCount: 3, processedCount: 1 });
    mockConfirm.mockResolvedValue("confirm");
    mockAcceptAll.mockRejectedValue({
      messageKey: "monitoring.acceptAll.inProgress",
      alreadyInProgress: true,
    });

    const wrapper = await mountPage();
    await wrapper
      .find("[data-testid='accept-all-online-ballots']")
      .trigger("click");
    await flushPromises();

    expect(mockShowError).toHaveBeenCalledWith(
      "Another Accept all is already running for this election.",
    );
    expect(mockShowSuccess).not.toHaveBeenCalled();
  });

  it("surfaces 400 finalized from the hey-api throwOnError body", async () => {
    mockGetSummary.mockResolvedValue({ pendingCount: 3, processedCount: 1 });
    mockConfirm.mockResolvedValue("confirm");
    mockAcceptAll.mockRejectedValue({
      messageKey: "monitoring.acceptAll.finalized",
    });

    const wrapper = await mountPage();
    await wrapper
      .find("[data-testid='accept-all-online-ballots']")
      .trigger("click");
    await flushPromises();

    expect(mockShowError).toHaveBeenCalledWith(
      "Cannot accept online ballots after the election is finalized.",
    );
    expect(mockShowSuccess).not.toHaveBeenCalled();
  });

  it("still reads messageKey from axios-shaped response.data when present", async () => {
    mockGetSummary.mockResolvedValue({ pendingCount: 3, processedCount: 1 });
    mockConfirm.mockResolvedValue("confirm");
    mockAcceptAll.mockRejectedValue({
      response: {
        data: { messageKey: "monitoring.acceptAll.inProgress" },
      },
    });

    const wrapper = await mountPage();
    await wrapper
      .find("[data-testid='accept-all-online-ballots']")
      .trigger("click");
    await flushPromises();

    expect(mockShowError).toHaveBeenCalledWith(
      "Another Accept all is already running for this election.",
    );
  });

  it("keeps Accept all and the close control when the host does not support online voting", async () => {
    primeOnlineVotingGateForTests({ loaded: true, supported: false });
    const wrapper = await mountPage();

    expect(
      wrapper.find("[data-testid='accept-all-online-ballots']").exists(),
    ).toBe(true);
    expect(wrapper.find("[data-testid='method-count-kiosk']").exists()).toBe(
      true,
    );
    expect(wrapper.find("[data-testid='method-count-online']").exists()).toBe(
      true,
    );
    expect(
      wrapper.find("[data-testid='close-online-voting-now']").exists(),
    ).toBe(true);
    expect(
      wrapper.find("[data-testid='open-online-voting-5-minutes']").exists(),
    ).toBe(false);
    expect(
      wrapper.find("[data-testid='schedule-close-online-5-minutes']").exists(),
    ).toBe(false);
  });

  it("hides an empty online panel when the host does not support online voting", async () => {
    primeOnlineVotingGateForTests({ loaded: true, supported: false });
    mockMonitor.onlineVotingInfo.pendingOnlineBallots = 0;
    mockMonitor.onlineVotingInfo.onlineVotingEnabled = false;
    mockMonitor.ballotsByMethod = {
      inPerson: 4,
      mailed: 2,
      droppedOff: 1,
      kiosk: 1,
      online: 0,
    };
    mockFetchMonitor.mockResolvedValue(copyMonitor());
    const wrapper = await mountPage();

    expect(
      wrapper.find("[data-testid='accept-all-online-ballots']").exists(),
    ).toBe(false);
    expect(wrapper.find("[data-testid='method-count-online']").exists()).toBe(
      false,
    );
    expect(wrapper.find("[data-testid='method-count-kiosk']").exists()).toBe(
      true,
    );
    mockMonitor.ballotsByMethod = {
      inPerson: 4,
      mailed: 2,
      droppedOff: 1,
      kiosk: 1,
      online: 3,
    };
  });

  it("keeps the online panel when the election is restricted and nothing is pending", async () => {
    primeOnlineVotingGateForTests({ loaded: true, supported: true });
    mockElection.useOnlineVoting = true;
    mockElection.onlineVotingSuspended = true;
    mockElection.onlineWhenOpen = undefined;
    mockElection.onlineWhenClose = undefined;
    mockMonitor.onlineVotingInfo.pendingOnlineBallots = 0;
    mockMonitor.onlineVotingInfo.totalOnlineBallots = 0;
    mockMonitor.onlineVotingInfo.onlineVotingEnabled = false;
    mockMonitor.ballotsByMethod = {
      inPerson: 4,
      mailed: 2,
      droppedOff: 1,
      kiosk: 1,
      online: 0,
    };
    mockFetchMonitor.mockResolvedValue(copyMonitor());
    const wrapper = await mountPage();

    expect(wrapper.find("[data-testid='method-count-online']").exists()).toBe(
      true,
    );
    expect(
      wrapper.find("[data-testid='accept-all-online-ballots']").exists(),
    ).toBe(true);
    expect(
      wrapper.find("[data-testid='open-online-voting-5-minutes']").exists(),
    ).toBe(false);
    mockMonitor.onlineVotingInfo.totalOnlineBallots = 4;
    mockMonitor.ballotsByMethod = {
      inPerson: 4,
      mailed: 2,
      droppedOff: 1,
      kiosk: 1,
      online: 3,
    };
  });
});

describe("MonitoringDashboardPage close countdown", () => {
  beforeEach(() => {
    mockUpdateWindow.mockReset();
    mockShowSuccess.mockReset();
    mockFetchMonitor.mockReset();
    mockFetchMonitor.mockResolvedValue(mockMonitor);
    mockHandleApiError.mockReset();
    mockElection.electionGuid = "election-1";
    mockElection.onlineCloseIsEstimate = true;
    mockElection.useOnlineVoting = undefined;
    mockElection.onlineVotingSuspended = undefined;
    mockElection.onlineWhenOpen = undefined;
    mockElection.onlineWhenClose = undefined;
    mockMonitor.onlineVotingInfo.onlineVotingEnabled = true;
    mockMonitor.onlineVotingInfo.onlineVotingStart = new Date(
      Date.now() - 60 * 60 * 1000,
    ).toISOString();
    mockMonitor.onlineVotingInfo.onlineVotingEnd = new Date(
      Date.now() + 60 * 60 * 1000,
    ).toISOString();
    mockUpdateWindow.mockResolvedValue({
      electionGuid: "election-1",
      onlineCloseIsEstimate: false,
    });
  });

  async function mountPage() {
    const wrapper = mount(MonitoringDashboardPage, {
      global: {
        plugins: [i18n],
        stubs,
      },
    });
    await flushPromises();
    return wrapper;
  }

  it("shows expected close wording and schedule/close buttons while open", async () => {
    const wrapper = await mountPage();
    expect(
      wrapper.find("[data-testid='online-close-countdown']").exists(),
    ).toBe(true);
    expect(wrapper.find("[data-testid='online-close-status']").text()).toBe(
      "Open",
    );
    expect(wrapper.find("[data-testid='online-close-line']").text()).toMatch(
      /Expected to close/i,
    );
    expect(wrapper.find("[data-testid='online-close-clock']").exists()).toBe(
      false,
    );
    expect(
      wrapper.find("[data-testid='schedule-close-online-5-minutes']").exists(),
    ).toBe(true);
    expect(
      wrapper.find("[data-testid='close-online-voting-now']").exists(),
    ).toBe(true);
    expect(
      wrapper.find("[data-testid='open-online-voting-5-minutes']").exists(),
    ).toBe(false);
  });

  it("shows firm Will close wording when the close is not an estimate", async () => {
    mockElection.onlineCloseIsEstimate = false;
    const wrapper = await mountPage();
    expect(wrapper.find("[data-testid='online-close-line']").text()).toMatch(
      /Will close/i,
    );
  });

  it("shows a ticking remaining clock in the last 5 minutes", async () => {
    mockMonitor.onlineVotingInfo.onlineVotingEnd = new Date(
      Date.now() + 4 * 60 * 1000 + 20 * 1000,
    ).toISOString();
    const wrapper = await mountPage();
    const clock = wrapper.find("[data-testid='online-close-clock']");
    expect(clock.exists()).toBe(true);
    expect(clock.text()).toMatch(/4:\d{2} remaining/);
    expect(wrapper.find("[data-testid='online-close-status']").text()).toBe(
      "Closing soon",
    );
    expect(
      wrapper.find("[data-testid='online-close-countdown']").classes(),
    ).toContain("is-closing-soon");
  });

  it("does not repeat setup-enabled wording when the window is already open", async () => {
    const wrapper = await mountPage();
    expect(wrapper.text()).not.toContain("Online voting is enabled");
    expect(wrapper.text()).not.toContain("Online voting is Open");
    expect(
      wrapper.find("[data-testid='online-voting-enabled-tag']").exists(),
    ).toBe(false);
  });

  it("shows disabled setup state without hiding window controls", async () => {
    mockMonitor.onlineVotingInfo.onlineVotingEnabled = false;
    mockMonitor.onlineVotingInfo.onlineVotingEnd = new Date(
      Date.now() - 60 * 1000,
    ).toISOString();
    const wrapper = await mountPage();
    expect(
      wrapper.find("[data-testid='online-voting-enabled-tag']").text(),
    ).toBe("Online voting is disabled");
    expect(
      wrapper.find("[data-testid='open-online-voting-5-minutes']").exists(),
    ).toBe(true);
  });

  it("shows Open for 5 minutes when the window is already closed", async () => {
    mockMonitor.onlineVotingInfo.onlineVotingEnd = new Date(
      Date.now() - 60 * 1000,
    ).toISOString();
    const wrapper = await mountPage();
    expect(wrapper.find("[data-testid='online-close-status']").text()).toBe(
      "Closed",
    );
    expect(
      wrapper.find("[data-testid='open-online-voting-5-minutes']").exists(),
    ).toBe(true);
    expect(
      wrapper.find("[data-testid='schedule-close-online-5-minutes']").exists(),
    ).toBe(false);
  });

  it("uses the election window when the monitor flag still says an open time is enough", async () => {
    mockElection.useOnlineVoting = true;
    mockElection.onlineWhenOpen = new Date(
      Date.now() - 60 * 60 * 1000,
    ).toISOString();
    mockElection.onlineWhenClose = new Date(
      Date.now() - 60 * 1000,
    ).toISOString();
    mockMonitor.onlineVotingInfo.onlineVotingEnabled = true;
    const wrapper = await mountPage();
    expect(
      wrapper.find("[data-testid='online-voting-enabled-tag']").text(),
    ).toBe("Online voting is disabled");
    expect(wrapper.find("[data-testid='online-close-status']").text()).toBe(
      "Closed",
    );
  });

  it("crosses the open and close instants while the election stays loaded", async () => {
    vi.useFakeTimers();
    try {
      const start = new Date("2026-09-09T12:00:00.000Z");
      vi.setSystemTime(start);
      const open = new Date(start.getTime() + 1000).toISOString();
      const close = new Date(
        start.getTime() + 1000 + 6 * 60 * 1000,
      ).toISOString();
      mockElection.useOnlineVoting = true;
      mockElection.onlineWhenOpen = open;
      mockElection.onlineWhenClose = close;
      // Stale payload flag stays on. The loaded election and the tick decide.
      mockMonitor.onlineVotingInfo.onlineVotingEnabled = true;
      mockMonitor.onlineVotingInfo.onlineVotingStart = open;
      mockMonitor.onlineVotingInfo.onlineVotingEnd = close;

      const wrapper = await mountPage();
      expect(
        wrapper.find("[data-testid='online-voting-enabled-tag']").text(),
      ).toBe("Online voting is disabled");
      expect(wrapper.find("[data-testid='online-close-status']").text()).toBe(
        "Closed",
      );

      await vi.advanceTimersByTimeAsync(1000);
      await flushPromises();
      expect(
        wrapper.find("[data-testid='online-voting-enabled-tag']").exists(),
      ).toBe(false);
      expect(wrapper.find("[data-testid='online-close-status']").text()).toBe(
        "Open",
      );

      await vi.advanceTimersByTimeAsync(6 * 60 * 1000);
      await flushPromises();
      expect(
        wrapper.find("[data-testid='online-voting-enabled-tag']").text(),
      ).toBe("Online voting is disabled");
      expect(wrapper.find("[data-testid='online-close-status']").text()).toBe(
        "Closed",
      );

      wrapper.unmount();
    } finally {
      vi.useRealTimers();
    }
  });

  it("uses the election window when the monitor flag is only the setup switch", async () => {
    mockElection.useOnlineVoting = true;
    mockElection.onlineWhenOpen = new Date(
      Date.now() - 60 * 60 * 1000,
    ).toISOString();
    mockElection.onlineWhenClose = new Date(
      Date.now() + 60 * 60 * 1000,
    ).toISOString();
    mockMonitor.onlineVotingInfo.onlineVotingEnabled = false;
    const wrapper = await mountPage();
    expect(
      wrapper.find("[data-testid='online-voting-enabled-tag']").exists(),
    ).toBe(false);
    expect(wrapper.find("[data-testid='online-close-status']").text()).toBe(
      "Open",
    );
  });

  it("schedules a firm close 5 minutes from now", async () => {
    const before = Date.now();
    const wrapper = await mountPage();
    await wrapper
      .find("[data-testid='schedule-close-online-5-minutes']")
      .trigger("click");
    await flushPromises();
    const after = Date.now();

    expect(mockUpdateWindow).toHaveBeenCalledTimes(1);
    const [, options] = mockUpdateWindow.mock.calls[0] as [
      string,
      {
        onlineWhenClose: string;
        onlineCloseIsEstimate: boolean;
      },
    ];
    expect(options.onlineCloseIsEstimate).toBe(false);
    const closeMs = new Date(options.onlineWhenClose).getTime();
    expect(closeMs).toBeGreaterThanOrEqual(before + 5 * 60 * 1000 - 50);
    expect(closeMs).toBeLessThanOrEqual(after + 5 * 60 * 1000 + 50);
    expect(mockShowSuccess).toHaveBeenCalled();
  });

  it("closes now by setting the close time in the past", async () => {
    const before = Date.now();
    const wrapper = await mountPage();
    await wrapper
      .find("[data-testid='close-online-voting-now']")
      .trigger("click");
    await flushPromises();

    const [, options] = mockUpdateWindow.mock.calls[0] as [
      string,
      {
        onlineWhenClose: string;
        onlineCloseIsEstimate: boolean;
      },
    ];
    expect(options.onlineCloseIsEstimate).toBe(true);
    expect(new Date(options.onlineWhenClose).getTime()).toBeLessThan(before);
  });

  it("applies MonitorUpdated for this election", async () => {
    const wrapper = await mountPage();
    const registration = mockMainOn.mock.calls.find(
      (call) => call[0] === "MonitorUpdated",
    );
    expect(registration).toBeTruthy();
    expect(mockJoinElection).toHaveBeenCalledWith("election-1");
    const handler = registration![1] as (data: MonitorInfoDto) => void;
    handler(copyMonitor({}, { totalBallots: 42 }));
    await flushPromises();
    expect(wrapper.text()).toContain("42");
  });

  it("ignores MonitorUpdated for another election", async () => {
    const wrapper = await mountPage();
    const handler = mockMainOn.mock.calls.find(
      (call) => call[0] === "MonitorUpdated",
    )![1] as (data: MonitorInfoDto) => void;
    handler(
      copyMonitor({}, { electionGuid: "other-election", totalBallots: 99 }),
    );
    await flushPromises();
    expect(wrapper.text()).toContain("10");
    expect(wrapper.text()).not.toContain("99");
  });

  it("refresh without a computer code reloads and does not post", async () => {
    const wrapper = await mountPage();
    const loads = mockFetchMonitor.mock.calls.length;
    await wrapper.find("button").trigger("click");
    await flushPromises();
    expect(mockRefreshMonitor).not.toHaveBeenCalled();
    expect(mockFetchMonitor.mock.calls.length).toBe(loads + 1);
  });

  it("refresh with a computer code posts that code", async () => {
    mockGetComputerCode.mockReturnValue("A");
    const wrapper = await mountPage();
    const loads = mockFetchMonitor.mock.calls.length;
    await wrapper.find("button").trigger("click");
    await flushPromises();
    expect(mockRefreshMonitor).toHaveBeenCalledWith("election-1", "A");
    expect(mockFetchMonitor.mock.calls.length).toBe(loads);
    expect(wrapper.text()).toContain("17");
  });
});

describe("MonitoringDashboardPage initial load", () => {
  beforeEach(() => {
    mockFetchMonitor.mockReset();
    mockFetchMonitor.mockResolvedValue(mockMonitor);
    mockFetchElection.mockReset();
    mockHandleApiError.mockReset();
    mockElection.electionGuid = "election-1";
    mockGetComputerCode.mockReset();
    mockGetComputerCode.mockReturnValue("");
  });

  function mountPending() {
    return mount(MonitoringDashboardPage, {
      global: {
        plugins: [i18n],
        stubs,
      },
    });
  }

  it("shows the loading skeleton instead of no data while the first request is pending", async () => {
    mockFetchMonitor.mockReturnValue(new Promise(() => {}));
    const wrapper = mountPending();
    await flushPromises();

    expect(wrapper.find("[data-testid='monitor-loading']").exists()).toBe(true);
    expect(wrapper.find("[data-testid='monitor-empty']").exists()).toBe(false);
    expect(wrapper.text()).not.toContain("No monitor data");
  });

  it("loads monitor data without waiting for the election fetch", async () => {
    mockElection.electionGuid = "other";
    mockFetchElection.mockReturnValue(new Promise(() => {}));

    const wrapper = mountPending();
    await flushPromises();

    expect(mockFetchMonitor).toHaveBeenCalledWith("election-1");
    expect(wrapper.find("[data-testid='method-count-in-person']").text()).toBe(
      "4",
    );
    expect(wrapper.find("[data-testid='monitor-empty']").exists()).toBe(false);
  });

  it("retries a failed monitor load instead of showing no data", async () => {
    vi.useFakeTimers({
      toFake: ["setInterval", "clearInterval", "setTimeout", "clearTimeout"],
    });
    try {
      mockFetchMonitor
        .mockReset()
        .mockRejectedValueOnce(new Error("offline"))
        .mockResolvedValue(mockMonitor);

      const wrapper = mountPending();
      await flushPromises();

      expect(wrapper.find("[data-testid='monitor-loading']").exists()).toBe(
        true,
      );
      expect(wrapper.find("[data-testid='monitor-empty']").exists()).toBe(
        false,
      );
      expect(wrapper.find("[data-testid='monitor-load-error']").exists()).toBe(
        false,
      );
      expect(mockHandleApiError).not.toHaveBeenCalled();

      await vi.advanceTimersByTimeAsync(400);
      await flushPromises();

      expect(mockFetchMonitor).toHaveBeenCalledTimes(2);
      expect(
        wrapper.find("[data-testid='method-count-in-person']").text(),
      ).toBe("4");
      expect(wrapper.find("[data-testid='monitor-empty']").exists()).toBe(
        false,
      );
      wrapper.unmount();
    } finally {
      vi.useRealTimers();
    }
  });

  it("shows an error instead of no data when every monitor load fails", async () => {
    vi.useFakeTimers({
      toFake: ["setInterval", "clearInterval", "setTimeout", "clearTimeout"],
    });
    try {
      mockFetchMonitor.mockReset().mockRejectedValue(new Error("offline"));

      const wrapper = mountPending();
      await vi.advanceTimersByTimeAsync(400 + 1200 + 2500);
      await flushPromises();

      expect(wrapper.find("[data-testid='monitor-empty']").exists()).toBe(
        false,
      );
      expect(wrapper.find("[data-testid='monitor-load-error']").exists()).toBe(
        true,
      );
      expect(
        wrapper
          .get("[data-testid='monitor-load-error'] [title]")
          .attributes("title"),
      ).toBe("Something went wrong");
      expect(mockHandleApiError).toHaveBeenCalledTimes(1);
      wrapper.unmount();
    } finally {
      vi.useRealTimers();
    }
  });

  it("retries a failed election fetch so the sidebar can leave its skeleton", async () => {
    vi.useFakeTimers({
      toFake: ["setInterval", "clearInterval", "setTimeout", "clearTimeout"],
    });
    try {
      mockElection.electionGuid = "other";
      mockFetchElection
        .mockRejectedValueOnce(new Error("offline"))
        .mockImplementation(async () => {
          mockElection.electionGuid = "election-1";
        });

      const wrapper = mountPending();
      await flushPromises();
      expect(mockFetchElection).toHaveBeenCalledTimes(1);
      expect(mockFetchElection).toHaveBeenCalledWith("election-1");

      await vi.advanceTimersByTimeAsync(400);
      await flushPromises();

      expect(mockFetchElection).toHaveBeenCalledTimes(2);
      wrapper.unmount();
    } finally {
      mockElection.electionGuid = "election-1";
      vi.useRealTimers();
    }
  });

  it("drops a monitor payload for a different election", async () => {
    mockFetchMonitor
      .mockResolvedValueOnce(
        copyMonitor({}, { electionGuid: "other-election", totalBallots: 99 }),
      )
      .mockReturnValue(new Promise(() => {}));

    const wrapper = mountPending();
    await flushPromises();

    expect(wrapper.text()).not.toContain("99");
    expect(
      wrapper.find("[data-testid='method-count-in-person']").exists(),
    ).toBe(false);
    expect(wrapper.find("[data-testid='monitor-loading']").exists()).toBe(true);
    wrapper.unmount();
  });

  it("reloads when the route election changes and ignores a late response", async () => {
    let resolveFirst: (value: MonitorInfoDto) => void = () => {};
    mockFetchMonitor.mockImplementation((guid: string) => {
      if (guid === "election-1") {
        return new Promise<MonitorInfoDto>((resolve) => {
          resolveFirst = resolve;
        });
      }
      return Promise.resolve(
        copyMonitor({}, { electionGuid: guid, totalBallots: 42 }),
      );
    });

    const wrapper = mountPending();
    await flushPromises();
    expect(mockFetchMonitor).toHaveBeenCalledWith("election-1");

    routeBox.route!.params.id = "election-2";
    await flushPromises();

    expect(mockFetchMonitor).toHaveBeenCalledWith("election-2");
    expect(wrapper.text()).toContain("42");

    resolveFirst(
      copyMonitor({}, { electionGuid: "election-1", totalBallots: 77 }),
    );
    await flushPromises();

    expect(wrapper.text()).toContain("42");
    expect(wrapper.text()).not.toContain("77");
    wrapper.unmount();
  });

  it("does not show the load error when a visibility reload fails during a retry wait", async () => {
    vi.useFakeTimers({
      toFake: ["setInterval", "clearInterval", "setTimeout", "clearTimeout"],
    });
    try {
      mockFetchMonitor.mockReset().mockRejectedValue(new Error("offline"));
      const wrapper = mountPending();
      await flushPromises();

      expect(wrapper.find("[data-testid='monitor-loading']").exists()).toBe(
        true,
      );
      expect(wrapper.find("[data-testid='monitor-load-error']").exists()).toBe(
        false,
      );

      Object.defineProperty(document, "visibilityState", {
        configurable: true,
        get: () => "hidden",
      });
      document.dispatchEvent(new Event("visibilitychange"));
      Object.defineProperty(document, "visibilityState", {
        configurable: true,
        get: () => "visible",
      });
      document.dispatchEvent(new Event("visibilitychange"));
      await flushPromises();

      expect(wrapper.find("[data-testid='monitor-load-error']").exists()).toBe(
        false,
      );
      expect(wrapper.find("[data-testid='monitor-empty']").exists()).toBe(
        false,
      );
      expect(wrapper.find("[data-testid='monitor-loading']").exists()).toBe(
        true,
      );
      wrapper.unmount();
    } finally {
      Object.defineProperty(document, "visibilityState", {
        configurable: true,
        get: () => "visible",
      });
      vi.useRealTimers();
    }
  });
});
