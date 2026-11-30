import { describe, it, expect, vi, beforeEach } from "vitest";
import { mount } from "@vue/test-utils";
import { setActivePinia, createPinia } from "pinia";
import StageGroupedSidebarMenu from "../StageGroupedSidebarMenu.vue";
import { getGuestTellerRedirectPath } from "@/domain/guestTellerAccess";
import { STAGE_PAGES, STAGES } from "@/domain/electionStages";
import type { ElectionStage } from "@/domain/electionStages";

const mockRouterPush = vi.fn();
const mockRoutePath = vi.fn(() => "/elections/test-id");

vi.mock("vue-i18n", async (importOriginal) => {
  const actual = await importOriginal<typeof import("vue-i18n")>();
  return {
    ...actual,
    useI18n: () => ({
      t: (key: string) => key,
    }),
  };
});

vi.mock("vue-router", () => ({
  useRoute: () => ({
    get path() {
      return mockRoutePath();
    },
  }),
  useRouter: () => ({
    push: mockRouterPush,
  }),
}));

const mockSyncExpansionForElection = vi.fn();

vi.mock("@/stores/navUiStore", async () => {
  const { reactive } = await import("vue");
  const expansion = reactive<Record<string, boolean>>({});
  const stages = [
    "SettingUp",
    "GatheringBallots",
    "ProcessingBallots",
    "Finalized",
  ];
  return {
    useNavUiStore: () => ({
      sidebarGroupExpansion: expansion,
      setGroupExpanded: vi.fn((stage: string, val: boolean) => {
        expansion[stage] = val;
      }),
      toggleGroup: vi.fn((stage: string) => {
        expansion[stage] = !expansion[stage];
      }),
      syncExpansionForElection: (guid: string, stage: string) => {
        mockSyncExpansionForElection(guid, stage);
        for (const key of Object.keys(expansion)) {
          delete expansion[key];
        }
        for (const name of stages) {
          expansion[name] = name === stage;
        }
      },
    }),
  };
});

const globalStubs = {
  ElIcon: { template: "<span />" },
  Setting: { template: "<span />" },
  Monitor: { template: "<span />" },
  PieChart: { template: "<span />" },
  Document: { template: "<span />" },
  User: { template: "<span />" },
  UserFilled: { template: "<span />" },
  Location: { template: "<span />" },
  Tickets: { template: "<span />" },
  DataAnalysis: { template: "<span />" },
  Files: { template: "<span />" },
};

function mountMenu(props: {
  electionGuid?: string;
  currentStage?: ElectionStage;
  isGuestTeller?: boolean;
}) {
  return mount(StageGroupedSidebarMenu, {
    props: {
      electionGuid: "test-id",
      currentStage: "SettingUp",
      isGuestTeller: false,
      ...props,
    },
    global: { stubs: globalStubs },
  });
}

describe("StageGroupedSidebarMenu", () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    mockRouterPush.mockReset();
    mockSyncExpansionForElection.mockReset();
    mockRoutePath.mockReturnValue("/elections/test-id");
  });

  describe("expansion sync on election context", () => {
    it("syncs expansion for the election on mount (immediate watch)", () => {
      mountMenu({
        electionGuid: "election-a",
        currentStage: "GatheringBallots",
      });
      expect(mockSyncExpansionForElection).toHaveBeenCalledWith(
        "election-a",
        "GatheringBallots",
      );
    });

    it("syncs expansion when electionGuid prop changes", async () => {
      const wrapper = mountMenu({
        electionGuid: "election-a",
        currentStage: "SettingUp",
      });
      mockSyncExpansionForElection.mockClear();

      await wrapper.setProps({
        electionGuid: "election-b",
        currentStage: "Finalized",
      });

      expect(mockSyncExpansionForElection).toHaveBeenCalledWith(
        "election-b",
        "Finalized",
      );
    });
  });

  describe("admin mode (isGuestTeller=false)", () => {
    it("renders all 4 stage groups", () => {
      const wrapper = mountMenu({
        isGuestTeller: false,
        currentStage: "SettingUp",
      });
      const groups = wrapper.findAll(".stage-group");
      expect(groups).toHaveLength(STAGES.length);
    });

    it("marks the active stage group with is-active-stage class", () => {
      const wrapper = mountMenu({
        isGuestTeller: false,
        currentStage: "GatheringBallots",
      });
      const groups = wrapper.findAll(".stage-group");
      const activeGroups = groups.filter((g) =>
        g.classes().includes("is-active-stage"),
      );
      expect(activeGroups).toHaveLength(1);
      expect(activeGroups[0]!.find('[aria-current="true"]').exists()).toBe(
        true,
      );
    });

    it("active stage group header has aria-current=true", () => {
      const wrapper = mountMenu({
        isGuestTeller: false,
        currentStage: "ProcessingBallots",
      });
      const headers = wrapper.findAll(".stage-group__header");
      const currentHeader = headers.find(
        (h) => h.attributes("aria-current") === "true",
      );
      expect(currentHeader).toBeDefined();
    });

    it("reflects updated currentStage when prop changes", async () => {
      const wrapper = mountMenu({
        isGuestTeller: false,
        currentStage: "SettingUp",
      });
      let groups = wrapper.findAll(".stage-group");
      expect(groups[0]!.classes().includes("is-active-stage")).toBe(true);

      await wrapper.setProps({ currentStage: "GatheringBallots" });

      groups = wrapper.findAll(".stage-group");
      expect(groups[1]!.classes().includes("is-active-stage")).toBe(true);
      expect(groups[0]!.classes().includes("is-active-stage")).toBe(false);
    });

    it("does not render the teller page list directly (no teller branch)", () => {
      const wrapper = mountMenu({
        isGuestTeller: false,
        currentStage: "SettingUp",
      });
      expect(wrapper.findAll(".stage-group").length).toBeGreaterThan(0);
    });
  });

  describe("GuestTeller mode (isGuestTeller=true)", () => {
    it("does not render stage group headers", () => {
      const wrapper = mountMenu({
        isGuestTeller: true,
        currentStage: "GatheringBallots",
      });
      expect(wrapper.find(".stage-group__header").exists()).toBe(false);
      expect(wrapper.find(".stage-group").exists()).toBe(false);
    });

    it("renders only the current stage's non-admin pages", () => {
      const wrapper = mountMenu({
        isGuestTeller: true,
        currentStage: "GatheringBallots",
      });
      const pages = wrapper.findAll(".stage-group__page");
      const expectedPages = STAGE_PAGES["GatheringBallots"].filter(
        (p) => !p.adminOnly,
      );
      expect(pages).toHaveLength(expectedPages.length);
    });

    it("renders Enter Ballots and Front Desk during ProcessingBallots", () => {
      const wrapper = mountMenu({
        isGuestTeller: true,
        currentStage: "ProcessingBallots",
      });
      const pages = wrapper.findAll(".stage-group__page");
      expect(pages.map((p) => p.text())).toEqual([
        "ballots.management",
        "nav.frontDesk",
      ]);
    });

    it("renders landing and final results during Finalized", () => {
      const wrapper = mountMenu({
        isGuestTeller: true,
        currentStage: "Finalized",
      });
      const pages = wrapper.findAll(".stage-group__page");
      expect(pages).toHaveLength(2);
      expect(pages.map((p) => p.text())).toEqual([
        "elections.details",
        "results.showFinalResults",
      ]);
    });

    it("does not show FullTeller-only items during ProcessingBallots", () => {
      const wrapper = mountMenu({
        isGuestTeller: true,
        currentStage: "ProcessingBallots",
      });
      const text = wrapper.text();
      expect(text).toContain("ballots.management");
      expect(text).toContain("nav.frontDesk");
      expect(text).not.toContain("results.monitor");
      expect(text).not.toContain("results.calculateTally");
      expect(text).not.toContain("results.title");
      expect(text).not.toContain("results.reporting");
    });

    it("does not show FullTeller-only items during GatheringBallots", () => {
      const wrapper = mountMenu({
        isGuestTeller: true,
        currentStage: "GatheringBallots",
      });
      const text = wrapper.text();
      expect(text).toContain("nav.frontDesk");
      expect(text).not.toContain("nav.importBallots");
      expect(text).not.toContain("people.management");
      expect(text).not.toContain("elections.edit");
      expect(text).not.toContain("nav.tellers");
    });

    it("renders no pages when SettingUp (all admin-only)", () => {
      const wrapper = mountMenu({
        isGuestTeller: true,
        currentStage: "SettingUp",
      });
      const pages = wrapper.findAll(".stage-group__page");
      const expectedPages = STAGE_PAGES["SettingUp"].filter(
        (p) => !p.adminOnly,
      );
      expect(pages).toHaveLength(expectedPages.length);
    });
  });

  describe("teller redirect guard", () => {
    it("redirects teller to first page of current stage when route is outside stage pages", () => {
      mockRoutePath.mockReturnValue("/elections/test-id/tally");

      mountMenu({
        isGuestTeller: true,
        currentStage: "GatheringBallots",
        electionGuid: "test-id",
      });

      expect(mockRouterPush).toHaveBeenCalledWith(
        getGuestTellerRedirectPath("test-id", "GatheringBallots"),
      );
    });

    it("does not redirect a teller away from Front Desk during ProcessingBallots", () => {
      mockRoutePath.mockReturnValue("/elections/test-id/frontdesk");

      mountMenu({
        isGuestTeller: true,
        currentStage: "ProcessingBallots",
        electionGuid: "test-id",
      });

      expect(mockRouterPush).not.toHaveBeenCalled();
    });

    it("redirects a teller from Enter Ballots to Front Desk during GatheringBallots", () => {
      mockRoutePath.mockReturnValue("/elections/test-id/ballots");

      mountMenu({
        isGuestTeller: true,
        currentStage: "GatheringBallots",
        electionGuid: "test-id",
      });

      expect(mockRouterPush).toHaveBeenCalledWith(
        getGuestTellerRedirectPath("test-id", "GatheringBallots"),
      );
      expect(mockRouterPush).toHaveBeenCalledWith(
        "/elections/test-id/frontdesk",
      );
    });

    it("does not redirect teller when already on a valid stage page", () => {
      const tellerPages = STAGE_PAGES["GatheringBallots"].filter(
        (p) => !p.adminOnly,
      );
      if (tellerPages.length > 0) {
        mockRoutePath.mockReturnValue(tellerPages[0]!.routePath("test-id"));
        mountMenu({
          isGuestTeller: true,
          currentStage: "GatheringBallots",
          electionGuid: "test-id",
        });
        expect(mockRouterPush).not.toHaveBeenCalled();
      }
    });

    it("does not redirect teller already on Enter Ballots during ProcessingBallots", () => {
      mockRoutePath.mockReturnValue("/elections/test-id/ballots");
      mountMenu({
        isGuestTeller: true,
        currentStage: "ProcessingBallots",
        electionGuid: "test-id",
      });
      expect(mockRouterPush).not.toHaveBeenCalled();
    });

    it("does not redirect admins regardless of route", () => {
      mockRoutePath.mockReturnValue("/elections/test-id/some-other-page");
      mountMenu({ isGuestTeller: false, currentStage: "GatheringBallots" });
      expect(mockRouterPush).not.toHaveBeenCalled();
    });
  });

  describe("current page highlight", () => {
    it("marks the matching page with is-active", () => {
      const peoplePage = STAGE_PAGES.SettingUp.find((p) => p.key === "people");
      expect(peoplePage).toBeDefined();
      mockRoutePath.mockReturnValue(peoplePage!.routePath("test-id"));

      const wrapper = mountMenu({
        isGuestTeller: false,
        currentStage: "SettingUp",
        electionGuid: "test-id",
      });

      const active = wrapper.findAll(".stage-group__page.is-active");
      expect(active).toHaveLength(1);
      expect(active[0]!.text()).toContain(peoplePage!.i18nKey);
    });

    it("uses the sidebar active chip tokens, not a one-off hex", async () => {
      const { default: fs } = await import("node:fs");
      const { default: path } = await import("node:path");
      const { fileURLToPath } = await import("node:url");
      const dir = path.dirname(fileURLToPath(import.meta.url));
      const source = fs.readFileSync(
        path.resolve(dir, "../StageGroupedSidebarMenu.vue"),
        "utf8",
      );
      expect(source).toContain(
        "background-color: var(--color-sidebar-active) !important",
      );
      expect(source).toContain(
        "color: var(--color-sidebar-text-active) !important",
      );
    });
  });

  describe("page navigation", () => {
    it("calls router.push when a page item is clicked (admin)", async () => {
      const wrapper = mountMenu({
        isGuestTeller: false,
        currentStage: "SettingUp",
        electionGuid: "test-id",
      });
      const pages = wrapper.findAll(".stage-group__page");
      if (pages.length > 0) {
        await pages[0]!.trigger("click");
        expect(mockRouterPush).toHaveBeenCalledWith(
          STAGE_PAGES["SettingUp"][0]!.routePath("test-id"),
        );
      }
    });

    it("emits close-mobile-sidebar when a page is clicked", async () => {
      const wrapper = mountMenu({
        isGuestTeller: false,
        currentStage: "SettingUp",
        electionGuid: "test-id",
      });
      const pages = wrapper.findAll(".stage-group__page");
      if (pages.length > 0) {
        await pages[0]!.trigger("click");
        expect(wrapper.emitted("close-mobile-sidebar")).toBeTruthy();
      }
    });

    it("leaves modified and middle clicks to the browser", async () => {
      const wrapper = mountMenu({
        isGuestTeller: false,
        currentStage: "SettingUp",
        electionGuid: "test-id",
      });
      const page = wrapper.find(".stage-group__page");
      for (const modifiers of [
        { ctrlKey: true },
        { metaKey: true },
        { shiftKey: true },
        { altKey: true },
        { button: 1 },
      ]) {
        mockRouterPush.mockClear();
        await page.trigger("click", modifiers);
        expect(mockRouterPush).not.toHaveBeenCalled();
        expect(wrapper.emitted("close-mobile-sidebar")).toBeFalsy();
      }
    });

    it("opens only the current stage, and an accordion click does not switch stage", async () => {
      const wrapper = mountMenu({
        isGuestTeller: false,
        currentStage: "SettingUp",
        electionGuid: "test-id",
      });
      expect(
        wrapper
          .findAll(".stage-group")[0]!
          .find(".stage-group__pages")
          .exists(),
      ).toBe(true);
      expect(
        wrapper
          .findAll(".stage-group")[1]!
          .find(".stage-group__pages")
          .exists(),
      ).toBe(false);

      await wrapper
        .findAll(".stage-group")[1]!
        .find(".stage-group__header")
        .trigger("click");

      expect(
        wrapper
          .findAll(".stage-group")[1]!
          .find(".stage-group__pages")
          .exists(),
      ).toBe(true);
      expect(wrapper.findAll(".stage-group")[1]!.classes()).not.toContain(
        "is-active-stage",
      );
      expect(mockRouterPush).not.toHaveBeenCalled();

      await wrapper.setProps({ currentStage: "ProcessingBallots" });
      const after = wrapper.findAll(".stage-group");
      expect(after[1]!.find(".stage-group__pages").exists()).toBe(false);
      expect(after[2]!.find(".stage-group__pages").exists()).toBe(true);
      expect(after[2]!.classes()).toContain("is-active-stage");
    });

    it("uses links instead of menuitems", () => {
      const wrapper = mountMenu({
        isGuestTeller: false,
        currentStage: "SettingUp",
      });
      const pages = wrapper.findAll(".stage-group__page");
      expect(pages.length).toBeGreaterThan(0);
      for (const page of pages) {
        expect(page.element.tagName).toBe("A");
        expect(page.attributes("role")).toBeUndefined();
        expect(page.attributes("href")).toBeTruthy();
      }
      expect(wrapper.find("[role='menuitem']").exists()).toBe(false);
    });
  });
});
