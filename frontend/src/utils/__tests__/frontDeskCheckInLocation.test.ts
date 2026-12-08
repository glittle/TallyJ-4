import { describe, expect, it } from "vitest";
import { resolveFrontDeskCheckInLocationGuid } from "../frontDeskCheckInLocation";

const hall = { locationGuid: "hall" };
const centre = { locationGuid: "centre" };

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
});
