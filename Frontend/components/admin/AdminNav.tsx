"use client";

import Link from "next/link";
import { usePathname, useSearchParams } from "next/navigation";
import { getAdminComments } from "@/lib/api";
import { useResource } from "@/lib/useResource";

const REVIEW_QUEUE = "/admin/comments?status=InReview&sort=oldest";

// a section without an href is not built yet and is shown disabled
const sections: { label: string; href?: string }[] = [
  { label: "Overview", href: "/admin" },
  { label: "Review Queue", href: REVIEW_QUEUE },
  { label: "Comments", href: "/admin/comments" },
  { label: "Users", href: "/admin/users" },
  { label: "Events", href: "/admin/events" },
  { label: "Venues", href: "/admin/venues" },
  { label: "Moderation policy" },
];

export function AdminNav({ moderationCount }: { moderationCount: number }) {
  const pathname = usePathname();
  const searchParams = useSearchParams();
  const inQueue = pathname === "/admin/comments" &&
    searchParams.get("status") === "InReview" && searchParams.get("sort") === "oldest";
  const current = inQueue ? REVIEW_QUEUE : pathname;
  // no count is better than a wrong zero when the request fails
  const inReview = useResource(
    (signal) => getAdminComments("status=InReview&pageSize=1", signal),
    [pathname, searchParams.toString(), moderationCount],
  );

  return (
    <nav aria-label="Admin Console sections">
      <ul className="grid grid-cols-2 gap-1 sm:grid-cols-3 lg:grid-cols-1">
        {sections.map(({ label, href }) => (
          <li key={label}>
            {href ? (
              <Link
                href={href}
                aria-current={current === href ? "page" : undefined}
                className={`flex items-center justify-between gap-2 rounded border px-3 py-2 text-sm font-medium focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo ${
                  current === href
                    ? "border-indigo/40 bg-indigo/15 text-secondary"
                    : "border-transparent text-on-surface-variant hover:text-on-surface"
                }`}
              >
                {label}
                {href === REVIEW_QUEUE && inReview.status === "ready" && (
                  <span className="font-mono text-xs">
                    {inReview.data.totalCount.toLocaleString()}
                    <span className="sr-only"> in review</span>
                  </span>
                )}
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
  );
}
