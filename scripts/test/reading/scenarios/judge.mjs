/**
 * RD12 · 独立判据判定器（只依据公开契约独立核算，不共享被测组件内部逻辑）
 */

export function overlapArea(a, b) {
  if (!a || !b) return 0;
  const x1 = Math.max(a.x, b.x);
  const y1 = Math.max(a.y, b.y);
  const x2 = Math.min(a.x + a.width, b.x + b.width);
  const y2 = Math.min(a.y + a.height, b.y + b.height);
  const w = Math.max(0, x2 - x1);
  const h = Math.max(0, y2 - y1);
  return w * h;
}

export function evaluateTargetAlignment({
  target,
  truthRectCss,
  lineRectsCss = [],
  panelRectCss = null,
  viewport,
  toleranceCssPx = 2.0,
}) {
  const findings = [];
  if (!target || target.visible !== true || !target.box || !target.point) {
    findings.push('TARGET_INVISIBLE_OR_EMPTY');
    return { ok: false, findings, cssBox: null, centerDeviationPx: Infinity };
  }

  const { origin, scale } = viewport;
  const cssBox = {
    x: (target.box.x - origin.x) / scale,
    y: (target.box.y - origin.y) / scale,
    width: target.box.width / scale,
    height: target.box.height / scale,
  };
  const cssPoint = {
    x: (target.point.x - origin.x) / scale,
    y: (target.point.y - origin.y) / scale,
  };

  const dx = Math.abs(cssPoint.x - (truthRectCss.x + truthRectCss.width / 2));
  const dy = Math.abs(cssPoint.y - (truthRectCss.y + truthRectCss.height / 2));
  const topDiff = Math.abs(cssBox.y - truthRectCss.y);
  const centerDeviationPx = Math.hypot(dx, dy);

  if (dy > toleranceCssPx || topDiff > toleranceCssPx || cssBox.height < 4) {
    findings.push('WRONG_LINE_DETECTED');
  }

  if (panelRectCss) {
    const rectsToProtect = lineRectsCss.length > 0 ? lineRectsCss : [truthRectCss];
    for (const r of rectsToProtect) {
      if (overlapArea(panelRectCss, r) > 0.01) {
        findings.push('PANEL_OCCLUDES_SELECTION');
        break;
      }
    }
  }

  return {
    ok: findings.length === 0,
    findings,
    cssBox,
    cssPoint,
    centerDeviationPx,
    topDiff,
  };
}

export function evaluateReplyIntegrity({
  expectedDocId,
  expectedRevision,
  expectedWinnerRequestId,
  forbiddenRequestIds = [],
  selectionRange = null,
  renderedExplain = null,
  renderHistory = [],
  acceptLog = [],
}) {
  const findings = [];

  for (const id of forbiddenRequestIds) {
    if (renderedExplain && renderedExplain.requestId === id) {
      findings.push('STALE_REPLY_LEAK');
    }
    if (renderHistory.some((item) => item && item.requestId === id)) {
      findings.push('STALE_REPLY_LEAK');
    }
    const acc = acceptLog.find((entry) => entry.requestId === id && entry.accepted === true);
    if (acc) {
      findings.push('STALE_REPLY_ACCEPTED');
    }
  }

  if (expectedWinnerRequestId && (!renderedExplain || renderedExplain.requestId !== expectedWinnerRequestId)) {
    findings.push('MISSING_EXPECTED_WINNER');
  }

  if (renderedExplain) {
    if (renderedExplain.docId !== expectedDocId || renderedExplain.revision !== expectedRevision) {
      findings.push('WRONG_DOC_LEAK');
    }
    if (selectionRange && Array.isArray(renderedExplain.citations)) {
      for (const c of renderedExplain.citations) {
        if (
          typeof c.start !== 'number' ||
          typeof c.end !== 'number' ||
          c.start < selectionRange.start ||
          c.end > selectionRange.end
        ) {
          findings.push('UNGROUNDED_CITATION_LEAK');
          break;
        }
      }
    }
  }

  return {
    ok: findings.length === 0,
    findings: Array.from(new Set(findings)),
  };
}
