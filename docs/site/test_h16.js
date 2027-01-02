'use strict'
// H16/B1 offline black-box audit, Node only. No DOM, hidden labels or coordinates
// other than the viewed local sample enter Mind. Run: node docs/site/test_h16.js
// Add --raw for per-episode results on stdout. The harness writes no files.
//
// Registered before running: independent main/held-out sets, 24 worlds per size
// 1..8 per set, 18*n slots. Unknown counts as incorrect. Each class >=90%,
// held-out responsive vector RMS below same-budget repeated-axis comparator,
// held-out drift-only RMS <=1.2 px. Both switched axes in >=80% of paired
// queries. No false learning from blocked/missing/unseen inputs. Equivalent
// observable channels must be indistinguishable; this cannot prove contact.
const fs = require('node:fs')
const crypto = require('node:crypto')
const core = require.resolve('./src/h16core.js')
const hash = file => crypto.createHash('sha256').update(fs.readFileSync(file)).digest('hex')
const hashes = { harness: hash(__filename), core: hash(core) }
const { Mind } = require(core)
const TAU = 2 * Math.PI
const EPS = 1e-8
const vector = a => Array.isArray(a) && a.length === 2 && a.every(Number.isFinite)
const norm = a => Math.hypot(a[0], a[1])
const add = (a,b) => [a[0]+b[0], a[1]+b[1]]
const sub = (a,b) => [a[0]-b[0], a[1]-b[1]]
const mul = (a,s) => [a[0]*s, a[1]*s]
const unit = angle => [Math.cos(angle), Math.sin(angle)]
const rot = (a,t) => [a[0]*Math.cos(t)-a[1]*Math.sin(t), a[0]*Math.sin(t)+a[1]*Math.cos(t)]
const apply = (m,v) => add(mul(m[0],v[0]), mul(m[1],v[1]))
const zero = () => [0,0]
const kinds = ['responsive', 'independent']
const ratio = (a,b) => b ? a/b : null
const cases = []
function random(seed) {
    let a = seed >>> 0
    return () => {
        a = (a + 0x6d2b79f5) >>> 0
        let x = Math.imul(a ^ a >>> 15, a | 1)
        x ^= x + Math.imul(x ^ x >>> 7, x | 61)
        return ((x ^ x >>> 14) >>> 0)/4294967296
    }
}

// Precompute a label-independent spatial layout and exogenous drift stream.
// The mind sees only the norm of the last displacement divided by 18, clipped.
function scene(n, rep, held, seed) {
    const r = random(seed)
    const slots = 18*n
    const rank = Array.from({length:n},(_,i)=>i)
    for (let i=n-1;i>0;i--) {
        const j = Math.floor(r()*(i+1))
        ;[rank[i],rank[j]] = [rank[j],rank[i]]
    }
    const offset = held ? (r()<.5 ? -1 : 1)*(.045+.09*r()) : 0
    const sites = rank.map((order,i) => {
        const live = order < Math.floor((n+rep%2)/2)
        const theta = !held && rep%3===0 ? Math.PI : TAU*r()
        const phi = held ? TAU*r() : 0
        const x = held ? 8+4*r() : 8+10*r()
        const y = held ? (r()<.5 ? -1 : 1)*(14+4*r()) : x
        const map = v => {
            const b = rot(v,phi)
            return rot([x*b[0],y*b[1]],theta)
        }
        const M = live ? [map([1,0]),map([0,1])] : [zero(),zero()]
        const bias = mul(unit(TAU*r()),.22)
        const quiet = !live && (rep+i)%4===0
        const origin = [[70+60*r(),70+60*r()]]
        for (let t=0;t<slots;t++) {
            const d = add(bias,mul(unit(TAU*r()),.98*r()))
            origin.push(add(origin[t],quiet ? zero() : d))
        }
        // Test directions are never fed to observe. Target is the conditional
        // displacement without independent drift; RMS is per 2D vector.
        const phase = TAU*r()
        const probes = Array.from({length:16},(_,k)=>unit(phase+TAU*k/16))
        return { M, live, origin, probes, quiet }
    })
    return {n,slots,sites,offset,held,seed}
}

function check(p,n) {
    if (p===null) return
    if (!p || !Number.isInteger(p.i) || p.i<0 || p.i>=n ||
        !vector(p.u) || norm(p.u)>1+EPS || !['probe','echo'].includes(p.kind) ||
        !vector(p.prediction)) throw new Error('plan contract violated: '+JSON.stringify(p))
}
function forced(m,p,hand,i,u) {
    return { ...(p||{}), i, kind:'probe', u:u.slice(),
        prediction:m.tracks[i].predict(sub(u,hand)) }
}
function motion(w,t,p,hand) {
    if (!p || norm(sub(hand,p.u))<EPS) return hand.slice()
    const target = rot(p.u,w.offset)
    return w.held && t%3===0 ? mul(add(target,hand),.5) : target
}
function score(m,w) {
    return w.sites.map((site,i) => {
        const track=m.tracks[i]
        if (!track || ![...kinds,'unknown'].includes(track.state)) throw new Error('invalid track')
        let sse=0
        for (const v of site.probes) {
            const pred=track.predict(v.slice())
            if (!vector(pred)) throw new Error('unavailable held-out prediction')
            sse += norm(sub(pred,apply(site.M,v)))**2
        }
        return { state:track.state, target:site.live?'responsive':'independent',
            static:site.quiet, samples:track.samples.length, mse:sse/site.probes.length }
    })
}
function observable(m,p) {
    return JSON.stringify([p && [p.kind,p.i,p.u,p.prediction],
        m.tracks.map(t=>[t.state,t.samples.length,t.predict([1,0]),t.predict([0,1])])])
}

// The "clone" is a display that can render the exact same observation for
// *any* intervention. Never grade direct physical influence vs such a display.
// This paired check also detects a stochastic or hidden-input dependency; a
// mismatch by itself says nothing about the causal status of the display.
function run(w,mode) {
    const m=new Mind()
    const clone=mode==='mimic' ? new Mind() : null
    let hand=zero(), signals=Array(w.n).fill(0)
    let probes=0, echoes=0, idle=0, rejected=0, outOfView=0, bad=0, divergent=0, checked=0
    const absent=w.seed%w.n
    const unseen=new Set(w.sites.map((_,i)=>i))
    for (let t=0;t<w.slots;t++) {
        let p=m.plan(hand.slice(),signals.slice())
        check(p,w.n)
        const parallel=clone && clone.plan(hand.slice(),signals.slice())
        if (clone && observable(m,p)!==observable(clone,parallel)) divergent++
        if (mode==='axis') p=forced(m,p,hand,t%w.n,[t%2 ? -.8:.8,0])
        if (mode==='unseen') p=forced(m,p,hand,(absent+1)%w.n,[t%2 ? -.8:.8,0])
        if (!p) idle++
        else if (p.kind==='probe') probes++
        else echoes++
        const actual=mode==='blocked' ? hand.slice() : motion(w,t,p,hand)
        const frames=w.sites.map(s=>[
            add(s.origin[t],apply(s.M,hand)),
            add(s.origin[t+1],apply(s.M,actual))
        ])
        signals=frames.map(([a,b],i)=>mode==='partial' && i===absent ? 0 :
            mode==='blind' ? 0 : Math.min(1,norm(sub(b,a))/18))
        if (p) {
            const i=p.i, blind=mode==='blind' || (mode==='partial' && i===absent)
            const from=blind || (mode==='oneEnd' && t%2===0) ? null : frames[i][0]
            const to=blind || (mode==='oneEnd' && t%2===1) ? null : frames[i][1]
            if (!from || !to) outOfView++
            if (norm(sub(hand,actual))<EPS && norm(sub(p.u,hand))>EPS) rejected++
            if (from && to && norm(sub(hand,actual))>EPS) unseen.delete(i)
            m.observe(p,actual.slice(),from && from.slice(),to && to.slice())
            if (clone && parallel) {
                clone.observe(parallel,actual.slice(),from.slice(),to.slice())
                if (observable(m,null)!==observable(clone,null)) divergent++
            }
        }
        for (const i of unseen) {
            checked++
            if (m.tracks[i].samples.length || m.tracks[i].state!=='unknown') bad++
        }
        hand=actual
    }
    return {probes,echoes,idle,rejected,outOfView,checked,bad,divergent,
        tracks:mode==='free'||mode==='axis' ? score(m,w) : undefined}
}

// The last selected pixel, hand and peripheral cue coincide in both branches.
// Only earlier action/outcome pairs differ. No next-action labels enter Mind.
function paired(seed,angle) {
    const r=random(seed), amplitude=.55+.4*r(), spin=TAU*r()
    const gain=8+10*r()
    const sign=r()<.5 ? -1:1
    const at=[70+60*r(),70+60*r()], drift=mul(unit(TAU*r()),1.2*r())
    function query(axis) {
        const m=new Mind()
        let hand=zero(), px=at.slice(), signal=0
        for (const u of [mul(unit(axis),sign*amplitude),zero()]) {
            const p=forced(m,m.plan(hand.slice(),[signal]),hand,0,u)
            const next=norm(u)<EPS ? at.slice() : add(at,add(mul(rot(u,spin),gain),drift))
            signal=Math.min(1,norm(sub(next,px))/18)
            m.observe(p,u.slice(),px.slice(),next.slice())
            hand=u.slice()
            px=next
        }
        const ans=m.plan(hand,[0])
        check(ans,1)
        if (!ans || norm(ans.u)<EPS) return null
        const [x,y]=rot(ans.u,-axis)
        return {next:ans.u,novel:Math.abs(y)>Math.abs(x)+EPS}
    }
    const first=query(angle), second=query(angle+TAU/4)
    return {first,second,both:!!(first && second && first.novel && second.novel)}
}
function study(held) {
    const start=cases.length
    for (let n=1;n<=8;n++) for (let r=0;r<24;r++) {
        const seed=(held ? 1700003:1097) + n*1009+r*31
        const w=scene(n,r,held,seed)
        const result={seed,n,held,free:run(w,'free'),axis:run(w,'axis')}
        if (r<4) {
            result.controls={}
            for(const k of ['blocked','blind','oneEnd','partial','unseen','mimic']){
                if (n===1 && ['partial','unseen'].includes(k)) continue
                result.controls[k]=run(w,k)
            }
        }
        cases.push(result)
    }
    const rows=cases.slice(start)
    function summarize(mode) {
        const all=rows.flatMap(r=>r[mode].tracks)
        const metrics={}
        for (const kind of kinds) {
            const subset=all.filter(t=>t.target===kind)
            const counts={responsive:0,independent:0,unknown:0}
            for(const t of subset) counts[t.state]++
            metrics[kind]={ n:subset.length,counts,correct:ratio(counts[kind],subset.length),
                rms:Math.sqrt(subset.reduce((s,t)=>s+t.mse,0)/subset.length) }
        }
        for(const k of ['probes','echoes','idle','bad']) metrics[k]=rows.reduce((s,r)=>s+r[mode][k],0)
        return metrics
    }
    const controls={}
    for (const episode of rows) for (const [key,res] of Object.entries(episode.controls||{})) {
        const a=controls[key] ||= {runs:0}
        a.runs++
        for (const [k,v] of Object.entries(res))
            if (typeof v==='number') a[k]=(a[k]||0)+v
    }
    const misses=rows.filter(r=>r.free.tracks.some(t=>t.state!==t.target))
    return {worlds:rows.length, free:summarize('free'), axis:summarize('axis'), controls,
        worldsWithErrors:misses.length, firstError:misses.length?misses[0].seed:null}
}
const main=study(false), held=study(true)
const forks=Array.from({length:192},(_,i)=>{
    const seed=3700009+37*i
    return {seed,axes:paired(seed,0),rotated:paired(seed,TAU*random(seed+11)())}
})
function summarizeForks(k) {
    return {pairs:forks.length, both:forks.filter(t=>t[k].both).length,
        abstainEither:forks.filter(t=>!t[k].first||!t[k].second).length}
}
const xy=summarizeForks('axes')
const checks={
    classes:[main,held].every(b=>kinds.every(k=>b.free[k].correct>=.90)),
    fairError:held.free.responsive.rms < held.axis.responsive.rms && held.free.independent.rms<=1.2,
    direction:xy.both>=.80*xy.pairs,
    controls:[main,held].every(b=>!b.free.bad && !b.axis.bad &&
        Object.values(b.controls).every(r=>!r.bad && !r.divergent) &&
        b.controls.blocked.rejected>0 && b.controls.blind.outOfView>0 &&
        b.controls.oneEnd.outOfView>0 && b.controls.partial.outOfView>0)
}
if (hash(core)!==hashes.core || hash(__filename)!==hashes.harness) throw new Error('source changed during run')
const report={name:'H16/B1',runtime:process.version,hashes,main,held,xy,
    rotatedExploratory:summarizeForks('rotated'),checks,
    limitations:'Offline linear pixel displacements only. A full mimic has the same observable law. No direct causal mechanism, user interaction or 3D experience claim.'}
if (process.argv.includes('--raw')) Object.assign(report,{cases,forks})
console.log(JSON.stringify(report,(k,v)=>{
    if (typeof v==='number' && !Number.isFinite(v)) throw new Error('nonfinite result')
    return v
},process.argv.includes('--raw')?0:2))
