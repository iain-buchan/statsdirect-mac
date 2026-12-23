// Replay an independent R dagitty run against the exact graph module shipped in the editor.
// The test-only path check enumerates simple paths and does not call the editor's routines.
import { readFileSync } from 'node:fs'
import assert from 'node:assert/strict'
import { createHash } from 'node:crypto'

const [input, option] = process.argv.slice(2)
if (!input || (option && option !== '--oracle-only')) {
  throw new Error('Usage: node benchmark.mjs dagitty.ndjson [--oracle-only]')
}
const modelURL = new URL('../../Content/GraphicalModels/model.mjs', import.meta.url)
const editor = option === '--oracle-only' ? null : await import(modelURL.href)
const digest = p => createHash('sha256').update(readFileSync(p)).digest('hex')
console.log('Node', process.version, process.platform, process.arch)
console.log('R oracle SHA256', digest(input))
if (editor) console.log('Editor model SHA256', digest(modelURL))
else console.log('Checking the R oracle against independent path enumeration only')

const records = readFileSync(input,'utf8').trimEnd().split('\n').map(row => JSON.parse(row))
const boundsOnly = records.every(g => g.family === 'limit')
const key = (a,b) => a + '>' + b
const canonical = sets => sets.map(ids => [...ids].sort().join(',')).sort()
const isSubset = (mask, other) => (mask & other) === mask
const chosen = (eligible, mask) => eligible.filter((_,i) => (mask & 2 ** i) !== 0)

function pathTest({nodes, edges, exposure, outcome, eligible}) {
  const arrows = new Set(edges.map(([a,b]) => key(a,b)))
  const arrow = (a,b) => arrows.has(key(a,b))
  // For these fixtures it is cheap to enumerate all simple paths exhaustively.
  // For each collider precompute the set of measured nodes which activate it.
  const reached = new Map(nodes.map(a => [a,new Set([a])]))
  for (let i=0; i<nodes.length; ++i) {
    for (const [a,b] of edges) for (const z of reached.get(b)) reached.get(a).add(z)
  }
  const descendants = a => eligible.reduce((bits,z,i) => bits | (reached.get(a).has(z) ? 2 ** i : 0), 0)
  const predictions = new Map()
  let forbidden = 0
  function visit(path) {
    const current = path.at(-1)
    if (current !== outcome) {
      for (const v of nodes) {
        if (!path.includes(v) && (arrow(v,current) || arrow(current,v))) visit([...path,v])
      }
      return
    }
    const causal = path.slice(1).every((v,i) => arrow(path[i],v))
    if (causal) {
      for (const v of path.slice(1)) forbidden |= descendants(v)
    }
    let blockers = 0
    const colliders = [], meeting = []
    for (let i=1; i<path.length-1; ++i) {
      const v = path[i]
      if (arrow(path[i-1],v) && arrow(path[i+1],v)) {
        colliders.push(descendants(v))
        meeting.push(v)
      }
      else if (eligible.includes(v)) blockers |= 2 ** eligible.indexOf(v)
    }
    predictions.set(path.join(','), {
      causal, meeting, open:mask => !(mask & blockers) && colliders.every(desc => mask & desc)
    })
  }
  visit([exposure])
  const backPaths = [...predictions.values()].filter(p => !p.causal)
  return {
    test:mask => !(mask & forbidden) && !backPaths.some(p => p.open(mask)),
    checkPaths(mask, reply) {
      const unique = new Set()
      for (const path of reply.paths) {
        const id = path.ids.join(',')
        assert(!unique.has(id))
        unique.add(id)
        const prediction = predictions.get(id)
        assert(prediction)
        assert.equal(path.open,prediction.open(mask))
        assert.equal(path.kind,prediction.causal ? 'causal' : 'noncausal')
        assert.deepEqual(path.colliders,prediction.meeting)
      }
      if (!reply.pathsTruncated) assert.equal(unique.size,predictions.size)
      if (!(mask & forbidden) && backPaths.some(p => p.open(mask))) {
        assert(reply.paths.some(p => p.kind === 'noncausal' && p.open),
          'At least one open noncausal path should be visible when it prevents adjustment')
      }
    }
  }
}

function checkCycle(route, graph) {
  if (graph.acyclic) return assert.deepEqual(route, [])
  assert(route.length >= 2 && route[0] === route.at(-1), 'cycle must return to its start')
  assert.equal(new Set(route).size, route.length-1)
  for (let i=1; i<route.length; ++i) {
    assert(graph.edges.some(([a,b]) => a === route[i-1] && b === route[i]), 'cycle contains missing arrow')
  }
}

const totals = { graphs:0, acyclic:0, cyclic:0, latent:0, candidateSets:0, validSets:0,
  minimalCollections:0, multipleMinimalSets:0, emptySufficient:0, noMeasuredSet:0 }
const families = {}
const ids = new Set()
let failures = 0, analyses = 0, explained = 0, unlisted = 0
for (const g of records) {
  try {
    assert(!ids.has(g.id))
    ids.add(g.id)
    assert(g.nodes.length <= (boundsOnly ? 18 : 8))
    assert.deepEqual(g.eligible,g.nodes.filter(v=>v !== g.exposure && v !== g.outcome && !g.hidden.includes(v)))
    const model = {
      nodes:g.nodes.map(id => ({id, label:id, hidden:g.hidden.includes(id), time:null})),
      edges:g.edges, exposure:g.exposure, outcome:g.outcome, adjust:[]
    }
    const family = families[g.family] ??= {graphs:0, acyclic:0, candidateSets:0}
    ++totals.graphs
    ++family.graphs
    if (g.hidden.length) ++totals.latent
    checkCycle(g.cycle,g)
    if (editor) checkCycle(editor.cycle(model),g)
    if (!g.acyclic) {
      if (editor) assert.equal(editor.analyse(model).status,'cycle')
      ++totals.cyclic
      continue
    }
    ++totals.acyclic
    ++family.acyclic
    const check = pathTest(g)
    const valid = []
    assert.equal(g.valid.length, 2 ** g.eligible.length)
    for (const [mask,answer] of g.valid.entries()) {
      const z = chosen(g.eligible,mask)
      assert.equal(check.test(mask),answer, 'Path check versus R for [' + z.join(',') + ']')
      if (editor) assert.equal(editor.isAdjustmentSet(model,z),answer,'Mac versus R for [' + z.join(',') + ']')
      if (editor && !boundsOnly) {
        const reply = editor.analyse({...model,adjust:z})
        assert.equal(reply.valid,answer)
        check.checkPaths(mask,reply)
        ++analyses
        explained += reply.paths.length
      }
      ++totals.candidateSets
      ++family.candidateSets
      if (answer) { valid.push(mask); ++totals.validSets }
    }
    // Submasks are numerically smaller. A valid set is nonminimal precisely
    // when it contains a previously accepted minimal set.
    const accepted = []
    for (const mask of valid) if (!accepted.some(other=>isSubset(other,mask))) accepted.push(mask)
    const minimal = accepted.map(mask=>chosen(g.eligible,mask))
    assert.deepEqual(canonical(minimal),canonical(g.sets))
    if (editor) {
      const reply = editor.analyse(model)
      assert.equal(reply.status,'ready')
      if (boundsOnly) {
        const n = g.id === 'limit-8' ? 256 : 128
        assert.equal(g.sets.length,n)
        const all = new Set(canonical(g.sets))
        const shown = new Set(canonical(reply.sets))
        assert.equal(reply.sets.length,128)
        assert.equal(shown.size,128)
        assert.equal(reply.truncated,n>128)
        for (const set of shown) assert(all.has(set))
        for (const set of g.sets) {
          const selection = editor.analyse({...model,adjust:set})
          assert.equal(selection.valid,true)
          assert.equal(selection.truncated,n>128)
          ++analyses
          if (!shown.has(canonical([set])[0])) ++unlisted
        }
      } else {
        assert.equal(reply.truncated,false)
        assert.deepEqual(canonical(reply.sets),canonical(g.sets))
      }
      assert.equal(reply.valid,g.valid[0])
    }
    ++totals.minimalCollections
    if (minimal.length === 0) ++totals.noMeasuredSet
    if (minimal.length > 1) ++totals.multipleMinimalSets
    if (g.valid[0]) ++totals.emptySufficient
  } catch (error) {
    if (++failures <= 12) console.error(g.id, JSON.stringify(g).slice(0,1200), error.stack)
  }
}
console.log(JSON.stringify({totals,families,failures,proposedAnalyses:analyses,
  unlistedAnalyses:unlisted,verifiedPathRecords:explained},null,2))
assert.equal(failures,0)
if (boundsOnly) {
  assert.equal(totals.graphs,2)
  assert.equal(totals.candidateSets,81920)
  assert.equal(totals.validSets,8748)
  if (editor) {
    assert.equal(analyses,384)
    assert.equal(unlisted,128)
  }
  assert.deepEqual([...ids].sort(),['limit-7','limit-8'])
} else {
  assert.equal(families['labelled-3'].graphs,64)
  assert.equal(families['labelled-4'].graphs,4096)
  assert.equal(families['labelled-3'].acyclic,25)
  assert.equal(families['labelled-4'].acyclic,543)
  assert.equal(families['latent-3'].acyclic,25)
  assert.equal(families['latent-4'].acyclic,1629)
  for (let n=5;n<=8;n++) assert.equal(families['seeded-'+n].acyclic,128)
  assert.equal(families.target.graphs,22)
  assert.equal(totals.graphs,6348)
  assert.equal(totals.candidateSets,14101)
}
console.log('PASS', editor ? 'Mac graph engine, R dagitty and independent simple paths agree' :
                                  'R dagitty and independent simple paths agree')
