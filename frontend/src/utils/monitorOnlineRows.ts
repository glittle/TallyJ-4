/**
 * Monitor computers and locations. An Online location or an OL computer
 * stays on the table when it has ballots. An empty one is omitted only
 * when online voting itself is hidden.
 */
export function isEmptyOnlineMonitorRow(options: {
  hideOnline: boolean;
  name?: string | null;
  computerCode?: string | null;
  ballotCount: number;
  voteCount?: number;
  onlineLabel: string;
}): boolean {
  if (!options.hideOnline) {
    return false;
  }
  if (options.ballotCount > 0 || (options.voteCount ?? 0) > 0) {
    return false;
  }
  const code = (options.computerCode ?? "").trim().toUpperCase();
  if (code === "OL") {
    return true;
  }
  const name = (options.name ?? "").trim();
  return name === options.onlineLabel || name === "locations.typeOnline";
}
