import { mount } from "@vue/test-utils";
import { describe, expect, it } from "vitest";
import { i18n } from "@/test/setup";
import type { BallotsSummaryReport } from "@/types";
import ReportingBallotReports from "../ReportingBallotReports.vue";

function summaryReport(
  hasMultipleLocations: boolean,
  locations: string[],
): BallotsSummaryReport {
  return {
    electionName: "Unit",
    hasMultipleLocations,
    ballots: locations.map((location, index) => ({
      ballotCode: `A${index + 1}`,
      location,
      locationId: index + 1,
      ballotId: index + 1,
      statusCode: "Ok",
      spoiled: false,
      spoiledVotes: 0,
      teller1: "Alice",
    })),
  };
}

function mountSummary(report: BallotsSummaryReport) {
  return mount(ReportingBallotReports, {
    props: {
      selectedReport: "BallotsSummary",
      selectedReportName: "Ballots Summary",
      reportData: report,
    },
    global: { plugins: [i18n] },
  });
}

function headerTexts(wrapper: ReturnType<typeof mountSummary>) {
  return wrapper.findAll("th").map((header) => header.text());
}

describe("Ballots Summary location column", () => {
  it("hides Location when the election has one location", () => {
    const wrapper = mountSummary(summaryReport(false, [""]));

    expect(headerTexts(wrapper)).not.toContain("Location");
    expect(headerTexts(wrapper)).toEqual([
      "Ballot",
      "Status",
      "Spoiled Votes",
      "Teller 1",
      "Teller 2",
    ]);
    expect(wrapper.findAll("tbody td").map((cell) => cell.text())).toEqual([
      "A1",
      "Ok",
      "0",
      "Alice",
      "",
    ]);
  });

  it("shows filled Location cells when the election has more than one location", () => {
    const wrapper = mountSummary(
      summaryReport(true, ["Main Hall", "Side Hall"]),
    );

    expect(headerTexts(wrapper)).toContain("Location");
    const cells = wrapper
      .findAll("tbody tr")
      .map((row) => row.findAll("td").map((cell) => cell.text()));
    expect(cells[0]?.[1]).toBe("Main Hall");
    expect(cells[1]?.[1]).toBe("Side Hall");
  });
});
