import { mount } from "@vue/test-utils";
import { describe, expect, it } from "vitest";
import { i18n, pinia } from "@/test/setup";
import type {
  BallotsReport,
  BallotsSummaryReport,
  VotersByLocationReport,
} from "@/types";
import ReportingBallotReports from "../ReportingBallotReports.vue";
import ReportingVoterReports from "../ReportingVoterReports.vue";

const onlineKey = "locations.typeOnline";
const importedKey = "locations.typeImported";

function ballot(location: string, ballotId: number) {
  return {
    ballotCode: `A${ballotId}`,
    location,
    isOnline: location === onlineKey,
    isImported: location === importedKey,
    ballotId,
    locationId: ballotId,
    statusCode: "Ok",
    spoiled: false,
    votes: [
      {
        personName: "Ann Aar",
        spoiled: false,
        tieBreakRequired: false,
      },
    ],
  };
}

function ballotsReport(locations: string[]): BallotsReport {
  return {
    electionName: "Unit",
    isConventionOrNsa: false,
    isSingleNameTally: false,
    ballots: locations.map((location, index) => ballot(location, index + 1)),
  };
}

const locationRow = {
  totalVoters: 1,
  inPerson: 0,
  mailedIn: 0,
  droppedOff: 0,
  calledIn: 0,
  custom1: 0,
  custom2: 0,
  custom3: 0,
  online: 1,
  onlineKiosk: 0,
  imported: 0,
};

function mountBallots(selectedReport: string, reportData: unknown) {
  return mount(ReportingBallotReports, {
    props: {
      selectedReport,
      selectedReportName: selectedReport,
      reportData,
    },
    global: { plugins: [i18n] },
  });
}

function expectLocationWords(text: string) {
  expect(text).toContain("Online");
  expect(text).toContain("Imported");
  expect(text).toContain("Hall");
  expect(text).not.toContain(onlineKey);
  expect(text).not.toContain(importedKey);
}

describe("report location labels", () => {
  it("translates Online and Imported on Ballots (All for Review)", () => {
    const wrapper = mountBallots(
      "Ballots",
      ballotsReport([onlineKey, importedKey, "Hall"]),
    );

    expectLocationWords(wrapper.text());
  });

  it("translates Online on Ballots (Online Only)", () => {
    const wrapper = mountBallots("BallotsOnline", ballotsReport([onlineKey]));

    expect(wrapper.text()).toContain("Online");
    expect(wrapper.text()).not.toContain(onlineKey);
  });

  it("translates Online and Imported on Ballots Summary", () => {
    const report: BallotsSummaryReport = {
      electionName: "Unit",
      hasMultipleLocations: true,
      ballots: [onlineKey, importedKey, "Hall"].map((location, index) => ({
        ballotCode: `A${index + 1}`,
        location,
        locationId: index + 1,
        ballotId: index + 1,
        statusCode: "Ok",
        spoiled: false,
        spoiledVotes: 0,
      })),
    };
    const wrapper = mountBallots("BallotsSummary", report);

    expectLocationWords(wrapper.text());
  });

  it("translates Online and Imported on Voting Method by Venue", () => {
    const report: VotersByLocationReport = {
      electionName: "Unit",
      locations: [onlineKey, importedKey, "Hall"].map((locationName) => ({
        locationName,
        ...locationRow,
      })),
      total: { locationName: "Total", ...locationRow, totalVoters: 3 },
    };
    const wrapper = mount(ReportingVoterReports, {
      props: {
        selectedReport: "VotersByLocation",
        selectedReportName: "Voting Method by Venue",
        reportData: report,
      },
      global: { plugins: [i18n, pinia] },
    });

    expectLocationWords(wrapper.text());
  });
});
