"use client";

import { createContext, useEffect, useState } from "react";
import Link from "next/link";
import { usePathname } from "next/navigation";
import { getModerationPolicy } from "@/lib/api";
import type { ModerationMode } from "@/lib/types";

// the policy page calls this after saving so the banner stays right
export const PolicyRefresh = createContext<() => void>(() => {});

export const modeEffects: Record<ModerationMode, string> = {
  Normal: "New and edited comments are scored by the model.",
  Bypass: "New and edited comments are published without scoring.",
  Hold: "New and edited comments wait until an admin retries or releases them.",
};

export function ModeBanner({ refreshKey }: { refreshKey: number }) {
  const pathname = usePathname();
  const [mode, setMode] = useState<ModerationMode | "unknown">();

  // the last known mode stays up if a later check fails
  useEffect(() => {
    const controller = new AbortController();
    getModerationPolicy(controller.signal)
      .then((policy) => {
        if (!controller.signal.aborted) setMode(policy.mode);
      })
      .catch(() => {
        if (!controller.signal.aborted) setMode((known) => known ?? "unknown");
      });
    return () => controller.abort();
  }, [pathname, refreshKey]);

  if (!mode || mode === "Normal") return null;

  return (
    <div role="status" className="mb-6 rounded-[var(--radius-card)] border border-error/40 bg-error-container px-4 py-3 text-sm text-error">
      {mode === "unknown" ? (
        "Couldn’t check the moderation mode."
      ) : (
        <><strong className="font-semibold">Moderation is in {mode} mode.</strong> {modeEffects[mode]}</>
      )}{" "}
      <Link href="/admin/moderation-policy" className="rounded underline underline-offset-4 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo">
        Moderation policy
      </Link>
    </div>
  );
}
