import { mount } from "@vue/test-utils";
import { describe, expect, it } from "vitest";
import { primeOnlineVotingGateForTests } from "@/composables/useOnlineVotingGate";
import { i18n, pinia } from "@/test/setup";
import type { CountReconciliationReportDto } from "@/types";
import ReconciliationReportPanel from "../ReconciliationReportPanel.vue";

const stubs = {
  ElSkeleton: { template: "<div class='skeleton' />" },
  ElAlert: {
    props: ["title", "type"],
    template: "<div class='alert' :data-type='type'>{{ title }}</div>",
  },
  ElDescriptions: { template: "<div class='desc'><slot /></div>" },
  ElDescriptionsItem: {
    props: ["label"],
    template: "<div class='desc-item'>{{ label }}: <slot /></div>",
  },
  ElTable: {
    props: ["data"],
    template:
      "<div class='table'><div v-for='row in data' :key='row.kind + (row.personName || \"\")'>{{ row.kind }} {{ row.personName }}</div></div>",
  },
  ElTableColumn: { template: "<span />" },
  RouterLink: {
    props: ["to"],
    template: "<a class='fix-link' :href='to'><slot /></a>",
  },
};

function mountPanel(props: {
  report: CountReconciliationReportDto | null;
  loading?: boolean;
}) {
  return mount(ReconciliationReportPanel, {
    props: { electionGuid: "election-1", ...props },
    global: { plugins: [i18n, pinia], stubs },
  });
}

function report(
  overrides: Partial<CountReconciliationReportDto> = {},
): CountReconciliationReportDto {
  return {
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
      {
        kind: "FrontDeskVsBallots",
        frontDeskCount: 2,
        ballotCount: 1,
      },
    ],
    ...overrides,
  };
}

describe("ReconciliationReportPanel", () => {
  it("shows the ready banner when counts reconcile", () => {
    const wrapper = mountPanel({
      report: report({ isReconciled: true, mismatches: [] }),
    });

    expect(wrapper.find(".alert").text()).toContain(
      "Counts reconcile. Analyze and Finalize may proceed if other gates are clear.",
    );
    expect(wrapper.find(".alert").attributes("data-type")).toBe("success");
  });

  it("lists mismatch kinds and named voters", () => {
    const wrapper = mountPanel({ report: report() });

    expect(wrapper.find(".alert").text()).toContain("2");
    expect(wrapper.text()).toContain("Pending online ballot");
    expect(wrapper.text()).toContain("Ada Lovelace");
  });

  it("links a Front Desk vs ballots mismatch to Front Desk and the ballot list", () => {
    const wrapper = mountPanel({ report: report() });

    const hint = wrapper.get("[data-testid='front-desk-mismatch-hint']");
    expect(hint.text()).toContain(
      "Check voters in at Front Desk, or review the ballot list.",
    );
    const links = hint
      .findAll("a.fix-link")
      .map((link) => link.attributes("href"));
    expect(links).toEqual([
      "/elections/election-1/frontdesk",
      "/elections/election-1/ballots",
    ]);
  });

  it("hides the Front Desk hint when that mismatch is absent", () => {
    const wrapper = mountPanel({
      report: report({
        mismatches: [
          {
            kind: "PendingOnline",
            personName: "Ada Lovelace",
            onlineStatus: "Submitted",
          },
        ],
      }),
    });

    expect(
      wrapper.find("[data-testid='front-desk-mismatch-hint']").exists(),
    ).toBe(false);
  });

  it("hides a zero pending-online line when the host does not support online voting", () => {
    primeOnlineVotingGateForTests({ loaded: true, supported: false });
    const wrapper = mountPanel({
      report: report({ pendingOnlineCount: 0, mismatches: [] }),
    });

    const lines = wrapper.findAll(".desc-item").map((item) => item.text());
    expect(lines.some((line) => line.startsWith("Pending online"))).toBe(false);
  });

  it("keeps a pending-online count when the host does not support online voting", () => {
    primeOnlineVotingGateForTests({ loaded: true, supported: false });
    const wrapper = mountPanel({
      report: report({ pendingOnlineCount: 2, mismatches: [] }),
    });

    expect(wrapper.text()).toContain("Pending online");
    expect(wrapper.text()).toContain("2");
  });

  it("shows a skeleton while loading", () => {
    const wrapper = mountPanel({ report: null, loading: true });

    expect(wrapper.find(".skeleton").exists()).toBe(true);
  });
});
