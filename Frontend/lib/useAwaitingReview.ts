"use client";

import { useEffect, useRef } from "react";

const LABEL_AFTER_MS = 60_000;
const RETRY_AFTER_MS = 10_000;

// the status must have been confirmed after the comment turned 60 seconds old
export function showsAwaitingLabel(
  awaitingSince: string | null | undefined,
  confirmedAt: number,
): boolean {
  if (!awaitingSince) return true;
  return confirmedAt - Date.parse(awaitingSince) > LABEL_AFTER_MS;
}

// asks again once a waiting comment turns 60 seconds old so an open page never labels a published one
export function useAwaitingRecheck(
  awaitingSince: (string | null | undefined)[],
  confirmedAt: number,
  recheck: (signal: AbortSignal) => Promise<void>,
) {
  const dueAt = Math.min(
    ...awaitingSince
      .map((since) => (since ? Date.parse(since) + LABEL_AFTER_MS : Infinity))
      .filter((due) => due >= confirmedAt),
  );
  const latestRecheck = useRef(recheck);
  useEffect(() => {
    latestRecheck.current = recheck;
  });

  useEffect(() => {
    if (!Number.isFinite(dueAt)) return;

    const controller = new AbortController();
    let timer: ReturnType<typeof setTimeout>;
    function schedule(delay: number) {
      timer = setTimeout(() => {
        latestRecheck.current(controller.signal).catch(() => {
          if (!controller.signal.aborted) schedule(RETRY_AFTER_MS);
        });
      }, delay);
    }
    schedule(Math.max(dueAt - Date.now(), 0) + 1000);
    return () => {
      clearTimeout(timer);
      controller.abort();
    };
  }, [dueAt, confirmedAt]);
}
