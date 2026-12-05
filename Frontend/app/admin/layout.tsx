"use client";

import type { ReactNode } from "react";
import { useCallback, useEffect, useRef } from "react";
import Link from "next/link";
import { usePathname } from "next/navigation";
import { AppShell, CenterMessage } from "@/components/AppShell";
import { useAuth } from "@/lib/auth/useAuth";

// A section without an href isn't built yet and is shown disabled.
const sections: { label: string; href?: string }[] = [
  { label: "Overview", href: "/admin" },
  { label: "Comments", href: "/admin/comments" },
  { label: "Users", href: "/admin/users" },
  { label: "Events", href: "/admin/events" },
  { label: "Venues", href: "/admin/venues" },
  { label: "Moderation policy" },
];

export default function AdminLayout({ children }: { children: ReactNode }) {
  const { authenticated, user, login } = useAuth();
  const pathname = usePathname();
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
              {sections.map(({ label, href }) => (
                <li key={label}>
                  {href ? (
                    <Link
                      href={href}
                      aria-current={pathname === href ? "page" : undefined}
                      className={`block rounded border px-3 py-2 text-sm font-medium focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo ${
                        pathname === href
                          ? "border-indigo/40 bg-indigo/15 text-secondary"
                          : "border-transparent text-on-surface-variant hover:text-on-surface"
                      }`}
                    >
                      {label}
                    </Link>
                  ) : (
                    <button type="button" disabled className="w-full px-3 py-2 text-left text-sm text-muted">
                      {label}
                    </button>
                  )}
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
