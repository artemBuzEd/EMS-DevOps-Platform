"use client";

import type { ReactNode } from "react";
import { Suspense, useCallback, useEffect, useRef, useState } from "react";
import { AdminNav } from "@/components/admin/AdminNav";
import { ModeBanner, PolicyRefresh } from "@/components/admin/ModeBanner";
import { ReviewCountRefresh } from "@/components/admin/reviewCount";
import { AppShell, CenterMessage } from "@/components/AppShell";
import { useAuth } from "@/lib/auth/useAuth";

export default function AdminLayout({ children }: { children: ReactNode }) {
  const { authenticated, user, login } = useAuth();
  const [reviewCountVersion, setReviewCountVersion] = useState(0);
  const refreshReviewCount = useCallback(() => setReviewCountVersion((version) => version + 1), []);
  const [policyVersion, setPolicyVersion] = useState(0);
  const refreshPolicy = useCallback(() => setPolicyVersion((version) => version + 1), []);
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
          <Suspense>
            <AdminNav reviewCountVersion={reviewCountVersion} />
          </Suspense>
        </aside>
        <div className="min-w-0 px-4 py-8 md:px-6 lg:px-10 lg:py-10">
          <ModeBanner refreshKey={policyVersion} />
          <PolicyRefresh.Provider value={refreshPolicy}>
            <ReviewCountRefresh.Provider value={refreshReviewCount}>{children}</ReviewCountRefresh.Provider>
          </PolicyRefresh.Provider>
        </div>
      </div>
    </AppShell>
  );
}
