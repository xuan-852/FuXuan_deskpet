/**
 * RD07 — 共读单通道状态机与取消控制
 *
 * 契约：
 * - createSession({ request, stop, render, clear, onTargetPause?, onError? })
 *   返回 { ask, accept, cancel, dispose, switchDocument, updateView, revoke, restore, getState }
 * - request(Ask): Promise<Explain>
 * - Ask = { requestId, anchor, question }
 *   Anchor = { docId, revision, page, start, end, quote }
 * - Explain = { requestId, docId, revision, answer, citations: [{ start, end, quote }] }
 *
 * 核心不变量：
 * 1. 单通道严格互斥：同一时间至多一个活跃请求，前端单调序号与 Bridge ControlEpoch 完全解耦。
 * 2. 停止顺序与重入铁律：cancel / 新 ask / 切书(docId 或 revision 变化) / revoke / dispose 时，
 *    先同步更新状态并调用 clear()，再同步调用 stop(requestId)。
 *    回调返回后若期间发生重入切换/取消/撤权/销毁/新提问，外层 ask 立即终止，绝不继续发送或渲染。
 * 3. 失败可结算铁律：即使 clear() 或 stop(requestId) 同步抛断连异常或异步 reject，
 *    依然清屏优先、所有旧 ask 必被安全结算，绝不悬空或产生 unhandledRejection。
 * 4. 拒绝一切重复、乱序、切书后、取消/撤销/销毁后的晚到响应；A 慢 B 快时 B 胜出，迟到 A 不重启不渲染。
 * 5. 翻页（page 变化 / 滚出视口）仅暂停靶向指向，不取消进行中请求，也不清空有效解释。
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
  const { request, stop, render, clear, onTargetPause, onError } = deps;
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
  if (onError !== undefined && typeof onError !== 'function') {
    throw new TypeError('onError must be a function when provided');
  }

  let nextSeq = 0;
  let activeSeq = 0;
  let controlEpoch = 0;
  let lastControlReason = null;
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
  let lastStopError = null;
  let lastClearError = null;

  const knownRequestIds = new Set();
  const completedRequestIds = new Set();
  const stoppedReasons = new Map(); // requestId -> reason
  const unsettledBySeq = new Map(); // seq -> { requestId, settle }

  function reportError(err, meta) {
    if (meta && meta.stage === 'stop') {
      lastStopError = err;
    } else if (meta && meta.stage === 'clear') {
      lastClearError = err;
    }
    if (onError) {
      try {
        onError(err, meta);
      } catch {
        // 避免宿主错误处理回调本身造成二次崩溃或跳过结算
      }
    }
  }

  function settleAllOutstanding(reason, excludeSeq = null, extraFields = null) {
    for (const [entrySeq, entry] of Array.from(unsettledBySeq.entries())) {
      if (excludeSeq !== null && entrySeq === excludeSeq) continue;
      unsettledBySeq.delete(entrySeq);
      if (!stoppedReasons.has(entry.requestId) && !completedRequestIds.has(entry.requestId)) {
        stoppedReasons.set(entry.requestId, reason);
      }
      entry.settle({
        accepted: false,
        status: stoppedReasons.get(entry.requestId) || reason,
        reason: stoppedReasons.get(entry.requestId) || reason,
        requestId: entry.requestId,
        ...(extraFields || {}),
      });
    }
  }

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
   * 无论 clear() 或 stop() 是否抛出异常，都必须确保所有旧 ask 被结算且不留下未处理拒绝。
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
    let clearError = null;
    let stopError = null;

    try {
      if (shouldClear) {
        try {
          clear();
        } catch (err) {
          clearError = err;
          reportError(err, { stage: 'clear', requestId: reqIdToStop, reason });
        }
      }
      if (reqIdToStop !== null) {
        try {
          const stopResult = stop(reqIdToStop);
          if (stopResult && typeof stopResult.then === 'function') {
            stopResult.then(undefined, (asyncErr) => {
              reportError(asyncErr, { stage: 'stop', requestId: reqIdToStop, reason, async: true });
            });
          }
        } catch (err) {
          stopError = err;
          reportError(err, { stage: 'stop', requestId: reqIdToStop, reason, async: false });
        }
      }
    } finally {
      const extraFields = {
        ...(stopError ? { stopError, stopFailed: true } : {}),
        ...(clearError ? { clearError, clearFailed: true } : {}),
      };
      if (prevPending) {
        unsettledBySeq.delete(prevPending.seq);
        prevPending.settle({
          accepted: false,
          status: reason,
          reason,
          requestId: prevPending.requestId,
          ...extraFields,
        });
      }
      // 兜底结算所有早于或残留的未结算旧 ask，确保永不悬空（不误伤回调中重入新发起的 pending）
      const preserveSeq = pending ? pending.seq : null;
      settleAllOutstanding(reason, preserveSeq, extraFields);
    }

    return {
      stopped: reqIdToStop !== null || hadRender || shouldClear,
      requestId: reqIdToStop,
      reason,
      stopFailed: Boolean(stopError),
      ...(stopError ? { stopError } : {}),
      ...(clearError ? { clearFailed: true, clearError } : {}),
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
    unsettledBySeq.delete(activeEntry.seq);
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
    const myControlEpoch = ++controlEpoch;
    lastControlReason = 'superseded';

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

    // 关键重入核查：clear() / stop() 回调返回后重新核对最新权限、文档与并发代际，
    // 任一发生切书、取消、撤销、销毁或新 ask 重入时，绝不继续发起本请求或渲染。
    if (disposed) {
      return Promise.resolve({
        accepted: false,
        status: 'disposed',
        reason: 'disposed',
        requestId: safeAsk.requestId,
      });
    }
    if (revoked) {
      return Promise.resolve({
        accepted: false,
        status: 'revoked',
        reason: 'revoked',
        requestId: safeAsk.requestId,
      });
    }
    if (controlEpoch !== myControlEpoch) {
      const abortReason = lastControlReason || 'superseded';
      return Promise.resolve({
        accepted: false,
        status: abortReason,
        reason: abortReason,
        requestId: safeAsk.requestId,
      });
    }
    if (
      currentDoc &&
      (currentDoc.docId !== safeAsk.anchor.docId || currentDoc.revision !== safeAsk.anchor.revision)
    ) {
      return Promise.resolve({
        accepted: false,
        status: 'doc-switched',
        reason: 'doc-switched',
        requestId: safeAsk.requestId,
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
      unsettledBySeq.delete(seq);
      if (settled) return;
      settled = true;
      resolveFn(value);
    };

    const entry = {
      seq,
      requestId: safeAsk.requestId,
      docId: safeAsk.anchor.docId,
      revision: safeAsk.anchor.revision,
      page: safeAsk.anchor.page,
      settle,
    };
    pending = entry;
    unsettledBySeq.set(seq, entry);

    let rawRequestPromise;
    try {
      rawRequestPromise = Promise.resolve(request(cloneAsk(safeAsk)));
    } catch (err) {
      rawRequestPromise = Promise.reject(err);
    }

    rawRequestPromise.then(
      (explain) => {
        if (settled) {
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
    controlEpoch += 1;
    lastControlReason = 'doc-switched';

    const hadActive = pending !== null || hasRendered || activeExplain !== null || unsettledBySeq.size > 0;
    if (hadActive) {
      const stopRes = performStop('doc-switched', {
        alwaysClear: true,
        resetDoc: true,
        newDoc: nextDoc,
      });
      return { switched: true, reason: 'doc-switched', ...stopRes };
    }

    currentDoc = { docId: nextDoc.docId, revision: nextDoc.revision };
    anchorPage = null;
    viewPage = null;
    targetVisible = true;
    targetPaused = false;
    pauseReason = null;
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
    controlEpoch += 1;
    lastControlReason = stopReason;
    return performStop(stopReason, { alwaysClear: true });
  }

  function revoke(options = {}) {
    if (disposed) {
      return { stopped: false, requestId: null, reason: 'disposed' };
    }
    const lock = options && typeof options === 'object' && options.lock === false ? false : true;
    controlEpoch += 1;
    lastControlReason = 'revoked';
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
    controlEpoch += 1;
    lastControlReason = 'disposed';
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
      stopFailed: result.stopFailed,
      ...(result.stopError ? { stopError: result.stopError } : {}),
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
      lastStopError,
      lastClearError,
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
