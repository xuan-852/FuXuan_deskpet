/**
 * RD07 — 共读单通道状态机与取消控制
 *
 * 契约：
 * - createSession({ request, stop, render, clear, onTargetPause? })
 *   返回 { ask, accept, cancel, dispose, switchDocument, updateView, revoke, restore, getState }
 * - request(Ask): Promise<Explain>
 * - Ask = { requestId, anchor, question }
 *   Anchor = { docId, revision, page, start, end, quote }
 * - Explain = { requestId, docId, revision, answer, citations: [{ start, end, quote }] }
 *
 * 核心不变量：
 * 1. 单通道严格互斥：同一时间至多一个活跃请求，前端单调序号与 Bridge ControlEpoch 完全解耦。
 * 2. 停止顺序铁律：cancel / 新 ask / 切书(docId 或 revision 变化) / revoke / dispose 时，
 *    先同步更新状态并调用 clear()，再同步调用 stop(requestId)。
 * 3. 拒绝一切重复、乱序、切书后、取消/撤销/销毁后的晚到响应；A 慢 B 快时 B 胜出，迟到 A 不重启不渲染。
 * 4. 翻页（page 变化 / 滚出视口）仅暂停靶向指向，不取消进行中请求，也不清空有效解释。
 */

function isNonEmptyString(value) {
  return typeof value === 'string' && value.trim().length > 0;
}

function isNonNegativeInt(value) {
  return typeof value === 'number' && Number.isSafeInteger(value) && value >= 0;
}

function validateAnchor(anchor) {
  if (!anchor || typeof anchor !== 'object') return false;
  if (!isNonEmptyString(anchor.docId)) return false;
  if (!isNonEmptyString(anchor.revision)) return false;
  if (typeof anchor.page !== 'number' || !Number.isSafeInteger(anchor.page) || anchor.page < 1) {
    return false;
  }
  if (!isNonNegativeInt(anchor.start) || !isNonNegativeInt(anchor.end) || anchor.end < anchor.start) {
    return false;
  }
  if (typeof anchor.quote !== 'string') return false;
  return true;
}

function cloneAnchor(anchor) {
  return {
    docId: anchor.docId,
    revision: anchor.revision,
    page: anchor.page,
    start: anchor.start,
    end: anchor.end,
    quote: anchor.quote,
  };
}

function validateAsk(ask) {
  if (!ask || typeof ask !== 'object') return false;
  if (!isNonEmptyString(ask.requestId)) return false;
  if (typeof ask.question !== 'string' || ask.question.trim().length === 0) return false;
  if (!validateAnchor(ask.anchor)) return false;
  return true;
}

function cloneAsk(ask) {
  return {
    requestId: ask.requestId,
    anchor: cloneAnchor(ask.anchor),
    question: ask.question,
  };
}

function validateCitation(citation) {
  if (!citation || typeof citation !== 'object') return false;
  if (!isNonNegativeInt(citation.start) || !isNonNegativeInt(citation.end)) return false;
  if (citation.end < citation.start) return false;
  if (typeof citation.quote !== 'string') return false;
  return true;
}

function validateExplain(explain) {
  if (!explain || typeof explain !== 'object') return false;
  if (!isNonEmptyString(explain.requestId)) return false;
  if (!isNonEmptyString(explain.docId)) return false;
  if (!isNonEmptyString(explain.revision)) return false;
  if (typeof explain.answer !== 'string') return false;
  if (!Array.isArray(explain.citations)) return false;
  for (const item of explain.citations) {
    if (!validateCitation(item)) return false;
  }
  return true;
}

function cloneExplain(explain) {
  return {
    requestId: explain.requestId,
    docId: explain.docId,
    revision: explain.revision,
    answer: explain.answer,
    citations: explain.citations.map((item) => ({
      start: item.start,
      end: item.end,
      quote: item.quote,
    })),
  };
}

export function createSession(deps) {
  if (!deps || typeof deps !== 'object') {
    throw new TypeError('createSession requires an options object');
  }
  const { request, stop, render, clear, onTargetPause } = deps;
  if (typeof request !== 'function') {
    throw new TypeError('createSession requires a request(Ask) function');
  }
  if (typeof stop !== 'function') {
    throw new TypeError('createSession requires a stop(requestId) function');
  }
  if (typeof render !== 'function') {
    throw new TypeError('createSession requires a render(Explain) function');
  }
  if (typeof clear !== 'function') {
    throw new TypeError('createSession requires a clear() function');
  }
  if (onTargetPause !== undefined && typeof onTargetPause !== 'function') {
    throw new TypeError('onTargetPause must be a function when provided');
  }

  let nextSeq = 0;
  let activeSeq = 0;
  let disposed = false;
  let revoked = false;

  let currentDoc = null; // { docId, revision }
  let anchorPage = null;
  let viewPage = null;
  let targetVisible = true;
  let targetPaused = false;
  let pauseReason = null;

  let pending = null; // { seq, requestId, docId, revision, page, settle }
  let activeExplain = null;
  let hasRendered = false;

  const knownRequestIds = new Set();
  const completedRequestIds = new Set();
  const stoppedReasons = new Map(); // requestId -> reason

  function computePauseState() {
    const hasSubject = pending !== null || activeExplain !== null;
    if (!hasSubject) {
      return { paused: false, reason: null };
    }
    if (viewPage !== null && anchorPage !== null && viewPage !== anchorPage) {
      return { paused: true, reason: 'page-changed' };
    }
    if (!targetVisible) {
      return { paused: true, reason: 'out-of-view' };
    }
    return { paused: false, reason: null };
  }

  function syncPauseState() {
    const next = computePauseState();
    const changed = next.paused !== targetPaused || next.reason !== pauseReason;
    targetPaused = next.paused;
    pauseReason = next.reason;
    if (changed && onTargetPause) {
      onTargetPause({
        paused: targetPaused,
        reason: pauseReason,
        anchorPage,
        viewPage,
        targetVisible,
      });
    }
  }

  function buildRenderContext(requestId) {
    return {
      requestId,
      docId: currentDoc ? currentDoc.docId : null,
      revision: currentDoc ? currentDoc.revision : null,
      anchorPage,
      viewPage,
      targetVisible,
      targetPaused,
      pauseReason,
    };
  }

  /**
   * 统一停止路径：
   * 先在内部标记状态并清空上下文，再同步执行 clear()，最后若存在在途请求则执行 stop(requestId)。
   */
  function performStop(reason, options = {}) {
    const {
      alwaysClear = true,
      resetDoc = false,
      newDoc = null,
      markRevoked = false,
    } = options;

    const prevPending = pending;
    const hadRender = hasRendered || activeExplain !== null;
    const reqIdToStop = prevPending ? prevPending.requestId : null;

    if (prevPending) {
      pending = null;
      stoppedReasons.set(prevPending.requestId, reason);
    }

    activeExplain = null;
    hasRendered = false;
    anchorPage = null;
    targetPaused = false;
    pauseReason = null;

    if (markRevoked) {
      revoked = true;
    }
    if (resetDoc) {
      currentDoc = newDoc ? { docId: newDoc.docId, revision: newDoc.revision } : null;
      viewPage = null;
      targetVisible = true;
    }

    const shouldClear = alwaysClear || reqIdToStop !== null || hadRender;
    try {
      if (shouldClear) {
        clear();
      }
    } finally {
      if (reqIdToStop !== null) {
        stop(reqIdToStop);
      }
    }

    if (prevPending) {
      prevPending.settle({
        accepted: false,
        status: reason,
        reason,
        requestId: prevPending.requestId,
      });
    }

    return {
      stopped: reqIdToStop !== null || hadRender || shouldClear,
      requestId: reqIdToStop,
      reason,
    };
  }

  function evaluateRejectionReason(explain) {
    if (disposed) return 'disposed';
    if (revoked) return 'revoked';
    if (!validateExplain(explain)) return 'invalid-explain';

    if (completedRequestIds.has(explain.requestId)) {
      return 'duplicate';
    }
    if (stoppedReasons.has(explain.requestId)) {
      return stoppedReasons.get(explain.requestId);
    }
    if (!currentDoc || explain.docId !== currentDoc.docId || explain.revision !== currentDoc.revision) {
      return 'doc-mismatch';
    }
    if (!pending || pending.requestId !== explain.requestId || pending.seq !== activeSeq) {
      return 'stale-request';
    }
    return null;
  }

  function acceptInternal(explain, expectedSeq) {
    if (expectedSeq !== undefined && expectedSeq !== activeSeq) {
      if (disposed) return { accepted: false, status: 'disposed', reason: 'disposed' };
      if (revoked) return { accepted: false, status: 'revoked', reason: 'revoked' };
      const reqId = explain && typeof explain === 'object' ? explain.requestId : undefined;
      const recorded = reqId && stoppedReasons.get(reqId);
      const reason = recorded || 'stale-request';
      return { accepted: false, status: reason, reason, requestId: reqId ?? null };
    }

    const rejection = evaluateRejectionReason(explain);
    if (rejection !== null) {
      return {
        accepted: false,
        status: rejection,
        reason: rejection,
        requestId: explain && typeof explain === 'object' && typeof explain.requestId === 'string'
          ? explain.requestId
          : null,
      };
    }

    const safeExplain = cloneExplain(explain);
    const activeEntry = pending;
    pending = null;
    completedRequestIds.add(safeExplain.requestId);
    activeExplain = safeExplain;
    hasRendered = true;
    syncPauseState();

    const ctx = buildRenderContext(safeExplain.requestId);
    render(safeExplain, ctx);

    const result = {
      accepted: true,
      status: 'accepted',
      reason: null,
      requestId: safeExplain.requestId,
      seq: activeEntry.seq,
      explain: safeExplain,
      targetPaused,
    };

    activeEntry.settle(result);
    return result;
  }

  function accept(explain) {
    return acceptInternal(explain, undefined);
  }

  function ask(askInput) {
    if (disposed) {
      return Promise.resolve({
        accepted: false,
        status: 'disposed',
        reason: 'disposed',
        requestId: null,
      });
    }
    if (revoked) {
      return Promise.resolve({
        accepted: false,
        status: 'revoked',
        reason: 'revoked',
        requestId: askInput && typeof askInput.requestId === 'string' ? askInput.requestId : null,
      });
    }
    if (!validateAsk(askInput)) {
      return Promise.resolve({
        accepted: false,
        status: 'invalid-ask',
        reason: 'invalid-ask',
        requestId: askInput && typeof askInput.requestId === 'string' ? askInput.requestId : null,
      });
    }
    if (knownRequestIds.has(askInput.requestId)) {
      return Promise.resolve({
        accepted: false,
        status: 'duplicate-request-id',
        reason: 'duplicate-request-id',
        requestId: askInput.requestId,
      });
    }

    const safeAsk = cloneAsk(askInput);
    const docChanged = Boolean(
      currentDoc &&
        (currentDoc.docId !== safeAsk.anchor.docId || currentDoc.revision !== safeAsk.anchor.revision),
    );

    if (pending !== null || hasRendered || activeExplain !== null || docChanged) {
      performStop(docChanged ? 'doc-switched' : 'superseded', {
        alwaysClear: true,
        resetDoc: docChanged,
      });
    }

    knownRequestIds.add(safeAsk.requestId);
    const seq = ++nextSeq;
    activeSeq = seq;
    currentDoc = {
      docId: safeAsk.anchor.docId,
      revision: safeAsk.anchor.revision,
    };
    anchorPage = safeAsk.anchor.page;
    viewPage = safeAsk.anchor.page;
    targetVisible = true;
    targetPaused = false;
    pauseReason = null;

    let settled = false;
    let resolveFn;
    const outcomePromise = new Promise((resolve) => {
      resolveFn = resolve;
    });
    const settle = (value) => {
      if (settled) return;
      settled = true;
      resolveFn(value);
    };

    pending = {
      seq,
      requestId: safeAsk.requestId,
      docId: safeAsk.anchor.docId,
      revision: safeAsk.anchor.revision,
      page: safeAsk.anchor.page,
      settle,
    };

    let rawRequestPromise;
    try {
      rawRequestPromise = Promise.resolve(request(cloneAsk(safeAsk)));
    } catch (err) {
      rawRequestPromise = Promise.reject(err);
    }

    rawRequestPromise.then(
      (explain) => {
        if (settled) {
          // 例如已通过 accept() 交付或已被 cancel/superseded；仍走一遍 acceptInternal 确保拒绝策略一致且不抛出未处理异常
          acceptInternal(explain, seq);
          return;
        }
        const res = acceptInternal(explain, seq);
        if (!res.accepted) {
          if (pending && pending.seq === seq) {
            pending = null;
            stoppedReasons.set(safeAsk.requestId, res.reason);
            syncPauseState();
          }
          settle(res);
        }
      },
      (error) => {
        if (settled) return;
        const reason = stoppedReasons.get(safeAsk.requestId) ||
          (disposed ? 'disposed' : revoked ? 'revoked' : pending && pending.seq === seq ? 'request-error' : 'stale-request');
        if (pending && pending.seq === seq) {
          pending = null;
          stoppedReasons.set(safeAsk.requestId, reason);
          syncPauseState();
        }
        settle({
          accepted: false,
          status: reason,
          reason,
          requestId: safeAsk.requestId,
          error,
        });
      },
    );

    return outcomePromise;
  }

  function switchDocument(nextDoc) {
    if (disposed) {
      return { switched: false, reason: 'disposed' };
    }
    if (!nextDoc || typeof nextDoc !== 'object' || !isNonEmptyString(nextDoc.docId) || !isNonEmptyString(nextDoc.revision)) {
      throw new TypeError('switchDocument requires { docId, revision }');
    }
    const unchanged = Boolean(
      currentDoc &&
        currentDoc.docId === nextDoc.docId &&
        currentDoc.revision === nextDoc.revision,
    );
    if (unchanged) {
      return { switched: false, reason: 'unchanged' };
    }
    const hadActive = pending !== null || hasRendered || activeExplain !== null;
    if (hadActive) {
      performStop('doc-switched', {
        alwaysClear: true,
        resetDoc: true,
        newDoc: nextDoc,
      });
    } else {
      currentDoc = { docId: nextDoc.docId, revision: nextDoc.revision };
      anchorPage = null;
      viewPage = null;
      targetVisible = true;
      targetPaused = false;
      pauseReason = null;
    }
    return { switched: true, reason: 'doc-switched' };
  }

  function updateView(view = {}) {
    if (disposed) {
      return { updated: false, reason: 'disposed', targetPaused };
    }
    if (!view || typeof view !== 'object') {
      throw new TypeError('updateView expects an object');
    }
    if (view.page !== undefined) {
      if (typeof view.page !== 'number' || !Number.isSafeInteger(view.page) || view.page < 1) {
        throw new TypeError('updateView.page must be a positive integer');
      }
      viewPage = view.page;
    }
    if (view.visible !== undefined) {
      if (typeof view.visible !== 'boolean') {
        throw new TypeError('updateView.visible must be a boolean');
      }
      targetVisible = view.visible;
    }
    // 翻页 / 滚出视口只更新指向暂停态，绝不调用 clear() 或 stop()
    syncPauseState();
    return {
      updated: true,
      targetPaused,
      pauseReason,
      viewPage,
      anchorPage,
      targetVisible,
      hasExplain: activeExplain !== null,
      hasPending: pending !== null,
    };
  }

  function cancel(reason = 'cancelled') {
    if (disposed) {
      return { stopped: false, requestId: null, reason: 'disposed' };
    }
    const stopReason = isNonEmptyString(reason) ? reason : 'cancelled';
    return performStop(stopReason, { alwaysClear: true });
  }

  function revoke(options = {}) {
    if (disposed) {
      return { stopped: false, requestId: null, reason: 'disposed' };
    }
    const lock = options && typeof options === 'object' && options.lock === false ? false : true;
    return performStop('revoked', {
      alwaysClear: true,
      markRevoked: lock,
    });
  }

  function restore() {
    if (disposed) return false;
    revoked = false;
    return true;
  }

  function dispose() {
    if (disposed) {
      return { disposed: true, alreadyDisposed: true };
    }
    const result = performStop('disposed', {
      alwaysClear: true,
      resetDoc: true,
      markRevoked: true,
    });
    disposed = true;
    return {
      disposed: true,
      alreadyDisposed: false,
      stoppedRequestId: result.requestId,
    };
  }

  function getState() {
    return {
      disposed,
      revoked,
      activeSeq,
      docId: currentDoc ? currentDoc.docId : null,
      revision: currentDoc ? currentDoc.revision : null,
      pendingRequestId: pending ? pending.requestId : null,
      anchorPage,
      viewPage,
      targetVisible,
      targetPaused,
      pauseReason,
      explanation: activeExplain ? cloneExplain(activeExplain) : null,
    };
  }

  return {
    ask,
    accept,
    cancel,
    dispose,
    switchDocument,
    updateView,
    revoke,
    restore,
    getState,
  };
}
