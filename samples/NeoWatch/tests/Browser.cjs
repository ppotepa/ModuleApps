const { chromium } = require('playwright-core')
;(async () => {
  const directory = require('fs').mkdtempSync('.test-browser-')
  console.log(directory)
  const b = await chromium.launch({
    channel: 'chrome',
    headless: true,
    args: ['--enable-unsafe-swiftshader'],
  })
  try {
    const p = await b.newPage({ viewport: { width: 1360, height: 960 } })
    p.on('pageerror', (e) => {
      console.error(e)
      process.exitCode = 1
    })
    p.on('console', (m) => {
      if (m.type() === 'error') console.log(m.text().slice(0, 200))
    })
    p.on('response', (r) => {
      if (r.status() >= 400) console.log(r.url(), r.status())
    })
    await p.goto(process.argv[2] || 'http://127.0.0.1:5081')
    const ready = async (label) => {
      await p.waitForFunction(
        (label) => document.querySelector('#mode').textContent.includes(label),
        label,
        { timeout: 36000 },
      )
      await p.waitForTimeout(300)
      console.log(await p.locator('.caption').innerText())
    }
    await ready('3D ORBITS')
    const shot = async (n) =>
      p.screenshot({ path: directory + '/' + n + '.png' })
    await shot('sun')
    await p.mouse.move(400, 370)
    await p.mouse.down()
    await p.mouse.move(570, 450, { steps: 10 })
    await p.mouse.up()
    await p.click('#forward')
    await shot('rotate')
    await p.click('#local')
    await ready('3D FLYBY')
    await shot('earth')
    await p.click('#moon')
    await shot('moon')
    await p.click('#solar')
    await ready('3D ORBITS')
    await p.locator('.entry').nth(1).click()
    await ready('3D ORBITS')
    await shot('second')
    await p.setViewportSize({ width: 390, height: 844 })
    await p.waitForTimeout(300)
    await shot('small')
  } finally {
    await b.close()
  }
})()
