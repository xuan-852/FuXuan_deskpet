"use strict";

// Independent-process regression for the #965 cancellation case:
// complete() aborts the shared AbortController synchronously and returns a
// rejected promise. Cancellation must settle exactly once, leave no unhandled
// rejection, exit 0, and allow the next explain() call to complete normally.

const { explain } = require("./index.cjs");

const SENTENCE = "先核对潮位尺读数，再记录风向与浪高。";
const ask = {
  requestId: "req-rd06-cancel-process",
  anchor: {
    docId: "fuxuan-reading-rd01-fixture",
    revision: "1",
    page: 2,
    start: 50,
    end: 68,
    quote: SENTENCE,
  },
  question: "这句话强调什么？",
};

let unhandled = 0;
process.on("unhandledRejection", () => {
  unhandled += 1;
});
process.on("uncaughtException", () => {
  unhandled += 1;
});

(async () => {
  const controller = new AbortController();
  let completeCalls = 0;
  let settlements = 0;
  let outcome = "pending";

  const pending = explain(ask, {
    signal: controller.signal,
    complete: () => {
      completeCalls += 1;
      controller.abort();
      return Promise.reject(new Error("cancelled by adapter"));
    },
  });
  pending.then(
    () => {
      settlements += 1;
    },
    () => {
      settlements += 1;
    },
  );

  try {
    await pending;
    outcome = "resolved";
  } catch (error) {
    outcome = `${error?.name || "Error"}:${error?.code || ""}`;
  }
  await new Promise((resolve) => setTimeout(resolve, 50));

  let next = null;
  let nextError = null;
  try {
    next = await explain(
      { ...ask, requestId: "req-rd06-next-after-cancel" },
      {
        complete: async () =>
          JSON.stringify({
            answer: "取消后下一问正常完成。",
            citations: [{ start: 50, end: 68, quote: SENTENCE }],
          }),
      },
    );
  } catch (error) {
    nextError = `${error?.name || "Error"}:${error?.code || ""}`;
  }
  await new Promise((resolve) => setTimeout(resolve, 50));

  const result = {
    outcome,
    completeCalls,
    settlements,
    unhandled,
    nextAnswer: next?.answer ?? null,
    nextRequestId: next?.requestId ?? null,
    nextCitations: next?.citations ?? null,
    nextError,
  };
  console.log(JSON.stringify(result));
  const ok =
    outcome === "AbortError:ABORTED" &&
    completeCalls === 1 &&
    settlements === 1 &&
    unhandled === 0 &&
    nextError === null &&
    result.nextAnswer === "取消后下一问正常完成。" &&
    result.nextRequestId === "req-rd06-next-after-cancel" &&
    Array.isArray(result.nextCitations) &&
    result.nextCitations.length === 1 &&
    result.nextCitations[0].start === 50 &&
    result.nextCitations[0].end === 68 &&
    result.nextCitations[0].quote === SENTENCE;
  if (!ok) process.exitCode = 1;
})();
