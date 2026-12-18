import { $, day, LD, utc, km, num, type Approach } from '../shared'
const date = $('date')
export function renderList(
  data: Approach[],
  selected: Approach | undefined,
  choose: (item: Approach) => void,
) {
  const q = $('search').value.toLowerCase(),
    sort = $('sort').value as 'atUtc' | 'distanceKm' | 'speedKmPerSecond'
  const rows = data.filter((a) => a.name.toLowerCase().includes(q))
  rows.sort((a, b) =>
    sort === 'atUtc'
      ? Date.parse(a.atUtc) - Date.parse(b.atUtc)
      : (a[sort] - b[sort]) * (sort === 'distanceKm' ? 1 : -1),
  )
  $('count').textContent = String(rows.length)
  const list = $('list'),
    old = list.scrollTop
  list.replaceChildren()
  for (const a of rows) {
    const btn = document.createElement('button')
    btn.className = 'entry' + (a === selected ? ' active' : '')
    btn.setAttribute('aria-pressed', String(a === selected))
    for (const [tag, value] of [
      ['b', a.name],
      ['span', num(a.distanceKm / LD) + ' LD'],
      ['small', utc(a.atUtc).slice(5)],
      ['span', km(a.distanceKm)],
    ]) {
      const el = document.createElement(tag)
      el.textContent = value
      btn.append(el)
    }
    btn.onclick = () => choose(a)
    list.append(btn)
  }
  list.scrollTop = old
  if (!rows.length) list.textContent = 'No results'
}

export function chart(data: Approach[], selected: Approach | undefined, choose: (item: Approach) => void) {
  const svg = $('chart')
  svg.replaceChildren()
  function add(tag: string, attrs: Record<string, string | number>, label = '') {
    const node = document.createElementNS('http://www.w3.org/2000/svg', tag)
    for (const [k, v] of Object.entries(attrs)) node.setAttribute(k, String(v))
    node.textContent = label
    svg.append(node)
    return node
  }
  const max = Math.ceil(Math.max(1, ...data.map((a) => a.distanceKm / LD)))
  for (let i = 0; i < 3; i++) {
    const y = 114 - i * 48
    add('line', { x1: 60, x2: 952, y1: y, y2: y, stroke: '#293c4c' })
    add('text', { x: 0, y: y + 4, fill: '#96abbc', 'font-size': 12 }, num((max * i) / 2) + ' LD')
  }
  for (let i = 0; i < 7; i++)
    add(
      'text',
      { x: 124 + i * 127, y: 139, fill: '#aec1d0', 'text-anchor': 'middle', 'font-size': 13 },
      new Date(date.valueAsNumber + i * day).toLocaleDateString('en-US', {
        timeZone: 'UTC', month: 'short', day: 'numeric',
      }),
    )
  for (const a of [...data.filter((x) => x !== selected), ...(selected ? [selected] : [])]) {
    const active = a === selected
    const p = add('circle', {
      cx: 60 + ((Date.parse(a.atUtc) - date.valueAsNumber) / day) * 127,
      cy: 114 - ((a.distanceKm / LD) * 96) / max,
      r: active ? 6 : 4,
      fill: active ? '#ffbf69' : '#67dfc4',
    })
    const title = document.createElementNS('http://www.w3.org/2000/svg', 'title')
    title.textContent = a.name + ' · ' + km(a.distanceKm)
    p.append(title)
    p.onclick = () => {
      choose(a)
      document.querySelector('.entry.active')?.scrollIntoView({ block: 'nearest' })
    }
  }
}
