import test from 'node:test';
import assert from 'node:assert/strict';
import { createSession } from './index.mjs';

function makeAnchor(overrides = {}) {
  return {
    docId: 'reading-session-01',
    revision: '1',
    page: 1,
    start: 20,
    end: 30,
    quote: '观测本身不会改变结论',
    ...overrides,
  };
}

function makeAsk(requestId, overrides = {}) {
  const anchorOverrides = overrides.anchor || {};
  return {
    requestId,
    anchor: makeAnchor(anchorOverrides),
    question: overrides.question ?? `解释 ${requestId}`,
  };
}

function makeExplain(requestId, overrides = {}) {
  return {
    requestId,
    docId: overrides.docId ?? 'reading-session-01',
    revision: overrides.revision ?? '1',
    answer: overrides.answer ?? `回答 ${requestId}`,
    citations: overrides.citations ?? [{ start: 20, end: 30, quote: '观测本身不会改变结论' }],
  };
}

function createDeferred() {
  let resolve;
  let reject;
  const promise = new Promise((res, rej) => {
    resolve = res;
    reject = rej;
  });
  return { promise, resolve, reject };
}

function createHarness(options = {}) {
  const events = [];
  const renders = [];
  const stoppedIds = [];
  const pauseEvents = [];
  const deferredById = new Map();

  const session = createSession({
    request(ask) {
      events.push(`request:${ask.requestId}`);
      if (options.requestImpl) {
        return options.requestImpl(ask, { events, deferredById });
      }
      const d = createDeferred();
      deferredById.set(ask.requestId, d);
      return d.promise;
    },
    stop(requestId) {
      events.push(`stop:${requestId}`);
      stoppedIds.push(requestId);
      if (options.onStop) options.onStop(requestId);
    },
    render(explain, ctx) {
      events.push(`render:${explain.requestId}`);
      renders.push({ explain, ctx });
    },
    clear() {
      events.push('clear');
      if (options.onClear) options.onClear();
    },
    onTargetPause(info) {
      events.push(`pause:${info.paused}:${info.reason}`);
      pauseEvents.push(info);
    },
  });

  return { session, events, renders, stoppedIds, pauseEvents, deferredById };
}

test('参数校验：createSession 校验必需回调，非法 Ask/Explain 不渲染且不崩溃', async () => {
  assert.throws(() => createSession(null), TypeError);
  assert.throws(() => createSession({ request: () => {}, stop: () => {}, render: () => {} }), TypeError);

  const h = createHarness();
  const badAsk = await h.session.ask({ requestId: '', anchor: makeAnchor(), question: 'x' });
  assert.equal(badAsk.accepted, false);
  assert.equal(badAsk.reason, 'invalid-ask');
  assert.equal(h.events.length, 0);

  const badRangeAsk = await h.session.ask({
    requestId: 'req-bad-range',
    anchor: makeAnchor({ start: 30, end: 10 }),
    question: 'x',
  });
  assert.equal(badRangeAsk.accepted, false);
  assert.equal(badRangeAsk.reason, 'invalid-ask');

  const p = h.session.ask(makeAsk('req-1'));
  const badCitationRes = h.session.accept({
    requestId: 'req-1',
    docId: 'reading-session-01',
    revision: '1',
    answer: 'ok',
    citations: [{ start: 10, end: 2, quote: 'bad' }],
  });
  assert.equal(badCitationRes.accepted, false);
  assert.equal(badCitationRes.reason, 'invalid-explain');
  assert.equal(h.renders.length, 0);

  h.session.cancel();
  await p;
});

test('停止时序铁律：cancel / 新 ask / 切书 / revoke / dispose 均先同步 clear() 再 stop(requestId)', async () => {
  // 1. cancel
  {
    const h = createHarness();
    const p = h.session.ask(makeAsk('c-1'));
    h.session.cancel();
    assert.deepEqual(h.events, ['request:c-1', 'clear', 'stop:c-1']);
    const r = await p;
    assert.equal(r.accepted, false);
    assert.equal(r.reason, 'cancelled');
  }

  // 2. 新 ask 顶替旧请求
  {
    const h = createHarness();
    const p1 = h.session.ask(makeAsk('n-1'));
    const p2 = h.session.ask(makeAsk('n-2'));
    assert.deepEqual(h.events, ['request:n-1', 'clear', 'stop:n-1', 'request:n-2']);
    assert.equal((await p1).reason, 'superseded');
    h.deferredById.get('n-2').resolve(makeExplain('n-2'));
    assert.equal((await p2).accepted, true);
  }

  // 3. 切书（docId 变更与 revision 变更）
  {
    const h = createHarness();
    const p1 = h.session.ask(makeAsk('d-1'));
    h.session.switchDocument({ docId: 'reading-session-02', revision: '1' });
    assert.deepEqual(h.events, ['request:d-1', 'clear', 'stop:d-1']);
    assert.equal((await p1).reason, 'doc-switched');

    const p2 = h.session.ask(makeAsk('d-2', { anchor: { docId: 'reading-session-02', revision: '1' } }));
    const p3 = h.session.ask(makeAsk('d-3', { anchor: { docId: 'reading-session-02', revision: '2' } }));
    assert.deepEqual(h.events.slice(-4), ['request:d-2', 'clear', 'stop:d-2', 'request:d-3']);
    assert.equal((await p2).reason, 'doc-switched');
    h.session.cancel();
    await p3;
  }

  // 4. revoke
  {
    const h = createHarness();
    const p = h.session.ask(makeAsk('r-1'));
    h.session.revoke();
    assert.deepEqual(h.events, ['request:r-1', 'clear', 'stop:r-1']);
    assert.equal((await p).reason, 'revoked');
  }

  // 5. dispose
  {
    const h = createHarness();
    const p = h.session.ask(makeAsk('x-1'));
    h.session.dispose();
    assert.deepEqual(h.events, ['request:x-1', 'clear', 'stop:x-1']);
    assert.equal((await p).reason, 'disposed');
  }
});

test('重入防御：在 clear() 或 stop() 回调内部同步重入 accept(explain) 必被拒绝', async () => {
  let sessionRef;
  let reenterClearRes;
  let reenterStopRes;

  const h = createHarness({
    onClear() {
      reenterClearRes = sessionRef.accept(makeExplain('re-1'));
    },
    onStop() {
      reenterStopRes = sessionRef.accept(makeExplain('re-1'));
    },
  });
  sessionRef = h.session;

  const p = h.session.ask(makeAsk('re-1'));
  h.session.cancel();
  await p;

  assert.equal(reenterClearRes.accepted, false);
  assert.equal(reenterStopRes.accepted, false);
  assert.equal(h.renders.length, 0);
});

test('乱序竞态：A 慢 B 快 -> B 胜出并仅渲染 B，迟到 A 不渲染也不重启', async () => {
  const h = createHarness();
  const pA = h.session.ask(makeAsk('req-A'));
  const pB = h.session.ask(makeAsk('req-B'));

  // B 先到
  h.deferredById.get('req-B').resolve(makeExplain('req-B', { answer: '来自 B 的解释' }));
  const resB = await pB;
  assert.equal(resB.accepted, true);
  assert.equal(h.renders.length, 1);
  assert.equal(h.renders[0].explain.requestId, 'req-B');

  // A 迟到（Promise resolve + 显式 accept 双路模拟）
  const lateA = makeExplain('req-A', { answer: '迟到 A' });
  h.deferredById.get('req-A').resolve(lateA);
  const resA = await pA;
  const directLateA = h.session.accept(lateA);

  await new Promise((r) => setTimeout(r, 0));

  assert.equal(resA.accepted, false);
  assert.equal(resA.reason, 'superseded');
  assert.equal(directLateA.accepted, false);
  assert.equal(directLateA.reason, 'superseded');

  // 没有新 request、没有被清掉、也没有渲染 A
  assert.equal(h.renders.length, 1);
  assert.equal(h.renders[0].explain.requestId, 'req-B');
  assert.equal(h.session.getState().explanation.requestId, 'req-B');
  assert.deepEqual(h.events, [
    'request:req-A',
    'clear',
    'stop:req-A',
    'request:req-B',
    'render:req-B',
  ]);
});

test('取消后晚到、撤销后晚到、切书后（docId / revision mismatch）晚到一律拒绝', async () => {
  // 取消后晚到
  const h1 = createHarness();
  const pCancel = h1.session.ask(makeAsk('c-late'));
  h1.session.cancel();
  h1.deferredById.get('c-late').resolve(makeExplain('c-late'));
  await pCancel;
  const pushAfterCancel = h1.session.accept(makeExplain('c-late'));
  assert.equal(pushAfterCancel.accepted, false);
  assert.equal(pushAfterCancel.reason, 'cancelled');
  assert.equal(h1.renders.length, 0);

  // 撤销后晚到（锁定时新提问也拒绝，restore 后可恢复）
  const h2 = createHarness();
  const pRevoke = h2.session.ask(makeAsk('rv-late'));
  h2.session.revoke();
  h2.deferredById.get('rv-late').resolve(makeExplain('rv-late'));
  await pRevoke;
  assert.equal(h2.session.accept(makeExplain('rv-late')).reason, 'revoked');
  const blockedAsk = await h2.session.ask(makeAsk('after-revoke'));
  assert.equal(blockedAsk.accepted, false);
  assert.equal(blockedAsk.reason, 'revoked');
  assert.equal(h2.session.restore(), true);
  assert.equal(h2.renders.length, 0);

  // 切书后：旧请求已因切书停掉；新文档中即使手工注入旧 docId 或旧 revision 的响应也被拒绝
  const h3 = createHarness();
  const pOld = h3.session.ask(makeAsk('sw-1', { anchor: { docId: 'doc-1', revision: '1' } }));
  const pNew = h3.session.ask(makeAsk('sw-2', { anchor: { docId: 'doc-2', revision: '3' } }));
  await pOld;

  const wrongDoc = h3.session.accept(makeExplain('sw-2', { docId: 'doc-1', revision: '3' }));
  assert.equal(wrongDoc.accepted, false);
  assert.equal(wrongDoc.reason, 'doc-mismatch');

  const wrongRev = h3.session.accept(makeExplain('sw-2', { docId: 'doc-2', revision: '2' }));
  assert.equal(wrongRev.accepted, false);
  assert.equal(wrongRev.reason, 'doc-mismatch');
  assert.equal(h3.renders.length, 0);

  // 正确 docId + revision 才可渲染
  h3.deferredById.get('sw-2').resolve(makeExplain('sw-2', { docId: 'doc-2', revision: '3' }));
  assert.equal((await pNew).accepted, true);
  assert.equal(h3.renders.length, 1);
});

test('重复响应拦截与 requestId 去重：同响应二次到达只渲染一次', async () => {
  const h = createHarness();
  const p = h.session.ask(makeAsk('dup-1'));
  const exp = makeExplain('dup-1');

  // 通过 accept 先送达，随后 request Promise 也以同一份 Explain resolve
  const first = h.session.accept(exp);
  assert.equal(first.accepted, true);
  const second = h.session.accept(exp);
  assert.equal(second.accepted, false);
  assert.equal(second.reason, 'duplicate');

  h.deferredById.get('dup-1').resolve(exp);
  const fromAsk = await p;
  assert.equal(fromAsk.accepted, true);
  assert.equal(h.renders.length, 1);

  // 复用已用 requestId 发起新提问也应被拒绝
  const reuse = await h.session.ask(makeAsk('dup-1'));
  assert.equal(reuse.accepted, false);
  assert.equal(reuse.reason, 'duplicate-request-id');
  assert.equal(h.renders.length, 1);
});

test('重复 dispose 安全幂等，销毁后不再触发 clear/stop 或接受请求', async () => {
  const h = createHarness();
  const p = h.session.ask(makeAsk('disp-1'));
  const d1 = h.session.dispose();
  const d2 = h.session.dispose();
  const d3 = h.session.dispose();

  assert.equal(d1.alreadyDisposed, false);
  assert.equal(d2.alreadyDisposed, true);
  assert.equal(d3.alreadyDisposed, true);

  assert.deepEqual(h.events, ['request:disp-1', 'clear', 'stop:disp-1']);
  await p;

  const askAfter = await h.session.ask(makeAsk('disp-2'));
  assert.equal(askAfter.accepted, false);
  assert.equal(askAfter.reason, 'disposed');
  assert.equal(h.session.accept(makeExplain('disp-1')).reason, 'disposed');
  assert.equal(h.session.cancel().reason, 'disposed');
  assert.equal(h.session.switchDocument({ docId: 'x', revision: '1' }).reason, 'disposed');
  assert.equal(h.session.updateView({ page: 2 }).reason, 'disposed');
  assert.deepEqual(h.events, ['request:disp-1', 'clear', 'stop:disp-1']);
});

test('翻页与滚出视口仅暂停指向，不取消请求也不清空有效解释', async () => {
  const h = createHarness();
  const p = h.session.ask(makeAsk('pg-1', { anchor: { docId: 'book-1', revision: '1', page: 3 } }));

  // 请求途中临时翻到第 4 页：不停机、不清空
  const u1 = h.session.updateView({ page: 4 });
  assert.equal(u1.targetPaused, true);
  assert.equal(u1.pauseReason, 'page-changed');
  assert.equal(h.stoppedIds.length, 0);
  assert.equal(h.events.includes('clear'), false);

  // 第 3 页的解释依然正常到达并保留
  h.deferredById.get('pg-1').resolve(makeExplain('pg-1', { docId: 'book-1', revision: '1' }));
  const res = await p;
  assert.equal(res.accepted, true);
  assert.equal(res.targetPaused, true);
  assert.equal(h.renders.length, 1);
  assert.equal(h.session.getState().explanation.answer, '回答 pg-1');

  // 翻回第 3 页：恢复指向，解释仍在
  const u2 = h.session.updateView({ page: 3 });
  assert.equal(u2.targetPaused, false);
  assert.equal(u2.pauseReason, null);
  assert.equal(h.session.getState().explanation.answer, '回答 pg-1');

  // 同页滚出视口 / 滚回视口
  const u3 = h.session.updateView({ visible: false });
  assert.equal(u3.targetPaused, true);
  assert.equal(u3.pauseReason, 'out-of-view');
  assert.equal(h.session.getState().explanation.answer, '回答 pg-1');
  assert.equal(h.events.includes('clear'), false);

  const u4 = h.session.updateView({ visible: true });
  assert.equal(u4.targetPaused, false);
  assert.equal(h.events.includes('clear'), false);
  assert.equal(h.stoppedIds.length, 0);
});

test('前端序号与 Bridge ControlEpoch 解耦，且输入对象引用隔离', async () => {
  const h = createHarness();
  const askObj = makeAsk('ep-1');
  askObj.controlEpoch = 999; // 干扰字段不应影响前端状态机
  const p = h.session.ask(askObj);
  askObj.anchor.docId = 'mutated-by-caller';

  const explainObj = makeExplain('ep-1');
  explainObj.controlEpoch = 1; // 与 ask 不同的假 Bridge epoch 不应阻断前端 seq 匹配
  h.deferredById.get('ep-1').resolve(explainObj);

  const res = await p;
  assert.equal(res.accepted, true);
  assert.equal(h.session.getState().docId, 'reading-session-01');
  assert.equal(h.session.getState().activeSeq, 1);

  explainObj.answer = '外部篡改';
  assert.equal(h.session.getState().explanation.answer, '回答 ep-1');
});
