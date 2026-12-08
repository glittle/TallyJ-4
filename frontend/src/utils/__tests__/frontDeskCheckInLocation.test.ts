import { describe, expect, it } from "vitest";
import {
  frontDeskCheckInLocations,
  resolveFrontDeskCheckInLocationGuid,
} from "../frontDeskCheckInLocation";

const hall = { locationGuid: "hall" };
const centre = { locationGuid: "centre" };
const online = {
  locationGuid: "online-row",
  locationType: "Online",
  name: "Main Hall",
};
const imported = {
  locationGuid: "imported-row",
  locationType: "Imported",
  name: "Community Centre",
};
const namedOnline = {
  locationGuid: "hall",
  locationType: "Manual",
  name: "Online",
};

describe("resolveFrontDeskCheckInLocationGuid", () => {
  it("uses the Front Desk selection when it belongs to this election", () => {
    expect(resolveFrontDeskCheckInLocationGuid([hall, centre], "centre")).toBe(
      "centre",
    );
  });

  it("uses the only location when the selector is hidden", () => {
    expect(resolveFrontDeskCheckInLocationGuid([hall], null)).toBe("hall");
    expect(resolveFrontDeskCheckInLocationGuid([hall], "other-election")).toBe(
      "hall",
    );
  });

  it("does not guess when several locations exist and none is selected", () => {
    expect(resolveFrontDeskCheckInLocationGuid([hall, centre], null)).toBe(
      undefined,
    );
    expect(
      resolveFrontDeskCheckInLocationGuid([hall, centre], "other-election"),
    ).toBe(undefined);
  });

  it("sends a stored selection before this election's locations have loaded", () => {
    expect(resolveFrontDeskCheckInLocationGuid([], "hall")).toBe("hall");
    expect(resolveFrontDeskCheckInLocationGuid([], null)).toBeUndefined();
  });

  it("does not store a selected Online or Imported location", () => {
    expect(
      resolveFrontDeskCheckInLocationGuid([hall, centre, online], "online-row"),
    ).toBeUndefined();
    expect(
      resolveFrontDeskCheckInLocationGuid(
        [hall, centre, imported],
        "imported-row",
      ),
    ).toBeUndefined();
  });

  it("uses the only paper location when Online is also present", () => {
    expect(
      resolveFrontDeskCheckInLocationGuid([namedOnline, online], null),
    ).toBe("hall");
    expect(
      resolveFrontDeskCheckInLocationGuid([namedOnline, online], "online-row"),
    ).toBe("hall");
    expect(frontDeskCheckInLocations([namedOnline, online, imported])).toEqual([
      namedOnline,
    ]);
  });
});
