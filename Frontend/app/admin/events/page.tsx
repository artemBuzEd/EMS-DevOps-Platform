"use client";

import { Suspense, useEffect, useRef, useState, type FormEvent } from "react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { ConfirmDialog } from "@/components/admin/ConfirmDialog";
import { inputClass, labelClass } from "@/components/events/create/formStyles";
import { Chip } from "@/components/primitives";
import { ApiError, deleteAdminEvent, getAdminEvents, getCategories, getEventDependents } from "@/lib/api";
import { formatShortDate } from "@/lib/format";
import type { AdminEvent, EventDependents, PagedResult } from "@/lib/types";
import { useResource } from "@/lib/useResource";

const PATH = "/admin/events";
const secondaryButton = "rounded border border-white/15 px-3 py-1.5 text-sm text-primary hover:border-white/40 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo";
const textLink = "rounded underline decoration-white/25 underline-offset-4 hover:decoration-white focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo";

// url names match the api query parameters
type Filters = { search: string; category: string; organizerId: string };

function queryFor({ search, category, organizerId }: Filters, page: string | null) {
  const query = new URLSearchParams();
  if (search) query.set("search", search);
  if (category) query.set("category", category);
  if (organizerId) query.set("organizerId", organizerId);
  if (page) query.set("page", page);
  return query.toString();
}

function hrefFor(filters: Filters, page = 1) {
  const query = queryFor(filters, page > 1 ? String(page) : null);
  return query ? `${PATH}?${query}` : PATH;
}

function Loading() {
  return <p role="status" className="mt-6 text-sm text-on-surface-variant">Loading events…</p>;
}

export default function AdminEventsPage() {
  return (
    <section aria-labelledby="events-heading">
      <h1 id="events-heading" className="text-[32px] leading-tight font-semibold tracking-headline text-primary">Events</h1>
      {/* useSearchParams needs a suspense boundary */}
      <Suspense fallback={<Loading />}><Events /></Suspense>
    </section>
  );
}

function Events() {
  const params = useSearchParams();
  const router = useRouter();
  const filters: Filters = {
    search: params.get("search") ?? "",
    category: params.get("category") ?? "",
    organizerId: params.get("organizerId") ?? "",
  };
  const queryString = queryFor(filters, params.get("page"));
  const events = useResource(async (signal) => ({ queryString, page: await getAdminEvents(queryString, signal) }), [queryString]);
  const stale = events.status === "ready" && events.data.queryString !== queryString;
  const [checkingId, setCheckingId] = useState<string | null>(null);
  const [dialog, setDialog] = useState<{ event: AdminEvent; dependents: EventDependents | null } | null>(null);
  const [feedback, setFeedback] = useState("");
  const feedbackRef = useRef<HTMLParagraphElement>(null);

  useEffect(() => {
    if (feedback && dialog === null) feedbackRef.current?.focus();
  }, [feedback, dialog]);

  async function prepareDelete(event: AdminEvent) {
    setFeedback("");
    setCheckingId(event.id);
    let dependents: EventDependents | null = null;
    const controller = new AbortController();
    let timer: ReturnType<typeof setTimeout> | undefined;
    const timeout = new Promise<never>((_, reject) => {
      timer = setTimeout(() => {
        controller.abort();
        reject(new Error("Dependent counts timed out."));
      }, 5000);
    });
    try {
      dependents = await Promise.race([getEventDependents(event.id, controller.signal), timeout]);
    } catch {
      // the event can still be deleted when the counts are unavailable
    } finally {
      clearTimeout(timer);
    }
    setDialog({ event, dependents });
    setCheckingId(null);
  }

  function apply(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const value = (name: string) => String(form.get(name) ?? "").trim();
    router.push(hrefFor({ search: value("search"), category: value("category"), organizerId: value("organizerId") }));
  }

  return (
    <>
      <form key={`${filters.search}|${filters.category}|${filters.organizerId}`} onSubmit={apply} role="search" aria-label="Search events" className="mt-6">
        <div className="grid max-w-4xl gap-4 sm:grid-cols-3">
          <div className="min-w-0">
            <label htmlFor="event-search" className={labelClass}>Title or description</label>
            <input id="event-search" name="search" type="search" defaultValue={filters.search} className={inputClass(false)} />
          </div>
          <div className="min-w-0">
            <label htmlFor="event-category" className={labelClass}>Category</label>
            <CategorySelect current={filters.category} />
          </div>
          <div className="min-w-0">
            <label htmlFor="event-organizer" className={labelClass}>Organizer id</label>
            <input id="event-organizer" name="organizerId" type="text" defaultValue={filters.organizerId} className={`${inputClass(false)} font-mono`} />
          </div>
        </div>
        <div className="mt-4 flex flex-wrap gap-3">
          <button type="submit" className="rounded bg-primary px-4 py-1.5 text-sm font-medium text-on-primary hover:opacity-90 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo">Search</button>
          <Link href={PATH} onClick={(event) => event.currentTarget.closest("form")?.reset()} className={secondaryButton}>Clear</Link>
        </div>
      </form>
      {feedback && <p ref={feedbackRef} role="status" tabIndex={-1} className="mt-4 text-sm text-on-surface">{feedback}</p>}
      {(events.status === "loading" || stale) && <Loading />}
      {events.status === "error" && (
        <div role="alert" className="mt-6 rounded-[var(--radius-card)] border border-white/[0.08] bg-surface-lowest p-6">
          {events.error instanceof ApiError && events.error.status === 403 ? (
            <p className="text-sm text-error">Not authorized</p>
          ) : events.error instanceof ApiError && events.error.status === 400 ? (
            <><p className="mb-4 text-sm text-error">These filters or this page aren’t valid.</p><Link href={PATH} className={secondaryButton}>Clear filters</Link></>
          ) : (
            <><p className="mb-4 text-sm text-error">Couldn’t load events.</p><button type="button" onClick={events.retry} className={secondaryButton}>Retry</button></>
          )}
        </div>
      )}
      {events.status === "ready" && !stale && (
        <Results data={events.data.page} filters={filters} checkingId={checkingId} onDelete={prepareDelete} />
      )}
      {dialog && (
        <ConfirmDialog
          title="Delete event"
          description={dialog.dependents
            ? `${dialog.dependents.comments} comments and ${dialog.dependents.calendarEntries} calendar entries will remain orphaned.`
            : "Couldn’t fetch the number of comments and calendar entries that will remain orphaned."}
          confirmLabel="Delete event"
          pendingLabel="Deleting…"
          reason={{ kind: "text", label: "Reason" }}
          requiredName={dialog.event.title}
          onClose={() => setDialog(null)}
          onConfirm={async ({ text }) => {
            await deleteAdminEvent(dialog.event.id, text);
            setFeedback(`${dialog.event.title} was deleted.`);
            events.retry();
          }}
        />
      )}
    </>
  );
}

function CategorySelect({ current }: { current: string }) {
  const categories = useResource(getCategories, []);
  const names = categories.status === "ready" ? categories.data : [];
  // the chosen category stays an option while the list loads or if it failed to load
  const options = current && !names.includes(current) ? [current, ...names] : names;
  return (
    <>
      <select id="event-category" name="category" defaultValue={current} className={`${inputClass(false)} [color-scheme:dark]`}>
        <option value="">All categories</option>
        {options.map((name) => <option key={name} value={name}>{name}</option>)}
      </select>
      {categories.status === "error" && <p role="status" className="mt-1.5 text-xs text-muted">Couldn’t load categories.</p>}
    </>
  );
}

function Results({ data: { items, totalCount, page, pageSize }, filters, checkingId, onDelete }: {
  data: PagedResult<AdminEvent>;
  filters: Filters;
  checkingId: string | null;
  onDelete: (event: AdminEvent) => void;
}) {
  const filtered = Boolean(filters.search || filters.category || filters.organizerId);
  if (totalCount === 0) {
    return <p role="status" className="mt-6 text-sm text-on-surface-variant">{filtered ? "No events match these filters." : "No events yet."}</p>;
  }
  const totalPages = Math.ceil(totalCount / pageSize);
  return (
    <>
      <p role="status" className="mt-6 font-mono text-xs text-on-surface-variant">{totalCount.toLocaleString()} {totalCount === 1 ? "event" : "events"}</p>
      {items.length === 0 ? (
        <p className="mt-4 text-sm text-on-surface-variant">There’s nothing on this page. <Link href={hrefFor(filters)} className={textLink}>Go to the first page</Link></p>
      ) : (
        <ul className="mt-3 grid gap-3">
          {items.map((event) => <EventRow key={event.id} event={event} checkingId={checkingId} onDelete={onDelete} />)}
        </ul>
      )}
      <nav aria-label="Event pages" className="mt-6 flex flex-wrap items-center justify-between gap-3">
        {page > 1 ? <Link href={hrefFor(filters, page - 1)} className={secondaryButton}>Previous</Link> : <span aria-disabled="true" className="px-3 py-1.5 text-sm text-muted">Previous</span>}
        <span className="text-sm text-on-surface-variant">Page {page} of {totalPages}</span>
        {page < totalPages ? <Link href={hrefFor(filters, page + 1)} className={secondaryButton}>Next</Link> : <span aria-disabled="true" className="px-3 py-1.5 text-sm text-muted">Next</span>}
      </nav>
    </>
  );
}

function EventRow({ event, checkingId, onDelete }: {
  event: AdminEvent;
  checkingId: string | null;
  onDelete: (event: AdminEvent) => void;
}) {
  return (
    <li className="min-w-0 rounded-[var(--radius-card)] border border-white/[0.08] bg-surface-lowest p-5">
      <div className="flex min-w-0 flex-wrap items-center gap-3">
        <Link href={`/events/${encodeURIComponent(event.id)}`} className={`min-w-0 break-words text-sm font-medium text-primary ${textLink}`}>{event.title}</Link>
        <Chip>{event.categoryName}</Chip>
        <button
          type="button"
          onClick={() => { if (checkingId === null) onDelete(event); }}
          aria-disabled={checkingId !== null}
          aria-label={`Delete ${event.title}`}
          className={`${secondaryButton} ml-auto aria-disabled:opacity-50`}
        >
          {checkingId === event.id ? "Checking…" : "Delete"}
        </button>
      </div>
      <dl className="mt-3 grid gap-x-6 gap-y-2 text-xs text-on-surface-variant sm:grid-cols-2 lg:grid-cols-4">
        <div className="min-w-0">
          <dt className="text-muted">Organizer id</dt>
          <dd className="break-all font-mono">{event.organizerId}</dd>
        </div>
        <div className="min-w-0">
          <dt className="text-muted">Dates</dt>
          <dd><time dateTime={event.startDate} className="font-mono">{formatShortDate(event.startDate)}</time> – <time dateTime={event.endDate} className="font-mono">{formatShortDate(event.endDate)}</time></dd>
        </div>
        <div className="min-w-0">
          <dt className="text-muted">Location</dt>
          <dd className="break-words">{event.fullLocation}</dd>
        </div>
        <div className="min-w-0">
          <dt className="text-muted">Created</dt>
          <dd><time dateTime={event.createdAt} className="font-mono">{formatShortDate(event.createdAt)}</time></dd>
        </div>
      </dl>
    </li>
  );
}
