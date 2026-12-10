/**
 * One place that decides whether online voting is offered.
 * The host flag comes from sign-in capabilities. The election flag is
 * UseOnlineVoting. A restriction is the existing onlineVotingSuspended bit
 * (flagged list, frozen sends, or an owner restriction).
 */

export interface OnlineVotingElectionState {
  useOnlineVoting?: boolean | null;
  onlineVotingSuspended?: boolean | null;
}

export function electionHidesOnlineVoting(
  hostLoaded: boolean,
  hostSupported: boolean,
  election: OnlineVotingElectionState | null | undefined,
): boolean {
  if (hostLoaded && !hostSupported) {
    return true;
  }
  if (election?.onlineVotingSuspended === true) {
    return true;
  }
  if (election?.useOnlineVoting === false) {
    return true;
  }
  return false;
}

export function electionOnlineVotingRestricted(
  election: OnlineVotingElectionState | null | undefined,
): boolean {
  return election?.onlineVotingSuspended === true;
}
