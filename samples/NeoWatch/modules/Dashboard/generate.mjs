import { readFileSync, writeFileSync, mkdirSync } from 'node:fs'
import { resolve } from 'node:path'
const base = process.argv[2] || '../../public'
const manifest = JSON.parse(readFileSync(resolve(base, 'neo.dashboard/module.json')))
function type(s, root = s, top = false) {
  if (s.$ref)
    return type(
      s.$ref
        .slice(2)
        .split('/')
        .reduce((r, k) => r[k], root),
      root,
    )
  const kinds = [].concat(s.type)
  if (kinds.includes('array')) return 'Array<' + type(s.items, root) + '>'
  if (kinds.includes('object'))
    return (
      '{' +
      Object.entries(s.properties)
        .map(([k, v]) => k + ': ' + type(v, root))
        .join('; ') +
      '}'
    )
  const scalar =
    kinds.includes('number') || kinds.includes('integer')
      ? 'number'
      : kinds.includes('boolean')
        ? 'boolean'
        : 'string'
  return scalar + (kinds.includes('null') && !top ? ' | null' : '')
}
const output = new Map()
for (const key of manifest.requires) {
  const [id, v] = key.split('@')
  const doc = JSON.parse(readFileSync(resolve(base, 'contracts', id, 'v' + v + '.json')))
  for (const [name, schema] of [
    [doc.type, doc.inputSchema],
    [doc.response, doc.outputSchema],
  ]) {
    if (name?.startsWith('Neo.')) output.set(name.split('.').pop(), type(schema, schema, true))
  }
}
const code =
  '// Generated from public contracts by generate.mjs\n' +
  Array.from(output, ([k, v]) => 'export type ' + k + ' = ' + v).join('\n') +
  '\n'
mkdirSync(resolve(import.meta.dirname,'src/generated'), { recursive: true })
const file = resolve(import.meta.dirname,'src/generated/contracts.ts')
if (process.argv.includes('--verify')) {
  if (readFileSync(file, 'utf8').replaceAll('\r\n', '\n') !== code)
    throw Error('Stale public types. Regenerate the dashboard.')
} else writeFileSync(file, code)
