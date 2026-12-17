import { $, type Approach, km, num, utc } from '../shared'
import type { Scene } from '../visualization/scene'

export function createPlayer(
  scene: Scene | undefined,
  current: () => Approach | undefined,
  solar: () => boolean,
) {
  const time = $('time')
  let minutes = 0,
    direction = 0,
    limit = 1440,
    animateId = 0
  function showTime(value: number) {
    const selected = current()
    minutes = Math.max(-limit, Math.min(limit, value))
    time.value = String(minutes)
    const n = Math.round(Math.abs(minutes))
    $('offset').textContent = solar()
      ? 'T' + (minutes < 0 ? '−' : '+') + num(n / 1440) + ' d'
      : 'T' +
        (minutes < 0 ? '−' : '+') +
        String(Math.floor(n / 60)).padStart(2, '0') +
        ':' +
        String(n % 60).padStart(2, '0')
    if (!selected || !scene?.data) return
    $('clock').textContent = utc(Date.parse(selected.atUtc) + minutes * 60000)
    $('distance').textContent = km(scene.draw(minutes))
  }
  function run(dir: number) {
    cancelAnimationFrame(animateId)
    direction = scene?.data ? dir : 0
    $('play').textContent = direction ? 'Ⅱ' : '▶'
    $('reverse').classList.toggle('active', direction === -1)
    if (!direction) return
    if (minutes * direction >= limit) showTime(-direction * limit)
    let prev = performance.now()
    function step(now: number) {
      showTime(minutes + (direction * Math.min(100, now - prev) * Number($('speed').value)) / 1000)
      prev = now
      if (minutes * direction >= limit) run(0)
      else animateId = requestAnimationFrame(step)
    }
    animateId = requestAnimationFrame(step)
  }
  function seek(t: number) {
    run(0)
    showTime(t)
  }
  time.oninput = () => seek(+time.value)
  $('play').onclick = () => run(direction ? 0 : 1)
  $('reverse').onclick = () => run(direction === -1 ? 0 : -1)
  $('back').onclick = () => seek(minutes - (solar() ? 1440 : 60))
  $('forward').onclick = () => seek(minutes + (solar() ? 1440 : 60))
  $('closest').onclick = () => {
    scene?.fit()
    seek(0)
  }
  function timeline(span: number) {
    limit = span
    time.min = String(-span)
    time.max = String(span)
    const label = solar() ? num(span / 1440) + ' d' : '24 h'
    $('early').textContent = '−' + label
    $('late').textContent = '+' + label
    $('back').textContent = solar() ? '−1 d' : '−1 h'
    $('forward').textContent = solar() ? '+1 d' : '+1 h'
    $('speed').replaceChildren()
    for (const n of solar() ? [1, 15, 60] : [10, 60, 240])
      $('speed').add(
        new Option(
          solar() ? n + ' d/s' : n < 60 ? '10 min/s' : n / 60 + ' h/s',
          String(solar() ? n * 1440 : n),
        ),
      )
    $('speed').selectedIndex = 1
  }
  document.addEventListener('keydown', (e) => {
    if ((e.target as Element).matches('input,button,select,summary') || e.ctrlKey || e.altKey) return
    const action: string | undefined = (
      { ArrowLeft: 'back', ArrowRight: 'forward', Home: 'closest', ' ': 'play' } as Record<string, string>
    )[e.key]
    if (action) {
      e.preventDefault()
      $(action).click()
    }
  })

  return { seek, run, timeline, showTime }
}
