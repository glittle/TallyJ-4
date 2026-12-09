import { createPinia, setActivePinia } from "pinia";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { PersonDto } from "../types";

const mockInvalidateElectionStats = vi.fn();

vi.mock("../services/peopleService", () => ({
  peopleService: {
    getAllPersonDtos: vi.fn(),
    getById: vi.fn(),
    create: vi.fn(),
    update: vi.fn(),
    delete: vi.fn(),
    search: vi.fn(),

    getPersonList: vi.fn(),
    getAllForBallotEntry: vi.fn(),
  },
}));

vi.mock("../services/signalrService", () => ({
  signalrService: {
    connectToFrontDeskHub: vi.fn(),
    joinFrontDeskElection: vi.fn(),
    leaveFrontDeskElection: vi.fn(),
    joinElection: vi.fn(),
    leaveElection: vi.fn(),
  },
}));

vi.mock("./electionStatsStore", () => ({
  useElectionStatsStore: vi.fn(() => ({
    invalidate: mockInvalidateElectionStats,
  })),
}));

import { peopleService } from "../services/peopleService";
import { usePeopleStore } from "./peopleStore";

describe("People Store - People Cache", () => {
  let store: ReturnType<typeof usePeopleStore>;

  const mockPerson: PersonDto = {
    personGuid: "123e4567-e89b-12d3-a456-426614174000",
    firstName: "John",
    lastName: "Smith",
    fullName: "John Smith",
    canReceiveVotes: true,
    canVote: true,
    voteCount: 0,
    combinedSoundCodes: "J500,S530",
  };

  const mockPerson2: PersonDto = {
    personGuid: "123e4567-e89b-12d3-a456-426614174001",
    firstName: "Jane",
    lastName: "Doe",
    fullName: "Jane Doe",
    canReceiveVotes: true,
    canVote: true,
    voteCount: 0,
    combinedSoundCodes: "J500,D000",
    otherNames: "Janet",
    otherLastNames: "Dough",
  };

  beforeEach(() => {
    setActivePinia(createPinia());
    store = usePeopleStore();
    vi.clearAllMocks();
    mockInvalidateElectionStats.mockClear();
  });

  afterEach(() => {
    vi.clearAllMocks();
  });

  describe("enrichPersonForSearch", () => {
    it("should add _searchText and _soundexCodes to person", () => {
      const enriched = store.enrichPersonForSearch(mockPerson);

      expect(enriched._searchText).toBe("john smith");
      expect(enriched._soundexCodes).toEqual(["J500", "S530"]);
      expect(enriched.personGuid).toBe(mockPerson.personGuid);
      expect(enriched.firstName).toBe(mockPerson.firstName);
    });

    it("should include otherNames and otherLastNames in _searchText", () => {
      const enriched = store.enrichPersonForSearch(mockPerson2);

      expect(enriched._searchText).toBe("jane doe janet dough");
      expect(enriched._soundexCodes).toEqual(["J500", "D000"]);
    });

    it("should handle missing combinedSoundCodes", () => {
      const personWithoutCodes = {
        ...mockPerson,
        combinedSoundCodes: undefined,
      };
      const enriched = store.enrichPersonForSearch(personWithoutCodes);

      expect(enriched._soundexCodes).toEqual([]);
    });

    it("should handle empty combinedSoundCodes", () => {
      const personWithEmptyCodes = { ...mockPerson, combinedSoundCodes: "" };
      const enriched = store.enrichPersonForSearch(personWithEmptyCodes);

      expect(enriched._soundexCodes).toEqual([]);
    });

    it("should trim and filter empty strings from search text", () => {
      const personWithMissingFields = {
        ...mockPerson,
        firstName: undefined,
        otherNames: undefined,
        otherLastNames: undefined,
      };
      const enriched = store.enrichPersonForSearch(personWithMissingFields);

      expect(enriched._searchText).toBe("smith");
    });
  });

  describe("initializeCache", () => {
    it("should fetch all people and enrich them", async () => {
      vi.mocked(peopleService.getAllForBallotEntry).mockResolvedValue([
        mockPerson,
        mockPerson2,
      ]);

      await store.initializePeopleCache("election-123");

      expect(peopleService.getAllForBallotEntry).toHaveBeenCalledWith(
        "election-123",
      );
      expect(store.peopleCache).toHaveLength(2);
      expect(store.peopleCache[0]._searchText).toBe("john smith");
      expect(store.peopleCache[1]._searchText).toBe("jane doe janet dough");
      expect(store.isCacheInitialized).toBe(true);
    });

    it("shares one request when the cache load is already in flight", async () => {
      let resolveFetch: (people: PersonDto[]) => void = () => {};
      vi.mocked(peopleService.getAllForBallotEntry).mockImplementation(
        () =>
          new Promise((resolve) => {
            resolveFetch = resolve;
          }),
      );

      const first = store.initializePeopleCache("election-123");
      const second = store.initializePeopleCache("election-123");
      resolveFetch([mockPerson]);
      await Promise.all([first, second]);

      expect(peopleService.getAllForBallotEntry).toHaveBeenCalledTimes(1);
      expect(store.peopleCache).toHaveLength(1);
    });

    it("should not fetch if already initialized", async () => {
      vi.mocked(peopleService.getAllForBallotEntry).mockResolvedValue([
        mockPerson,
      ]);

      await store.initializePeopleCache("election-123");
      await store.initializePeopleCache("election-123");

      expect(peopleService.getAllForBallotEntry).toHaveBeenCalledTimes(1);
    });

    it("should throw error if fetch fails", async () => {
      const error = new Error("Network error");
      vi.mocked(peopleService.getAllForBallotEntry).mockRejectedValue(error);

      await expect(store.initializePeopleCache("election-123")).rejects.toThrow(
        "Network error",
      );
      expect(store.isCacheInitialized).toBe(false);
    });
  });

  describe("SignalR handlePersonAdded", () => {
    it("should add eligible person to cache", async () => {
      store.isCacheInitialized = true;
      store.peopleCache = [];

      vi.mocked(peopleService.getById).mockResolvedValue(mockPerson);

      await store.handlePersonAdded({
        electionGuid: "election-123",
        personGuid: mockPerson.personGuid,
        action: "added",
        firstName: mockPerson.firstName,
        lastName: mockPerson.lastName,
        updatedAt: new Date().toISOString(),
      });

      expect(store.peopleCache).toHaveLength(1);
      expect(store.peopleCache[0].personGuid).toBe(mockPerson.personGuid);
      expect(store.peopleCache[0]._searchText).toBe("john smith");
    });

    it("should add ineligible person to cache", async () => {
      store.isCacheInitialized = true;
      store.peopleCache = [];

      const ineligiblePerson = {
        ...mockPerson,
        canReceiveVotes: false,
        ineligibleReasonCode: "X01",
      };
      vi.mocked(peopleService.getById).mockResolvedValue(ineligiblePerson);

      await store.handlePersonAdded({
        electionGuid: "election-123",
        personGuid: mockPerson.personGuid,
        action: "added",
        firstName: mockPerson.firstName,
        lastName: mockPerson.lastName,
        updatedAt: new Date().toISOString(),
      });

      expect(store.peopleCache).toHaveLength(1);
      expect(store.peopleCache[0].ineligibleReasonCode).toBe("X01");
    });

    it("should not add to cache if not initialized", async () => {
      store.isCacheInitialized = false;
      store.peopleCache = [];

      vi.mocked(peopleService.getById).mockResolvedValue(mockPerson);

      await store.handlePersonAdded({
        electionGuid: "election-123",
        personGuid: mockPerson.personGuid,
        action: "added",
        firstName: mockPerson.firstName,
        lastName: mockPerson.lastName,
        updatedAt: new Date().toISOString(),
      });

      expect(store.peopleCache).toHaveLength(0);
    });

    it("does not append a second cache row for the same person", async () => {
      store.isCacheInitialized = true;
      store.peopleCache = [];
      vi.mocked(peopleService.getById).mockResolvedValue(mockPerson);

      const event = {
        electionGuid: "election-123",
        personGuid: mockPerson.personGuid,
        action: "added" as const,
        firstName: mockPerson.firstName,
        lastName: mockPerson.lastName,
        updatedAt: new Date().toISOString(),
      };
      await store.handlePersonAdded(event);
      await store.handlePersonAdded(event);

      expect(store.peopleCache).toHaveLength(1);
      expect(peopleService.getById).toHaveBeenCalledTimes(1);
    });
  });

  describe("SignalR handlePersonUpdated", () => {
    it("should update existing person in cache", async () => {
      const initialEnriched = store.enrichPersonForSearch(mockPerson);
      store.isCacheInitialized = true;
      store.peopleCache = [initialEnriched];

      const updatedPerson = { ...mockPerson, firstName: "Johnny" };
      vi.mocked(peopleService.getById).mockResolvedValue(updatedPerson);

      await store.handlePersonUpdated({
        electionGuid: "election-123",
        personGuid: mockPerson.personGuid,
        action: "updated",
        firstName: "Johnny",
        lastName: mockPerson.lastName,
        updatedAt: new Date().toISOString(),
      });

      expect(store.peopleCache).toHaveLength(1);
      expect(store.peopleCache[0].firstName).toBe("Johnny");
      expect(store.peopleCache[0]._searchText).toBe("johnny smith");
    });

    it("should add person to cache if they become eligible", async () => {
      store.isCacheInitialized = true;
      store.peopleCache = [];

      const nowEligiblePerson = { ...mockPerson, canReceiveVotes: true };
      vi.mocked(peopleService.getById).mockResolvedValue(nowEligiblePerson);

      await store.handlePersonUpdated({
        electionGuid: "election-123",
        personGuid: mockPerson.personGuid,
        action: "updated",
        firstName: mockPerson.firstName,
        lastName: mockPerson.lastName,
        updatedAt: new Date().toISOString(),
      });

      expect(store.peopleCache).toHaveLength(1);
      expect(store.peopleCache[0].personGuid).toBe(mockPerson.personGuid);
    });

    it("should keep ineligible person in cache when they become ineligible", async () => {
      const initialEnriched = store.enrichPersonForSearch(mockPerson);
      store.isCacheInitialized = true;
      store.peopleCache = [initialEnriched];

      const ineligiblePerson = {
        ...mockPerson,
        canReceiveVotes: false,
        ineligibleReasonCode: "X01",
      };
      vi.mocked(peopleService.getById).mockResolvedValue(ineligiblePerson);

      await store.handlePersonUpdated({
        electionGuid: "election-123",
        personGuid: mockPerson.personGuid,
        action: "updated",
        firstName: mockPerson.firstName,
        lastName: mockPerson.lastName,
        updatedAt: new Date().toISOString(),
      });

      expect(store.peopleCache).toHaveLength(1);
      expect(store.peopleCache[0].ineligibleReasonCode).toBe("X01");
    });

    it("should notify onPersonUpdated listeners", async () => {
      const listener = vi.fn();
      const unsubscribe = store.onPersonUpdated(listener);
      const updateEvent = {
        electionGuid: "election-123",
        personGuid: mockPerson.personGuid,
        action: "updated" as const,
        firstName: "Johnny",
        lastName: mockPerson.lastName,
        updatedAt: new Date().toISOString(),
      };

      vi.mocked(peopleService.getById).mockResolvedValue(mockPerson);

      await store.handlePersonUpdated(updateEvent);

      expect(listener).toHaveBeenCalledWith(updateEvent);

      listener.mockClear();
      unsubscribe();
      await store.handlePersonUpdated(updateEvent);

      expect(listener).not.toHaveBeenCalled();
    });
  });

  describe("SignalR handlePersonDeleted", () => {
    it("should remove person from cache", () => {
      const enriched = store.enrichPersonForSearch(mockPerson);
      store.isCacheInitialized = true;
      store.peopleCache = [enriched];

      store.handlePersonDeleted({
        electionGuid: "election-123",
        personGuid: mockPerson.personGuid,
        action: "deleted",
        firstName: mockPerson.firstName,
        lastName: mockPerson.lastName,
        updatedAt: new Date().toISOString(),
      });

      expect(store.peopleCache).toHaveLength(0);
    });

    it("should not fail if cache is not initialized", () => {
      store.isCacheInitialized = false;
      store.peopleCache = [];

      expect(() => {
        store.handlePersonDeleted({
          electionGuid: "election-123",
          personGuid: mockPerson.personGuid,
          action: "deleted",
          firstName: mockPerson.firstName,
          lastName: mockPerson.lastName,
          updatedAt: new Date().toISOString(),
        });
      }).not.toThrow();
    });
  });

  describe("initializeSignalR person-update wiring", () => {
    it("registers PersonAdded/Updated/Deleted (not updatePeople)", async () => {
      const { signalrService } = await import("../services/signalrService");
      const handlers = new Map<string, (data: unknown) => void>();
      const mockConnection = {
        on: vi.fn((event: string, handler: (data: unknown) => void) => {
          handlers.set(event, handler);
        }),
      };
      vi.mocked(signalrService.connectToFrontDeskHub).mockResolvedValue(
        mockConnection as never,
      );

      await store.initializeSignalR();

      expect(handlers.has("PersonAdded")).toBe(true);
      expect(handlers.has("PersonUpdated")).toBe(true);
      expect(handlers.has("PersonDeleted")).toBe(true);
      expect(handlers.has("PersonVoteCountUpdated")).toBe(true);
      expect(handlers.has("updatePeople")).toBe(false);
    });

    it("registers person events once when initializeSignalR overlaps", async () => {
      const { signalrService } = await import("../services/signalrService");
      const on = vi.fn();
      let resolveConnect: (connection: { on: typeof on }) => void = () =>
        undefined;
      vi.mocked(signalrService.connectToFrontDeskHub).mockImplementation(
        () =>
          new Promise((resolve) => {
            resolveConnect = resolve;
          }) as never,
      );

      const first = store.initializeSignalR();
      const second = store.initializeSignalR();
      resolveConnect({ on });
      await Promise.all([first, second]);

      const addedCalls = on.mock.calls.filter(
        (call) => call[0] === "PersonAdded",
      );
      expect(addedCalls).toHaveLength(1);
      expect(signalrService.connectToFrontDeskHub).toHaveBeenCalledTimes(1);
    });

    it("PersonAdded event fetches person into cache", async () => {
      const { signalrService } = await import("../services/signalrService");
      const handlers = new Map<string, (data: unknown) => void>();
      const mockConnection = {
        on: vi.fn((event: string, handler: (data: unknown) => void) => {
          handlers.set(event, handler);
        }),
      };
      vi.mocked(signalrService.connectToFrontDeskHub).mockResolvedValue(
        mockConnection as never,
      );
      vi.mocked(peopleService.getById).mockResolvedValue(mockPerson);

      store.isCacheInitialized = true;
      store.peopleCache = [];

      await store.initializeSignalR();
      await handlers.get("PersonAdded")!({
        electionGuid: "election-123",
        personGuid: mockPerson.personGuid,
        action: "added",
        firstName: mockPerson.firstName,
        lastName: mockPerson.lastName,
        updatedAt: new Date().toISOString(),
      });

      // Handler is async; wait a tick for fetchPersonById
      await vi.waitFor(() => {
        expect(store.peopleCache).toHaveLength(1);
      });
      expect(store.peopleCache[0]?.personGuid).toBe(mockPerson.personGuid);
    });

    it("PersonDeleted event removes person from cache", async () => {
      const { signalrService } = await import("../services/signalrService");
      const handlers = new Map<string, (data: unknown) => void>();
      const mockConnection = {
        on: vi.fn((event: string, handler: (data: unknown) => void) => {
          handlers.set(event, handler);
        }),
      };
      vi.mocked(signalrService.connectToFrontDeskHub).mockResolvedValue(
        mockConnection as never,
      );

      const enriched = store.enrichPersonForSearch(mockPerson);
      store.isCacheInitialized = true;
      store.peopleCache = [enriched];

      await store.initializeSignalR();
      handlers.get("PersonDeleted")!({
        electionGuid: "election-123",
        personGuid: mockPerson.personGuid,
        action: "deleted",
        firstName: mockPerson.firstName,
        lastName: mockPerson.lastName,
        updatedAt: new Date().toISOString(),
      });

      expect(store.peopleCache).toHaveLength(0);
    });

    it("reloadPage soft re-fetches lists and rebuilds ballot cache", async () => {
      const { signalrService } = await import("../services/signalrService");
      const handlers = new Map<string, () => void>();
      const mockConnection = {
        on: vi.fn((event: string, handler: () => void) => {
          handlers.set(event, handler);
        }),
      };
      vi.mocked(signalrService.connectToFrontDeskHub).mockResolvedValue(
        mockConnection as never,
      );

      const refreshedList = [
        {
          personGuid: mockPerson.personGuid,
          firstName: mockPerson.firstName,
          lastName: mockPerson.lastName,
          fullName: mockPerson.fullName,
          canVote: true,
          canReceiveVotes: true,
        },
      ];
      const refreshedBallotEntry = [
        {
          ...mockPerson,
          voteCount: 2,
        },
        mockPerson2,
      ];
      vi.mocked(peopleService.getPersonList).mockResolvedValue(
        refreshedList as never,
      );
      vi.mocked(peopleService.getAllPersonDtos).mockResolvedValue([mockPerson]);
      vi.mocked(peopleService.getAllForBallotEntry).mockResolvedValue(
        refreshedBallotEntry as never,
      );

      // activeElectionGuid is set by list fetches; seed via fetchPeopleList.
      await store.fetchPeopleList("election-123");
      store.isCacheInitialized = true;
      store.peopleCache = [store.enrichPersonForSearch(mockPerson)];

      await store.initializeSignalR();
      expect(handlers.has("reloadPage")).toBe(true);

      handlers.get("reloadPage")!();

      await vi.waitFor(() => {
        expect(peopleService.getPersonList).toHaveBeenCalledWith(
          "election-123",
        );
        expect(peopleService.getAllPersonDtos).toHaveBeenCalledWith(
          "election-123",
        );
        expect(peopleService.getAllForBallotEntry).toHaveBeenCalledWith(
          "election-123",
        );
      });

      // Cache rebuilt from ballot-entry payload (not left with stale pre-import data).
      expect(store.isCacheInitialized).toBe(true);
      expect(store.peopleCache).toHaveLength(2);
      expect(store.peopleCache.map((p) => p.personGuid)).toEqual([
        mockPerson.personGuid,
        mockPerson2.personGuid,
      ]);
    });
  });
});
