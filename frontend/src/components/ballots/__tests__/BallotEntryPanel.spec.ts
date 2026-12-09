import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { createI18n } from "vue-i18n";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { BallotDto } from "@/types/Ballot";
import type { ElectionDto } from "@/types";
import BallotEntryPanel from "../BallotEntryPanel.vue";

const mockBallot: BallotDto = {
  ballotGuid: "ballot-1",
  locationGuid: "loc-1",
  locationName: "Main Hall",
  computerCode: "AA",
  ballotCode: "A1",
  ballotNumAtComputer: 1,
  statusCode: "Ok",
  teller1: "StoredOnBallot",
  teller2: "AlsoStored",
  voteCount: 0,
  votes: [],
};

const mockElection = {
  electionGuid: "elec-1",
  numberToElect: 9,
} as ElectionDto;

const mockBallotStore = {
  currentBallot: mockBallot as BallotDto | null,
  fetchBallotById: vi.fn(),
  updateBallot: vi.fn(),
  initializeSignalR: vi.fn(),
  joinElection: vi.fn(),
  leaveElection: vi.fn(),
  createVote: vi.fn(),
  updateVote: vi.fn(),
  deleteVote: vi.fn(),
  reorderVotes: vi.fn(),
};

const mockElectionStore = {
  currentElection: mockElection,
  fetchElectionById: vi.fn(),
};

const mockPeopleStore = {
  initializeSignalR: vi.fn(),
  joinElection: vi.fn(),
  leaveElection: vi.fn(),
  onPersonUpdated: vi.fn(() => () => undefined),
};

const mockLocationStore = vi.hoisted(() => ({
  locations: [] as Array<{
    locationGuid: string;
    name?: string | null;
    locationType?: string | null;
  }>,
  fetchLocations: vi.fn(),
}));

vi.mock("@/stores/ballotStore", () => ({
  useBallotStore: () => mockBallotStore,
}));

vi.mock("@/stores/locationStore", () => ({
  useLocationStore: () => mockLocationStore,
}));

vi.mock("@/stores/electionStore", () => ({
  useElectionStore: () => mockElectionStore,
}));

vi.mock("@/stores/peopleStore", () => ({
  usePeopleStore: () => mockPeopleStore,
}));

vi.mock("@/composables/useNotifications", () => ({
  useNotifications: () => ({
    showSuccessMessage: vi.fn(),
    showErrorMessage: vi.fn(),
    showInfoMessage: vi.fn(),
  }),
}));

vi.mock("../InlineBallotEntry.vue", () => ({
  default: {
    name: "InlineBallotEntry",
    template: '<div data-testid="inline-ballot-entry"></div>',
    props: ["electionGuid", "ballot", "requiredVotes", "hasKeyboardTeller"],
  },
}));

const i18n = createI18n({
  legacy: false,
  locale: "en",
  messages: {
    en: {
      ballots: {
        location: "Location",
        computer: "Computer",
        teller1: "Teller 1",
        teller2: "Teller 2",
        loadError: "Failed to load",
      },
      locations: {
        typeOnline: "Online",
      },
    },
  },
});

function mountPanel(extraProps: Record<string, unknown> = {}) {
  return mount(BallotEntryPanel, {
    props: {
      electionGuid: "elec-1",
      ballotGuid: "ballot-1",
      ...extraProps,
    },
    global: {
      plugins: [i18n, createPinia()],
      stubs: {
        ElSkeleton: { template: '<div class="el-skeleton"></div>' },
        ElDescriptions: {
          template: "<div class='el-descriptions'><slot /></div>",
        },
        ElDescriptionsItem: {
          props: ["label"],
          template:
            '<div class="el-descriptions-item"><span class="item-label">{{ label }}</span><slot /></div>',
        },
      },
    },
  });
}

describe("BallotEntryPanel metadata", () => {
  beforeEach(() => {
    localStorage.clear();
    setActivePinia(createPinia());
    mockBallotStore.currentBallot = { ...mockBallot };
    mockBallotStore.fetchBallotById.mockResolvedValue(mockBallot);
    mockBallotStore.updateBallot.mockResolvedValue(mockBallot);
    mockBallotStore.initializeSignalR.mockResolvedValue(undefined);
    mockBallotStore.joinElection.mockResolvedValue(undefined);
    mockBallotStore.leaveElection.mockResolvedValue(undefined);
    mockElectionStore.fetchElectionById.mockResolvedValue(mockElection);
    mockPeopleStore.initializeSignalR.mockResolvedValue(undefined);
    mockPeopleStore.joinElection.mockResolvedValue(undefined);
    mockPeopleStore.leaveElection.mockResolvedValue(undefined);
    mockLocationStore.locations = [];
    mockLocationStore.fetchLocations.mockReset();
    mockLocationStore.fetchLocations.mockResolvedValue(undefined);
  });

  it("loads locations when the ballot location is not already in the store", async () => {
    mountPanel();
    await flushPromises();

    expect(mockLocationStore.fetchLocations).toHaveBeenCalledWith("elec-1");
  });

  it("shows the localized Online label when the location type is in the store", async () => {
    mockLocationStore.locations = [
      {
        locationGuid: "loc-1",
        name: "Main Hall",
        locationType: "Online",
      },
    ];

    const wrapper = mountPanel();
    await flushPromises();

    expect(mockLocationStore.fetchLocations).not.toHaveBeenCalled();
    expect(wrapper.text()).toContain("Online");
    expect(wrapper.text()).not.toContain("Main Hall");
  });

  it("does not refetch or rewrite a ballot that already has these tellers", async () => {
    localStorage.setItem("tallyj.activeTeller1", "StoredOnBallot");
    localStorage.setItem("tallyj.activeTeller2", "AlsoStored");
    mockLocationStore.locations = [
      {
        locationGuid: "loc-1",
        name: "Main Hall",
        locationType: "Manual",
      },
    ];

    mountPanel();
    await flushPromises();

    expect(mockBallotStore.fetchBallotById).not.toHaveBeenCalled();
    expect(mockElectionStore.fetchElectionById).not.toHaveBeenCalled();
    expect(mockBallotStore.updateBallot).not.toHaveBeenCalled();
  });

  it("shows the entered ballot before the people hub join finishes", async () => {
    let releaseJoin: () => void = () => undefined;
    mockPeopleStore.joinElection.mockImplementation(
      () =>
        new Promise<void>((resolve) => {
          releaseJoin = resolve;
        }),
    );
    mockLocationStore.locations = [
      {
        locationGuid: "loc-1",
        name: "Main Hall",
        locationType: "Manual",
      },
    ];

    const wrapper = mountPanel();
    await wrapper.vm.$nextTick();

    expect(wrapper.find('[data-testid="inline-ballot-entry"]').exists()).toBe(
      true,
    );
    expect(wrapper.find(".el-skeleton").exists()).toBe(false);
    releaseJoin();
    await flushPromises();
  });

  it("does not subscribe to person updates after the panel is closed", async () => {
    let releaseJoin: () => void = () => undefined;
    mockPeopleStore.onPersonUpdated.mockClear();
    mockPeopleStore.joinElection.mockImplementation(
      () =>
        new Promise<void>((resolve) => {
          releaseJoin = resolve;
        }),
    );

    const wrapper = mountPanel({ managePeopleSignalR: true });
    wrapper.unmount();
    releaseJoin();
    await flushPromises();

    expect(mockPeopleStore.onPersonUpdated).not.toHaveBeenCalled();
  });

  it("does not join or leave FrontDesk when the page already owns that hub", async () => {
    const wrapper = mountPanel({ managePeopleSignalR: false });
    await flushPromises();

    expect(mockPeopleStore.joinElection).not.toHaveBeenCalled();
    wrapper.unmount();
    await flushPromises();
    expect(mockPeopleStore.leaveElection).not.toHaveBeenCalled();
  });

  it("shows location and computer without a second teller control", async () => {
    const wrapper = mountPanel();
    await flushPromises();

    expect(wrapper.text()).toContain("Location");
    expect(wrapper.text()).toContain("Main Hall");
    expect(wrapper.text()).not.toContain("Teller 1");
    expect(wrapper.text()).not.toContain("Teller 2");
    expect(wrapper.find(".active-teller-selector-stub").exists()).toBe(false);
  });
});
