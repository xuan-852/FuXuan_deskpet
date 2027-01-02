'use strict'
// Post-hoc, deterministic diagnosis of the website's actual Trial, not the
// alternate benchmark and not a browser/Unity/user test. No file writes.
// node docs/site/test_h16_scene.js > <managed H16 scratch>/scene-verified.json
const fs = require('node:fs')
const { createHash } = require('node:crypto')
const { Mind, Track } = require('./src/h16core.js')
const { Trial, World, size } = require('./src/h16world.js')
const files = [__filename, require.resolve('./src/h16world.js'), require.resolve('./src/h16core.js')]
const digest = () => files.map(p => createHash('sha256').update(fs.readFileSync(p)).digest('hex'))
const hashes = digest()
const sizes = [3, 5, 7], modes = ['mixed', 'gust', 'copy']
const seeds = process.argv.includes('--new-worlds')
    ? Array.from({ length: 40 }, (_,i)=>902766301 + 7919*i)
    : Array.from({ length: 24 }, (_, i) => 1626122601 + i)
const eps = 1e-8
const sub = (a,b) => [a[0]-b[0],a[1]-b[1]]
const norm = v => Math.hypot(...v)
const gap = (a,b) => norm(sub(a,b))
const same = (a,b) => JSON.stringify(a) === JSON.stringify(b)
const hit = (goal,err) => err <= Math.max(2,.25*norm(goal))
const rate = (num,den) => den ? num/den : null
function ensure(ok,key) { if (!ok) throw new Error(key) }

// Never send a mechanism, map, seed, hidden position or disturbance label to
// plan/observe. Clone the running world opaquely, for independent executions.
// Forking immediately after start is equivalent to replanning with the same
// notices: Trial.start has updated the coarse baseline but not moved the hand.
// Replay of EVERY original echo is a control for this assumption.
function fork(t) {
    const {world,mind,base,signals,still,covered,blocked} = t
    const state = structuredClone({world,mind,base,signals,still,covered,blocked})
    Object.setPrototypeOf(state.world,World.prototype)
    Object.setPrototypeOf(state.mind,Mind.prototype)
    for (const tr of state.mind.tracks) Object.setPrototypeOf(tr,Track.prototype)
    return Object.assign(Object.create(Trial.prototype),state,{pending:null,log:[],last:null})
}
const learned = m => [m.tracks,m.traces,[...m.done],m.previous]
const fixed = t => [t.world.tick,t.world.hand,t.base,t.signals,t.still,t.mind.hand,t.mind.previous,
    t.mind.executed,t.mind.anticipate,t.mind.serial,[...t.mind.done],t.mind.tracks]
const key = p => p && [p.i,p.kind,p.u,p.src && p.src.id]
function witness(t) {
    const seen = []
    const read = t.world.read.bind(t.world)
    Object.defineProperty(t.world,'read',{value(i) {
        const frame = read(i)
        seen.push({i,frame})
        return frame
    }})
    return seen
}
// Independent image reduction of the 8-bit patch actually read by the bench.
function center(p) {
    ensure(p instanceof Uint8ClampedArray && p.length === size*size,'patch')
    let x=0,y=0,w=0
    for(let j=0;j<p.length;j++) {
        if (p[j]<=30) continue
        const v=p[j]-30
        w+=v; x+=v*(j%size); y+=v*Math.floor(j/size)
    }
    return w>500 ? [x/w-(size-1)/2,y/w-(size-1)/2] : null
}
function checkPatch(reads,e) {
    ensure(reads.length===2 && reads.every(r=>r.i===e.i),'off-target patch')
    const first=center(reads[0].frame), last=center(reads[1].frame)
    ensure(first && last && gap(first,e.first)<eps && gap(last,e.last)<eps,'centroid')
    const observed=sub(last,first)
    if (e.moved) ensure(gap(e.dy,observed)<eps,'receipt')
    reads.length=0
    return observed
}

// One full step from a matched prefix. Include the learned (first echo) case,
// not only a trivially empty mind. Test loss of either half of the observation.
function lossControls(t,c) {
    for(const variant of ['covered','coverDuring','uncoverDuring','blocked','blockDuring','releaseDuring']) {
        const b=fork(t), reads=witness(b)
        const before = JSON.stringify(learned(b.mind)), at=b.world.hand.slice()
        const blind=['covered','coverDuring','uncoverDuring'].includes(variant)
        b.covered=['covered','uncoverDuring'].includes(variant)
        b.blocked=['blocked','releaseDuring'].includes(variant)
        const p=b.start()
        ensure(p, 'control with no proposal')
        b.covered=blind && variant!=='uncoverDuring'
        b.blocked=!blind && variant!=='releaseDuring'
        const e=b.finish()
        const row=c[variant] ??= {n:0,learned:0,badRead:0,badMotion:0,
            zeroReads:0,oneRead:0,twoReads:0,originalBadRead:0}
        row.n++
        if(JSON.stringify(learned(b.mind))!==before) row.learned++
        if (reads.length===0) row.zeroReads++
        if (reads.length===1) row.oneRead++
        if (reads.length===2) row.twoReads++
        // A blind start withholds both samples: no orphan patch upon reveal.
        // Preserve the first run's mistaken one-read expectation separately.
        const expected=blind ? variant==='coverDuring' ? 1 : 0 : 2
        const original=variant==='uncoverDuring' ? 1 : expected
        const invalid=e.seen===blind || reads.some(r=>r.i!==e.i)
        if (invalid || reads.length!==expected) row.badRead++
        if (invalid || reads.length!==original) row.originalBadRead++
        if (gap(e.actual,blind?p.plan.u:at)>eps || (!blind && e.moved)) row.badMotion++
    }
}

function counterfactual(t, histories) {
    const p = t.pending.plan, src=p.src
    const prior = histories[src.i].find(x=>x.id===src.id)
    ensure(src.i!==p.i && prior && gap(src.du,prior.du)<eps && gap(src.dy,prior.dy)<eps,'non-observed source')
    const alternate = histories[src.i].findLast(x=>x.id!==src.id && gap(x.dy,src.dy)>eps)
    const initial = JSON.stringify(fixed(t))
    function run(kind) {
        const b=fork(t)
        if(kind==='delete') b.mind.traces=b.mind.traces.filter(x=>x.id!==src.id)
        if(kind==='swap') b.mind.traces=b.mind.traces.map(x=>x.id===src.id?structuredClone(alternate):x)
        const reads=witness(b), decision=b.start()
        ensure(JSON.stringify(fixed(b))===initial,'unmatched fork')
        if(!decision) return null
        if(kind==='copy') {
            // Counterfactual actuator only. Same time, target and initial hand.
            // Translate by the achieved source delta, clipped to the same disk.
            const u=b.world.hand.map((x,i)=>x+src.du[i])
            const scale=Math.max(1,norm(u))
            decision.plan.u=u.map(x=>x/scale)
        }
        const event=b.finish(), dy=checkPatch(reads,event)
        return {key:key(event.plan),hand:event.actual,i:event.i,dy,
            changed:gap(event.actual,p.u)>eps,redirected:p.i!==event.i}
    }
    const replay=run('same'), absent=run('delete')
    ensure(replay && same(replay.key,key(p)), 'unmatched replay action')
    ensure(same(absent?.key ?? null,key(t.pending.shadow)), 'disagrees with scene deletion control')
    return {replay,absent,swap:alternate && run('swap'),alternate,copy:run('copy')}
}

// Use only measured, eligible earlier outcomes of this same location as
// possible replacements. A conflict invalidates that location's history.
function remember(histories,e) {
    if(e.conflict) histories[e.i]=[]
    if(e.seen && e.moved && e.state==='responsive' && norm(e.dy)>=5 && e.error<3)
        histories[e.i].push({id:e.id,i:e.i,du:e.delta,dy:e.dy})
}

function evaluateEcho(e,cf,dy) {
    const src=e.plan.src, target=src.dy
    ensure(gap(cf.replay.hand,e.actual)<eps && gap(cf.replay.dy,dy)<eps,'unmatched replay effect')
    const err=gap(target,dy), copy=gap(target,cf.copy.dy)
    ensure(gap(e.plan.u,e.actual)<eps && Math.abs(e.gap-err)<eps && e.matched===hit(target,err),'echo scoring')
    function changed(other) {
        return !other ? 'stopped' : other.changed ? 'hand' : other.redirected ? 'placeOnly' : 'same'
    }
    const swapped=cf.swap && cf.swap.key[3]===cf.alternate.id && !cf.swap.redirected
    return {at:e.id,source:src.id,sourcePlace:src.i,destination:e.i,
        err,copy,matched:hit(target,err),copyMatched:hit(target,copy),
        copyClipped:gap(sub(cf.copy.hand,sub(e.actual,e.delta)),src.du)>eps,
        wins:copy-err>eps,ties:Math.abs(copy-err)<=eps,
        delete:changed(cf.absent),swap:cf.alternate?changed(cf.swap):'unavailable',
        swapSource:cf.alternate?.id ?? null,swapTracksNewEffect:swapped
          ? gap(cf.swap.dy,cf.alternate.dy)<gap(dy,cf.alternate.dy)-eps : null}
}

// Flip an acknowledged location selected by recency, never by hidden type.
// In the second arm wait for a natural plan targeting a known site, then flip
// after reading its first patch, while the action is in flight. No forced probe.
function disruption(t, recent, slots, during) {
    let site=-1, when=-1, state=null, reads=0, conflict=null, unknown=null, change=null
    const known = i => t.mind.tracks[i].state!=='unknown'
    function flip(i,k) {
        site=i; when=k; state=t.mind.tracks[i].state
        t.disturb(site)
    }
    if(!during) {
        const i=recent.find(known)
        if(i===undefined) return null
        flip(i,0)
    }
    for(let k=0;k<slots;k++) {
        const turn=t.start()
        if(!turn) break
        if(during && site<0 && known(turn.plan.i)) flip(turn.plan.i,k)
        const e=t.finish()
        if(site<0 || e.i!==site) continue
        reads++
        if(e.conflict) conflict ??= k-when+1
        if(e.state==='unknown') unknown ??= k-when+1
        if(e.state!==state && e.state!=='unknown') change ??= k-when+1
    }
    if(site<0) return null
    // First use of the hidden mechanism: final scoring, after decisions.
    const goal=truth(t,site)
    const end=t.mind.tracks[site].state
    return {site,when,state,goal,reads,conflict,unknown,change,
        initiallyCorrect:state!==goal,correct:end===goal,end}
}
function truth(t,i) {
    return t.world.places[i].mechanism==='wind'?'independent':'responsive'
}

function scene(n,seed,mode) {
    const slots=24*n, half=slots/2
    const row={n,seed,mode,slots,steps:0,probes:0,echoes:[],learned:{},sameProbe:0,repeatedEdge:0,
        halted:false,conflicts:0,controls:{},errors:[],blindCases:0}
    const t=new Trial(n,seed,mode), reads=witness(t)
    const history=Array.from({length:n},()=>[])
    const hash=createHash('sha256'), recent=[], probes=new Set(), edges=new Set()
    let mid, midRecent, firstKnown, seenEcho=false
    for(let k=0;k<slots;k++) {
        if(k===half) { mid=fork(t); midRecent=recent.slice() }
        const turn=t.start()
        if(!turn) {
            row.halted=true
            if(!mid) { mid=fork(t); midRecent=recent.slice() }
            break
        }
        const p=turn.plan
        if(!firstKnown && t.mind.tracks[p.i].state!=='unknown') firstKnown=fork(t)
        if(k===0 || p.src && !seenEcho) {
            lossControls(t,row.controls)
            row.blindCases++
        }
        const cf=p.src && counterfactual(t,history)
        const e=t.finish()
        ensure(e.seen && e.moved && norm(e.actual)<=1+eps,'unexpected nominal execution')
        const dy=checkPatch(reads,e)
        row.steps++
        hash.update(JSON.stringify([key(p),e.actual,dy,e.state,e.conflict,e.discovered]))
        recent.unshift(e.i)
        if(e.conflict) row.conflicts++
        if(p.kind==='probe') {
            const tag=[p.i,...e.delta.map(x=>Math.round(x*1e6))].join(':')
            if(probes.has(tag)) row.sameProbe++
            probes.add(tag)
            row.probes++
        } else {
            ensure(p.kind==='echo' && cf,'unexpected proposal')
            seenEcho=true
            const tag=p.src.i+'>'+e.i
            if(edges.has(tag)) row.repeatedEdge++
            edges.add(tag)
            row.echoes.push(evaluateEcho(e,cf,dy))
        }
        remember(history,e)
    }
    row.transcript=hash.digest('hex')
    row.atRestBeforePerturbation=mid.world.tick<half
    row.between=disruption(fork(mid),midRecent,half,false)
    row.during=disruption(fork(mid),[],half,true)
    row.firstKnown=firstKnown ? disruption(firstKnown,[],half,true) : null
    for(let i=0;i<n;i++) {
        const expected=truth(t,i), actual=t.mind.tracks[i].state
        const column=row.learned[expected] ??= {responsive:0,independent:0,unknown:0}
        column[actual]++
        if(expected!==actual) row.errors.push({site:i,expected,actual})
    }
    return row
}

function summary(rows) {
    const echoes=rows.flatMap(r=>r.echoes)
    const total = f => rows.reduce((sum,r)=>sum+f(r),0)
    const count = p => echoes.filter(p).length
    function distribution(key) {
        const result={}
        for(const e of echoes) result[e[key]]=(result[e[key]]||0)+1
        return result
    }
    function perturb(key) {
        const changed=rows.map(r=>r[key]).filter(Boolean), valid=changed.filter(s=>s.initiallyCorrect)
        return {eligible:changed.length,unavailable:rows.length-changed.length,
            wrongBefore:changed.length-valid.length,initiallyRight:valid.length,
            neverObservedAgain:valid.filter(s=>!s.reads).length,
            conflict:valid.filter(s=>s.conflict!==null).length,
            returnedToUnknown:valid.filter(s=>s.unknown!==null).length,
            finallyCorrect:valid.filter(s=>s.correct).length,
            failedSeeds:rows.filter(r=>r[key]?.initiallyCorrect && !r[key].correct).map(r=>r.seed)}
    }
    const controls={}
    for(const r of rows) for(const [variant,data] of Object.entries(r.controls)) {
        const x=controls[variant] ??= {}
        for(const [key,value] of Object.entries(data)) x[key]=(x[key]||0)+value
    }
    return {n:rows[0].n,mode:rows[0].mode,runs:rows.length,
        earlyIdle:total(r=>+r.halted),probes:total(r=>r.probes),probeExactRepeat:total(r=>r.sameProbe),
        wrongOrUnknown:total(r=>r.errors.length),locations:total(r=>r.n),conflicts:total(r=>r.conflicts),
        withoutEcho:rows.filter(r=>!r.echoes.length).map(r=>r.seed),
        echoes:echoes.length,repeatedSourceDestination:total(r=>r.repeatedEdge),
        matches:count(e=>e.matched),copyMatches:count(e=>e.copyMatched),clippedCopy:count(e=>e.copyClipped),
        wins:count(e=>e.wins),ties:count(e=>e.ties),losses:count(e=>!e.wins&&!e.ties),
        meanErrorPx:rate(echoes.reduce((s,e)=>s+e.err,0),echoes.length),
        copyMeanErrorPx:rate(echoes.reduce((s,e)=>s+e.copy,0),echoes.length),
        delete:distribution('delete'),swap:distribution('swap'),
        swapSameDestinationAndUsedReplacement:count(e=>e.swapTracksNewEffect!==null),
        closerToReplacement:count(e=>e.swapTracksNewEffect===true),
        between:perturb('between'),during:perturb('during'),firstKnown:perturb('firstKnown'),controls}
}
function report() {
    const cases=[], groups=[], indistinguishability=[]
    for(const n of sizes) {
        const mixed=new Map()
        for(const mode of modes) {
            const rows=seeds.map(seed=>scene(n,seed,mode))
            if(mode==='mixed') for(const r of rows) mixed.set(r.seed,r.transcript)
            if(mode==='copy') indistinguishability.push({n,pairs:rows.length,
                mismatches:rows.filter(r=>r.transcript!==mixed.get(r.seed)).map(r=>r.seed)})
            groups.push(summary(rows))
            cases.push(...rows)
        }
    }
    ensure(same(hashes,digest()),'input changed during the run')
    return {kind:'H16 Trial post-hoc diagnostics',runtime:process.version,hashes:{test:hashes[0],world:hashes[1],core:hashes[2]},
        method:{seeds,sizes,modes,slotsPerSite:24,disturbance:'At half budget or first quiescence. A second fork flips a known target between its two real pixel reads, if any. Also instrument the first naturally selected known site from the start.',
            swap:'Latest alternative eligible measured displacement pair at the same source location before action. No invented source. Distinct hand, retarget only, stopped and unavailable are separated.',
            copy:'Clip the source delta from the same initial hand to the unit disk. Score both in the same location and time with real 8-bit aperture centroid displacement.',
            repeat:'Probe same place and delta rounded to 1e-6 anywhere earlier in this trial. Echo repeated ordered location pair.',
            controls:'First proposed action and first echo if present. Cover/block before, during or until midway. Check paired read, executed movement, tracks and trace retention.',
            measurementRevision:'Only the expected read count on uncoverDuring changed from one to zero. Trial.finish withholds an orphan second patch if the first was blind. originalBadRead replays the first audit; counts of zero, one and two reads are now explicit. No decision, label, score or threshold was changed.',
            limitations:'Coarse motion is synthetic, not desktop perception. Success uses the production radius max(2px,25%). Echo is a built-in objective family. Copy and mixed are paired, not independent. No long-term life, browser rendering or user evaluation.'},
        groups,indistinguishability,cases}
}
try { process.stdout.write(JSON.stringify(report())+'\n') }
catch(e) {
    process.stdout.write(JSON.stringify({error:e.message,at:e.stack.split('\n').slice(1,4),hashes})+'\n')
    process.exitCode=1
}
