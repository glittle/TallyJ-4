type CheckInLocation = {
  locationGuid?: string | null;
};

/**
 * Location stored on the voter at Front Desk check-in.
 * The desk's selection wins when it belongs to this election.
 * One location is used when the selector is hidden.
 * A selection from another election is ignored once this election's
 * locations are loaded.
 */
export function resolveFrontDeskCheckInLocationGuid(
  locations: ReadonlyArray<CheckInLocation>,
  selectedLocationGuid: string | null | undefined,
): string | undefined {
  const guids = locations
    .map((location) => location.locationGuid)
    .filter((guid): guid is string => Boolean(guid));

  if (guids.length === 0) {
    return selectedLocationGuid || undefined;
  }

  if (selectedLocationGuid && guids.includes(selectedLocationGuid)) {
    return selectedLocationGuid;
  }

  if (guids.length === 1) {
    return guids[0];
  }

  return undefined;
}
