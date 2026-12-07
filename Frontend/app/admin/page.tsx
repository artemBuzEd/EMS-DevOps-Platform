"use client";

import Link from "next/link";
import { ApiError, getAdminOverview } from "@/lib/api";
import type { AdminOverview } from "@/lib/types";
import { useResource } from "@/lib/useResource";

// a count links to its list only when it is above zero
const cards: { title: string; counts: [label: string, field: keyof AdminOverview, href?: string][] }[] = [
  { title: "Users", counts: [["Total", "totalUsers"]] },
  { title: "Events", counts: [["Total", "totalEvents"], ["Upcoming", "upcomingEvents"]] },
  { title: "Venues", counts: [["Total", "totalVenues"]] },
  {
    title: "Comments",
    counts: [
      ["Total", "totalComments"],
      ["Last 7 days", "commentsLast7Days"],
      ["Overdue Pending", "overduePendingComments", "/admin/comments?status=Pending&sort=oldest"],
    ],
  },
];

export default function AdminOverviewPage() {
  const overview = useResource(getAdminOverview, []);

  return (
    <section aria-labelledby="overview-heading">
      <h1 id="overview-heading" className="text-[32px] leading-tight font-semibold tracking-headline text-primary">
        Overview
      </h1>
      {overview.status === "loading" && (
        <p role="status" className="mt-6 text-sm text-on-surface-variant">Loading counts…</p>
      )}
      {overview.status === "error" && (
        <div role="alert" className="mt-6 rounded-[var(--radius-card)] border border-white/[0.08] bg-surface-lowest p-6">
          {overview.error instanceof ApiError && overview.error.status === 403 ? (
            <p className="text-sm text-error">Not authorized</p>
          ) : (
            <>
              <p className="text-sm text-error">Couldn’t load the overview.</p>
              <button
                type="button"
                onClick={overview.retry}
                className="mt-4 rounded border border-white/15 px-3 py-1.5 text-sm text-primary hover:border-white/40 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo"
              >
                Retry
              </button>
            </>
          )}
        </div>
      )}
      {overview.status === "ready" && (
        <div className="mt-8 grid gap-6 sm:grid-cols-2">
          {cards.map(({ title, counts }) => (
            <section key={title} className="card-glow rounded-[var(--radius-card)] p-6 lg:p-8">
              <h2 className="text-xl font-medium tracking-tight text-primary">{title}</h2>
              <dl className="mt-5 flex flex-wrap gap-x-8 gap-y-4 border-t border-white/[0.08] pt-5">
                {counts.map(([label, field, href]) => {
                  const count = overview.data[field];
                  return (
                    <div key={field} className="min-w-0 flex-1 basis-24">
                      <dt className="font-mono text-xs text-on-surface-variant">{label}</dt>
                      {count == null ? (
                        <dd className="mt-2 text-sm text-muted">Unavailable</dd>
                      ) : (
                        <dd className="mt-1 text-3xl font-semibold tracking-headline tabular-nums text-primary">
                          {href && count > 0 ? (
                            <Link
                              href={href}
                              aria-label={`${label}: ${count}. Show Pending comments`}
                              className="rounded underline decoration-white/25 underline-offset-4 hover:decoration-white focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo"
                            >
                              {count.toLocaleString()}
                            </Link>
                          ) : (
                            count.toLocaleString()
                          )}
                        </dd>
                      )}
                    </div>
                  );
                })}
              </dl>
            </section>
          ))}
        </div>
      )}
    </section>
  );
}
