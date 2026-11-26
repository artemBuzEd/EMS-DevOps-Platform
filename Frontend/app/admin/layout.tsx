"use client";

import type { ReactNode } from "react";
import { useCallback, useEffect, useRef } from "react";
import Link from "next/link";
import { AppShell, CenterMessage } from "@/components/AppShell";
import { useAuth } from "@/lib/auth/useAuth";

const disabledSections = ["Comments", "Users", "Events", "Venues", "Moderation policy"];

export default function AdminLayout({ children }: { children: ReactNode }) {
  const { authenticated, user, login } = useAuth();
  const redirectStarted = useRef(false);
  const signIn = useCallback(() => login({ redirectUri: window.location.href }), [login]);

  useEffect(() => {
    if (authenticated) {
      redirectStarted.current = false;
    } else if (!redirectStarted.current) {
      redirectStarted.current = true;
      signIn();
    }
  }, [authenticated, signIn]);

  if (!authenticated) {
    return (
      <AppShell>
        <CenterMessage
          title="Sign in to continue"
          action={
            <button
              type="button"
              onClick={signIn}
              className="mt-6 rounded bg-primary px-4 py-2 text-sm font-medium text-on-primary focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo"
            >
              Sign in
            </button>
          }
        />
      </AppShell>
    );
  }

  if (!user?.roles.includes("admin")) {
    return (
      <AppShell>
        <CenterMessage title="Not authorized" subtitle="Only admins can access the Admin Console." />
      </AppShell>
    );
  }

  return (
    <AppShell>
      <div className="mx-auto grid min-h-[calc(100vh-3.5rem)] max-w-[1440px] lg:grid-cols-[240px_minmax(0,1fr)]">
        <aside className="border-b border-white/[0.08] bg-surface-lowest px-4 py-5 md:px-6 lg:sticky lg:top-14 lg:self-start lg:min-h-[calc(100vh-3.5rem)] lg:border-r lg:border-b-0 lg:py-10">
          <p className="mb-4 text-lg font-semibold tracking-tight">Admin Console</p>
          <nav aria-label="Admin Console sections">
            <ul className="grid grid-cols-2 gap-1 sm:grid-cols-3 lg:grid-cols-1">
              <li>
                <Link
                  href="/admin"
                  aria-current="page"
                  className="block rounded border border-indigo/40 bg-indigo/15 px-3 py-2 text-sm font-medium text-secondary focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo"
                >
                  Overview
                </Link>
              </li>
              {disabledSections.map((section) => (
                <li key={section}>
                  <button type="button" disabled className="w-full px-3 py-2 text-left text-sm text-muted">
                    {section}
                  </button>
                </li>
              ))}
            </ul>
          </nav>
        </aside>
        <div className="min-w-0 px-4 py-8 md:px-6 lg:px-10 lg:py-10">{children}</div>
      </div>
    </AppShell>
  );
}
