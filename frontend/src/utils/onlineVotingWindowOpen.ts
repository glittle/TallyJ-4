/**
 * Whether online voting is on. Same rule as backend
 * OnlineVotingWindow.IsCurrentlyOpen: the setup flag is on, the open time is
 * set and has been reached, and the close time is unset or still ahead. The
 * exact close instant is off. An unset open time is off.
 *
 * The monitor and the dashboard both use this. Do not treat a stored open
 * time, or the setup flag alone, as on.
 */
export function isOnlineVotingOn(
  election: Parameters<typeof isOnlineVotingCurrentlyOpen>[0],
  nowMs: number = Date.now(),
): boolean {
  return isOnlineVotingCurrentlyOpen(election, nowMs);
}

/** Matches backend OnlineVotingWindow.IsCurrentlyOpen / voter submit. */
export function isOnlineVotingCurrentlyOpen(
  election:
    | {
        useOnlineVoting?: boolean | null;
        onlineWhenOpen?: Date | string | null;
        onlineWhenClose?: Date | string | null;
      }
    | null
    | undefined,
  nowMs: number = Date.now(),
): boolean {
  if (!election?.useOnlineVoting) {
    return false;
  }

  const openMs = toTimeMs(election.onlineWhenOpen);
  const closeMs = toTimeMs(election.onlineWhenClose);
  // An unset open time is not open. The exact close instant is closed.
  if (openMs === null || nowMs < openMs) {
    return false;
  }
  if (closeMs !== null && nowMs >= closeMs) {
    return false;
  }
  return true;
}

function toTimeMs(value: Date | string | null | undefined): number | null {
  if (value === null || value === undefined || value === "") {
    return null;
  }
  const ms =
    value instanceof Date ? value.getTime() : new Date(value).getTime();
  return Number.isNaN(ms) ? null : ms;
}
