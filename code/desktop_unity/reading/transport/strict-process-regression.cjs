"use strict";

// Independent strict-mode regression for #989:
// rejected Promise replies from synchronous authorize/currentEpoch callbacks are
// observed (fail closed) and must not trigger an unhandled rejection under
// `node --unhandled-rejections=strict`. Run directly or via index.test.cjs.

const { createReadingHandler } = require("./index.cjs");

const QUOTE = "先核对潮位尺读数，再记录风向与浪高。";
let unhandled = 0;
process.on("unhandledRejection", () => {
  unhandled += 1;
});
process.on("uncaughtException", () => {
  unhandled += 1;
});

function makeCtx(epoch = 1) {
  return { sessionId: "sess-strict", epoch };
}

function makeAsk(requestId) {
  return {
    requestId,
    anchor: {
      docId: "synthetic-strict-doc",
      revision: "1",
      page: 2,
      start: 50,
      end: 68,
      quote: QUOTE,
    },
    question: "严格模式合成问题？",
  };
}

function makeExplain(ask) {
  return {
    requestId: ask.requestId,
    docId: ask.anchor.docId,
    revision: ask.anchor.revision,
    answer: "合成讲解。",
    citations: [{ start: 50, end: 68, quote: QUOTE }],
  };
}

async function codeOf(promise) {
  try {
    await promise;
    return "resolved";
  } catch (error) {
    return error?.code || error?.name || "unknown";
  }
}

(async () => {
  const authorizeRejected = await codeOf(
    createReadingHandler({
      explain: async () => {
        throw new Error("must not call explain");
      },
      authorize: () => Promise.reject(new Error("offline authorize")),
      currentEpoch: () => 1,
    }).ask(makeCtx(), makeAsk("req-strict-auth")),
  );

  const epochRejected = await codeOf(
    createReadingHandler({
      explain: async () => {
        throw new Error("must not call explain");
      },
      authorize: () => true,
      currentEpoch: () => Promise.reject(new Error("offline epoch")),
    }).ask(makeCtx(), makeAsk("req-strict-epoch")),
  );

  // Completion authorization returns a rejected Promise after the model resolves.
  let authMode = "allow";
  let resolveCompletionAuth;
  const completionAuthHandler = createReadingHandler({
    explain() {
      return new Promise((resolve) => {
        resolveCompletionAuth = resolve;
      });
    },
    authorize() {
      if (authMode === "reject") return Promise.reject(new Error("offline completion auth"));
      return true;
    },
    currentEpoch: () => 1,
  });
  const completionAuthAsk = makeAsk("req-strict-completion-auth");
  const completionAuthPromise = completionAuthHandler.ask(makeCtx(), completionAuthAsk);
  await Promise.resolve();
  authMode = "reject";
  resolveCompletionAuth(makeExplain(completionAuthAsk));
  const completionAuthRejected = await codeOf(completionAuthPromise);

  // Completion currentEpoch returns a rejected Promise after the model resolves.
  let epochCalls = 0;
  let resolveCompletionEpoch;
  const completionEpochHandler = createReadingHandler({
    explain() {
      return new Promise((resolve) => {
        resolveCompletionEpoch = resolve;
      });
    },
    authorize: () => true,
    currentEpoch() {
      epochCalls += 1;
      if (epochCalls === 1) return 1;
      return Promise.reject(new Error("offline completion epoch"));
    },
  });
  const completionEpochAsk = makeAsk("req-strict-completion-epoch");
  const completionEpochPromise = completionEpochHandler.ask(makeCtx(), completionEpochAsk);
  await Promise.resolve();
  resolveCompletionEpoch(makeExplain(completionEpochAsk));
  const completionEpochRejected = await codeOf(completionEpochPromise);

  // A normal request still completes after the fail-closed async paths.
  const next = await createReadingHandler({
    explain: async (ask) => makeExplain(ask),
    authorize: () => true,
    currentEpoch: () => 1,
  }).ask(makeCtx(), makeAsk("next-success"));

  // Give Node's unhandled-rejection warning/reporting path time to run.
  await new Promise((resolve) => setTimeout(resolve, 50));
  const result = {
    authorizeRejected,
    epochRejected,
    completionAuthRejected,
    completionEpochRejected,
    unhandled,
    nextOk: next.requestId,
  };
  console.log(JSON.stringify(result));
  const ok =
    authorizeRejected === "unauthorized" &&
    epochRejected === "epoch-unavailable" &&
    completionAuthRejected === "revoked" &&
    completionEpochRejected === "epoch-unavailable" &&
    unhandled === 0 &&
    next.requestId === "next-success";
  if (!ok) process.exitCode = 1;
})();
