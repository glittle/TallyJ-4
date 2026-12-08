/**
 * Version information.
 * The product version and the Bahá'í date stay in version.json.
 * Commit, build time, and build numbers come from build-info.json, which CI
 * stamps before the frontend build. Locally those values are "unknown", and
 * the sidebar falls back to version.json's calendar date.
 */

import buildInfoJson from "../../../build-info.json";
import versionJson from "../../../version.json";
import { i18n } from "../locales";

const versionData = versionJson as VersionData;
const buildInfo = buildInfoJson as BuildInfo;

interface VersionData {
  version: string;
  buildDate: string;
  buildDateBadi: string;
}

interface BuildInfo {
  commit: string;
  buildTime: string;
  backendBuildNumber: string;
  frontendBuildNumber: string;
}

export interface BuildDateSource {
  buildTime?: string;
  buildDate?: string;
}

export const VERSION = versionData.version;

const dateOnly = /^(\d{4})-(\d{2})-(\d{2})$/;

/**
 * A date-only value has no time. Format that calendar day as written.
 * `new Date("2026-06-29")` is UTC midnight, which is still the previous
 * evening in timezones west of UTC, so the sidebar showed June 28.
 */
function formatCalendarDate(value: string, locale: string): string | null {
  const match = dateOnly.exec(value);
  if (!match) {
    return null;
  }
  const year = Number(match[1]);
  const month = Number(match[2]);
  const day = Number(match[3]);
  if (month < 1 || month > 12 || day < 1 || day > 31) {
    return null;
  }
  return new Intl.DateTimeFormat(locale, {
    year: "numeric",
    month: "long",
    day: "numeric",
    timeZone: "UTC",
  }).format(new Date(Date.UTC(year, month - 1, day)));
}

/**
 * A stamped instant is shown in the viewer's local timezone. Tests pass
 * `timeZone` to pin that zone. A date-only value keeps its calendar day.
 */
export function formatBuildDate(
  source: BuildDateSource,
  locale: string,
  timeZone?: string,
): string {
  const buildTime = source.buildTime?.trim() ?? "";
  if (buildTime && buildTime.toLowerCase() !== "unknown") {
    const calendar = formatCalendarDate(buildTime, locale);
    if (calendar) {
      return calendar;
    }
    const instant = new Date(buildTime);
    if (!Number.isNaN(instant.getTime())) {
      return new Intl.DateTimeFormat(locale, {
        year: "numeric",
        month: "long",
        day: "numeric",
        ...(timeZone ? { timeZone } : {}),
      }).format(instant);
    }
  }

  return (
    formatCalendarDate(source.buildDate ?? "", locale) ?? source.buildDate ?? ""
  );
}

export const getBuildDate = () =>
  formatBuildDate(
    { buildTime: buildInfo.buildTime, buildDate: versionData.buildDate },
    i18n.global.locale.value,
  );

export const getBuildDateBadi = () => {
  const raw = versionData.buildDateBadi; // e.g. "183.01.16"
  const parts = raw.split(".");
  if (parts.length !== 3) {
    return raw; // Fallback to raw string if parsing fails
  }
  const [year, month, day] = parts.map(Number);
  if (isNaN(year!) || isNaN(month!) || isNaN(day!)) {
    return raw; // Fallback to raw string if parsing fails
  }
  // Get localized month names from i18n - the first is the intercalary month, so we skip it for 1-based month indexing
  const monthNames = i18n.global.t("common.badi.monthNames").split(",");
  const monthName = monthNames[month!] || `Month ${month}`;
  return `${day} ${monthName} ${year}`;
};
