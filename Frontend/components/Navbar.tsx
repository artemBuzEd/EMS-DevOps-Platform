"use client";

import { useEffect, useRef, useState } from "react";
import Link from "next/link";
import { usePathname, useRouter } from "next/navigation";
import { BellIcon, SettingsIcon } from "./icons";
import { getUserProfile, mediaUrl } from "@/lib/api";
import { useAuth } from "@/lib/auth/useAuth";
import { useNavGuard } from "@/lib/navGuard";

export function Navbar() {
  const router = useRouter();
  const pathname = usePathname();
  const guard = useNavGuard();
  const { authenticated, user } = useAuth();

  // "Events" is the public catalog at /events. Only signed-in users get the nav
  // item — a signed-out visitor's home (`/`) already *is* that catalog, so the
  // button would just point at the page they're on. Highlight it on any event
  // route (signed-in users only ever reach the catalog via /events).
  const onEvents = pathname.startsWith("/events");
  // "Venues" is public — everyone gets it, since there's no auth-dependent home
  // that already shows it.
  const onVenues = pathname.startsWith("/venues");

  // Only organizers/admins can create events (mirrors the CanCreateEvent policy).
  const canCreate =
    !!user &&
    (user.roles.includes("organizer") || user.roles.includes("admin"));
  const showAdminLink = authenticated && user?.roles.includes("admin");
  const onAdmin = pathname === "/admin" || pathname.startsWith("/admin/");

  const adminLink = showAdminLink && (
    <Link
      href="/admin"
      aria-current={onAdmin ? "page" : undefined}
      onClick={(event) => {
        if (!guard()) event.preventDefault();
      }}
      className={`rounded text-sm transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo ${
        onAdmin ? "text-on-surface" : "text-on-surface-variant hover:text-on-surface"
      }`}
    >
      Admin Console
    </Link>
  );

  // All in-app navigation passes through the guard so the Edit Profile page can warn
  // about unsaved changes before the route changes. Elsewhere the guard always allows.
  function navigate(href: string) {
    if (guard()) router.push(href);
  }

  return (
    <header className="sticky top-0 z-50 border-b border-white/[0.07] bg-surface/80 backdrop-blur-xl">
      <div className="mx-auto flex h-14 max-w-[1200px] items-center gap-3 px-4 sm:gap-6 sm:px-8">
        <button
          type="button"
          onClick={() => navigate("/")}
          className="text-base font-semibold tracking-[-0.02em]"
        >
          EventPro
        </button>

        <nav className="hidden items-center gap-5 md:flex">
          {authenticated && (
            <button
              type="button"
              onClick={() => navigate("/events")}
              className={`text-sm ${
                onEvents
                  ? "text-on-surface"
                  : "text-on-surface-variant hover:text-on-surface"
              } cursor-pointer transition-colors`}
            >
              Events
            </button>
          )}
          <button
            type="button"
            onClick={() => navigate("/venues")}
            className={`text-sm ${
              onVenues
                ? "text-on-surface"
                : "text-on-surface-variant hover:text-on-surface"
            } cursor-pointer transition-colors`}
          >
            Venues
          </button>
          {adminLink}
        </nav>

        <div className="ml-auto flex items-center gap-2 sm:gap-3">
          {canCreate && (
            <button
              type="button"
              onClick={() => navigate("/events/new")}
              className="rounded bg-primary px-3 py-1.5 text-sm font-medium text-on-primary transition hover:opacity-90 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo"
            >
              Create Event
            </button>
          )}
          {authenticated && (
            <>
              <button
                aria-label="Notifications"
                className="text-on-surface-variant transition-colors hover:text-on-surface"
              >
                <BellIcon />
              </button>
              <button
                type="button"
                aria-label="Settings"
                onClick={() => navigate("/settings/profile")}
                className="text-on-surface-variant transition-colors hover:text-on-surface"
              >
                <SettingsIcon />
              </button>
            </>
          )}
          <AuthControl />
        </div>
      </div>
      {showAdminLink && (
        <nav aria-label="Admin Console" className="border-t border-white/[0.07] px-4 py-2 sm:px-8 md:hidden">
          {adminLink}
        </nav>
      )}
    </header>
  );
}

// Sign-in button when signed out; avatar + dropdown menu when signed in.
function AuthControl() {
  const { authenticated, user, login, logout } = useAuth();
  const [avatarUrl, setAvatarUrl] = useState<string | null>(null);

  // The token has no avatar, so fetch the profile once to show the real photo.
  // Falls back to initials if there's no avatar or the fetch fails.
  useEffect(() => {
    if (!authenticated || !user) {
      setAvatarUrl(null);
      return;
    }
    let active = true;
    getUserProfile(user.sub)
      .then((p) => {
        if (active) setAvatarUrl(mediaUrl(p.avatar_url));
      })
      .catch(() => {
        /* keep initials fallback */
      });
    return () => {
      active = false;
    };
  }, [authenticated, user]);

  if (!authenticated || !user) {
    return (
      <button
        onClick={() => login({ redirectUri: window.location.href })}
        className="rounded bg-primary px-4 py-1.5 text-sm font-medium text-on-primary transition hover:opacity-90 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo"
      >
        Sign in
      </button>
    );
  }

  return (
    <UserMenu
      name={user.name}
      initials={user.initials}
      avatarUrl={avatarUrl}
      logout={logout}
    />
  );
}

function UserMenu({
  name,
  initials,
  avatarUrl,
  logout,
}: {
  name: string;
  initials: string;
  avatarUrl: string | null;
  logout: ReturnType<typeof useAuth>["logout"];
}) {
  const [open, setOpen] = useState(false);
  const ref = useRef<HTMLDivElement>(null);
  const router = useRouter();
  const guard = useNavGuard();

  function go(href: string) {
    setOpen(false);
    if (guard()) router.push(href);
  }

  // Close on outside click / Escape.
  useEffect(() => {
    if (!open) return;
    function onClick(e: MouseEvent) {
      if (ref.current && !ref.current.contains(e.target as Node)) setOpen(false);
    }
    function onKey(e: KeyboardEvent) {
      if (e.key === "Escape") setOpen(false);
    }
    document.addEventListener("mousedown", onClick);
    document.addEventListener("keydown", onKey);
    return () => {
      document.removeEventListener("mousedown", onClick);
      document.removeEventListener("keydown", onKey);
    };
  }, [open]);

  return (
    <div className="relative" ref={ref}>
      <button
        onClick={() => setOpen((v) => !v)}
        aria-haspopup="menu"
        aria-expanded={open}
        aria-label="Account menu"
        className="flex h-7 w-7 items-center justify-center overflow-hidden rounded-full bg-gradient-to-br from-indigo to-secondary-container text-[11px] font-semibold text-white focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo"
      >
        {avatarUrl ? (
          // eslint-disable-next-line @next/next/no-img-element
          <img
            src={avatarUrl}
            alt=""
            className="h-full w-full object-cover"
          />
        ) : (
          initials
        )}
      </button>

      {open && (
        <div
          role="menu"
          className="card-glow absolute right-0 mt-2 w-56 overflow-hidden rounded-[var(--radius-card)] py-1 shadow-xl top-12"
        >
          <div className="border-b border-white/[0.07] px-4 py-3">
            <p className="truncate text-sm font-medium text-on-surface">{name}</p>
          </div>
          <button
            role="menuitem"
            onClick={() => go("/dashboard")}
            className="block w-full px-4 py-2 text-left text-sm text-on-surface-variant transition-colors hover:bg-white/[0.04] hover:text-on-surface"
          >
            Dashboard
          </button>
          <button
            role="menuitem"
            onClick={() => go("/settings/profile")}
            className="block w-full px-4 py-2 text-left text-sm text-on-surface-variant transition-colors hover:bg-white/[0.04] hover:text-on-surface"
          >
            Edit Profile
          </button>
          <button
            role="menuitem"
            onClick={() => {
              setOpen(false);
              if (guard()) logout({ redirectUri: window.location.origin });
            }}
            className="block w-full px-4 py-2 text-left text-sm text-on-surface-variant transition-colors hover:bg-white/[0.04] hover:text-on-surface"
          >
            Sign out
          </button>
        </div>
      )}
    </div>
  );
}
