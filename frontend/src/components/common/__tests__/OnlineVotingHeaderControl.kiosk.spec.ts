import { beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import ElementPlus from "element-plus";
import { createRouter, createWebHistory } from "vue-router";
import { i18n } from "@/test/setup";
import { primeOnlineVotingGateForTests } from "@/composables/useOnlineVotingGate";
import OnlineVotingHeaderControl from "../OnlineVotingHeaderControl.vue";

const electionState: { current: Record<string, unknown> | null } = {
  current: null,
};

vi.mock("@/domain/guestTellerAccess", () => ({
  isFullTeller: () => true,
}));

vi.mock("@/stores/electionStore", () => ({
  useElectionStore: () => ({
    get currentElection() {
      return electionState.current;
    },
    fetchElectionById: vi.fn().mockResolvedValue(undefined),
    updateOnlineVotingWindow: vi.fn().mockResolvedValue(undefined),
  }),
}));

async function mountHeader() {
  const router = createRouter({
    history: createWebHistory(),
    routes: [{ path: "/elections/:id", component: { template: "<div />" } }],
  });
  await router.push("/elections/election-1");
  await router.isReady();
  const wrapper = mount(OnlineVotingHeaderControl, {
    attachTo: document.body,
    global: { plugins: [i18n, ElementPlus, router] },
  });
  await flushPromises();
  return wrapper;
}

describe("OnlineVotingHeaderControl on a restricted election", () => {
  beforeEach(() => {
    document.body.innerHTML = "";
    primeOnlineVotingGateForTests({ loaded: true, supported: true });
    electionState.current = {
      electionGuid: "election-1",
      useOnlineVoting: true,
      onlineVotingSuspended: true,
      votingMethods: "P",
      onlineWhenOpen: null,
      onlineWhenClose: null,
      onlineCloseIsEstimate: true,
    };
  });

  it("lets a kiosk election open the window from the header", async () => {
    electionState.current = {
      ...electionState.current,
      votingMethods: "PMDK",
    };
    const wrapper = await mountHeader();

    expect(wrapper.find("[data-testid='set-online-voting-window']").exists()).toBe(
      true,
    );
    expect(wrapper.find("[data-testid='close-online-voting-header']").exists()).toBe(
      false,
    );

    await wrapper.get("[data-testid='set-online-voting-window']").trigger("click");
    await flushPromises();
    expect(document.body.textContent).toContain("Online Voting Opens");
    wrapper.unmount();
  });

  it("keeps a restricted election without kiosk from opening the window", async () => {
    electionState.current = {
      ...electionState.current,
      onlineWhenOpen: new Date(Date.now() - 60 * 60 * 1000).toISOString(),
      onlineWhenClose: new Date(Date.now() + 60 * 60 * 1000).toISOString(),
    };
    const wrapper = await mountHeader();

    expect(wrapper.find("[data-testid='set-online-voting-window']").exists()).toBe(
      false,
    );
    expect(wrapper.find("[data-testid='close-online-voting-header']").exists()).toBe(
      true,
    );
    wrapper.unmount();
  });

  it("does not offer the window when the host is off", async () => {
    primeOnlineVotingGateForTests({ loaded: true, supported: false });
    electionState.current = {
      ...electionState.current,
      votingMethods: "PMDK",
    };
    const wrapper = await mountHeader();

    expect(wrapper.find("[data-testid='set-online-voting-window']").exists()).toBe(
      false,
    );
    expect(wrapper.find("[data-testid='close-online-voting-header']").exists()).toBe(
      false,
    );
    wrapper.unmount();
  });
});
