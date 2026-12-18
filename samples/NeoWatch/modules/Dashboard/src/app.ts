import { createPlayer } from './features/timeline'
import { Scene } from './visualization/scene'
import { $, day, iso, utc, km, num, type Approach } from './shared'
import { renderList as renderRows, chart as renderChart } from './features/catalog'
import { catalog } from './client'
let scene: Scene | undefined,
  solar = true
try {
  scene = new Scene(document.querySelector('canvas')!)
} catch (e) {
  console.error(e)
  $('mode').textContent = '3D view requires WebGL 2'
}
const date = $('date'),
  time = $('time')
let data: Approach[] = [],
  selected: Approach | undefined,
  requestId = 0,
  abort: AbortController | undefined,
  trackTimer: number
const key = (a: Approach) => a.objectId + '@' + a.atUtc
const range = () => ({ from: date.value, to: iso(date.valueAsNumber + 6 * day) })
date.value = iso(Date.now())
function status(text: string, warn = false) {
  $('status').textContent = text
  $('status').classList.toggle('warn', warn)
}
const { run, seek, timeline, showTime } = createPlayer(
  scene,
  () => selected,
  () => solar,
)
$('zoomIn').onclick = () => scene?.zoomBy(1.35)
$('zoomOut').onclick = () => scene?.zoomBy(1 / 1.35)
$('focus').onclick = () => scene?.fit(true)
$('moon').onclick = () => scene?.fit(false, true)
$('fit').onclick = () => scene?.fit()
$('tilt').onclick = () => scene?.top()
$('solar').onclick = () => {
  if (!solar) {
    solar = true
    choose(selected)
  }
}
$('local').onclick = () => {
  if (solar) {
    solar = false
    choose(selected)
  }
}
function mode(text: string, warning: boolean) {
  $('mode').textContent = text
  $('mode').classList.toggle('scheme', warning)
}
function choose(item?: Approach) {
  abort?.abort()
  clearTimeout(trackTimer)
  run(0)
  selected = item
  scene?.clear()
  $('solar').classList.toggle('chosen', solar)
  $('local').classList.toggle('chosen', !solar)
  $('frame').textContent = solar ? 'Sun' : 'Moon'
  $('moon').hidden = solar
  $('frame').style.color = solar ? '#ffd892' : '#cad4e4'
  $('params').textContent = ''
  $('distance').textContent = '—'
  $('clock').textContent = item ? utc(item.atUtc) : ''
  time.disabled = true
  seek(0)
  renderList()
  chart()
  if (!item) {
    $('name').textContent = 'No flybys'
    for (const id of ['mode', 'clock', 'diameter', 'velocity', 'minimum', 'distance']) $(id).textContent = ''
    return
  }
  $('name').textContent = item.name
  $('diameter').textContent =
    item.diameterMinM == null
      ? '—'
      : Math.round(item.diameterMinM) + '–' + Math.round(item.diameterMaxM ?? item.diameterMinM) + ' m'
  $('velocity').textContent = num(item.speedKmPerSecond) + ' km/s'
  $('minimum').textContent = km(item.distanceKm)
  if (!scene) {
    mode('WebGL 2 required', true)
    return
  }
  if (item.objectId.startsWith('sample-')) {
    mode('DEMO · NO EPHEMERIS', true)
    return
  }
  mode('LOADING JPL EPHEMERIS…', true)
  abort = new AbortController()
  const signal = abort.signal
  trackTimer = setTimeout(async () => {
    try {
      const track = await catalog.positions(item, solar, signal)
      if (signal.aborted) return
      scene!.set(item, track)
      timeline('halfMinutes' in track ? track.halfMinutes : 1440)
      time.disabled = false
      $('params').textContent =
        'periodDays' in track
          ? 'Period ' +
            num(track.periodDays) +
            ' d   ·   i ' +
            track.inclinationDegrees.toFixed(2) +
            '°   ·   e ' +
            track.eccentricity.toFixed(3)
          : '48 h · 30 min intervals'
      showTime(0)
      mode(solar ? 'JPL HORIZONS · 3D ORBITS' : 'JPL HORIZONS · 3D FLYBY', false)
    } catch (e) {
      if (!signal.aborted) {
        console.error(e)
        mode('JPL ephemeris unavailable · ' + (e as Error).message, true)
      }
    }
  }, 180)
}
function renderList() {
  renderRows(data, selected, choose)
}
function chart() {
  renderChart(data, selected, choose)
}
$('search').oninput = $('sort').onchange = renderList
let readId = 0,
  lastRevision = -1
async function read() {
  if (!date.value) return
  const n = ++readId,
    query = range()
  const result = await catalog.read(query)
  if (n !== readId || query.from !== date.value) return
  $('range').textContent = query.from + ' — ' + query.to
  $('info').textContent =
    (result.source === 'demo' ? 'Demo data' : result.source) +
    ' · ' +
    (result.isComplete ? 'Last sync ' + utc(result.lastSyncUtc!) : 'Partial coverage')
  if (lastRevision === result.revision) return
  lastRevision = result.revision
  data = result.items
  const next =
    data.find((a) => selected && key(a) === key(selected)) ||
    [...data].sort((a, b) => a.distanceKm - b.distanceKm)[0]
  if (!next || !selected || JSON.stringify(next) !== JSON.stringify(selected)) choose(next)
  else {
    selected = next
    renderList()
    chart()
  }
}
async function sync(force = false) {
  if (!date.value) return
  const id = ++requestId
  $('refresh').disabled = true
  $('alert').textContent = ''
  status('Syncing…')
  try {
    await read()
    if (id !== requestId) return
    await catalog.sync(range(), force)
    if (id !== requestId) return
    await read()
    if (id === requestId) status('Up to date')
  } catch (e) {
    if (id !== requestId) return
    status('Local data', true)
    $('alert').textContent =
      'Sync unavailable (' + (e as Error).message + '). Some data may be missing.'
  } finally {
    if (id === requestId) $('refresh').disabled = false
  }
}
function changeDate(t: number) {
  if (!Number.isFinite(t)) {
    date.value = iso(Date.now())
    t = date.valueAsNumber
  }
  date.value = iso(t)
  lastRevision = -1
  data = []
  $('search').value = ''
  $('list').scrollTop = 0
  choose()
  sync()
}
date.onchange = () => changeDate(date.valueAsNumber)
$('today').onclick = () => changeDate(Date.now())
$('weekNext').onclick = () => changeDate(date.valueAsNumber + 7 * day)
$('weekBack').onclick = () => changeDate(date.valueAsNumber - 7 * day)
$('refresh').onclick = () => sync(true)
const events = new EventSource('/api/events')
events.onmessage = () => read().catch(() => status('Disconnected', true))
events.onerror = () => status('Disconnected', true)
events.onopen = () => {
  if ($('status').textContent === 'Disconnected') sync()
}
sync()
