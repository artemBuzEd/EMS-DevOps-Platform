"use client";

import type { FormEvent } from "react";
import { Suspense } from "react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { StarRating } from "@/components/StarRating";
import { inputClass, labelClass } from "@/components/events/create/formStyles";
import { ApiError, getAdminComments } from "@/lib/api";
import { formatShortDate, shortUserLabel } from "@/lib/format";
import type { AdminComment, PagedResult } from "@/lib/types";
import { useResource } from "@/lib/useResource";

const PATH = "/admin/comments";
// The URL uses the same names as the API's query parameters.
const FILTERS = ["search", "eventId", "authorId", "rating", "from", "to"] as const;

const secondaryButton =
  "rounded border border-white/15 px-3 py-1.5 text-sm text-primary hover:border-white/40 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo";
const textLink =
  "rounded underline decoration-white/25 underline-offset-4 hover:decoration-white focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo";

type Filter = (typeof FILTERS)[number];

function hrefFor(query: URLSearchParams): string {
  const qs = query.toString();
  return qs ? `${PATH}?${qs}` : PATH;
}

export default function AdminCommentsPage() {
  return (
    <section aria-labelledby="comments-heading">
      <h1 id="comments-heading" className="text-[32px] leading-tight font-semibold tracking-headline text-primary">
        Comments
      </h1>
      {/* useSearchParams requires a Suspense boundary. */}
      <Suspense fallback={<Loading />}>
        <Comments />
      </Suspense>
    </section>
  );
}

function Loading() {
  return <p role="status" className="mt-6 text-sm text-on-surface-variant">Loading comments…</p>;
}

function Comments() {
  const searchParams = useSearchParams();

  const query = new URLSearchParams();
  for (const key of FILTERS) {
    const value = searchParams.get(key);
    if (value) query.set(key, value);
  }
  const filterKey = query.toString();
  const page = searchParams.get("page");
  if (page) query.set("page", page);
  const queryString = query.toString();

  const comments = useResource((signal) => getAdminComments(queryString, signal), [queryString]);

  /** The current view narrowed by one more filter, starting from its first page. */
  function filterHref(key: Filter, value: string): string {
    const next = new URLSearchParams(filterKey);
    next.set(key, value);
    return hrefFor(next);
  }

  function pageHref(target: number): string {
    const next = new URLSearchParams(filterKey);
    if (target > 1) next.set("page", String(target));
    return hrefFor(next);
  }

  return (
    <>
      {/* Remounting on a filter change keeps the fields in step with back/forward and row links. */}
      <Filters key={filterKey} values={searchParams} />

      {comments.status === "loading" && <Loading />}

      {comments.status === "error" && (
        <div role="alert" className="mt-6 rounded-[var(--radius-card)] border border-white/[0.08] bg-surface-lowest p-6">
          {comments.error instanceof ApiError && comments.error.status === 403 ? (
            <p className="text-sm text-error">Not authorized</p>
          ) : comments.error instanceof ApiError && comments.error.status === 400 ? (
            <>
              <p className="mb-4 text-sm text-error">These filters aren’t valid.</p>
              <Link href={PATH} className={secondaryButton}>Clear filters</Link>
            </>
          ) : (
            <>
              <p className="mb-4 text-sm text-error">Couldn’t load comments.</p>
              <button type="button" onClick={comments.retry} className={secondaryButton}>Retry</button>
            </>
          )}
        </div>
      )}

      {comments.status === "ready" && (
        <Results data={comments.data} filtered={filterKey !== ""} filterHref={filterHref} pageHref={pageHref} />
      )}
    </>
  );
}

function Results({
  data: { items, totalCount, page, pageSize },
  filtered,
  filterHref,
  pageHref,
}: {
  data: PagedResult<AdminComment>;
  filtered: boolean;
  filterHref: (key: Filter, value: string) => string;
  pageHref: (target: number) => string;
}) {
  if (totalCount === 0) {
    return (
      <p role="status" className="mt-6 text-sm text-on-surface-variant">
        {filtered ? "No comments match these filters." : "No comments yet."}
      </p>
    );
  }

  const totalPages = Math.ceil(totalCount / pageSize);

  return (
    <>
      <p role="status" className="mt-6 font-mono text-xs text-on-surface-variant">
        {totalCount.toLocaleString()} {totalCount === 1 ? "comment" : "comments"}
      </p>
      {items.length === 0 ? (
        <p className="mt-4 text-sm text-on-surface-variant">
          There’s nothing on this page. <Link href={pageHref(1)} className={textLink}>Go to the first page</Link>
        </p>
      ) : (
        <>
          <ul className="mt-3 grid gap-3">
            {items.map((comment) => (
              <CommentRow key={comment.id} comment={comment} filterHref={filterHref} />
            ))}
          </ul>
          <nav aria-label="Comment pages" className="mt-6 flex flex-wrap items-center justify-between gap-3">
            {page > 1 ? (
              <Link href={pageHref(page - 1)} className={secondaryButton}>Previous</Link>
            ) : (
              <span aria-disabled="true" className="px-3 py-1.5 text-sm text-muted">Previous</span>
            )}
            <span className="text-sm text-on-surface-variant">Page {page} of {totalPages}</span>
            {page < totalPages ? (
              <Link href={pageHref(page + 1)} className={secondaryButton}>Next</Link>
            ) : (
              <span aria-disabled="true" className="px-3 py-1.5 text-sm text-muted">Next</span>
            )}
          </nav>
        </>
      )}
    </>
  );
}

function Filters({ values }: { values: { get(name: string): string | null } }) {
  const router = useRouter();

  function apply(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const next = new URLSearchParams();
    for (const key of FILTERS) {
      const value = String(form.get(key) ?? "").trim();
      if (value) next.set(key, value);
    }
    router.push(hrefFor(next));
  }

  function field(name: Filter, label: string, type: "search" | "text" | "date") {
    return (
      <div className="min-w-0">
        <label htmlFor={`filter-${name}`} className={labelClass}>{label}</label>
        <input
          id={`filter-${name}`}
          name={name}
          type={type}
          defaultValue={values.get(name) ?? ""}
          className={`${inputClass(false)} [color-scheme:dark]`}
        />
      </div>
    );
  }

  return (
    <form onSubmit={apply} role="search" aria-label="Filter comments" className="mt-6">
      <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-3">
        {field("search", "Comment text", "search")}
        {field("eventId", "Event ID", "text")}
        {field("authorId", "Author ID", "text")}
        <div className="min-w-0">
          <label htmlFor="filter-rating" className={labelClass}>Rating</label>
          <select
            id="filter-rating"
            name="rating"
            defaultValue={values.get("rating") ?? ""}
            className={`${inputClass(false)} [color-scheme:dark]`}
          >
            <option value="">Any rating</option>
            {[5, 4, 3, 2, 1, 0].map((rating) => (
              <option key={rating} value={rating}>
                {rating} {rating === 1 ? "star" : "stars"}
              </option>
            ))}
          </select>
        </div>
        {field("from", "From date", "date")}
        {field("to", "To date", "date")}
      </div>
      <div className="mt-4 flex flex-wrap gap-3">
        <button
          type="submit"
          className="rounded bg-primary px-4 py-1.5 text-sm font-medium text-on-primary hover:opacity-90 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo"
        >
          Apply filters
        </button>
        <Link href={PATH} onClick={(event) => event.currentTarget.closest("form")?.reset()} className={secondaryButton}>
          Clear
        </Link>
      </div>
    </form>
  );
}

function CommentRow({
  comment,
  filterHref,
}: {
  comment: AdminComment;
  filterHref: (key: Filter, value: string) => string;
}) {
  const author =
    `${comment.authorFirstName} ${comment.authorLastName}`.trim() || shortUserLabel(comment.authorId);
  const event =
    comment.eventState === "Found"
      ? comment.eventTitle
      : comment.eventState === "Deleted"
        ? "Deleted event"
        : "Event title unavailable";

  return (
    <li className="min-w-0 rounded-[var(--radius-card)] border border-white/[0.08] bg-surface-lowest p-5">
      <div className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2">
        <Link
          href={filterHref("authorId", comment.authorId)}
          title="Show this author’s comments"
          className={`${textLink} min-w-0 break-words text-sm font-medium text-primary`}
        >
          {author}
        </Link>
        <StarRating rating={comment.rating} />
      </div>
      {/* Comment text is untrusted: render it as a text child only, never as HTML. */}
      <p className="mt-3 text-sm whitespace-pre-wrap break-words text-on-surface">{comment.text}</p>
      <div className="mt-4 flex flex-wrap justify-between gap-x-4 gap-y-2 text-xs text-on-surface-variant">
        <Link
          href={filterHref("eventId", comment.eventId)}
          title="Show this event’s comments"
          className={`${textLink} min-w-0 break-words ${comment.eventState === "Found" ? "" : "text-muted italic"}`}
        >
          {event}
        </Link>
        <time dateTime={comment.addedAt.slice(0, 10)} className="font-mono">
          {formatShortDate(comment.addedAt)}
        </time>
      </div>
    </li>
  );
}
