// Loaded only in the local development edition. The workshop ledger is read-only here.
function isMainlineLink(raw){
  return /^(first-star|album)(:|$)/.test(raw);
}
function createMainline(root, version){
  const {scenes, phases, roles, layers} = version;
  const current = phases.find(item => item.id === version.current);
  const pad = n => String(n).padStart(2,'0');
  const href = (p, label, url, cls) => {
    const a = el(p, 'a', label, cls);
    a.href = url;
    return a;
  };
  const state = ['待合入', '候选已合入', '有实机记录', '可录制'];
  const merged = scenes.filter(scene => scene.proof.length > 0).length;
  const nativeCount = scenes.filter(scene => scene.proof.length >= 2).length;
  const ready = scenes.filter(scene => scene.proof.length === 3).length;
  const pages = {body:'身体表现', observe:'动作对照', letters:version.rounds?'往来信笺':'四封回信', story:'体验与验收', plan:'整合顺序', design:'架构调整', team:'协作分工'};
  const sections = version.review ? {review:'实机复盘', ...pages} : pages;
  const sceneLinks = new Map();
  const groups = {play:'tree', journal:'library', metrics:'library'};
  let selected = '', letterTarget, reviewTarget, experimentMenu, keep = false, selectScene;
  document.body.classList.add('fs-dev');
  document.title = version.title + ' · 符玄桌宠研发站';
  $('footer-line').textContent = '她走过的路，记在星图里。你们一起走过的路，留在洞天的星空里。';

  const atlas = version.atlas && createAtlas(root, version, site.tree, href);
  const hero = el(root, 'header', null, 'hero fs-hero');
  const sky = el(hero, 'div', null, 'fs-sky');
  sky.setAttribute('aria-hidden','true');
  const canvas = el(sky, 'canvas', null, 'hero-canvas');
  el(sky, 'span', null, 'fs-star');
  const astro = FxParticles.initHeroAstrolabe(canvas, sky);
  const intro = el(hero, 'div', null, 'hero-content');
  el(intro, 'div', '春节版本  /  2027', 'fs-eyebrow');
  el(el(intro,'h1'),'span',version.title,'hero-line');
  const verse = el(intro,'p',null,'fs-verse');
  el(verse,'span','初见时，你告诉她自己的名字。');
  el(verse,'span','再问起那颗星时，她摊开了手掌。');
  const next = href(intro, '', '#first-star:plan', 'fs-next');
  el(next,'span','当前');
  el(next,'strong',current.name);
  el(next,'i','→');
  const skies = new Set(['sky-noon','sky-rain','sky-dusk']);
  const cloud = version.review?.program?.find(part=>part.clips.some(c=>c.slug==='sky-dusk'));
  const home = version.review?.program?.find(part=>part.clips.some(c=>c.slug==='rain-arrival'));
  const terrace = version.review?.program?.find(part=>part.clips.some(c=>c.slug==='terrace-leaf'));
  const garden = version.review?.program?.find(part=>part.clips.some(c=>c.slug==='garden-turn'));
  const gardenClock = new Set(['garden-turn','garden-plain','garden-old','garden-match','garden-calm']);
  const response = version.review?.program?.find(part=>part.clips.some(c=>c.slug==='response-turn'));
  const h31 = version.review?.program?.find(part=>part.clips.some(c=>c.slug==='resight'));
  const sightClock = new Set(['resight','resight-pair','resight-before','resight-bank']);
  const palmClock = new Set(['kept','withdrawn']);
  const responseClock = new Set(['response-turn','response-previous']);
  const featuredHome = version.review?.program?.find(part=>part.clips[0].slug===version.atlas?.feature);
  const picks = (version.review?.spotlight || []).map(slug =>
    version.review.program.find(part=>part.clips[0].slug===slug)).filter(Boolean);
  const latest = picks[0]?.clips[0].slug;
  const durationOf = seconds => Math.floor(seconds / 60)+':'+pad(seconds%60);
  const daily = version.integration?.daily;
  const latestHome = featuredHome?.clips[0] || h31?.clips[0] || response?.clips.find(c=>c.slug==='response-turn') || garden?.clips.find(c=>c.slug==='garden-turn') || terrace?.clips.find(c=>c.slug==='terrace-leaf') || home?.clips.find(c=>c.slug==='rain-arrival') || cloud?.clips.find(c=>c.slug==='sky-dusk');
  let cloudLink;
  if(version.review){
    const recap = el(intro,'div',null,'fs-recap');
    el(recap,'span',version.review.date);
    el(recap,'p',version.review.headline);
    if(latestHome){
      cloudLink = href(intro,'','#first-star:review:'+latestHome.slug,'fs-cloud-link');
      if(latestHome.poster){
        const photo = el(cloudLink,'img');
        photo.alt = '';
        photo.onerror = () => photo.remove();
        photo.src = latestHome.poster;
      }
      el(cloudLink,'strong','洞天实机');
      el(cloudLink,'i','›').setAttribute('aria-hidden','true');
    }
  }

  const bar = el(root,'div',null,'fs-bar');
  const nav = el(bar, 'nav', null, 'fs-switch');
  nav.setAttribute('aria-label','春节版本');
  for(const [id,label] of Object.entries(sections)){
    href(nav,label,'#first-star:'+id+(id==='letters' && version.rounds ? ':afternoon' : '')).dataset.section = id;
  }
  const tally = el(bar,'div',null,'fs-tally');
  el(tally,'span',version.archiveTarget.slice(5).replace('-','.')+' 目标留档');
  el(tally,'b',merged+' 幕合入').title = '已合入候选分支';
  el(tally,'b',nativeCount+' 幕实测').title = '有原生实机记录，含隔离测试输入';
  el(tally,'b',ready+' / '+scenes.length+' 可录制');
  const content = el(root,'div',null,'fs-content');

  function references(parent, links){
    const linksBar = el(parent,'div',null,'fs-refs');
    for(const [label, url] of links){
      // A clean checkout may not contain the newest research plug-ins yet.
      if(url.startsWith('#workshop:') && !sceneLinks.has(url)) continue;
      href(linksBar,label + ' ↗',url);
    }
  }
  function heading(title, sub){
    const head = el(content,'header',null,'fs-heading');
    el(head,'h2', title);
    el(head,'p',sub);
  }
  function pauseClips(){
    for(const v of content.querySelectorAll('video')) v.pause();
  }
  // Expand only on demand. These are changes in the player's 60 Hz trace,
  // not captions predicting what the audience should see in the footage.
  // Optional diagnostic for the delivered 16:9 take. Coordinates are the
  // witnessed patch in the recording lens, not a claim of object recognition.
  // A tick-only entry explicitly ends a run even if the video is still playing.
  function patchGuide(actions,screen){
    const key = el(actions,'button','视线标记','fs-guide-key');
    key.type = 'button';
    key.title = '仅标出已对准且在画面内的静景位置，原片不含标记';
    key.setAttribute('aria-pressed','false');
    let showing = false, media, points, marker, handle;
    function stop(){
      if(handle !== undefined && media?.cancelVideoFrameCallback) media.cancelVideoFrameCallback(handle);
      handle = undefined;
    }
    function draw(time){
      if(!marker) return;
      const tick = Math.floor(time * 60 + 1e-5);
      let lo=0, hi=points.length;
      while(lo<hi){
        const mid = (lo+hi)>>1;
        if(points[mid][0]<=tick) lo=mid+1;
        else hi=mid;
      }
      const row=points[lo-1];
      marker.hidden = !showing || !row || row.length!==3 || media.ended ||
                      media.readyState<2 || !!screen.querySelector('.fs-play-cover');
      if(!marker.hidden){
        marker.style.left=(row[1]/100)+'%';
        marker.style.top=(row[2]/100)+'%';
      }
    }
    function animate(){
      if(handle!==undefined || !showing || !media?.isConnected || media.paused || !media.requestVideoFrameCallback) return;
      handle = media.requestVideoFrameCallback((now,frame)=>{
        handle=undefined;
        if(!media?.isConnected) return;
        draw(frame.mediaTime);
        animate();
      });
    }
    key.onclick=()=>{
      showing=!showing;
      key.setAttribute('aria-pressed',String(showing));
      if(showing) animate();
      else stop();
      draw(media.currentTime);
    };
    return (video,clip)=>{
      stop();
      media=video;
      points=clip.aim;
      marker=null;
      key.hidden=!points?.length;
      if(key.hidden) return;
      const field=el(screen,'div',null,'fs-guide');
      field.setAttribute('aria-hidden','true');
      marker=el(el(field,'div'),'i');
      marker.hidden=true;
      const update=()=>{
        if(video!==media || !video.isConnected) return;
        if(video.paused) stop();
        if(handle===undefined) draw(video.currentTime);
        animate();
      };
      for(const evt of ['playing','loadeddata','pause','timeupdate','seeked','ended']) video.addEventListener(evt,update);
    };
  }
  function tracePanel(card){
    const panel = el(card,'details',null,'fs-trace');
    const summary = el(panel,'summary','这一刻　·　看她的选择与动作');
    const clock = el(summary,'time');
    const fields = el(panel,'div');
    const values = ['灵魂层','动作提案','庭院活动','视线目标','手部控制'].map(label=>{
      const cell = el(fields,'div');
      el(cell,'small',label);
      return el(cell,'span');
    });
    const detail = el(panel,'p');
    return (media,clip)=>{
      panel.hidden = !clip.trace?.length;
      if(panel.hidden) return;
      detail.textContent = clip.aim ? '视线标记只在她对准画面内的静景时出现。它标的是一处位置，不能说明她认出了什么。' :
          '按录像时间读取实机记录。目标交给 M17 后，仍要看画面确认动作幅度和接触。';
      fields.lastElementChild.querySelector('small').textContent = clip.slug?.startsWith('h45-') ? '肩与手' : '手部控制';
      const rows = clip.trace;
      fields.querySelector('small').textContent = clip.observer ? '灵魂层 · 仅旁观' : '灵魂层 · 意图';
      let current;
      function update(){
        if(!panel.open || !media.isConnected) return;
        const t = media.currentTime;
        clock.textContent = pad(Math.floor(t/60))+':'+pad(Math.floor(t)%60);
        const tick = Math.floor(t * 60 + 1e-5);
        const row = rows.findLast(r=>r[0] <= tick);
        if(row && row !== current){
          values.forEach((node,i)=>node.textContent = row[i+1]);
          current = row;
        }
      }
      panel.ontoggle = update;
      for(const event of ['timeupdate','seeked','pause','loadedmetadata']) media.addEventListener(event,update);
      update();
    };
  }
  function programList(grid, program, chosen){
    const panel = el(grid,'aside',null,'fs-program');
    panel.setAttribute('aria-label','实录片单');
    const title = el(panel,'header');
    el(title,'h3',latest ? '桌面短片' : '本轮试映');
    el(title,'small',version.review.date);
    function entry(list,part,clip,caption,name){
      const link = href(list,'','#first-star:review:'+clip.slug);
      if(part===chosen) link.setAttribute('aria-current','true');
      const thumb = el(link,'span',null,'fs-thumb');
      thumb.setAttribute('aria-hidden','true');
      const poster = clip.poster || part.clips[0].poster || part.clips[0].src;
      const photo = el(thumb,'img');
      photo.alt = '';
      photo.loading = 'lazy';
      photo.onerror = () => { photo.remove(); thumb.textContent = '✧'; };
      photo.src = poster;
      const named = el(link,'span');
      el(named,'small',caption);
      el(named,'strong',name);
      el(link,'i',part===chosen?'◆':'›').setAttribute('aria-hidden','true');
    }
    const featured = latest ? picks : program.slice(0,1);
    const reels = el(panel,'nav',null,'fs-picks');
    reels.setAttribute('aria-label','本轮片单');
    featured.forEach((part,i)=>{
      const clip = part.clips[0];
      const tag = clip.seconds ? (i===0?'主片':clip.label)+'　'+durationOf(clip.seconds) : part.kind;
      entry(reels,part,clip,tag,part.listTitle || part.name);
    });
    // Keep the original film IDs and their A/B controls. Search can also open
    // a single alternate take without first making the user guess its group.
    const older = program.filter(p=>!featured.includes(p));
    if(older.length){
      const shelf = el(panel,'section',null,'fs-catalogue');
      const head = el(shelf,'header');
      el(head,'h3','往期实录');
      href(head,'双路对照 ↗','#first-star:review:life');
      const search = el(shelf,'input');
      search.type = 'search';
      search.placeholder = '找片名、场景或版本，如光蝶、H45';
      search.setAttribute('aria-label','搜索往期片名、场景或版本');
      const hint = el(shelf,'p');
      hint.setAttribute('role','status');
      const results = el(shelf,'nav');
      results.setAttribute('aria-label','往期片单');
      const more = el(shelf,'button');
      more.type = 'button';
      let expanded = false;
      function browse(){
        const term = search.value.trim().toLowerCase();
        const matches = text=>text.toLowerCase().includes(term);
        results.replaceChildren();
        const rows = [];
        for(const part of older){
          const name = part.listTitle || part.name;
          if(matches([name,part.name,part.title,part.kind].join(' '))){
            rows.push([part,part.clips[0],part.kind,name]);
          }else{
            for(const clip of part.clips){
              if(matches(clip.label+' '+clip.slug)) rows.push([part,clip,part.kind,name+' · '+clip.label]);
            }
          }
        }
        if(!term && older.includes(chosen)){
          const at = rows.findIndex(([part])=>part===chosen);
          if(at>0) rows.unshift(...rows.splice(at,1));
        }
        const visible = expanded ? rows : rows.slice(0,term ? 6 : 2);
        for(const row of visible) entry(results,...row);
        hint.textContent = !term ? '' : rows.length ? '找到 '+rows.length+' 项' : '没有找到相关实录。试试「雨」或「转身」。';
        more.hidden = visible.length===rows.length && !expanded;
        more.textContent = expanded ? '收起片单 ↑' : '展开全部 '+rows.length+(term?' 项':' 组')+' ↓';
        more.setAttribute('aria-expanded',String(expanded));
      }
      more.onclick = ()=>{ expanded = !expanded; browse(); if(!expanded) search.focus(); };
      search.oninput = ()=>{ expanded = false; browse(); };
      browse();
    }
    if(version.review.rehearsal && location.protocol==='file:'){
      const trial=el(panel,'details',null,'fs-rehearsal fs-supplement');
      el(trial,'summary','在本机体验隔离庭院');
      const heading=el(trial,'div');
      el(heading,'strong','亲自去池畔');
      el(heading,'small','仅限本机');
      el(trial,'p','这里没有时间表。你可以唤她一声，也可以什么都不做。');
      const keys=el(trial,'dl');
      for(const [key,title] of [['空格','唤她'],['B','光蝶'],['R','晴雨'],['1','符玄'],['2','流萤'],['Esc','离开']]){
        const item=el(keys,'div');
        el(item,'dt',key);
        el(item,'dd',title);
      }
      const row=el(trial,'div');
      const copy=el(row,'button','复制启动路径');
      copy.type='button';
      const help=el(row,'span','按 Win + R 粘贴后回车');
      help.setAttribute('role','status');
      const path=el(trial,'input');
      path.readOnly=true;
      path.hidden=true;
      path.value=version.review.rehearsal;
      path.setAttribute('aria-label','本机体验启动路径');
      copy.onclick=async()=>{
        try{
          await navigator.clipboard.writeText(path.value);
          help.textContent='已复制，按 Win + R 粘贴后回车';
        }catch{
          path.hidden=false;
          path.select();
          help.textContent='请复制下方路径，按 Win + R 打开';
        }
      };
      el(trial,'small','另开体验窗，F1 查看按键。日用版与记忆保持原样。');
    }
    const foot = el(panel,'footer');
    href(foot,'六幕验收','#first-star:story:'+chosen.scene);
    href(foot,'整合记录','#first-star:plan');
  }
  function review(preferred){
    reviewTarget = preferred;
    const grid = el(content,'div',null,'fs-films');
    const {tracks,feature,program=[]} = version.review;
    const matches = clip => !!preferred && clip.slug === preferred;
    const chosen = preferred ? program.find(part=>part.clips.some(matches)) : picks[0] || program[0];
    const showingShort = picks.includes(chosen);
    if(latest && chosen){
      const where = el(content,'div',null,'fs-viewing');
      grid.before(where);
      el(where,'span',showingShort ? version.review.headline : '往期实录 · 按录制时的版本回看');
      if(!showingShort) href(where,'回到桌面短片 →','#first-star:review:'+latest);
      else if(daily) href(where,'日用版 '+daily+' · 查看整合进度 →','#first-star:plan');
    }
    if(cloudLink){
      const inside = chosen === (featuredHome || h31 || response || garden || terrace || home || cloud);
      cloudLink.href = inside ? '#first-star:review:film' : '#first-star:review:'+latestHome.slug;
      cloudLink.querySelector('strong').textContent = inside ? '六幕试映' : '洞天实机';
      const photo = cloudLink.querySelector('img');
      if(photo) photo.hidden = inside;
    }
    const featured = tracks.find(track=>track.clips.some(matches)) || tracks.find(track=>track.id === feature);
    const order = chosen ? [chosen] : featured ? [featured, ...tracks.filter(track=>track!==featured)] : tracks;
    grid.classList.toggle('fs-showcase',!!(chosen || featured));
    grid.classList.toggle('fs-showing',!!chosen);
    if(!chosen && program.length){
      const back = el(content,'div',null,'fs-back');
      grid.before(back);
      href(back,'← 回到本轮试映','#first-star:review'+(latest ? ':'+latest : ''));
      el(back,'span','往期双路实录　/　可选笔迹与云亭');
    }
    for(const track of order){
      const card = el(grid,'article',null,'fs-film');
      if(showingShort) card.classList.add('fs-short');
      const head = el(card,'header');
      const title = el(head,'div');
      if(!chosen) el(title,'small',featured ? track.name : track.id+'   /   '+track.name);
      el(title,'h2',track.title);
      el(head,'span',track.kind+(showingShort?' · '+track.clips[0].seconds+' 秒':''));
      const screen = el(card,'div',null,'fs-screen');
      const controls = el(card,'div',null,'fs-film-controls');
      const options = el(controls,'div');
      const courtyard = track===garden || track===response;
      const h31Sight = sightClock.has(track.clips[0].slug);
      const h31Palm = palmClock.has(track.clips[0].slug);
      // A new trial group opts into a shared local clock. Never transfer
      // play time to a different trial, or from a film edit to raw footage.
      const linked = Number.isInteger(track.syncFrom) && track.syncFrom >= 0;
      const paired = linked && track.clips.every(c=>c.policy && c.world && !c.archive);
      const cueSecond = linked ? track.syncFrom : h31Sight ? 14 : null;
      const synchronizedTakes = track===cloud || courtyard || h31Sight || h31Palm || linked;
      if(synchronizedTakes){
        card.classList.add('fs-cloud-view');
        screen.before(controls);
        el(head,'small',paired ? (track.axisLabel ? '切换角色或情境，保留当前秒数。' : '切换组别或情境，保留当前秒数。') : linked ? '暂停后切换片段，可以对照同一秒。' : h31Sight ? '暂停后切换版本，比较同一秒的视线。' :
          h31Palm ? '两份隔离存档，按同一秒比对掌心。' :
          track===response ? '在第 8 秒暂停，切换新旧两版看她何时回头。' : track===garden ? '暂停在第 6 秒，切换下方版本对照同一时刻。' : '晴、雨、暮色可按同一秒对照。');
      }
      const actions = el(controls,'nav',null,'fs-media-actions');
      if(cueSecond !== null){
        const cue = el(actions,'button',!cueSecond ? '从头播放' : '从 '+cueSecond+' 秒看');
        cue.type='button';
        cue.onclick=()=>{
          const movie=screen.querySelector('video');
          if(!movie)return;
          movie.currentTime=cueSecond;
          movie.play().catch(()=>{movie.controls=true});
          screen.scrollIntoView({block:'center'});
        };
      }
      actions.setAttribute('aria-label',track.name+' · 查看原始画面');
      const guide = track.clips.some(c=>c.aim?.length) && patchGuide(actions,screen);
      if(document.fullscreenEnabled && screen.requestFullscreen){
        const enlarge = el(actions,'button','全屏');
        enlarge.type = 'button';
        enlarge.setAttribute('aria-label',track.name+'全屏');
        enlarge.onclick = () => screen.requestFullscreen().catch(()=>source.focus());
      }
      const source = href(actions,'原片 ↗','#');
      source.target = '_blank';
      source.rel = 'noopener';
      const note = el(card,'p',null,'fs-shot-note');
      note.setAttribute('aria-live','polite');
      const marks = el(card,'div',null,'fs-marks');
      const trace = track.clips.some(c=>c.trace?.length) && tracePanel(card);
      // Both frames come from the build's local media list. Keep them aligned
      // at their original aspect ratio even when the review card is narrow.
      function compare(original, revised){
        const layer = el(screen,'div',null,'fs-wipe');
        const baseline = el(layer,'img');
        baseline.alt = original.label;
        const current = el(layer,'img');
        current.alt = revised.label;
        el(layer,'span',original.label,'fs-before');
        el(layer,'span',revised.label,'fs-after');
        const slider = el(layer,'input');
        slider.type = 'range';
        slider.min = 0;
        slider.max = 100;
        slider.value = 48;
        slider.setAttribute('aria-label','拖动对照'+original.label+'和'+revised.label);
        const line = el(layer,'div',null,'fs-wipe-line');
        el(line,'span','↔').setAttribute('aria-hidden','true');
        slider.oninput = () => {
          layer.style.setProperty('--wipe',slider.value+'%');
          slider.setAttribute('aria-valuetext','左侧'+original.label+'占 '+slider.value+'%');
        };
        slider.oninput();
        const fail = () => {
          if(!layer.isConnected) return;
          screen.replaceChildren();
          el(screen,'p','无法对齐两张画面，请分别打开原图查看。');
        };
        baseline.onerror = current.onerror = fail;
        baseline.onload = current.onload = () => {
          if(!baseline.naturalWidth || !current.naturalWidth) return;
          if(baseline.naturalWidth * current.naturalHeight !== current.naturalWidth * baseline.naturalHeight) return fail();
          if(layer.isConnected) screen.style.aspectRatio = current.naturalWidth+' / '+current.naturalHeight;
        };
        baseline.src = original.src;
        current.src = revised.src;
      }
      const archive = track.clips.some(c=>c.archive) && document.createElement('div');
      let currentClip, pending;
      function choose(i){
        const clip = track.clips[i];
        if(chosen){
          const hash = '#first-star:review:'+clip.slug;
          history.replaceState(history.state,'',hash);
          reviewTarget = clip.slug;
        }
        display(i);
        if(clip.archive) screen.scrollIntoView({block:'center'});
      }
      const axes = [];
      if(paired){
        controls.classList.add('fs-paired');
        for(const [key,other,label] of [['policy','world',track.axisLabel || '决策组别'],['world','policy','情境']]){
          const group = el(options,'div');
          group.setAttribute('role','group');
          group.setAttribute('aria-label',label);
          const labels = [...new Set(track.clips.map(c=>c[key]))];
          if(key==='policy' && !track.axisLabel) labels.sort();
          for(const value of labels){
            const button = el(group,'button',value);
            button.type = 'button';
            button.onclick = ()=>{
              const i = track.clips.findIndex(c=>c[key]===value && c[other]===currentClip[other]);
              if(i >= 0 && track.clips[i] !== currentClip) choose(i);
            };
            axes.push({button,key,value});
          }
        }
      }
      const buttons = paired || showingShort ? [] : track.clips.map((clip,i)=>{
        const button = el(clip.archive ? archive : options,'button',clip.label);
        button.type = 'button';
        button.onclick = () => choose(i);
        return button;
      });
      function display(i){
        const clip = track.clips[i];
        const movie = clip.src.toLowerCase().endsWith('.mp4');
        const previous = screen.querySelector('video');
        // Only takes with the same camera and cue timings can share a clock.
        const matchTime = previous && (linked || [skies, gardenClock, responseClock, sightClock, palmClock].some(group =>
          group.has(currentClip.slug) && group.has(clip.slug)));
        // Same-run captures are clocked at 30 fps. Beyond the overlap start
        // the selected original at zero; never stretch the shorter capture.
        const frame = previous && Number.isInteger(currentClip.startFrame) && Number.isInteger(clip.startFrame)
          ? previous.currentTime * 30 + currentClip.startFrame - clip.startFrame : -1;
        const overlap = frame >= 0 && frame < clip.frames;
        // A second switch can arrive before the first file's metadata.
        const elapsed = pending?.elapsed ?? (overlap ? frame / 30 : matchTime && !previous.ended ? previous.currentTime : 0);
        const resume = pending?.resume ?? ((overlap || matchTime) && !previous.paused && !previous.ended);
        if(paired) pending = {elapsed,resume};
        currentClip = clip;
        previous?.pause();
        screen.replaceChildren();
        screen.style.removeProperty('aspect-ratio');
        marks.replaceChildren();
        buttons.forEach((b,j)=>b.setAttribute('aria-pressed',String(i===j)));
        for(const {button,key,value} of axes) button.setAttribute('aria-pressed',String(clip[key]===value));
        source.href = clip.src;
        source.textContent = clip.comparison ? '对照 ↗' : clip.edit ? '选段 ↗' : movie ? '原片 ↗' : '原图 ↗';
        note.textContent = clip.note;
        const original = clip.compareWith && track.clips.find(c => c.label === clip.compareWith);
        if(original && !movie && !original.src.toLowerCase().endsWith('.mp4')){
          compare(original,clip);
          return;
        }
        const label = track.name+' · '+clip.label;
        const media = el(screen, movie ? 'video' : 'img');
        if(guide) guide(media,clip);
        media.onerror = () => {
          if(!media.isConnected) return;
          if(trace) trace(media,{});
          if(guide) guide(media,{});
          screen.replaceChildren();
          const fallback = el(screen,'div',null,'fs-missing');
          el(fallback,'p','这段实录暂时无法播放。视频保存在拍摄时的本机目录。');
          const next = picks.find(p=>p!==chosen);
          if(next) href(fallback,'换一段 · '+next.name+' →','#first-star:review:'+next.clips[0].slug);
          if(latestHome && latestHome.slug!==clip.slug) href(fallback,'回看池畔的午后 →','#first-star:review:'+latestHome.slug);
          marks.replaceChildren();
        };
        if(movie){
          if(trace) trace(media,clip);
          media.setAttribute('aria-label',label);
          media.playsInline = true;
          media.controls = !clip.poster;
          media.muted = true;
          media.preload = 'metadata';
          const playLabel = clip.comparison ? '播放对照' : clip.edit ? '播放选段' : '播放实录';
          let play, stamp;
          if(clip.poster && !elapsed && !resume){
            media.poster = clip.poster;
            play = el(screen,'button',null,'fs-play-cover');
            if((clip.edit || linked) && clip.comparison) play.classList.add('fs-split-cover');
            play.type = 'button';
            play.setAttribute('aria-label','播放'+label);
            stamp = el(play,'span',playLabel);
            play.onclick = () => media.play().catch(()=>{
              play.remove();
              media.controls = true;
            });
          }
          let selectedReading = null;
          const checkpoints = Array.isArray(clip.readings) && clip.readings.length === clip.marks?.length;
          for(const [j,[time,name]] of (clip.marks || []).entries()){
            const second = Math.round(time);
            const stampText = checkpoints ? time.toFixed(2)+' 秒' : pad(Math.floor(second/60))+':'+pad(second%60);
            const jump = el(marks,'button',stampText+' '+name);
            jump.type = 'button';
            jump.onclick = () => {
              if(checkpoints) media.pause();
              media.currentTime = time;
              if(checkpoints){
                play?.remove();
                media.controls = true;
                selectedReading = time;
                note.textContent = stampText+'　'+clip.readings[j];
                const top = screen.getBoundingClientRect().top;
                const bottom = marks.getBoundingClientRect().bottom;
                if(top < 74 || bottom > innerHeight)
                  window.scrollBy(0, top-74-Math.max(0,(innerHeight-74-(bottom-top))/2));
              }else media.play().catch(()=>{});
            };
          }
          if(checkpoints){
            const clearReading = () => {
              selectedReading = null;
              if(media.isConnected) note.textContent = clip.note;
            };
            media.addEventListener('play',clearReading);
            media.addEventListener('seeked',()=>{
              if(selectedReading !== null && Math.abs(selectedReading-media.currentTime) >= .001) clearReading();
            });
          }
          media.onplay = () => {
            if(synchronizedTakes && media.isConnected && screen.getBoundingClientRect().bottom > innerHeight)
              screen.scrollIntoView({block:'nearest'});
            const focused = play && document.activeElement === play;
            play?.remove();
            media.controls = true;
            if(focused) media.focus({preventScroll:true});
            for(const other of grid.querySelectorAll('video')) if(other !== media) other.pause();
          };
          media.onloadedmetadata = () => {
            if(!media.isConnected) return;
            pending = null;
            if(elapsed || resume){
              media.controls = true;
              if(elapsed < media.duration) media.currentTime = elapsed;
              if(resume) media.play().catch(()=>{});
            }
            if(media.videoWidth && media.videoHeight){
              screen.style.aspectRatio = media.videoWidth+' / '+media.videoHeight;
            }
            if(Number.isFinite(media.duration)){
              const sec = Math.round(media.duration);
              const duration = durationOf(sec);
              if(stamp) stamp.textContent=playLabel+'　'+duration;
              // Keep the comparison buttons fixed as each clip loads.
              if(buttons[i] && (!synchronizedTakes || clip.archive)) buttons[i].textContent = clip.label+'  '+duration;
            }
          };
        }else media.alt = label;
        media.src = clip.src;
      }
      display(Math.max(0,track.clips.findIndex(matches)));
      const findings = el(card,'dl');
      for(const [what,text] of [['已验证',track.result],['仍待验证',track.limit]]){
        el(findings,'dt',what);
        el(findings,'dd',text);
      }
      const proof = el(card,'details');
      if(chosen && track.clips.some(c=>c.archive && matches(c))) proof.open = true;
      el(proof,'summary',showingShort ? '拍摄条件与验证范围' : courtyard ? '更多实机与测试记录' : archive ? '版本、复现与往期实录' : '版本、复现与证据');
      if(showingShort) proof.append(findings);
      if(archive){
        el(proof,'p',courtyard ? '换一种情境，从头播放' : '往期实录 · 在上方画面中打开');
        el(proof,'div',null,'fs-film-controls fs-archive').append(archive);
      }
      for(const line of track.evidence) el(proof,'p',line);
      const scene = scenes.find(s=>s.id === track.scene);
      href(proof,'对照「'+scene.name+'」验收条件 →','#first-star:story:'+track.scene);
    }
    if(chosen) programList(grid,program,chosen);
    const bottom = el(content,'div',null,'fs-decision');
    el(bottom,'h3','下一步');
    el(bottom,'p',version.review.decision);
    href(bottom,version.integration ? '查看已收回的能力 →' : '查看整合顺序 →','#first-star:plan');
    el(content,'p',version.review.note,'fs-footnote');
  }
  function story(){
    const path = el(content,'nav',null,'fs-path');
    path.setAttribute('aria-label','六段体验，选择查看验收依据');
    const detail = el(content,'article',null,'fs-detail');
    detail.setAttribute('aria-live','polite');
    const nodes = scenes.map((s,i)=>{
      const b = el(path,'button');
      b.type = 'button';
      el(b,'small',pad(i+1));
      el(b,'span',s.name);
      el(b,'em',state[s.proof.length]);
      b.setAttribute('aria-label',s.name+'，'+state[s.proof.length]);
      b.onclick = () => {
        const url = '#first-star:story:'+s.id;
        if(location.hash !== url) location.hash = url;
      };
      return b;
    });
    function choose(i){
      const scene = scenes[i];
      nodes.forEach((node,j)=>node.setAttribute('aria-pressed', String(i===j)));
      detail.replaceChildren();
      const left = el(detail,'div',null,'fs-frame');
      const top = el(left,'div',null,'fs-caption');
      el(top,'span','第 '+pad(i+1)+' 幕  /  '+scene.name);
      el(top,'b',state[scene.proof.length]);
      el(left,'h2',scene.title);
      el(left,'p',scene.story);
      references(left,scene.links);
      const list = el(detail,'dl',null,'fs-notes');
      for(const [title, text] of [['沿用',scene.inherit],['待接',scene.gap],['验收',scene.check]]){
        el(list,'dt',title);
        el(list,'dd',text);
      }
      scene.proof.forEach((record,k)=>{
        el(list,'dt',state[k+1]);
        el(list,'dd',record);
      });
    }
    selectScene = id => {
      const i = scenes.findIndex(s => s.id === id);
      choose(i < 0 ? scenes.length - 1 : i);
    };
    el(content,'p','验收快照  ·  '+version.asOf+'　分支实验单独留在工坊。合入、实机通过、可录制逐项补证，六幕以同一整合版本复核。','fs-footnote');
  }

  function plan(){
    if(version.integration){
      const snapshot = version.integration;
      heading(daily ? '桌面日用 · '+daily : '整合记录',snapshot.caption);
      const links = [['逐幕查验','#first-star:story']];
      if(version.review) links.unshift([latest?'看桌面短片':'回看实录','#first-star:review'+(latest?':'+latest:'')]);
      references(content,links);
      const items = el(content,'div',null,'fs-list fs-integration');
      let history;
      for(const [i,[part,position,available,missing]] of snapshot.rows.entries()){
        if(latest && i===1){
          history = el(items,'details',null,'fs-earlier');
          el(history,'summary','往期整合与验证记录　'+(snapshot.rows.length-1)+' 项');
        }
        const row = el(history || items,'article');
        const title = el(row,'div');
        el(title,'h3',part);
        el(title,'small',position);
        el(row,'p',available);
        el(row,'p',missing);
      }
    }
    heading('从片尾回到初见','两颗星的换位已在独立云亭验过。接下来让初遇、桌面和回忆共用一个入口。日期为建议窗口，按验收结果推进。');
    const list = el(content,'ol',null,'fs-timeline');
    phases.forEach((p,i)=>{
      const row = el(list,'li');
      if(p === current) row.setAttribute('aria-current','step');
      el(row,'span',p.date,'fs-date');
      const copy = el(row,'div');
      const title = el(copy,'h3',p.name);
      if(p === current) el(title,'small','当前');
      el(copy,'p',p.action);
      const goal = el(row,'div',null,'fs-result');
      el(goal,'span','交付  /  '+pad(i+1));
      el(goal,'p',p.result);
    });
    references(content,[['联调与实证','#workshop:evidence'],['历史纪要','#journal']]);
  }

  function design(){
    heading('同一个符玄，五个模块','沿用世界、心智、身体、能力四层，让个体经历贯穿每一层。模型、身体和界面可以替换，她的过去要能留下来。');
    const flow = el(content,'ol',null,'fs-flow');
    for(const word of ['确认初遇','保存经历','选中星辰','取回往事','掌心重现']) el(flow,'li',word);
    const list = el(content,'div',null,'fs-list');
    for(const [name, question, shared, boundary] of layers){
      const row = el(list,'article');
      const head = el(row,'div');
      el(head,'h3',name);
      el(head,'small',question);
      el(row,'p',shared);
      el(row,'p',boundary);
    }
    const note = el(content,'div',null,'fs-note');
    el(note,'h3','哪些一起学，哪些保持独立');
    el(note,'p','让感知、注意力、身体动作借执行结果共同改进，让经历、兴趣和选择互相影响。语言模型不直接写骨骼，权限不交给自主决策，记忆事实不依赖星空的画法。');
    el(note,'p','先复用 S01 的经历编号与执行回执思路。S01 仍为暂停草案，联调时区分长期经历编号与当次 ControlEpoch，打断只使旧指令失效。');
    references(content,[['四层总设计','#workshop:design'],['四家设想','#visions']]);
  }

  function team(){
    heading('四席协作，一份整合版本',version.review ?
      '下方是长期分工建议。每次从整合版本领取一个可复核的目标，交回提交、原片和未通过项。实际领取与审核以 Mail 和工坊记录为准。' :
      '下方是长期分工建议，实际领取与审核以 Mail 和工坊记录为准。');
    const people = el(content,'div',null,'fs-people');
    for(const [name, program, duty, handoff] of roles){
      const row = el(people,'article');
      el(row,'small',name+'  /  '+program);
      el(row,'h3',duty);
      el(row,'p',handoff);
    }
    const guide = el(content,'div',null,'fs-note');
    el(guide,'h3','从同一提交出发，逐项合回');
    const steps = el(guide,'ol');
    for(const text of [
      '以 main 的干净提交建立 integration/first-star。每项任务从最近通过验收的整合提交开短分支，独立研究留在 research/*。',
      '同一 Mail 线程写清对应场景、起点提交、改动范围、验证方法和回退方式。先查冲突再预约文件，共用构建环境按槽位排队。',
      '交付提交号、复现步骤和证据。由另一席复核，再由整合席逐项合并。上一项未合回时，依赖它的任务先等待。',
      '每次合并复跑已通过的场景，退化先回退。日用 main 与 R30 保持独立。新想法进远景，研究结果留工坊。'
    ]) el(steps,'li',text);
    references(content,[['工坊任务池','#workshop'],['协作规则','#workshop:guide']]);
  }

  function navigation(){
    const top = $('main-nav');
    if(atlas){
      $('nav-home').textContent = '池畔';
      // Keep the same destinations in the same order on both sides of the opening.
      Object.assign(groups,{tree:'library',play:'library',future:'library'});
      const galaxy = href(top,'星河','#first-star:sky');
      galaxy.dataset.route = 'atlas';
      top.insertBefore(galaxy,$('nav-play'));
      const films = href(top,'实录','#first-star:review');
      films.dataset.route = 'films';
      top.insertBefore(films,$('nav-play'));
    }else $('nav-home').textContent = '主线';
    const albumLink = href(top,'纪念册','#album');
    albumLink.id = 'nav-album';
    albumLink.dataset.route = 'album';
    top.insertBefore(albumLink,$('nav-play'));
    $('nav-library').textContent = '资料';
    for(const child of Object.keys(groups)) $('nav-'+child).hidden = true;
    const workshop = $('nav-workshop');
    if(workshop) top.insertBefore(workshop,$('nav-tree'));
    const archives = [['library','格物志'],['journal','研发纪要'],['metrics','实证对照']];
    const history = [['tree','演进星图'],['play','桌面试玩']];
    for(const items of atlas ? [[...archives,...history,['future','远景']]] : [history,archives]){
      for(const [key] of items){
        const links = document.createElement('nav');
        links.className = 'fs-sub';
        links.setAttribute('aria-label',key in groups ? $('nav-'+groups[key]).textContent : $('nav-'+key).textContent);
        for(const [id,name] of items){
          const a = href(links,name,'#'+id);
          if(id===key) a.setAttribute('aria-current','page');
        }
        $('page-'+key).prepend(links);
      }
    }
    const tabs = $('page-workshop')?.querySelector('.wk-tabs');
    if(!tabs) return;
    // Keep the original links and their identity: workshop.open updates them by index.
    const anchors = [...tabs.querySelectorAll(':scope > a')];
    experimentMenu = el(tabs,'details',null,'fs-experiments');
    tabs.insertBefore(experimentMenu,tabs.querySelector('.wk-refresh'));
    el(experimentMenu,'summary','实验回放');
    const list = el(experimentMenu,'div');
    const buckets = ['洞天与共作','心智与感知','动作与目标'].map(text=>{
      const group = el(list,'div');
      el(group,'b',text);
      return group;
    });
    for(const a of anchors){
      const url = a.getAttribute('href');
      sceneLinks.set(url,a);
      const id = url.split(':')[1];
      if(!id || ['routes','evidence','guide','design'].includes(id)) continue;
      const bucket = /^h(1[4589]|[2-9]\d)/.test(id) ? 0 : /^(observe|open|h1[2367])/.test(id) ? 1 : 2;
      buckets[bucket].appendChild(a);
    }
    for(const group of buckets) if(!group.querySelector('a')) group.remove();
    function close(){ experimentMenu.open = false; }
    document.addEventListener('click',ev=>{
      if(!experimentMenu.contains(ev.target) || ev.target.closest('a')) close();
    });
    document.addEventListener('keydown',ev=>{
      if(ev.key === 'Escape' && experimentMenu.open){
        close();
        experimentMenu.querySelector('summary').focus();
      }
    });
  }

  function select(key, raw){
    keep = !root.hidden && !!selected && raw.startsWith('first-star:');
    const landing = atlas?.select(key, raw);
    if(key !== 'home' || landing) pauseClips();
    if(landing){
      keep = false;
      return raw.startsWith('first-star:sky') ? 'atlas' : 'home';
    }
    if(atlas?.justLeft() || (atlas && raw==='first-star:review')) keep = false;
    if(key === 'home'){
      const [,part,scene] = raw.split(':');
      const id = Object.hasOwn(sections,part) ? part : (version.review ? 'review' : 'story');
      if(id !== selected || (id === 'review' && scene !== reviewTarget) || (id === 'letters' && scene !== letterTarget)){
        pauseClips();
        root.classList.toggle('fs-review', id==='review');
        root.classList.toggle('fs-body', id==='body');
        if(id==='body' || selected==='body') keep = false;
        root.classList.toggle('fs-observe', id==='observe');
        root.classList.toggle('fs-letters', id==='letters');
        if(['review','observe','letters'].some(page=>page===id || page===selected)) keep = false;
        selected = id;
        for(const a of nav.children){
          if(a.dataset.section===id) a.setAttribute('aria-current','page');
          else a.removeAttribute('aria-current');
        }
        content.replaceChildren();
        if(id==='body') renderBodyReview(content, version.body);
        else if(id === 'observe') renderObservation(content, version.observation);
        else if(id === 'letters'){
          letterTarget=scene;
          renderLetters(content,scene==='afternoon' ? version.rounds : null);
        }
        else ({review,story,plan,design,team})[id](scene);
      }
      if(id === 'story') selectScene(scene);
    }
    if(experimentMenu){
      experimentMenu.open = false;
      const tab = experimentMenu.querySelector('a.current');
      experimentMenu.querySelector('summary').textContent = tab ? '实验回放 · '+tab.textContent : '实验回放';
    }
    return atlas && key === 'home' ? 'films' : groups[key] || key;
  }
  // Do not touch even the browser-local personal album on ordinary page loads.
  let album, readingAlbum = false;
  function openPage(key, raw){
    if(key === 'album'){
      const [,book,...parts] = raw.split(':');
      if(!album) album = createAlbum47($('page-album'), PAYLOAD, showToast);
      readingAlbum = true;
      album.open(book==='personal'?'personal':'development',parts.join(':'));
    }else if(readingAlbum){
      readingAlbum = false;
      album.leave();
    }
  }
  function sealPersonal(){ album?.seal(); }
  function navigate(render){
    // A view transition snapshots the old screen before calling render.
    if(!/^#album:personal(:|$)/.test(location.hash)) sealPersonal();
    if(atlas?.navigate) atlas.navigate(render);
    else render();
  }
  return {astro, navigation, select, extraRoutes:['album'], openPage, navigate, sealPersonal, keepPosition:()=>keep};
}
