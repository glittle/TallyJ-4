import { describe, expect, it } from "vitest";
import buildInfo from "../../../build-info.json";
import versionJson from "../../../version.json";
import { formatBuildDate, getBuildDate } from "./version";

describe("build date display", () => {
  it("keeps a date-only stamp on that calendar day west of UTC", () => {
    // new Date("2026-06-29") is UTC midnight, which is June 28 in Edmonton.
    const shifted = new Intl.DateTimeFormat("en-US", {
      year: "numeric",
      month: "long",
      day: "numeric",
      timeZone: "America/Edmonton",
    }).format(new Date("2026-06-29"));
    expect(shifted).toBe("June 28, 2026");

    const shown = formatBuildDate(
      { buildTime: "unknown", buildDate: "2026-06-29" },
      "en-US",
      "America/Edmonton",
    );
    expect(shown).toBe("June 29, 2026");
  });

  it("shows a stamped build instant in local time", () => {
    const source = {
      buildTime: "2026-12-08T03:30:00.000Z",
      buildDate: "2026-06-29",
    };
    expect(formatBuildDate(source, "en-US", "UTC")).toBe("December 8, 2026");
    expect(formatBuildDate(source, "en-US", "America/Edmonton")).toBe(
      "December 7, 2026",
    );
  });

  it("uses the same build-info stamp the version endpoint returns", () => {
    expect(getBuildDate()).toBe(
      formatBuildDate(
        {
          buildTime: buildInfo.buildTime,
          buildDate: versionJson.buildDate,
        },
        "en",
      ),
    );
    expect(getBuildDate()).toBe("June 29, 2026");
  });
});
