import type {
  ApproachesResult,
  GetApproaches,
  GetEncounter,
  GetTrajectory,
  EnsureCoverage,
  RefreshApproaches,
  Trajectory,
  Encounter,
} from './generated/contracts'

async function api<T>(url: string, options?: RequestInit): Promise<T> {
  const r = await fetch('/api/' + url, options)
  const body = await r.json().catch(() => ({}))
  if (!r.ok) throw Error(body.code || r.status)
  return body
}

export const catalog = {
  read: (q: GetApproaches) => api<ApproachesResult>('approaches?' + new URLSearchParams(q)),
  sync: (q: EnsureCoverage | RefreshApproaches, force: boolean) =>
    api<number>(force ? 'refresh' : 'ensure', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(q),
    }),
  positions: (q: GetTrajectory | GetEncounter, solar: boolean, signal: AbortSignal) =>
    api<Trajectory | Encounter>(
      (solar ? 'trajectory?' : 'encounter?') + new URLSearchParams({ id: q.objectId, at: q.atUtc }),
      { signal },
    ),
}
