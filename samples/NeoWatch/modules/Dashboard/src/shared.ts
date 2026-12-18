import type { ApproachesResult } from './generated/contracts'
export type Approach = ApproachesResult['items'][number]
type Inputs = 'date' | 'time' | 'search'
type Selects = 'speed' | 'sort'
type ElementFor<K> = K extends Inputs
  ? HTMLInputElement
  : K extends Selects
    ? HTMLSelectElement
    : K extends 'chart'
      ? SVGSVGElement
      : K extends 'refresh'
        ? HTMLButtonElement
        : HTMLElement
export function $<K extends string>(id: K) {
  const el = document.getElementById(id)
  if (!el) throw Error('Missing element ' + id)
  return el as unknown as ElementFor<K>
}
export const day = 86400000,
  LD = 384400
export const iso = (t: number) => new Date(t).toISOString().slice(0, 10)
export const utc = (t: string | number) => new Date(t).toISOString().slice(0, 16).replace('T', ' ') + ' UTC'
export const km = (n: number) => Math.round(n).toLocaleString('en-US') + ' km'
export const num = (n: number) => n.toLocaleString('en-US', { maximumFractionDigits: 2 })
