import { Vector3 } from 'three'
import type { Trajectory, Encounter } from '../generated/contracts'
type State = Trajectory['asteroid'][number] | Encounter['asteroid'][number]
type XYZ = State['positionKm']
// Linear right-handed transformation from J2000 ecliptic to Y-up.
export function xyz(v: XYZ, scale: number) {
  return new Vector3(v.x, v.z, -v.y).divideScalar(scale)
}
export function sample(rows: State[], t: number, half: number, scale: number) {
  const last = rows.length - 1,
    f = Math.max(0, Math.min(last, ((t / half + 1) * last) / 2))
  const i = Math.min(last - 1, Math.floor(f)),
    u = f - i
  const a = rows[i],
    b = rows[i + 1],
    p = xyz(a.positionKm, scale),
    q = xyz(b.positionKm, scale)
  if (!('velocityKmPerSecond' in a && 'velocityKmPerSecond' in b)) return p.lerp(q, u)
  const seconds = (half * 120) / last
  return p
    .lerp(q, u * u * (3 - 2 * u))
    .addScaledVector(xyz(a.velocityKmPerSecond, scale), seconds * u * (1 - u) ** 2)
    .addScaledVector(xyz(b.velocityKmPerSecond, scale), seconds * u * u * (u - 1))
}
