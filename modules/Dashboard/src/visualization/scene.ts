import * as T from 'three'
import { OrbitControls } from 'three/addons/controls/OrbitControls.js'
import type { Trajectory, Encounter, ApproachesResult } from '../generated/contracts'
import { xyz, sample } from './coordinates'
const V = T.Vector3,
  AU = 149597870.7,
  LD = 384400
function texture() {
  const c = document.createElement('canvas')
  c.width = c.height = 128
  const ctx = c.getContext('2d')!,
    g = ctx.createRadialGradient(64, 64, 0, 64, 64, 64)
  g.addColorStop(0, '#fff')
  g.addColorStop(0.24, '#ffffff70')
  g.addColorStop(1, '#ffffff00')
  ctx.fillStyle = g
  ctx.fillRect(0, 0, 128, 128)
  return new T.CanvasTexture(c)
}
export class Scene {
  private canvas: HTMLCanvasElement
  private gl: T.WebGLRenderer
  private world: T.Scene
  private cam: T.PerspectiveCamera
  private controls: OrbitControls
  private light: T.DirectionalLight
  private layer: T.Group
  private glow: T.CanvasTexture
  private labels: { obj: T.Mesh; label: HTMLSpanElement; size: number }[]
  private resize: ResizeObserver
  data: Trajectory | Encounter | null = null
  private half = 1
  private scale = 1
  private radius = 1
  private localRadius = 1
  private center = new V()
  private middle = new V()
  private second!: T.Mesh
  private rock!: T.Mesh
  private link!: T.Line
  constructor(canvas: HTMLCanvasElement) {
    this.canvas = canvas
    this.gl = new T.WebGLRenderer({ canvas, alpha: true, antialias: true })
    this.gl.setPixelRatio(Math.min(2, devicePixelRatio))
    this.world = new T.Scene()
    this.cam = new T.PerspectiveCamera(42, 1, 0.00001, 5000)
    this.cam.position.set(1.6, 3, 4)
    this.controls = new OrbitControls(this.cam, canvas)
    this.controls.zoomToCursor = true
    this.controls.addEventListener('change', () => this.paint())
    this.world.add(new T.AmbientLight(0xb7d3ff, 1.15))
    this.light = new T.DirectionalLight(0xfff6de, 2.4)
    this.light.position.set(-2, 4, 3)
    this.world.add(this.light)
    const stars = []
    for (let i = 0; i < 5800; i++) stars.push(...new V().randomDirection().multiplyScalar(1100).toArray())
    this.world.add(
      new T.Points(
        new T.BufferGeometry().setAttribute('position', new T.Float32BufferAttribute(stars, 3)),
        new T.PointsMaterial({
          color: 0xb6d5f7,
          size: 1.35,
          sizeAttenuation: false,
          transparent: true,
          opacity: 0.6,
        }),
      ),
    )
    this.layer = new T.Group()
    this.world.add(this.layer)
    this.glow = texture()
    this.labels = []
    this.resize = new ResizeObserver(() => {
      const w = canvas.clientWidth,
        h = canvas.clientHeight
      if (!w || !h) return
      this.cam.aspect = w / h
      this.cam.updateProjectionMatrix()
      this.gl.setSize(w, h, false)
      if (this.data) this.fit()
      else this.paint()
    })
    this.resize.observe(canvas)
  }
  line(points: T.Vector3[], color: number, opacity = 1, dashed = false) {
    const style = { color, transparent: true, opacity, depthWrite: false }
    const mat = dashed
      ? new T.LineDashedMaterial({ ...style, dashSize: this.radius * 0.02, gapSize: this.radius * 0.012 })
      : new T.LineBasicMaterial(style)
    const line = new T.Line(new T.BufferGeometry().setFromPoints(points), mat)
    if (dashed) line.computeLineDistances()
    this.layer.add(line)
    return line
  }
  body(text: string, color: number, size: number, bright = false) {
    const material = bright
      ? new T.MeshBasicMaterial({ color })
      : new T.MeshStandardMaterial({ color, roughness: 0.8, emissive: color, emissiveIntensity: 0.13 })
    const obj = new T.Mesh(new T.SphereGeometry(1, 36, 24), material)
    const halo = new T.Sprite(
      new T.SpriteMaterial({
        map: this.glow,
        color,
        transparent: true,
        opacity: 0.65,
        depthWrite: false,
        blending: T.AdditiveBlending,
      }),
    )
    halo.scale.setScalar(bright ? 7 : 3.3)
    obj.add(halo)
    this.layer.add(obj)
    const label = document.createElement('span')
    label.className = 'bodyLabel'
    label.textContent = text
    label.style.color = '#' + new T.Color(color).getHexString()
    this.canvas.parentElement!.append(label)
    this.labels.push({ obj, label, size })
    return obj
  }
  clear() {
    this.data = null
    for (const x of this.labels) x.label.remove()
    this.labels = []
    this.layer.traverse((o) => {
      if (o instanceof T.Line || o instanceof T.Mesh) {
        o.geometry.dispose()
        o.material.dispose()
      } else if (o instanceof T.Sprite) {
        o.material.dispose()
      }
    })
    this.layer.clear()
    this.paint()
  }
  set(item: ApproachesResult['items'][number], data: Trajectory | Encounter) {
    const solar = 'earth' in data
    this.clear()
    this.data = data
    this.half = solar ? data.halfMinutes : (data.stepMinutes * (data.asteroid.length - 1)) / 2
    this.scale = solar ? AU : LD
    const path = data.asteroid.map((row) => xyz(row.positionKm, this.scale))
    const other = (solar ? data.earth : data.moon).map((row) => xyz(row.positionKm, this.scale))
    const lunar = solar ? [] : data.moonOrbit.map((row) => xyz(row.positionKm, LD))
    const all = [...path, ...other, ...lunar, new V()]
    const lo = new V(Infinity, Infinity, Infinity),
      hi = lo.clone().negate()
    for (const p of all) {
      lo.min(p)
      hi.max(p)
    }
    this.center = lo.add(hi).multiplyScalar(0.5)
    this.radius = Math.max(...all.map((p) => this.center.distanceTo(p)))
    this.middle = path[(path.length - 1) / 2]
    this.localRadius = Math.max(...path.map((p) => this.middle.distanceTo(p)))
    this.line(path, 0xffb351, 0.98)
    if (!solar) this.line(lunar, 0xaed8fc, 0.5)
    this.line(other, solar ? 0x4ab9ff : 0xb2c9db, 0.82)
    const extent = Math.max(...all.map((p) => p.length()))
    const spacing = 2 ** Math.ceil(Math.log2(extent / 5))
    for (let r = spacing; r <= extent + spacing; r += spacing) {
      this.line(
        Array.from(
          { length: 161 },
          (_, i) => new V(r * Math.cos((i * Math.PI) / 80), 0, r * Math.sin((i * Math.PI) / 80)),
        ),
        0x699ec5,
        0.18,
      )
    }
    for (const axis of [new V(1, 0, 0), new V(0, 0, 1)]) {
      this.line([axis.clone().multiplyScalar(-extent), axis.clone().multiplyScalar(extent)], 0x658fab, 0.35)
    }
    // Drop lines show displacement above and below the ecliptic.
    const projected = path.map((p) => new V(p.x, 0, p.z))
    this.line(projected, 0xe89c55, 0.32, true)
    for (let i = 0; i < path.length; i += Math.ceil(path.length / 24))
      this.line([path[i], projected[i]], 0xe9a64a, 0.31)
    this.body(solar ? 'Sun' : 'Earth', solar ? 0xffde81 : 0x50baff, solar ? 13 : 14, solar)
    this.second = this.body(solar ? 'Earth' : 'Moon', solar ? 0x58baff : 0xcad4e4, solar ? 7 : 5)
    this.rock = this.body(item.name, 0xffb356, 5, true)
    this.link = this.line([new V(), new V()], 0x96eddf, 0.76, true)
    this.draw(0)
    this.fit()
  }
  fit(local = false, moon = false) {
    if (!this.data) return
    const center = moon ? new V() : local ? this.middle : this.center
    const r = moon ? 1.1 : local ? this.localRadius : this.radius
    const direction = this.cam.position.clone().sub(this.controls.target).normalize()
    this.controls.target.copy(center)
    this.cam.position.copy(center).addScaledVector(direction, (r * 3.25) / Math.min(1, this.cam.aspect))
    this.controls.minDistance = this.radius * 0.0005
    this.controls.maxDistance = this.radius * 30
    this.controls.update()
    this.paint()
  }
  top() {
    const target = this.controls.target
    const d = this.cam.position.distanceTo(target)
    this.cam.position.copy(target).add(new V(0, d, d * 0.0001))
    this.controls.update()
  }
  zoomBy(factor: number) {
    const target = this.controls.target
    this.cam.position.sub(target).divideScalar(factor).add(target)
    this.controls.update()
  }
  draw(minutes: number) {
    if (!this.data) return 0
    const a = sample(this.data.asteroid, minutes, this.half, this.scale)
    const b = sample('earth' in this.data ? this.data.earth : this.data.moon, minutes, this.half, this.scale)
    this.rock.position.copy(a)
    this.second.position.copy(b)
    const origin = 'earth' in this.data ? b : new V()
    const pos = this.link.geometry.attributes.position
    pos.setXYZ(0, ...origin.toArray())
    pos.setXYZ(1, ...a.toArray())
    pos.needsUpdate = true
    this.link.geometry.computeBoundingSphere()
    this.link.computeLineDistances()
    this.paint()
    return a.distanceTo(origin) * this.scale
  }
  paint() {
    const w = this.canvas.clientWidth,
      h = this.canvas.clientHeight
    this.cam.near = Math.max(0.000001, this.cam.position.distanceTo(this.controls.target) * 0.001)
    this.cam.updateProjectionMatrix()
    this.cam.updateMatrixWorld()
    const used: number[][] = []
    const points = this.labels.map(({ obj }) => obj.position.clone().project(this.cam))
    for (const { obj, label, size } of this.labels) {
      const depth = -obj.position.clone().applyMatrix4(this.cam.matrixWorldInverse).z
      obj.scale.setScalar((Math.max(0, depth) * size * 2 * Math.tan((this.cam.fov * Math.PI) / 360)) / h)
      const p = obj.position.clone().project(this.cam)
      const x = ((p.x + 1) * w) / 2,
        y = ((1 - p.y) * h) / 2
      label.hidden = depth <= 0 || x < 0 || x > w || y < 0 || y > h
      let dy = y - size - 20
      const crowded = (yy: number) =>
        used.some(([px, py]) => Math.abs(px - x) < 106 && Math.abs(py - yy) < 19) ||
        points.some(
          (p) => Math.abs(((p.x + 1) * w) / 2 - x) < 48 && Math.abs(((1 - p.y) * h) / 2 - yy - 7) < 18,
        )
      dy =
        [dy, y + size + 8, dy - 22, y + size + 30, dy - 44, y + size + 52].find(
          (v) => v > 0 && v < h - 18 && !crowded(v),
        ) ?? dy
      used.push([x, dy])
      label.style.left = Math.min(w - 55, Math.max(55, x)) + 'px'
      label.style.top = dy + 'px'
    }
    this.gl.render(this.world, this.cam)
  }
}
