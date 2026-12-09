import { describe, it, expect, vi, beforeEach, afterEach } from "vitest";
import { setActivePinia, createPinia } from "pinia";
import { useElectionStore } from "./electionStore";
import type { HubConnection } from "@microsoft/signalr";
import type {
  ElectionDto,
  CreateElectionDto,
  ElectionSummaryDto,
} from "../types";

/** The store only calls `on` on these test doubles. */
function asHubConnection(connection: { on: unknown }): HubConnection {
  return connection as unknown as HubConnection;
}
import {
  getActiveElectionHubGuid,
  setActiveElectionHubGuid,
} from "../utils/activeElectionHubStorage";

// Mock the election service
vi.mock("../services/electionService", () => ({
  electionService: {
    getAll: vi.fn(),
    getById: vi.fn(),
    getStats: vi.fn(),
    create: vi.fn(),
    duplicate: vi.fn(),
    reset: vi.fn(),
    update: vi.fn(),
    delete: vi.fn(),
    changeStage: vi.fn(),
    toggleTellerAccess: vi.fn(),
    unlockTellerLogin: vi.fn(),
  },
}));

// Mock the SignalR service
vi.mock("../services/signalrService", () => ({
  signalrService: {
    connectToMainHub: vi.fn(),
    connectToFrontDeskHub: vi.fn(),
    joinElection: vi.fn(),
    leaveElection: vi.fn(),
    joinDashboardElections: vi.fn(),
    leaveDashboardElections: vi.fn(),
  },
}));

vi.mock("@/domain/guestTellerAccess", async (importOriginal) => {
  const actual =
    await importOriginal<typeof import("@/domain/guestTellerAccess")>();
  return {
    ...actual,
    isFullTeller: vi.fn(() => true),
    isGuestTeller: vi.fn(() => false),
  };
});

const routerPushMock = vi.fn();

vi.mock("@/router/router", () => ({
  router: {
    push: (...args: unknown[]) => routerPushMock(...args),
  },
}));

const elMessageMock = vi.fn();

// Mock Element Plus (store calls ElMessage as a function)
vi.mock("element-plus", () => ({
  ElMessage: Object.assign((opts: unknown) => elMessageMock(opts), {
    success: vi.fn(),
    info: vi.fn(),
  }),
}));

vi.mock("../locales", () => ({
  i18n: {
    global: {
      t: (key: string, opts?: Record<string, string>) => {
        if (key === "elections.stageAdvanced" && opts?.stage) {
          return `Election changed to ${opts.stage}`;
        }
        if (key === "elections.stage.GatheringBallots") {
          return "Gathering Ballots";
        }
        if (key === "elections.stage.ProcessingBallots") {
          return "Processing Ballots";
        }
        if (key === "elections.stage.SettingUp") {
          return "Setting Up";
        }
        if (key === "elections.stage.Finalized") {
          return "Finalized";
        }
        if (key === "elections.goToStagePage") {
          return "Go there";
        }
        return key;
      },
    },
  },
}));

function stageNoticeText(message: unknown): string {
  if (typeof message === "string") {
    return message;
  }
  const vnode = message as { children?: unknown };
  if (!Array.isArray(vnode.children) || vnode.children.length === 0) {
    return "";
  }
  const textNode = vnode.children[0] as { children?: unknown };
  return typeof textNode.children === "string" ? textNode.children : "";
}

function stageNoticeGoThere(message: unknown): (() => void) | undefined {
  if (typeof message === "string") {
    return undefined;
  }
  const vnode = message as { children?: unknown };
  if (!Array.isArray(vnode.children) || vnode.children.length < 2) {
    return undefined;
  }
  const button = vnode.children[1] as {
    props?: { onClick?: (event: MouseEvent) => void };
  };
  const onClick = button.props?.onClick;
  if (!onClick) {
    return undefined;
  }
  return () =>
    onClick(new MouseEvent("click", { bubbles: true, cancelable: true }));
}

describe("Election Store", () => {
  let electionStore: ReturnType<typeof useElectionStore>;

  beforeEach(async () => {
    setActivePinia(createPinia());
    electionStore = useElectionStore();
    elMessageMock.mockClear();
    routerPushMock.mockReset();
    const { isFullTeller, isGuestTeller } =
      await import("@/domain/guestTellerAccess");
    vi.mocked(isFullTeller).mockReturnValue(true);
    vi.mocked(isGuestTeller).mockReturnValue(false);
  });

  afterEach(() => {
    vi.clearAllMocks();
    setActiveElectionHubGuid(null);
  });

  describe("initial state", () => {
    it("should initialize with empty state", () => {
      expect(electionStore.elections).toEqual([]);
      expect(electionStore.currentElection).toBeNull();
      expect(electionStore.loading).toBe(false);
      expect(electionStore.error).toBeNull();
    });
  });

  describe("computed properties", () => {
    it("should filter active elections correctly", () => {
      const mockElections: ElectionDto[] = [
        { electionGuid: "1", electionStage: "SettingUp" } as ElectionDto,
        { electionGuid: "2", electionStage: "GatheringBallots" } as ElectionDto,
        {
          electionGuid: "3",
          electionStage: "ProcessingBallots",
        } as ElectionDto,
        {
          electionGuid: "4",
          electionStage: "ProcessingBallots",
        } as ElectionDto,
      ];

      electionStore.elections = mockElections;

      expect(electionStore.activeElections).toHaveLength(2);
      expect(electionStore.activeElections.map((e) => e.electionGuid)).toEqual([
        "1",
        "2",
      ]);
    });

    it("should filter finalized elections correctly", () => {
      const mockElections: ElectionDto[] = [
        { electionGuid: "1", electionStage: "SettingUp" } as ElectionDto,
        {
          electionGuid: "2",
          electionStage: "ProcessingBallots",
        } as ElectionDto,
        {
          electionGuid: "3",
          electionStage: "ProcessingBallots",
        } as ElectionDto,
      ];

      electionStore.elections = mockElections;

      expect(electionStore.finalizedElections).toHaveLength(2);
      expect(
        electionStore.finalizedElections.map((e) => e.electionGuid),
      ).toEqual(["2", "3"]);
    });
  });

  describe("fetchElections", () => {
    it("should fetch elections successfully", async () => {
      const { electionService } = vi.mocked(
        await import("../services/electionService"),
        true,
      );
      const mockElections: ElectionDto[] = [
        { electionGuid: "1", name: "Election 1" } as ElectionDto,
        { electionGuid: "2", name: "Election 2" } as ElectionDto,
      ];

      electionService.getAll.mockResolvedValue(
        mockElections as unknown as ElectionSummaryDto[],
      );

      await electionStore.fetchElections();

      expect(electionService.getAll).toHaveBeenCalled();
      expect(electionStore.elections).toEqual(mockElections);
      expect(electionStore.loading).toBe(false);
      expect(electionStore.error).toBeNull();
    });

    it("should handle fetch elections error", async () => {
      const { electionService } = vi.mocked(
        await import("../services/electionService"),
        true,
      );
      const mockError = new Error("Network error");

      electionService.getAll.mockRejectedValue(mockError);

      await expect(electionStore.fetchElections()).rejects.toThrow(
        "Network error",
      );
      expect(electionStore.loading).toBe(false);
      expect(electionStore.error).toBe("Network error");
    });
  });

  describe("fetchElectionById", () => {
    it("should fetch election by id and update existing election", async () => {
      const { electionService } = vi.mocked(
        await import("../services/electionService"),
        true,
      );
      const existingElection = {
        electionGuid: "1",
        name: "Old Name",
      } as ElectionDto;
      const updatedElection = {
        electionGuid: "1",
        name: "New Name",
      } as ElectionDto;

      electionStore.elections = [existingElection];
      electionService.getById.mockResolvedValue(updatedElection);

      await electionStore.fetchElectionById("1");

      expect(electionService.getById).toHaveBeenCalledWith("1");
      expect(electionStore.currentElection).toEqual(updatedElection);
      expect(electionStore.elections[0]).toEqual(updatedElection);
      expect(electionStore.loading).toBe(false);
    });

    it("should add new election if not in list", async () => {
      const { electionService } = vi.mocked(
        await import("../services/electionService"),
        true,
      );
      const newElection = {
        electionGuid: "2",
        name: "New Election",
      } as ElectionDto;

      electionStore.elections = [
        { electionGuid: "1", name: "Existing" } as ElectionDto,
      ];
      electionService.getById.mockResolvedValue(newElection);

      await electionStore.fetchElectionById("2");

      expect(electionStore.elections).toHaveLength(2);
      expect(electionStore.elections[1]).toEqual(newElection);
    });

    it("clears a different current election when the fetch fails", async () => {
      const { electionService } = vi.mocked(
        await import("../services/electionService"),
        true,
      );
      electionStore.currentElection = {
        electionGuid: "1",
        name: "Still Open",
      } as ElectionDto;
      electionService.getById.mockRejectedValue(new Error("not found"));

      await expect(electionStore.fetchElectionById("2")).rejects.toThrow(
        "not found",
      );

      expect(electionStore.currentElection).toBeNull();
      expect(electionStore.error).toBeTruthy();
    });

    it("shares one in-flight request for the same election", async () => {
      const { electionService } = vi.mocked(
        await import("../services/electionService"),
        true,
      );
      let resolveLoad: (election: ElectionDto) => void = () => undefined;
      electionService.getById.mockImplementation(
        () =>
          new Promise((resolve) => {
            resolveLoad = resolve;
          }),
      );

      const first = electionStore.fetchElectionById("1");
      const second = electionStore.fetchElectionById("1");

      expect(electionService.getById).toHaveBeenCalledTimes(1);
      const election = { electionGuid: "1", name: "Once" } as ElectionDto;
      resolveLoad(election);
      await expect(first).resolves.toEqual(election);
      await expect(second).resolves.toEqual(election);
    });

    it("asks for a fresh paid-channel status when the banner refreshes", async () => {
      const { electionService } = vi.mocked(
        await import("../services/electionService"),
        true,
      );
      const election = { electionGuid: "1", name: "Fresh" } as ElectionDto;
      electionService.getById.mockResolvedValue(election);

      await electionStore.fetchElectionById("1", true);

      expect(electionService.getById).toHaveBeenCalledWith("1", true);
    });

    it("keeps the current election when refreshing that same election fails", async () => {
      const { electionService } = vi.mocked(
        await import("../services/electionService"),
        true,
      );
      const existing = {
        electionGuid: "1",
        name: "Still Open",
      } as ElectionDto;
      electionStore.currentElection = existing;
      electionService.getById.mockRejectedValue(new Error("not found"));

      await expect(electionStore.fetchElectionById("1")).rejects.toThrow(
        "not found",
      );

      expect(electionStore.currentElection).toEqual(existing);
    });
  });

  describe("duplicateElection", () => {
    it("should duplicate election and add it to the list", async () => {
      const { electionService } = vi.mocked(
        await import("../services/electionService"),
        true,
      );
      const copy: ElectionDto = {
        electionGuid: "copy-id",
        name: "Copy of Source",
        electionStage: "SettingUp",
        showAsTest: true,
      } as ElectionDto;

      electionService.duplicate.mockResolvedValue({
        election: copy,
        warning: null,
      });

      const result = await electionStore.duplicateElection("source-id", {
        name: "Copy of Source",
      });

      expect(electionService.duplicate).toHaveBeenCalledWith("source-id", {
        name: "Copy of Source",
      });
      expect(electionStore.elections).toHaveLength(1);
      expect(electionStore.elections[0]).toEqual(copy);
      expect(result).toEqual({ election: copy, warning: null });
    });
  });

  describe("resetElection", () => {
    it("should reset the current election and update the list", async () => {
      const { electionService } = vi.mocked(
        await import("../services/electionService"),
        true,
      );
      const existing = {
        electionGuid: "test-id",
        name: "Practice",
        electionStage: "ProcessingBallots",
        showAsTest: true,
        ballotCount: 4,
      } as ElectionDto;
      const reset: ElectionDto = {
        ...existing,
        electionStage: "SettingUp",
      };

      electionStore.elections = [existing];
      electionStore.currentElection = existing;
      electionService.reset.mockResolvedValue(reset);

      const result = await electionStore.resetElection("test-id");

      expect(electionService.reset).toHaveBeenCalledWith("test-id");
      expect(electionStore.elections[0]).toEqual(reset);
      expect(electionStore.currentElection).toEqual(reset);
      expect(result).toEqual(reset);
    });
  });

  describe("createElection", () => {
    it("should create election successfully", async () => {
      const { electionService } = vi.mocked(
        await import("../services/electionService"),
        true,
      );
      const createDto: CreateElectionDto = {
        name: "New Election",
        numberToElect: 1,
        numberExtra: 0,
        electionType: "LSA",
        electionMode: "N",
      };
      const createdElection: ElectionDto = {
        electionGuid: "new-id",
        name: "New Election",
        numberOfWinners: 1,
        numberOfExtra: 0,
        electionType: "LSA",
        electionMode: "N",
        electionStage: "SettingUp",
      } as ElectionDto;

      electionService.create.mockResolvedValue(createdElection);

      const result = await electionStore.createElection(createDto);

      expect(electionService.create).toHaveBeenCalledWith(createDto);
      expect(electionStore.elections).toHaveLength(1);
      expect(electionStore.elections[0]).toEqual(createdElection);
      expect(electionStore.currentElection).toEqual(createdElection);
      expect(result).toEqual(createdElection);
    });
  });

  describe("updateElection", () => {
    it("should update existing election", async () => {
      const { electionService } = vi.mocked(
        await import("../services/electionService"),
        true,
      );
      const existingElection = {
        electionGuid: "1",
        name: "Old Name",
      } as ElectionDto;
      const updatedElection = {
        electionGuid: "1",
        name: "Updated Name",
      } as ElectionDto;

      electionStore.elections = [existingElection];
      electionStore.currentElection = existingElection;
      electionService.update.mockResolvedValue(updatedElection);

      const result = await electionStore.updateElection("1", {
        name: "Updated Name",
      });

      expect(electionService.update).toHaveBeenCalledWith("1", {
        name: "Updated Name",
      });
      expect(electionStore.elections[0]).toEqual(updatedElection);
      expect(electionStore.currentElection).toEqual(updatedElection);
      expect(result).toEqual(updatedElection);
    });
  });

  describe("deleteElection", () => {
    it("should delete election and clear current election if it matches", async () => {
      const { electionService } = vi.mocked(
        await import("../services/electionService"),
        true,
      );
      const election1 = {
        electionGuid: "1",
        name: "Election 1",
      } as ElectionDto;
      const election2 = {
        electionGuid: "2",
        name: "Election 2",
      } as ElectionDto;

      electionStore.elections = [election1, election2];
      electionStore.currentElection = election1;

      electionService.delete.mockResolvedValue(undefined);

      await electionStore.deleteElection("1");

      expect(electionService.delete).toHaveBeenCalledWith("1");
      expect(electionStore.elections).toHaveLength(1);
      expect(electionStore.elections[0]).toEqual(election2);
      expect(electionStore.currentElection).toBeNull();
    });
  });

  describe("setCurrentElection", () => {
    it("should set current election", () => {
      const election = {
        electionGuid: "1",
        name: "Test Election",
      } as ElectionDto;

      electionStore.setCurrentElection(election);

      expect(electionStore.currentElection).toEqual(election);
    });

    it("should clear current election when passed null", () => {
      electionStore.setCurrentElection(null);

      expect(electionStore.currentElection).toBeNull();
    });
  });

  describe("clearError", () => {
    it("should clear error state", () => {
      electionStore.error = "Some error";

      electionStore.clearError();

      expect(electionStore.error).toBeNull();
    });
  });

  describe("initializeSignalR", () => {
    function mockHubConnections(signalrService: {
      connectToMainHub: ReturnType<typeof vi.fn>;
      connectToFrontDeskHub: ReturnType<typeof vi.fn>;
    }) {
      const mainConnection = { on: vi.fn() };
      const frontDeskConnection = { on: vi.fn() };
      signalrService.connectToMainHub.mockResolvedValue(mainConnection);
      signalrService.connectToFrontDeskHub.mockResolvedValue(
        asHubConnection(frontDeskConnection),
      );
      return { mainConnection, frontDeskConnection };
    }

    it("should initialize SignalR connection and set up event handlers", async () => {
      const { signalrService } = vi.mocked(
        await import("../services/signalrService"),
        true,
      );
      const { mainConnection, frontDeskConnection } =
        mockHubConnections(signalrService);

      await electionStore.initializeSignalR();

      expect(signalrService.connectToMainHub).toHaveBeenCalled();
      expect(signalrService.connectToFrontDeskHub).toHaveBeenCalled();
      expect(mainConnection.on).toHaveBeenCalledWith(
        "statusChanged",
        expect.any(Function),
      );
      expect(mainConnection.on).toHaveBeenCalledWith(
        "electionClosed",
        expect.any(Function),
      );
      expect(frontDeskConnection.on).toHaveBeenCalledWith(
        "updateOnlineElection",
        expect.any(Function),
      );
      expect(frontDeskConnection.on).toHaveBeenCalledWith(
        "reloadPage",
        expect.any(Function),
      );
    });

    it("should handle SignalR initialization errors gracefully", async () => {
      const { signalrService } = vi.mocked(
        await import("../services/signalrService"),
        true,
      );
      const consoleSpy = vi
        .spyOn(console, "error")
        .mockImplementation(() => {});

      signalrService.connectToMainHub.mockRejectedValue(
        new Error("Connection failed"),
      );

      await electionStore.initializeSignalR();

      expect(consoleSpy).toHaveBeenCalledWith(
        "Failed to initialize SignalR for election store:",
        expect.any(Error),
      );
      consoleSpy.mockRestore();
    });

    it("updateOnlineElection patches current election online window fields", async () => {
      const { signalrService } = vi.mocked(
        await import("../services/signalrService"),
        true,
      );
      const handlers = new Map<string, (data: unknown) => void>();
      const frontDeskConnection = {
        on: vi.fn((event: string, handler: (data: unknown) => void) => {
          handlers.set(event, handler);
        }),
      };
      signalrService.connectToMainHub.mockResolvedValue(
        asHubConnection({ on: vi.fn() }),
      );
      signalrService.connectToFrontDeskHub.mockResolvedValue(
        asHubConnection(frontDeskConnection),
      );

      electionStore.currentElection = {
        electionGuid: "election-1",
        name: "Test",
        electionStage: "GatheringBallots",
        onlineWhenOpen: "2026-01-01T00:00:00Z",
        onlineWhenClose: "2026-01-02T00:00:00Z",
      } as ElectionDto;

      await electionStore.initializeSignalR();
      handlers.get("updateOnlineElection")!({
        electionGuid: "election-1",
        onlineWhenOpen: "2026-04-01T12:00:00Z",
        onlineWhenClose: "2026-04-02T12:00:00Z",
        onlineCloseIsEstimate: false,
        onlineSelectionProcess: "B",
      });

      expect(electionStore.currentElection?.onlineWhenOpen).toBe(
        "2026-04-01T12:00:00Z",
      );
      expect(electionStore.currentElection?.onlineWhenClose).toBe(
        "2026-04-02T12:00:00Z",
      );
      expect(electionStore.currentElection?.onlineCloseIsEstimate).toBe(false);
      expect(electionStore.currentElection?.onlineSelectionProcess).toBe("B");
    });

    it("statusChanged notifies once with i18n stage label when list and current both match", async () => {
      const { signalrService } = vi.mocked(
        await import("../services/signalrService"),
        true,
      );
      const handlers = new Map<string, (data: unknown) => void>();
      const mockConnection = {
        on: vi.fn((event: string, handler: (data: unknown) => void) => {
          handlers.set(event, handler);
        }),
      };
      signalrService.connectToMainHub.mockResolvedValue(
        asHubConnection(mockConnection),
      );
      signalrService.connectToFrontDeskHub.mockResolvedValue(
        asHubConnection({ on: vi.fn() }),
      );

      electionStore.elections = [
        {
          electionGuid: "election-1",
          name: "Springfield LSA",
          electionStage: "SettingUp",
        } as ElectionDto,
      ];
      electionStore.currentElection = {
        electionGuid: "election-1",
        name: "Springfield LSA",
        electionStage: "SettingUp",
      } as ElectionDto;

      await electionStore.initializeSignalR();
      handlers.get("statusChanged")!({
        electionGuid: "election-1",
        name: "Springfield LSA",
        electionStage: "GatheringBallots",
        updatedAt: new Date().toISOString(),
      });

      expect(electionStore.currentElection?.electionStage).toBe(
        "GatheringBallots",
      );
      expect(electionStore.elections[0]?.electionStage).toBe(
        "GatheringBallots",
      );
      expect(elMessageMock).toHaveBeenCalledTimes(1);
      const notice = elMessageMock.mock.calls[0]![0] as { message: unknown };
      expect(stageNoticeText(notice.message)).toBe(
        "Election changed to Gathering Ballots",
      );
      expect(routerPushMock).not.toHaveBeenCalled();
      const goThere = stageNoticeGoThere(notice.message);
      expect(goThere).toBeDefined();
      goThere!();
      await vi.waitFor(() => {
        expect(routerPushMock).toHaveBeenCalledWith(
          "/elections/election-1/frontdesk",
        );
      });
    });

    it("statusChanged accepts PascalCase payload and case-insensitive electionGuid", async () => {
      const { signalrService } = vi.mocked(
        await import("../services/signalrService"),
        true,
      );
      const handlers = new Map<string, (data: unknown) => void>();
      const mockConnection = {
        on: vi.fn((event: string, handler: (data: unknown) => void) => {
          handlers.set(event, handler);
        }),
      };
      signalrService.connectToMainHub.mockResolvedValue(
        asHubConnection(mockConnection),
      );
      signalrService.connectToFrontDeskHub.mockResolvedValue(
        asHubConnection({ on: vi.fn() }),
      );

      electionStore.currentElection = {
        electionGuid: "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee",
        name: "Case Test",
        electionStage: "GatheringBallots",
      } as ElectionDto;

      await electionStore.initializeSignalR();
      handlers.get("statusChanged")!({
        ElectionGuid: "AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE",
        Name: "Case Test",
        ElectionStage: "ProcessingBallots",
        UpdatedAt: new Date().toISOString(),
      });

      expect(electionStore.currentElection?.electionStage).toBe(
        "ProcessingBallots",
      );
      expect(elMessageMock).toHaveBeenCalledTimes(1);
    });

    it("statusChanged to Finalized updates currentStage for other tellers", async () => {
      const { signalrService } = vi.mocked(
        await import("../services/signalrService"),
        true,
      );
      const handlers = new Map<string, (data: unknown) => void>();
      const mockConnection = {
        on: vi.fn((event: string, handler: (data: unknown) => void) => {
          handlers.set(event, handler);
        }),
      };
      signalrService.connectToMainHub.mockResolvedValue(
        asHubConnection(mockConnection),
      );
      signalrService.connectToFrontDeskHub.mockResolvedValue(
        asHubConnection({ on: vi.fn() }),
      );

      electionStore.currentElection = {
        electionGuid: "election-1",
        name: "Springfield LSA",
        electionStage: "ProcessingBallots",
      } as ElectionDto;

      await electionStore.initializeSignalR();
      handlers.get("statusChanged")!({
        electionGuid: "election-1",
        name: "Springfield LSA",
        electionStage: "Finalized",
        updatedAt: new Date().toISOString(),
      });

      expect(electionStore.currentStage).toBe("Finalized");
      const notice = elMessageMock.mock.calls[0]![0] as { message: unknown };
      expect(stageNoticeText(notice.message)).toBe(
        "Election changed to Finalized",
      );
      expect(routerPushMock).not.toHaveBeenCalled();
      const goThere = stageNoticeGoThere(notice.message);
      expect(goThere).toBeDefined();
      goThere!();
      await vi.waitFor(() => {
        expect(routerPushMock).toHaveBeenCalledWith("/elections/election-1");
      });
    });

    it("statusChanged does not toast when local setStage already suppressed echo", async () => {
      const { signalrService } = vi.mocked(
        await import("../services/signalrService"),
        true,
      );
      const { electionService } = vi.mocked(
        await import("../services/electionService"),
        true,
      );
      const handlers = new Map<string, (data: unknown) => void>();
      const mockConnection = {
        on: vi.fn((event: string, handler: (data: unknown) => void) => {
          handlers.set(event, handler);
        }),
      };
      signalrService.connectToMainHub.mockResolvedValue(
        asHubConnection(mockConnection),
      );
      signalrService.connectToFrontDeskHub.mockResolvedValue(
        asHubConnection({ on: vi.fn() }),
      );

      electionStore.elections = [
        {
          electionGuid: "election-1",
          name: "Springfield LSA",
          electionStage: "SettingUp",
        } as ElectionDto,
      ];
      electionStore.currentElection = electionStore.elections[0] as ElectionDto;

      electionService.changeStage.mockImplementation(async () => {
        // Simulate SignalR arriving before HTTP response updates store
        handlers.get("statusChanged")!({
          electionGuid: "election-1",
          name: "Springfield LSA",
          electionStage: "ProcessingBallots",
          updatedAt: new Date().toISOString(),
        });
        return {
          electionGuid: "election-1",
          name: "Springfield LSA",
          electionStage: "ProcessingBallots",
        } as ElectionDto;
      });

      await electionStore.initializeSignalR();
      await electionStore.setStage("election-1", "ProcessingBallots");

      expect(elMessageMock).not.toHaveBeenCalled();
      expect(electionStore.currentElection?.electionStage).toBe(
        "ProcessingBallots",
      );
    });

    it("statusChanged does not toast when the hub guid casing differs from setStage", async () => {
      const { signalrService } = vi.mocked(
        await import("../services/signalrService"),
        true,
      );
      const { electionService } = vi.mocked(
        await import("../services/electionService"),
        true,
      );
      const handlers = new Map<string, (data: unknown) => void>();
      const mockConnection = {
        on: vi.fn((event: string, handler: (data: unknown) => void) => {
          handlers.set(event, handler);
        }),
      };
      signalrService.connectToMainHub.mockResolvedValue(
        asHubConnection(mockConnection),
      );
      signalrService.connectToFrontDeskHub.mockResolvedValue(
        asHubConnection({ on: vi.fn() }),
      );

      electionStore.elections = [
        {
          electionGuid: "Election-1",
          name: "Springfield LSA",
          electionStage: "SettingUp",
        } as ElectionDto,
      ];
      electionStore.currentElection = electionStore.elections[0] as ElectionDto;

      electionService.changeStage.mockImplementation(async () => {
        handlers.get("statusChanged")!({
          electionGuid: "election-1",
          name: "Springfield LSA",
          electionStage: "ProcessingBallots",
          updatedAt: new Date().toISOString(),
        });
        return {
          electionGuid: "Election-1",
          name: "Springfield LSA",
          electionStage: "ProcessingBallots",
        } as ElectionDto;
      });

      await electionStore.initializeSignalR();
      await electionStore.setStage("Election-1", "ProcessingBallots");

      expect(elMessageMock).not.toHaveBeenCalled();
    });

    it("statusChanged for GuestTeller toasts without Go there (redirect is separate)", async () => {
      const { isFullTeller, isGuestTeller } =
        await import("@/domain/guestTellerAccess");
      vi.mocked(isFullTeller).mockReturnValue(false);
      vi.mocked(isGuestTeller).mockReturnValue(true);

      const { signalrService } = vi.mocked(
        await import("../services/signalrService"),
        true,
      );
      const handlers = new Map<string, (data: unknown) => void>();
      const mockConnection = {
        on: vi.fn((event: string, handler: (data: unknown) => void) => {
          handlers.set(event, handler);
        }),
      };
      signalrService.connectToMainHub.mockResolvedValue(
        asHubConnection(mockConnection),
      );
      signalrService.connectToFrontDeskHub.mockResolvedValue(
        asHubConnection({ on: vi.fn() }),
      );

      electionStore.currentElection = {
        electionGuid: "election-1",
        name: "Springfield LSA",
        electionStage: "GatheringBallots",
      } as ElectionDto;

      await electionStore.initializeSignalR();
      handlers.get("statusChanged")!({
        electionGuid: "election-1",
        name: "Springfield LSA",
        electionStage: "ProcessingBallots",
        updatedAt: new Date().toISOString(),
      });

      expect(electionStore.currentElection?.electionStage).toBe(
        "ProcessingBallots",
      );
      expect(elMessageMock).toHaveBeenCalledWith(
        expect.objectContaining({
          message: "Election changed to Processing Ballots",
          type: "info",
        }),
      );
      expect(routerPushMock).not.toHaveBeenCalled();
    });
  });

  describe("joinElection and leaveElection", () => {
    it("should join election group", async () => {
      const { signalrService } = vi.mocked(
        await import("../services/signalrService"),
        true,
      );

      await electionStore.joinElection("election-123");

      expect(signalrService.joinElection).toHaveBeenCalledWith("election-123");
    });

    it("should leave election group", async () => {
      const { signalrService } = vi.mocked(
        await import("../services/signalrService"),
        true,
      );

      await electionStore.leaveElection("election-123");

      expect(signalrService.leaveElection).toHaveBeenCalledWith("election-123");
    });
  });

  describe("joinDashboardElections and leaveDashboardElections", () => {
    it("joins dashboard elections for known tellers after initializing SignalR", async () => {
      const { signalrService } = vi.mocked(
        await import("../services/signalrService"),
        true,
      );
      const { isFullTeller } = await import("@/domain/guestTellerAccess");
      vi.mocked(isFullTeller).mockReturnValue(true);
      signalrService.connectToMainHub.mockResolvedValue(
        asHubConnection({ on: vi.fn() }),
      );
      signalrService.connectToFrontDeskHub.mockResolvedValue(
        asHubConnection({ on: vi.fn() }),
      );
      signalrService.joinDashboardElections.mockResolvedValue(undefined);

      await electionStore.joinDashboardElections(["e1", "e2"]);

      expect(signalrService.connectToMainHub).toHaveBeenCalled();
      expect(signalrService.joinDashboardElections).toHaveBeenCalledWith([
        "e1",
        "e2",
      ]);
    });

    it("skips multi-join for guest tellers", async () => {
      const { signalrService } = vi.mocked(
        await import("../services/signalrService"),
        true,
      );
      const { isFullTeller } = await import("@/domain/guestTellerAccess");
      vi.mocked(isFullTeller).mockReturnValue(false);

      await electionStore.joinDashboardElections(["e1"]);

      expect(signalrService.joinDashboardElections).not.toHaveBeenCalled();
    });

    it("leaves dashboard election groups", async () => {
      const { signalrService } = vi.mocked(
        await import("../services/signalrService"),
        true,
      );

      await electionStore.leaveDashboardElections();

      expect(signalrService.leaveDashboardElections).toHaveBeenCalled();
    });
  });

  describe("currentStage", () => {
    it("defaults to SettingUp when no current election", () => {
      electionStore.currentElection = null;
      expect(electionStore.currentStage).toBe("SettingUp");
    });

    it("returns SettingUp when electionStage is SettingUp", () => {
      electionStore.currentElection = {
        electionGuid: "1",
        electionStage: "SettingUp",
      } as ElectionDto;
      expect(electionStore.currentStage).toBe("SettingUp");
    });

    it("returns GatheringBallots when electionStage is GatheringBallots", () => {
      electionStore.currentElection = {
        electionGuid: "1",
        electionStage: "GatheringBallots",
      } as ElectionDto;
      expect(electionStore.currentStage).toBe("GatheringBallots");
    });

    it("returns ProcessingBallots when electionStage is ProcessingBallots", () => {
      electionStore.currentElection = {
        electionGuid: "1",
        electionStage: "ProcessingBallots",
      } as ElectionDto;
      expect(electionStore.currentStage).toBe("ProcessingBallots");
    });

    it("returns Finalized when electionStage is Finalized (lock after analysis)", () => {
      electionStore.currentElection = {
        electionGuid: "1",
        electionStage: "Finalized",
      } as ElectionDto;
      expect(electionStore.currentStage).toBe("Finalized");
    });

    it("reacts to currentElection changes", () => {
      electionStore.currentElection = {
        electionGuid: "1",
        electionStage: "SettingUp",
      } as ElectionDto;
      expect(electionStore.currentStage).toBe("SettingUp");

      electionStore.currentElection = {
        electionGuid: "1",
        electionStage: "GatheringBallots",
      } as ElectionDto;
      expect(electionStore.currentStage).toBe("GatheringBallots");
    });
  });

  describe("setStage", () => {
    it("calls electionService.changeStage with SettingUp", async () => {
      const { electionService } = vi.mocked(
        await import("../services/electionService"),
        true,
      );
      const updatedElection = {
        electionGuid: "1",
        electionStage: "SettingUp",
      } as ElectionDto;
      electionStore.elections = [{ electionGuid: "1" } as ElectionDto];
      electionService.changeStage.mockResolvedValue(updatedElection);

      await electionStore.setStage("1", "SettingUp");

      expect(electionService.changeStage).toHaveBeenCalledWith(
        "1",
        "SettingUp",
        false,
      );
    });

    it("calls electionService.changeStage with GatheringBallots", async () => {
      const { electionService } = vi.mocked(
        await import("../services/electionService"),
        true,
      );
      const updatedElection = {
        electionGuid: "1",
        electionStage: "GatheringBallots",
      } as ElectionDto;
      electionStore.elections = [{ electionGuid: "1" } as ElectionDto];
      electionService.changeStage.mockResolvedValue(updatedElection);

      await electionStore.setStage("1", "GatheringBallots");

      expect(electionService.changeStage).toHaveBeenCalledWith(
        "1",
        "GatheringBallots",
        false,
      );
    });

    it("calls electionService.changeStage with ProcessingBallots", async () => {
      const { electionService } = vi.mocked(
        await import("../services/electionService"),
        true,
      );
      const updatedElection = {
        electionGuid: "1",
        electionStage: "ProcessingBallots",
      } as ElectionDto;
      electionStore.elections = [{ electionGuid: "1" } as ElectionDto];
      electionService.changeStage.mockResolvedValue(updatedElection);

      await electionStore.setStage("1", "ProcessingBallots");

      expect(electionService.changeStage).toHaveBeenCalledWith(
        "1",
        "ProcessingBallots",
        false,
      );
    });

    it("calls electionService.changeStage with Finalized", async () => {
      const { electionService } = vi.mocked(
        await import("../services/electionService"),
        true,
      );
      const updatedElection = {
        electionGuid: "1",
        electionStage: "Finalized",
      } as ElectionDto;
      electionStore.elections = [{ electionGuid: "1" } as ElectionDto];
      electionStore.currentElection = electionStore.elections[0] as ElectionDto;
      electionService.changeStage.mockResolvedValue(updatedElection);

      await electionStore.setStage("1", "Finalized");

      expect(electionService.changeStage).toHaveBeenCalledWith(
        "1",
        "Finalized",
        false,
      );
      expect(electionStore.currentElection?.electionStage).toBe("Finalized");
    });

    it("passes confirmLeavingFinalized through to changeStage", async () => {
      const { electionService } = vi.mocked(
        await import("../services/electionService"),
        true,
      );
      const updatedElection = {
        electionGuid: "1",
        electionStage: "ProcessingBallots",
      } as ElectionDto;
      electionStore.elections = [
        { electionGuid: "1", electionStage: "Finalized" } as ElectionDto,
      ];
      electionStore.currentElection = electionStore.elections[0] as ElectionDto;
      electionService.changeStage.mockResolvedValue(updatedElection);

      await electionStore.setStage("1", "ProcessingBallots", true);

      expect(electionService.changeStage).toHaveBeenCalledWith(
        "1",
        "ProcessingBallots",
        true,
      );
      expect(electionStore.currentElection?.electionStage).toBe(
        "ProcessingBallots",
      );
    });
  });

  describe("toggleTellerAccess", () => {
    it("calls electionService.toggleTellerAccess and updates current election", async () => {
      const { electionService } = vi.mocked(
        await import("../services/electionService"),
        true,
      );
      const updatedElection = {
        electionGuid: "1",
        isTellerAccessOpen: true,
      } as ElectionDto;
      electionStore.elections = [
        { electionGuid: "1", isTellerAccessOpen: false } as ElectionDto,
      ];
      electionStore.currentElection = electionStore.elections[0] as ElectionDto;
      electionService.toggleTellerAccess.mockResolvedValue(updatedElection);

      const result = await electionStore.toggleTellerAccess("1", true);

      expect(electionService.toggleTellerAccess).toHaveBeenCalledWith(
        "1",
        true,
      );
      expect(result).toEqual(updatedElection);
      expect(electionStore.currentElection).toEqual(updatedElection);
      expect(electionStore.elections[0]).toEqual(updatedElection);
    });
  });

  describe("setActiveElectionHub", () => {
    it("stores the election guid and joins the main hub", async () => {
      const { signalrService } = vi.mocked(
        await import("../services/signalrService"),
        true,
      );
      signalrService.connectToMainHub.mockResolvedValue(
        asHubConnection({ on: vi.fn() }),
      );
      signalrService.connectToFrontDeskHub.mockResolvedValue(
        asHubConnection({ on: vi.fn() }),
      );
      signalrService.joinElection.mockResolvedValue("A");

      await electionStore.setActiveElectionHub("1");

      expect(getActiveElectionHubGuid()).toBe("1");
      expect(signalrService.joinElection).toHaveBeenCalledWith("1");
    });

    it("leaves the previous election before joining a new one", async () => {
      const { signalrService } = vi.mocked(
        await import("../services/signalrService"),
        true,
      );
      signalrService.connectToMainHub.mockResolvedValue(
        asHubConnection({ on: vi.fn() }),
      );
      signalrService.connectToFrontDeskHub.mockResolvedValue(
        asHubConnection({ on: vi.fn() }),
      );
      signalrService.joinElection.mockResolvedValue("A");
      setActiveElectionHubGuid("1");

      await electionStore.setActiveElectionHub("2");

      expect(signalrService.leaveElection).toHaveBeenCalledWith("1");
      expect(getActiveElectionHubGuid()).toBe("2");
      expect(signalrService.joinElection).toHaveBeenCalledWith("2");
    });
  });

  describe("clearActiveElectionHubConnection", () => {
    it("leaves the hub and clears stored guid", async () => {
      const { signalrService } = vi.mocked(
        await import("../services/signalrService"),
        true,
      );
      setActiveElectionHubGuid("1");

      await electionStore.clearActiveElectionHubConnection();

      expect(getActiveElectionHubGuid()).toBeNull();
      expect(signalrService.leaveElection).toHaveBeenCalledWith("1");
    });
  });
});
