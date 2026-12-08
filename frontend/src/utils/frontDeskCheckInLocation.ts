import { isReservedLocationType } from "./ballotStartRequirements";

type CheckInLocation = {
  locationGuid?: string | null;
  locationType?: string | null;
};

/**
 * Paper locations a teller can check someone in at.
 * Online and Imported are reserved by type, never by name.
 * A missing type is a paper location (stored type code null).
 */
export function frontDeskCheckInLocations<T extends CheckInLocation>(
  locations: ReadonlyArray<T>,
): T[] {
  return locations.filter(
    (location) =>
      Boolean(location.locationGuid) &&
      !isReservedLocationType(location.locationType),
  );
}

/**
 * Location stored on the voter at Front Desk check-in.
 * The desk's selection wins when it is a paper location of this election.
 * One paper location is used when the selector is hidden, including when
 * Online or Imported is also present. A reserved or foreign selection is
 * ignored once this election's locations are loaded.
 */
export function resolveFrontDeskCheckInLocationGuid(
  locations: ReadonlyArray<CheckInLocation>,
  selectedLocationGuid: string | null | undefined,
): string | undefined {
  if (locations.length === 0) {
    return selectedLocationGuid || undefined;
  }

  const guids = frontDeskCheckInLocations(locations)
    .map((location) => location.locationGuid)
    .filter((guid): guid is string => Boolean(guid));

  if (selectedLocationGuid && guids.includes(selectedLocationGuid)) {
    return selectedLocationGuid;
  }

  if (guids.length === 1) {
    return guids[0];
  }

  return undefined;
}
