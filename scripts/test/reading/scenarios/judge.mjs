/**
 * RD12 · 独立判据判定器（只依据公开契约独立核算，不共享被测组件内部逻辑）
 */

function isFiniteNum(v) {
  return typeof v === 'number' && Number.isFinite(v);
}

function isValidRect(rect, requirePositive = true) {
  if (!rect || typeof rect !== 'object') return false;
  const { x, y, width, height } = rect;
  if (![x, y, width, height].every(isFiniteNum)) return false;
  return requirePositive ? width > 0 && height > 0 : width >= 0 && height >= 0;
}

function isValidPoint(point) {
  return Boolean(point && typeof point === 'object' && isFiniteNum(point.x) && isFiniteNum(point.y));
}

export function overlapArea(a, b) {
  if (!isValidRect(a, true) || !isValidRect(b, true)) return 0;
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
  if (
    !viewport ||
    typeof viewport !== 'object' ||
    !isValidPoint(viewport.origin) ||
    !isFiniteNum(viewport.scale) ||
    viewport.scale <= 0 ||
    !isValidRect(truthRectCss, true) ||
    !isFiniteNum(toleranceCssPx) ||
    toleranceCssPx < 0
  ) {
    findings.push('NON_FINITE_OR_INVALID_TARGET');
    return { ok: false, findings, cssBox: null, cssPoint: null, centerDeviationPx: Infinity };
  }

  if (!target || target.visible !== true || !isValidRect(target.box, true) || !isValidPoint(target.point)) {
    const hasMalformed = Boolean(target && target.visible === true);
    findings.push(hasMalformed ? 'NON_FINITE_OR_INVALID_TARGET' : 'TARGET_INVISIBLE_OR_EMPTY');
    return { ok: false, findings, cssBox: null, cssPoint: null, centerDeviationPx: Infinity };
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

  if (!isValidRect(cssBox, true) || !isValidPoint(cssPoint)) {
    findings.push('NON_FINITE_OR_INVALID_TARGET');
    return { ok: false, findings, cssBox: null, cssPoint: null, centerDeviationPx: Infinity };
  }

  const dx = Math.abs(cssPoint.x - (truthRectCss.x + truthRectCss.width / 2));
  const dy = Math.abs(cssPoint.y - (truthRectCss.y + truthRectCss.height / 2));
  const leftDiff = Math.abs(cssBox.x - truthRectCss.x);
  const topDiff = Math.abs(cssBox.y - truthRectCss.y);
  const rightDiff = Math.abs(cssBox.x + cssBox.width - (truthRectCss.x + truthRectCss.width));
  const bottomDiff = Math.abs(cssBox.y + cssBox.height - (truthRectCss.y + truthRectCss.height));
  const centerDeviationPx = Math.hypot(dx, dy);

  if (dy > toleranceCssPx || topDiff > toleranceCssPx || bottomDiff > toleranceCssPx) {
    findings.push('WRONG_LINE_DETECTED');
  }

  if (dx > toleranceCssPx || leftDiff > toleranceCssPx || rightDiff > toleranceCssPx) {
    findings.push('WRONG_HORIZONTAL_OFFSET');
  }

  if (centerDeviationPx > toleranceCssPx) {
    findings.push('CENTER_DEVIATION_EXCEEDED');
  }

  if (cssBox.height < 4 || cssBox.width < 4) {
    findings.push('COLLAPSED_OR_SLIVER_TARGET');
  }

  if (
    cssPoint.x < cssBox.x - 1e-3 ||
    cssPoint.x > cssBox.x + cssBox.width + 1e-3 ||
    cssPoint.y < cssBox.y - 1e-3 ||
    cssPoint.y > cssBox.y + cssBox.height + 1e-3
  ) {
    findings.push('POINT_OUTSIDE_BOX');
  }

  if (panelRectCss !== null) {
    if (!isValidRect(panelRectCss, true)) {
      findings.push('NON_FINITE_OR_INVALID_TARGET');
    } else {
      const rectsToProtect = lineRectsCss.length > 0 ? lineRectsCss : [truthRectCss];
      for (const r of rectsToProtect) {
        if (!isValidRect(r, true)) {
          findings.push('NON_FINITE_OR_INVALID_TARGET');
          break;
        }
        if (overlapArea(panelRectCss, r) > 0.01) {
          findings.push('PANEL_OCCLUDES_SELECTION');
          break;
        }
      }
    }
  }

  const dedup = Array.from(new Set(findings));
  return {
    ok: dedup.length === 0,
    findings: dedup,
    cssBox,
    cssPoint,
    dx,
    dy,
    leftDiff,
    topDiff,
    centerDeviationPx,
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
